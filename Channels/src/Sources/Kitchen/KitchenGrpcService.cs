using System;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.Extensions.Logging;
using Mis.Channels.Protos;

namespace Mis.Channels.Kitchen;

/// <summary>
/// Bidirectional gRPC endpoint bridging dining room commands and kitchen event streams.
/// </summary>
public sealed class KitchenGrpcService : KitchenService.KitchenServiceBase
{
    private readonly KitchenQueue queue;
    private readonly ILogger<KitchenGrpcService> logger;

    public KitchenGrpcService(KitchenQueue queue, ILogger<KitchenGrpcService> logger)
    {
        this.queue = queue;
        this.logger = logger;
    }

    public override async Task ServiceStream(
        IAsyncStreamReader<DiningRoomMessage> requestStream,
        IServerStreamWriter<KitchenEvent> responseStream,
        ServerCallContext context)
    {
        var clientId = context.RequestHeaders.GetValue("x-client-id") ?? $"client-{context.Peer}";
        var outbound = Channel.CreateUnbounded<KitchenEvent>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

        // Register dining room incoming client
        queue.RegisterClient(clientId, outbound.Writer);

        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(context.CancellationToken);
        var ct = linkedCts.Token;

        // Send to dining room kitchen published events
        var writerTask = Task.Run(async () =>
        {
            try
            {
                await foreach (var kitchenEvent in outbound.Reader.ReadAllAsync(ct))
                {
                    await responseStream.WriteAsync(kitchenEvent, ct);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (IOException) when (ct.IsCancellationRequested)
            {
            }
        }, CancellationToken.None);

        try
        {
            // Receive all orders from dining room and enqueue them for processing by kitchen workers
            await foreach (var message in requestStream.ReadAllAsync(ct))
            {
                switch (message.PayloadCase)
                {
                    case DiningRoomMessage.PayloadOneofCase.NewOrder:
                        await queue.EnqueueOrderAsync(clientId, message.CorrelationId, message.NewOrder, ct);
                        break;

                    case DiningRoomMessage.PayloadOneofCase.CancelOrder:
                        await queue.CancelOrderAsync(clientId, message.CorrelationId, message.CancelOrder, ct);
                        break;
                }
            }
        }
        // Only absorb cancellations/aborts tied to call or host shutdown; let business faults surface.
        catch (OperationCanceledException) when (context.CancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("ServiceStream cancelled for {ClientId} during shutdown.", clientId);
        }
        catch (IOException ex) when (context.CancellationToken.IsCancellationRequested)
        {
            logger.LogInformation(ex, "ServiceStream aborted for {ClientId} during shutdown.", clientId);
        }
        catch (RpcException ex) when (context.CancellationToken.IsCancellationRequested &&
                                      ex.StatusCode is StatusCode.Cancelled or StatusCode.Unavailable)
        {
            logger.LogInformation("ServiceStream closed for {ClientId} ({StatusCode}).", clientId, ex.StatusCode);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
        {
            logger.LogWarning(ex, "ServiceStream received an invalid command from {ClientId}.", clientId);
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "ServiceStream failed for {ClientId}.", clientId);
            throw;
        }
        finally
        {
            queue.UnregisterClient(clientId, outbound.Writer);
            outbound.Writer.TryComplete();
            await linkedCts.CancelAsync();

            try
            {
                await writerTask;
            }
            catch (Exception) when (context.CancellationToken.IsCancellationRequested)
            {
            }
        }
    }
}
