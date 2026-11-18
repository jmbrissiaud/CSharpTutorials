using System;
using System.Linq;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Mis.CommonHosting.EntityFramework;
using Mis.ServerWebApplication.Protos;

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

    // --- 2. Secure method (restricted to administrators) ---
    [Authorize(Policy = "AdminOnly")]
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
        response.Users.AddRange(usersFromDb.Select(u => new UserDto
        {
            Id = u.Id,
            Username = u.Username,
            Roles = u.Roles
        }));

        return response;
    }
}