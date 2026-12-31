using System;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Mis.CommonHosting.EntityFramework;

namespace Mis.ServerWebApplication.Authorization;

public sealed record MinimumAgeRequirement(int MinAge) : IAuthorizationRequirement;

public sealed record MaximumAgeRequirement(int MaxAge) : IAuthorizationRequirement;

public sealed class UserAgeAuthorizationHandler(
    AppDbContext dbContext,
    TimeProvider timeProvider) : IAuthorizationHandler
{
    public async Task HandleAsync(AuthorizationHandlerContext context)
    {
        var subject = context.User.FindFirstValue(JwtRegisteredClaimNames.Sub);
        var username = context.User.FindFirstValue(JwtRegisteredClaimNames.Name);

        if (string.IsNullOrEmpty(subject) && string.IsNullOrEmpty(username))
        {
            return;
        }

        var user = await ResolveUserAsync(subject, username);
        if (user is null || user.BirthDate == DateTime.MinValue)
        {
            return;
        }

        var age = user.GetAge(timeProvider.GetLocalNow().LocalDateTime);

        foreach (var requirement in context.Requirements)
        {
            switch (requirement)
            {
                case MinimumAgeRequirement min when age >= min.MinAge:
                    context.Succeed(requirement);
                    break;

                case MaximumAgeRequirement max when age <= max.MaxAge:
                    context.Succeed(requirement);
                    break;
            }
        }
    }

    private async Task<CommonHosting.EntityFramework.Model.User?> ResolveUserAsync(
        string? subject,
        string? username)
    {
        if (!string.IsNullOrEmpty(subject) && int.TryParse(subject, out var userId))
        {
            return await dbContext.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Id == userId);
        }

        if (!string.IsNullOrEmpty(username))
        {
            return await dbContext.Users
                .AsNoTracking()
                .FirstOrDefaultAsync(u => u.Username == username);
        }

        return null;
    }
}
