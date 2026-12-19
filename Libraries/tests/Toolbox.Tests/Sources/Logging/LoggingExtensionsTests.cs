using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NUnit.Framework;

namespace Mis.Logging.Tests;

[TestFixture]
public class LoggingExtensionsTests
{
    private interface IFakeProviderA : ILoggerProvider;
    private interface IFakeProviderB : ILoggerProvider;

    private static (ILoggingBuilder Builder, ServiceCollection Services) CreateLoggingBuilder()
    {
        var services = new ServiceCollection();
        var builder = Substitute.For<ILoggingBuilder>();
        builder.Services.Returns(services);
        return (builder, services);
    }

    private static LoggerFilterOptions BuildFilterOptions(ServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();
        var options = new LoggerFilterOptions();

        foreach (var configure in provider.GetServices<IConfigureOptions<LoggerFilterOptions>>())
        {
            configure.Configure(options);
        }

        return options;
    }

    private static IConfiguration CreateConfiguration(params (string Key, string? Value)[] entries)
    {
        var dict = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in entries)
        {
            dict[key] = value;
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(dict)
            .Build();
    }

    [Test]
    public void AddLoggerFactory_RegistersLoggerFactoryProviderAsSingleton()
    {
        var services = new ServiceCollection();
        var loggingBuilder = Substitute.For<ILoggingBuilder>();
        
        loggingBuilder.Services.Returns(services);

        var innerLoggerFactory = Substitute.For<ILoggerFactory>();

        var returnedBuilder = loggingBuilder.AddLoggerFactory(innerLoggerFactory);

        Assert.That(returnedBuilder, Is.SameAs(loggingBuilder));

        var serviceDescriptor = services.SingleOrDefault(d => d.ServiceType == typeof(ILoggerProvider));
        Assert.That(serviceDescriptor, Is.Not.Null);
        
        Assert.That(serviceDescriptor!.Lifetime, Is.EqualTo(ServiceLifetime.Singleton));

        var provider = serviceDescriptor.ImplementationFactory!(Substitute.For<IServiceProvider>());
        Assert.That(provider, Is.TypeOf<LoggerFactoryProvider>());
    }

    [Test]
    public void AddFilterWithMultipleProviders_WhenSuppressFromOtherProvidersIsTrue_AddsExpectedRules()
    {
        // Arrange
        var (builder, services) = CreateLoggingBuilder();
        const string categoryKey = "MyApp.Category";
        const LogLevel logLevel = LogLevel.Warning;

        // Act
        builder.AddFilterWithMultipleProviders<IFakeProviderA>(
            categoryKey,
            logLevel,
            suppressFromOtherProviders: true);

        // Assert
        var options = BuildFilterOptions(services);
        Assert.That(options.Rules, Has.Count.EqualTo(3));

        Assert.Multiple(() =>
        {
            Assert.That(options.Rules[0].ProviderName, Is.EqualTo(typeof(IFakeProviderA).FullName));
            Assert.That(options.Rules[0].CategoryName, Is.EqualTo(categoryKey));
            Assert.That(options.Rules[0].LogLevel, Is.EqualTo(logLevel));

            Assert.That(options.Rules[1].ProviderName, Is.EqualTo(typeof(IFakeProviderA).FullName));
            Assert.That(options.Rules[1].CategoryName, Is.Null);
            Assert.That(options.Rules[1].LogLevel, Is.EqualTo(LogLevel.None));

            Assert.That(options.Rules[2].ProviderName, Is.Null);
            Assert.That(options.Rules[2].CategoryName, Is.EqualTo(categoryKey));
            Assert.That(options.Rules[2].LogLevel, Is.EqualTo(LogLevel.None));
        });
    }

    [Test]
    public void AddFilterWithMultipleProviders_WhenSuppressFromOtherProvidersIsFalse_DoesNotAddGlobalCategoryRule()
    {
        // Arrange
        var (builder, services) = CreateLoggingBuilder();
        const string categoryKey = "MyApp.Category";

        // Act
        builder.AddFilterWithMultipleProviders<IFakeProviderB>(
            categoryKey,
            LogLevel.Debug,
            suppressFromOtherProviders: false);

        // Assert
        var options = BuildFilterOptions(services);
        Assert.That(options.Rules, Has.Count.EqualTo(2));
        Assert.That(
            options.Rules.Any(r => r.ProviderName is null && r.CategoryName == categoryKey),
            Is.False);
    }

