using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.Cache;
using Mis.Channels.DiningRoom;
using Mis.Channels.Kitchen;
using Mis.Channels.Protos;

namespace Mis.Channels;

/// <summary>
/// Entry point for the gRPC kitchen simulation host and end-to-end demo runner.
/// </summary>
public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        const int serverPort = 5180;

        // Keep console output focused on resilience events and backpressure summaries.
        builder.Logging.ClearProviders();
        builder.Logging.AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.IncludeScopes = false;
        });
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Routing", LogLevel.Warning);
        builder.Logging.AddFilter("Grpc.Net.Client.Internal.GrpcCall", LogLevel.Warning);
        builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);

        builder.WebHost.ConfigureKestrel(options =>
        {
            options.ListenLocalhost(serverPort, listen => listen.Protocols = HttpProtocols.Http2);
        });

        builder.Services.AddGrpc();

        // Give Kestrel enough headroom to drain active streams during host shutdown.
        builder.Services.Configure<HostOptions>(options =>
        {
            options.ShutdownTimeout = TimeSpan.FromSeconds(15);
        });

        // Kitchen side
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IWorkflowStepTracker<string, PreparationState>>(sp =>
            new BoundedLruWorkflowStepTracker<string, PreparationState>(
                maxEntries: 10_000,
                timeProvider: sp.GetRequiredService<TimeProvider>()));
        builder.Services.AddSingleton<KitchenQueue>();
        builder.Services.AddHostedService<KitchenWorkerService>();

        // Dining room side (gRPC client targeting local Kestrel + stream fault controller)
        builder.Services.AddSingleton<StreamFaultController>();

        builder.Services.AddGrpcClient<KitchenService.KitchenServiceClient>(o =>
        {
            o.Address = new Uri(new UriBuilder("http", "localhost", serverPort).Uri.ToString().TrimEnd('/'));
        });

        builder.Services.AddSingleton<DiningRoomService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<DiningRoomService>());
        builder.Services.AddHostedService(sp =>
            new WorkflowTrackerEvictionService<string, PreparationState>(
                sp.GetRequiredService<IWorkflowStepTracker<string, PreparationState>>(),
                sp.GetRequiredService<ILogger<WorkflowTrackerEvictionService<string, PreparationState>>>(),
                interval: TimeSpan.FromMinutes(1)));

        var app = builder.Build();
        app.MapGrpcService<KitchenGrpcService>();

        var logger = app.Services
            .GetRequiredService<ILoggerFactory>()
            .CreateLogger("Mis.Channels.Demo");

        using var demoCts = new CancellationTokenSource();
        using var consumersCts = CancellationTokenSource.CreateLinkedTokenSource(
            app.Lifetime.ApplicationStopping,
            demoCts.Token);

        await app.StartAsync(demoCts.Token);

        Task? statusTask = null;
        Task? alertTask = null;
        Task? scenarioTask = null;

        try
        {
            var consumerCt = consumersCts.Token;
            var scenarioCt = app.Lifetime.ApplicationStopping;

            statusTask = ConsumeStatusesAsync(app.Services, logger, consumerCt);
            alertTask = ConsumeAlertsAsync(app.Services, logger, consumerCt);
            scenarioTask = RunServiceScenarioAsync(app.Services, logger, scenarioCt);

            await scenarioTask;
        }
        finally
        {
            // Stop the host first so in-flight streams and hosted services begin draining cleanly.
            try
            {
                await app.StopAsync();
            }
            catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
            {
                // Ignore cancellation during shutdown.
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Host shutdown failed, continuing with demo cleanup...");
            }

            // Signal consumers to exit only after the scenario and host shutdown have progressed.
            await consumersCts.CancelAsync();

            Task[] runningTasks = [.. new[] { statusTask, alertTask, scenarioTask }.OfType<Task>()];
            if (runningTasks.Length > 0)
            {
                try
                {
                    await Task.WhenAll(runningTasks).WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (Exception ex) when (ex is OperationCanceledException or TaskCanceledException)
                {
                    // Ignore cancellation during shutdown.
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "One or more consumer tasks failed during demo cleanup...");
                }
            }
        }
    }

    private static async Task ConsumeStatusesAsync(IServiceProvider services, ILogger logger, CancellationToken ct)
    {
        var dining = services.GetRequiredService<DiningRoomService>();

        await ConsumeChannelAsync(
            dining.StatusUpdates,
            status => logger.LogInformation(
                "[SALLE][STATUT] {OrderId} -> {State} ({Details})",
                status.OrderId,
                status.State,
                status.Details),
            ct);
    }

    private static async Task ConsumeAlertsAsync(IServiceProvider services, ILogger logger, CancellationToken ct)
    {
        var dining = services.GetRequiredService<DiningRoomService>();

        await ConsumeChannelAsync(
            dining.Alerts,
            alert => logger.LogWarning(
                "[SALLE][RUPTURE] {Ingredient} — plats impactés : {AffectedDishes}",
                alert.Ingredient,
                string.Join(", ", alert.AffectedDishes)),
            ct);
    }

    // Very basic way of consuming a channel without blocking the main thread. See KitchenQueue usage for a more robust pattern.
    private static async Task ConsumeChannelAsync<T>(
        ChannelReader<T> reader,
        Action<T> consume,
        CancellationToken ct)
    {
        try
        {
            await foreach (var item in reader.ReadAllAsync(ct))
            {
                consume(item);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private static async Task RunServiceScenarioAsync(IServiceProvider services, ILogger logger, CancellationToken ct)
    {
        var dining = services.GetRequiredService<DiningRoomService>();
        var kitchenQueue = services.GetRequiredService<KitchenQueue>();
        var fault = services.GetRequiredService<StreamFaultController>();

        // Allow Kestrel and the initial gRPC stream to come up.
        await Task.Delay(500, ct);

        // 1. Submit initial batch of orders.
        string[] dishes = [DishNames.SteakFrites, DishNames.RisottoTruffe, DishNames.Cabillaud, DishNames.BurgerMaison];
        for (var i = 0; i < dishes.Length; ++i)
        {
            await dining.SubmitOrderAsync(CreateOrder($"ORD-{i + 1:000}", i + 1, dishes[i]), ct);
        }

        // 2. Cancel an active order while queued or early in preparation.
        await Task.Delay(350, ct);
        await dining.CancelOrderAsync(new CancelOrder
        {
            OrderId = "ORD-003",
            Reason = "Client in rush, table cancelled"
        }, ct);

        // 3. Publish an out-of-band stock alert bypassing the order queue.
        await Task.Delay(600, ct);
        await kitchenQueue.PublishOutOfStockAlertAsync(
            ingredient: "Truffe noire",
            affectedDishes: [DishNames.RisottoTruffe, DishNames.TagliatellesTruffe],
            ct);

        // 4. Submit a new order after the alert and attempt a late cancellation.
        await Task.Delay(DishCatalog.GetPreparationDuration(DishNames.EntreCote), ct);
        await dining.SubmitOrderAsync(CreateOrder("ORD-005", 5, DishNames.EntreCote), ct);

        await dining.CancelOrderAsync(new CancelOrder
        {
            OrderId = "ORD-001",
            Reason = "Late cancellation (test case not active)"
        }, ct);

        // 5. Explicit idempotency check: duplicate ORD-005.
        await Task.Delay(400, ct);
        logger.LogInformation("[DEMO] Sending duplicate ORD-005 (idempotence expected)...");
        await dining.SubmitOrderAsync(new NewOrder
        {
            OrderId = "ORD-005",
            TableNumber = 5,
            Dishes = { DishNames.EntreCote }
        }, ct);

        // 6. Simulated stream disconnect + automatic reconnect + replay of ORD-006.
        await Task.Delay(500, ct);
        logger.LogInformation("[DEMO] Sending ORD-006 then abrupt stream disconnection...");
        await dining.SubmitOrderAsync(CreateOrder("ORD-006", 6, DishNames.SaumonGrille), ct);

        var ackDeadline = Stopwatch.StartNew();
        while (!dining.IsPendingAck("ORD-006") && ackDeadline.Elapsed < TimeSpan.FromSeconds(3))
        {
            await Task.Delay(50, ct);
        }

        fault.Disconnect("HTTP/2 simulated interruption during ORD-006");

        // 7. Burst test: measure real per-call backpressure with high-resolution timestamps.
        const int burstCount = 60;
        logger.LogInformation("[DEMO] Sending a burst of {BurstCount} orders to trigger backpressure...", burstCount);
        var delaysMs = new double[burstCount];
        var totalSw = Stopwatch.StartNew();
        var slowCount = 0;

        for (var i = 0; i < burstCount; i++)
        {
            var t0 = Stopwatch.GetTimestamp();
            await dining.SubmitOrderAsync(
                CreateOrder($"BURST-{100 + i}", (i % 12) + 1, DishNames.MenuDegustation),
                ct);

            var elapsedMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            delaysMs[i] = elapsedMs;

            if (elapsedMs > 5)
            {
                slowCount++;
                logger.LogInformation("[BACKPRESSURE] BURST-{OrderId} a attendu {ElapsedMs:F1} ms.", 100 + i, elapsedMs);
            }
        }

        totalSw.Stop();
        Array.Sort(delaysMs);
        var p50 = delaysMs[burstCount / 2];
        var p95 = delaysMs[(int)(burstCount * 0.95)];
        var max = delaysMs[^1];

        var metrics = dining.GetMetrics();
        logger.LogInformation(
            "[BACKPRESSURE] {BurstCount} orders in {ElapsedMs} ms (delays > 5 ms : {SlowCount}, p50={P50:F1} ms, p95={P95:F1} ms, max={Max:F1} ms, serviceEvents={ServiceEvents}, serviceTotalMs={ServiceTotalMs:F1}).",
            burstCount,
            totalSw.ElapsedMilliseconds,
            slowCount,
            p50,
            p95,
            max,
            metrics.BackpressureEvents,
            metrics.BackpressureTotalMs);

        // Wait for in-flight orders to drain before closing the outbound stream.
        // Two cooks share the burst; account for each menu tasting preparation duration.
        var burstDishDuration = DishCatalog.GetPreparationDuration(DishNames.MenuDegustation);
        var estimatedDrainDuration = TimeSpan.FromTicks(
            ((burstCount + KitchenWorkerService.CookCount - 1) / KitchenWorkerService.CookCount) *
            burstDishDuration.Ticks);
        var drainLimit = estimatedDrainDuration + TimeSpan.FromSeconds(5);
        var drainDeadline = Stopwatch.StartNew();
        while (dining.GetMetrics().InFlightOrdersCount > 0 && drainDeadline.Elapsed < drainLimit)
        {
            await Task.Delay(250, ct);
        }

        await dining.CompleteOutgoingAsync();

        var closeDeadline = Stopwatch.StartNew();
        while (dining.GetMetrics().PendingAckCount > 0 && closeDeadline.Elapsed < TimeSpan.FromSeconds(5))
        {
            await Task.Delay(100, ct);
        }

        metrics = dining.GetMetrics();
        logger.LogInformation(
            "[DEMO] Examples completed (inFlight={InFlight}, pendingAck={PendingAck}). Stopping the host...",
            metrics.InFlightOrdersCount,
            metrics.PendingAckCount);
    }

    private static NewOrder CreateOrder(string orderId, int tableNumber, string dish)
        => new()
        {
            OrderId = orderId,
            TableNumber = tableNumber,
            Dishes = { dish }
        };
}
