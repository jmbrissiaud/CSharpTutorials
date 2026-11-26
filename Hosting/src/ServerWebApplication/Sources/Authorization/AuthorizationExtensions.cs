using System;
using System.IdentityModel.Tokens.Jwt;
using Microsoft.Extensions.DependencyInjection;
using Mis.CommonHosting.EntityFramework.Model;

namespace Mis.ServerWebApplication.Authorization;

public static class AuthorizationExtensions
{
    public static IServiceCollection AddAuthorizationInternal(this IServiceCollection serviceCollection)
    {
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
                policy.RequireAssertion(context =>
                {
                    var dobClaim = context.User.FindFirst(c => c.Type == JwtRegisteredClaimNames.Birthdate);

                    if (dobClaim != null && DateTime.TryParse(dobClaim.Value, out DateTime birthDate))
                    {
                        return AgeFromBirthDate(birthDate) <= 25;
                    }

                    return false; // The claim is missing or invalid
                }));

            options.AddPolicy(AuthorizationPolicies.AtLeast40, policy => 
                policy.RequireAssertion(context =>
                {
                    var dobClaim = context.User.FindFirst(c => c.Type == JwtRegisteredClaimNames.Birthdate);

                    if (dobClaim != null && DateTime.TryParse(dobClaim.Value, out DateTime birthDate))
                    {
                        return AgeFromBirthDate(birthDate) >= 40;
                    }

                    return false; // The claim is missing or invalid
                }));
        });

        return serviceCollection;
    }

    private static int AgeFromBirthDate(DateTime birthDate)
    {
        var today = DateTime.Today;
        var age = today.Year - birthDate.Year;
        if (birthDate.Date > today.AddYears(-age)) age--;
        return age;
    }
}