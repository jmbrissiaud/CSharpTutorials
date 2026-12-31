using System;
using System.Threading;

namespace Mis.Channels.DiningRoom;

/// <summary>
/// Coordinates simulated HTTP/2 stream disruptions for resilience testing.
/// </summary>
public sealed class StreamFaultController : IDisposable
{
    private const string DefaultDisconnectReason = "Simulated disconnect";
    private sealed record FaultState(CancellationTokenSource Cts, string Reason);

    private FaultState? state = new(new CancellationTokenSource(), DefaultDisconnectReason);

    public CancellationToken DisconnectToken =>
        (Volatile.Read(ref state) ?? throw new ObjectDisposedException(nameof(StreamFaultController))).Cts.Token;

    public string LastReason =>
        (Volatile.Read(ref state) ?? throw new ObjectDisposedException(nameof(StreamFaultController))).Reason;

    public void Disconnect(string reason = DefaultDisconnectReason)
    {
        var next = new FaultState(new CancellationTokenSource(), reason);
        var previous = Interlocked.Exchange(ref state, next);

        if (previous is null)
        {
            next.Cts.Dispose();
            return;
        }

        previous.Cts.Cancel();
        previous.Cts.Dispose();
    }

    public void Dispose()
    {
        var current = Interlocked.Exchange(ref state, null);
        if (current is null)
        {
            return;
        }

        current.Cts.Cancel();
        current.Cts.Dispose();
    }
}
