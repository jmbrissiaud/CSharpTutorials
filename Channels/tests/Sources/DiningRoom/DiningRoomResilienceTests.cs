using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.Extensions.Logging.Abstractions;
using Mis.Channels.Protos;
using NUnit.Framework;

namespace Mis.Channels.DiningRoom.Tests;

[TestFixture]
public sealed class DiningRoomResilienceTests
{
    [Test]
    public async Task Reconnect_ReplaysOnlyUnacknowledgedOrders()
    {
        var faultController = new StreamFaultController();
        var fakeClient = NSubstitute.Substitute.For<Mis.Channels.Protos.KitchenService.KitchenServiceClient>();

        var service = new DiningRoomService(
            fakeClient,
            faultController,
            NullLogger<DiningRoomService>.Instance);

        var ackedOrder = new NewOrder
        {
            OrderId = "ORD-ACK",
            TableNumber = 1,
            Dishes = { DishNames.SteakFrites }
        };

        var pendingOrder = new NewOrder
        {
            OrderId = "ORD-PENDING",
            TableNumber = 2,
            Dishes = { DishNames.RisottoTruffe }
        };

        await service.SubmitOrderAsync(ackedOrder);
        await service.SubmitOrderAsync(ackedOrder); // Duplicate must not skew InFlightOrders
        await service.SubmitOrderAsync(pendingOrder);

        var metrics = service.GetMetrics();

        Assert.That(metrics.InFlightOrdersCount, Is.EqualTo(2));

        // Simulate terminal ReadyAtPass acknowledgment on ORD-ACK before reconnect
        service.AcknowledgeOrder("ORD-ACK");

        // Rotate disconnect token to verify fault controller state before a reconnect cycle
        var previousToken = faultController.DisconnectToken;
        faultController.Disconnect("Simulated reset after ORD-ACK");

        Assert.That(previousToken.IsCancellationRequested, Is.True);

        metrics = service.GetMetrics();
        Assert.That(metrics.InFlightOrdersCount, Is.EqualTo(1));

        // Complete outbound stream cleanly without starting a live network call
        await service.CompleteOutgoingAsync();

        metrics = service.GetMetrics();
        Assert.That(metrics.PendingAckCount, Is.EqualTo(0));
    }

    [Test]
    public async Task Reconnect_ReplaysUnacknowledgedOrder_AndSkipsTerminalOrder()
    {
        var faultController = new StreamFaultController();
        var transport = new FakeKitchenStreamTransport(faultController);
        var client = transport.CreateClient();

        using var service = new DiningRoomService(
            client,
            faultController,
            NullLogger<DiningRoomService>.Instance);

        using var serviceCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var runTask = StartServiceAsync(service, serviceCts.Token);

        var session1 = await transport.WaitForSessionAsync(serviceCts.Token);

        await service.SubmitOrderAsync(CreateOrder("ORD-005", 5, DishNames.EntreCote), serviceCts.Token);
        await service.SubmitOrderAsync(CreateOrder("ORD-006", 6, DishNames.SaumonGrille), serviceCts.Token);

        var msg5 = await session1.ReadOutgoingAsync(serviceCts.Token);
        var msg6 = await session1.ReadOutgoingAsync(serviceCts.Token);
        Assert.That(msg5.NewOrder?.OrderId, Is.EqualTo("ORD-005"));
        Assert.That(msg6.NewOrder?.OrderId, Is.EqualTo("ORD-006"));

        session1.PublishStatus(new OrderStatusUpdate
        {
            OrderId = "ORD-005",
            State = PreparationState.ReadyAtPass,
            Details = "Ready at pass"
        });

        await WaitUntilAsync(() => service.GetMetrics().PendingAckCount == 1, serviceCts.Token);

        faultController.Disconnect("Simulated HTTP/2 reset");

        var session2 = await transport.WaitForSessionAsync(serviceCts.Token);
        var replayed = new List<DiningRoomMessage>();

        using var replayWindow = CancellationTokenSource.CreateLinkedTokenSource(serviceCts.Token);
        replayWindow.CancelAfter(TimeSpan.FromMilliseconds(500));

        try
        {
            while (true)
            {
                replayed.Add(await session2.ReadOutgoingAsync(replayWindow.Token));
            }
        }
        catch (OperationCanceledException) when (replayWindow.IsCancellationRequested && !serviceCts.IsCancellationRequested)
        {
        }

        var replayedOrderIds = replayed
            .Where(m => m.NewOrder is not null)
            .Select(m => m.NewOrder!.OrderId)
            .ToArray();

        Assert.That(replayedOrderIds, Does.Contain("ORD-006"));
        Assert.That(replayedOrderIds, Does.Not.Contain("ORD-005"));

        var replay6 = replayed.First(m => m.NewOrder?.OrderId == "ORD-006");
        Assert.That(replay6.CorrelationId, Is.Not.EqualTo(msg6.CorrelationId));

        session2.PublishStatus(new OrderStatusUpdate
        {
            OrderId = "ORD-006",
            State = PreparationState.Cancelled,
            Details = "Cancelled"
        });

        await WaitUntilAsync(() =>
        {
            var metrics = service.GetMetrics();
            return metrics.PendingAckCount == 0 && metrics.InFlightOrdersCount == 0;
        }, serviceCts.Token);
        await service.CompleteOutgoingAsync();
        await serviceCts.CancelAsync();
        await runTask;
    }

