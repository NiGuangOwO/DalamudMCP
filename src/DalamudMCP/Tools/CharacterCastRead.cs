using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace DalamudMCP.Tools;

/// <summary>Copies a live character's optional cast state on the framework thread using guarded vtable and memory reads.</summary>
internal static unsafe class CharacterCastRead
{
    public static CastInfo? Read(nint address)
    {
        if (address == 0)
            return null;

        var vtblAddr = MemoryProbe.TryReadStruct<ulong>((ulong)address, out _);
        if (vtblAddr is null || vtblAddr.Value == 0)
            return null;

        var vtbl = MemoryProbe.TryReadStruct<Character.CharacterVirtualTable>(vtblAddr.Value, out _);
        if (vtbl is null || vtbl.Value.GetCastInfo == null)
            return null;

        var fn = (ulong)(nuint)vtbl.Value.GetCastInfo;
        if (MemoryProbe.Query(fn) is not { Committed: true, Readable: true, Executable: true, Guarded: false })
            return null;

        var cast = vtbl.Value.GetCastInfo((Character*)address);
        return cast == null ? null : MemoryProbe.TryReadStruct<CastInfo>((ulong)cast, out _);
    }
}
