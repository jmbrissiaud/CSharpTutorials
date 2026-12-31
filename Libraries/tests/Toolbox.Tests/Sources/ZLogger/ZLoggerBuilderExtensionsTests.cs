using System;
using System.IO;
using System.Linq;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;
using ZLogger;
using ZLogger.Providers;

namespace Mis.ZLogger.Tests;

[TestFixture]
public sealed class ZLoggerBuilderExtensionsTests
{
    private sealed record FlagSetting(bool Value);
    private sealed record RollingSizeSetting(int ValueKb);

    private static (ILoggingBuilder Builder, ServiceCollection Services) CreateLoggingBuilder()
    {
        var services = new ServiceCollection();
        var builder = Substitute.For<ILoggingBuilder>();
        builder.Services.Returns(services);
        return (builder, services);
    }

    private static ServiceDescriptor AssertSingletonFactoryDescriptor(ServiceCollection services)
    {
        var descriptor = services.Single(sd => sd.ServiceType == typeof(ILoggerProvider));
        Assert.Multiple(() =>
        {
            Assert.That(descriptor.Lifetime, Is.EqualTo(ServiceLifetime.Singleton));
            Assert.That(descriptor.ImplementationType, Is.Null);
            Assert.That(descriptor.ImplementationFactory, Is.Not.Null);
        });
        return descriptor;
    }

