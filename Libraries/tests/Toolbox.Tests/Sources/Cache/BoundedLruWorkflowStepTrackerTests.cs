using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;

namespace Mis.Cache.Tests;

[TestFixture]
public sealed class BoundedLruWorkflowStepTrackerTests
{
    private enum TestStep
    {
        Queued,
        InProgress,
        Completed,
        Cancelled
    }

    private readonly record struct CompositeKey(string Tenant, int Sequence);

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(-10_000)]
    public void Constructor_ThrowsArgumentOutOfRange_WhenMaxEntriesIsNotPositive(int maxEntries)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            _ = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries));
    }

    [Test]
    public void TryGet_ReturnsFalse_WhenKeyIsMissing()
    {
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>();

        var found = tracker.TryGet("missing", out var snapshot);

        Assert.That(found, Is.False);
        Assert.That(snapshot, Is.Null);
    }

    [Test]
    public void Upsert_And_TryGet_RoundTripsSnapshotAndTimestamps()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero));
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries: 16, timeProvider: clock);
        var ttl = TimeSpan.FromMinutes(5);

        tracker.Upsert("ORD-1", TestStep.Queued, "corr-1", ttl);

        var found = tracker.TryGet("ORD-1", out var snapshot);

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.True);
            Assert.That(snapshot.Key, Is.EqualTo("ORD-1"));
            Assert.That(snapshot.Step, Is.EqualTo(TestStep.Queued));
            Assert.That(snapshot.LastCorrelationId, Is.EqualTo("corr-1"));
            Assert.That(snapshot.UpdatedAt, Is.EqualTo(clock.GetUtcNow()));
            Assert.That(snapshot.ExpiresAt, Is.EqualTo(clock.GetUtcNow() + ttl));
        });
    }

    [Test]
    public void Upsert_OverwritesExistingEntry_AndRefreshesTtlAndCorrelationId()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero));
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries: 16, timeProvider: clock);

        tracker.Upsert("ORD-1", TestStep.Queued, "corr-1", TimeSpan.FromMinutes(1));
        clock.Advance(TimeSpan.FromSeconds(45));
        tracker.Upsert("ORD-1", TestStep.Completed, "corr-2", TimeSpan.FromMinutes(10));

        clock.Advance(TimeSpan.FromMinutes(2)); // Expiré pour l'ancien TTL, valide pour le nouveau.
        var found = tracker.TryGet("ORD-1", out var snapshot);

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.True);
            Assert.That(snapshot.Step, Is.EqualTo(TestStep.Completed));
            Assert.That(snapshot.LastCorrelationId, Is.EqualTo("corr-2"));
            Assert.That(snapshot.UpdatedAt, Is.EqualTo(clock.GetUtcNow() - TimeSpan.FromMinutes(2)));
            Assert.That(snapshot.ExpiresAt, Is.EqualTo(clock.GetUtcNow() + TimeSpan.FromMinutes(8)));
        });
    }

    [Test]
    public void TryGet_ExpiresEntryAtExactExpirationBoundary_AndRemovesIt()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero));
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries: 16, timeProvider: clock);
        var ttl = TimeSpan.FromSeconds(30);

        tracker.Upsert("ORD-1", TestStep.InProgress, "corr-1", ttl);

        clock.Advance(ttl - TimeSpan.FromTicks(1));
        Assert.That(tracker.TryGet("ORD-1", out _), Is.True);

        clock.Advance(TimeSpan.FromTicks(1));
        var found = tracker.TryGet("ORD-1", out var snapshot);

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.False);
            Assert.That(snapshot, Is.Null);
            Assert.That(tracker.EvictExpired(), Is.EqualTo(0));
        });
    }

    [Test]
    public void EvictExpired_RemovesOnlyExpiredEntries_AndReturnsRemovedCount()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero));
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries: 16, timeProvider: clock);

        tracker.Upsert("SHORT-1", TestStep.Queued, "c1", TimeSpan.FromSeconds(10));
        tracker.Upsert("SHORT-2", TestStep.Queued, "c2", TimeSpan.FromSeconds(20));
        tracker.Upsert("LONG-1", TestStep.Completed, "c3", TimeSpan.FromMinutes(5));

        clock.Advance(TimeSpan.FromSeconds(20));
        var removed = tracker.EvictExpired();

        Assert.Multiple(() =>
        {
            Assert.That(removed, Is.EqualTo(2));
            Assert.That(tracker.TryGet("SHORT-1", out _), Is.False);
            Assert.That(tracker.TryGet("SHORT-2", out _), Is.False);
            Assert.That(tracker.TryGet("LONG-1", out _), Is.True);
        });
    }

    [Test]
    public void Upsert_EvictsLeastRecentlyUsedEntry_WhenCapacityIsExceeded()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero));
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries: 2, timeProvider: clock);
        var ttl = TimeSpan.FromMinutes(10);

        tracker.Upsert("K1", TestStep.Queued, "c1", ttl);
        tracker.Upsert("K2", TestStep.Queued, "c2", ttl);

        // Promouvoir K1 en tête du LRU.
        Assert.That(tracker.TryGet("K1", out _), Is.True);

        // K2 devient le moins récemment utilisé et doit être évincé.
        tracker.Upsert("K3", TestStep.Queued, "c3", ttl);

        Assert.Multiple(() =>
        {
            Assert.That(tracker.TryGet("K1", out _), Is.True);
            Assert.That(tracker.TryGet("K2", out _), Is.False);
            Assert.That(tracker.TryGet("K3", out _), Is.True);
        });
    }

    [Test]
    public void Upsert_EvictsExpiredEntriesBeforeEvictingLiveEntries()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero));
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries: 2, timeProvider: clock);

        tracker.Upsert("EXPIRED", TestStep.Queued, "c1", TimeSpan.FromSeconds(5));
        tracker.Upsert("LIVE", TestStep.Queued, "c2", TimeSpan.FromMinutes(5));

        clock.Advance(TimeSpan.FromSeconds(6));
        tracker.Upsert("NEW", TestStep.Queued, "c3", TimeSpan.FromMinutes(5));

        Assert.Multiple(() =>
        {
            Assert.That(tracker.TryGet("EXPIRED", out _), Is.False);
            Assert.That(tracker.TryGet("LIVE", out _), Is.True);
            Assert.That(tracker.TryGet("NEW", out _), Is.True);
        });
    }

    [Test]
    public void Tracker_UsesOrdinalStringComparisonByDefault()
    {
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries: 8);
        tracker.Upsert("ord-1", TestStep.Queued, "c1", TimeSpan.FromMinutes(5));

        Assert.Multiple(() =>
        {
            Assert.That(tracker.TryGet("ord-1", out _), Is.True);
            Assert.That(tracker.TryGet("ORD-1", out _), Is.False);
        });
    }

    [Test]
    public void Tracker_RespectsCustomKeyComparer()
    {
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(
            maxEntries: 8,
            comparer: StringComparer.OrdinalIgnoreCase);

        tracker.Upsert("ord-1", TestStep.Queued, "c1", TimeSpan.FromMinutes(5));
        tracker.Upsert("ORD-1", TestStep.Completed, "c2", TimeSpan.FromMinutes(5));

        var found = tracker.TryGet("Ord-1", out var snapshot);

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.True);
            Assert.That(snapshot.Step, Is.EqualTo(TestStep.Completed));
            Assert.That(snapshot.LastCorrelationId, Is.EqualTo("c2"));
        });
    }

    [Test]
    public void Tracker_WorksWithNonStringValueKeys()
    {
        var tracker = new BoundedLruWorkflowStepTracker<CompositeKey, TestStep>(maxEntries: 8);
        var key = new CompositeKey("paris", 42);

        tracker.Upsert(key, TestStep.InProgress, "corr-42", TimeSpan.FromMinutes(1));

        var found = tracker.TryGet(new CompositeKey("paris", 42), out var snapshot);

        Assert.Multiple(() =>
        {
            Assert.That(found, Is.True);
            Assert.That(snapshot.Key, Is.EqualTo(key));
            Assert.That(snapshot.Step, Is.EqualTo(TestStep.InProgress));
        });
    }

    [Test]
    public async Task ConcurrentUpsertAndTryGet_RemainThreadSafeUnderContention()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 20, 0, 0, TimeSpan.Zero));
        var tracker = new BoundedLruWorkflowStepTracker<string, TestStep>(maxEntries: 32, timeProvider: clock);

        const int workerCount = 8;
        const int iterations = 500;

        var tasks = Enumerable.Range(0, workerCount).Select(workerId => Task.Run(() =>
        {
            for (var i = 0; i < iterations; i++)
            {
                var key = $"KEY-{i % 64}";
                tracker.Upsert(key, TestStep.InProgress, $"w{workerId}-{i}", TimeSpan.FromSeconds(10));
                _ = tracker.TryGet(key, out _);

                if (i % 50 == 0)
                {
                    clock.Advance(TimeSpan.FromSeconds(1));
                    _ = tracker.EvictExpired();
                }
            }
        }));

        await Task.WhenAll(tasks);

        Assert.Pass();
    }
}
