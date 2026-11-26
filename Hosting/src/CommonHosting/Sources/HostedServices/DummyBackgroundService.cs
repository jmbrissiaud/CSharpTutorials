using System;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Google.Protobuf;
using Grpc.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.CommonHosting.Protos;
using static Mis.CommonHosting.Protos.AppService;

namespace Mis.CommonHosting.HostedServices;

public class DummyBackgroundService : BackgroundService, IAsyncDisposable
{
    public const string HttpClientServiceProviderKey = "ApiClient";

    private readonly ILogger<DummyBackgroundService> logger;
    private readonly IHttpClientFactory httpClientFactory;
    private readonly AppServiceClient grpcClient;
    private readonly string endpointUrl; // TODO Useless
    private readonly PeriodicTimer timer = new(TimeSpan.FromMinutes(1));

    public DummyBackgroundService(
        IConfiguration configuration,
        IHttpClientFactory httpClientFactory,
        AppServiceClient grpcClient,
        ILogger<DummyBackgroundService> logger)
    {
        this.logger = logger;
        this.httpClientFactory = httpClientFactory; 
        this.grpcClient = grpcClient; 
        endpointUrl = configuration["Urls"]?.Split(";")?.FirstOrDefault()
            ?? throw new InvalidOperationException("'Urls' is missing in configuration");
   }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation("Service is started");

        try
        {
            // Loop until the service is stopped or cancellation is requested
            do
            {
                await ProcessBatchRestAsync(stoppingToken);
                await ProcessBatchGrpcAsync(stoppingToken);
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Service is stopping due to cancellation request.");
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Service thrown critical exception. The service will stop.");
            throw; // Propagate the exception to let the host know that the service has failed.
        }
        finally
        {
            logger.LogInformation("Service is stopped.");
        }
    }

    private async Task ProcessBatchRestAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("ProcessBatchRestAsync started at {Time}.", DateTimeOffset.UtcNow);

        try
        {
            HttpClient client = httpClientFactory.CreateClient(HttpClientServiceProviderKey);

            using (HttpResponseMessage retryResponse = await SendNoRightRequiredGetAsync(client, cancellationToken))
            {
                retryResponse.EnsureSuccessStatusCode();

                await LogJsonPayloadAsync(retryResponse, cancellationToken);
            }

            using (HttpResponseMessage retryResponse = await SendAllowedGetAsync(client, cancellationToken))
            {
                retryResponse.EnsureSuccessStatusCode();

                await LogJsonPayloadAsync(retryResponse, cancellationToken);
            }

            using (HttpResponseMessage retryResponse = await SendNotAllowedGetAsync(client, cancellationToken))
            {
                retryResponse.EnsureSuccessStatusCode();

                await LogJsonPayloadAsync(retryResponse, cancellationToken);
            }
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "HTTP error while calling {Url}. Will retry on next tick.", endpointUrl);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Invalid JSON received from {Url}.", endpointUrl);
        }

        logger.LogInformation("ProcessBatchRestAsync completed at {Time}.", DateTimeOffset.UtcNow);
    }

    private async Task ProcessBatchGrpcAsync(CancellationToken cancellationToken)
    {
        logger.LogInformation("ProcessBatchGrpcAsync started at {Time}.", DateTimeOffset.UtcNow);

        try
        {
            // 1. Public access : GetStatus
            StatusResponse status = await grpcClient.GetStatusAsync(
                new StatusRequest(),
                cancellationToken: cancellationToken);

            logger.LogInformation("gRPC GetStatus response: {Payload}", JsonFormatter.Default.Format(status));

            // 2. Restricted to User role : GetCurrentUser
            UserResponse currentUser = await grpcClient.GetCurrentUserAsync(
                new EmptyRequest(),
                //headers: userHeaders,
                cancellationToken: cancellationToken);

            logger.LogInformation("gRPC GetCurrentUser response: {Payload}", JsonFormatter.Default.Format(currentUser));

            // 3. Restricted to Admin role : GetCurrentUser

            UsersResponse users = await grpcClient.GetUsersAsync(
                new EmptyRequest(),
                //headers: adminHeaders,
                cancellationToken: cancellationToken);

            logger.LogInformation("gRPC GetUsers response: {Payload}", JsonFormatter.Default.Format(users));
        }
        catch (RpcException ex) when (ex.StatusCode is StatusCode.PermissionDenied or StatusCode.Unauthenticated)
        {
            logger.LogWarning(ex, "gRPC authorization/authentication failed ({StatusCode}): {Detail}", ex.StatusCode, ex.Status.Detail);
        }
        catch (RpcException ex)
        {
            logger.LogWarning(ex, "gRPC error ({StatusCode}) while calling {GrpcUrl}. Will retry on next tick.", ex.StatusCode, endpointUrl);
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Invalid JSON received from {Url}.", endpointUrl);
        }

        logger.LogInformation("ProcessBatchGrpcAsync completed at {Time}.", DateTimeOffset.UtcNow);
    }

    private static Task<HttpResponseMessage> SendNoRightRequiredGetAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/status");
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> SendAllowedGetAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/users/me");
        return client.SendAsync(request, cancellationToken);
    }

    private static Task<HttpResponseMessage> SendNotAllowedGetAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/admin/users");
        return client.SendAsync(request, cancellationToken);
    }

    private async Task LogJsonPayloadAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        JsonElement payload = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken);

        logger.LogInformation(
            "Received JSON response from {Url}: {JsonPayload}",
            endpointUrl,
            payload);
    }

    public ValueTask DisposeAsync()
    {
        timer.Dispose();

        logger.LogInformation("Service is disposed.");
        return ValueTask.CompletedTask;
    }
}