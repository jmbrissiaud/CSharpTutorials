using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mis.Channels.Kitchen;

/// <summary>
/// Background worker pool processing kitchen tickets from <see cref="KitchenQueue"/>.
/// </summary>
public sealed class KitchenWorkerService : BackgroundService
{
    public const int CookCount = 2;

    private readonly ILogger<KitchenWorkerService> logger;
    private readonly KitchenQueue queue;

    public KitchenWorkerService(KitchenQueue queue, ILogger<KitchenWorkerService> logger)
    {
        this.queue = queue;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Concurrent read on channel. Cooks will fight for tickets, but the channel will ensure that each ticket is only processed once.
        var workers = Enumerable.Range(1, CookCount)
            .Select(id => RunCookWorkerAsync(id, stoppingToken))
            .ToArray();

        try
        {
            await Task.WhenAll(workers);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal host shutdown; unexpected worker faults still propagate.
        }
        finally
        {
            queue.Complete();
        }
    }

    private async Task RunCookWorkerAsync(int cookId, CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var ticket in queue.Reader.ReadAllAsync(stoppingToken))
            {
                using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, ticket.Token);
                var combinedCt = linkedCts.Token;

                try
                {
                    if (combinedCt.IsCancellationRequested)
                    {
                        continue;
                    }

                    // Ack for ticket reception
                    await queue.MarkInPreparationAsync(
                        ticket.ClientId,
                        ticket.OrderId,
                        ticket.CorrelationId,
                        $"Cook #{cookId} started ({string.Join(", ", ticket.Dishes)})",
                        stoppingToken);

                    // Cook dishes (simulate preparation time)
                    var preparationDuration = TimeSpan.FromTicks(
                        ticket.Dishes.Sum(dish => DishCatalog.GetPreparationDuration(dish).Ticks));
                    await Task.Delay(preparationDuration, combinedCt);

                    // If ticket already completed, we don't want to send a ReadyAtPass event to the client.
                    if (!queue.TryCompleteTicket(ticket.OrderId, out _))
                    {
                        continue;
                    }

                    // Send ticket to dining room for pickup at pass
                    await queue.MarkReadyAtPassAsync(
                        ticket.ClientId,
                        ticket.OrderId,
                        ticket.CorrelationId,
                        $"Ready at pass by Cook #{cookId}",
                        stoppingToken);
                }
                catch (OperationCanceledException) when (ticket.Token.IsCancellationRequested)
                {
                    logger.LogInformation("Order {OrderId} cancelled before completion.", ticket.OrderId);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    queue.TryCompleteTicket(ticket.OrderId, out _);
                    break;
                }
                finally
                {
                    ticket.Dispose();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Normal channel read termination during host shutdown.
        }
    }
}
