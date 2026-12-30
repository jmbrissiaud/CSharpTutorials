Logging — ZLogger and Microsoft.Extensions.Logging tutorial

This solution demonstrates:

- Microsoft.Extensions.Logging source-generated `LoggerMessage` methods.
- ZLogger source-generated `ZLoggerMessage` methods.
- JSON and plain-text rolling file providers.
- Category-based provider routing and log-level configuration.
- Allocation-conscious char/UTF-8 join formatters.

The sample writes rolling logs below `logs/`:

- `logs/ab_YYYYMMDD_N.jsonl`: JSON logs for `MonApp.ModuleA`.
- `logs/general_YYYYMMDD_N.log`: plain-text logs for `MonApp.System`.

Run the tutorial:

```shell
dotnet run --project Logging/src/ZLoggerExamples/ZLoggerExamples.csproj
```

Run the benchmarks:

```shell
dotnet run -c Release --project Logging/benchmarks/ZLoggerExamples.Benchs/ZLoggerExamples.Benchs.csproj
```

Key files:

- `Logging/src/ZLoggerExamples/Sources/Program.cs`: provider setup and example calls.
- `MelLoggerTemplates.cs`: Microsoft.Extensions.Logging source-generated templates.
- `ZLoggerTemplates.cs`: ZLogger source-generated templates.
- `Logging/benchmarks/ZLoggerExamples.Benchs/Sources/LoggingJoinBenchmarks.cs`: join formatter and source-generated logging comparisons.