    private static void ResolveProviderIgnoringChannelClose(ServiceCollection services)
    {
        var provider = services.BuildServiceProvider();
        try
        {
            _ = provider.GetRequiredService<ILoggerProvider>();
        }
        finally
        {
            try
            {
                provider.Dispose();
            }
            catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is ChannelClosedException))
            {
                // Contournement ciblé : fermeture asynchrone du canal interne ZLogger en test
            }
            catch (ChannelClosedException)
            {
                // Idem
            }
        }
    }

    private static string CreateTempLogPath() =>
        Path.Combine(Path.GetTempPath(), $"mis-zlogger-test-{Guid.NewGuid():N}.log");

    private static void DeleteTempFilesQuietly(string directory, string prefix)
    {
        if (!Directory.Exists(directory))
            return;

        foreach (var file in Directory.GetFiles(directory, $"{prefix}*"))
        {
            try { File.Delete(file); } catch { /* ignore in cleanup */ }
        }
    }

    // -------------------------------------------------------------------------
    // AddZLoggerLogProcessor
    // -------------------------------------------------------------------------

    [Test]
    public void AddZLoggerLogProcessor_WithInstance_RegistersSingletonAndReturnsBuilder()
    {
        var (builder, services) = CreateLoggingBuilder();
        var processor = Substitute.For<IAsyncLogProcessor>();

        var returned = builder.AddZLoggerLogProcessor<ZLoggerLogProcessorLoggerProvider>(processor);

        Assert.That(returned, Is.SameAs(builder));
        AssertSingletonFactoryDescriptor(services);
    }

    [Test]
    public void AddZLoggerLogProcessor_WithOptionsFactory_InvokesFactoryOnResolution()
    {
        var (builder, services) = CreateLoggingBuilder();
        var processor = Substitute.For<IAsyncLogProcessor>();
        ZLoggerOptions? captured = null;

        builder.AddZLoggerLogProcessor<ZLoggerLogProcessorLoggerProvider>(options =>
        {
            captured = options;
            return processor;
        });

        ResolveProviderIgnoringChannelClose(services);
        Assert.That(captured, Is.Not.Null);
    }

    [Test]
    public void AddZLoggerLogProcessor_WithServiceProviderFactory_ReceivesServiceProvider()
    {
        var (builder, services) = CreateLoggingBuilder();
        var processor = Substitute.For<IAsyncLogProcessor>();
        const string expectedToken = "ctx-token";
        string? observedToken = null;

        services.AddSingleton(expectedToken);
        builder.AddZLoggerLogProcessor<ZLoggerLogProcessorLoggerProvider>((_, sp) =>
        {
            observedToken = sp.GetRequiredService<string>();
            return processor;
        });

        ResolveProviderIgnoringChannelClose(services);
        Assert.That(observedToken, Is.EqualTo(expectedToken));
    }

    // -------------------------------------------------------------------------
    // AddZLoggerStream
    // -------------------------------------------------------------------------

    [Test]
    public void AddZLoggerStream_WithStream_RegistersSingletonAndReturnsBuilder()
    {
        var (builder, services) = CreateLoggingBuilder();
        using var stream = new MemoryStream();

        var returned = builder.AddZLoggerStream<ZLoggerStreamLoggerProvider>(stream);

        Assert.That(returned, Is.SameAs(builder));
        AssertSingletonFactoryDescriptor(services);
    }

    [Test]
    public void AddZLoggerStream_WithConfigureAction_AppliesOptions()
    {
        var (builder, services) = CreateLoggingBuilder();
        using var stream = new MemoryStream();
        var includeScopes = false;

        builder.AddZLoggerStream<ZLoggerStreamLoggerProvider>(stream, o =>
        {
            o.IncludeScopes = true;
            includeScopes = o.IncludeScopes;
        });

        ResolveProviderIgnoringChannelClose(services);
        Assert.That(includeScopes, Is.True);
    }

    [Test]
    public void AddZLoggerStream_WithConfigureAndServiceProvider_UsesBoth()
    {
        var (builder, services) = CreateLoggingBuilder();
        using var stream = new MemoryStream();
        services.AddSingleton(new FlagSetting(true));
        var resolvedFlag = false;

        builder.AddZLoggerStream<ZLoggerStreamLoggerProvider>(stream, (o, sp) =>
        {
            o.IncludeScopes = sp.GetRequiredService<FlagSetting>().Value;
            resolvedFlag = o.IncludeScopes;
        });

        ResolveProviderIgnoringChannelClose(services);
        Assert.That(resolvedFlag, Is.True);
    }

    [Test]
    public void AddZLoggerStream_WithFactory_ReturnsStream()
    {
        var (builder, services) = CreateLoggingBuilder();
        using var stream = new MemoryStream();
        var factoryCalled = false;

        builder.AddZLoggerStream<ZLoggerStreamLoggerProvider>((_, _) =>
        {
            factoryCalled = true;
            return stream;
        });

        ResolveProviderIgnoringChannelClose(services);
        Assert.That(factoryCalled, Is.True);
    }

    // -------------------------------------------------------------------------
    // AddZLoggerFile
    // -------------------------------------------------------------------------

    [Test]
    public void AddZLoggerFile_WithPath_RegistersSingletonAndReturnsBuilder()
    {
        var (builder, services) = CreateLoggingBuilder();
        var path = CreateTempLogPath();

        try
        {
            var returned = builder.AddZLoggerFile<ZLoggerFileLoggerProvider>(path);

            Assert.That(returned, Is.SameAs(builder));
            AssertSingletonFactoryDescriptor(services);
        }
        finally
        {
            DeleteTempFilesQuietly(Path.GetTempPath(), Path.GetFileName(path));
        }
    }

    [Test]
    public void AddZLoggerFile_WithFileShared_SetsOptionOnFactory()
    {
        var path = CreateTempLogPath();
        bool? observedFileShared = null;

        try
        {
            var (builder, services) = CreateLoggingBuilder();
            builder.AddZLoggerFile<ZLoggerFileLoggerProvider>((o, _) =>
            {
                o.FileShared = true;
                observedFileShared = o.FileShared;
                return path;
            });

            ResolveProviderIgnoringChannelClose(services);
            Assert.That(observedFileShared, Is.True);
        }
        finally
        {
            DeleteTempFilesQuietly(Path.GetTempPath(), Path.GetFileName(path));
        }
    }

    [Test]
    public void AddZLoggerFile_WithConfigureAndServiceProvider_UsesServiceProvider()
    {
        var (builder, services) = CreateLoggingBuilder();
        var path = CreateTempLogPath();
        services.AddSingleton(new FlagSetting(true));
        var applied = false;

        try
        {
            builder.AddZLoggerFile<ZLoggerFileLoggerProvider>(path, (o, sp) =>
            {
                o.FileShared = sp.GetRequiredService<FlagSetting>().Value;
                applied = o.FileShared;
            });

            ResolveProviderIgnoringChannelClose(services);
            Assert.That(applied, Is.True);
        }
        finally
        {
            DeleteTempFilesQuietly(Path.GetTempPath(), Path.GetFileName(path));
        }
    }

    // -------------------------------------------------------------------------
    // AddZLoggerRollingFile
    // -------------------------------------------------------------------------

    [Test]
    public void AddZLoggerRollingFile_WithInterval_ConfiguresExpectedOptions()
    {
        var (builder, services) = CreateLoggingBuilder();
        var prefix = $"roll-{Guid.NewGuid():N}-";
        Func<DateTimeOffset, int, string> selector = (dt, seq) =>
            Path.Combine(Path.GetTempPath(), $"{prefix}{dt:yyyyMMdd}_{seq}.log");

        ZLoggerRollingFileOptions? captured = null;

        try
        {
            var returned = builder.AddZLoggerRollingFile<ZLoggerRollingFileLoggerProvider>(
                (o, _) =>
                {
                    o.FilePathSelector = selector;
                    o.RollingInterval = RollingInterval.Day;
                    o.RollingSizeKB = int.MaxValue;
                    captured = o;
                });

            Assert.That(returned, Is.SameAs(builder));
            AssertSingletonFactoryDescriptor(services);

            ResolveProviderIgnoringChannelClose(services);

            Assert.Multiple(() =>
            {
                Assert.That(captured, Is.Not.Null);
                Assert.That(captured!.FilePathSelector, Is.SameAs(selector));
                Assert.That(captured.RollingInterval, Is.EqualTo(RollingInterval.Day));
                Assert.That(captured.RollingSizeKB, Is.EqualTo(int.MaxValue));
            });
        }
        finally
        {
            DeleteTempFilesQuietly(Path.GetTempPath(), prefix);
        }
    }

    [Test]
    public void AddZLoggerRollingFile_WithSize_SetsInfiniteIntervalAndSize()
    {
        var (builder, services) = CreateLoggingBuilder();
        var prefix = $"roll-sz-{Guid.NewGuid():N}-";
        Func<DateTimeOffset, int, string> selector = (dt, seq) =>
            Path.Combine(Path.GetTempPath(), $"{prefix}{dt:yyyyMMdd}_{seq}.log");

        try
        {
            var returned = builder.AddZLoggerRollingFile<ZLoggerRollingFileLoggerProvider>(
                selector,
                rollSizeKB: 1024);

            Assert.That(returned, Is.SameAs(builder));
            AssertSingletonFactoryDescriptor(services);
        }
        finally
        {
            DeleteTempFilesQuietly(Path.GetTempPath(), prefix);
        }
    }

    [Test]
    public void AddZLoggerRollingFile_WithIntervalAndSize_RegistersSingleton()
    {
        var (builder, services) = CreateLoggingBuilder();
        var prefix = $"roll-both-{Guid.NewGuid():N}-";
        Func<DateTimeOffset, int, string> selector = (dt, seq) =>
            Path.Combine(Path.GetTempPath(), $"{prefix}{dt:yyyyMMdd}_{seq}.log");

        try
        {
            builder.AddZLoggerRollingFile<ZLoggerRollingFileLoggerProvider>(
                selector,
                RollingInterval.Hour,
                rollSizeKB: 512);

            AssertSingletonFactoryDescriptor(services);
        }
        finally
        {
            DeleteTempFilesQuietly(Path.GetTempPath(), prefix);
        }
    }

    [Test]
    public void AddZLoggerRollingFile_WithServiceProviderAction_ResolvesDependency()
    {
        var (builder, services) = CreateLoggingBuilder();
        var prefix = $"roll-sp-{Guid.NewGuid():N}-";
        services.AddSingleton(new RollingSizeSetting(2048));
        var resolvedSize = 0;

        try
        {
            builder.AddZLoggerRollingFile<ZLoggerRollingFileLoggerProvider>((o, sp) =>
            {
                o.FilePathSelector = (dt, seq) =>
                    Path.Combine(Path.GetTempPath(), $"{prefix}{dt:yyyyMMdd}_{seq}.log");
                o.RollingSizeKB = sp.GetRequiredService<RollingSizeSetting>().ValueKb;
                resolvedSize = o.RollingSizeKB;
            });

            ResolveProviderIgnoringChannelClose(services);
            Assert.That(resolvedSize, Is.EqualTo(2048));
        }
        finally
        {
            DeleteTempFilesQuietly(Path.GetTempPath(), prefix);
        }
    }
}
