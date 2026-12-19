using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using DalamudMCP.Mcp;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Runtime;

/// <summary>Bounded, explicit-range value scans. No unbounded process-wide scans.</summary>
internal sealed class MemoryScan
{
    private sealed record Scan(Type Type, Dictionary<ulong,byte[]> Values, bool Complete);
    private readonly Dictionary<string,Scan> scans = new();
    private long next;
    internal static Type ValueType(string name) => name.ToLowerInvariant() switch {
        "byte" or "u8" => typeof(byte), "sbyte" or "i8" => typeof(sbyte), "short" or "i16" => typeof(short), "ushort" or "u16" => typeof(ushort),
        "int" or "i32" => typeof(int), "uint" or "u32" => typeof(uint), "long" or "i64" => typeof(long), "ulong" or "u64" => typeof(ulong),
        "float" or "f32" => typeof(float), "double" or "f64" => typeof(double), "bool" => typeof(bool), _ => throw new ToolException("Unsupported value type") };
    private static double Number(byte[] value, Type type) => Convert.ToDouble(NativeAccess.Decode(value, type), CultureInfo.InvariantCulture);

    private static bool MatchesScalar(byte[] bytes, Type type, string? text, double parsedDouble, long parsedLong, ulong parsedUlong, bool parsedBool)
    {
        var decoded = NativeAccess.Decode(bytes, type);
        if (type == typeof(bool)) return (bool)decoded == parsedBool;
        if (type == typeof(ulong)) return (ulong)decoded == parsedUlong;
        if (type == typeof(long)) return (long)decoded == parsedLong;
        if (type == typeof(float)) return ((float)decoded).Equals((float)parsedDouble);
        if (type == typeof(double)) return ((double)decoded).Equals(parsedDouble);
        return Convert.ToInt64(decoded, CultureInfo.InvariantCulture) == parsedLong;
    }

    private static int CompareScalar(byte[] a, byte[] b, Type type)
    {
        var va = NativeAccess.Decode(a, type);
        var vb = NativeAccess.Decode(b, type);
        if (type == typeof(bool)) return ((bool)va).CompareTo((bool)vb);
        if (type == typeof(ulong)) return ((ulong)va).CompareTo((ulong)vb);
        if (type == typeof(long)) return ((long)va).CompareTo((long)vb);
        if (type == typeof(float)) return ((float)va).CompareTo((float)vb);
        if (type == typeof(double)) return ((double)va).CompareTo((double)vb);
        return Convert.ToInt64(va, CultureInfo.InvariantCulture).CompareTo(Convert.ToInt64(vb, CultureInfo.InvariantCulture));
    }

