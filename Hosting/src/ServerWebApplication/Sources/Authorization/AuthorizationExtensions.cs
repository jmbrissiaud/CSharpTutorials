using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Mis.CommonHosting.EntityFramework.Model;
using Mis.ServerWebApplication.Authentication.Server;

namespace Mis.ServerWebApplication.Authorization;

public static class AuthorizationExtensions
{
    public static IServiceCollection AddAuthorizationInternal(this IServiceCollection serviceCollection)
    {
        serviceCollection.AddScoped<IAuthorizationHandler, UserAgeAuthorizationHandler>();

        // For details see: https://learn.microsoft.com/en-us/aspnet/core/mvc/security/authorization/roles
        serviceCollection.AddAuthorization(options =>
        {
            // Definition of a custom policy
            options.AddPolicy(AuthorizationPolicies.AdminOnly, policy => 
                policy.RequireRole(AuthorizationRoles.Admin));

            options.AddPolicy(AuthorizationPolicies.Manager, policy => 
                policy.RequireRole(AuthorizationRoles.Manager, AuthorizationRoles.Admin));

            options.AddPolicy(AuthorizationPolicies.User, policy => 
                policy.RequireRole(AuthorizationRoles.User, AuthorizationRoles.Admin));

            options.AddPolicy(AuthorizationPolicies.AtMost25, policy =>
                policy.AddRequirements(new MaximumAgeRequirement(25)));

            options.AddPolicy(AuthorizationPolicies.AtLeast40, policy =>
                policy.AddRequirements(new MinimumAgeRequirement(40)));

            options.AddPolicy(AuthorizationPolicies.ApiRead, policy =>
                policy.RequireClaim(AuthenticationExtensions.ScopeClaim, AuthenticationExtensions.ApiReadScope));
        });

        return serviceCollection;
    }
}