using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Events;

/// <summary>Bounded encounter storage, independent of native hooks and the game loop.</summary>
internal sealed class CombatRecording
{
    internal sealed class Encounter
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public long StartedAt { get; init; }
        public long? EndedAt { get; set; }
        public string? EndReason { get; set; }
        public uint TerritoryId { get; init; }
        public uint JobId { get; init; }
        public bool PartialStart { get; init; }
        public int DroppedEvents { get; set; }
        public int PayloadBytes { get; set; }
        // Add owns the stored clones. Readers may copy the references on the framework thread
        // and inspect them in the background; never mutate an event after it has been appended.
        public List<JObject> Events { get; } = new();
        public object Summary() => new { id = Id, startedAt = StartedAt, endedAt = EndedAt,
            durationMs = (EndedAt ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) - StartedAt,
            endReason = EndReason, territoryId = TerritoryId, jobId = JobId,
            partialStart = PartialStart, eventCount = Events.Count, droppedEvents = DroppedEvents, payloadBytes = PayloadBytes };
    }

    private readonly List<Encounter> encounters = new();
    private readonly Queue<(long Time, JObject Data)> preRoll = new();
    private long sequence;
    public int MaxEvents { get; }
    public int MaxEncounters { get; }
    public int EvictedEncounters { get; private set; }
    public Encounter? Active { get; private set; }
    public IReadOnlyList<Encounter> Encounters => encounters;
    public event Action<Encounter>? EncounterEnded;

    public CombatRecording(int maxEvents = 20000, int maxEncounters = 5)
    {
        if (maxEvents is < 100 or > 50000 || maxEncounters is < 1 or > 10)
            throw new ArgumentOutOfRangeException(nameof(maxEvents));
        MaxEvents = maxEvents;
        MaxEncounters = maxEncounters;
    }

    public void Begin(long now, uint territory, uint job, bool partial = false)
    {
        if (Active != null) return;
        if (encounters.Count == MaxEncounters) { encounters.RemoveAt(0); EvictedEncounters++; }
        Active = new Encounter { StartedAt = now, TerritoryId = territory, JobId = job, PartialStart = partial };
        encounters.Add(Active);
        AddOwned(now, new JObject { ["type"] = "combat_start", ["partialStart"] = partial });
        foreach (var entry in preRoll)
        {
            if (now - entry.Time <= 1500 && entry.Time <= now)
            {
                entry.Data["prePull"] = true;
                AddOwned(entry.Time, entry.Data);
            }
        }
        preRoll.Clear();
    }

    public void Record(long now, JObject data, bool allowPreRoll = false)
    {
        if (Active != null)
        {
            var copy = (JObject)data.DeepClone();
            if (now < Active.StartedAt) copy["prePull"] = true;
            AddOwned(now, copy);
        }
        else if (allowPreRoll)
        {
            while (preRoll.Count > 0 && (now - preRoll.Peek().Time > 1500 || preRoll.Count >= 256)) preRoll.Dequeue();
            preRoll.Enqueue((now, (JObject)data.DeepClone()));
        }
    }

    /// <summary>Takes ownership of a freshly created event object without cloning it.</summary>
    internal void RecordOwned(long now, JObject ownedData, bool allowPreRoll = false)
    {
        if (Active != null)
        {
            if (now < Active.StartedAt) ownedData["prePull"] = true;
            AddOwned(now, ownedData);
        }
        else if (allowPreRoll)
        {
            while (preRoll.Count > 0 && (now - preRoll.Peek().Time > 1500 || preRoll.Count >= 256)) preRoll.Dequeue();
            preRoll.Enqueue((now, ownedData));
        }
    }

    private void AddOwned(long now, JObject owned)
    {
        var fight = Active!;
        // Reserve one slot for the end marker; never silently present a truncated fight as complete.
        if (fight.Events.Count >= MaxEvents - 1 && owned.Value<string>("type") != "combat_end")
        { fight.DroppedEvents++; return; }
        owned["id"] = ++sequence;
        owned["timestamp"] = now;
        owned["elapsedMs"] = now - fight.StartedAt;
        var bytes = EstimateUtf8JsonBytes(owned);
        if (fight.PayloadBytes + bytes > 8 * 1024 * 1024 && owned.Value<string>("type") != "combat_end")
        { fight.DroppedEvents++; return; }
        fight.PayloadBytes += bytes;
        fight.Events.Add(owned);
    }

    /// <summary>Computes the compact UTF-8 JSON byte length of a JToken without serializing to a string.</summary>
    internal static int EstimateUtf8JsonBytes(JToken token)
    {
        switch (token.Type)
        {
            case JTokenType.Object:
            {
                var obj = (JObject)token;
                var total = 2; // {}
                var first = true;
                foreach (var prop in obj.Properties())
                {
                    if (!first) total++;
                    first = false;
                    total += EstimateJsonStringBytes(prop.Name) + 1 + EstimateUtf8JsonBytes(prop.Value);
                }
                return total;
            }
            case JTokenType.Array:
            {
                var arr = (JArray)token;
                var total = 2; // []
                for (var i = 0; i < arr.Count; i++)
                {
                    if (i > 0) total++;
                    total += EstimateUtf8JsonBytes(arr[i]);
                }
                return total;
            }
            case JTokenType.String:
                return EstimateJsonStringBytes(((JValue)token).Value as string);
            case JTokenType.Integer:
            {
                var raw = ((JValue)token).Value;
                Span<char> buf = stackalloc char[64];
                if (raw is long l && l.TryFormat(buf, out var n, provider: System.Globalization.CultureInfo.InvariantCulture)) return n;
                if (raw is ulong ul && ul.TryFormat(buf, out n, provider: System.Globalization.CultureInfo.InvariantCulture)) return n;
                if (raw is int i && i.TryFormat(buf, out n, provider: System.Globalization.CultureInfo.InvariantCulture)) return n;
                if (raw is uint ui && ui.TryFormat(buf, out n, provider: System.Globalization.CultureInfo.InvariantCulture)) return n;
                if (raw is short s && s.TryFormat(buf, out n, provider: System.Globalization.CultureInfo.InvariantCulture)) return n;
                if (raw is ushort us && us.TryFormat(buf, out n, provider: System.Globalization.CultureInfo.InvariantCulture)) return n;
                if (raw is byte b && b.TryFormat(buf, out n, provider: System.Globalization.CultureInfo.InvariantCulture)) return n;
                if (raw is sbyte sb && sb.TryFormat(buf, out n, provider: System.Globalization.CultureInfo.InvariantCulture)) return n;
                return System.Text.Encoding.UTF8.GetByteCount(token.ToString(Newtonsoft.Json.Formatting.None));
            }
            case JTokenType.Float:
            {
                var raw = ((JValue)token).Value;
                Span<char> buf = stackalloc char[64];
                if (raw is double d && double.IsFinite(d) && d.TryFormat(buf, out var n, "R", System.Globalization.CultureInfo.InvariantCulture))
                {
                    var hasFractionOrExp = false;
                    for (var i = 0; i < n; i++)
                    {
                        if (buf[i] is '.' or 'E' or 'e') { hasFractionOrExp = true; break; }
                    }
                    return hasFractionOrExp ? n : n + 2; // Newtonsoft writes ".0" for whole doubles
                }
                if (raw is float f && float.IsFinite(f) && f.TryFormat(buf, out n, "R", System.Globalization.CultureInfo.InvariantCulture))
                {
                    var hasFractionOrExp = false;
                    for (var i = 0; i < n; i++)
                    {
                        if (buf[i] is '.' or 'E' or 'e') { hasFractionOrExp = true; break; }
                    }
                    return hasFractionOrExp ? n : n + 2;
                }
                if (raw is decimal m && m.TryFormat(buf, out n, provider: System.Globalization.CultureInfo.InvariantCulture))
                    return n;
                return System.Text.Encoding.UTF8.GetByteCount(token.ToString(Newtonsoft.Json.Formatting.None));
            }
            case JTokenType.Boolean:
                return ((JValue)token).Value is true ? 4 : 5;
            case JTokenType.Null:
            case JTokenType.Undefined:
                return 4;
            default:
                return System.Text.Encoding.UTF8.GetByteCount(token.ToString(Newtonsoft.Json.Formatting.None));
        }
    }

    private static int EstimateJsonStringBytes(string? value)
    {
        if (value is null) return 4;
        var total = 2 + System.Text.Encoding.UTF8.GetByteCount(value);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (c is '"' or '\\' or '\b' or '\f' or '\n' or '\r' or '\t') total += 1;
            else if (c < 0x20) total += 5; // \u00XX
        }
        return total;
    }

    public void End(long now, string reason)
    {
        if (Active == null) { preRoll.Clear(); return; }
        AddOwned(now, new JObject { ["type"] = "combat_end", ["reason"] = reason });
        var completed = Active;
        completed.EndedAt = now;
        completed.EndReason = reason;
        Active = null;
        preRoll.Clear();
        EncounterEnded?.Invoke(completed);
    }

    public Encounter Get(string? id) => (id == null ? encounters.LastOrDefault() : encounters.Find(e => e.Id == id))
        ?? throw new InvalidOperationException("No retained encounter with this id.");

    public object Read(string? id, long afterId, int count)
    {
        var fight = Get(id);
        var events = fight.Events.Where(e => e.Value<long>("id") > afterId).Take(Math.Clamp(count, 1, 500)).ToArray();
        var last = events.LastOrDefault()?.Value<long>("id") ?? afterId;
        return new { encounter = fight.Summary(), events, lastId = last,
            hasMore = fight.Events.Any(e => e.Value<long>("id") > last) };
    }
}
