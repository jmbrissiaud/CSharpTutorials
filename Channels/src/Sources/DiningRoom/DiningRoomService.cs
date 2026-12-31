using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.Net;
using Mis.Channels.Protos;

namespace Mis.Channels.DiningRoom;

/// <summary>
/// Dining room background client managing the bidirectional gRPC stream, bounded backpressure,
/// and application-level at-least-once replay via <c>pendingAck</c>.
/// Strict per-order ordering is not guaranteed across reconnects; kitchen-side idempotency protects final state.
/// </summary>
public sealed class DiningRoomService : BackgroundService
{
    private const string ClientId = "dining-room-1";
    private const int MaxTerminalOrders = 10_000;
    private static readonly TimeSpan PendingEntryMaxAge = TimeSpan.FromMinutes(10);

    private readonly ILogger<DiningRoomService> logger;

    #region Grpc client related members
    private readonly KitchenService.KitchenServiceClient client;
    // Used to simulate stream disruptions for testing resilience and reconnect logic.
    private readonly StreamFaultController faultController;
    private readonly BackoffCalculator backoffCalculator = new(
        initialDelay: TimeSpan.FromMilliseconds(500),
        maxDelay: TimeSpan.FromSeconds(10),
        multiplier: 2);
    #endregion

    #region Channels used in dining room
    // Writes to this channel received orders from upstream producers (e.g., UI or API) to be sent to the kitchen.
    private readonly Channel<DiningRoomCommand> outgoing =
        Channel.CreateBounded<DiningRoomCommand>(new BoundedChannelOptions(20)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
            SingleWriter = false
        });

    // Writes to this channel receive order status updates received from the kitchen to downstream consumers (e.g., UI or API).
    private readonly Channel<OrderStatusUpdate> statusUpdates =
        Channel.CreateUnbounded<OrderStatusUpdate>();

    // Writes to this channel receive ingredient out-of-stock alerts received from the kitchen to downstream consumers (e.g., UI or API).
    private readonly Channel<IngredientOutOfStockAlert> alerts =
        Channel.CreateUnbounded<IngredientOutOfStockAlert>();
    #endregion

    #region Tracking order status
    // Tracks unacknowledged orders for at-least-once replay on reconnect (not strict exactly-once).
    private readonly ConcurrentDictionary<string, PendingOrderEntry> pendingAck = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> inFlightOrders = new(StringComparer.Ordinal);
    // Used to compute order full processing time (from SubmitOrderAsync to ReadyAtPass/Cancelled) for backpressure monitoring.
    private readonly ConcurrentDictionary<string, long> submittedTimestamps = new(StringComparer.Ordinal);

    // Tracks orders that already reached a terminal state (ReadyAtPass / Cancelled)
    // to prevent late SendLoopAsync writes or reconnect replays from re-arming pendingAck.
    // Size capped to MaxTerminalOrders to avoid unbounded memory growth.
    private readonly ConcurrentDictionary<string, DateTimeOffset> terminalOrders = new(StringComparer.Ordinal);
    // Queue to manage the order of terminal orders for eviction when the size exceeds MaxTerminalOrders.
    private readonly ConcurrentQueue<string> terminalOrderQueue = new();
    #endregion

    #region Metrics tracking
    public class Metrics
    {
        public long BackpressureEvents { get; set; }
        public double BackpressureTotalMs { get; set; }
        public int InFlightOrdersCount { get; set; }
        public int PendingAckCount { get; set; }
    }

    private long backpressureEvents;
    private long backpressureTotalTicks;
    #endregion

    private volatile bool shuttingDown;

    public DiningRoomService(
        KitchenService.KitchenServiceClient client,
        StreamFaultController faultController,
        ILogger<DiningRoomService> logger)
    {
        this.client = client;
        this.faultController = faultController;
        this.logger = logger;
    }

    #region Public API for external consumers
    public ChannelReader<OrderStatusUpdate> StatusUpdates => statusUpdates.Reader;
    public ChannelReader<IngredientOutOfStockAlert> Alerts => alerts.Reader;

    // Entry point to inject new orders into the outgoing stream.
    // This method will block if the outgoing channel is full, providing backpressure to upstream producers.
    public async ValueTask SubmitOrderAsync(NewOrder order, CancellationToken ct = default)
    {
        var startTs = Stopwatch.GetTimestamp();
        submittedTimestamps.TryAdd(order.OrderId, startTs);

        if (!terminalOrders.ContainsKey(order.OrderId))
        {
            inFlightOrders.TryAdd(order.OrderId, 0);
        }

        try
        {
            await outgoing.Writer.WriteAsync(DiningRoomCommand.FromOrder(order), ct);
        }
        catch
        {
            if (!pendingAck.ContainsKey(order.OrderId))
            {
                inFlightOrders.TryRemove(order.OrderId, out _);
                submittedTimestamps.TryRemove(order.OrderId, out _);
            }

            throw;
        }

        var elapsedTicks = Stopwatch.GetTimestamp() - startTs;
        var elapsedMs = elapsedTicks * 1000.0 / Stopwatch.Frequency;
        if (elapsedMs > 2)
        {
            Interlocked.Increment(ref backpressureEvents);
            Interlocked.Add(ref backpressureTotalTicks, elapsedTicks);
            logger.LogInformation(
                "SubmitOrderAsync backpressure on {OrderId}: waited {ElapsedMs:F1} ms (outgoing/stream).",
                order.OrderId,
                elapsedMs);
        }
    }

    public ValueTask CancelOrderAsync(CancelOrder cancel, CancellationToken ct = default)
        => outgoing.Writer.WriteAsync(DiningRoomCommand.FromCancel(cancel), ct);

    // Closes the restaurant service gracefully, signaling no more orders will be sent to the kitchen and allowing the background service to complete.
    // Gracefully complete the outgoing channel to signal no more orders will be sent.
    // This allows the background service to finish processing any remaining orders and exit cleanly.
    public ValueTask CompleteOutgoingAsync()
    {
        shuttingDown = true;
        outgoing.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    // Kitchen confirmed the reception of the order and will process it.
    public void AcknowledgeOrder(string orderId)
    {
        RecordTerminalOrder(orderId);
        pendingAck.TryRemove(orderId, out _);
        inFlightOrders.TryRemove(orderId, out _);
        submittedTimestamps.TryRemove(orderId, out _);
    }

    public Metrics GetMetrics()
    {
        return new Metrics
        {
            BackpressureEvents = Volatile.Read(ref backpressureEvents),
            BackpressureTotalMs = Volatile.Read(ref backpressureTotalTicks) * 1000.0 / Stopwatch.Frequency,
            InFlightOrdersCount = inFlightOrders.Count,
            PendingAckCount = pendingAck.Count
        };
    }

    public bool IsPendingAck(string orderId)
        => pendingAck.ContainsKey(orderId);
    #endregion

    #region BackgroundService implementation
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var attempt = 0;

        try
        {
            // Main loop to maintain the gRPC stream session, handling reconnects and backoff.
            while (!stoppingToken.IsCancellationRequested && !shuttingDown)
            {
                try
                {
                    PurgeStalePendingEntries();
                    await RunSessionAsync(stoppingToken);
                    attempt = 0;
                    if (shuttingDown)
                    {
                        break;
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested || shuttingDown)
                {
                    break;
                }
                catch (RpcException ex) when ((stoppingToken.IsCancellationRequested || shuttingDown) &&
                                              ex.StatusCode is StatusCode.Cancelled or StatusCode.Unavailable)
                {
                    break;
                }
                catch (RpcException ex) when (!stoppingToken.IsCancellationRequested &&
                                              !shuttingDown &&
                                              (IsTransient(ex.StatusCode) ||
                                               (ex.StatusCode == StatusCode.Cancelled &&
                                                faultController.DisconnectToken.IsCancellationRequested)))
                {
                    attempt++;
                    var delay = backoffCalculator.GetDelay(attempt);
                    logger.LogWarning(
                        ex,
                        "gRPC stream lost ({StatusCode}). Reconnecting in {DelayMs} ms (attempt {Attempt}).",
                        ex.StatusCode,
                        delay.TotalMilliseconds,
                        attempt);

                    await Task.Delay(delay, stoppingToken);
                }
            }
        }
        finally
        {
            statusUpdates.Writer.TryComplete();
            alerts.Writer.TryComplete();
        }
    }

    private void RecordTerminalOrder(string orderId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (terminalOrders.TryAdd(orderId, now))
        {
            terminalOrderQueue.Enqueue(orderId);
        }
        else
        {
            terminalOrders[orderId] = now;
        }

        while (terminalOrders.Count > MaxTerminalOrders && terminalOrderQueue.TryDequeue(out var oldestId))
        {
            terminalOrders.TryRemove(oldestId, out _);
        }
    }

    private void PurgeStalePendingEntries()
    {
        var now = DateTimeOffset.UtcNow;
        var cutoff = now - PendingEntryMaxAge;

        foreach (var (orderId, entry) in pendingAck)
        {
            if (entry.EnqueuedAt <= cutoff && pendingAck.TryRemove(orderId, out _))
            {
                inFlightOrders.TryRemove(orderId, out _);
                submittedTimestamps.TryRemove(orderId, out _);
            }
        }

        foreach (var (orderId, completedAt) in terminalOrders)
        {
            if (completedAt <= cutoff)
            {
                terminalOrders.TryRemove(orderId, out _);
            }
        }
    }

    private async Task RunSessionAsync(CancellationToken stoppingToken)
    {
        var headers = new Metadata { { "x-client-id", ClientId } };
        using var sessionCts = CancellationTokenSource.CreateLinkedTokenSource(
            stoppingToken,
            faultController.DisconnectToken);

        using var call = client.ServiceStream(headers, cancellationToken: sessionCts.Token);

        // On reconnect, replay any pending orders that were not acknowledged by the kitchen.
        var replayed = 0;
        foreach (var entry in pendingAck.Values)
        {
            if (terminalOrders.ContainsKey(entry.Order.OrderId) || !pendingAck.ContainsKey(entry.Order.OrderId))
            {
                pendingAck.TryRemove(entry.Order.OrderId, out _);
                continue;
            }

            replayed++;
            var replayCorrelationId = Guid.NewGuid().ToString("N");
            logger.LogWarning(
                "Replaying unacknowledged order {OrderId} on reconnect (CorrelationId={CorrelationId}).",
                entry.Order.OrderId,
                replayCorrelationId);

            sessionCts.Token.ThrowIfCancellationRequested();
            await call.RequestStream.WriteAsync(
                new DiningRoomMessage
                {
                    CorrelationId = replayCorrelationId,
                    NewOrder = entry.Order
                });
        }

        if (replayed > 0)
        {
            logger.LogInformation("Replayed {Count} pending order(s) after reconnect.", replayed);
        }

        // Send to the kitchen
        var sendTask = SendLoopAsync(call.RequestStream, sessionCts.Token);
        // Receive from the kitchen
        var receiveTask = ReceiveLoopAsync(call.ResponseStream, sessionCts.Token);

        var completed = await Task.WhenAny(sendTask, receiveTask);
        if (!stoppingToken.IsCancellationRequested && !shuttingDown)
        {
            await sessionCts.CancelAsync();
        }

        try
        {
            await Task.WhenAll(sendTask, receiveTask);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested || shuttingDown)
        {
            return;
        }
        catch (RpcException ex) when ((stoppingToken.IsCancellationRequested || shuttingDown) &&
                                      ex.StatusCode is StatusCode.Cancelled or StatusCode.Unavailable)
        {
            return;
        }
        catch (OperationCanceledException) when (faultController.DisconnectToken.IsCancellationRequested)
        {
            throw new RpcException(new Status(StatusCode.Cancelled, faultController.LastReason));
        }
        catch (OperationCanceledException)
        {
            if (completed.IsFaulted)
            {
                await completed;
            }
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled &&
                                      faultController.DisconnectToken.IsCancellationRequested)
        {
            throw new RpcException(new Status(StatusCode.Cancelled, faultController.LastReason));
        }
    }

    private async Task SendLoopAsync(
        IClientStreamWriter<DiningRoomMessage> requestStream,
        CancellationToken ct)
    {
        try
        {
            await foreach (var cmd in outgoing.Reader.ReadAllAsync(ct))
            {
                if (cmd.NewOrder is not null)
                {
                    if (terminalOrders.ContainsKey(cmd.NewOrder.OrderId))
                    {
                        continue;
                    }

                    pendingAck.TryAdd(
                        cmd.NewOrder.OrderId,
                        new PendingOrderEntry(cmd.NewOrder, DateTimeOffset.UtcNow));
                }

                var msg = ToMessage(cmd);
                logger.LogDebug(
                    "Sending {PayloadCase} (CorrelationId={CorrelationId}).",
                    msg.PayloadCase,
                    msg.CorrelationId);

                ct.ThrowIfCancellationRequested();
                await requestStream.WriteAsync(msg);
            }
        }
        finally
        {
            try { await requestStream.CompleteAsync(); }
            catch (Exception) { }
        }
    }

    private async Task ReceiveLoopAsync(
        IAsyncStreamReader<KitchenEvent> responseStream,
        CancellationToken ct)
    {
        try
        {
            await foreach (var ev in responseStream.ReadAllAsync(ct))
            {
                switch (ev.PayloadCase)
                {
                    case KitchenEvent.PayloadOneofCase.OrderStatus:
                        var status = ev.OrderStatus;
                        await statusUpdates.Writer.WriteAsync(status, ct);

                        if (status.State is PreparationState.ReadyAtPass or PreparationState.Cancelled)
                        {
                            AcknowledgeOrder(status.OrderId);

                            if (submittedTimestamps.TryRemove(status.OrderId, out var startTs))
                            {
                                var totalMs = Stopwatch.GetElapsedTime(startTs).TotalMilliseconds;
                                if (totalMs > 1500)
                                {
                                    logger.LogInformation(
                                        "Order {OrderId} drained in {TotalMs:F0} ms (state={State}).",
                                        status.OrderId,
                                        totalMs,
                                        status.State);
                                }
                            }
                        }
                        break;

                    case KitchenEvent.PayloadOneofCase.OutOfStockAlert:
                        await alerts.Writer.WriteAsync(ev.OutOfStockAlert, ct);
                        break;
                }
            }
        }
        catch (RpcException ex) when ((ct.IsCancellationRequested || shuttingDown) &&
                                      ex.StatusCode is StatusCode.Cancelled or StatusCode.Unavailable)
        {
        }
    }
    #endregion

    // From functional object model to gRPC technicalmessage
    private static DiningRoomMessage ToMessage(DiningRoomCommand cmd)
    {
        var correlationId = Guid.NewGuid().ToString("N");

        return cmd.NewOrder is not null
            ? new DiningRoomMessage { CorrelationId = correlationId, NewOrder = cmd.NewOrder }
            : new DiningRoomMessage { CorrelationId = correlationId, CancelOrder = cmd.CancelOrder! };
    }

    private static bool IsTransient(StatusCode code) => code is
        StatusCode.Unavailable or
        StatusCode.DeadlineExceeded or
        StatusCode.Internal or
        StatusCode.ResourceExhausted;

    private sealed record DiningRoomCommand(NewOrder? NewOrder, CancelOrder? CancelOrder)
    {
        public static DiningRoomCommand FromOrder(NewOrder order) => new(order, null);
        public static DiningRoomCommand FromCancel(CancelOrder cancel) => new(null, cancel);
    }

    private sealed record PendingOrderEntry(NewOrder Order, DateTimeOffset EnqueuedAt);
}
