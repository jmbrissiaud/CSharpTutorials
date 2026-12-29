using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.OpenApi;
using Scalar.AspNetCore;

namespace Mis.ServerWebApplication.Web.Rest;

public static class RestExtensions
{
    private const string ScalarPrefix = "scalar";
    private const string DocumentName = "v1";

    public static IServiceCollection AddOpenApiInternal(this IServiceCollection serviceCollection)
    {
        serviceCollection.AddOpenApi(DocumentName, options =>
        {
            options.AddDocumentTransformer((document, context, cancellationToken) =>
            {
                var components = document.Components ??= new OpenApiComponents();
                var securitySchemes = components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();

                // 1. Security scheme definition
                var bearerScheme = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "Enter the JWT token returned by /api/auth/login."
                };

                securitySchemes.Add(JwtBearerDefaults.AuthenticationScheme, bearerScheme);

                return Task.CompletedTask;
            });

            options.AddOperationTransformer((operation, context, cancellationToken) =>
            {
                bool requiresAuthorization = context.Description.ActionDescriptor.EndpointMetadata
                    .OfType<IAuthorizeData>()
                    .Any();

                if (requiresAuthorization)
                {
                    operation.Security =
                    [
                        new OpenApiSecurityRequirement
                        {
                            [new OpenApiSecuritySchemeReference(JwtBearerDefaults.AuthenticationScheme, context.Document)] = []
                        }
                    ];
                }

                return Task.CompletedTask;
            });

        });

        return serviceCollection;
    }

    public static IEndpointRouteBuilder MapOpenApiInternal(this IEndpointRouteBuilder host)
    {
        host.MapOpenApi(); // Expose the OpenAPI JSON at /openapi/v1.json ((or /openapi/{documentName}.json))
        host.MapScalarApiReference();

        host.MapGet("/", () => Results.Redirect($"/{ScalarPrefix}/{DocumentName}")) // Auto redirect 
            .ExcludeFromDescription();
        return host;
    }
}
