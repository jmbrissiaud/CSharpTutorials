using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Mis.ServerWebApplication.Web;

public class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> logger;
    private readonly IWebHostEnvironment environment;

    public GlobalExceptionHandler(
        ILogger<GlobalExceptionHandler> logger,
        IWebHostEnvironment environment)
    {
        this.logger = logger;
        this.environment = environment;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // Log the unhandled exception at error level.
        logger.LogError(exception, "An unhandled exception occurred while processing the request: {Message}", exception.Message);

        // Define the default HTTP status code (for example, 500 Internal Server Error).
        var statusCode = StatusCodes.Status500InternalServerError;
        var title = "Internal Server Error";

        // Adapt the status and title to specific exception types when needed.
        if (exception is UnauthorizedAccessException)
        {
            statusCode = StatusCodes.Status401Unauthorized;
            title = "Unauthorized";
        }
        else if (exception is KeyNotFoundException)
        {
            statusCode = StatusCodes.Status404NotFound;
            title = "Resource not found";
        }

        // Create the standardized Problem Details response.
        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = environment.IsDevelopment()
                ? exception.Message
                : "An internal error prevented the request from being processed.",
            Instance = httpContext.Request.Path
        };

        httpContext.Response.StatusCode = statusCode;

        // Write the response as JSON.
        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);

        // Mark the exception as fully handled.
        return true;
    }
}
