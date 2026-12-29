using System;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.RateLimiting;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.CommonHosting.EntityFramework;
using Mis.CommonHosting.EntityFramework.Model;
using Mis.CommonHosting.Web.Rest.Mapping;
using Mis.ServerWebApplication.Authentication.Server;
using Mis.ServerWebApplication.Authorization;

namespace Mis.ServerWebApplication.Web.Rest.Endpoints;

public sealed class ShutdownCoordinator
{
    private int requested;

    public void RequestShutdown(IHostApplicationLifetime lifetime)
    {
        if (Interlocked.Exchange(ref requested, 1) != 0)
        {
            return;
        }

        // ThreadPool.QueueUserWorkItem avoids allocating a non observed task
        ThreadPool.QueueUserWorkItem(_ => lifetime.StopApplication());
    }
}

public static class EndpointsExtensions
{
    public static IServiceCollection AddEndPointsInternal(this IServiceCollection serviceCollection)
    {
        serviceCollection.AddRateLimiter(options =>
        {
            // HTTP response returned when the limit is exceeded (429 Too Many Requests).
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            options.AddPolicy("login", httpContext =>
            {
                // Clé de suivi : ici par adresse IP (avec repli si absente)
                var clientIp = httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: clientIp,
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,                 // 5 tentatives maximum
                        Window = TimeSpan.FromMinutes(1), // par fenêtre d'1 minute
                        QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                        QueueLimit = 0                   // Aucune mise en file d'attente : rejet immédiat
                    });
            });
        });

        serviceCollection.AddSingleton<ShutdownCoordinator>();

        return serviceCollection;
    }

    public static WebApplication MapControllersInternal(this WebApplication app)
    {
        app.MapControllers();

        app.MapPost("/api/auth/login", async (LoginDto model, AppDbContext db, IPasswordHasher<User> passwordHasher, IConfiguration configuration) =>
        {
            if (string.IsNullOrWhiteSpace(model.Username) ||
                string.IsNullOrEmpty(model.Password) ||
                !string.Equals(model.Scope, AuthenticationExtensions.ApiReadScope, StringComparison.Ordinal))
            {
                return Results.Unauthorized();
            }

            var user = await db.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Username == model.Username);
            if (user == null || passwordHasher.VerifyHashedPassword(user, user.PasswordHash, model.Password) == PasswordVerificationResult.Failed)
            {
                return Results.Unauthorized();
            }

            var issued = user.BuildAccessToken(configuration, model.Scope);
            return Results.Ok(new AuthTokenResponseDto(
                AccessToken: issued.Token,
                TokenType: JwtBearerDefaults.AuthenticationScheme,
                ExpiresIn: (int)issued.Validity.TotalSeconds));
        })
        .RequireRateLimiting("login");

        app.MapGet("/api/status", (ILogger<Program> logger, IConfiguration config) =>
        {
            logger.LogInformation("The /api/status route was called.");
            
            // Direct read of a configuration value
            var appName = config["AppSettings:AppName"] ?? "My .NET Application";
            
            return Results.Ok(new
            { 
                status = "Healthy", 
                application = appName,
                environment = app.Environment.EnvironmentName,
                timestamp = DateTime.UtcNow 
            });
        });

        app.MapGet("/api/users/me", async (ClaimsPrincipal principal, AppDbContext dbContext) =>
        {
            var userIdClaim = principal.FindFirstValue(JwtRegisteredClaimNames.Sub)
                                ?? principal.FindFirstValue(ClaimTypes.NameIdentifier);

            if (!int.TryParse(userIdClaim, out var userId))
            {
                return Results.Unauthorized();
            }

            var currentUser = await dbContext.Users
                .AsNoTracking()
                .Where(u => u.Id == userId)
                .Select(u => new UserDto(u.Id, u.Username, u.Age, u.Roles))
                .FirstOrDefaultAsync();

            if (currentUser is null)
            {
                return Results.NotFound(new { message = "User not found." });
            }

            return Results.Ok(currentUser);
        })
        .RequireAuthorization(AuthorizationPolicies.ApiRead, AuthorizationPolicies.User);

        app.MapGet("/api/admin/users", async (AppDbContext dbContext) =>
        {
            var users = await dbContext.Users
                .Select(u => new UserDto(u.Id, u.Username, u.Age, u.Roles))
                .ToListAsync();

            return Results.Ok(users);
        })
        .RequireAuthorization(AuthorizationPolicies.ApiRead, AuthorizationPolicies.AdminOnly);

        app.MapPut("/api/admin/users/{id}/roles", async (int id, UpdateRolesDto model, AppDbContext db) =>
        {
            var targetUser = await db.Users.FindAsync(id);
            if (targetUser == null)
            {
                return Results.NotFound(new { message = "User not found." });
            }

            // Clean up and basic validation of the entered roles
            if (string.IsNullOrWhiteSpace(model.Roles))
            {
                return Results.BadRequest(new { message = "The roles list cannot be empty." });
            }

            targetUser.Roles = model.Roles;
            await db.SaveChangesAsync();

            return Results.Ok(new { message = $"The roles for user '{targetUser.Username}' were updated: {targetUser.Roles}" });
        })
        .RequireAuthorization(AuthorizationPolicies.AdminOnly);

        app.MapPost("/api/admin/shutdown", (
            IHostApplicationLifetime hostLifetime,
            ShutdownCoordinator coordinator,
            HttpContext httpContext) =>
        {
            httpContext.Response.OnCompleted(() =>
            {
                coordinator.RequestShutdown(hostLifetime);
                return Task.CompletedTask;
            });

            return Results.Accepted("/api/admin/shutdown", new { message = "The application is shutting down..." });
        })
        .RequireAuthorization("AdminOnly");

        app.MapGet("/admin/dashboard", () => "Welcome Admin")
        .RequireAuthorization(AuthorizationPolicies.AdminOnly);

        app.MapGet("/manager/dashboard", () => "Welcome boss")
        .RequireAuthorization(AuthorizationPolicies.Manager);

        app.MapGet("/user/dashboard", () => "Welcome User")
        .RequireAuthorization(AuthorizationPolicies.User);

        app.MapGet("/user/newbie", () => "Welcome junior")
        .RequireAuthorization(AuthorizationPolicies.User, AuthorizationPolicies.AtMost25);

        app.MapGet("/user/oldie", () => "Welcome old-timer")
        .RequireAuthorization(AuthorizationPolicies.User, AuthorizationPolicies.AtLeast40);

        return app;
    }
}