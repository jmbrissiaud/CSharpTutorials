# .NET Generic Host & Web Application Tutorial

This tutorial presents foundational examples using **[Microsoft.Extensions.Hosting](https://learn.microsoft.com/en-us/dotnet/core/extensions/generic-host?tabs=appbuilder)**, covering the architecture and initialization lifecycle of applications

* **[Logging](https://learn.microsoft.com/en-us/dotnet/core/extensions/logging/overview?tabs=command-line)** (powered by [ZLogger](https://github.com/Cysharp/ZLogger) for zero-allocation structured logging)
* **[Configuration](https://learn.microsoft.com/en-us/dotnet/core/extensions/configuration)** (iterative loading, variable interpolation, and source tracking)
* **[Dependency Injection](https://learn.microsoft.com/en-us/dotnet/core/extensions/dependency-injection/overview)**
* **Services:** [Service Lifecycle](https://learn.microsoft.com/en-us/dotnet/core/extensions/workers) & [BackgroundServices](https://learn.microsoft.com/en-us/dotnet/core/extensions/workers)

---

## 🔄 Initialization Pipeline

Application startup often introduces circular dependencies (such as needing a logger before the Dependency Injection container is built, or reading configuration before secrets are decrypted). The diagram below illustrates how this solution resolves these challenges sequentially:

```mermaid
graph TD
    A[1. Temporary Bootstrap Logger] --> B[2. Multi-level Configuration Loading]
    B --> C[3. Final Generic Host & ZLogger Construction]
    C --> D[4. Variable Interpolation & AES/Vault Decryption]
    D --> E[5. Dependency injection and services initialization]
    E --> F[6. Host execution]
```

---

## 🏗️ Solution Architecture

The repository is divided into four main projects:

| Project | Description |
| :--- | :--- |
| **[Toolbox](../Libraries/src/Toolbox/Toolbox.csproj)** | Reusable utility classes designed to be shared across any project. |
| **[CommonHosting](src/CommonHosting)** | Core implementation examples for logging, configuration, EF Core, services, and security. |
| **[ServerHostApplication](src/ServerHostApplication)** | A standard console host application integrating all `CommonHosting` features. |
| **[ServerWebApplication](src/ServerWebApplication)** | A self-hosted [Kestrel](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel) web application extending the host lifecycle with REST and gRPC APIs. |

---

## ▶️ Run

Build the complete solution:

```shell
dotnet build Hosting/Hosting.slnx
```

Run the generic host tutorial:

```shell
dotnet run --project Hosting/src/ServerHostApplication/ServerHostApplication.csproj --launch-profile Development
```

Run the web application tutorial:

```shell
dotnet run --project Hosting/src/ServerWebApplication/ServerWebApplication.csproj --launch-profile Development
```

The Development launch profile opens Scalar at `https://localhost:12345/scalar/v1`. The same application also listens on `http://localhost:12346`.

To stop either application, use `Ctrl+C`. The web application can also be stopped with an authenticated `POST /api/admin/shutdown` request.

---

## 📦 Project Details

### 1. [CommonHosting](src/CommonHosting)
Provides modular building blocks and implementation examples:

* **[Logging](src/CommonHosting/Sources/Logging):** Initializes [ZLogger](https://github.com/Cysharp/ZLogger) for zero-allocation structured logging.
* **[Configuration](src/CommonHosting/Sources/Configuration):** Helpers to resolve variable placeholders and decrypt secrets retrieved from a vault.
* **[EntityFramework](src/CommonHosting/Sources/EntityFramework):** Basic [Entity Framework Core](https://learn.microsoft.com/en-us/ef/core/) setup using a local [SQLite](https://learn.microsoft.com/en-us/ef/core/get-started/overview/first-app?tabs=netcore-cli) database file to manage users.
* **[HostedServices](src/CommonHosting/Sources/HostedServices):** Sample background services integrated into the host lifecycle.
  * **DummyHostedService** Just to show the different lifecycle steps
  * **DummyBackgroundService** Shows background service simulating client API endlessly requesting **ServerWebApplication**
* **[Security](src/CommonHosting/Sources/Security):**
  * **[Crypt](src/CommonHosting/Sources/Security/Crypt):** AES symmetric encryption example for decoding configuration entries.
  * **[Vault](src/CommonHosting/Sources/Security/Vault):** Simulates a secret vault service with a local backup fallback in case of unavailability.

> **⚠️ Security Warning:** The `Security` module is a simplified, **unsafe** implementation created solely for demonstration purposes (e.g., encryption keys are stored locally). In production, always use **[ASP.NET Core Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/introduction)** or a dedicated secret manager.

---

### 2. [ServerHostApplication](src/ServerHostApplication)
A console-based host application demonstrating the complete startup pipeline:

1. **Layered Configuration:** Loads default, environment-specific (`Prod`/`Dev`), and instance-specific configuration files.
2. **Bootstrap Logging:** Instantiates an early bootstrap logger to catch startup crashes before the main host is built.
3. **Early Final Logger:** Configures the primary logger ahead of the host build to capture logs as early as possible.
4. **Secret Resolution:** Enriches configuration by resolving variables and decrypting vault secrets.
5. **Database & Services:** Connects to the SQLite database via EF Core and runs sample background services indefinitely.

---

### 3. [ServerWebApplication](src/ServerWebApplication)
Builds upon `ServerHostApplication` using an asynchronous lifecycle on **[Kestrel](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel)**:

* **REST API:** [Minimal APIs](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis) secured with [JWT](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/configure-jwt-bearer-authentication) Bearer [Authentication](src/ServerWebApplication/Sources/Authentication) and [Authorization](src/ServerWebApplication/Sources/Authorization).
* **gRPC:** [gRPC services](https://learn.microsoft.com/en-us/aspnet/core/grpc/basics) configured with authentication and authorization.
* **Documentation & TLS:** Automatic endpoint documentation via [OpenAPI](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/overview) and self-signed certificate generation for local development.

---

## 🧩 Solving Real-World "Chicken-and-Egg" Problems

Application initialization often presents circular dependencies (e.g., needing configuration to set up logging, while needing logging to report configuration errors). Here is how this repository addresses them:

| Challenge | Solution | Implementation |
| :--- | :--- | :--- |
| **Logging before the logger is built** (or catching logger init crashes) | Use a temporary bootstrap logger during startup. | `Logging.BootstrapLoggerFactory` |
| **Inspecting configuration safely** without leaking sensitive values | Dump hierarchical JSON showing where each value came from while masking secrets. | `ConfigurationSourceTracker.BuildHierarchicalJsonWithSources` |
| **Loading dynamic config files** defined inside initial config files | Extend the configuration builder iteratively during startup. | `ServerHostApplication.Program` |
| **Resolving variables & secrets** inside configuration values | Post-process the configuration tree to interpolate variables and decrypt secrets. | `ConfigurationExtensions.ResolveVariables`<br>`ConfigurationExtensions.DecryptConfigurationTree` |
| **Resilience when the Secret Vault is down** | Cache and back up vault secrets locally using encryption. | [ASP.NET Core Data Protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/introduction) |