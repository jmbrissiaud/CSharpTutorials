using System;
using System.Collections.Generic;
using System.Threading;

namespace Mis.Cache;

public sealed record WorkflowStepSnapshot<TKey, TStep>(
    TKey Key,
    TStep Step,
    string LastCorrelationId,
    DateTimeOffset UpdatedAt,
    DateTimeOffset ExpiresAt)
    where TKey : notnull;

public interface IWorkflowStepTracker<TKey, TStep>
    where TKey : notnull
{
    bool TryGet(TKey key, out WorkflowStepSnapshot<TKey, TStep> record);
    bool TryRemove(TKey key, string correlationId);
    void Upsert(TKey key, TStep state, string correlationId, TimeSpan ttl);
    int EvictExpired();
}

/// <summary>
/// Tracks the latest workflow step per key with deduplication metadata, TTL expiration, and bounded LRU eviction.
/// </summary>
public sealed class BoundedLruWorkflowStepTracker<TKey, TStep> : IWorkflowStepTracker<TKey, TStep>
    where TKey : notnull
{
    private readonly int maxEntries;
    private readonly TimeProvider timeProvider;
    private readonly Lock gate = new();

    private readonly Dictionary<TKey, LinkedListNode<TrackedStepNode>> index;
    private readonly LinkedList<TrackedStepNode> lru = new();

    public BoundedLruWorkflowStepTracker(
        int maxEntries = 10_000,
        TimeProvider? timeProvider = null,
        IEqualityComparer<TKey>? comparer = null)
    {
        if (maxEntries <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxEntries));
        }

        this.maxEntries = maxEntries;
        this.timeProvider = timeProvider ?? TimeProvider.System;

        var effectiveComparer = comparer
            ?? (typeof(TKey) == typeof(string)
                ? (IEqualityComparer<TKey>)StringComparer.Ordinal
                : EqualityComparer<TKey>.Default);

        index = new Dictionary<TKey, LinkedListNode<TrackedStepNode>>(maxEntries, effectiveComparer);
    }

    public bool TryGet(TKey key, out WorkflowStepSnapshot<TKey, TStep> record)
    {
        var now = timeProvider.GetUtcNow();

        lock (gate)
        {
            if (!index.TryGetValue(key, out var node))
            {
                record = default!;
                return false;
            }

            if (node.Value.Record.ExpiresAt <= now)
            {
                RemoveNodeLocked(node);
                record = default!;
                return false;
            }

            if (!ReferenceEquals(lru.First, node))
            {
                lru.Remove(node);
                lru.AddFirst(node);
            }

            record = node.Value.Record;
            return true;
        }
    }

    public bool TryRemove(TKey key, string correlationId)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        lock (gate)
        {
            if (!index.TryGetValue(key, out var node) ||
                !string.Equals(node.Value.Record.LastCorrelationId, correlationId, StringComparison.Ordinal))
            {
                return false;
            }

            RemoveNodeLocked(node);
            return true;
        }
    }

    public void Upsert(TKey key, TStep state, string correlationId, TimeSpan ttl)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);
        if (ttl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(ttl), ttl, "TTL must be strictly positive.");
        }

        var now = timeProvider.GetUtcNow();
        var expiresAt = now + ttl;
        var record = new WorkflowStepSnapshot<TKey, TStep>(key, state, correlationId, now, expiresAt);

        lock (gate)
        {
            if (index.TryGetValue(key, out var existing))
            {
                existing.Value = new TrackedStepNode(key, record);
                if (!ReferenceEquals(lru.First, existing))
                {
                    lru.Remove(existing);
                    lru.AddFirst(existing);
                }
                return;
            }

            if (index.Count >= maxEntries)
            {
                // First try to evict an expired entry from the LRU queue,
                // otherwise evict the least recently used (strict LRU).
                if (!TryEvictOneExpiredLocked(now) && lru.Last is not null)
                {
                    RemoveNodeLocked(lru.Last);
                }
            }

            var node = new LinkedListNode<TrackedStepNode>(new TrackedStepNode(key, record));
            lru.AddFirst(node);
            index[key] = node;
        }
    }

    public int EvictExpired()
    {
        var now = timeProvider.GetUtcNow();

        lock (gate)
        {
            var removed = 0;
            var current = lru.Last;

            while (current is not null)
            {
                var prev = current.Previous;
                if (current.Value.Record.ExpiresAt <= now)
                {
                    RemoveNodeLocked(current);
                    removed++;
                }

                current = prev;
            }

            return removed;
        }
    }

    private bool TryEvictOneExpiredLocked(DateTimeOffset now)
    {
        var current = lru.Last;
        while (current is not null)
        {
            var prev = current.Previous;
            if (current.Value.Record.ExpiresAt <= now)
            {
                RemoveNodeLocked(current);
                return true;
            }

            current = prev;
        }

        return false;
    }

    private void RemoveNodeLocked(LinkedListNode<TrackedStepNode> node)
    {
        lru.Remove(node);
        index.Remove(node.Value.Key);
    }

    private readonly record struct TrackedStepNode(TKey Key, WorkflowStepSnapshot<TKey, TStep> Record);
}
