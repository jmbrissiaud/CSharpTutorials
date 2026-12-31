using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Mis.ZLoggerExamples;
using Mis.Text;
using NUnit.Framework;

namespace Mis.ZLoggerExamples.Tests;

[TestFixture]
public sealed class LoggerTemplateTests
{
    [Test]
    public void MelTemplate_EmitsExpectedEventAndMessage()
    {
        var logger = new RecordingLogger();

        logger.MelLogBatchIds(CharJoin.Join(new[] { 10, 20 }, ", "));

        Assert.That(logger.Entries, Has.Count.EqualTo(1));
        Assert.That(logger.Entries[0].EventId, Is.EqualTo(1001));
        Assert.That(logger.Entries[0].Level, Is.EqualTo(LogLevel.Information));
        Assert.That(logger.Entries[0].Message, Is.EqualTo("Batch IDs (char array): 10, 20"));
    }

    [Test]
    public void ZLoggerTemplate_EmitsExpectedEventAndMessage()
    {
        var logger = new RecordingLogger();

        logger.ZLogOrders(Utf8Join.Join(new[] { new OrderCode(10), new OrderCode(25) }, ", "));

        Assert.That(logger.Entries, Has.Count.EqualTo(1));
        Assert.That(logger.Entries[0].EventId, Is.EqualTo(1004));
        Assert.That(logger.Entries[0].Level, Is.EqualTo(LogLevel.Information));
        Assert.That(logger.Entries[0].Message, Is.EqualTo("Orders (utf8 array): ORD-10, ORD-25"));
    }

    private sealed class RecordingLogger : ILogger
    {
        public List<LogEntry> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Entries.Add(new LogEntry(eventId.Id, logLevel, formatter(state, exception)));
        }
    }

    private sealed record LogEntry(int EventId, LogLevel Level, string Message);
}
