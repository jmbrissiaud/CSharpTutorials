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
    private readonly object lifecycleGate = new();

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

    public void UnregisterClient(string clientId, ChannelWriter<KitchenEvent> writer)
    {
        ((ICollection<KeyValuePair<string, ChannelWriter<KitchenEvent>>>)clients)
            .Remove(new KeyValuePair<string, ChannelWriter<KitchenEvent>>(clientId, writer));
    }

    // Enque orders received from dining room clients for processing by kitchen workers.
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

            idempotency.TryRemove(ticket.OrderId, correlationId);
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
        ActiveTicket? ticket;
        lock (lifecycleGate)
        {
            if (!activeTickets.TryGetValue(cancelOrder.OrderId, out ticket) ||
                !ticket.TryCancel())
            {
                logger.LogInformation(
                    "CancelOrder {OrderId} ignored: not active (CorrelationId={CorrelationId}).",
                    cancelOrder.OrderId,
                    correlationId);
                return false;
            }

            ((ICollection<KeyValuePair<string, ActiveTicket>>)activeTickets)
                .Remove(new KeyValuePair<string, ActiveTicket>(cancelOrder.OrderId, ticket));

            idempotency.Upsert(cancelOrder.OrderId, PreparationState.Cancelled, correlationId, TerminalOrderTtl);
        }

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
    {
        if (!activeTickets.TryGetValue(orderId, out ticket) || !ticket.TryComplete())
        {
            ticket = null;
            return false;
        }

        return ((ICollection<KeyValuePair<string, ActiveTicket>>)activeTickets)
            .Remove(new KeyValuePair<string, ActiveTicket>(orderId, ticket));
    }

    public Task MarkInPreparationAsync(
        string clientId,
        string orderId,
        string correlationId,
        string details,
        CancellationToken ct)
    {
        lock (lifecycleGate)
        {
            if (!activeTickets.TryGetValue(orderId, out var ticket) ||
                !ticket.TryMarkInPreparation())
            {
                return Task.CompletedTask;
            }

            idempotency.Upsert(orderId, PreparationState.InPreparation, correlationId, ActiveOrderTtl);
        }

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

    // Broadcast to all dining room clients that an ingredient is out of stock and which dishes are affected.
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
                catch (ChannelClosedException) { UnregisterClient(clientId, writer); }
            }
        }
    }

    // Publishes the current status of an order to the dining room client that placed it.
    public async Task SendStatusAsync(
        string clientId,
        string orderId,
        PreparationState state,
        string details,
        CancellationToken ct)
    {
        if (!clients.TryGetValue(clientId, out var writer))
        {
            return;
        }

        try
        {
            var kitchenEvent = new KitchenEvent
            {
                OrderStatus = new OrderStatusUpdate
                {
                    OrderId = orderId,
                    State = state,
                    Details = details
                }
            };
            await writer.WriteAsync(kitchenEvent, ct);
        }
        catch (ChannelClosedException)
        {
            UnregisterClient(clientId, writer);
        }
    }
}
