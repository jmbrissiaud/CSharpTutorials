using System;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Mis.CommonHosting.EntityFramework;
using Mis.CommonHosting.Protos;
using Mis.ServerWebApplication.Authorization;

namespace Mis.ServerWebApplication.Grpc.Services;

public class AppGrpcService : AppService.AppServiceBase
{
    private readonly AppDbContext dbContext;
    private readonly IWebHostEnvironment env;
    private static readonly DateTime StartTime = DateTime.UtcNow;

    public AppGrpcService(AppDbContext dbContext, IWebHostEnvironment env)
    {
        this.dbContext = dbContext;
        this.env = env;
    }

    // --- 1. Public method (equivalent of /api/status) ---
    public override Task<StatusResponse> GetStatus(StatusRequest request, ServerCallContext context)
    {
        var uptime = (long)(DateTime.UtcNow - StartTime).TotalSeconds;

        var response = new StatusResponse
        {
            Status = "Healthy",
            Version = "1.0.0",
            Environment = env.EnvironmentName,
            UptimeSeconds = uptime
        };

        return Task.FromResult(response);
    }

    // --- 2. Secure method (restricted to users) ---
    [Authorize(Policy = AuthorizationPolicies.User)]
    public override async Task<UserResponse> GetCurrentUser(EmptyRequest request, ServerCallContext context)
    {
        var principal = context.GetHttpContext()?.User;

        var userIdClaim = principal?.FindFirstValue(JwtRegisteredClaimNames.Sub)
                          ?? principal?.FindFirstValue(ClaimTypes.NameIdentifier);

        if (!int.TryParse(userIdClaim, out var userId))
        {
            throw new RpcException(new Status(StatusCode.Unauthenticated, "Invalid or missing user identifier in token."));
        }

        var user = await dbContext.Users
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.Id,
                u.Username,
                u.Age,
                u.Roles
            })
            .FirstOrDefaultAsync(context.CancellationToken);

        if (user is null)
        {
            throw new RpcException(new Status(StatusCode.NotFound, "User not found."));
        }

        // Adaptation selon les champs générés par votre fichier .proto
        var response = new UserResponse
        {
            Id = user.Id,
            Username = user.Username ?? string.Empty,
            Roles = user.Roles
        };

        return response;
    }

    // --- 3. Secure method (restricted to administrators) ---
    [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
    public override async Task<UsersResponse> GetUsers(EmptyRequest request, ServerCallContext context)
    {
        var usersFromDb = await dbContext.Users
            .Select(u => new 
            {
                u.Id,
                u.Username,
                u.Roles
            })
            .ToListAsync();

        var response = new UsersResponse();
        response.Users.AddRange(usersFromDb.Select(u => new UserResponse
        {
            Id = u.Id,
            Username = u.Username,
            Roles = u.Roles
        }));

        return response;
    }
}