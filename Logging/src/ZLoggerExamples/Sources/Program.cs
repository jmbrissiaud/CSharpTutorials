using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.Logging;
using Mis.Text;
using Mis.ZLogger;
using ZLogger;
using ZLogger.Providers;

namespace Mis.ZLoggerExamples;

internal sealed class ModuleABRollingFileProvider(ZLoggerRollingFileOptions options)
    : ZLoggerRollingFileLoggerProvider(options);

internal sealed class GeneralRollingFileProvider(ZLoggerRollingFileOptions options)
    : ZLoggerRollingFileLoggerProvider(options);

public class Program
{
    private static async Task Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        HostApplicationBuilder builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            Args = args,
            ContentRootPath = AppContext.BaseDirectory
        });
        string path = Path.Combine(AppContext.BaseDirectory, builder.Configuration["LogFiles:Path"] ?? "logs");
        string pathAB = Path.Combine(path, "ab");
        string pathGen = Path.Combine(path, "general");

        builder.Logging.ClearProviders();
        builder.Logging.AddConfiguration(builder.Configuration.GetSection("Logging"));

        // 1. ModuleA / ModuleB dedicated provider with JSON formatting
        builder.Logging.AddZLoggerRollingFile<ModuleABRollingFileProvider>(options =>
        {
            options.FilePathSelector = (dt, seq) => $"{pathAB}_{dt:yyyyMMdd}_{seq}.jsonl";
            options.RollingInterval = RollingInterval.Day;
            options.RollingSizeKB = 10240; // 10 MB
            options.UseJsonFormatter();
        });

        // 2. General provider with plain text formatting
        builder.Logging.AddZLoggerRollingFile<GeneralRollingFileProvider>(options =>
        {
            options.FilePathSelector = (dt, seq) => $"{pathGen}_{dt:yyyyMMdd}_{seq}.log";
            options.RollingInterval = RollingInterval.Day;
            options.RollingSizeKB = 10240; // 10 MB
            options.UsePlainTextFormatter();
        });

        // 3. Multiple providers with category filtering
        builder.Logging.AddFilterWithMultipleProviders<ModuleABRollingFileProvider>(
            categoryKey: "MonApp.ModuleA",
            logLevel: builder.Configuration.ResolveLogLevel("MonApp.ModuleA"),
            suppressFromOtherProviders: true);

        builder.Logging.AddFilterWithMultipleProviders<ModuleABRollingFileProvider>(
            categoryKey: "MonApp.ModuleB",
            logLevel: builder.Configuration.ResolveLogLevel("MonApp.ModuleB"),
            suppressFromOtherProviders: true);

        builder.Logging.AddFilterWithMultipleProviders<GeneralRollingFileProvider>(
            categoryKey: "MonApp.System",
            logLevel: builder.Configuration.ResolveLogLevel("MonApp.System"),
            suppressFromOtherProviders: false);

        using IHost host = builder.Build();
        ILoggerFactory loggerFactory = host.Services.GetRequiredService<ILoggerFactory>();
        ILogger loggerA = loggerFactory.CreateLogger("MonApp.ModuleA");
        ILogger loggerSys = loggerFactory.CreateLogger("MonApp.System");

        int[] batchIds = [101, 102, 103, 104];
        int[] metrics = [12, 34, 56];
        List<double> amounts = [19.9, 5.5, 120.0];
        OrderCode[] orders = [new OrderCode(10), new OrderCode(25)];

        // --- MEL ([LoggerMessage]) ---
        loggerA.MelLogBatchIds(CharJoin.Join(batchIds, ", "));
        loggerA.MelLogMetrics(Utf8Join.Join(metrics, " | "));
        loggerSys.MelLogAmounts("EUR", CharJoin.Join(amounts, " ; "));
        loggerSys.MelLogOrders(Utf8Join.Join(orders, ", "));
        loggerSys.MelLogDebugDetail(CharJoin.Join(batchIds, "-"));

        // --- ZLogger ([ZLoggerMessage]) ---
        loggerA.ZLogBatchIds(CharJoin.Join(batchIds, ", "));
        loggerA.ZLogMetrics(Utf8Join.Join(metrics, " | "));
        loggerSys.ZLogAmounts("EUR", CharJoin.Join(amounts, " ; "));
        loggerSys.ZLogOrders(Utf8Join.Join(orders, ", "));
        loggerSys.ZLogDebugDetail(CharJoin.Join(batchIds, "-"));

        await host.StopAsync();
    }
}
