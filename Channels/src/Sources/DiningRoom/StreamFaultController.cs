using System.Threading;

namespace Mis.Channels.DiningRoom;

/// <summary>
/// Coordinates simulated HTTP/2 stream disruptions for resilience testing.
/// </summary>
public sealed class StreamFaultController
{
    private CancellationTokenSource disconnectCts = new();
    private string lastReason = "Simulated disconnect";

    public CancellationToken DisconnectToken => disconnectCts.Token;
    public string LastReason => lastReason;

    public void Disconnect(string reason = "Simulated disconnect")
    {
        lastReason = reason;
        var current = Interlocked.Exchange(ref disconnectCts, new CancellationTokenSource());
        try
        {
            current.Cancel();
        }
        finally
        {
            current.Dispose();
        }
    }
}