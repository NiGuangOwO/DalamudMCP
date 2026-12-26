using System;
using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.STD;
using FFXIVClientStructs.STD.Helper;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

internal sealed record ManagedCurrencyEntry(uint ItemId, uint Count, string Bucket);

/// <summary>
/// Guarded reader for FFXIVClientStructs <see cref="CurrencyManager"/> red-black tree buckets.
/// Validates node memory with <see cref="MemoryProbe"/> before copying so corrupt pointers or
/// cycles cannot crash or stall the game client.
/// </summary>
internal static unsafe class CurrencyManagerRead
{
    internal const int MaxBucketSize = 1024;

    internal static bool TryRead(nint address, out ManagedCurrencyEntry[] entries, out string reason)
    {
        entries = Array.Empty<ManagedCurrencyEntry>();
        reason = "CurrencyManager unavailable";
        if (address == 0) return false;

        var manager = MemoryProbe.TryReadStruct<CurrencyManager>((ulong)address, out _);
        if (!manager.HasValue) return false;

        var collected = new List<ManagedCurrencyEntry>();
        if (!TryReadBucket(manager.Value.SpecialItemBucket, "special", v => v.Count, collected, out reason)
            || !TryReadBucket(manager.Value.ItemBucket, "item", v => v.Count, collected, out reason)
            || !TryReadBucket(manager.Value.ContentItemBucket, "content", v => v.Count, collected, out reason))
        {
            return false;
        }

        entries = collected.ToArray();
        reason = string.Empty;
        return true;
    }

    internal static void AppendManagedCurrencies(
        JArray currencies,
        HashSet<uint> existingItemIds,
        IEnumerable<ManagedCurrencyEntry> managed,
        Func<uint, string?> resolveName)
    {
        foreach (var entry in managed)
        {
            if (entry.ItemId == 0 || !existingItemIds.Add(entry.ItemId)) continue;

            currencies.Add(new JObject
            {
                ["slot"] = JValue.CreateNull(),
                ["itemId"] = entry.ItemId,
                ["name"] = resolveName(entry.ItemId),
                ["count"] = entry.Count,
                ["bucket"] = entry.Bucket,
            });
        }
    }

    private static bool TryReadBucket<TValue>(
        StdMap<uint, TValue> map,
        string bucket,
        Func<TValue, uint> getCount,
        List<ManagedCurrencyEntry> target,
        out string reason)
        where TValue : unmanaged
    {
        var tree = map.WithOps.Tree;
        var expectedCount = tree.LongCount;
        if (expectedCount is < 0 or > MaxBucketSize)
        {
            reason = $"{bucket} currency bucket count out of range: {expectedCount}";
            return false;
        }

        var headAddr = (ulong)tree.Head;
        if (headAddr == 0)
        {
            reason = $"{bucket} currency bucket head is null";
            return false;
        }

        var head = MemoryProbe.TryReadStruct<RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node>(headAddr, out _);
        if (!head.HasValue || !head.Value._Isnil)
        {
            reason = $"{bucket} currency bucket head sentinel unreadable or invalid";
            return false;
        }

        var rootAddr = (ulong)head.Value._Parent;
        if (expectedCount == 0)
        {
            if (rootAddr == 0 || rootAddr == headAddr)
            {
                reason = string.Empty;
                return true;
            }

            var rootNode = MemoryProbe.TryReadStruct<RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node>(rootAddr, out _);
            if (!rootNode.HasValue || !rootNode.Value._Isnil)
            {
                reason = $"{bucket} currency bucket claims empty but root is non-nil";
                return false;
            }

            reason = string.Empty;
            return true;
        }

        if (rootAddr == 0 || rootAddr == headAddr)
        {
            reason = $"{bucket} currency bucket root is missing for count {expectedCount}";
            return false;
        }

        var stack = new Stack<(ulong Address, RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node Node)>();
        var visited = new HashSet<ulong>();
        var bucketEntries = new List<ManagedCurrencyEntry>((int)expectedCount);
        var currentAddr = rootAddr;

        while (currentAddr != 0 || stack.Count > 0)
        {
            while (currentAddr != 0)
            {
                if (currentAddr == headAddr) break;
                if (!visited.Add(currentAddr))
                {
                    reason = $"{bucket} currency bucket contains a cycle";
                    return false;
                }

                if (visited.Count > expectedCount)
                {
                    reason = $"{bucket} currency bucket node count exceeds declared count {expectedCount}";
                    return false;
                }

                var node = MemoryProbe.TryReadStruct<RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node>(currentAddr, out _);
                if (!node.HasValue)
                {
                    reason = $"{bucket} currency bucket node unreadable at 0x{currentAddr:X}";
                    return false;
                }

                if (node.Value._Isnil) break;

                stack.Push((currentAddr, node.Value));
                currentAddr = (ulong)node.Value._Left;
            }

            if (stack.Count == 0) break;

            var (_, popped) = stack.Pop();
            bucketEntries.Add(new ManagedCurrencyEntry(popped._Myval.Item1, getCount(popped._Myval.Item2), bucket));
            currentAddr = (ulong)popped._Right;
        }

        if (bucketEntries.Count != expectedCount)
        {
            reason = $"{bucket} currency bucket node count mismatch: read {bucketEntries.Count}, expected {expectedCount}";
            return false;
        }

        target.AddRange(bucketEntries);
        reason = string.Empty;
        return true;
    }
}