    private static bool TryParseTarget(Type type, string? text, out double d, out long l, out ulong u, out bool b)
    {
        d = 0; l = 0; u = 0; b = false;
        if (text is null) return false;
        if (type == typeof(bool))
        {
            if (bool.TryParse(text, out b)) { d = b ? 1 : 0; l = b ? 1 : 0; u = b ? 1UL : 0UL; return true; }
            if (text == "1") { b = true; d = 1; l = 1; u = 1; return true; }
            if (text == "0") { b = false; return true; }
            return false;
        }
        if (type == typeof(ulong))
        {
            if (!ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out u)) return false;
            d = u;
            if (u <= long.MaxValue) l = (long)u;
            return true;
        }
        if (type is { } t && (t == typeof(float) || t == typeof(double)))
        {
            return double.TryParse(text, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out d);
        }
        if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) return false;
        d = l;
        if (l >= 0) u = (ulong)l;
        return true;
    }

    internal object Run(JObject args)
    {
        var action = args.Value<string>("action");
        if (action == "List") return new { sessions = scans.Select(p => new { id = p.Key, count = p.Value.Values.Count, complete = p.Value.Complete }).ToArray() };
        if (action == "Drop") return new { removed = scans.Remove(args.Value<string>("session") ?? "") };
        var limit = RuntimeCatalog.Int(args, "limit", 1, 256, 16);
        if (action == "Filter")
        {
            if (!scans.TryGetValue(args.Value<string>("session") ?? "", out var scan)) throw new ToolException("Unknown scan session");
            var mode = args.Value<string>("filter") ?? "changed";
            if (!new[] { "changed", "unchanged", "increased", "decreased", "equals", "between" }.Contains(mode)) throw new ToolException("Unknown filter");
            double lowD = 0, upD = 0;
            long lowL = 0, upL = 0;
            ulong lowU = 0, upU = 0;
            bool lowB = false;
            if (mode is "equals" or "between")
            {
                var lowText = args["value"]?.ToString() ?? "0";
                var upText = args["upper"]?.ToString() ?? lowText;
                if (!TryParseTarget(scan.Type, lowText, out lowD, out lowL, out lowU, out lowB))
                    throw new ToolException($"Invalid value '{lowText}' for {scan.Type.Name}");
                if (!TryParseTarget(scan.Type, upText, out upD, out upL, out upU, out _))
                    throw new ToolException($"Invalid upper bound '{upText}' for {scan.Type.Name}");
            }
            var keep = new Dictionary<ulong, byte[]>(); var lost = 0;
            foreach (var entry in scan.Values)
            {
                byte[] current; try { current = NativeAccess.Read(entry.Key, entry.Value.Length); } catch (ToolException) { lost++; continue; }
                var equal = current.SequenceEqual(entry.Value);
                bool accept;
                try
                {
                    accept = mode switch
                    {
                        "changed" => !equal,
                        "unchanged" => equal,
                        "increased" => CompareScalar(current, entry.Value, scan.Type) > 0,
                        "decreased" => CompareScalar(current, entry.Value, scan.Type) < 0,
                        "equals" => MatchesScalar(current, scan.Type, null, lowD, lowL, lowU, lowB),
                        _ => scan.Type == typeof(ulong)
                            ? (ulong)NativeAccess.Decode(current, scan.Type) >= lowU && (ulong)NativeAccess.Decode(current, scan.Type) <= upU
                            : scan.Type == typeof(long)
                                ? (long)NativeAccess.Decode(current, scan.Type) >= lowL && (long)NativeAccess.Decode(current, scan.Type) <= upL
                                : Number(current, scan.Type) >= lowD && Number(current, scan.Type) <= upD,
                    };
                }
                catch (OverflowException) { accept = false; }
                catch (FormatException) { accept = false; }
                if (accept) keep.Add(entry.Key, current);
            }
            scans[args.Value<string>("session")!] = scan with { Values = keep, Complete = scan.Complete && lost == 0 };
            return new { session = args.Value<string>("session"), count = keep.Count, lost, complete = scan.Complete && lost == 0, addresses = keep.Keys.Take(limit).Select(a => "0x" + a.ToString("X")).ToArray() };
        }
        if (action is not ("Value" or "Pattern")) throw new ToolException("action must be Value, Pattern, Filter, List or Drop");
        var start = NativeAccess.Address(args["rangeStart"]); var end = NativeAccess.Address(args["rangeEnd"]);
        if (end <= start || end - start > 16 * 1024 * 1024) throw new ToolException("Explicit readable scan range must be 1..16 MiB");
        var type = action == "Value" ? ValueType(args.Value<string>("valueType") ?? "int") : typeof(byte);
        var size = NativeAccess.Size(type); byte?[]? pattern = null;
        if (action == "Pattern")
        {
            var text = args.Value<string>("pattern") ?? throw new ToolException("pattern required");
            if (text.Length > 2048) throw new ToolException("Pattern too long");
            try
            {
                pattern = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s is "?" or "??" ? (byte?)null : byte.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture))
                    .ToArray();
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                throw new ToolException("Invalid byte pattern");
            }
            if (pattern.Length is < 1 or > 256) throw new ToolException("Pattern must contain 1..256 bytes");
            size = pattern.Length;
        }
        double targetD = 0; long targetL = 0; ulong targetU = 0; bool targetB = false;
        if (action == "Value")
        {
            var valueText = args["value"]?.ToString() ?? throw new ToolException("value required");
            if (!TryParseTarget(type, valueText, out targetD, out targetL, out targetU, out targetB))
                throw new ToolException($"Invalid value '{valueText}' for {type.Name}");
        }
        var alignment = RuntimeCatalog.Int(args, "alignment", 1, 64, action == "Value" ? size : 1);
        var values = new Dictionary<ulong, byte[]>(); var complete = true; var skipped = 0UL; var watch = Stopwatch.StartNew();
        if (end >= (ulong)size)
        {
            var lastStart = end - (ulong)size;
            var cursor = start;
            while (cursor <= lastStart)
            {
                if (watch.ElapsedMilliseconds > 1000) { complete = false; break; }
                var region = MemoryProbe.Query(cursor);
                if (region is null || !region.Committed || !region.Readable)
                {
                    var nextBoundary = region is not null && region.RegionSize > 0 && region.RegionBase <= ulong.MaxValue - region.RegionSize
                        ? region.RegionBase + region.RegionSize
                        : cursor + 4096;
                    var skipTo = Math.Min(end, Math.Max(nextBoundary, cursor + 1));
                    skipped += skipTo - cursor;
                    complete = false;
                    cursor = skipTo;
                    continue;
                }

                var regionEnd = region.RegionBase <= ulong.MaxValue - region.RegionSize
                    ? region.RegionBase + region.RegionSize
                    : ulong.MaxValue;
                var availInRegion = regionEnd > cursor ? regionEnd - cursor : 0;
                var readLen = (int)Math.Min(65536ul, Math.Min(end - cursor, availInRegion));
                if (readLen < size)
                {
                    // Stitch across a boundary between two adjacent readable regions.
                    var seam = new byte[size];
                    var filled = 0;
                    var seamOk = true;
                    while (filled < size)
                    {
                        var part = MemoryProbe.TryReadBytes(cursor + (ulong)filled, size - filled, out _);
                        if (part is null || part.Length == 0) { seamOk = false; break; }
                        Buffer.BlockCopy(part, 0, seam, filled, part.Length);
                        filled += part.Length;
                    }
                    if (seamOk)
                    {
                        bool match;
                        if (pattern is not null) { match = true; for (var i = 0; i < size; i++) if (pattern[i] is { } b && b != seam[i]) { match = false; break; } }
                        else { try { match = MatchesScalar(seam, type, null, targetD, targetL, targetU, targetB); } catch (OverflowException) { match = false; } }
                        if (match)
                        {
                            if (values.Count == 16384) { complete = false; break; }
                            values[cursor] = seam;
                        }
                    }
                    else { skipped += (ulong)Math.Min((ulong)alignment, end - cursor); complete = false; }
                    cursor += (ulong)alignment;
                    continue;
                }

                byte[] bytes;
                try { bytes = NativeAccess.Read(cursor, readLen); }
                catch (ToolException) { skipped += (ulong)readLen; cursor += (ulong)readLen; complete = false; continue; }

                var count = bytes.Length;
                var advance = Math.Max(alignment, ((count - size + 1) / alignment) * alignment);
                for (var offset = 0; offset + size <= count; offset += alignment)
                {
                    bool match;
                    if (pattern is not null) { match = true; for (var i = 0; i < size; i++) if (pattern[i] is { } b && b != bytes[offset + i]) { match = false; break; } }
                    else { try { match = MatchesScalar(bytes.AsSpan(offset, size).ToArray(), type, null, targetD, targetL, targetU, targetB); } catch (OverflowException) { match = false; } }
                    if (!match) continue;
                    if (values.Count == 16384) { complete = false; break; }
                    values[cursor + (ulong)offset] = bytes.AsSpan(offset, size).ToArray();
                }
                if (values.Count == 16384) break;
                cursor += (ulong)advance;
            }
        }
        string? id = null;
        if (action == "Value") { if (scans.Count >= 8) throw new ToolException("Eight scan sessions reached; drop one first"); id = "s" + ++next; scans.Add(id, new Scan(type, values, complete)); }
        return new { session = id, count = values.Count, complete, skippedBytes = skipped, addresses = values.Keys.Take(limit).Select(a => "0x" + a.ToString("X")).ToArray() };
    }
    internal void Clear()=>scans.Clear();
}
