using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ZLogger;

namespace Mis.CommonHosting.Logging.ZLogger;

public static class ZLoggerExtensions
{
    public static ILoggingBuilder AddZLoggerInternal(this ILoggingBuilder builder, IHostApplicationBuilder parentBuilder)
    {
        builder.ClearProviders();
        if (parentBuilder.Environment.IsDevelopment())
        {
            builder.AddZLoggerConsole(options =>
            {
                options.CaptureThreadInfo = true;
                options.UsePlainTextFormatter(formatter =>
                {
                    formatter.SetPrefixFormatter($"{0:local-longdate} {1:short} {2}{3:X4} {4} - ", (in MessageTemplate template, in LogInfo info) => template.Format(info.Timestamp, info.LogLevel, info.ThreadInfo.IsThreadPoolThread ? "T" : "N", info.ThreadInfo.ThreadId,  info.Category));
                });
            });
        }

        string logDirectory = parentBuilder.Configuration["AppVariables:LogDirectory"] ?? "./Log";
        builder.AddZLoggerFile($"{logDirectory}/Proto_{DateTime.Now:yyyyMMddTHHmmss}.log", options =>
        {
            options.CaptureThreadInfo = true;
            options.UsePlainTextFormatter(formatter =>
            {
                formatter.SetPrefixFormatter($"{0:local-longdate} {1:short} {2}{3:X4} {4} - ", (in MessageTemplate template, in LogInfo info) => template.Format(info.Timestamp, info.LogLevel, info.ThreadInfo.IsThreadPoolThread ? "T" : "N", info.ThreadInfo.ThreadId,  info.Category));
            });
        });

        builder.SetMinimumLevel(LogLevel.Information);

        return builder;
    }
}