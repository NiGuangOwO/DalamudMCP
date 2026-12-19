using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DalamudMCP.Ipc;

/// <summary>One pushed payload awaiting retrieval.</summary>
public sealed class PushDataEntry
{
    public long Id { get; set; }

    public string Key { get; set; } = string.Empty;

    public string JsonData { get; set; } = string.Empty;

    public long Timestamp { get; set; }
}

/// <summary>Immutable snapshot of a subscription's counters and metadata.</summary>
public readonly record struct PushDataSubscriptionSnapshot(
    string Key,
    int Capacity,
    long Cursor,
    long Dropped,
    long Received,
    int Pending,
    long Created);

/// <summary>
/// A named, retained stream carved out of the push channel. Payloads tagged with the
/// subscription's key are mirrored into its own queue as they arrive, so a client can
/// drain them incrementally instead of racing the rolling global buffer.
/// </summary>
public sealed class PushDataSubscription
{
    public string Key { get; init; } = string.Empty;

    public int Capacity { get; init; }

    /// <summary>Entries waiting to be drained, oldest first (accessed only under buffer lock).</summary>
    internal Queue<PushDataEntry> Pending { get; } = new();

    /// <summary>Id of the most recent entry handed to a poll.</summary>
    public long Cursor { get; internal set; }

    /// <summary>Payloads evicted by the capacity cap before any poll took them.</summary>
    public long Dropped { get; internal set; }

    /// <summary>Payloads accepted since the subscription was created.</summary>
    public long Received { get; internal set; }

    public long Created { get; init; }

    internal PushDataSubscriptionSnapshot Snapshot() =>
        new(Key, Capacity, Cursor, Dropped, Received, Pending.Count, Created);
}

/// <summary>
/// Fixed-capacity queue that other plugins fill through the IPC provider and MCP
/// clients drain through <c>query_push_data</c>, plus the opt-in per-key subscriptions
/// that <c>plugin_data_subscribe</c> / <c>plugin_data_poll</c> / <c>plugin_data_unsubscribe</c>
/// drive.
/// </summary>
public sealed class PushDataBuffer
{
    public const int MaxSubscriptions = 64;
    public const int MaxKeyLength = 256;

    private readonly ConcurrentQueue<PushDataEntry> queue = new();
    private readonly Dictionary<string, PushDataSubscription> subscriptions = new(StringComparer.Ordinal);
    private readonly object subscriptionLock = new();
    private readonly int maxSize;
    private long nextId;

    public PushDataBuffer(int maxSize = 2000) => this.maxSize = maxSize;

    public PushDataEntry Push(string key, string jsonData)
    {
        var entry = new PushDataEntry
        {
            Id = Interlocked.Increment(ref nextId),
            Key = key,
            JsonData = jsonData,
            Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        };
        queue.Enqueue(entry);
        while (queue.Count > maxSize) queue.TryDequeue(out _);

        lock (subscriptionLock)
        {
            if (subscriptions.TryGetValue(key, out var subscription))
            {
                subscription.Pending.Enqueue(entry);
                subscription.Received++;
                while (subscription.Pending.Count > subscription.Capacity)
                {
                    subscription.Pending.Dequeue();
                    subscription.Dropped++;
                }
            }
        }

        return entry;
    }

    /// <summary>Returns up to <paramref name="count"/> newest entries (newest first).</summary>
    public List<PushDataEntry> Query(string? key = null, int count = 50)
    {
        var filtered = queue
            .Where(e => string.IsNullOrEmpty(key) || e.Key == key)
            .Reverse()
            .Take(Math.Max(0, count))
            .ToList();
        return filtered;
    }

    /// <summary>
    /// Starts retaining payloads for <paramref name="key"/>. Repeated calls for the same
    /// key keep the existing queue rather than duplicating it.
    /// </summary>
    public (PushDataSubscriptionSnapshot Snapshot, bool AlreadyExisted) SubscribeSnapshot(string key, int capacity)
    {
        if (key.Length > MaxKeyLength)
            throw new ArgumentException($"subscription key exceeds {MaxKeyLength} characters");

        lock (subscriptionLock)
        {
            if (subscriptions.TryGetValue(key, out var existing))
                return (existing.Snapshot(), true);

            if (subscriptions.Count >= MaxSubscriptions)
                throw new InvalidOperationException($"maximum of {MaxSubscriptions} active subscriptions reached; unsubscribe unused keys first");

            var subscription = new PushDataSubscription
            {
                Key = key,
                Capacity = capacity,
                Cursor = Interlocked.Read(ref nextId),
                Created = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
            subscriptions[key] = subscription;
            return (subscription.Snapshot(), false);
        }
    }

    /// <summary>Stops retaining payloads for <paramref name="key"/>, discarding what is queued.</summary>
    public bool Unsubscribe(string key)
    {
        lock (subscriptionLock)
        {
            return subscriptions.Remove(key);
        }
    }

    public int SubscriptionCount
    {
        get { lock (subscriptionLock) return subscriptions.Count; }
    }

    public List<PushDataSubscriptionSnapshot> Subscriptions()
    {
        lock (subscriptionLock)
        {
            return subscriptions.Values
                .OrderBy(s => s.Key, StringComparer.Ordinal)
                .Select(s => s.Snapshot())
                .ToList();
        }
    }

    /// <summary>
    /// Drains up to <paramref name="maxItems"/> retained entries for <paramref name="key"/>,
    /// oldest first, returning a consistent post-drain snapshot.
    /// </summary>
    public (List<PushDataEntry> Entries, PushDataSubscriptionSnapshot Snapshot)? PollSnapshot(string key, int maxItems)
    {
        var drained = new List<PushDataEntry>();
        lock (subscriptionLock)
        {
            if (!subscriptions.TryGetValue(key, out var subscription)) return null;

            while (drained.Count < maxItems && subscription.Pending.Count > 0)
            {
                var entry = subscription.Pending.Dequeue();
                subscription.Cursor = entry.Id;
                drained.Add(entry);
            }

            return (drained, subscription.Snapshot());
        }
    }

    public int Count => queue.Count;

    public int MaxSize => maxSize;
}
