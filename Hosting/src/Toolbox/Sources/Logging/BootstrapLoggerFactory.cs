using System;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;

namespace Mis.Logging;

public static class BootstrapLoggerFactory
{
    public static ILoggerFactory CreateBootstrapLoggerFactory()
    {
        return LoggerFactory.Create(logging =>
        {
            logging.ClearProviders();
            
            // On Windows, use event viewer
            if (OperatingSystem.IsWindows())
            {
                AddWindowsEventLog(logging);
            }
            else
            {
                // On linux and macOS, use console logging
                logging.AddConsole(); 
            }
        });
    }

    [SupportedOSPlatform("windows")]
    private static void AddWindowsEventLog(ILoggingBuilder logging)
    {
        logging.AddEventLog();
        // If SourceName was not previously registered, EventLog will generate error
        // So by default keep ".Net Runtile" as SourceName
        /*logging.AddEventLog(eventLogSettings =>
        {
            eventLogSettings.SourceName = Assembly.GetExecutingAssembly().GetName().Name;
        });*/
    }
}