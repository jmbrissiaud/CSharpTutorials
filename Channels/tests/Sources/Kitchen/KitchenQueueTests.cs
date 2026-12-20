using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Mis.Cache;
using Mis.Channels.Protos;
using NUnit.Framework;

namespace Mis.Channels.Kitchen.Tests;

[TestFixture]
public sealed class KitchenQueueTests
{
    private FakeTimeProvider timeProvider = null!;
    private BoundedLruWorkflowStepTracker<string, PreparationState> idempotencyStore = null!;
    private KitchenQueue queue = null!;

    [SetUp]
    public void SetUp()
    {
        timeProvider = new FakeTimeProvider(DateTimeOffset.UtcNow);
        idempotencyStore = new BoundedLruWorkflowStepTracker<string, PreparationState>(maxEntries: 100, timeProvider: timeProvider);
        queue = new KitchenQueue(NullLogger<KitchenQueue>.Instance, idempotencyStore);
    }

    [Test]
    public async Task EnqueueOrderAsync_DuplicateOrder_ReplaysCurrentStateWithoutCreatingSecondTicket()
    {
        const string clientId = "dining-room-1";
        var outbound = Channel.CreateUnbounded<KitchenEvent>();
        queue.RegisterClient(clientId, outbound.Writer);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var order = new NewOrder
        {
            OrderId = "ORD-005",
            TableNumber = 5,
            Dishes = { DishNames.EntreCote }
        };

        await queue.EnqueueOrderAsync(clientId, "corr-1", order, cts.Token);
        await queue.MarkInPreparationAsync(clientId, "ORD-005", "corr-1", "Cook #1 started", cts.Token);
        await queue.EnqueueOrderAsync(clientId, "corr-2", order, cts.Token);

        var events = new List<OrderStatusUpdate>();
        while (outbound.Reader.TryRead(out var ev))
        {
            if (ev.PayloadCase == KitchenEvent.PayloadOneofCase.OrderStatus)
            {
                events.Add(ev.OrderStatus);
            }
        }

        Assert.That(events, Has.Count.EqualTo(3));
        Assert.That(events[0].State, Is.EqualTo(PreparationState.Queued));
        Assert.That(events[1].State, Is.EqualTo(PreparationState.InPreparation));
        Assert.That(events[2].State, Is.EqualTo(PreparationState.InPreparation));
        Assert.That(events[2].Details, Does.Contain("corr-2"));
    }

    [Test]
    public async Task CancelOrderAsync_ActiveTicket_CancelsTokenAndEmitsCancelledStatus()
    {
        const string clientId = "dining-room-1";
        var outbound = Channel.CreateUnbounded<KitchenEvent>();
        queue.RegisterClient(clientId, outbound.Writer);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await queue.EnqueueOrderAsync(
            clientId,
            "corr-3",
            new NewOrder
            {
                OrderId = "ORD-003",
                TableNumber = 3,
                Dishes = { DishNames.Cabillaud }
            },
            cts.Token);

        Assert.That(queue.Reader.TryRead(out var ticket), Is.True);
        Assert.That(ticket, Is.Not.Null);

        using (ticket!)
        {
            var cancelled = await queue.CancelOrderAsync(
                clientId,
                "corr-cancel-3",
                new CancelOrder { OrderId = "ORD-003", Reason = "Guest left" },
                cts.Token);

            Assert.That(cancelled, Is.True);
            Assert.That(ticket.Token.IsCancellationRequested, Is.True);
        }

        var statuses = new List<OrderStatusUpdate>();
        while (outbound.Reader.TryRead(out var ev))
        {
            if (ev.PayloadCase == KitchenEvent.PayloadOneofCase.OrderStatus)
            {
                statuses.Add(ev.OrderStatus);
            }
        }

        Assert.That(statuses, Has.Count.EqualTo(2));
        Assert.That(statuses[1].State, Is.EqualTo(PreparationState.Cancelled));
    }

    [Test]
    public async Task EnqueueOrderAsync_EmptyDishList_RejectsOrder()
    {
        var ex = await Assert.ThrowsAsync<RpcException>(async () =>
            await queue.EnqueueOrderAsync(
                "dining-room-1",
                "corr-empty",
                new NewOrder { OrderId = "ORD-EMPTY" },
                CancellationToken.None));

        Assert.That(ex!.StatusCode, Is.EqualTo(StatusCode.InvalidArgument));
    }

    [Test]
    public async Task EnqueueOrderAsync_UnknownDish_RejectsOrder()
    {
        var ex = await Assert.ThrowsAsync<RpcException>(async () =>
            await queue.EnqueueOrderAsync(
                "dining-room-1",
                "corr-unknown",
                new NewOrder
                {
                    OrderId = "ORD-UNKNOWN",
                    Dishes = { "Dish not in the catalog" }
                },
                CancellationToken.None));

        Assert.That(ex!.StatusCode, Is.EqualTo(StatusCode.InvalidArgument));
    }

    [Test]
    public async Task MarkInPreparationAsync_ExpiredQueuedEntry_UsesCorrelationIdFromTicket()
    {
        const string clientId = "dining-room-1";
        var outbound = Channel.CreateUnbounded<KitchenEvent>();
        queue.RegisterClient(clientId, outbound.Writer);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await queue.EnqueueOrderAsync(
            clientId,
            "corr-expired",
            new NewOrder
            {
                OrderId = "ORD-EXPIRED",
                Dishes = { DishNames.Cabillaud }
            },
            cts.Token);

        Assert.That(queue.Reader.TryRead(out var ticket), Is.True);
        timeProvider.Advance(TimeSpan.FromMinutes(3));
        idempotencyStore.EvictExpired();

        await queue.MarkInPreparationAsync(
            ticket!.ClientId,
            ticket.OrderId,
            ticket.CorrelationId,
            "Cook started",
            cts.Token);

        Assert.That(idempotencyStore.TryGet(ticket.OrderId, out var state), Is.True);
        Assert.That(state.LastCorrelationId, Is.EqualTo("corr-expired"));
        ticket.Dispose();
    }

    [Test]
    public async Task PublishOutOfStockAlertAsync_BroadcastsToAllRegisteredClients()
    {
        var client1 = Channel.CreateUnbounded<KitchenEvent>();
        var client2 = Channel.CreateUnbounded<KitchenEvent>();
        queue.RegisterClient("dining-1", client1.Writer);
        queue.RegisterClient("dining-2", client2.Writer);

        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        await queue.PublishOutOfStockAlertAsync("Truffe noire", [DishNames.RisottoTruffe], cts.Token);

        Assert.That(client1.Reader.TryRead(out var ev1), Is.True);
        Assert.That(client2.Reader.TryRead(out var ev2), Is.True);
        Assert.That(ev1!.OutOfStockAlert.Ingredient, Is.EqualTo("Truffe noire"));
        Assert.That(ev2!.OutOfStockAlert.AffectedDishes, Does.Contain(DishNames.RisottoTruffe));
    }
}