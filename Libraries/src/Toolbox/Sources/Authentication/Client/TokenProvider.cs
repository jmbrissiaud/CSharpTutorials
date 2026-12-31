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
    private readonly Lock lifecycleLock = new(); // ou private readonly object lifecycleLock = new(); si < .NET 9/10

    private bool disposed;
    private int activeOperations;
    private readonly TaskCompletionSource noActiveOperations =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource disposalCompletion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool disposalStarted;

    public async Task<string> GetTokenAsync(string scope, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var gate = BeginOperation(scope);
        try
        {
            if (gate.TryGetValidToken(timeProvider.GetUtcNow(), out var cachedToken))
            {
                return cachedToken;
            }

            await gate.Semaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var now = timeProvider.GetUtcNow();
                if (gate.TryGetValidToken(now, out cachedToken))
                {
                    return cachedToken;
                }

                return await FetchAndStoreTokenAsync(gate, scope, now, ct).ConfigureAwait(false);
            }
            finally
            {
                gate.Semaphore.Release();
            }
        }
        finally
        {
            EndOperation();
        }
    }

    public async Task<string> RefreshTokenAsync(
        string scope,
        string? failedToken = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var gate = BeginOperation(scope);
        try
        {
            var nowBeforeLock = timeProvider.GetUtcNow();
            if (!string.IsNullOrEmpty(failedToken) &&
                gate.TryGetTokenIfDifferent(failedToken, nowBeforeLock, out var alreadyRefreshedToken))
            {
                return alreadyRefreshedToken;
            }

            await gate.Semaphore.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var now = timeProvider.GetUtcNow();

                if (!string.IsNullOrEmpty(failedToken) &&
                    gate.TryGetTokenIfDifferent(failedToken, now, out alreadyRefreshedToken))
                {
                    return alreadyRefreshedToken;
                }

                gate.Invalidate();
                return await FetchAndStoreTokenAsync(gate, scope, now, ct).ConfigureAwait(false);
            }
            finally
            {
                gate.Semaphore.Release();
            }
        }
        finally
        {
            EndOperation();
        }
    }

    private async Task<string> FetchAndStoreTokenAsync(
        ScopeGate gate,
        string scope,
        DateTimeOffset now,
        CancellationToken ct)
    {
        var response = await tokenClient.RequestClientCredentialsAsync(scope, ct).ConfigureAwait(false);

        var margin = TimeSpan.FromSeconds(Math.Min(60, response.Validity.TotalSeconds / 5.0));
        var lifetime = TimeSpan.FromSeconds(Math.Max(10, response.Validity.TotalSeconds)) - margin;
        var expiresAt = now + (lifetime > TimeSpan.Zero ? lifetime : TimeSpan.FromSeconds(10));

        gate.SetToken(response.AccessToken, expiresAt);
        return response.AccessToken;
    }

    private ScopeGate BeginOperation(string scope)
    {
        lock (lifecycleLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            activeOperations++;
        }

        // Si DisposeAsync a démarré entre la sortie du lock et GetOrAdd,
        // on évite de laisser un gate orphelin non disposé.
        ScopeGate gate = gates.GetOrAdd(scope, static _ => new ScopeGate());

        bool isDisposed;
        lock (lifecycleLock)
        {
            isDisposed = disposed;
        }

        if (isDisposed)
        {
            EndOperation();
            ObjectDisposedException.ThrowIf(true, this);
        }

        return gate;
    }

    private void EndOperation()
    {
        bool shouldSignal = false;
        lock (lifecycleLock)
        {
            activeOperations--;
            if (activeOperations == 0 && disposed)
            {
                shouldSignal = true;
            }
        }

        if (shouldSignal)
        {
            noActiveOperations.TrySetResult();
        }
    }

    public async ValueTask DisposeAsync()
    {
        TaskCompletionSource? waitForExistingDisposal = null;
        bool shouldSignalNow = false;

        lock (lifecycleLock)
        {
            if (disposalStarted)
            {
                waitForExistingDisposal = disposalCompletion;
            }
            else
            {
                disposalStarted = true;
                disposed = true;
                shouldSignalNow = activeOperations == 0;
            }
        }

        if (waitForExistingDisposal is not null)
        {
            await waitForExistingDisposal.Task.ConfigureAwait(false);
            return;
        }

        try
        {
            if (shouldSignalNow)
            {
                noActiveOperations.TrySetResult();
            }

            await noActiveOperations.Task.ConfigureAwait(false);

            ScopeGate[] gatesToDispose = [.. gates.Values];
            gates.Clear();

            foreach (var gate in gatesToDispose)
            {
                await gate.DisposeAsync().ConfigureAwait(false);
            }

            disposalCompletion.TrySetResult();
        }
        catch (Exception ex)
        {
            disposalCompletion.TrySetException(ex);
            throw;
        }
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
