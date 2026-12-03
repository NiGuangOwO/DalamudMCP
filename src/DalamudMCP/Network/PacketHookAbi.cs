using System;
using System.Buffers.Binary;

namespace DalamudMCP.Network;

internal static class PacketHookAbi
{
    // The SDK resolves ZoneClient.SendPacket. Its original wrapper forwards RDX
    // unchanged to the send transport and returns the transport's boolean result.
    private static readonly byte[] SendCall = Convert.FromHexString(
        "4883EC28488B89980000004885C9741F44894424304C8D44243044894C2434440FB64C2450E8");
    private static readonly byte[] SendReturn = Convert.FromHexString("4883C428C332C04883C428C3");
    private static readonly byte[] ReceiveBranch = Convert.FromHexString("488B89980000004885C90F85");
    private static readonly byte[] ReceiveEmpty = Convert.FromHexString("32C0C3");

    // Check the code reached by each wrapper. The send path takes the packet in RDX,
    // reads the IPC length and opcode, slices at +32 and uses the descriptor at +48/+56.
    private static readonly byte[] SendTransportEntry = Convert.FromHexString(
        "48895C240848897424104C896424185541564157488BEC4883EC70488BD9450FB6E18B89100100004D8BF8488BF2");
    private static readonly byte[] SendHeader = Convert.FromHexString("4C8B4608488D4DC08B16");
    private static readonly byte[] SendPayload = Convert.FromHexString("4C8B4608488D56204983E810");
    private static readonly byte[] Descriptor = Convert.FromHexString("4C8B4330488B5338");
    // The nonempty dequeue path stores the queued descriptor in output (RDX) at +16.
    private static readonly byte[] ReceiveTransportEntry = Convert.FromHexString(
        "48895C2418574883EC204883B98800000000488BFA488BD97641488B81800000004C8B00498B401048894210");

    private const int NeighborBytes = 64;
    private const int TransportBytes = 320;
    private const int RelativeBytes = sizeof(int);

    internal static (long Receive, long SendTransport, long ReceiveTransport, string? Error) Resolve(
        long send, Func<long, int, byte[]?> readText)
    {
        var sendCode = readText(send, SendCall.Length + RelativeBytes + SendReturn.Length);
        if (sendCode?.Length != SendCall.Length + RelativeBytes + SendReturn.Length ||
            !sendCode.AsSpan(0, SendCall.Length).SequenceEqual(SendCall) ||
            !sendCode.AsSpan(SendCall.Length + RelativeBytes).SequenceEqual(SendReturn))
            return (0, 0, 0, "SDK ZoneClient.SendPacket wrapper does not match the supported calling convention");

        // The inspected ZoneClient dequeue leaf immediately precedes SendPacket,
        // separated only by compiler alignment padding. Derive its location from
        // that structure so an unrelated match elsewhere in .text cannot qualify.
        var beforeSend = readText(send - NeighborBytes, NeighborBytes);
        if (beforeSend?.Length != NeighborBytes)
            return (0, 0, 0, "Adjacent ZoneClient dequeue wrapper is unavailable");
        var wrapperSize = ReceiveBranch.Length + RelativeBytes + ReceiveEmpty.Length;
        var wrapperEnd = beforeSend.AsSpan().LastIndexOfAnyExcept((byte)0xCC) + 1;
        if (wrapperEnd < wrapperSize)
            return (0, 0, 0, "Adjacent ZoneClient dequeue wrapper is unavailable");
        var wrapperStart = wrapperEnd - wrapperSize;
        var receiveCode = beforeSend.AsSpan(wrapperStart, wrapperSize);
        if (!receiveCode[..ReceiveBranch.Length].SequenceEqual(ReceiveBranch) ||
            !receiveCode[(ReceiveBranch.Length + RelativeBytes)..].SequenceEqual(ReceiveEmpty))
            return (0, 0, 0, "Adjacent ZoneClient dequeue wrapper does not match the supported calling convention");
        var receive = send - NeighborBytes + wrapperStart;

        var sendTarget = RelativeTarget(send, sendCode, SendCall.Length);
        var receiveTarget = RelativeTarget(receive, receiveCode, ReceiveBranch.Length);
        if (sendTarget == receiveTarget || sendTarget == send || receiveTarget == receive ||
            sendTarget == receive || receiveTarget == send)
            return (0, 0, 0, "Zone transport wrappers do not resolve to distinct implementations");

        var sendTransport = readText(sendTarget, TransportBytes);
        if (sendTransport?.Length != TransportBytes || !sendTransport.AsSpan().StartsWith(SendTransportEntry) ||
            !InOrder(sendTransport.AsSpan(SendTransportEntry.Length), SendHeader, SendPayload, Descriptor))
            return (0, 0, 0, "Zone send transport does not match the supported packet layout");
        var receiveTransport = readText(receiveTarget, ReceiveTransportEntry.Length);
        if (!receiveTransport.AsSpan().SequenceEqual(ReceiveTransportEntry))
            return (0, 0, 0, "Zone dequeue transport does not match the supported result layout");

        return (receive, sendTarget, receiveTarget, null);
    }

    private static long RelativeTarget(long address, ReadOnlySpan<byte> code, int displacementOffset) =>
        checked(address + displacementOffset + RelativeBytes + BinaryPrimitives.ReadInt32LittleEndian(code[displacementOffset..]));

    private static bool InOrder(ReadOnlySpan<byte> code, params byte[][] landmarks)
    {
        foreach (var landmark in landmarks)
        {
            var index = code.IndexOf(landmark);
            if (index < 0) return false;
            code = code[(index + landmark.Length)..];
        }
        return true;
    }
}
