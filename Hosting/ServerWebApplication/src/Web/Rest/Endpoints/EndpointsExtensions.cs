using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Mis.CommonHosting.EntityFramework;
using Mis.CommonHosting.EntityFramework.Model;
using Mis.ServerWebApplication.Authentication;
using Mis.ServerWebApplication.Authorization;
using Mis.ServerWebApplication.Web.Rest.Mapping;

namespace Mis.ServerWebApplication.Web.Rest.Endpoints;

public static class EndpointsExtensions
{
    public static WebApplication MapControllersInternal(this WebApplication app)
    {
        app.MapControllers();

        app.MapPost("/api/auth/login", async (LoginDto model, AppDbContext db, IPasswordHasher<User> passwordHasher, IConfiguration configuration) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Username == model.Username);
            if (user == null || passwordHasher.VerifyHashedPassword(user, user.PasswordHash, model.Password) == PasswordVerificationResult.Failed)
            {
                return Results.Unauthorized();
            }

            return Results.Ok(new { AccessToken = user.BuildAccessToken(configuration) });
        });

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

        app.MapGet("/api/admin/users", async (AppDbContext dbContext) =>
        {
            var users = await dbContext.Users
                .Select(u => new UserDto(u.Id, u.Username, u.Age, u.Roles))
                .ToListAsync();

            return Results.Ok(users);
        })
        .RequireAuthorization(AuthorizationPolicies.AdminOnly);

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

        app.MapPost("/api/admin/shutdown", (IHostApplicationLifetime hostLifetime) =>
        {
            // Trigger a global application shutdown asynchronously so the HTTP response
            // has time to leave for the client.
            _ = Task.Run(async () =>
            {
                await Task.Delay(500); // Small delay to let the HTTP request finish
                hostLifetime.StopApplication();
            });

            return Results.Ok(new { message = "The application is shutting down..." });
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