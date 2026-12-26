using System;
using FFXIVClientStructs.FFXIV.Client.Game;

namespace DalamudMCP.Tools;

internal static unsafe class InventoryContainerRead
{
    public static bool TryRead(ulong address, InventoryType expected, out InventoryContainer container,
        out byte[] bytes, out string reason)
    {
        container = default;
        bytes = Array.Empty<byte>();
        if (!MemoryProbe.TryReadValue<InventoryContainer>(address, out container))
        {
            reason = "container unavailable";
            return false;
        }
        if (!container.IsLoaded)
        {
            reason = "container not loaded; open the corresponding storage in game";
            return false;
        }
        if (container.Type != expected || container.Size is < 1 or > 200 || container.Items == null)
        {
            reason = "invalid container layout";
            return false;
        }
        var length = checked(container.Size * sizeof(InventoryItem));
        var data = MemoryProbe.TryReadBytes((ulong)container.Items, length, out _);
        if (data is null || data.Length != length)
        {
            reason = "container slots unreadable";
            return false;
        }
        bytes = data;
        reason = string.Empty;
        return true;
    }

    /// <summary>Reads a loaded container's slot bytes into a reusable scratch buffer without per-call array allocations.</summary>
    public static bool TryRead(ulong address, InventoryType expected, ref byte[] scratch,
        out InventoryContainer container, out int byteLength, out string reason)
    {
        container = default;
        byteLength = 0;
        if (!MemoryProbe.TryReadValue<InventoryContainer>(address, out container))
        {
            reason = "container unavailable";
            return false;
        }
        if (!container.IsLoaded)
        {
            reason = "container not loaded; open the corresponding storage in game";
            return false;
        }
        if (container.Type != expected || container.Size is < 1 or > 200 || container.Items == null)
        {
            reason = "invalid container layout";
            return false;
        }
        var length = checked(container.Size * sizeof(InventoryItem));
        if (scratch.Length < length)
            scratch = new byte[length];
        if (!MemoryProbe.TryReadExactInto((ulong)container.Items, scratch.AsSpan(0, length)))
        {
            reason = "container slots unreadable";
            return false;
        }
        byteLength = length;
        reason = string.Empty;
        return true;
    }
}