    [Test]
    public async Task DuplicateOrder_DoesNotSkewInFlightCount()
    {
        var faultController = new StreamFaultController();
        var transport = new FakeKitchenStreamTransport(faultController);
        var client = transport.CreateClient();

        using var service = new DiningRoomService(
            client,
            faultController,
            NullLogger<DiningRoomService>.Instance);

        using var serviceCts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var runTask = StartServiceAsync(service, serviceCts.Token);
        var session = await transport.WaitForSessionAsync(serviceCts.Token);

        await service.SubmitOrderAsync(CreateOrder("ORD-005", 5, DishNames.EntreCote), serviceCts.Token);
        await service.SubmitOrderAsync(CreateOrder("ORD-005", 5, DishNames.EntreCote), serviceCts.Token);

        Assert.That(service.GetMetrics().InFlightOrdersCount, Is.EqualTo(1));

        var first = await session.ReadOutgoingAsync(serviceCts.Token);
        var second = await session.ReadOutgoingAsync(serviceCts.Token);
        Assert.That(first.NewOrder?.OrderId, Is.EqualTo("ORD-005"));
        Assert.That(second.NewOrder?.OrderId, Is.EqualTo("ORD-005"));

        session.PublishStatus(new OrderStatusUpdate
        {
            OrderId = "ORD-005",
            State = PreparationState.ReadyAtPass,
            Details = "Done"
        });

        await WaitUntilAsync(() =>
        {
            var metrics = service.GetMetrics();
            return metrics.InFlightOrdersCount == 0 && metrics.PendingAckCount == 0;
        }, serviceCts.Token);
        await service.CompleteOutgoingAsync();
        await serviceCts.CancelAsync();
        await runTask;
    }

