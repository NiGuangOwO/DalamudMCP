using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace DalamudMCP.Tools;

/// <summary>Copies a live character's optional status manager on the framework thread using guarded vtable slot reads.</summary>
internal static unsafe class CharacterStatusRead
{
    public static StatusManager? Read(nint address)
    {
        if (address == 0)
            return null;

        if (!MemoryProbe.TryReadValue<ulong>((ulong)address, out var vtblAddr) || vtblAddr == 0)
            return null;

        var fn = CharacterCombatRead.ResolveVtableEntry(vtblAddr, CharacterCombatRead.GetStatusManagerOffset);
        if (fn == 0)
            return null;

        var getStatusManager = (delegate* unmanaged<Character*, StatusManager*>)fn;
        var manager = getStatusManager((Character*)address);
        return manager != null && MemoryProbe.TryReadValue<StatusManager>((ulong)manager, out var value) ? value : null;
    }
}
