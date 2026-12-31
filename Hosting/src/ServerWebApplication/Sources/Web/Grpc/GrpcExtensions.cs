using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Mis.ServerWebApplication.Grpc.Services;

namespace Mis.ServerWebApplication.Web.Grpc;

public static class GrpcExtensions
{
    public static WebApplicationBuilder AddGrpcInternal(this WebApplicationBuilder builder)
    {
        builder.Services.AddGrpc();
        if (builder.Environment.IsDevelopment())
        {
            builder.Services.AddGrpcReflection();
        }

        return builder;
    }

    public static WebApplication MapGrpcInternal(this WebApplication host)
    {
        host.MapGrpcService<AppGrpcService>();
        if (host.Environment.IsDevelopment())
        {
            host.MapGrpcReflectionService();
        }

        return host;
    }
}