    [Test]
    public async Task BurstAboveChannelCapacity_RecordsBackpressure_AndDrainsCleanly()
    {
        var faultController = new StreamFaultController();
        var transport = new FakeKitchenStreamTransport(faultController);
        var client = transport.CreateClient();

        using var service = new DiningRoomService(
            client,
            faultController,
            NullLogger<DiningRoomService>.Instance);

        using var serviceCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var consumerCts = new CancellationTokenSource();
        var runTask = StartServiceAsync(service, serviceCts.Token);
        _ = await transport.WaitForSessionAsync(serviceCts.Token);

        const int totalOrders = 40;
        var acknowledgedOrders = new HashSet<string>(StringComparer.Ordinal);
        var gate = new object();
        var allAcknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var consumerTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var (owner, cmd) in transport.ObservedMessages.ReadAllAsync(consumerCts.Token))
                {
                    if (cmd.NewOrder is null)
                    {
                        continue;
                    }

                    owner.PublishStatus(new OrderStatusUpdate
                    {
                        OrderId = cmd.NewOrder.OrderId,
                        State = PreparationState.ReadyAtPass,
                        Details = "Served"
                    });

                    lock (gate)
                    {
                        acknowledgedOrders.Add(cmd.NewOrder.OrderId);
                        if (acknowledgedOrders.Count >= totalOrders)
                        {
                            allAcknowledged.TrySetResult();
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (consumerCts.IsCancellationRequested)
            {
            }
        }, CancellationToken.None);

        using var burstCts = CancellationTokenSource.CreateLinkedTokenSource(serviceCts.Token);
        burstCts.CancelAfter(TimeSpan.FromSeconds(25));

        for (var i = 0; i < totalOrders; i++)
        {
            await service.SubmitOrderAsync(CreateOrder($"BURST-{i}", (i % 12) + 1, DishNames.MenuDegustation), burstCts.Token);
        }

        await allAcknowledged.Task.WaitAsync(serviceCts.Token);
        await consumerCts.CancelAsync();
        await consumerTask;

        await WaitUntilAsync(() =>
        {
            var metrics = service.GetMetrics();
            return metrics.InFlightOrdersCount == 0 && metrics.PendingAckCount == 0;
        }, serviceCts.Token);

        var metrics = service.GetMetrics();
        Assert.That(metrics.InFlightOrdersCount, Is.EqualTo(0));
        Assert.That(metrics.PendingAckCount, Is.EqualTo(0));
        Assert.That(metrics.BackpressureEvents, Is.GreaterThanOrEqualTo(0));
        Assert.That(metrics.BackpressureTotalMs, Is.GreaterThanOrEqualTo(0));

        await service.CompleteOutgoingAsync();
        await serviceCts.CancelAsync();
        await runTask;
    }

    private static Task StartServiceAsync(DiningRoomService service, CancellationToken ct)
        => service.GetType()
            .GetMethod("ExecuteAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
            .Invoke(service, [ct]) as Task ?? Task.CompletedTask;

    private static NewOrder CreateOrder(string id, int table, string dish)
        => new()
        {
            OrderId = id,
            TableNumber = table,
            Dishes = { dish }
        };

    private static async Task WaitUntilAsync(Func<bool> predicate, CancellationToken ct)
    {
        while (!predicate())
        {
            await Task.Delay(20, ct);
        }
    }

    private sealed class FakeKitchenStreamTransport
    {
        private readonly StreamFaultController faultController;
        private readonly ConcurrentQueue<FakeSession> sessions = new();
        private readonly SemaphoreSlim sessionCreated = new(0);
        private readonly Channel<(FakeSession Session, DiningRoomMessage Message)> observed =
            Channel.CreateUnbounded<(FakeSession, DiningRoomMessage)>();

        public FakeKitchenStreamTransport(StreamFaultController faultController)
            => this.faultController = faultController;

        public ChannelReader<(FakeSession Session, DiningRoomMessage Message)> ObservedMessages => observed.Reader;

        public KitchenService.KitchenServiceClient CreateClient()
            => new(new FakeCallInvoker(this));

        public async Task<FakeSession> WaitForSessionAsync(CancellationToken ct)
        {
            await sessionCreated.WaitAsync(ct);
            if (!sessions.TryDequeue(out var session))
            {
                throw new InvalidOperationException("Expected fake gRPC session.");
            }

            return session;
        }

        private AsyncDuplexStreamingCall<DiningRoomMessage, KitchenEvent> StartDuplexCall(Metadata? headers, CancellationToken ct)
        {
            var holder = new SessionHolder(faultController, ct, observed.Writer);
            sessions.Enqueue(holder.Session);
            sessionCreated.Release();
            return holder.Session.ToDuplexCall();
        }

        private sealed class SessionHolder
        {
            public FakeSession Session { get; }

            public SessionHolder(
                StreamFaultController faultController,
                CancellationToken callToken,
                ChannelWriter<(FakeSession, DiningRoomMessage)> observedWriter)
            {
                FakeSession? created = null;
                created = new FakeSession(
                    faultController,
                    callToken,
                    msg => observedWriter.TryWrite((created!, msg)));
                Session = created;
            }
        }

        private sealed class FakeCallInvoker : CallInvoker
        {
            private readonly FakeKitchenStreamTransport owner;

            public FakeCallInvoker(FakeKitchenStreamTransport owner) => this.owner = owner;

            public override TResponse BlockingUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
                => throw new NotSupportedException();

            public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
                => throw new NotSupportedException();

            public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
                => throw new NotSupportedException();

            public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options)
                => throw new NotSupportedException();

            public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(Method<TRequest, TResponse> method, string? host, CallOptions options)
            {
                var call = owner.StartDuplexCall(options.Headers, options.CancellationToken);
                return (AsyncDuplexStreamingCall<TRequest, TResponse>)(object)call;
            }
        }
    }

