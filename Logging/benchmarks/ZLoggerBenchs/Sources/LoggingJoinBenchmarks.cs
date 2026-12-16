using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Jobs;
using Microsoft.Extensions.Logging;
using Mis.Text;
using ZLogger;

namespace Mis.ZLoggerExamples.Benchmarks;

[SimpleJob(RuntimeMoniker.Net11_0, warmupCount: 3, iterationCount: 10)]
[MemoryDiagnoser]
public class LoggingJoinBenchmarks
{
    private const string CommaSeparator = ", ";
    private const string PipeSeparator = " | ";

    private ILoggerFactory zloggerInfoFactory = null!;
    private ILoggerFactory zloggerFilteredFactory = null!;
    private ILoggerFactory melInfoFactory = null!;
    private ILoggerFactory melFilteredFactory = null!;

    private ILogger zloggerInfo = null!;
    private ILogger zloggerFiltered = null!;
    private ILogger melInfo = null!;
    private ILogger melFiltered = null!;

    private string melLogPath = null!;
    private string zloggerLogPath = null!;
    private FileStream melFileStream = null!;
    private FileStream zloggerFileStream = null!;
    private BufferedStream melBufferedStream = null!;
    private BufferedStream zloggerBufferedStream = null!;

    private int[] batchIds = null!;
    private int[] metrics = null!;
    private OrderCode[] orders = null!;

    [GlobalSetup]
    public void Setup()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        batchIds = [101, 102, 103, 104, 105, 106, 107, 108];
        metrics = [12, 34, 56, 78, 90];
        orders = [new OrderCode(10), new OrderCode(25), new OrderCode(42)];

        string tempDir = Path.Combine(Path.GetTempPath(), "Mis.ZLoggerBenchmarks");
        Directory.CreateDirectory(tempDir);

        melLogPath = Path.Combine(tempDir, $"mel-{Guid.NewGuid():N}.log");
        zloggerLogPath = Path.Combine(tempDir, $"zlogger-{Guid.NewGuid():N}.log");

        // Flux fichier tamponné (64 KB) : proche d'une écriture de logs réelle sans I/O disque à chaque log
        melFileStream = new FileStream(
            melLogPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: false);
        zloggerFileStream = new FileStream(
            zloggerLogPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.Read,
            bufferSize: 4096,
            useAsync: false);

        melBufferedStream = new BufferedStream(melFileStream, bufferSize: 65536);
        zloggerBufferedStream = new BufferedStream(zloggerFileStream, bufferSize: 65536);

        zloggerInfoFactory = CreateZLoggerStreamFactory(LogLevel.Information, zloggerBufferedStream);
        zloggerFilteredFactory = CreateZLoggerStreamFactory(LogLevel.Warning, zloggerBufferedStream);
        melInfoFactory = CreateMelStreamFactory(LogLevel.Information, melBufferedStream);
        melFilteredFactory = CreateMelStreamFactory(LogLevel.Warning, melBufferedStream);

        zloggerInfo = zloggerInfoFactory.CreateLogger("Bench");
        zloggerFiltered = zloggerFilteredFactory.CreateLogger("Bench");
        melInfo = melInfoFactory.CreateLogger("Bench");
        melFiltered = melFilteredFactory.CreateLogger("Bench");
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        melBufferedStream.Flush();
        zloggerBufferedStream.Flush();

        zloggerInfoFactory.Dispose();
        zloggerFilteredFactory.Dispose();
        melInfoFactory.Dispose();
        melFilteredFactory.Dispose();

        melBufferedStream.Dispose();
        zloggerBufferedStream.Dispose();
        melFileStream.Dispose();
        zloggerFileStream.Dispose();

