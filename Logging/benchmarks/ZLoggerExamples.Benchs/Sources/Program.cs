
using BenchmarkDotNet.Running;

namespace Mis.ZLoggerExamples.Benchmarks;

internal static class Program
{
    private static void Main(string[] args)
    {
        BenchmarkRunner.Run<LoggingJoinBenchmarks>();
    }
}
