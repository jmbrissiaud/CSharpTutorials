using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using NUnit.Framework;

namespace Mis.Authentication.Client.Tests;

[TestFixture]
public sealed class TokenProviderTests
{
    private FakeTimeProvider timeProvider = null!;
    private ITokenEndpointClient tokenClient = null!;
    private TokenProvider sut = null!;

    [SetUp]
    public void SetUp()
    {
        timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 11, 26, 12, 0, 0, TimeSpan.Zero));
        tokenClient = Substitute.For<ITokenEndpointClient>();
        sut = new TokenProvider(tokenClient, timeProvider);
    }

    [TearDown]
    public async Task TearDown()
    {
        await sut.DisposeAsync();
    }

    [Test]
    public async Task GetTokenAsync_FirstCall_FetchesAndCachesToken()
    {
        tokenClient.RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>())
            .Returns(new TokenResponse("tok-1", TimeSpan.FromMinutes(10)));

        var first = await sut.GetTokenAsync("api.read");
        var second = await sut.GetTokenAsync("api.read");

        Assert.That(first, Is.EqualTo("tok-1"));
        Assert.That(second, Is.EqualTo("tok-1"));
        await tokenClient.Received(1).RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetTokenAsync_WhenTokenExpiresIncludingMargin_RefreshesToken()
    {
        // Validity = 300s => margin = min(60, 300/5) = 60s => lifetime = 240s (expires at +240s)
        tokenClient.RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>())
            .Returns(
                new TokenResponse("tok-1", TimeSpan.FromSeconds(300)),
                new TokenResponse("tok-2", TimeSpan.FromSeconds(300)));

        var initial = await sut.GetTokenAsync("api.read");
        Assert.That(initial, Is.EqualTo("tok-1"));

        timeProvider.Advance(TimeSpan.FromSeconds(239));
        var beforeExpiry = await sut.GetTokenAsync("api.read");
        Assert.That(beforeExpiry, Is.EqualTo("tok-1"));
        await tokenClient.Received(1).RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>());

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        var afterExpiry = await sut.GetTokenAsync("api.read");
        Assert.That(afterExpiry, Is.EqualTo("tok-2"));
        await tokenClient.Received(2).RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetTokenAsync_VeryShortValidity_EnforcesMinimumLifetimeFloor()
    {
        // Validity = 2s => max(10, 2) = 10s; margin = min(60, 0.4) = 0.4s => lifetime = 9.6s (expires at +9.6s)
        tokenClient.RequestClientCredentialsAsync("short", Arg.Any<CancellationToken>())
            .Returns(
                new TokenResponse("tok-short-1", TimeSpan.FromSeconds(2)),
                new TokenResponse("tok-short-2", TimeSpan.FromSeconds(2)));

        await sut.GetTokenAsync("short");

        timeProvider.Advance(TimeSpan.FromSeconds(9));
        Assert.That(await sut.GetTokenAsync("short"), Is.EqualTo("tok-short-1"));

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        Assert.That(await sut.GetTokenAsync("short"), Is.EqualTo("tok-short-2"));
    }

    [Test]
    public async Task GetTokenAsync_ShortValidityWithPositiveMargin_CalculatesExpectedLifetime()
    {
        // Validity = 20s => max(10, 20) = 20s; margin = min(60, 4) = 4s => lifetime = 16s (expires at +16s)
        tokenClient.RequestClientCredentialsAsync("s20", Arg.Any<CancellationToken>())
            .Returns(
                new TokenResponse("t1", TimeSpan.FromSeconds(20)),
                new TokenResponse("t2", TimeSpan.FromSeconds(20)));

        await sut.GetTokenAsync("s20");

        timeProvider.Advance(TimeSpan.FromSeconds(15));
        Assert.That(await sut.GetTokenAsync("s20"), Is.EqualTo("t1"));

        timeProvider.Advance(TimeSpan.FromSeconds(2));
        Assert.That(await sut.GetTokenAsync("s20"), Is.EqualTo("t2"));
    }

    [Test]
    public async Task GetTokenAsync_DifferentScopes_MaintainIndependentTokensAndGates()
    {
        tokenClient.RequestClientCredentialsAsync("scope.a", Arg.Any<CancellationToken>())
            .Returns(new TokenResponse("token-a", TimeSpan.FromMinutes(5)));
        tokenClient.RequestClientCredentialsAsync("scope.b", Arg.Any<CancellationToken>())
            .Returns(new TokenResponse("token-b", TimeSpan.FromMinutes(5)));

        var a = await sut.GetTokenAsync("scope.a");
        var b = await sut.GetTokenAsync("scope.b");

        Assert.That(a, Is.EqualTo("token-a"));
        Assert.That(b, Is.EqualTo("token-b"));
        await tokenClient.Received(1).RequestClientCredentialsAsync("scope.a", Arg.Any<CancellationToken>());
        await tokenClient.Received(1).RequestClientCredentialsAsync("scope.b", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task GetTokenAsync_ConcurrentColdCalls_DeduplicatesEndpointRequest()
    {
        var gate = new TaskCompletionSource<TokenResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        tokenClient.RequestClientCredentialsAsync("shared", Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);

        var t1 = sut.GetTokenAsync("shared");
        var t2 = sut.GetTokenAsync("shared");
        var t3 = sut.GetTokenAsync("shared");

        await tokenClient.Received(1).RequestClientCredentialsAsync("shared", Arg.Any<CancellationToken>());

        gate.SetResult(new TokenResponse("dedup-token", TimeSpan.FromMinutes(5)));
        var results = await Task.WhenAll(t1, t2, t3);

        Assert.That(results, Is.EqualTo(new[] { "dedup-token", "dedup-token", "dedup-token" }));
    }

    [Test]
    public async Task RefreshTokenAsync_WhenFailedTokenAlreadySuperseded_ReturnsCurrentTokenWithoutCallingEndpoint()
    {
        tokenClient.RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>())
            .Returns(new TokenResponse("fresh-token", TimeSpan.FromMinutes(5)));

        var initial = await sut.GetTokenAsync("api.write");
        Assert.That(initial, Is.EqualTo("fresh-token"));

        var refreshed = await sut.RefreshTokenAsync("api.write", failedToken: "stale-token");

        Assert.That(refreshed, Is.EqualTo("fresh-token"));
        await tokenClient.Received(1).RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RefreshTokenAsync_WhenFailedTokenMatchesCurrent_InvalidatesAndFetchesNewToken()
    {
        tokenClient.RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>())
            .Returns(
                new TokenResponse("old-token", TimeSpan.FromMinutes(10)),
                new TokenResponse("new-token", TimeSpan.FromMinutes(10)));

        var current = await sut.GetTokenAsync("api.write");
        var refreshed = await sut.RefreshTokenAsync("api.write", failedToken: current);

        Assert.That(refreshed, Is.EqualTo("new-token"));
        Assert.That(await sut.GetTokenAsync("api.write"), Is.EqualTo("new-token"));
        await tokenClient.Received(2).RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RefreshTokenAsync_WithoutFailedToken_ForcesRefresh()
    {
        tokenClient.RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>())
            .Returns(
                new TokenResponse("token-1", TimeSpan.FromMinutes(10)),
                new TokenResponse("token-2", TimeSpan.FromMinutes(10)));

        await sut.GetTokenAsync("api.write");
        var refreshed = await sut.RefreshTokenAsync("api.write", failedToken: null);

        Assert.That(refreshed, Is.EqualTo("token-2"));
        await tokenClient.Received(2).RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RefreshTokenAsync_ConcurrentWithSameFailedToken_DeduplicatesAndReleasesSemaphore()
    {
        var endpointStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var endpointComplete = new TaskCompletionSource<TokenResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        var callCount = 0;

        tokenClient.RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                callCount++;
                if (callCount == 1)
                {
                    return Task.FromResult(new TokenResponse("token-v1", TimeSpan.FromMinutes(10)));
                }

                endpointStarted.TrySetResult();
                return endpointComplete.Task;
            });

        var v1 = await sut.GetTokenAsync("api.write");

        var refresh1 = sut.RefreshTokenAsync("api.write", failedToken: v1);
        await endpointStarted.Task;

        var refresh2 = sut.RefreshTokenAsync("api.write", failedToken: v1);

        endpointComplete.SetResult(new TokenResponse("token-v2", TimeSpan.FromMinutes(10)));

        var results = await Task.WhenAll(refresh1, refresh2);
        Assert.That(results, Is.EqualTo(new[] { "token-v2", "token-v2" }));
        Assert.That(callCount, Is.EqualTo(2));
    }

    [Test]
    public async Task GetTokenAsync_WhenEndpointThrows_ReleasesSemaphoreSoSubsequentCallCanSucceed()
    {
        tokenClient.RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>())
            .Returns(
                _ => Task.FromException<TokenResponse>(new InvalidOperationException("Endpoint failure")),
                _ => Task.FromResult(new TokenResponse("recovered-token", TimeSpan.FromMinutes(5))));

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await sut.GetTokenAsync("api.read"));

        var token = await sut.GetTokenAsync("api.read");
        Assert.That(token, Is.EqualTo("recovered-token"));
    }

    [Test]
    public async Task GetTokenAsync_WhenCancelledWhileWaitingForLock_ThrowsOperationCanceledException()
    {
        var gate = new TaskCompletionSource<TokenResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        tokenClient.RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);

        var firstCall = sut.GetTokenAsync("api.read");

        using var cts = new CancellationTokenSource();
        var secondCall = sut.GetTokenAsync("api.read", cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await secondCall);

        gate.SetResult(new TokenResponse("ok-token", TimeSpan.FromMinutes(5)));
        Assert.That(await firstCall, Is.EqualTo("ok-token"));
    }

    [Test]
    public async Task DisposeAsync_CalledMultipleTimes_DisposesGatesOnceAndRejectsSubsequentCalls()
    {
        tokenClient.RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>())
            .Returns(new TokenResponse("tok-1", TimeSpan.FromMinutes(5)));

        await sut.GetTokenAsync("api.read");

        await sut.DisposeAsync();
        await sut.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await sut.GetTokenAsync("api.read"));
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await sut.RefreshTokenAsync("api.read"));
    }

    [Test]
    public async Task DisposeAsync_ThenGetTokenForNewScope_ThrowsObjectDisposedException()
    {
        await sut.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await sut.GetTokenAsync("never-created"));

        await tokenClient.DidNotReceive()
            .RequestClientCredentialsAsync(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task NullScope_ThrowsArgumentNullExceptionWithoutBlockingDisposal()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await sut.GetTokenAsync(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(async () =>
            await sut.RefreshTokenAsync(null!));

        await sut.DisposeAsync();
    }

    [Test]
    public async Task DisposeAsync_WaitsForInFlightFetchBeforeRejectingAndCompleting()
    {
        var endpointStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var endpointComplete = new TaskCompletionSource<TokenResponse>(TaskCreationOptions.RunContinuationsAsynchronously);

        tokenClient.RequestClientCredentialsAsync("slow", Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                endpointStarted.TrySetResult();
                return endpointComplete.Task;
            });

        var fetchTask = sut.GetTokenAsync("slow");
        await endpointStarted.Task;

        var disposeTask = sut.DisposeAsync().AsTask();
        Assert.That(disposeTask.IsCompleted, Is.False);

        await Assert.ThrowsAsync<ObjectDisposedException>(async () =>
            await sut.GetTokenAsync("new-scope"));

        endpointComplete.SetResult(new TokenResponse("slow-token", TimeSpan.FromMinutes(5)));

        Assert.That(await fetchTask, Is.EqualTo("slow-token"));
        await disposeTask;
    }

    [Test]
    public async Task DefaultConstructor_UsesSystemTimeProvider()
    {
        var client = Substitute.For<ITokenEndpointClient>();
        client.RequestClientCredentialsAsync("sys", Arg.Any<CancellationToken>())
            .Returns(new TokenResponse("sys-token", TimeSpan.FromMinutes(5)));

        await using var provider = new TokenProvider(client);
        var token = await provider.GetTokenAsync("sys");

        Assert.That(token, Is.EqualTo("sys-token"));
    }

    [Test]
    public async Task GetTokenAsync_ForwardsCancellationTokenToEndpointClient()
    {
        using var cts = new CancellationTokenSource();
        tokenClient.RequestClientCredentialsAsync("api.read", cts.Token)
            .Returns(new TokenResponse("tok-ct", TimeSpan.FromMinutes(5)));

        var token = await sut.GetTokenAsync("api.read", cts.Token);

        Assert.That(token, Is.EqualTo("tok-ct"));
        await tokenClient.Received(1).RequestClientCredentialsAsync("api.read", cts.Token);
    }

    [Test]
    public async Task RefreshTokenAsync_ForwardsCancellationTokenToEndpointClient()
    {
        using var cts = new CancellationTokenSource();
        tokenClient.RequestClientCredentialsAsync("api.write", cts.Token)
            .Returns(new TokenResponse("tok-refresh-ct", TimeSpan.FromMinutes(5)));

        var token = await sut.RefreshTokenAsync("api.write", failedToken: null, ct: cts.Token);

        Assert.That(token, Is.EqualTo("tok-refresh-ct"));
        await tokenClient.Received(1).RequestClientCredentialsAsync("api.write", cts.Token);
    }

    [TestCase(0)]
    [TestCase(-30)]
    public async Task GetTokenAsync_ZeroOrNegativeValidity_ClampsBaseLifetimeToTenSeconds(int validitySeconds)
    {
        tokenClient.RequestClientCredentialsAsync("clamp", Arg.Any<CancellationToken>())
            .Returns(
                new TokenResponse("tok-1", TimeSpan.FromSeconds(validitySeconds)),
                new TokenResponse("tok-2", TimeSpan.FromSeconds(validitySeconds)));

        await sut.GetTokenAsync("clamp");

        // For validity = 0: margin = 0, lifetime = 10s => expires at +10s
        // For validity = -30: max(10, -30) = 10s, margin = min(60, -6) = -6s => lifetime = 16s => expires at +16s
        var expectedLifetimeSeconds = validitySeconds == 0 ? 10 : 16;

        timeProvider.Advance(TimeSpan.FromSeconds(expectedLifetimeSeconds - 1));
        Assert.That(await sut.GetTokenAsync("clamp"), Is.EqualTo("tok-1"));

        timeProvider.Advance(TimeSpan.FromSeconds(1));
        Assert.That(await sut.GetTokenAsync("clamp"), Is.EqualTo("tok-2"));
    }

    [Test]
    public async Task RefreshTokenAsync_WhenDifferentTokenInCacheIsExpired_FetchesNewToken()
    {
        tokenClient.RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>())
            .Returns(
                new TokenResponse("cached-but-expired", TimeSpan.FromSeconds(20)), // expires at +16s
                new TokenResponse("brand-new-token", TimeSpan.FromMinutes(10)));

        await sut.GetTokenAsync("api.write");
        timeProvider.Advance(TimeSpan.FromSeconds(20));

        var refreshed = await sut.RefreshTokenAsync("api.write", failedToken: "other-failed-token");

        Assert.That(refreshed, Is.EqualTo("brand-new-token"));
        await tokenClient.Received(2).RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RefreshTokenAsync_FastPathWhenTokenAlreadyRefreshedBeforeLock_ReturnsNewToken()
    {
        tokenClient.RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>())
            .Returns(
                new TokenResponse("token-v1", TimeSpan.FromMinutes(10)),
                new TokenResponse("token-v2", TimeSpan.FromMinutes(10)));

        var v1 = await sut.GetTokenAsync("api.write");
        var v2 = await sut.RefreshTokenAsync("api.write", failedToken: v1);

        // At this point, cache holds token-v2; a refresh reporting v1 as failed hits the pre-lock fast path
        var secondRefresh = await sut.RefreshTokenAsync("api.write", failedToken: v1);

        Assert.That(v2, Is.EqualTo("token-v2"));
        Assert.That(secondRefresh, Is.EqualTo("token-v2"));
        await tokenClient.Received(2).RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>());
    }

    [Test]
    public async Task RefreshTokenAsync_WhenCancelledWhileWaitingForLock_ThrowsOperationCanceledException()
    {
        var gate = new TaskCompletionSource<TokenResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        tokenClient.RequestClientCredentialsAsync("api.write", Arg.Any<CancellationToken>())
            .Returns(_ => gate.Task);

        var firstCall = sut.RefreshTokenAsync("api.write");

        using var cts = new CancellationTokenSource();
        var secondCall = sut.RefreshTokenAsync("api.write", ct: cts.Token);
        await cts.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(async () => await secondCall);

        gate.SetResult(new TokenResponse("ok-token", TimeSpan.FromMinutes(5)));
        Assert.That(await firstCall, Is.EqualTo("ok-token"));
    }

    [Test]
    public async Task GetTokenAsync_ScopesDifferingOnlyByCase_AreTreatedAsDistinct()
    {
        tokenClient.RequestClientCredentialsAsync("api.read", Arg.Any<CancellationToken>())
            .Returns(new TokenResponse("lower-token", TimeSpan.FromMinutes(5)));
        tokenClient.RequestClientCredentialsAsync("API.READ", Arg.Any<CancellationToken>())
            .Returns(new TokenResponse("upper-token", TimeSpan.FromMinutes(5)));

        var lower = await sut.GetTokenAsync("api.read");
        var upper = await sut.GetTokenAsync("API.READ");

        Assert.That(lower, Is.EqualTo("lower-token"));
        Assert.That(upper, Is.EqualTo("upper-token"));
    }
}
