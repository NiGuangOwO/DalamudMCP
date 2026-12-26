using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Dalamud.Plugin;
using DalamudMCP.Mcp;
using DalamudMCP.Runtime;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>Standalone runtime exploration; never connects to the CN debug server.</summary>
internal sealed class RuntimeTools : IDisposable
{
    private readonly GameServices svc;
    private readonly RuntimeCatalog catalog;
    private readonly NativeAccess native;
    private readonly RuntimeObservations observations;
    private readonly MemoryScan scans=new();
    private readonly Queue<object> trace=new();
    private readonly Assembly dalamud=typeof(IDalamudPluginInterface).Assembly;
    private readonly Assembly ffcs=typeof(FFXIVClientStructs.FFXIV.Client.Game.Control.TargetSystem).Assembly;
    private volatile bool disposed;
    private Type[]? cachedFfcsTypes;
    private (Type Type, FieldInfo Field, FieldInfo? ValueField, FieldInfo? StringField)[]? cachedFfcsAddresses;
    internal RuntimeTools(ToolRegistry registry,GameServices svc)
    {
        this.svc=svc;
        catalog=new RuntimeCatalog{Service=Service};native=new NativeAccess(catalog);
        observations=new RuntimeObservations(catalog,()=>svc.Config.AllowMutatingTools){InstallNative=InstallNative};
        svc.Framework.Update+=Tick;
        Add(registry,"service_list","List constructed Dalamud services as service:<fullName> roots for object_access.",
            Json.Schema(("filter","string","Type name contains",false),("offset","integer","Offset",false),("limit","integer","1..100",false)),Services);
        registry.AddAsync("object_access","object access","Inspect or invoke loaded managed types/members (Describe is metadata-only; Read/Query may run getters). Release object handles explicitly.",
            Json.SchemaWithEnum("action",new[]{"Types","Describe","Read","Query","Write","Invoke","Task","Release"},"Operation",true,
                ("root","string","service:exact type, type:exact type, or retained o handle",false),("member","string","Exact member id returned by Describe",false),("path","string","Dot/index path",false),
                ("paths","array of string","At most 32 read paths",false),("fields","array of string","Query projection",false),("where","object","Exact scalar filters",false),("arguments","array of object or string or integer or number or boolean or null","Exact JSON method arguments",false),("value","object or string or integer or number or boolean or null","Write value",false),
                ("filter","string","Metadata name contains",false),("offset","integer","Offset",false),("limit","integer","1..100",false)),
            async args =>
            {
                if (disposed) throw new ToolException("Runtime explorer unloaded");
                var success = false;
                try
                {
                    var action = args.Value<string>("action");
                    var result = action is null or "Types"
                        ? await Task.Run<object?>(() => catalog.Access(args)).ConfigureAwait(false)
                        : await svc.Framework.RunOnFrameworkThread<object?>(() =>
                        {
                            if (disposed) throw new ToolException("Runtime explorer unloaded");
                            return catalog.Access(args);
                        }).ConfigureAwait(false);
                    success = true;
                    return result;
                }
                finally { RecordTrace("object_access", success); }
            }, true);
        AddBackground(registry,"ffcs_index","Discover FFXIVClientStructs types, members, field layouts, and resolved symbols (no game calls).",
            Json.SchemaWithEnum("action",new[]{"Types","Describe","Layout","Symbols","Unresolved","ByAddr"},"Operation",true,("type","string","Exact FFCS type",false),("filter","string","Name contains",false),("address","string","ByAddr target",false),("offset","integer","Offset",false),("limit","integer","1..100",false)),Index);
        Add(registry,"ffcs_call","Invoke a discovered SDK MemberFunction/StaticAddress scalar/pointer wrapper on the framework thread (virtual/by-ref/struct-by-value refused; borrowed byte* text expires after call).",
            Json.Schema(("type","string","Exact installed FFCS type",true),("member","string","Supported method id from ffcs_index Describe",true),("instance","string","Live this address for an instance method",false),("arguments","array of object or string or integer or number or boolean or null","Exact arguments",false)),native.Call,true);
        Add(registry,"mem_read","Read raw hex or typed native layout fields at an address (copies whole structs; never dereferences pointers).",
            Json.Schema(("address","string","Exact address",true),("length","integer","1..65536",false),("type","string","Exact loaded native layout type",false),("path","string","Nested inline field path",false)),native.ReadMemory);
        Add(registry,"mem_write","Write 1..4096 bytes or one scalar field into writable committed memory via WriteProcessMemory and return readback.",
            Json.Schema(("address","string","Exact address",true),("hex","string","Bytes",false),("type","string","Native type",false),("path","string","Scalar field path",false),("value","string or integer or number or boolean","New scalar",false)),native.WriteMemory,true);
        registry.AddAsync("mem_scan","Bounded memory scan","Value/pattern scan and refinement over an explicit range (max 16 MiB, 1s, 8 sessions).",
            Json.SchemaWithEnum("action",new[]{"Value","Pattern","Filter","List","Drop"},"Operation",true,("rangeStart","string","Inclusive address",false),("rangeEnd","string","Exclusive address, at most 16 MiB",false),("valueType","string","u8/i8/u16/i16/u32/i32/u64/i64/f32/f64/bool",false),("value","string","Value or filter lower bound",false),("upper","string","Filter upper bound",false),("pattern","string","Hex bytes and ?? wildcards",false),("alignment","integer","1..64",false),("session","string","Scan id",false),("filter","string","Filter mode",false),("limit","integer","Returned addresses 1..256",false)),
            args=>Task.Run<object?>(()=>{lock(scans){if(disposed||!svc.Config.AllowMutatingTools)throw new ToolException("Runtime unloaded or mutation access disabled");return scans.Run(args);}}),true);
        Add(registry,"observe","Add, list, or remove finite Memwatch, native Hook (no bool ABI), Managedhook (optional 0Harmony), or Hostevent observations. Removed on gate close/unload.",
            Json.SchemaWithEnum("action",new[]{"Add","List","Remove"},"Operation",true,("mode","string","Memwatch, Hook, Managedhook or Hostevent",false),("address","string","Memwatch address",false),("instance","string","Object/type/service root",false),("member","string","Discovered method/event id",false),("captureBytes","integer","1..256",false),("pollIntervalMs","integer","20..60000",false),("durationSeconds","integer","1..300",false),("sampleEvery","integer","1..100000",false),("maxRecords","integer","1..4096",false),("id","string","Observation id",false)),observations.Manage,true);
        registry.AddAsync("evidence","Read runtime evidence","Non-draining cursor-based evidence reader (List/Get/Wait read-only; Clear requires mutation access).",
            Json.SchemaWithEnum("action",new[]{"List","Get","Wait","Clear"},"Operation",true,("cursor","integer","Previous nextCursor",false),("limit","integer","1..100",false),("sequence","integer","Exact sequence for Get",false),("observation","string","Optional observation id",false),("timeoutMs","integer","Wait deadline 0..15000",false)),async args=>
            {
                if(args.Value<string>("action")=="Clear"&&!svc.Config.AllowMutatingTools)throw new ToolException("Clear requires mutation access");
                return args.Value<string>("action")=="Wait"?await observations.WaitAsync(args).ConfigureAwait(false):observations.Evidence(args);
            });
        Add(registry,"control","Return runtime explorer process state, thread IDs (max 256, never suspends), or recent tool trace.",
            Json.SchemaWithEnum("action",new[]{"State","Threads","Trace"},"Operation",true,("limit","integer","1..100 for Trace (default 20)",false)),args=>
        {
            var action = args.Value<string>("action");
            return action switch
            {
                "State" => (object)new{running=!disposed,processId=Environment.ProcessId,independent=true,upstreamEndpoint=(string?)null,pauseSupported=false},
                "Threads" => ThreadsSnapshot(),
                "Trace" => TraceSnapshot(RuntimeCatalog.Int(args,"limit",1,100,20)),
                _ => throw new ToolException("action must be one of: State, Threads, Trace"),
            };
        });
    }
    private static object ThreadsSnapshot()
    {
        using var proc=Process.GetCurrentProcess();
        return new { threads=proc.Threads.Cast<ProcessThread>().Take(256).Select(t=>new{id=t.Id}).ToArray() };
    }
    private object TraceSnapshot(int limit)
    {
        lock (trace) return new { items = trace.Reverse().Take(limit).ToArray() };
    }
    private void RecordTrace(string name, bool success)
    {
        lock (trace)
        {
            trace.Enqueue(new { tool = name, timestampUtc = DateTime.UtcNow, success });
            while (trace.Count > 100) trace.Dequeue();
        }
    }
    private void Add(ToolRegistry registry,string name,string description,JObject schema,Func<JObject,object?> handler,bool mutating=false)
    {
        registry.Add(name,name.Replace('_',' '),description,schema,args=>
        {
            if(disposed)throw new ToolException("Runtime explorer unloaded");
            var success=false;
            try{var result=handler(args);success=true;return result;}
            finally{RecordTrace(name,success);}
        },mutating);
    }
    private void AddBackground(ToolRegistry registry,string name,string description,JObject schema,Func<JObject,object?> handler,bool mutating=false)
    {
        registry.AddAsync(name,name.Replace('_',' '),description,schema,args=>Task.Run<object?>(() =>
        {
            if(disposed)throw new ToolException("Runtime explorer unloaded");
            var success=false;
            try{var result=handler(args);success=true;return result;}
            finally{RecordTrace(name,success);}
        }),mutating);
    }
    private void Tick(Dalamud.Plugin.Services.IFramework _) { observations.Tick(); }
    private IDisposable InstallNative(MethodInfo method,Action<object[]> record)
    {
        var address=NativeAccess.ResolvedAddress(method);var state=NativeDetour.Build(method,record);
        var factory=typeof(Dalamud.Plugin.Services.IGameInteropProvider).GetMethods().Single(m=>m.Name=="HookFromAddress"&&m.GetParameters()[0].ParameterType==typeof(IntPtr));
        var hook=factory.MakeGenericMethod(state.Detour.GetType()).Invoke(svc.Interop,new object[]{address,state.Detour,Dalamud.Plugin.Services.IGameInteropProvider.HookBackend.Automatic})!;
        state.Original=(Delegate)hook.GetType().GetProperty("Original")!.GetValue(hook)!;
        try{hook.GetType().GetMethod("Enable")!.Invoke(hook,null);}catch{((IDisposable)hook).Dispose();throw;}
        return new NativeLease(hook,state);
    }
    private sealed class NativeLease : IDisposable
    {
        private object? hook;private readonly NativeDetour state;
        internal NativeLease(object hook,NativeDetour state){this.hook=hook;this.state=state;}
        public void Dispose()
        {
            var current = hook;
            hook = null;
            if (current is null) return;
            try { current.GetType().GetMethod("Disable")!.Invoke(current, null); }
            finally
            {
                try { ((IDisposable)current).Dispose(); } catch { }
                GC.KeepAlive(state);
            }
        }
    }
    private object? Service(string name)
    {
        var type=dalamud.GetType(name);if(type is null)return null;
        var wrapper=dalamud.GetType("Dalamud.Service`1")?.MakeGenericType(type);
        var get=wrapper?.GetMethod("GetNullable",RuntimeCatalog.All);var parameters=get?.GetParameters();
        if(parameters?.Length!=1||!parameters[0].ParameterType.IsEnum)return null;
        return get!.Invoke(null,new[]{Enum.Parse(parameters[0].ParameterType,"None")});
    }
    private object Services(JObject args)
    {
        // Never resolve services until the already-running container is available.
        if(Service("Dalamud.IoC.Internal.ServiceContainer") is null)return new{available=false,reason="Dalamud service container unavailable"};
        var filter=args.Value<string>("filter");var offset=RuntimeCatalog.Int(args,"offset",0,10000,0);var limit=RuntimeCatalog.Int(args,"limit",1,100,50);
        var types=RuntimeCatalog.SafeTypes(dalamud).Where(t=>t.CustomAttributes.Any(a=>a.AttributeType.Name.Contains("ServiceAttribute",StringComparison.Ordinal))&&
            (string.IsNullOrEmpty(filter)||t.FullName?.Contains(filter,StringComparison.OrdinalIgnoreCase)==true)).OrderBy(t=>t.FullName).ToArray();
        return new{total=types.Length,offset,nextOffset=offset+limit<types.Length?(int?)(offset+limit):null,items=types.Skip(offset).Take(limit).Select(t=>
        {
            object? value=null;try{value=Service(t.FullName!);}catch{ }
            return new{name=t.Name,fullName=t.FullName,constructed=value is not null,reference=value is null?null:$"service:{t.FullName}"};
        }).ToArray()};
    }
    private object Index(JObject args)
    {
        var action=args.Value<string>("action");var filter=args.Value<string>("filter");var offset=RuntimeCatalog.Int(args,"offset",0,100000,0);var limit=RuntimeCatalog.Int(args,"limit",1,100,32);
        var types = System.Threading.Volatile.Read(ref cachedFfcsTypes);
        if (types is null)
        {
            types = RuntimeCatalog.SafeTypes(ffcs).Where(t => t.IsValueType && !t.ContainsGenericParameters).ToArray();
            System.Threading.Volatile.Write(ref cachedFfcsTypes, types);
        }
        if(action=="Types")
        {
            var found=types.Where(t=>string.IsNullOrEmpty(filter)||t.FullName?.Contains(filter,StringComparison.OrdinalIgnoreCase)==true).OrderBy(t=>t.FullName).ToArray();
            return new{total=found.Length,nextOffset=offset+limit<found.Length?(int?)(offset+limit):null,types=found.Skip(offset).Take(limit).Select(t=>t.FullName).ToArray()};
        }
        if(action is "Describe" or "Layout")
        {
            var type=ffcs.GetType(args.Value<string>("type")??"")??throw new ToolException("Exact installed FFCS type required");
            return catalog.Describe(type,filter,offset,limit,true);
        }
        var typeFilter = args.Value<string>("type");
        var address = action == "ByAddr" ? NativeAccess.Address(args["address"]) : (ulong?)null;
        var entries = System.Threading.Volatile.Read(ref cachedFfcsAddresses);
        if (entries is null)
        {
            entries = types.SelectMany(type =>
                (type.GetNestedType("Addresses", RuntimeCatalog.All)?.GetFields(RuntimeCatalog.All) ?? Array.Empty<FieldInfo>())
                    .Where(f => f.IsStatic)
                    .Select(f =>
                    {
                        var symType = f.FieldType;
                        return (type, f, symType.GetField("Value", RuntimeCatalog.All), symType.GetField("String", RuntimeCatalog.All));
                    })).ToArray();
            System.Threading.Volatile.Write(ref cachedFfcsAddresses, entries);
        }
        var rows = new List<object>();
        foreach (var (type, field, valueField, stringField) in entries)
        {
            if (typeFilter is not null && type.FullName != typeFilter) continue;
            if (!string.IsNullOrEmpty(filter) && !field.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            var symbol = field.GetValue(null); if (symbol is null) continue;
            var pointer = valueField?.GetValue(symbol) as IntPtr? ?? IntPtr.Zero;
            if (action == "Unresolved" && pointer != IntPtr.Zero || address is { } target && unchecked((ulong)pointer.ToInt64()) != target) continue;
            rows.Add(new { type = type.FullName, member = field.Name, address = "0x" + pointer.ToInt64().ToString("X"), resolved = pointer != IntPtr.Zero, pattern = stringField?.GetValue(symbol)?.ToString() });
        }
        if(action is not ("Symbols" or "Unresolved" or "ByAddr"))throw new ToolException("Unknown FFCS action");
        return new{total=rows.Count,nextOffset=offset+limit<rows.Count?(int?)(offset+limit):null,items=rows.Skip(offset).Take(limit).ToArray()};
    }
    public void Dispose(){disposed=true;svc.Framework.Update-=Tick;observations.Dispose();lock(scans)scans.Clear();catalog.Dispose();}
}
