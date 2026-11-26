using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace Mis.Authentication.Client;

public sealed class TokenProvider(
    ITokenEndpointClient tokenClient,
    TimeProvider? timeProvider = null) : ITokenProvider, IAsyncDisposable
{
    private readonly TimeProvider timeProvider = timeProvider ?? TimeProvider.System;
    private readonly ConcurrentDictionary<string, ScopeGate> gates = new(StringComparer.Ordinal);
    private bool disposed;

    public async Task<string> GetTokenAsync(string scope, CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);

        var gate = GetGate(scope);

        if (gate.TryGetValidToken(timeProvider.GetUtcNow(), out var cachedToken))
        {
            return cachedToken;
        }

        await gate.Semaphore.WaitAsync(ct);
        try
        {
            var now = timeProvider.GetUtcNow();
            if (gate.TryGetValidToken(now, out cachedToken))
            {
                return cachedToken;
            }

            return await FetchAndStoreTokenAsync(gate, scope, now, ct);
        }
        finally
        {
            gate.Semaphore.Release();
        }
    }

    public async Task<string> RefreshTokenAsync(
        string scope,
        string? failedToken = null,
        CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(disposed, this);

        var gate = GetGate(scope);

        var nowBeforeLock = timeProvider.GetUtcNow();
        if (!string.IsNullOrEmpty(failedToken) &&
            gate.TryGetTokenIfDifferent(failedToken, nowBeforeLock, out var alreadyRefreshedToken))
        {
            return alreadyRefreshedToken;
        }

        await gate.Semaphore.WaitAsync(ct);
        try
        {
            var now = timeProvider.GetUtcNow();

            if (!string.IsNullOrEmpty(failedToken) &&
                gate.TryGetTokenIfDifferent(failedToken, now, out alreadyRefreshedToken))
            {
                return alreadyRefreshedToken;
            }

            gate.Invalidate();
            return await FetchAndStoreTokenAsync(gate, scope, now, ct);
        }
        finally
        {
            gate.Semaphore.Release();
        }
    }

    private async Task<string> FetchAndStoreTokenAsync(
        ScopeGate gate,
        string scope,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var response = await tokenClient.RequestClientCredentialsAsync(scope, ct);

        var margin = TimeSpan.FromSeconds(Math.Min(60, response.Validity.TotalSeconds / 5.0));
        var lifetime = TimeSpan.FromSeconds(Math.Max(10, response.Validity.TotalSeconds)) - margin;
        var expiresAt = now + (lifetime > TimeSpan.Zero ? lifetime : TimeSpan.FromSeconds(10));

        gate.SetToken(response.AccessToken, expiresAt);
        return response.AccessToken;
    }

    private ScopeGate GetGate(string scope) =>
        gates.GetOrAdd(scope, static _ => new ScopeGate());

    public async ValueTask DisposeAsync()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;

        foreach (var gate in gates.Values)
        {
            await gate.DisposeAsync();
        }

        gates.Clear();
    }

    private sealed record CachedToken(string Token, DateTimeOffset ExpiresAt);

    private sealed class ScopeGate : IAsyncDisposable
    {
        private readonly object stateLock = new();
        private CachedToken? _current;

        public SemaphoreSlim Semaphore { get; } = new(1, 1);

        public bool TryGetValidToken(DateTimeOffset now, out string token)
        {
            lock (stateLock)
            {
                if (_current is { Token.Length: > 0 } current && now < current.ExpiresAt)
                {
                    token = current.Token;
                    return true;
                }

                token = string.Empty;
                return false;
            }
        }

        public bool TryGetTokenIfDifferent(string failedToken, DateTimeOffset now, out string token)
        {
            lock (stateLock)
            {
                if (_current is { Token.Length: > 0 } current &&
                    now < current.ExpiresAt &&
                    !string.Equals(current.Token, failedToken, StringComparison.Ordinal))
                {
                    token = current.Token;
                    return true;
                }

                token = string.Empty;
                return false;
            }
        }

        public void SetToken(string token, DateTimeOffset expiresAt)
        {
            lock (stateLock)
            {
                _current = new CachedToken(token, expiresAt);
            }
        }

        public void Invalidate()
        {
            lock (stateLock)
            {
                _current = null;
            }
        }
        
        public ValueTask DisposeAsync()
        {
            Semaphore.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}