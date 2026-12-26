using System.Collections.Concurrent;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace DalamudMCP.Tools;

/// <summary>Copies a live character's optional cast state on the framework thread using guarded vtable slot reads.</summary>
internal static unsafe class CharacterCastRead
{
    public static CastInfo? Read(nint address)
    {
        if (address == 0)
            return null;

        if (!MemoryProbe.TryReadValue<ulong>((ulong)address, out var vtblAddr) || vtblAddr == 0)
            return null;

        var fn = CharacterCombatRead.ResolveVtableEntry(vtblAddr, CharacterCombatRead.GetCastInfoOffset);
        if (fn == 0)
            return null;

        var getCastInfo = (delegate* unmanaged<Character*, CastInfo*>)fn;
        var cast = getCastInfo((Character*)address);
        return cast != null && MemoryProbe.TryReadValue<CastInfo>((ulong)cast, out var value) ? value : null;
    }
}

/// <summary>Shared guarded vtable slot lookup and combined character cast/status snapshot reader.</summary>
internal static unsafe class CharacterCombatRead
{
    private const int MaxCachedEntries = 64;
    private static readonly ConcurrentDictionary<(ulong Vtbl, ulong Offset), nint> ReadOnlyVtableCache = new();

    internal static readonly ulong GetCastInfoOffset = ComputeGetCastInfoOffset();
    internal static readonly ulong GetStatusManagerOffset = ComputeGetStatusManagerOffset();

    private static ulong ComputeGetCastInfoOffset()
    {
        Character.CharacterVirtualTable vtbl = default;
        return (ulong)((byte*)&vtbl.GetCastInfo - (byte*)&vtbl);
    }

    private static ulong ComputeGetStatusManagerOffset()
    {
        Character.CharacterVirtualTable vtbl = default;
        return (ulong)((byte*)&vtbl.GetStatusManager - (byte*)&vtbl);
    }

    internal static nint ResolveVtableEntry(ulong vtblAddr, ulong fieldOffset)
    {
        if (vtblAddr == 0) return 0;
        var key = (vtblAddr, fieldOffset);
        if (ReadOnlyVtableCache.TryGetValue(key, out var cached))
            return cached;

        var slotAddress = vtblAddr + fieldOffset;
        if (slotAddress < vtblAddr) return 0;
        if (!MemoryProbe.TryQuery(slotAddress, out var slotRegion) ||
            !slotRegion.Committed || !slotRegion.Readable || slotRegion.Guarded)
            return 0;

        var available = slotRegion.RegionBase + slotRegion.RegionSize;
        if (available <= slotAddress || available - slotAddress < (ulong)sizeof(nint))
            return 0;

        if (!MemoryProbe.TryReadValue<nint>(slotAddress, out var fn) || fn == 0)
            return 0;

        if (!MemoryProbe.TryQuery((ulong)(nuint)fn, out var codeRegion) ||
            !codeRegion.Committed || !codeRegion.Readable || !codeRegion.Executable || codeRegion.Guarded)
            return 0;

        // Only cache immutable vtable slots (e.g. .rdata). Writable pages (stack/heap tests) are always re-read.
        if (!slotRegion.Writable && ReadOnlyVtableCache.Count < MaxCachedEntries)
            ReadOnlyVtableCache.TryAdd(key, fn);

        return fn;
    }

    /// <summary>Reads both CastInfo and StatusManager sharing a single vtable pointer read.</summary>
    internal static bool TryRead(nint address, out bool hasCast, out CastInfo cast, out bool hasStatus, out StatusManager status)
    {
        hasCast = false;
        cast = default;
        hasStatus = false;
        status = default;

        if (address == 0)
            return false;

        if (!MemoryProbe.TryReadValue<ulong>((ulong)address, out var vtblAddr) || vtblAddr == 0)
            return false;

        var castFn = ResolveVtableEntry(vtblAddr, GetCastInfoOffset);
        if (castFn != 0)
        {
            var castPtr = ((delegate* unmanaged<Character*, CastInfo*>)castFn)((Character*)address);
            if (castPtr != null && MemoryProbe.TryReadValue<CastInfo>((ulong)castPtr, out cast))
                hasCast = true;
        }

        var statusFn = ResolveVtableEntry(vtblAddr, GetStatusManagerOffset);
        if (statusFn != 0)
        {
            var managerPtr = ((delegate* unmanaged<Character*, StatusManager*>)statusFn)((Character*)address);
            if (managerPtr != null && MemoryProbe.TryReadValue<StatusManager>((ulong)managerPtr, out status))
                hasStatus = true;
        }

        return hasCast || hasStatus;
    }
}
