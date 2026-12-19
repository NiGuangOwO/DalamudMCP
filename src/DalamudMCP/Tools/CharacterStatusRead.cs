using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace DalamudMCP.Tools;

/// <summary>Copies a live character's optional status manager on the framework thread using guarded vtable and memory reads.</summary>
internal static unsafe class CharacterStatusRead
{
    public static StatusManager? Read(nint address)
    {
        if (address == 0)
            return null;

        var vtblAddr = MemoryProbe.TryReadStruct<ulong>((ulong)address, out _);
        if (vtblAddr is null || vtblAddr.Value == 0)
            return null;

        var vtbl = MemoryProbe.TryReadStruct<Character.CharacterVirtualTable>(vtblAddr.Value, out _);
        if (vtbl is null || vtbl.Value.GetStatusManager == null)
            return null;

        var fn = (ulong)(nuint)vtbl.Value.GetStatusManager;
        if (MemoryProbe.Query(fn) is not { Committed: true, Readable: true, Executable: true, Guarded: false })
            return null;

        var manager = vtbl.Value.GetStatusManager((Character*)address);
        return manager == null ? null : MemoryProbe.TryReadStruct<StatusManager>((ulong)manager, out _);
    }
}
