using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.Cache;

namespace Mis.Channels.Kitchen;

public sealed class WorkflowTrackerEvictionService<TKey, TState> : BackgroundService
    where TKey : notnull
{
    private readonly IWorkflowStepTracker<TKey, TState> store;
    private readonly TimeSpan interval;
    private readonly ILogger<WorkflowTrackerEvictionService<TKey, TState>> logger;

    public WorkflowTrackerEvictionService(
        IWorkflowStepTracker<TKey, TState> store,
        ILogger<WorkflowTrackerEvictionService<TKey, TState>> logger,
        TimeSpan? interval = null)
    {
        this.store = store;
        this.logger = logger;
        this.interval = interval ?? TimeSpan.FromMinutes(1);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(interval);

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var removed = store.EvictExpired();
                if (removed > 0)
                {
                    logger.LogDebug("Evicted {Count} expired idempotency entries.", removed);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }
}
