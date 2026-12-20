using System;
using System.Collections.Generic;
using System.Threading;

namespace Mis.Channels.Kitchen;

public sealed class ActiveTicket : IDisposable
{
    private readonly CancellationTokenSource cts = new();
    private int disposed;

    public ActiveTicket(
        string orderId,
        string clientId,
        string correlationId,
        int tableNumber,
        IReadOnlyList<string> dishes)
    {
        OrderId = orderId;
        ClientId = clientId;
        CorrelationId = correlationId;
        TableNumber = tableNumber;
        Dishes = dishes;
    }

    public string OrderId { get; }
    public string ClientId { get; }
    public string CorrelationId { get; }
    public int TableNumber { get; }
    public IReadOnlyList<string> Dishes { get; }
    public CancellationToken Token => cts.Token;

    public void Cancel()
    {
        if (Volatile.Read(ref disposed) == 0)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            cts.Dispose();
        }
    }
}