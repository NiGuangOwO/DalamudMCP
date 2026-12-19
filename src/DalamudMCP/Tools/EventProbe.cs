using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Newtonsoft.Json.Linq;
using DalamudMCP.Mcp;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace DalamudMCP.Tools;

/// <summary>
/// Temporary diagnostic surface: per-instance vtable-slot swap on one addon's
/// ReceiveEvent. While hooked, every ReceiveEvent the addon's class dispatches —
/// real mouse clicks and synthetic ones alike — is captured (type, param, and the
/// raw 0x40-byte event / event-data buffers) before being forwarded to the original
/// function. The capture exists to diff a real click against click_addon_element's
/// synthetic dispatch field by field.
/// </summary>
internal static unsafe class AtkEventProbe
{
    /// <summary>Single shared delegate type — two identical-looking delegate types are NOT
    /// interchangeable to the CLR even within one assembly.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void ReceiveEventDelegate(
        AtkEventListener* self, AtkEventType eventType, int param, AtkEvent* evt, AtkEventData* eventData);

    public sealed record CapturedEvent(
        DateTime Time, IntPtr Listener, int EventType, int Param, byte[] Evt, byte[] EvtData);

    private const int MaxCaptured = 64;
    private const uint PageReadWrite = 0x04;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualProtect(IntPtr lpAddress, UIntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

    /// <summary>Ring of recent ReceiveEvent invocations (oldest first).</summary>
    public static readonly ConcurrentQueue<CapturedEvent> Captured = new();

    // One hooked addon at a time keeps the swap auditable and restore trivial.
    private static IntPtr hookedUnit;
    private static IntPtr hookSlot;      // address of the ReceiveEvent slot inside the class vtable
    private static IntPtr original;      // original function pointer found in that slot
    private static ushort? hookedAddonId; // captured at enable time to avoid UAF/type-confusion on disable
    private static int inFlight;

    // Kept in a static so the delegate cannot be collected while native code holds it.
    private static ReceiveEventDelegate? hookDelegate;

    public static bool IsHooked => hookedUnit != IntPtr.Zero;

    public static object Enable(AtkUnitBase* unit) => EnableListener(unit, null);

    private static bool TryWritePointer(IntPtr address, IntPtr value, out string? error)
    {
        error = null;
        if (!VirtualProtect(address, (UIntPtr)IntPtr.Size, PageReadWrite, out var oldProtect))
        {
            error = $"VirtualProtect failed (win32 error {Marshal.GetLastWin32Error()})";
            return false;
        }
        try
        {
            System.Threading.Interlocked.Exchange(ref *(IntPtr*)address, value);
            return true;
        }
        finally
        {
            VirtualProtect(address, (UIntPtr)IntPtr.Size, oldProtect, out _);
        }
    }

    /// <summary>Hook ReceiveEvent on either the addon itself or, when listenerPtr is
    /// given, on one specific registered listener (a component/AtkEventListener instance).
    /// Real clicks on component-registered nodes bypass the addon's vtable slot, so the
    /// listener-level hook is what captures them.</summary>
    public static object EnableListener(AtkUnitBase* unit, void* listenerPtr)
    {
        if (unit is null && listenerPtr is null)
            return Json.ToolError("no addon resolved for probe_enable");
        if (hookedUnit != IntPtr.Zero)
            return Json.ToolError("another addon is already hooked; disable it first");

        IntPtr target;
        string label;
        ushort? capturedId = null;
        if (listenerPtr is not null)
        {
            target = (IntPtr)listenerPtr;
            label = "listener";
        }
        else
        {
            target = (IntPtr)unit;
            var header = MemoryProbe.TryReadStruct<AtkUnitBase>((ulong)(nuint)unit, out var unitErr);
            if (header is null)
                return Json.ToolError($"target addon is unreadable: {unitErr}");
            capturedId = header.Value.Id;
            label = unit->NameString;
        }

        var vtblVal = MemoryProbe.TryReadStruct<ulong>((ulong)(nuint)target, out var vtblErr);
        if (vtblVal is null || vtblVal.Value == 0)
            return Json.ToolError(vtblErr ?? "target vtable pointer is null");
        var vtblPtr = (IntPtr)unchecked((long)vtblVal.Value);

        // VirtualFunction(2) — the ReceiveEvent slot lives at vtable + 0x10 (two 8-byte
        // slots above it: Dtor at +0x0, ReceiveGlobalEvent at +0x8).
        var slotAddr = vtblPtr + 2 * IntPtr.Size;
        var origVal = MemoryProbe.TryReadStruct<ulong>((ulong)(nuint)slotAddr, out var slotErr);
        if (origVal is null || origVal.Value == 0)
            return Json.ToolError(slotErr ?? "ReceiveEvent vtable slot is unreadable or null");

        hookDelegate ??= ReceiveEventHook;
        var replacement = Marshal.GetFunctionPointerForDelegate(hookDelegate);
        original = (IntPtr)unchecked((long)origVal.Value);

        // Set the trampoline BEFORE swapping the slot: if trampoline setup fails the
        // slot must stay untouched — a half-installed hook forwards into a null
        // trampoline and takes the game down with it.
        ProbeTrampoline.Set(original);
        if (!TryWritePointer(slotAddr, replacement, out var protErr))
        {
            ProbeTrampoline.Set(IntPtr.Zero);
            original = IntPtr.Zero;
            return Json.ToolError($"failed to patch ReceiveEvent vtable slot: {protErr}");
        }

        hookedUnit = target;
        hookSlot = slotAddr;
        hookedAddonId = capturedId;

        Captured.Clear();
        return new JObject
        {
            ["hooked"] = true,
            ["target"] = label,
            ["targetPtr"] = target.ToString("X"),
            ["slot"] = hookSlot.ToString("X"),
            ["original"] = original.ToString("X"),
        };
    }

    public static object Disable()
    {
        if (hookedUnit == IntPtr.Zero)
            return new JObject { ["hooked"] = false, ["already"] = true };

        var slot = hookSlot;
        var orig = original;
        var wasAddonId = hookedAddonId;
        var restored = slot != IntPtr.Zero && orig != IntPtr.Zero && TryWritePointer(slot, orig, out _);

        // Wait briefly for any in-flight ReceiveEvent callback to finish before clearing trampoline.
        var deadline = Environment.TickCount64 + 200;
        while (System.Threading.Volatile.Read(ref inFlight) > 0 && Environment.TickCount64 < deadline)
            System.Threading.Thread.Yield();

        hookedUnit = IntPtr.Zero;
        hookSlot = IntPtr.Zero;
        hookedAddonId = null;
        original = IntPtr.Zero;
        return new JObject
        {
            ["hooked"] = false,
            ["addonId"] = wasAddonId.HasValue ? (int)wasAddonId.Value : null,
            ["restored"] = restored,
        };
    }

    public static object Dump()
    {
        var items = new JArray();
        foreach (var c in Captured)
        {
            items.Add(new JObject
            {
                ["time"] = c.Time.ToString("HH:mm:ss.fff"),
                ["listener"] = c.Listener.ToString("X"),
                ["eventType"] = c.EventType,
                ["param"] = c.Param,
                // AtkEvent fields at their FCS offsets, decoded from the captured buffer.
                ["evtNode"] = ReadPtr(c.Evt, 0x00),
                ["evtTarget"] = ReadPtr(c.Evt, 0x08),
                ["evtListener"] = ReadPtr(c.Evt, 0x10),
                ["evtParam"] = ReadU32(c.Evt, 0x18),
                ["evtNextEvent"] = ReadPtr(c.Evt, 0x20),
                ["evtStateEventType"] = c.Evt.Length > 0x28 ? c.Evt[0x28] : -1,
                ["evtStateReturnFlags"] = c.Evt.Length > 0x29 ? c.Evt[0x29] : -1,
                ["evtStateFlags"] = c.Evt.Length > 0x2A ? c.Evt[0x2A] : -1,
                ["evtHex"] = Hex(c.Evt, 0x30),
                ["evtDataHex"] = Hex(c.EvtData, 0x40),
            });
        }

        return new JObject
        {
            ["hooked"] = hookedUnit != IntPtr.Zero,
            ["count"] = items.Count,
            ["events"] = items,
        };
    }

    public static void Clear() => Captured.Clear();

    private static string ReadPtr(byte[] buf, int off) =>
        buf.Length >= off + 8
            ? BitConverter.ToUInt64(buf, off).ToString("X")
            : "n/a";

    private static long ReadU32(byte[] buf, int off) =>
        buf.Length >= off + 4 ? BitConverter.ToUInt32(buf, off) : -1;

    private static string Hex(byte[] buf, int max)
    {
        var sb = new System.Text.StringBuilder();
        var n = Math.Min(buf.Length, max);
        for (var i = 0; i < n; i++)
        {
            if (i > 0 && i % 16 == 0)
                sb.Append('\n');
            else if (i > 0)
                sb.Append(' ');
            sb.Append(buf[i].ToString("X2"));
        }

        return sb.ToString();
    }

    private static void ReceiveEventHook(
        AtkEventListener* self, AtkEventType eventType, int param, AtkEvent* evt, AtkEventData* eventData)
    {
        System.Threading.Interlocked.Increment(ref inFlight);
        try
        {
            try
            {
                var evtBytes = evt is not null
                    ? MemoryProbe.TryReadBytes((ulong)(nuint)evt, sizeof(AtkEvent), out _) ?? Array.Empty<byte>()
                    : Array.Empty<byte>();
                var dataBytes = eventData is not null
                    ? MemoryProbe.TryReadBytes((ulong)(nuint)eventData, sizeof(AtkEventData), out _) ?? Array.Empty<byte>()
                    : Array.Empty<byte>();

                while (Captured.Count >= MaxCaptured && Captured.TryDequeue(out _))
                {
                }

                Captured.Enqueue(new CapturedEvent(
                    DateTime.UtcNow, (IntPtr)self, (int)eventType, param, evtBytes, dataBytes));
            }
            catch
            {
                // The probe must never break the game's event dispatch.
            }

            // Forward with the receiver the event was actually delivered to — self, not the
            // hooked target (the hooked slot is shared across instances of the same class).
            try
            {
                ProbeTrampoline.Invoke(self, eventType, param, evt, eventData);
            }
            catch
            {
                // Never propagate a managed exception across the native reverse-P/Invoke boundary.
            }
        }
        finally
        {
            System.Threading.Interlocked.Decrement(ref inFlight);
        }
    }
}

/// <summary>Trampoline helper: calls the original function pointer saved at hook time.</summary>
internal static unsafe class ProbeTrampoline
{
    private static IntPtr originalPtr;

    public static void Set(IntPtr original) => System.Threading.Volatile.Write(ref originalPtr, original);

    public static void Invoke(
        AtkEventListener* self, AtkEventType eventType, int param, AtkEvent* evt, AtkEventData* eventData)
    {
        var fn = System.Threading.Volatile.Read(ref originalPtr);
        if (fn == IntPtr.Zero) return;
        ((delegate* unmanaged[Cdecl]<AtkEventListener*, AtkEventType, int, AtkEvent*, AtkEventData*, void>)fn)(
            self, eventType, param, evt, eventData);
    }
}