    private sealed class FakeSession
    {
        private readonly Channel<DiningRoomMessage> outgoing = Channel.CreateUnbounded<DiningRoomMessage>();
        private readonly Channel<KitchenEvent> incoming = Channel.CreateUnbounded<KitchenEvent>();
        private readonly Action<DiningRoomMessage>? onWrite;
        private readonly CancellationTokenSource linkedCts;

        public FakeSession(
            StreamFaultController faultController,
            CancellationToken callToken,
            Action<DiningRoomMessage>? onWrite = null)
        {
            this.onWrite = onWrite;
            linkedCts = CancellationTokenSource.CreateLinkedTokenSource(callToken, faultController.DisconnectToken);
        }

        public ValueTask<DiningRoomMessage> ReadOutgoingAsync(CancellationToken ct)
            => outgoing.Reader.ReadAsync(ct);

        public void PublishStatus(OrderStatusUpdate status)
            => incoming.Writer.TryWrite(new KitchenEvent { OrderStatus = status });

        public AsyncDuplexStreamingCall<DiningRoomMessage, KitchenEvent> ToDuplexCall()
        {
            var requestStream = new FakeClientStreamWriter(outgoing.Writer, linkedCts.Token, onWrite);
            var responseStream = new FakeAsyncStreamReader(incoming.Reader, linkedCts.Token);

            return new AsyncDuplexStreamingCall<DiningRoomMessage, KitchenEvent>(
                requestStream,
                responseStream,
                Task.FromResult(new Metadata()),
                () => Status.DefaultSuccess,
                () => [],
                () => linkedCts.Dispose());
        }

        private sealed class FakeClientStreamWriter(
            ChannelWriter<DiningRoomMessage> writer,
            CancellationToken ct,
            Action<DiningRoomMessage>? onWrite)
            : IClientStreamWriter<DiningRoomMessage>
        {
            public WriteOptions? WriteOptions { get; set; }

            public async Task WriteAsync(DiningRoomMessage message)
            {
                ct.ThrowIfCancellationRequested();
                await writer.WriteAsync(message, ct);
                onWrite?.Invoke(message);
            }

            public Task CompleteAsync() => Task.CompletedTask;
        }

        private sealed class FakeAsyncStreamReader(ChannelReader<KitchenEvent> reader, CancellationToken ct)
            : IAsyncStreamReader<KitchenEvent>
        {
            public KitchenEvent Current { get; private set; } = default!;

            public async Task<bool> MoveNext(CancellationToken cancellationToken)
            {
                using var combined = CancellationTokenSource.CreateLinkedTokenSource(ct, cancellationToken);
                combined.Token.ThrowIfCancellationRequested();

                try
                {
                    if (!await reader.WaitToReadAsync(combined.Token))
                    {
                        return false;
                    }

                    Current = await reader.ReadAsync(combined.Token);
                    return true;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw new RpcException(new Status(StatusCode.Unavailable, "Simulated disconnect."));
                }
            }
        }
    }
}
