using System;
using System.IO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ZLogger;
using ZLogger.Providers;

namespace Mis.ZLogger;

public static class ZLoggerBuilderExtensions
{
    // InMemoryObservableLogProcessor.Formatter is internal, so we cannot use it in ZLoggerBuilderExtensions.cs. We need to create a new extension method that allows us to configure the formatter for InMemoryObservableLogProcessor.
    /*public static ILoggingBuilder AddZLoggerInMemory<T>(this ILoggingBuilder builder)
        where T : ZLoggerInMemoryLoggerProvider => builder.AddZLoggerInMemory(null, (_, _) => { }, _ => { });
    public static ILoggingBuilder AddZLoggerInMemory<T>(this ILoggingBuilder builder, Action<InMemoryObservableLogProcessor> configureProcessor)
        where T : ZLoggerInMemoryLoggerProvider => builder.AddZLoggerInMemory(null, (_, _) => { }, configureProcessor);
    public static ILoggingBuilder AddZLoggerInMemory<T>(this ILoggingBuilder builder, Action<ZLoggerOptions, IServiceProvider> configure, Action<InMemoryObservableLogProcessor> configureProcessor)
        where T : ZLoggerInMemoryLoggerProvider => builder.AddZLoggerInMemory(null, configure, configureProcessor);
    public static ILoggingBuilder AddZLoggerInMemory<T>(this ILoggingBuilder builder, object? processorKey, Action<ZLoggerOptions> configure, Action<InMemoryObservableLogProcessor> configureProcessor)
        where T : ZLoggerInMemoryLoggerProvider => builder.AddZLoggerInMemory(processorKey, (o, _) => configure(o), configureProcessor);
    public static ILoggingBuilder AddZLoggerInMemory<T>(this ILoggingBuilder builder, object? processorKey, Action<ZLoggerOptions, IServiceProvider> configure, Action<InMemoryObservableLogProcessor> configureProcessor)
        where T : ZLoggerInMemoryLoggerProvider
    {
        builder.Services.AddKeyedSingleton(processorKey, (_, _) => new InMemoryObservableLogProcessor());
        builder.Services.AddSingleton<ILoggerProvider, T>(serviceProvider =>
        {
            var options = new ZLoggerOptions();
            configure(options, serviceProvider);

            var processor = serviceProvider.GetRequiredKeyedService<InMemoryObservableLogProcessor>(processorKey);
            processor.Formatter = options.CreateFormatter();
            configureProcessor(processor);

            return ActivatorUtilities.CreateInstance<T>(serviceProvider, processor, options);
        });

        return builder;
    }*/

    public static ILoggingBuilder AddZLoggerLogProcessor<T>(this ILoggingBuilder builder, IAsyncLogProcessor logProcessor)
        where T : ZLoggerLogProcessorLoggerProvider => builder.AddZLoggerLogProcessor((_, _) => logProcessor);
    public static ILoggingBuilder AddZLoggerLogProcessor<T>(this ILoggingBuilder builder, Func<ZLoggerOptions, IAsyncLogProcessor> logProcessorFactory)
        where T : ZLoggerLogProcessorLoggerProvider => builder.AddZLoggerLogProcessor((o, _) => logProcessorFactory(o));
    public static ILoggingBuilder AddZLoggerLogProcessor<T>(this ILoggingBuilder builder, Func<ZLoggerOptions, IServiceProvider, IAsyncLogProcessor> logProcessorFactory)
        where T : ZLoggerLogProcessorLoggerProvider
    {
        builder.Services.AddSingleton<ILoggerProvider, T>(serviceProvider =>
        {
            var options = new ZLoggerOptions();
            var processor = logProcessorFactory(options, serviceProvider);
            return ActivatorUtilities.CreateInstance<T>(serviceProvider, processor, options);
        });
        return builder;
    }

    public static ILoggingBuilder AddZLoggerStream<T>(this ILoggingBuilder builder, Stream stream)
        where T : ZLoggerStreamLoggerProvider => builder.AddZLoggerStream((_, _) => stream);
    public static ILoggingBuilder AddZLoggerStream<T>(this ILoggingBuilder builder, Stream stream, Action<ZLoggerOptions> configure)
        where T : ZLoggerStreamLoggerProvider => builder.AddZLoggerStream((o, _) => { configure(o); return stream; });
    public static ILoggingBuilder AddZLoggerStream<T>(this ILoggingBuilder builder, Stream stream, Action<ZLoggerOptions, IServiceProvider> configure)
        where T : ZLoggerStreamLoggerProvider => builder.AddZLoggerStream((o, p) => { configure(o, p); return stream; });
    public static ILoggingBuilder AddZLoggerStream<T>(this ILoggingBuilder builder, Func<ZLoggerOptions, IServiceProvider, Stream> streamFactory)
        where T : ZLoggerStreamLoggerProvider
    {
        builder.Services.AddSingleton<ILoggerProvider, T>(serviceProvider =>
        {
            var options = new ZLoggerOptions();
            var stream = streamFactory(options, serviceProvider);
            return ActivatorUtilities.CreateInstance<T>(serviceProvider, stream, options);
        });
        return builder;
    }

