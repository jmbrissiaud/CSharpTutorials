using System;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Mis.Logging;

namespace Mis.CommonHosting;

public static class ProgramHelper
{
    public static void CatchAndDumpUnhandledExceptions<T>(ProxyLogger<T> proxyLogger)
    {
        AppDomain.CurrentDomain.UnhandledException += (sender, eventArgs) =>
        {
            var exception = eventArgs.ExceptionObject as Exception;
            
            // On utilise le logger disponible (bootstrap ou principal)
            proxyLogger.LogCritical(exception, 
                "Unhandled exception detected in AppDomain. The process will terminate (IsTerminating: {IsTerminating})", 
                eventArgs.IsTerminating);
        };
        TaskScheduler.UnobservedTaskException += (sender, eventArgs) =>
        {
            proxyLogger.LogError(eventArgs.Exception, "Unobserved task exception detected. The process may terminate depending on the .NET policy.");
            
            // Marks the exception as observed to prevent it from crashing the entire process (depending on .NET policy)
            eventArgs.SetObserved();
        };
    }

    public static string ToFormattedString(JsonObject hierarchicalJson)
    {
        return JsonSerializer.Serialize(hierarchicalJson, new JsonSerializerOptions 
        { 
            WriteIndented = true 
        });
    }
}