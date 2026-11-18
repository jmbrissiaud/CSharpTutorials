using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mis.CommonHosting.HostedServices;

public class DummyBackgroundService : BackgroundService, IAsyncDisposable
{
    private readonly ILogger<DummyBackgroundService> logger;
    private readonly PeriodicTimer timer = new(TimeSpan.FromMinutes(1));

    public DummyBackgroundService(ILogger<DummyBackgroundService> logger)
    {
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Service is started");

        try
        {
            // Loop until the service is stopped or cancellation is requested
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await ProcessBatchAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Service is stopping due to cancellation request.");
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Service thrown critical exception. The service will stop.");
            throw; // Propagate the exception to let the host know that the service has failed.
        }
        finally
        {
            logger.LogInformation("Service is stopped.");
        }
    }

    private async Task ProcessBatchAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("ProcessBatchAsync started at {Time}", DateTimeOffset.Now);

        // Simulate async call
        await Task.Delay(2000, cancellationToken);

        logger.LogInformation("ProcessBatchAsync completed successfully at {Time}", DateTimeOffset.Now);
    }

    public ValueTask DisposeAsync()
    {
        timer.Dispose();

        logger.LogInformation("Service is disposed.");
        return ValueTask.CompletedTask;
    }
}