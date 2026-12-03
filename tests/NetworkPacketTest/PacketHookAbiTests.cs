using System.Buffers.Binary;
using DalamudMCP.Network;

internal static class PacketHookAbiTests
{
    internal static void Run(Action<bool, string> check)
    {
        const long oldBase = 0x140000000, newBase = 0x7FF600000000;
        var first = Image(oldBase, 0x120, 0x100, 0x500, 0x400);
        var firstResult = PacketHookAbi.Resolve(oldBase + 0x120, first.Read);
        check(firstResult == (oldBase + 0x100, oldBase + 0x500, oldBase + 0x400, null),
            "zone ABI resolves the SDK wrapper, adjacent leaf and both transports");

        var relocated = Image(newBase, 0x740, 0x710, 0x420, 0x230);
        var result = PacketHookAbi.Resolve(newBase + 0x740, relocated.Read);
        check(result == (newBase + 0x710, newBase + 0x420, newBase + 0x230, null),
            "same ABI accepts different module base, RVAs, padding and negative relative branches");

        RejectChange(0x121, 0x90, "changed SDK send wrapper is rejected");
        RejectChange(0x103, 0x90, "changed dequeue connection offset is rejected");
        RejectChange(0x115, 0x90, "intervening instructions break the adjacent leaf contract");
        RejectChange(0x400 + 42, 0x18, "changed dequeue result offset is rejected");
        RejectChange(0x500 + 0x54, 0x28, "changed send payload offset is rejected");
        RejectChange(0x500 + 0x65, 0x40, "changed packet descriptor data offset is rejected");

        var outside = Image(oldBase, 0x120, 0x100, 0x500, 0x400);
        BinaryPrimitives.WriteInt32LittleEndian(outside.Bytes.AsSpan(0x100 + 12), int.MaxValue);
        check(PacketHookAbi.Resolve(oldBase + 0x120, outside.Read).Error != null, "branch outside the text image is rejected");
        var sameTarget = Image(oldBase, 0x120, 0x100, 0x500, 0x500);
        check(PacketHookAbi.Resolve(oldBase + 0x120, sameTarget.Read).Error != null, "shared transport target is rejected");
        check(PacketHookAbi.Resolve(oldBase + 0x120, (address, length) => first.Read(address, length - 1)).Error != null,
            "short code reads are refused");

        void RejectChange(int offset, byte value, string label)
        {
            var image = Image(oldBase, 0x120, 0x100, 0x500, 0x400);
            image.Bytes[offset] = value;
            check(PacketHookAbi.Resolve(oldBase + 0x120, image.Read).Error != null, label);
        }
    }

    private static (byte[] Bytes, Func<long, int, byte[]?> Read) Image(long imageBase, int send, int receive, int sendTarget, int receiveTarget)
    {
        var bytes = new byte[0x900];
        bytes.AsSpan().Fill(0xCC);
        Convert.FromHexString("4883EC28488B89980000004885C9741F44894424304C8D44243044894C2434440FB64C2450E8000000004883C428C332C04883C428C3").CopyTo(bytes, send);
        Convert.FromHexString("488B89980000004885C90F850000000032C0C3").CopyTo(bytes, receive);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(send + 38), sendTarget - send - 42);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(receive + 12), receiveTarget - receive - 16);
        Convert.FromHexString("48895C2418574883EC204883B98800000000488BFA488BD97641488B81800000004C8B00498B401048894210").CopyTo(bytes, receiveTarget);
        Convert.FromHexString("48895C240848897424104C896424185541564157488BEC4883EC70488BD9450FB6E18B89100100004D8BF8488BF2").CopyTo(bytes, sendTarget);
        Convert.FromHexString("4C8B4608488D4DC08B16").CopyTo(bytes, sendTarget + 0x40);
        Convert.FromHexString("4C8B4608488D56204983E810").CopyTo(bytes, sendTarget + 0x4E);
        Convert.FromHexString("4C8B4330488B5338").CopyTo(bytes, sendTarget + 0x5E);
        return (bytes, (address, length) => address >= imageBase && address - imageBase <= bytes.Length - length
            ? bytes.AsSpan((int)(address - imageBase), length).ToArray()
            : null);
    }
}
