using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mis.CommonHosting.HostedServices;

public class DummyHostedService : IHostedLifecycleService, IAsyncDisposable
{
    private readonly ILogger<DummyHostedService> logger;

    public DummyHostedService(ILogger<DummyHostedService> logger)
    {
        this.logger = logger;
    }

    public Task StartingAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Service is starting.");
        return Task.CompletedTask;
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Service starts.");
        return Task.CompletedTask;
    }

    public Task StartedAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Service is started.");
        return Task.CompletedTask;
    }

    public Task StoppingAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Service is stopping.");
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Service stops.");
        return Task.CompletedTask;
    }

    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("Service is stopped.");
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        logger.LogInformation("Service is disposed.");
        return ValueTask.CompletedTask;
    }
}
