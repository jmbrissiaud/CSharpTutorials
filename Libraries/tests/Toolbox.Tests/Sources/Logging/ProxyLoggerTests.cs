using System;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NUnit.Framework;

namespace Mis.Logging.Tests;

[TestFixture]
public class ProxyLoggerTests
{
    private ILogger<ProxyLoggerTests> initialLogger = null!;
    private ProxyLogger<ProxyLoggerTests> sut = null!;

    [SetUp]
    public void SetUp()
    {
        initialLogger = Substitute.For<ILogger<ProxyLoggerTests>>();
        sut = new ProxyLogger<ProxyLoggerTests>(initialLogger);
    }

    [Test]
    public void IsEnabled_DelegatesToInitialLogger()
    {
        initialLogger.IsEnabled(LogLevel.Warning).Returns(true);
        initialLogger.IsEnabled(LogLevel.Debug).Returns(false);

        Assert.That(sut.IsEnabled(LogLevel.Warning), Is.True);
        Assert.That(sut.IsEnabled(LogLevel.Debug), Is.False);
        
        initialLogger.Received(1).IsEnabled(LogLevel.Warning);
        initialLogger.Received(1).IsEnabled(LogLevel.Debug);
    }

    [Test]
    public void BeginScope_DelegatesToInitialLogger_AndReturnsScope()
    {
        const string state = "TestScope";
        var expectedScope = Substitute.For<IDisposable>();
        initialLogger.BeginScope(state).Returns(expectedScope);

        var actualScope = sut.BeginScope(state);

        Assert.That(actualScope, Is.SameAs(expectedScope));
        initialLogger.Received(1).BeginScope(state);
    }

    [Test]
    public void Log_DelegatesAllParametersToInitialLogger()
    {
        var logLevel = LogLevel.Error;
        var eventId = new EventId(42, "TestEvent");
        const string state = "LogMessage";
        var exception = new InvalidOperationException("Boom");
        Func<string, Exception?, string> formatter = (s, ex) => $"{s}: {ex?.Message}";

        sut.Log(logLevel, eventId, state, exception, formatter);

        initialLogger.Received(1).Log(logLevel, eventId, state, exception, formatter);
    }

    [Test]
    public void SetLogger_WithNull_ThrowsArgumentNullException()
    {
        // Act & Assert
        var ex = Assert.Throws<ArgumentNullException>(() => sut.SetLogger(null!));
        Assert.That(ex!.ParamName, Is.EqualTo("newLogger"));
    }

    [Test]
    public void SetLogger_UpdatesUnderlyingLogger_AndDelegatesSubsequentCalls()
    {
        var newLogger = Substitute.For<ILogger<ProxyLoggerTests>>();
        newLogger.IsEnabled(LogLevel.Information).Returns(true);
        
        var logLevel = LogLevel.Information;
        var eventId = new EventId(1);
        const string state = "SwitchedMessage";
        Func<string, Exception?, string> formatter = (s, _) => s;

        sut.SetLogger(newLogger);
        var isEnabled = sut.IsEnabled(LogLevel.Information);
        sut.Log(logLevel, eventId, state, null, formatter);
        using var _ = sut.BeginScope("NewScope");

        Assert.That(isEnabled, Is.True);

        newLogger.Received(1).IsEnabled(LogLevel.Information);
        newLogger.Received(1).Log(logLevel, eventId, state, null, formatter);
        newLogger.Received(1).BeginScope("NewScope");

        initialLogger.DidNotReceive().IsEnabled(Arg.Any<LogLevel>());
        initialLogger.DidNotReceive().Log(
            Arg.Any<LogLevel>(),
            Arg.Any<EventId>(),
            Arg.Any<string>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<string, Exception?, string>>());
        initialLogger.DidNotReceive().BeginScope(Arg.Any<string>());
    }
}