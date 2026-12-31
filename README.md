# C# Tutorials

[![Hippocratic License HL3-CORE](https://img.shields.io/static/v1?label=Hippocratic%20License&message=HL3-CORE&labelColor=5e2751&color=bc8c3d)](https://firstdonoharm.dev/version/3/0/core.html)

A collection of focused .NET 11 tutorials and sample applications. Each top-level folder contains a separate solution; shared build settings and NuGet package versions are managed from the repository root.

## Tutorials

| Area | What it demonstrates | Guide |
|---|---|---|
| **Libraries** | Reusable Toolbox APIs shared by the other solutions. | [Libraries/README.md](Libraries/README.md) |
| **Channels** | Producer-consumer pipelines with `System.Threading.Channels`, backpressure, cancellation, and bidirectional gRPC. | [Channels/README.md](Channels/README.md) |
| **Hosting** | Generic Host startup, configuration, dependency injection, logging, background services, and REST/gRPC web hosting. | [Hosting/README.md](Hosting/README.md) |
| **Logging** | Microsoft.Extensions.Logging and ZLogger, structured logging, provider routing, rolling files, and benchmarks. | [Logging/README.md](Logging/README.md) |

## Shared Toolbox

The [Toolbox project](Libraries/src/Toolbox/Toolbox.csproj) contains utilities used across the tutorials:

- **Authentication** — client-credentials token caching and refresh, with per-scope request coordination.
- **Cache** — a bounded LRU workflow-step tracker with expiration and correlation identifiers.
- **Logging** — bootstrap and proxy loggers, logger-provider integration, filtering helpers, and ZLogger registration extensions.
- **Memory** — synchronous and asynchronous disposable helpers.
- **Networking** — capped exponential backoff with configurable jitter.
- **Text** — pattern-based value mapping and span-based character/UTF-8 join formatters.

The APIs are covered by the [Toolbox.Tests project](Libraries/tests/Toolbox.Tests/Toolbox.Tests.csproj).

## Build and test

Install the .NET 11 SDK, then run commands from the repository root. For example:

```shell
dotnet build Libraries/Libraries.slnx
dotnet build Channels/Channels.slnx
dotnet build Hosting/Hosting.slnx
dotnet build Logging/Logging.slnx
```

The current test projects are:

```shell
dotnet test Libraries/tests/Toolbox.Tests/Toolbox.Tests.csproj
dotnet test Channels/tests/Channels.Tests.csproj
dotnet test Hosting/tests/CommonHosting.Tests/CommonHosting.Tests.csproj
dotnet test Hosting/tests/ServerHostApplication.Tests/ServerHostApplication.Tests.csproj
dotnet test Hosting/tests/ServerWebApplication.Tests/ServerWebApplication.Tests.csproj
dotnet test Logging/tests/ZLoggerExamples.Tests/ZLoggerExamples.Tests.csproj
```

## Run the samples

```shell
dotnet run --project Channels/src/Channels.csproj
dotnet run --project Hosting/src/ServerHostApplication/ServerHostApplication.csproj --launch-profile Development
dotnet run --project Hosting/src/ServerWebApplication/ServerWebApplication.csproj --launch-profile Development
dotnet run --project Logging/src/ZLoggerExamples/ZLoggerExamples.csproj
```

See each solution guide for configuration details, scenarios, and benchmark instructions.

## Shared configuration

- [`Directory.Build.props`](Directory.Build.props) sets common framework and build metadata.
- [`Directory.Packages.props`](Directory.Packages.props) centrally manages NuGet package versions.
- The repository is licensed under the [Hippocratic License 3.0 core](LICENSE).
