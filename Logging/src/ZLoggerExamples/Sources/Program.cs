using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.Text;
using ZLogger;

namespace Mis.ZLoggerExamples;

public class Program
{
private static async Task Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        var builder = Host.CreateApplicationBuilder(args);
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        builder.Logging.AddZLoggerConsole();

        using IHost host = builder.Build();
        ILogger logger = host.Services.GetRequiredService<ILoggerFactory>()
            .CreateLogger(nameof(Program));

        int[] batchIds = [101, 102, 103, 104];
        int[] metrics = [12, 34, 56];
        List<double> amounts = [19.9, 5.5, 120.0];
        OrderCode[] orders = [new OrderCode(10), new OrderCode(25)];

        // --- MEL ([LoggerMessage]) ---
        logger.MelLogBatchIds(CharJoin.Join(batchIds, ", "));
        logger.MelLogMetrics(Utf8Join.Join(metrics, " | "));
        logger.MelLogAmounts("EUR", CharJoin.Join(amounts, " ; "));
        logger.MelLogOrders(Utf8Join.Join(orders, ", "));
        logger.MelLogDebugDetail(CharJoin.Join(batchIds, "-"));

        // --- ZLogger ([ZLoggerMessage]) ---
        logger.ZLogBatchIds(CharJoin.Join(batchIds, ", "));
        logger.ZLogMetrics(Utf8Join.Join(metrics, " | "));
        logger.ZLogAmounts("EUR", CharJoin.Join(amounts, " ; "));
        logger.ZLogOrders(Utf8Join.Join(orders, ", "));
        logger.ZLogDebugDetail(CharJoin.Join(batchIds, "-"));

        await host.StopAsync();
    }
}