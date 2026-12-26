using System;
using System.Buffers;
using FFXIVClientStructs.FFXIV.Client.Game.Character;

namespace DalamudMCP.Events;

internal static class CombatPacketReader
{
    internal readonly struct PooledPacket
    {
        public readonly ActionEffectHandler.Header Header;
        public readonly byte[]? Effects;
        public readonly int EffectsLength;
        public readonly byte[]? Targets;
        public readonly int TargetsLength;

        public PooledPacket(ActionEffectHandler.Header header, byte[]? effects, int effectsLength, byte[]? targets, int targetsLength)
        {
            Header = header;
            Effects = effects;
            EffectsLength = effectsLength;
            Targets = targets;
            TargetsLength = targetsLength;
        }

        public void Return()
        {
            if (Effects is not null) ArrayPool<byte>.Shared.Return(Effects);
            if (Targets is not null) ArrayPool<byte>.Shared.Return(Targets);
        }
    }

    public static (ActionEffectHandler.Header Header, byte[] Effects, byte[] Targets)? Copy(ulong header, ulong effects, ulong targets)
    {
        if (!MemoryProbe.TryReadValue<ActionEffectHandler.Header>(header, out var h) || h.NumTargets > 32) return null;
        var n = h.NumTargets;
        var effectBytes = n == 0 ? Array.Empty<byte>() : MemoryProbe.TryReadBytes(effects, n * 64, out _);
        var targetBytes = n == 0 ? Array.Empty<byte>() : MemoryProbe.TryReadBytes(targets, n * 8, out _);
        return effectBytes?.Length == n * 64 && targetBytes?.Length == n * 8 ? (h, effectBytes, targetBytes) : null;
    }

    /// <summary>Copies an action effect packet into pooled buffers; caller must call <see cref="PooledPacket.Return"/> once.</summary>
    internal static bool TryCopyPooled(ulong header, ulong effects, ulong targets, out PooledPacket packet)
    {
        packet = default;
        if (!MemoryProbe.TryReadValue<ActionEffectHandler.Header>(header, out var h) || h.NumTargets > 32)
            return false;
        var n = h.NumTargets;
        if (n == 0)
        {
            packet = new PooledPacket(h, null, 0, null, 0);
            return true;
        }
        var effectsLen = n * 64;
        var targetsLen = n * 8;
        var effectsBuf = ArrayPool<byte>.Shared.Rent(effectsLen);
        if (!MemoryProbe.TryReadExactInto(effects, effectsBuf.AsSpan(0, effectsLen)))
        {
            ArrayPool<byte>.Shared.Return(effectsBuf);
            return false;
        }
        var targetsBuf = ArrayPool<byte>.Shared.Rent(targetsLen);
        if (!MemoryProbe.TryReadExactInto(targets, targetsBuf.AsSpan(0, targetsLen)))
        {
            ArrayPool<byte>.Shared.Return(effectsBuf);
            ArrayPool<byte>.Shared.Return(targetsBuf);
            return false;
        }
        packet = new PooledPacket(h, effectsBuf, effectsLen, targetsBuf, targetsLen);
        return true;
    }
}
