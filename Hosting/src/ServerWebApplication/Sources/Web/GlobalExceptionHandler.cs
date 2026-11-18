using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace Mis.ServerWebApplication.Web;

public class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        this.logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // Journalisation de l'exception non gérée avec un niveau critique ou d'erreur
        logger.LogError(exception, "Une exception non gérée est survenue lors du traitement de la requête : {Message}", exception.Message);

        // Définition du code de statut HTTP par défaut (ex: 500 Internal Server Error)
        var statusCode = StatusCodes.Status500InternalServerError;
        var title = "Erreur interne du serveur";

        // Vous pouvez affiner selon le type d'exception si nécessaire
        if (exception is UnauthorizedAccessException)
        {
            statusCode = StatusCodes.Status401Unauthorized;
            title = "Non autorisé";
        }
        else if (exception is KeyNotFoundException)
        {
            statusCode = StatusCodes.Status404NotFound;
            title = "Ressource introuvable";
        }

        // Création de la réponse normalisée (Problem Details)
        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = exception.Message,
            Instance = httpContext.Request.Path
        };

        httpContext.Response.StatusCode = statusCode;

        // Écriture de la réponse au format JSON
        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken);

        // Indique que l'exception a été entièrement traitée
        return true;
    }
}