        TryDeleteFile(melLogPath);
        TryDeleteFile(zloggerLogPath);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch
        {
            // Ignore any exceptions during cleanup, as we don't want to fail the benchmark due to file deletion issues.
        }
    }

    private static ILoggerFactory CreateZLoggerStreamFactory(LogLevel minimumLevel, Stream targetStream) =>
        LoggerFactory.Create(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(minimumLevel);
            builder.AddZLoggerStream(targetStream);
        });

    private static ILoggerFactory CreateMelStreamFactory(LogLevel minimumLevel, Stream targetStream) =>
        LoggerFactory.Create(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(minimumLevel);
            builder.AddProvider(new RealisticStreamMelLoggerProvider(targetStream));
        });

    internal sealed class RealisticStreamMelLoggerProvider(Stream stream) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new RealisticStreamMelLogger(categoryName, stream);

        public void Dispose() { }

        private sealed class RealisticStreamMelLoggerOld(string category, Stream stream) : ILogger
        {
            [ThreadStatic]
            private static byte[]? _utf8Buffer;

            private readonly byte[] _categoryPrefixUtf8 = Encoding.UTF8.GetBytes($"] {category}: ");

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                string formattedMessage = formatter(state, exception);

                // ISO 8601 round-trip ("O" = 33 characters ASCII max)
                Span<char> timestampChars = stackalloc char[33];
                DateTimeOffset.UtcNow.TryFormat(timestampChars, out int tsLen, "O", CultureInfo.InvariantCulture);

                string levelName = logLevel.ToString();
                int maxMsgBytes = Encoding.UTF8.GetMaxByteCount(formattedMessage.Length);
                int requiredBytes = tsLen + 1 + Encoding.UTF8.GetMaxByteCount(levelName.Length) + _categoryPrefixUtf8.Length + maxMsgBytes + 1;

                byte[] buffer = _utf8Buffer ??= new byte[2048];
                if (buffer.Length < requiredBytes)
                {
                    buffer = _utf8Buffer = new byte[Math.Max(requiredBytes, buffer.Length * 2)];
                }

                Span<byte> span = buffer;
                int pos = 0;

                pos += Encoding.UTF8.GetBytes(timestampChars[..tsLen], span[pos..]);
                span[pos++] = (byte)'[';
                pos += Encoding.UTF8.GetBytes(levelName.AsSpan(), span[pos..]);
                _categoryPrefixUtf8.CopyTo(span[pos..]);
                pos += _categoryPrefixUtf8.Length;
                pos += Encoding.UTF8.GetBytes(formattedMessage.AsSpan(), span[pos..]);
                span[pos++] = (byte)'\n';

                stream.Write(span[..pos]);
            }
        }
        private sealed class RealisticStreamMelLogger(string category, Stream stream) : ILogger
        {
            private static readonly byte[][] LevelUtf8Cache =
            [
                "Trace"u8.ToArray(),
                "Debug"u8.ToArray(),
                "Information"u8.ToArray(),
                "Warning"u8.ToArray(),
                "Error"u8.ToArray(),
                "Critical"u8.ToArray(),
                "None"u8.ToArray(),
            ];

            [ThreadStatic]
            private static byte[]? utf8Buffer;

            private readonly byte[] categoryPrefixUtf8 = Encoding.UTF8.GetBytes($"] {category}: ");

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                string formattedMessage = formatter(state, exception);

                Span<char> timestampChars = stackalloc char[33];
                DateTimeOffset.UtcNow.TryFormat(timestampChars, out int tsLen, "O", CultureInfo.InvariantCulture);

                byte[] levelUtf8 = GetLevelBytes(logLevel);
                int maxMsgBytes = Encoding.UTF8.GetMaxByteCount(formattedMessage.Length);
                int requiredBytes = tsLen + 1 + levelUtf8.Length + categoryPrefixUtf8.Length + maxMsgBytes + 1;

                byte[] buffer = utf8Buffer ??= new byte[2048];
                if (buffer.Length < requiredBytes)
                {
                    buffer = utf8Buffer = new byte[Math.Max(requiredBytes, buffer.Length * 2)];
                }

                Span<byte> span = buffer;
                int pos = 0;

                pos += Encoding.UTF8.GetBytes(timestampChars[..tsLen], span[pos..]);
                span[pos++] = (byte)'[';
                levelUtf8.CopyTo(span[pos..]);
                pos += levelUtf8.Length;
                categoryPrefixUtf8.CopyTo(span[pos..]);
                pos += categoryPrefixUtf8.Length;
                pos += Encoding.UTF8.GetBytes(formattedMessage.AsSpan(), span[pos..]);
                span[pos++] = (byte)'\n';

                stream.Write(span[..pos]);
            }

            private static byte[] GetLevelBytes(LogLevel logLevel)
            {
                int index = (int)logLevel;
                return (uint)index < (uint)LevelUtf8Cache.Length
                    ? LevelUtf8Cache[index]
                    : Encoding.UTF8.GetBytes(logLevel.ToString());
            }
        }
    }

    // --- Isolated : helpers only (without logger) ---

    [Benchmark(Description = "Helper only: CharJoin(int[])")]
    public object Helper_CharJoin() => CharJoin.Join(batchIds, CommaSeparator);

    [Benchmark(Description = "Helper only: Utf8Join(int[])")]
    public object Helper_Utf8Join() => Utf8Join.Join(metrics, PipeSeparator);

    [Benchmark(Description = "Helper only: string.Join(int[])")]
    public string Helper_StringJoin() => string.Join(CommaSeparator, batchIds);

    // --- Active (Information) : CharJoin / Utf8Join ---

    [Benchmark(Description = "MEL: LogInformation + Char/Utf8Join")]
    public void Mel_LogInformation_Join_Enabled()
    {
        melInfo.LogInformation(
            "Batch IDs: {Ids}, Orders: {Orders}",
            CharJoin.Join(batchIds, CommaSeparator),
            Utf8Join.Join(orders, CommaSeparator));
    }

    [Benchmark(Description = "MEL: [LoggerMessage] + CharJoin(int[])")]
    public void Mel_SourceGen_CharJoin_Enabled()
    {
        melInfo.MelLogBatchIds(CharJoin.Join(batchIds, CommaSeparator));
    }

    [Benchmark(Description = "MEL: [LoggerMessage] + Utf8Join(int[])")]
    public void Mel_SourceGen_Utf8Join_Enabled()
    {
        melInfo.MelLogMetrics(Utf8Join.Join(metrics, PipeSeparator));
    }

    [Benchmark(Description = "ZLogger: ZLogInformation + Char/Utf8Join")]
    public void ZLogger_ZLogInformation_Join_Enabled()
    {
        zloggerInfo.ZLogInformation(
            $"Batch IDs: {CharJoin.Join(batchIds, CommaSeparator)}, Orders: {Utf8Join.Join(orders, CommaSeparator)}");
    }

    [Benchmark(Description = "ZLogger: [ZLoggerMessage] + CharJoin(int[])")]
    public void ZLogger_SourceGen_CharJoin_Enabled()
    {
        zloggerInfo.ZLogBatchIds(CharJoin.Join(batchIds, CommaSeparator));
    }

    [Benchmark(Description = "ZLogger: [ZLoggerMessage] + Utf8Join(int[])")]
    public void ZLogger_SourceGen_Utf8Join_Enabled()
    {
        zloggerInfo.ZLogMetrics(Utf8Join.Join(metrics, PipeSeparator));
    }

    // --- Baselines : string.Join and raw arrays ---

    [Benchmark(Description = "MEL: [LoggerMessage] + string.Join")]
    public void Mel_SourceGen_StringJoin_Enabled()
    {
        melInfo.MelLogBatchIdsString(string.Join(CommaSeparator, batchIds));
    }

    [Benchmark(Description = "ZLogger: [ZLoggerMessage] + string.Join")]
    public void ZLogger_SourceGen_StringJoin_Enabled()
    {
        zloggerInfo.ZLogBatchIdsString(string.Join(CommaSeparator, batchIds));
    }

    [Benchmark(Description = "MEL: LogInformation + raw int[]")]
    public void Mel_LogInformation_RawArray_Enabled()
    {
        melInfo.LogInformation("Batch IDs: {Ids}", batchIds);
    }

    [Benchmark(Description = "ZLogger: ZLogInformation + raw int[]")]
    public void ZLogger_ZLogInformation_RawArray_Enabled()
    {
        zloggerInfo.ZLogInformation($"Batch IDs: {batchIds}");
    }

    // --- Filtered (Information ignored as minimum = Warning) ---

    [Benchmark(Description = "MEL: LogInformation (filtered)")]
    public void Mel_LogInformation_Filtered()
    {
        melFiltered.LogInformation("Batch IDs: {Ids}", CharJoin.Join(batchIds, CommaSeparator));
    }

    [Benchmark(Description = "MEL: [LoggerMessage] (filtered)")]
    public void Mel_SourceGen_Filtered()
    {
        melFiltered.MelLogBatchIds(CharJoin.Join(batchIds, CommaSeparator));
    }

    [Benchmark(Description = "ZLogger: ZLogInformation (filtered)")]
    public void ZLogger_ZLogInformation_Filtered()
    {
        zloggerFiltered.ZLogInformation($"Batch IDs: {CharJoin.Join(batchIds, CommaSeparator)}");
    }

    [Benchmark(Description = "ZLogger: [ZLoggerMessage] (filtered)")]
    public void ZLogger_SourceGen_Filtered()
    {
        zloggerFiltered.ZLogBatchIds(CharJoin.Join(batchIds, CommaSeparator));
    }
}