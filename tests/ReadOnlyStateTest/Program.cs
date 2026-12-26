using System.Globalization;
using System.Runtime.InteropServices;
using Dalamud.Plugin.Services;
using DalamudMCP.Mcp;
using DalamudMCP.Tools;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.STD;
using FFXIVClientStructs.STD.Helper;
using Lumina.Excel.Sheets;
using Newtonsoft.Json.Linq;
using PluginLoadTest;

internal static unsafe class Program
{
    private static int checks;
    private static readonly List<nint> allocations = new();
    private static void Check(bool ok, string message) { if (!ok) throw new Exception(message); checks++; Console.WriteLine("PASS " + message); }
    private static void Refused(System.Action work,string message) { try { work(); } catch (ToolException) { Check(true,message);return; } throw new Exception(message); }
    private static T* Alloc<T>(int count=1) where T:unmanaged
    { var p=Marshal.AllocHGlobal(sizeof(T)*count);new Span<byte>((void*)p,sizeof(T)*count).Clear();allocations.Add(p);return (T*)p; }
    private static int Main(string[] args)
    {
        try
        {
            Coordinates(); Flags(); Tethers(); Items(); Currencies(); Caps(); Boundaries();
            if (!args.Contains("--no-data")) Data();
            Console.WriteLine($"{checks}/{checks} checks passed");return 0;
        }
        finally { foreach (var p in allocations) Marshal.FreeHGlobal(p); }
    }
    private static void Coordinates()
    {
        foreach (var scale in new uint[] { 50,100,200,400 })
        {
            var map=new MapParameters(364,641,scale,37,-89);var point=new MapPoint(-107.2,-40.17,16.02);
            var description=MapCoordinateMath.Describe(map,point);
            var fromMap=MapCoordinateMath.ToWorld(map,"map",(JObject)description["map"]!);
            var fromTexture=MapCoordinateMath.ToWorld(map,"texture",(JObject)description["texture"]!);
            Check(Math.Abs(fromMap.X-point.X)<0.003 && Math.Abs(fromMap.Z-point.Z)<0.003,"map display round trip preserves offsets and scale " + scale);
            Check(Math.Abs(fromTexture.X-point.X)<1e-8 && Math.Abs(fromTexture.Z-point.Z)<1e-8,"2048 texture round trip preserves exact offsets and scale " + scale);
            Check(!fromMap.Height.HasValue && !fromTexture.Height.HasValue && description.Value<bool>("heightKnown"),"height never appears from map/texture conversion " + scale);
        }
        var p=new MapParameters(1,1,100,0,0);
        Check(MapCoordinateMath.ToWorld(p,"texture",JObject.Parse("{x:1024,y:1024}"))==new MapPoint(0,0,null),"texture centre is world origin with zero offsets");
        Refused(()=>MapCoordinateMath.ToWorld(p with {SizeFactor=0},"world",JObject.Parse("{x:0,z:0}")),"zero map scale refused");
        Refused(()=>MapCoordinateMath.ToWorld(p,"world",JObject.Parse("{x:'1',z:0}")),"numeric strings refused");
        Refused(()=>MapCoordinateMath.Describe(p,new(double.NaN,0,null)),"non-finite converted coordinates refused");
        Refused(()=>MapCoordinateMath.ToWorld(p,"texture",JObject.Parse("{x:1000001,y:0}")),"oversized input coordinates refused");
        Refused(()=>ReadOnlyArguments.UInt(JObject.Parse("{id:1.0}"),"id"),"floating IDs refused");
        Refused(()=>ReadOnlyArguments.Boolean(JObject.Parse("{b:'true'}"),"b",false),"string booleans refused");
        var culture=CultureInfo.CurrentCulture;
        try { CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo("fr-FR");Check(ReadOnlyArguments.Number(JObject.Parse("{x:1.25}"),"x")==1.25,"JSON numeric parsing is culture independent"); }
        finally { CultureInfo.CurrentCulture=culture; }
    }
    private static void Flags()
    {
        var p=Alloc<AgentMap>();
        var empty=MapFlagRead.ReadAt((nint)p,_=>null);
        Check(empty.Value<bool>("available") && empty.Value<bool>("complete") && empty.Value<int>("count")==0,"readable zero flags are a known empty snapshot");
        p->FlagMarkerCount=1;p->FlagMapMarkers[0].MapId=364;p->FlagMapMarkers[0].TerritoryId=641;
        p->FlagMapMarkers[0].XFloat=-107.2f;p->FlagMapMarkers[0].YFloat=-40.17f;
        var result=MapFlagRead.ReadAt((nint)p,_=>new(364,641,200,0,0));
        Check(result.Value<bool>("complete") && result["flags"]![0]!["world"]!["y"]!.Type==JTokenType.Null && !(bool)result["flags"]![0]!["heightKnown"]!,"native flags preserve world X/Z and unknown height");
        Check(!MapFlagRead.ReadAt((nint)p,_=>new(364,1,200,0,0)).Value<bool>("complete"),"flag territory mismatch is incomplete");
        Check(!MapFlagRead.ReadAt((nint)p,_=>new(364,641,0,0,0)).Value<bool>("complete"),"invalid map conversion keeps readable flag data with unknown projection");
        p->FlagMapMarkers[0].XFloat=float.NaN;
        Check(!MapFlagRead.ReadAt((nint)p,_=>null).Value<bool>("complete"),"non-finite native flag does not become a location");
        p->FlagMarkerCount=(byte)(p->FlagMapMarkers.Length+1);
        result=MapFlagRead.ReadAt((nint)p,_=>null);
        Check(!result.Value<bool>("complete") && result.Value<int>("count")==0,"over-capacity flag count is refused rather than clamped to a false complete result");
        Check(!MapFlagRead.ReadAt(1,_=>null).Value<bool>("available"),"unreadable agent never becomes an empty array");
    }
    private static void Tethers()
    {
        var c=Alloc<Character>();c->EntityId=123;c->ObjectIndex=7;c->ObjectKind=ObjectKind.Pc;
        Check(CharacterTetherRead.TryRead((nint)c,123,7,1,out var edges,out _) && edges.Length==0,"complete character with no tethers is known empty");
        c->Vfx.Tethers[1].Id=88;c->Vfx.Tethers[1].Progress=201;c->Vfx.Tethers[1].TargetId.Id=0x200000123;
        Check(CharacterTetherRead.TryRead((nint)c,123,7,1,out edges,out _) && edges.Length==1 && edges[0].Slot==1 && edges[0].TargetId==0x200000123 && edges[0].TargetType==2 && edges[0].Progress==201,"sparse tether slot preserves full 64-bit ID/type and raw progress");
        c->Vfx.Tethers[0].Id=89;c->Vfx.Tethers[0].TargetId.Id=0x100000123;
        CharacterTetherRead.TryRead((nint)c,123,7,1,out edges,out _);
        Check(edges.Length==2 && edges[0].TargetId!=edges[1].TargetId && edges[0].TargetObjectId==edges[1].TargetObjectId,"target IDs sharing low 32 bits remain distinct");
        Check(!CharacterTetherRead.TryRead((nint)c,124,7,1,out _,out _),"replaced native entity refused");
        Check(!CharacterTetherRead.TryRead((nint)c,123,8,1,out _,out _),"reused native object slot refused");
        Check(!CharacterTetherRead.TryRead((nint)c,123,7,5,out _,out _),"non-character kind refused before Character copy");
        Check(!CharacterTetherRead.TryRead(1,123,7,1,out _,out _),"unreadable native character refused");
        Check(ReadOnlyArguments.ObjectId(new JValue("0x200000123"))==0x200000123 && ReadOnlyArguments.ObjectId(new JValue("8589934883"))==0x200000123,"full object ID parser accepts exact decimal and hex strings");
        Refused(()=>ReadOnlyArguments.ObjectId(new JValue(123)),"numeric object IDs refused to avoid lossy host numbers");
        Refused(()=>ReadOnlyArguments.ObjectId(new JValue("3758096384")),"invalid object sentinel refused");
    }
    private static void Items()
    {
        var container=Alloc<InventoryContainer>();var item=Alloc<InventoryItem>();
        container->Type=InventoryType.EquippedItems;container->Size=1;container->Items=item;container->IsLoaded=true;
        item->Container=InventoryType.EquippedItems;item->Slot=0;item->ItemId=47184;item->Quantity=1;item->Flags=InventoryItem.ItemFlags.HighQuality;
        item->Materia[4]=7;item->MateriaGrades[4]=11;
        Check(ItemStatSlotRead.TryRead((nint)container,InventoryType.EquippedItems,0,1047184,out var read,out _) && read!.Hq && read.Materia.Length==5 && read.Materia[4]==7 && read.Materia[0]==0 && read.Grades[4]==11,"physical slot snapshot preserves HQ and sparse fifth materia slot");
        Check(!ItemStatSlotRead.TryRead((nint)container,InventoryType.EquippedItems,0,47184,out _,out _),"quality changed from expected item refuses slot read");
        Check(!ItemStatSlotRead.TryRead((nint)container,InventoryType.EquippedItems,1,1047184,out _,out _),"out-of-range physical slot refused");
        item->Quantity=2;
        Check(!ItemStatSlotRead.TryRead((nint)container,InventoryType.EquippedItems,0,1047184,out _,out _),"non-equipment stack refused");item->Quantity=1;
        container->IsLoaded=false;
        Check(!ItemStatSlotRead.TryRead((nint)container,InventoryType.EquippedItems,0,1047184,out _,out _),"unloaded container does not use stale materia");
    }
    private static void InitEmptyMap<TValue>(ref StdMap<uint, TValue> map, out RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node* head)
        where TValue : unmanaged
    {
        head = Alloc<RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node>();
        head->_Left = head;
        head->_Parent = head;
        head->_Right = head;
        head->_Isnil = true;
        map.WithOps.Tree.Head = head;
        map.WithOps.Tree.LongCount = 0;
    }