    public static ILoggingBuilder AddZLoggerFile<T>(this ILoggingBuilder builder, string filePath)
        where T : ZLoggerFileLoggerProvider => builder.AddZLoggerFile<T>((_, _) => filePath);
    public static ILoggingBuilder AddZLoggerFile<T>(this ILoggingBuilder builder, string filePath, bool fileShared)
        where T : ZLoggerFileLoggerProvider => builder.AddZLoggerFile<T>((o, _) =>
    {
        o.FileShared = fileShared;
        return filePath;
    });

    public static ILoggingBuilder AddZLoggerFile<T>(this ILoggingBuilder builder, string filePath, Action<ZLoggerFileOptions> configure)
        where T : ZLoggerFileLoggerProvider => builder.AddZLoggerFile<T>((o, _) =>
    {
        configure(o);
        return filePath;
    });

    public static ILoggingBuilder AddZLoggerFile<T>(this ILoggingBuilder builder, string filePath, Action<ZLoggerFileOptions, IServiceProvider> configure)
        where T : ZLoggerFileLoggerProvider => builder.AddZLoggerFile<T>((o, p) =>
    {
        configure(o, p);
        return filePath;
    });
    public static ILoggingBuilder AddZLoggerFile<T>(this ILoggingBuilder builder, Func<ZLoggerFileOptions, IServiceProvider, string> filePathFactory)
        where T : ZLoggerFileLoggerProvider
    {
        builder.Services.AddSingleton<ILoggerProvider, T>(serviceProvider =>
        {
            var options = new ZLoggerFileOptions();
            var filePath = filePathFactory(options, serviceProvider);
            return ActivatorUtilities.CreateInstance<T>(serviceProvider, filePath, options);
        });
        return builder;
    }
    
    /// <param name="filePathSelector">DateTimeOffset is date of file open time(UTC), int is number sequence.</param>
    /// <param name="rollInterval">Interval to automatically rotate files</param>
    public static ILoggingBuilder AddZLoggerRollingFile<T>(this ILoggingBuilder builder, Func<DateTimeOffset, int, string> filePathSelector, RollingInterval rollInterval)
        where T : ZLoggerRollingFileLoggerProvider =>
        builder.AddZLoggerRollingFile<T>((o, _) =>
        {
            o.FilePathSelector = filePathSelector;
            o.RollingInterval = rollInterval;
            o.RollingSizeKB = int.MaxValue;
        });
    

    /// <param name="filePathSelector">DateTimeOffset is date of file open time(UTC), int is number sequence.</param>
    /// <param name="rollSizeKB">Limit size of single file.</param>
    public static ILoggingBuilder AddZLoggerRollingFile<T>(this ILoggingBuilder builder, Func<DateTimeOffset, int, string> filePathSelector, int rollSizeKB)
        where T : ZLoggerRollingFileLoggerProvider =>
        builder.AddZLoggerRollingFile<T>((o, _) =>
        {
            o.FilePathSelector = filePathSelector;
            o.RollingInterval = RollingInterval.Infinite;
            o.RollingSizeKB = rollSizeKB;
        });
    
    /// <param name="filePathSelector">DateTimeOffset is date of file open time(UTC), int is number sequence.</param>
    /// <param name="rollInterval">Interval to automatically rotate files</param>
    /// <param name="rollSizeKB">Limit size of single file.</param>
    public static ILoggingBuilder AddZLoggerRollingFile<T>(this ILoggingBuilder builder, Func<DateTimeOffset, int, string> filePathSelector, RollingInterval rollInterval, int rollSizeKB)
        where T : ZLoggerRollingFileLoggerProvider =>
        builder.AddZLoggerRollingFile<T>((o, _) =>
        {
            o.FilePathSelector = filePathSelector;
            o.RollingInterval = rollInterval;
            o.RollingSizeKB = rollSizeKB;
        });

    public static ILoggingBuilder AddZLoggerRollingFile<T>(this ILoggingBuilder builder, Action<ZLoggerRollingFileOptions> configure)
        where T : ZLoggerRollingFileLoggerProvider =>
        builder.AddZLoggerRollingFile<T>((o, _) => configure(o));

    public static ILoggingBuilder AddZLoggerRollingFile<T>(this ILoggingBuilder builder, Action<ZLoggerRollingFileOptions, IServiceProvider> configure)
        where T : ZLoggerRollingFileLoggerProvider
    {
        builder.Services.AddSingleton<ILoggerProvider, T>(serviceProvider =>
        {
            var options = new ZLoggerRollingFileOptions();
            configure(options, serviceProvider);
            return ActivatorUtilities.CreateInstance<T>(serviceProvider, options);
        });
        return builder;
    }
}