using System;
using Dalamud.Hooking;
using DalamudMCP.Mcp;
using FFXIVClientStructs.FFXIV.Application.Network;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Network;

/// <summary>
/// Resolves the zone transport against the running SDK and checks its original code
/// before installing hooks. Unknown instruction or packet layouts fail closed.
/// Disabled hooks are retained for reuse so Stop does not free an in-flight trampoline.
/// </summary>
internal sealed unsafe class PacketHookSource
{
    private readonly GameServices svc;
    private Hook<ZoneClient.Delegates.SendPacket>? send;
    private Hook<ReceiveDelegate>? receive;
    private volatile PacketCapture? capture;
    private int inFlight;
    private (nint Send, nint Receive, string? Error)? validated;
    private delegate byte ReceiveDelegate(ZoneClient* client, nint output);

    internal PacketHookSource(GameServices services) => svc = services;

    internal JObject Status()
    {
        var addresses = Resolve();
        var moduleBase = (long)(svc.SigScanner?.Module?.BaseAddress ?? 0);
        return new JObject
        {
            ["supported"] = addresses.Error == null, ["unavailableReason"] = addresses.Error,
            ["sendEnabled"] = send?.IsEnabled == true, ["receiveEnabled"] = receive?.IsEnabled == true,
            ["sdkMvid"] = typeof(ZoneClient).Assembly.ManifestModule.ModuleVersionId.ToString(),
            ["sendRva"] = addresses.Send == 0 ? (long?)null : (long)addresses.Send - moduleBase,
            ["receiveRva"] = addresses.Receive == 0 ? (long?)null : (long)addresses.Receive - moduleBase,
            ["sendLayout"] = NativePacketReader.SendLayout, ["sendHeaderBytes"] = 32,
            ["receiveLayout"] = NativePacketReader.ReceiveLayout, ["receiveHeaderBytes"] = 16,
            ["receiveLengthSource"] = "zone_dequeue_descriptor_size_u64",
            ["sendLengthSource"] = "send_call_ipc_size_u64_plus_16",
            ["abiCodeSource"] = svc.SigScanner?.IsCopy == true ? "sdk_original_search_copy" : "live_entry",
            ["liveTrafficValidated"] = false,
        };
    }

    private (nint Send, nint Receive, string? Error) Resolve()
    {
        if ((send != null || receive != null) && validated is { } known) return known;
        try
        {
            var scanner = svc.SigScanner;
            var textStart = checked((long)scanner.Module.BaseAddress + scanner.TextSectionOffset);
            var textEnd = checked(textStart + scanner.TextSectionSize);
            var searchText = (long)scanner.TextSectionBase;
            var sendAddress = (long)ZoneClient.MemberFunctionPointers.SendPacket;
            if (sendAddress < textStart || sendAddress >= textEnd || searchText <= 0)
                return (0, 0, "SDK ZoneClient.SendPacket is unresolved or outside the game's .text section");

            // The SDK's search image preserves original bytes when live entries are
            // already hooked. Hook creation itself remains the SDK backend's job.
            byte[]? ReadText(long address, int length) =>
                address >= textStart && address <= textEnd - length
                    ? MemoryProbe.TryReadBytes((ulong)checked(searchText + (address - textStart)), length, out _)
                    : null;

            var abi = PacketHookAbi.Resolve(sendAddress, ReadText);
            if (abi.Error != null) return (0, 0, abi.Error);
            if (!Executable(sendAddress) || !Executable(abi.Receive) ||
                !Executable(abi.SendTransport) || !Executable(abi.ReceiveTransport))
                return (0, 0, "Zone wrappers or transport targets do not reside in executable game memory");
            validated = ((nint)sendAddress, (nint)abi.Receive, null);
            return validated.Value;
        }
        catch (Exception ex) { return (0, 0, "Native capture unavailable: " + ex.GetType().Name); }
    }

    private static bool Executable(long address) => address > 0 &&
        MemoryProbe.Query((ulong)address) is { Executable: true, Readable: true, Guarded: false, Committed: true };

    internal void Start(PacketCapture next)
    {
        // Existing disabled hooks can have patched entry bytes, so validate once before allocation.
        if (send == null && receive == null)
        {
            var address = Resolve();
            if (address.Error != null) throw new ToolException(address.Error);
            try
            {
                send = svc.Interop.HookFromAddress<ZoneClient.Delegates.SendPacket>(address.Send, Send);
                receive = svc.Interop.HookFromAddress<ReceiveDelegate>(address.Receive, Receive);
            }
            catch { Dispose(); throw; }
        }
        capture = next;
        try
        {
            if (next.Direction is "both" or "receive") receive!.Enable();
            if (next.Direction is "both" or "send") send!.Enable();
        }
        catch { Stop(); throw; }
    }

    private bool Send(ZoneClient* client, nint packet, uint a3, uint a4, bool a5)
    {
        System.Threading.Interlocked.Increment(ref inFlight);
        try
        {
            var current = capture;
            try
            {
                if (current?.Active == true && svc.Config.AllowMutatingTools)
                    NativePacketReader.Send(current, (ulong)packet);
            }
            catch (Exception) { current?.Invalid(); }
            var currentHook = System.Threading.Volatile.Read(ref send);
            if (currentHook is null) return false;
            try { return currentHook.Original(client, packet, a3, a4, a5); }
            catch { return false; }
        }
        finally
        {
            System.Threading.Interlocked.Decrement(ref inFlight);
        }
    }

    private byte Receive(ZoneClient* client, nint output)
    {
        System.Threading.Interlocked.Increment(ref inFlight);
        try
        {
            var currentHook = System.Threading.Volatile.Read(ref receive);
            if (currentHook is null) return 0;
            byte result;
            try { result = currentHook.Original(client, output); }
            catch { return 0; }
            var current = capture;
            try
            {
                if (result != 0 && current?.Active == true && svc.Config.AllowMutatingTools)
                    NativePacketReader.Receive(current, (ulong)output);
            }
            catch (Exception) { current?.Invalid(); }
            return result;
        }
        finally
        {
            System.Threading.Interlocked.Decrement(ref inFlight);
        }
    }

    internal void Stop()
    {
        capture = null;
        if (send?.IsEnabled == true) send.Disable();
        if (receive?.IsEnabled == true) receive.Disable();
    }

    internal void Dispose()
    {
        Stop();
        var deadline = Environment.TickCount64 + 250;
        while (System.Threading.Volatile.Read(ref inFlight) > 0 && Environment.TickCount64 < deadline)
            System.Threading.Thread.Yield();
        var s = System.Threading.Interlocked.Exchange(ref send, null);
        var r = System.Threading.Interlocked.Exchange(ref receive, null);
        try { s?.Dispose(); } catch { }
        try { r?.Dispose(); } catch { }
        validated = null;
    }
}