    private static RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node* AllocMapNode<TValue>(
        RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node* head,
        uint itemId,
        TValue value)
        where TValue : unmanaged
    {
        var node = Alloc<RedBlackTree<StdPair<uint, TValue>, uint, PairKeyExtractor<uint, TValue>>.Node>();
        node->_Left = head;
        node->_Parent = head;
        node->_Right = head;
        node->_Isnil = false;
        node->_Myval = new StdPair<uint, TValue> { Item1 = itemId, Item2 = value };
        return node;
    }

    private static void Currencies()
    {
        var mgr = Alloc<CurrencyManager>();
        InitEmptyMap(ref mgr->SpecialItemBucket, out var specialHead);
        InitEmptyMap(ref mgr->ItemBucket, out var itemHead);
        InitEmptyMap(ref mgr->ContentItemBucket, out var contentHead);

        Check(CurrencyManagerRead.TryRead((nint)mgr, out var empty, out _) && empty.Length == 0,
            "empty currency manager with valid sentinels reads zero entries");

        // Special bucket: 2 nodes (left child + root).
        var specRoot = AllocMapNode(specialHead, 33913, new CurrencyManager.SpecialCurrencyItem { SpecialId = 2, Count = 1234, MaxCount = 4000 });
        var specLeft = AllocMapNode(specialHead, 10307, new CurrencyManager.SpecialCurrencyItem { SpecialId = 5, Count = 0, MaxCount = 4000 });
        specRoot->_Left = specLeft;
        specLeft->_Parent = specRoot;
        specialHead->_Parent = specRoot;
        specialHead->_Left = specLeft;
        specialHead->_Right = specRoot;
        mgr->SpecialItemBucket.WithOps.Tree.LongCount = 2;

        // Item bucket: 3 nodes (root + left + right) including Sacks of Nuts (26533) and itemId 0.
        var itemRoot = AllocMapNode(itemHead, 26533, new CurrencyManager.CurrencyItem { Count = 2500, MaxCount = 4000 });
        var itemLeft = AllocMapNode(itemHead, 0, new CurrencyManager.CurrencyItem { Count = 99, MaxCount = 100 });
        var itemRight = AllocMapNode(itemHead, 26807, new CurrencyManager.CurrencyItem { Count = 1000, MaxCount = 1500 });
        itemRoot->_Left = itemLeft;
        itemRoot->_Right = itemRight;
        itemLeft->_Parent = itemRoot;
        itemRight->_Parent = itemRoot;
        itemHead->_Parent = itemRoot;
        itemHead->_Left = itemLeft;
        itemHead->_Right = itemRight;
        mgr->ItemBucket.WithOps.Tree.LongCount = 3;

        // Content bucket: 2 nodes, one duplicating itemId 26533 to test dedupe across buckets.
        var contentRoot = AllocMapNode(contentHead, 37549, new CurrencyManager.ContentCurrencyItem { Count = 42, MaxCount = 9999 });
        var contentLeft = AllocMapNode(contentHead, 26533, new CurrencyManager.ContentCurrencyItem { Count = 999, MaxCount = 4000 });
        contentRoot->_Left = contentLeft;
        contentLeft->_Parent = contentRoot;
        contentHead->_Parent = contentRoot;
        contentHead->_Left = contentLeft;
        contentHead->_Right = contentRoot;
        mgr->ContentItemBucket.WithOps.Tree.LongCount = 2;

        Check(CurrencyManagerRead.TryRead((nint)mgr, out var entries, out _) && entries.Length == 7,
            "all three currency buckets read in full via guarded traversal");
        Check(entries[0] == new ManagedCurrencyEntry(10307, 0, "special")
            && entries[1] == new ManagedCurrencyEntry(33913, 1234, "special")
            && entries[2] == new ManagedCurrencyEntry(0, 99, "item")
            && entries[3] == new ManagedCurrencyEntry(26533, 2500, "item")
            && entries[4] == new ManagedCurrencyEntry(26807, 1000, "item")
            && entries[5] == new ManagedCurrencyEntry(26533, 999, "content")
            && entries[6] == new ManagedCurrencyEntry(37549, 42, "content"),
            "currency entries preserve in-order traversal, buckets, and zero counts");

        var currencies = new JArray
        {
            new JObject { ["slot"] = 0, ["itemId"] = 33913u, ["name"] = "Existing", ["count"] = 777u },
        };
        var existingIds = new HashSet<uint> { 33913u };
        CurrencyManagerRead.AppendManagedCurrencies(currencies, existingIds, entries, id => $"item-{id}");
        Check(currencies.Count == 5, "append skips zero itemId and deduplicates inventory and later buckets");
        Check(currencies[0]!.Value<int>("slot") == 0 && currencies[0]!.Value<uint>("count") == 777,
            "existing inventory currency slot and count are preserved");
        Check(currencies[1]!.Value<uint>("itemId") == 10307 && currencies[1]!.Value<uint>("count") == 0
            && currencies[1]!["slot"]!.Type == JTokenType.Null && currencies[1]!.Value<string>("bucket") == "special",
            "managed zero balance entry is preserved with null slot and bucket");
        Check(currencies[2]!.Value<uint>("itemId") == 26533 && currencies[2]!.Value<uint>("count") == 2500
            && currencies[2]!.Value<string>("bucket") == "item",
            "first managed bucket entry wins on cross-bucket duplicate itemId");

        // Fault and corruption checks.
        Check(!CurrencyManagerRead.TryRead(0, out var bad, out _) && bad.Length == 0, "null currency manager refused");
        Check(!CurrencyManagerRead.TryRead(1, out bad, out _) && bad.Length == 0, "unreadable currency manager refused");

        var savedHead = mgr->ItemBucket.WithOps.Tree.Head;
        mgr->ItemBucket.WithOps.Tree.Head = null;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "null bucket head refused without partial entries");
        mgr->ItemBucket.WithOps.Tree.Head = savedHead;

