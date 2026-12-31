using System;
using System.Collections.Generic;
using System.Threading;

namespace Mis.Channels.Kitchen;

public sealed class ActiveTicket : IDisposable
{
    private const int Active = 0;
    private const int InPreparation = 1;
    private const int Cancelled = 2;
    private const int Completed = 3;

    private readonly CancellationTokenSource cts = new();
    private int disposed;
    private int lifecycle = Active;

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
        if (TryCancel())
        {
            return;
        }
    }

    public bool TryCancel()
    {
        var current = Volatile.Read(ref lifecycle);
        if (current is Cancelled or Completed ||
            Interlocked.CompareExchange(ref lifecycle, Cancelled, current) != current)
        {
            return false;
        }

        if (Volatile.Read(ref disposed) == 0)
        {
            try { cts.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        return true;
    }

    public bool TryMarkInPreparation()
    {
        var current = Volatile.Read(ref lifecycle);
        if (current is not Active and not InPreparation)
        {
            return false;
        }

        if (current == InPreparation)
        {
            return true;
        }

        return Interlocked.CompareExchange(ref lifecycle, InPreparation, Active) == Active;
    }

    public bool TryComplete()
    {
        var current = Volatile.Read(ref lifecycle);
        if (current is not Active and not InPreparation)
        {
            return false;
        }

        return Interlocked.CompareExchange(ref lifecycle, Completed, current) == current;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            cts.Dispose();
        }
    }
}