    [Test]
    public void AddFilterWithMultipleProviders_DefaultParameter_SuppressesFromOtherProviders()
    {
        // Arrange
        var (builder, services) = CreateLoggingBuilder();

        // Act
        builder.AddFilterWithMultipleProviders<IFakeProviderA>("Cat", LogLevel.Information);

        // Assert
        var options = BuildFilterOptions(services);
        Assert.That(options.Rules, Has.Count.EqualTo(3));
        Assert.That(
            options.Rules.Any(r => r.ProviderName is null && r.CategoryName == "Cat" && r.LogLevel == LogLevel.None),
            Is.True);
    }

    [Test]
    public void AddFilterWithMultipleProviders_WhenBuilderIsNull_ThrowsArgumentNullException()
    {
        // Arrange
        ILoggingBuilder builder = null!;

        // Act & Assert
        Assert.Throws<ArgumentNullException>(() =>
            builder.AddFilterWithMultipleProviders<IFakeProviderA>("Cat", LogLevel.Information));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void AddFilterWithMultipleProviders_WhenCategoryKeyIsNullOrWhitespace_AddsRulesWithThatCategoryKey(
        string? categoryKey)
    {
        // Arrange
        var (builder, services) = CreateLoggingBuilder();

        // Act
        builder.AddFilterWithMultipleProviders<IFakeProviderA>(
            categoryKey!,
            LogLevel.Information,
            suppressFromOtherProviders: true);

        // Assert
        var options = BuildFilterOptions(services);
        Assert.That(options.Rules, Has.Count.EqualTo(3));

        Assert.Multiple(() =>
        {
            Assert.That(options.Rules[0].ProviderName, Is.EqualTo(typeof(IFakeProviderA).FullName));
            Assert.That(options.Rules[0].CategoryName, Is.EqualTo(categoryKey));
            Assert.That(options.Rules[0].LogLevel, Is.EqualTo(LogLevel.Information));

            Assert.That(options.Rules[1].ProviderName, Is.EqualTo(typeof(IFakeProviderA).FullName));
            Assert.That(options.Rules[1].CategoryName, Is.Null);
            Assert.That(options.Rules[1].LogLevel, Is.EqualTo(LogLevel.None));

            Assert.That(options.Rules[2].ProviderName, Is.Null);
            Assert.That(options.Rules[2].CategoryName, Is.EqualTo(categoryKey));
            Assert.That(options.Rules[2].LogLevel, Is.EqualTo(LogLevel.None));
        });
    }

    [Test]
    public void AddFilterWithMultipleProviders_RegistersConfigureOptionsForLoggerFilterOptions()
    {
        // Arrange
        var (builder, services) = CreateLoggingBuilder();

        // Act
        builder.AddFilterWithMultipleProviders<IFakeProviderA>(
            "MyApp.Category",
            LogLevel.Error,
            suppressFromOtherProviders: false);

        // Assert : vérifie l'effet observable (accès au builder + enregistrement DI), sans figer le compte d'appels internes
        _ = builder.Received().Services;
        Assert.That(
            services.Any(sd => sd.ServiceType == typeof(IConfigureOptions<LoggerFilterOptions>)),
            Is.True);
    }

    [Test]
    public void AddFilterWithMultipleProviders_PreservesRulePrecedenceOrder()
    {
        // Arrange
        var (builder, services) = CreateLoggingBuilder();
        const string categoryKey = "MyApp.Category";

        // Act
        builder.AddFilterWithMultipleProviders<IFakeProviderA>(
            categoryKey,
            LogLevel.Trace,
            suppressFromOtherProviders: true);

        // Assert
        var actualOrder = BuildFilterOptions(services).Rules
            .Select(r => (r.ProviderName, r.CategoryName, r.LogLevel))
            .ToArray();

        var expectedOrder = new[]
        {
            (typeof(IFakeProviderA).FullName, (string?)categoryKey, (LogLevel?)LogLevel.Trace),
            (typeof(IFakeProviderA).FullName, (string?)null, (LogLevel?)LogLevel.None),
            ((string?)null, (string?)categoryKey, (LogLevel?)LogLevel.None),
        };

        Assert.That(actualOrder, Is.EqualTo(expectedOrder));
    }

    [Test]
    public void ResolveLogLevel_ExactCategoryMatch_ReturnsConfiguredLevel()
    {
        // Arrange
        var configuration = CreateConfiguration(
            ("Logging:LogLevel:Default", "Information"),
            ("Logging:LogLevel:MonApp", "Warning"),
            ("Logging:LogLevel:MonApp.ModuleA", "Debug"));

        // Act
        var level = configuration.ResolveLogLevel("MonApp.ModuleA");

        // Assert
        Assert.That(level, Is.EqualTo(LogLevel.Debug));
    }

    [Test]
    public void ResolveLogLevel_ParentCategoryMatch_WalksUpHierarchy()
    {
        // Arrange
        var configuration = CreateConfiguration(
            ("Logging:LogLevel:Default", "Error"),
            ("Logging:LogLevel:MonApp", "Trace"));

        // Act
        var level = configuration.ResolveLogLevel("MonApp.ModuleA.SubComponent");

        // Assert
        Assert.That(level, Is.EqualTo(LogLevel.Trace));
    }

    [Test]
    public void ResolveLogLevel_NoCategoryOrParentMatch_FallsBackToDefaultSection()
    {
        // Arrange
        var configuration = CreateConfiguration(
            ("Logging:LogLevel:Default", "Warning"));

        // Act
        var level = configuration.ResolveLogLevel("MonApp.ModuleA", LogLevel.Information);

        // Assert
        Assert.That(level, Is.EqualTo(LogLevel.Warning));
    }

    [Test]
    public void ResolveLogLevel_NoMatchingKeys_ReturnsDefaultLevelParameter()
    {
        // Arrange
        var configuration = CreateConfiguration(
            ("Logging:LogLevel:OtherCategory", "Error"));

        // Act
        var level = configuration.ResolveLogLevel("MonApp.ModuleA", LogLevel.Warning);

        // Assert
        Assert.That(level, Is.EqualTo(LogLevel.Warning));
    }

    [Test]
    public void ResolveLogLevel_MissingDefaultLevelParameter_DefaultsToInformation()
    {
        // Arrange
        var configuration = CreateConfiguration();

        // Act
        var level = configuration.ResolveLogLevel("MonApp.ModuleA");

        // Assert
        Assert.That(level, Is.EqualTo(LogLevel.Information));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void ResolveLogLevel_CategoryKeyNullOrWhitespace_UsesDefaultSectionOrDefaultLevel(
        string? categoryKey)
    {
        // Arrange
        var configuration = CreateConfiguration(
            ("Logging:LogLevel:Default", "Critical"));

        // Act
        var level = configuration.ResolveLogLevel(categoryKey!, LogLevel.Error);

        // Assert
        Assert.That(level, Is.EqualTo(LogLevel.Critical));
    }

    [Test]
    public void ResolveLogLevel_InvalidCategoryValue_Throws()
    {
        // Arrange
        var configuration = CreateConfiguration(
            ("Logging:LogLevel:MonApp.ModuleA", "NotALevel"));

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() =>
            configuration.ResolveLogLevel("MonApp.ModuleA"));
    }

    [Test]
    public void ResolveLogLevel_InvalidDefaultValue_Throws()
    {
        // Arrange
        var configuration = CreateConfiguration(
            ("Logging:LogLevel:Default", "InvalidDefault"));

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() =>
            configuration.ResolveLogLevel("MonApp.ModuleA"));
    }

    [Test]
    public void ResolveLogLevel_NumericLogLevel_ParsesExpectedEnum()
    {
        // Arrange
        var configuration = CreateConfiguration(
            ("Logging:LogLevel:MonApp.ModuleA", ((int)LogLevel.None).ToString()));

        // Act
        var level = configuration.ResolveLogLevel("MonApp.ModuleA");

        // Assert
        Assert.That(level, Is.EqualTo(LogLevel.None));
    }
}