        itemHead->_Isnil = false;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "non-nil sentinel head refused");
        itemHead->_Isnil = true;

        mgr->ItemBucket.WithOps.Tree.LongCount = -1;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "negative bucket count refused");
        mgr->ItemBucket.WithOps.Tree.LongCount = CurrencyManagerRead.MaxBucketSize + 1;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "oversized bucket count refused");
        mgr->ItemBucket.WithOps.Tree.LongCount = 2;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "under-reported bucket count refused");
        mgr->ItemBucket.WithOps.Tree.LongCount = 4;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "over-reported bucket count refused");
        mgr->ItemBucket.WithOps.Tree.LongCount = 3;

        // Corrupt a later bucket (content) with a cycle -> entire TryRead fails cleanly.
        var savedRight = contentRoot->_Right;
        contentRoot->_Right = contentRoot;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "self-cycle in later bucket fails whole read cleanly");
        contentRoot->_Right = contentLeft;
        contentLeft->_Right = contentRoot;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "ancestor-cycle in bucket fails whole read cleanly");
        contentLeft->_Right = contentHead;
        contentRoot->_Right = savedRight;

        // Bucket claims empty while root is non-nil.
        mgr->ContentItemBucket.WithOps.Tree.LongCount = 0;
        Check(!CurrencyManagerRead.TryRead((nint)mgr, out bad, out _) && bad.Length == 0, "empty count with non-nil root refused");
    }

    private static void Caps()
    {
        Check(ItemStatMath.Cap(5240,120,100)==629,"crafting head control cap uses rounding rather than flooring");
        Check(ItemStatMath.Cap(69,500,100)==35 && ItemStatMath.Cap(5,500,100)==3,"half stat caps round away from zero");
        Check(ItemStatMath.Cap(1000,100,70)==70,"role modifier participates in meld cap");
        Check(ItemStatMath.Cap(100,100,null)==null && ItemStatMath.Cap(100,0,100)==null,"missing/unsupported cap inputs stay unknown");
        Check(ItemStatMath.Apply(534,120,629)==(95,25,629),"materia contributions split at cap and report overflow");
        Check(ItemStatMath.Apply(700,0,629)==(0,0,700),"innate stats are never clamped to meld cap");
        Check(ItemStatMath.Apply(534,1,null)==(null,null,null),"missing cap cannot claim effective or wasted materia");
    }
    private static void Boundaries()
    {
        var region=VirtualAlloc(0,65536,0x3000,0x04);if(region==0)throw new Exception("VirtualAlloc failed");
        try
        {
            if(!VirtualProtect(region+32768,32768,0x01,out _))throw new Exception("VirtualProtect failed");
            Check(!MapFlagRead.ReadAt(region+32768-sizeof(AgentMap)+1,_=>null).Value<bool>("available"),"partial AgentMap at protected page is unavailable");
            var c=(Character*)(region+32768-sizeof(Character)+1);c->EntityId=123;c->ObjectIndex=7;c->ObjectKind=ObjectKind.Pc;
            Check(!CharacterTetherRead.TryRead((nint)c,123,7,1,out _,out _),"readable GameObject header with incomplete Character is refused");
            var container=Alloc<InventoryContainer>();container->Type=InventoryType.EquippedItems;container->IsLoaded=true;container->Size=1;container->Items=(InventoryItem*)(region+32768-sizeof(InventoryItem)+1);
            Check(!ItemStatSlotRead.TryRead((nint)container,InventoryType.EquippedItems,0,47184,out _,out _),"partial native item at protected page refuses materia read");
            Check(!CurrencyManagerRead.TryRead(region+32768-sizeof(CurrencyManager)+1,out var badCur,out _) && badCur.Length==0,"partial CurrencyManager at protected page is refused");
            var mgr=Alloc<CurrencyManager>();
            InitEmptyMap(ref mgr->SpecialItemBucket,out _);
            InitEmptyMap(ref mgr->ItemBucket,out var itemHead);
            InitEmptyMap(ref mgr->ContentItemBucket,out _);
            mgr->ItemBucket.WithOps.Tree.LongCount=1;
            itemHead->_Parent=(RedBlackTree<StdPair<uint,CurrencyManager.CurrencyItem>,uint,PairKeyExtractor<uint,CurrencyManager.CurrencyItem>>.Node*)(region+32768-sizeof(RedBlackTree<StdPair<uint,CurrencyManager.CurrencyItem>,uint,PairKeyExtractor<uint,CurrencyManager.CurrencyItem>>.Node)+1);
            Check(!CurrencyManagerRead.TryRead((nint)mgr,out badCur,out _) && badCur.Length==0,"partial StdMap node at protected page is refused");
            itemHead->_Parent=(RedBlackTree<StdPair<uint,CurrencyManager.CurrencyItem>,uint,PairKeyExtractor<uint,CurrencyManager.CurrencyItem>>.Node*)(region+32768);
            Check(!CurrencyManagerRead.TryRead((nint)mgr,out badCur,out _) && badCur.Length==0,"StdMap node pointing into protected page is refused");
        }
        finally { VirtualFree(region,0,0x8000); }
    }
    private static void Data()
    {
        var data=RealDataManager.TryCreate(typeof(IDataManager).Assembly,RealDataManager.FindSqpack());
        if (!data.IsReal) { Console.WriteLine("SKIP real game data: "+data.Detail);return; }
        var manager=(IDataManager)data.Instance!;
        var item=manager.GetExcelSheet<Item>().GetRow(47184);
        var bp=manager.GetExcelSheet<BaseParam>();var il=manager.GetExcelSheet<ItemLevel>();var gems=manager.GetExcelSheet<Materia>();
        JObject Read(bool hq,ushort[] materia,byte[] grade,bool live,Func<uint,BaseParam?>? parameters=null,Func<uint,Materia?>? lookup=null) =>
            ItemStatData.Calculate(item,hq,materia,grade,live,parameters ?? (id=>bp.GetRowOrDefault(id)),id=>il.GetRowOrDefault(id),lookup ?? (id=>gems.GetRowOrDefault(id)));
        JObject Stat(JObject r,uint id)=>(JObject)((JArray)r["stats"]!).Single(s=>(uint)s["paramId"]! == id);
        var nq=Read(false,[],[],false);var hq=Read(true,[],[],false);
        Check(nq.Value<bool>("complete") && Stat(nq,71).Value<int>("innateValue")==472 && Stat(hq,71).Value<int>("innateValue")==534,"real item HQ stat is base plus special contribution");
        Check(Stat(hq,21).Value<int>("innateValue")==399 && Stat(hq,24).Value<int>("innateValue")==797,"separate defense fields include HQ bonuses");
        Check(Stat(hq,71).Value<int>("cap")==629 && Stat(hq,11).Value<int>("cap")==12,"real crafting head control and CP caps match independent calculation");
        var gem=gems.First(g=>g.BaseParam.RowId==71 && g.Value.Count>11 && g.Value[11]>0);
        var slots=new ushort[5];var grades=new byte[5];slots[4]=(ushort)gem.RowId;grades[4]=11;
        var live=Read(true,slots,grades,true);
        Check(live.Value<bool>("complete") && live["materia"]![0]!.Value<int>("slot")==4 && live["materia"]![0]!.Value<bool>("overmeld") && Stat(live,71).Value<int>("materiaRaw")==gem.Value[11],"real Materia table resolves sparse overmeld row/grade/value");
        Array.Fill(slots,(ushort)gem.RowId);Array.Fill(grades,(byte)11);live=Read(true,slots,grades,true);
        var raw=gem.Value[11]*5;
        Check(Stat(live,71).Value<int>("effectiveValue")==Math.Min(534+raw,629) && Stat(live,71).Value<int>("materiaWasted")==Math.Max(0,raw-95),"real overmeld contribution respects role/slot stat cap");
        var missing=Read(true,slots,grades,true,_=>null);
        Check(!missing.Value<bool>("complete") && Stat(missing,71)["effectiveValue"]!.Type==JTokenType.Null,"missing BaseParam retains innate values but unknown meld result");
        var invalid=Read(true,slots,grades,true,lookup:_=>null);
        Check(!invalid.Value<bool>("materiaComplete") && Stat(invalid,71)["materiaRaw"]!.Type==JTokenType.Null && Stat(invalid,71)["effectiveValue"]!.Type==JTokenType.Null,"unknown materia never yields a plausible partial total");
        invalid=Read(true,new ushort[1],new byte[1],true);
        Check(!invalid.Value<bool>("complete") && !invalid.Value<bool>("materiaComplete"),"short live materia array is incomplete");
    }
    [DllImport("kernel32.dll")] private static extern nint VirtualAlloc(nint address,nuint size,uint type,uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(nint address,nuint size,uint protection,out uint old);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(nint address,nuint size,uint type);
}
