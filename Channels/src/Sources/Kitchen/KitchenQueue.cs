using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Mis.Cache;
using Mis.Channels.Protos;

namespace Mis.Channels.Kitchen;

public sealed class KitchenQueue
{
    private const int KitchenQueueCapacity = 10;
    private static readonly TimeSpan ActiveOrderTtl = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan TerminalOrderTtl = TimeSpan.FromMinutes(30);

    private readonly Channel<ActiveTicket> orderQueue;
    private readonly ConcurrentDictionary<string, ChannelWriter<KitchenEvent>> clients = new();
    private readonly ConcurrentDictionary<string, ActiveTicket> activeTickets = new();
    private readonly IWorkflowStepTracker<string, PreparationState> idempotency;
    private readonly ILogger<KitchenQueue> logger;

    public KitchenQueue(ILogger<KitchenQueue> logger, IWorkflowStepTracker<string, PreparationState>? idempotency = null)
    {
        this.logger = logger;
        this.idempotency = idempotency ?? new BoundedLruWorkflowStepTracker<string, PreparationState>();
        orderQueue = Channel.CreateBounded<ActiveTicket>(
            new BoundedChannelOptions(KitchenQueueCapacity)
            {
                FullMode = BoundedChannelFullMode.Wait,
                SingleReader = false,
                SingleWriter = false
            });
    }

    public ChannelReader<ActiveTicket> Reader => orderQueue.Reader;

    public void Complete() => orderQueue.Writer.TryComplete();

    public void RegisterClient(string clientId, ChannelWriter<KitchenEvent> writer)
        => clients[clientId] = writer;

    public void UnregisterClient(string clientId)
        => clients.TryRemove(clientId, out _);

    public async Task EnqueueOrderAsync(
        string clientId,
        string correlationId,
        NewOrder order,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(correlationId))
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "Correlation ID is required."));
        }

        var idempotencyKey = string.IsNullOrWhiteSpace(order.OrderId)
            ? $"corr:{correlationId}"
            : order.OrderId;

        if (idempotency.TryGet(idempotencyKey, out var existing))
        {
            logger.LogInformation(
                "Duplicate order {OrderId} (CorrelationId={CorrelationId}, PreviousCorrelationId={PreviousCorrelationId}), replaying state {State}.",
                idempotencyKey,
                correlationId,
                existing.LastCorrelationId,
                existing.Step);

            await SendStatusAsync(
                clientId,
                idempotencyKey,
                existing.Step,
                $"Duplicate order ignored (CorrelationId={correlationId})",
                ct);
            return;
        }

        if (order.Dishes.Count == 0)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, "An order must contain at least one dish."));
        }

        foreach (var dish in order.Dishes)
        {
            if (!DishCatalog.TryGetPreparationDuration(dish, out _))
            {
                throw new RpcException(new Status(StatusCode.InvalidArgument, $"Unknown dish '{dish}'."));
            }
        }

        var ticket = new ActiveTicket(idempotencyKey, clientId, correlationId, order.TableNumber, order.Dishes.ToArray());
        activeTickets[ticket.OrderId] = ticket;
        idempotency.Upsert(ticket.OrderId, PreparationState.Queued, correlationId, ActiveOrderTtl);

        logger.LogInformation(
            "Enqueueing order {OrderId} for table {TableNumber} (CorrelationId={CorrelationId}).",
            ticket.OrderId,
            ticket.TableNumber,
            correlationId);

        try
        {
            // Local backpressure: waits when the kitchen queue is full.
            await orderQueue.Writer.WriteAsync(ticket, ct);
        }
        catch
        {
            // Roll back tracking and dispose the ticket if enqueueing fails or is cancelled.
            if (activeTickets.TryGetValue(ticket.OrderId, out var current) && ReferenceEquals(current, ticket))
            {
                activeTickets.TryRemove(ticket.OrderId, out _);
            }

            ticket.Dispose();
            throw;
        }

        await SendStatusAsync(
            clientId,
            ticket.OrderId,
            PreparationState.Queued,
            $"Queued for table {ticket.TableNumber} (CorrelationId={correlationId})",
            ct);
    }

    public async Task<bool> CancelOrderAsync(
        string clientId,
        string correlationId,
        CancelOrder cancelOrder,
        CancellationToken ct)
    {
        if (!activeTickets.TryRemove(cancelOrder.OrderId, out var ticket))
        {
            logger.LogInformation(
                "CancelOrder {OrderId} ignored: not active (CorrelationId={CorrelationId}).",
                cancelOrder.OrderId,
                correlationId);
            return false;
        }

        ticket.Cancel();
        idempotency.Upsert(cancelOrder.OrderId, PreparationState.Cancelled, correlationId, TerminalOrderTtl);

        logger.LogInformation(
            "Cancelled order {OrderId} (CorrelationId={CorrelationId}).",
            cancelOrder.OrderId,
            correlationId);

        await SendStatusAsync(
            clientId,
            cancelOrder.OrderId,
            PreparationState.Cancelled,
            string.IsNullOrWhiteSpace(cancelOrder.Reason)
                ? $"Cancelled by dining room (CorrelationId={correlationId})"
                : $"{cancelOrder.Reason} (CorrelationId={correlationId})",
            ct);

        return true;
    }

    public bool TryCompleteTicket(string orderId, out ActiveTicket? ticket)
        => activeTickets.TryRemove(orderId, out ticket);

    public Task MarkInPreparationAsync(
        string clientId,
        string orderId,
        string correlationId,
        string details,
        CancellationToken ct)
    {
        idempotency.Upsert(orderId, PreparationState.InPreparation, correlationId, ActiveOrderTtl);
        return SendStatusAsync(clientId, orderId, PreparationState.InPreparation, details, ct);
    }

    public Task MarkReadyAtPassAsync(
        string clientId,
        string orderId,
        string correlationId,
        string details,
        CancellationToken ct)
    {
        idempotency.Upsert(orderId, PreparationState.ReadyAtPass, correlationId, TerminalOrderTtl);
        return SendStatusAsync(clientId, orderId, PreparationState.ReadyAtPass, details, ct);
    }

    public async Task PublishOutOfStockAlertAsync(
        string ingredient,
        IEnumerable<string> affectedDishes,
        CancellationToken ct)
    {
        var alertEvent = new KitchenEvent
        {
            OutOfStockAlert = new IngredientOutOfStockAlert
            {
                Ingredient = ingredient,
                AffectedDishes = { affectedDishes }
            }
        };

        foreach (var (clientId, writer) in clients)
        {
            if (!writer.TryWrite(alertEvent))
            {
                try { await writer.WriteAsync(alertEvent, ct); }
                catch (ChannelClosedException) { clients.TryRemove(clientId, out _); }
            }
        }
    }

    public Task SendStatusAsync(
        string clientId,
        string orderId,
        PreparationState state,
        string details,
        CancellationToken ct)
        => SendToClientAsync(
            clientId,
            new KitchenEvent
            {
                OrderStatus = new OrderStatusUpdate
                {
                    OrderId = orderId,
                    State = state,
                    Details = details
                }
            },
            ct);

    private async Task SendToClientAsync(string clientId, KitchenEvent kitchenEvent, CancellationToken ct)
    {
        if (!clients.TryGetValue(clientId, out var writer))
        {
            return;
        }

        try
        {
            await writer.WriteAsync(kitchenEvent, ct);
        }
        catch (ChannelClosedException)
        {
            clients.TryRemove(clientId, out _);
        }
    }
}