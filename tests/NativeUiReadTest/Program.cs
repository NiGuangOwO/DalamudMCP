using System.Reflection;
using System.Runtime.InteropServices;
using DalamudMCP;

unsafe class Program
{
    [DllImport("kernel32.dll")] static extern nint VirtualAlloc(nint address,nuint size,uint type,uint protect);
    [DllImport("kernel32.dll")] static extern bool VirtualFree(nint address,nuint size,uint type);
    static int checks;
    static nint inventoryModule;
    static bool inventoryOpen, ignoreInventoryOpen;
    static int inventoryOpenCalls, inventoryCloseCalls, inventoryType;
    static int contextCalls, contextParam, contextEventType, contextButton, contextModifier;
    static nint contextDataNode, contextDataInterface, contextEventNode;
    static int contextButtonOffset, contextModifierOffset, contextNodeOffset, contextInterfaceOffset, eventNodeOffset;
    static nint dropdownList;
    static int dropdownSelectedOffset, dropdownCalls, dropdownLastIndex;
    static bool dropdownDisabled, dropdownIgnore;
    static int dropdownNotifications, dropdownNotifiedIndex, dropdownNotifiedType;
    static nint dropdownControl;
    static int dropdownOpenOffset, dropdownOpenCalls, dropdownOpenParam, dropdownOpenType;
    static bool dropdownOpenTarget;
    static nint dropdownOpenEventNode;
    static int dropdownButtonFlagsOffset;
    static nint listRowList, listRowRenderer;
    static int listRowSelectedOffset, listRowIndexOffset, listRowSelectCalls, listRowEvents, listRowSelectedArgument, listRowEventArgument;
    static bool listRowDisabled, listRowRecycled, listRowIgnore;
    static bool listRowChangeText;
    static nint listRowText;
    static int resetCalls;
    static (int Command, uint EntityId, int Param2, int Param3, int Param4) resetArguments;
    [UnmanagedCallersOnly]
    static byte ExecuteResetCommand(int command, int entityId, int param2, int param3, int param4)
    {
        resetCalls++;
        resetArguments = (command, unchecked((uint)entityId), param2, param3, param4);
        return 0;
    }
    [UnmanagedCallersOnly] static nint ListRowRenderer(nint list,int index) => index==6?listRowRenderer:0;
    [UnmanagedCallersOnly] static byte ListRowDisabled(nint list,int index) => listRowDisabled?(byte)1:(byte)0;
    [UnmanagedCallersOnly] static void ListRowSelect(nint list,int index,byte dispatch) { listRowSelectCalls++;listRowSelectedArgument=index;if(!listRowIgnore)Marshal.WriteInt32(listRowList,listRowSelectedOffset,index);if(listRowRecycled)Marshal.WriteInt32(listRowRenderer,listRowIndexOffset,7);if(listRowChangeText)Marshal.WriteByte(listRowText,88); }
    [UnmanagedCallersOnly] static void ListRowEvent(nint list,int index,byte type) { listRowEvents++;listRowEventArgument=index; }
    [UnmanagedCallersOnly] static void DropdownCheck(nint control, byte value) { var flags=Marshal.ReadInt32(control,dropdownButtonFlagsOffset);Marshal.WriteInt32(control,dropdownButtonFlagsOffset,value!=0?flags|(1<<18):flags&~(1<<18)); }
    [UnmanagedCallersOnly] static byte DropdownDisabled(nint list, int index) => dropdownDisabled ? (byte)1 : (byte)0;
    [UnmanagedCallersOnly] static void DropdownSelect(nint control, int index) { dropdownCalls++; dropdownLastIndex=index; if(!dropdownIgnore)Marshal.WriteInt32(dropdownList,dropdownSelectedOffset,index); }
    [UnmanagedCallersOnly] static void DropdownNotify(nint list, int index, byte type) { dropdownNotifications++;dropdownNotifiedIndex=index;dropdownNotifiedType=type; }
    [UnmanagedCallersOnly] static void DropdownOpenReceive(nint listener, byte type, int parameter, nint evt, nint data) { dropdownOpenCalls++;dropdownOpenParam=parameter;dropdownOpenType=type;dropdownOpenEventNode=Marshal.ReadIntPtr(evt);Marshal.WriteByte(dropdownControl,dropdownOpenOffset,dropdownOpenTarget?(byte)1:(byte)0); }
    [UnmanagedCallersOnly] static void ContextEvent(nint listener, byte type, int parameter, nint evt, nint data)
    {
        contextCalls++;contextParam=parameter;contextEventType=type;
        contextButton=Marshal.ReadByte(data,contextButtonOffset);contextModifier=Marshal.ReadByte(data,contextModifierOffset);
        contextDataNode=Marshal.ReadIntPtr(data,contextNodeOffset);contextDataInterface=Marshal.ReadIntPtr(data,contextInterfaceOffset);
        contextEventNode=Marshal.ReadIntPtr(evt,eventNodeOffset);
    }
    [UnmanagedCallersOnly] static byte InventoryState(nint module) => module == inventoryModule && inventoryOpen ? (byte)1 : (byte)0;
    [UnmanagedCallersOnly] static void InventoryOpen(nint module, byte type) { if(module!=inventoryModule)return;inventoryOpenCalls++;inventoryType=type;if(!ignoreInventoryOpen)inventoryOpen=true; }
    [UnmanagedCallersOnly] static void InventoryClose(nint module) { if(module!=inventoryModule)return;inventoryCloseCalls++;inventoryOpen=false; }
    static void Check(bool ok,string label){if(!ok)throw new Exception(label);checks++;Console.WriteLine("PASS: "+label);}
    static int Offset(Type t,string field)=>t.GetField(field,BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic)!.GetCustomAttribute<FieldOffsetAttribute>()!.Value;
    static int Size(Type t)=>t.GetField("StructSize")?.GetRawConstantValue() is int size ? size : Marshal.SizeOf(t);
    static int Main(string[] cliArgs)
    {
        var sdk=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"XIVLauncherCN","addon","Hooks","dev");
        if(!File.Exists(Path.Combine(sdk,"Dalamud.dll")))sdk=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"XIVLauncher","addon","Hooks","dev");
        AppDomain.CurrentDomain.AssemblyResolve+=(_,e)=>{var path=Path.Combine(sdk,new AssemblyName(e.Name).Name+".dll");return File.Exists(path)?Assembly.LoadFrom(path):null;};
        var repo=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
        var plugin=Assembly.LoadFrom(cliArgs.Length>0?Path.GetFullPath(cliArgs[0]):Path.Combine(repo,"src/DalamudMCP/bin/x64/Debug/DalamudMCP.dll"));
        Console.WriteLine("Build MVID: "+plugin.ManifestModule.ModuleVersionId);
        var fcs=Assembly.LoadFrom(Path.Combine(sdk,"FFXIVClientStructs.dll"));
        Type T(string name)=>fcs.GetType("FFXIVClientStructs.FFXIV.Component.GUI."+name)!;
        var ui=plugin.GetType("DalamudMCP.Tools.UiTools")!;
        var label=ui.GetMethod("NodeLabel",BindingFlags.NonPublic|BindingFlags.Static)!;
        object? Label(nint ptr)=>label.Invoke(null,new[]{Pointer.Box((void*)ptr,label.GetParameters()[0].ParameterType)});
        Check(Label(1)==null,"invalid node pointer returns no label without access violation");
        var allocations=new List<nint>();
        nint Allocate(int size){var p=Marshal.AllocHGlobal(size);new Span<byte>((void*)p,size).Clear();allocations.Add(p);return p;}
        try
        {
            var callbackTools = plugin.GetType("DalamudMCP.Tools.CallbackTools")!;
            var readChecked = callbackTools.GetMethod("ReadCheckedDuties", BindingFlags.NonPublic | BindingFlags.Static)!;
            var dutyAgent = fcs.GetType("FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentContentsFinder")!;
            var selectedVector = dutyAgent.GetField("SelectedContent")!.FieldType;
            var contentId = selectedVector.GetGenericArguments()[0];
            var agent = Allocate(Size(dutyAgent));
            var highlight = agent + Offset(dutyAgent, "SelectedDuty");
            var checkedVector = agent + Offset(dutyAgent, "SelectedContent");
            var checkedEntries = Allocate(Size(contentId) * 6);
            var regularValue = Convert.ToInt32(Enum.Parse(contentId.GetField("ContentType")!.FieldType, "Regular"));
            void SetRegularDuty(nint entry, int id)
            {
                Marshal.WriteInt32(entry, Offset(contentId, "ContentType"), regularValue);
                Marshal.WriteInt32(entry, Offset(contentId, "Id"), id);
            }
            object? CheckedDuties() => readChecked.Invoke(null, new[] { Pointer.Box((void*)agent, readChecked.GetParameters()[0].ParameterType) });
            SetRegularDuty(highlight, 809);
            Check(CheckedDuties()?.ToString() == "[]", "highlighting a duty does not add it to the checked duties");
            SetRegularDuty(checkedEntries, 809);
            Marshal.WriteIntPtr(checkedVector, 0, checkedEntries);
            Marshal.WriteIntPtr(checkedVector, 8, checkedEntries + Size(contentId));
            Marshal.WriteIntPtr(checkedVector, 16, checkedEntries + 6 * Size(contentId));
            using (var parsed = System.Text.Json.JsonDocument.Parse(CheckedDuties()!.ToString()!))
            {
                var entry = parsed.RootElement[0];
                Check(parsed.RootElement.GetArrayLength() == 1 && entry.GetProperty("id").GetInt32() == 809 &&
                    entry.GetProperty("contentType").GetString() == "Regular", "checked duty state reports the actual checked id and content type");
            }
            Marshal.WriteIntPtr(checkedVector, 8, checkedEntries + 6 * Size(contentId));
            Check(CheckedDuties() == null, "oversized native checked duty list is unavailable");

            var dummyTools = plugin.GetType("DalamudMCP.Tools.StrikingDummyTools")!;
            var readEnmity = dummyTools.GetMethod("ReadEnmity", BindingFlags.NonPublic | BindingFlags.Static)!;
            var haterType = fcs.GetType("FFXIVClientStructs.FFXIV.Client.Game.UI.Hater")!;
            var entryType = fcs.GetType("FFXIVClientStructs.FFXIV.Client.Game.UI.HaterInfo")!;
            var haters = Allocate(Size(haterType));
            var countOffset = Offset(haterType, "HaterCount");
            var entityOffset = Offset(haterType, "_haters") + Offset(entryType, "EntityId");
            const uint dummyEntityId = 1073743692;
            bool? Enmity(nint address) => (bool?)readEnmity.Invoke(null, new object[] { address, dummyEntityId });
            Check(Enmity(1) is null, "unreadable enmity list stays unknown");
            Marshal.WriteInt32(haters, entityOffset, (int)dummyEntityId);
            Check(Enmity(haters) is false, "inactive tail entries do not give the dummy enmity");
            Marshal.WriteInt32(haters, countOffset, 2);
            Marshal.WriteInt32(haters, entityOffset + Size(entryType), 456);
            Check(Enmity(haters) is true, "active exact dummy entity is detected alongside other entries");
            Marshal.WriteInt32(haters, entityOffset, 123);
            Check(Enmity(haters) is false, "another enemy does not prevent confirming this dummy's removal");
            Marshal.WriteInt32(haters, countOffset, 32);
            Check(Enmity(haters) is null, "missing entity in a saturated enmity list stays unknown");
            Marshal.WriteInt32(haters, countOffset, 33);
            Check(Enmity(haters) is null, "invalid enmity count cannot exceed the native array");

            var gameMain = fcs.GetType("FFXIVClientStructs.FFXIV.Client.Game.GameMain")!;
            var commandAddress = gameMain.GetNestedType("Addresses")!.GetField("ExecuteCommand")!.GetValue(null)!;
            var addressValue = commandAddress.GetType().GetField("Value")!;
            var originalCommand = addressValue.GetValue(commandAddress);
            var submitReset = dummyTools.GetMethod("SubmitReset", BindingFlags.NonPublic | BindingFlags.Static)!;
            try
            {
                addressValue.SetValue(commandAddress, (nint)1);
                Check(DropRefuses(() => submitReset.Invoke(null, new object[] { dummyEntityId })), "non-executable reset command is refused");
                addressValue.SetValue(commandAddress, (nint)(delegate* unmanaged<int, int, int, int, int, byte>)&ExecuteResetCommand);
                Check(DropRefuses(() => submitReset.Invoke(null, new object[] { 0xE0000000u })) && resetCalls == 0, "invalid entity ID never reaches the reset command");
                const uint fullEntityId = 0xF1234567u;
                var nativeReturn = (bool)submitReset.Invoke(null, new object[] { fullEntityId })!;
                Check(!nativeReturn && resetCalls == 1 && resetArguments == (319, fullEntityId, 0, 0, 0),
                    "native reset makes one call with command 319 and the full entity ID, preserving the raw return");
            }
            finally { addressValue.SetValue(commandAddress, originalCommand); }

            var textType=T("AtkTextNode");var nodeType=T("AtkResNode");
            var node=Allocate(Size(textType));
            var typeField=nodeType.GetField("Type")!;
            Marshal.WriteInt16(node,Offset(nodeType,"Type"),Convert.ToInt16(Enum.Parse(typeField.FieldType,"Text")));
            var utf=textType.GetField("NodeText")!.FieldType;
            var textOffset=Offset(textType,"NodeText")+Offset(utf,"StringPtr");
            Marshal.WriteIntPtr(node,textOffset,1);
            Check(Label(node)==null,"invalid text buffer pointer is refused");
            var text=Marshal.StringToCoTaskMemUTF8("guarded native label");
            try {Marshal.WriteIntPtr(node,textOffset,text);Check((string?)Label(node)=="guarded native label","readable UTF8 label preserved");}
            finally{Marshal.FreeCoTaskMem(text);}
            Marshal.WriteIntPtr(node,textOffset,0);
            Marshal.WriteIntPtr(node,Offset(nodeType,"ChildNode"),1);
            Marshal.WriteIntPtr(node,Offset(nodeType,"NextSiblingNode"),node);
            var json=Assembly.LoadFrom(Path.Combine(sdk,"Newtonsoft.Json.dll"));
            var queryType=plugin.GetType("DalamudMCP.Tools.AddonElementQuery")!;
            var jtype=json.GetType("Newtonsoft.Json.Linq.JObject")!;var parse=jtype.GetMethod("Parse",new[]{typeof(string)})!;
            object Query(string input="{}",int max=100)=>Activator.CreateInstance(queryType,BindingFlags.Instance|BindingFlags.NonPublic,null,new object?[]{parse.Invoke(null,new[]{input}),max},null)!;
            object Elements(object query)=>queryType.GetProperty("Elements",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(query)!;
            int Count(object query)=>(int)Elements(query).GetType().GetProperty("Count")!.GetValue(Elements(query))!;
            var query=Query();
            var textQuery=Query("{\"detail\":\"compact\",\"textOnly\":true}",10);
            var addNode=queryType.GetMethod("Add",BindingFlags.Instance|BindingFlags.NonPublic)!;
            var textParse=parse;
            void AddTextElement(string input,uint[] path)=>addNode.Invoke(textQuery,new[]{(object)textParse.Invoke(null,new[]{input})!,path});
            AddTextElement("{\"nodeId\":13,\"label\":\"same text\",\"componentType\":\"Button\",\"visible\":true,\"enabled\":true,\"clickable\":true}",Array.Empty<uint>());
            AddTextElement("{\"nodeId\":6,\"label\":\"same text\",\"componentType\":null,\"visible\":true,\"enabled\":true,\"clickable\":false}",new uint[]{13});
            AddTextElement("{\"nodeId\":20,\"label\":\"abcdefgh\",\"componentType\":null,\"visible\":false,\"enabled\":true,\"clickable\":false}",Array.Empty<uint>());
            var readNodeTexts=ui.GetMethod("ReadNodeTexts",BindingFlags.NonPublic|BindingFlags.Static)!;
            object?[] textArgs={textQuery,null,5,null,null};
            var textRows=readNodeTexts.Invoke(null,textArgs)!;
            var textRowsType=textRows.GetType();
            int RowCount()=>(int)textRowsType.GetProperty("Count")!.GetValue(textRows)!;
            object RowAt(int index)=>textRowsType.GetProperty("Item",new[]{typeof(int)})!.GetValue(textRows,new object[]{index})!;
            object? RowField(object row,string name)=>row.GetType().GetProperty("Item",new[]{typeof(string)})!.GetValue(row,new object[]{name});
            bool RowBool(object row,string name)=>bool.Parse(RowField(row,name)?.ToString()??"false");

            Check(RowCount()==2&&(int)textArgs[3]! == 1&&(bool)textArgs[4]!,"text reader suppresses a same-text component descendant and reports duplicate suppression");
            var clippedRow=RowAt(1);
            Check(RowField(clippedRow,"text")?.ToString()=="abcde"&&RowBool(clippedRow,"textTruncated")&&!RowBool(clippedRow,"visible"),"text reader clips long text explicitly and preserves hidden visibility when requested");
            var controlQuery=Query("{\"detail\":\"compact\",\"textOnly\":true}",10);
            addNode.Invoke(controlQuery,new[]{(object)parse.Invoke(null,new[]{"{\"nodeId\":30,\"label\":\"line1\\rline2\",\"componentType\":null,\"visible\":true,\"enabled\":true,\"clickable\":false}"})!,Array.Empty<uint>()});
            object?[] controlArgs={controlQuery,null,100,null,null};
            var controlRows=readNodeTexts.Invoke(null,controlArgs)!;
            var controlRow=controlRows.GetType().GetProperty("Item",new[]{typeof(int)})!.GetValue(controlRows,new object[]{0})!;
            Check(RowField(controlRow,"text")?.ToString()=="line1\\u000Dline2","text reader escapes node control characters consistently with AtkValue text");
            var walk=ui.GetMethod("WalkNode",BindingFlags.NonPublic|BindingFlags.Static)!;
            object?[] args={Pointer.Box((void*)node,walk.GetParameters()[0].ParameterType),Pointer.Box(null,walk.GetParameters()[1].ParameterType),0,12,true,query,Array.Empty<uint>(),true};
            walk.Invoke(null,args);
            Check(Count(query)==1,"walker ignores invalid child and cyclic sibling links");
            var listType=T("AtkComponentList");var compNodeType=T("AtkComponentNode");var compType=T("AtkComponentBase");
            var compNode=Allocate(Size(compNodeType));var list=Allocate(Size(listType));var info=Allocate(Size(T("AtkUldComponentInfo")));
            Marshal.WriteInt16(compNode,Offset(nodeType,"Type"),1000);Marshal.WriteIntPtr(compNode,Offset(compNodeType,"Component"),list);
            var uld=compType.GetField("UldManager")!.FieldType;var uldOffset=Offset(compType,"UldManager");
            var baseType=uld.GetField("BaseType")!.FieldType;
            Marshal.WriteByte(list,uldOffset+Offset(uld,"BaseType"),Convert.ToByte(Enum.Parse(baseType,"Component")));
            Marshal.WriteIntPtr(list,uldOffset+Offset(uld,"Objects"),info);
            Marshal.WriteIntPtr(list,uldOffset+Offset(uld,"ComponentData"),1);
            var componentInfo=T("AtkUldComponentInfo");var kind=componentInfo.GetField("ComponentType")!.FieldType;
            Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"List")));
            var kindMethod=ui.GetMethod("ComponentKindOf",BindingFlags.NonPublic|BindingFlags.Static)!;
            var actualKind=kindMethod.Invoke(null,new[]{Pointer.Box((void*)compNode,kindMethod.GetParameters()[0].ParameterType)});
            Check(actualKind?.ToString()=="List","synthetic component actually reaches the list-label branch");
            Marshal.WriteInt32(list,Offset(listType,"ListLength"),8);Marshal.WriteIntPtr(list,Offset(listType,"ItemLabels"),1);
            Check(Label(compNode)==null,"invalid list-label array is refused without dereferencing it");
            var labels=Allocate(8*8);Marshal.WriteIntPtr(labels,1);Marshal.WriteIntPtr(list,Offset(listType,"ItemLabels"),labels);
            Check(Label(compNode)==null,"readable label array containing an invalid string pointer is refused");
            var valid=Marshal.StringToCoTaskMemUTF8("list label");
            try{Marshal.WriteIntPtr(labels,valid);Check(((string?)Label(compNode))?.Contains("list label")==true,"valid list label is read through the same branch");}finally{Marshal.FreeCoTaskMem(valid);}
            Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"Button")));
            Marshal.WriteIntPtr(list,Offset(T("AtkComponentButton"),"ButtonTextNode"),unchecked((nint)0x7FFF00000003L));
            Check(Label(compNode)==null,"button with noncanonical text-node pointer cannot fault before string validation");
            // Reproduce the live SelectString layout: the list is in the ULD array,
            // while the legacy child/sibling path does not expose it.
            Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"List")));
            var flagType=nodeType.GetField("NodeFlags")!.FieldType;
            Marshal.WriteInt32(compNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
            Marshal.WriteIntPtr(list,Offset(compType,"OwnerNode"),compNode);
            Marshal.WriteInt32(list,Offset(listType,"ListLength"),2);
            var unitType=T("AtkUnitBase"); var selectType=fcs.GetType("FFXIVClientStructs.FFXIV.Client.UI.AddonSelectString")!;
            var unit=Allocate(Size(selectType));var nodeArray=Allocate(8);
            Marshal.WriteIntPtr(nodeArray,compNode);
            var unitUld=Offset(unitType,"UldManager");
            Marshal.WriteIntPtr(unit,unitUld+Offset(uld,"NodeList"),nodeArray);
            Marshal.WriteInt16(unit,unitUld+Offset(uld,"NodeListCount"),1);
            Marshal.WriteIntPtr(unit,Offset(unitType,"RootNode"),1);
            var findList=ui.GetMethod("FindListByIndex",BindingFlags.NonPublic|BindingFlags.Static)!;
            nint FindList(int index)=>(nint)Pointer.Unbox(findList.Invoke(null,new object?[]{Pointer.Box((void*)unit,findList.GetParameters()[0].ParameterType),index})!);
            Check(FindList(0)==list,"list discovery uses ULD array without dereferencing invalid root");
            Check(FindList(-1)==0&&FindList(2)==0,"negative and out-of-range list indices refused");
            Marshal.WriteIntPtr(unit,unitUld+Offset(uld,"NodeList"),1);
            Check(FindList(0)==0,"unreadable ULD node array refused");
            Marshal.WriteIntPtr(unit,unitUld+Offset(uld,"NodeList"),nodeArray);
            var popupType=selectType.GetField("PopupMenu")!.FieldType;var popupOffset=Offset(selectType,"PopupMenu");
            Marshal.WriteIntPtr(unit,popupOffset+Offset(popupType,"Owner"),unit);
            Marshal.WriteIntPtr(unit,popupOffset+Offset(popupType,"List"),list);
            Marshal.WriteInt32(unit,popupOffset+Offset(popupType,"EntryCount"),2);
            var entryNames=Allocate(16);Marshal.WriteIntPtr(unit,popupOffset+Offset(popupType,"EntryNames"),entryNames);
            var label0=Marshal.StringToCoTaskMemUTF8("Aethernet");var label1=Marshal.StringToCoTaskMemUTF8("Cancel");
            try
            {
                Marshal.WriteIntPtr(entryNames,label0);Marshal.WriteIntPtr(entryNames,8,label1);
                var readMenu=ui.GetMethod("ReadSelectStringEntries",BindingFlags.NonPublic|BindingFlags.Static)!;
                object? ReadMenu()=>readMenu.Invoke(null,new object?[]{Pointer.Box((void*)unit,readMenu.GetParameters()[0].ParameterType),(nint)0});
                var entries=(System.Collections.IList)ReadMenu()!;
                var first=(System.Runtime.CompilerServices.ITuple)entries[0]!;
                Check(entries.Count==2&&(int)first[0]! == 0&&(string)first[1]! == "Aethernet","popup menu uses ordinal zero and excludes title/value indices");
                bool Refused(){try{ReadMenu();return false;}catch(TargetInvocationException e){return e.InnerException?.GetType().Name=="ToolException";}}
                Marshal.WriteInt32(compNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible")));
                Check(Refused(),"disabled popup list refused");
                Marshal.WriteInt32(compNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
                Marshal.WriteInt32(unit,popupOffset+Offset(popupType,"EntryCount"),257);
                Check(Refused(),"oversized popup entry count refused");
                Marshal.WriteInt32(unit,popupOffset+Offset(popupType,"EntryCount"),2);
                Marshal.WriteIntPtr(entryNames,1);
                Check(Refused(),"unreadable popup label refused before native selection");
                Marshal.WriteIntPtr(entryNames,label0);Marshal.WriteIntPtr(unit,popupOffset+Offset(popupType,"Owner"),1);
                Check(Refused(),"popup belonging to a different addon refused");
                var iconType=fcs.GetType("FFXIVClientStructs.FFXIV.Client.UI.AddonSelectIconString")!;
                var iconUnit=Allocate(Size(iconType));var iconPopupOffset=Offset(iconType,"PopupMenu");
                var iconDerive=iconType.GetField("PopupMenu")!.FieldType;
                var iconPopup=iconDerive.GetField("PopupMenu")!.FieldType;
                Marshal.WriteIntPtr(iconUnit,iconPopupOffset+Offset(iconDerive,"Owner"),iconUnit);
                Marshal.WriteIntPtr(iconUnit,iconPopupOffset+Offset(iconDerive,"List"),list);
                Marshal.WriteInt32(iconUnit,iconPopupOffset+Offset(iconDerive,"EntryCount"),2);
                Marshal.WriteIntPtr(iconUnit,iconPopupOffset+Offset(iconDerive,"EntryNames"),entryNames);
                var readIcon=ui.GetMethod("ReadSelectIconStringEntries",BindingFlags.NonPublic|BindingFlags.Static)!;
                object?[] iconArgs={Pointer.Box((void*)iconUnit,readIcon.GetParameters()[0].ParameterType),(nint)0,(nint)0};
                var iconEntries=(System.Collections.IList)readIcon.Invoke(null,iconArgs)!;
                var iconListener=iconUnit+iconPopupOffset+Offset(iconDerive,"PopupMenu")+Offset(iconPopup,"AtkEventListener");
                Check(iconEntries.Count==2&&(nint)iconArgs[1]! == list&&(nint)iconArgs[2]! == iconListener&&iconListener!=iconUnit,
                    "icon popup uses the SDK's embedded listener and native entry ordinals");
                var iconEventType=T("AtkEvent");var iconEvent=Allocate(Size(iconEventType));
                var eventStateType=iconEventType.GetField("State")!.FieldType;
                var eventKindType=eventStateType.GetField("EventType")!.FieldType;
                Marshal.WriteByte(iconEvent,Offset(iconEventType,"State")+Offset(eventStateType,"EventType"),Convert.ToByte(Enum.Parse(eventKindType,"ListItemClick")));
                Marshal.WriteIntPtr(iconEvent,Offset(iconEventType,"Listener"),iconListener);
                Marshal.WriteIntPtr(compNode,Offset(nodeType,"AtkEventManager")+Offset(T("AtkEventManager"),"Event"),iconEvent);
                var iconVtableType=T("AtkEventListener").GetNestedType("AtkEventListenerVirtualTable")!;
                var iconVtable=Allocate(Size(iconVtableType));
                Marshal.WriteIntPtr(iconListener,Offset(T("AtkEventListener"),"VirtualTable"),iconVtable);
                Marshal.WriteIntPtr(iconVtable,Offset(iconVtableType,"ReceiveEvent"),(nint)(delegate* unmanaged<nint,byte,int,nint,nint,void>)&ContextEvent);
                var validatePopup=plugin.GetType("DalamudMCP.Tools.ListRowTools")!.GetMethod("ValidateEvent",BindingFlags.NonPublic|BindingFlags.Static)!;
                validatePopup.Invoke(null,new object[]{iconListener,compNode});
                Check(true,"one ListItemClick to the embedded icon popup receiver is accepted");
                Marshal.WriteIntPtr(iconEvent,Offset(iconEventType,"Listener"),iconUnit);
                try{validatePopup.Invoke(null,new object[]{iconListener,compNode});throw new Exception("foreign icon popup listener accepted");}
                catch(TargetInvocationException e){Check(e.InnerException?.Message.Contains("foreign or ambiguous")==true,"replacing the icon receiver with the addon address is refused");}
                Marshal.WriteIntPtr(compNode,Offset(nodeType,"AtkEventManager")+Offset(T("AtkEventManager"),"Event"),0);
            }
            finally{Marshal.FreeCoTaskMem(label0);Marshal.FreeCoTaskMem(label1);}
            var numberApi=plugin.GetType("DalamudMCP.Tools.NumericInputTools")!;
            var dropdownApi=plugin.GetType("DalamudMCP.Tools.DropdownTools")!;
            var dropdownRead=dropdownApi.GetMethod("ReadAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var dropdownSelect=dropdownApi.GetMethod("SelectAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var dropdownOpen=dropdownApi.GetMethod("OpenAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var dropdownType=T("AtkComponentDropDownList");var dropNode=Allocate(Size(compNodeType));var dropControl=Allocate(Size(dropdownType));var dropInfo=Allocate(Size(componentInfo));
            var dropListNode=Allocate(Size(compNodeType));var dropList=Allocate(Size(listType));var dropListInfo=Allocate(Size(componentInfo));
            void Component(nint n,nint c,nint ci,string k){Marshal.WriteInt16(n,Offset(nodeType,"Type"),1000);Marshal.WriteInt32(n,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));Marshal.WriteIntPtr(n,Offset(compNodeType,"Component"),c);Marshal.WriteIntPtr(c,Offset(compType,"OwnerNode"),n);Marshal.WriteByte(c,uldOffset+Offset(uld,"BaseType"),Convert.ToByte(Enum.Parse(baseType,"Component")));Marshal.WriteIntPtr(c,uldOffset+Offset(uld,"Objects"),ci);Marshal.WriteByte(ci,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,k)));}
            Component(dropNode,dropControl,dropInfo,"DropDownList");Component(dropListNode,dropList,dropListInfo,"List");
            Marshal.WriteInt32(dropListNode,Offset(nodeType,"NodeId"),3);Marshal.WriteIntPtr(dropListNode,Offset(nodeType,"ParentNode"),dropNode);
            Marshal.WriteIntPtr(dropControl,Offset(dropdownType,"List"),dropList);
            var dropNodes=Allocate(8);Marshal.WriteIntPtr(dropNodes,dropListNode);Marshal.WriteIntPtr(dropControl,uldOffset+Offset(uld,"NodeList"),dropNodes);Marshal.WriteInt16(dropControl,uldOffset+Offset(uld,"NodeListCount"),1);
            Marshal.WriteInt32(dropList,Offset(listType,"ListLength"),2);Marshal.WriteInt32(dropList,Offset(listType,"SelectedItemIndex"),0);
            var dropLabels=Allocate(16);var dropLabel0=Allocate(512);var dropLabel1=Allocate(512);Marshal.Copy(System.Text.Encoding.UTF8.GetBytes("lower"),0,dropLabel0,5);Marshal.Copy(System.Text.Encoding.UTF8.GetBytes("upper"),0,dropLabel1,5);
            Marshal.WriteIntPtr(dropLabels,dropLabel0);Marshal.WriteIntPtr(dropLabels,8,dropLabel1);Marshal.WriteIntPtr(dropList,Offset(listType,"ItemLabels"),dropLabels);
            var dropTableType=listType.GetNestedType("AtkComponentListVirtualTable")!;var dropTable=Allocate(Size(dropTableType));Marshal.WriteIntPtr(dropList,0,dropTable);
            Marshal.WriteIntPtr(dropTable,Offset(dropTableType,"GetItemDisabledState"),(nint)(delegate* unmanaged<nint,int,byte>)&DropdownDisabled);
            dropdownList=dropList;dropdownSelectedOffset=Offset(listType,"SelectedItemIndex");
            var dropdownAddress=dropdownType.GetNestedType("Addresses")!.GetField("SelectItem")!.GetValue(null)!;var dropdownAddressValue=dropdownAddress.GetType().GetField("Value")!;var originalDropdownAddress=dropdownAddressValue.GetValue(dropdownAddress);
            var dropDispatchAddress=listType.GetNestedType("Addresses")!.GetField("DispatchItemEvent")!.GetValue(null)!;var dropDispatchValue=dropDispatchAddress.GetType().GetField("Value")!;var originalDropDispatch=dropDispatchValue.GetValue(dropDispatchAddress);
            var dropEventType=T("AtkEvent");var dropEvent=Allocate(Size(dropEventType));var dropEventManager=nodeType.GetField("AtkEventManager")!.FieldType;
            var dropEventOffset=Offset(nodeType,"AtkEventManager")+Offset(dropEventManager,"Event");
            var dropEventKind=Convert.ToByte(Enum.Parse(dropEventType.GetField("State")!.FieldType.GetField("EventType")!.FieldType,"ListItemClick"));
            Marshal.WriteByte(dropEvent,Offset(dropEventType,"State")+Offset(dropEventType.GetField("State")!.FieldType,"EventType"),dropEventKind);Marshal.WriteIntPtr(dropEvent,Offset(dropEventType,"Listener"),dropControl);Marshal.WriteIntPtr(dropListNode,dropEventOffset,dropEvent);
            var dropReceiverTableType=T("AtkEventListener").GetNestedType("AtkEventListenerVirtualTable")!;var dropReceiverTable=Allocate(Size(dropReceiverTableType));Marshal.WriteIntPtr(dropReceiverTable,Offset(dropReceiverTableType,"ReceiveEvent"),(nint)(delegate* unmanaged<nint,byte,int,nint,nint,void>)&ContextEvent);Marshal.WriteIntPtr(dropControl,0,dropReceiverTable);
            var dropCheckNode=Allocate(Size(compNodeType));var dropCheck=Allocate(Size(T("AtkComponentCheckBox")));var dropCheckInfo=Allocate(Size(componentInfo));Component(dropCheckNode,dropCheck,dropCheckInfo,"CheckBox");Marshal.WriteInt32(dropCheckNode,Offset(nodeType,"NodeId"),2);Marshal.WriteIntPtr(dropCheckNode,Offset(nodeType,"ParentNode"),dropNode);Marshal.WriteIntPtr(dropControl,Offset(dropdownType,"Checkbox"),dropCheck);
            var dropAllNodes=Allocate(16);Marshal.WriteIntPtr(dropAllNodes,dropListNode);Marshal.WriteIntPtr(dropAllNodes,8,dropCheckNode);Marshal.WriteIntPtr(dropControl,uldOffset+Offset(uld,"NodeList"),dropAllNodes);Marshal.WriteInt16(dropControl,uldOffset+Offset(uld,"NodeListCount"),2);
            var dropCheckEvent=Allocate(Size(dropEventType));var dropCheckEventKind=Convert.ToByte(Enum.Parse(dropEventType.GetField("State")!.FieldType.GetField("EventType")!.FieldType,"ButtonClick"));Marshal.WriteByte(dropCheckEvent,Offset(dropEventType,"State")+Offset(dropEventType.GetField("State")!.FieldType,"EventType"),dropCheckEventKind);Marshal.WriteIntPtr(dropCheckEvent,Offset(dropEventType,"Listener"),dropControl);Marshal.WriteIntPtr(dropCheckNode,dropEventOffset,dropCheckEvent);
            dropdownControl=dropControl;dropdownOpenOffset=Offset(dropdownType,"IsOpen");Marshal.WriteIntPtr(dropReceiverTable,Offset(dropReceiverTableType,"ReceiveEvent"),(nint)(delegate* unmanaged<nint,byte,int,nint,nint,void>)&DropdownOpenReceive);
            var dropdownButtonAddress=T("AtkComponentButton").GetNestedType("Addresses")!.GetField("SetChecked")!.GetValue(null)!;var dropdownButtonValue=dropdownButtonAddress.GetType().GetField("Value")!;var originalDropdownButton=dropdownButtonValue.GetValue(dropdownButtonAddress);dropdownButtonFlagsOffset=Offset(T("AtkComponentButton"),"Flags");
            System.Text.Json.JsonElement DropRead(nint p,int offset=0,int limit=40)=>System.Text.Json.JsonDocument.Parse(dropdownRead.Invoke(null,new object[]{p,offset,limit})!.ToString()!).RootElement.Clone();
            System.Text.Json.JsonElement DropSelect(int index,string text,int? expected=null,bool dry=false)=>System.Text.Json.JsonDocument.Parse(dropdownSelect.Invoke(null,new object?[]{dropNode,index,text,expected,dry})!.ToString()!).RootElement.Clone();
            System.Text.Json.JsonElement DropOpen(bool desired,bool? expected=null,bool dry=false){dropdownOpenTarget=desired;return System.Text.Json.JsonDocument.Parse(dropdownOpen.Invoke(null,new object?[]{dropNode,desired,expected,dry})!.ToString()!).RootElement.Clone();}
            bool DropRefuses(Action action){try{action();return false;}catch(TargetInvocationException e){return e.InnerException?.GetType().Name=="ToolException";}}
            try{
                dropdownAddressValue.SetValue(dropdownAddress,(nint)(delegate* unmanaged<nint,int,void>)&DropdownSelect);
                dropDispatchValue.SetValue(dropDispatchAddress,(nint)(delegate* unmanaged<nint,int,byte,void>)&DropdownNotify);
                dropdownButtonValue.SetValue(dropdownButtonAddress,(nint)(delegate* unmanaged<nint,byte,void>)&DropdownCheck);
                var ds=DropRead(dropNode,0,1);Check(ds.GetProperty("optionCount").GetInt32()==2&&ds.GetProperty("nextOffset").GetInt32()==1&&ds.GetProperty("selectedLabel").GetString()=="lower"&&!ds.GetProperty("isOpen").GetBoolean(),"closed native dropdown exposes indexed options without input");
                Check(DropRead(dropNode,1,1).GetProperty("options")[0].GetProperty("label").GetString()=="upper","dropdown page keeps absolute option index");
                Check(DropRefuses(()=>DropSelect(1,"upper",0)),"closed dropdown cannot silently change selected text without a real open list");
                Check(!DropOpen(true,false,true).GetProperty("dispatched").GetBoolean()&&dropdownOpenCalls==0,"dropdown open dry run sends no checkbox event");
                var os=DropOpen(true,false);Check(os.GetProperty("exactMatch").GetBoolean()&&dropdownOpenCalls==1&&dropdownOpenParam==0&&dropdownOpenType==dropCheckEventKind&&dropdownOpenEventNode==dropCheckNode,"dropdown opens through one owned checkbox notification with native parameter zero");
                DropOpen(true,true);Check(dropdownOpenCalls==1,"opening an open dropdown sends no duplicate notification");
                Check(DropRefuses(()=>DropOpen(false,false)),"stale dropdown expectedOpen is refused");
                Marshal.WriteInt32(dropCheckNode,Offset(nodeType,"NodeFlags"),0);Check(DropRefuses(()=>DropOpen(false,true)),"hidden disabled dropdown checkbox refuses input");Marshal.WriteInt32(dropCheckNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
                dropdownButtonValue.SetValue(dropdownButtonAddress,(nint)1);Check(DropRefuses(()=>DropOpen(false,true)),"non-executable dropdown checkbox setter refused before notification");dropdownButtonValue.SetValue(dropdownButtonAddress,(nint)(delegate* unmanaged<nint,byte,void>)&DropdownCheck);
                Marshal.WriteIntPtr(dropCheckEvent,Offset(dropEventType,"Listener"),1);Check(DropRefuses(()=>DropOpen(false,true)),"foreign dropdown checkbox listener refused");Marshal.WriteIntPtr(dropCheckEvent,Offset(dropEventType,"Listener"),dropControl);
                Marshal.WriteIntPtr(dropCheckEvent,Offset(dropEventType,"NextEvent"),dropCheckEvent);Check(DropRefuses(()=>DropOpen(false,true)),"cyclic dropdown checkbox event chain refused");Marshal.WriteIntPtr(dropCheckEvent,Offset(dropEventType,"NextEvent"),0);
                Marshal.WriteIntPtr(dropCheckNode,Offset(nodeType,"ParentNode"),1);Check(DropRefuses(()=>DropOpen(false,true)),"foreign dropdown checkbox ownership refused");Marshal.WriteIntPtr(dropCheckNode,Offset(nodeType,"ParentNode"),dropNode);
                Check(DropOpen(false,true).GetProperty("exactMatch").GetBoolean()&&dropdownOpenCalls==2,"dropdown closes through its same typed checkbox path");DropOpen(true,false);
                Check(DropRefuses(()=>DropRead(1)),"invalid dropdown node refused before reading component");
                Check(!DropSelect(1,"upper",0,true).GetProperty("dispatched").GetBoolean()&&dropdownCalls==0,"dropdown dry run checks target and disabled accessor without selecting");
                ds=DropSelect(1,"upper",0);Check(ds.GetProperty("exactMatch").GetBoolean()&&dropdownCalls==1&&dropdownLastIndex==1,"dropdown selection uses actual SDK member pointer and verifies native selected index");
                Check(ds.GetProperty("notificationDispatched").GetBoolean()&&dropdownNotifications==1&&dropdownNotifiedIndex==1&&dropdownNotifiedType==dropEventKind,"dropdown emits one typed SDK list event for its uniquely registered owner");
                DropSelect(1,"upper",1);Check(dropdownCalls==1&&dropdownNotifications==1,"identical dropdown selection is idempotent");
                Check(DropRefuses(()=>DropSelect(0,"wrong",1)),"stale dropdown option label refused");
                Check(DropRefuses(()=>DropSelect(0,"lower",0)),"stale dropdown selected index refused");
                Check(DropRefuses(()=>DropSelect(2,"upper",1)),"out-of-range dropdown option refused");
                Marshal.WriteInt32(dropListNode,Offset(nodeType,"NodeFlags"),0);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"open flag alone cannot authorize input to a hidden disabled dropdown list");Marshal.WriteInt32(dropListNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
                dropdownDisabled=true;Check(DropRefuses(()=>DropSelect(0,"lower",1)),"disabled native dropdown item refused");dropdownDisabled=false;
                Marshal.WriteByte(dropControl,Offset(dropdownType,"OpenStateChangePending"),1);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"dropdown transition pending refuses another native selection");Marshal.WriteByte(dropControl,Offset(dropdownType,"OpenStateChangePending"),0);
                dropdownIgnore=true;ds=DropSelect(0,"lower",1);Check(ds.GetProperty("dispatched").GetBoolean()&&!ds.GetProperty("exactMatch").GetBoolean()&&!ds.GetProperty("notificationDispatched").GetBoolean()&&dropdownNotifications==1,"native dropdown dispatch without a state transition is not successful selection or notified");dropdownIgnore=false;
                dropdownAddressValue.SetValue(dropdownAddress,(nint)1);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"non-executable SDK dropdown selector refused");dropdownAddressValue.SetValue(dropdownAddress,(nint)(delegate* unmanaged<nint,int,void>)&DropdownSelect);
                dropDispatchValue.SetValue(dropDispatchAddress,(nint)1);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"unresolved dropdown notification refuses selection before mutation");dropDispatchValue.SetValue(dropDispatchAddress,(nint)(delegate* unmanaged<nint,int,byte,void>)&DropdownNotify);
                Marshal.WriteIntPtr(dropEvent,Offset(dropEventType,"Listener"),1);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"foreign dropdown list listener refused");Marshal.WriteIntPtr(dropEvent,Offset(dropEventType,"Listener"),dropControl);
                Marshal.WriteIntPtr(dropListNode,dropEventOffset,0);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"missing dropdown list notification refused");Marshal.WriteIntPtr(dropListNode,dropEventOffset,dropEvent);
                Marshal.WriteIntPtr(dropEvent,Offset(dropEventType,"NextEvent"),dropEvent);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"cyclic dropdown list event chain refused");Marshal.WriteIntPtr(dropEvent,Offset(dropEventType,"NextEvent"),0);
                Marshal.WriteIntPtr(dropReceiverTable,Offset(dropReceiverTableType,"ReceiveEvent"),1);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"non-executable dropdown listener refused");Marshal.WriteIntPtr(dropReceiverTable,Offset(dropReceiverTableType,"ReceiveEvent"),(nint)(delegate* unmanaged<nint,byte,int,nint,nint,void>)&ContextEvent);
                Marshal.WriteIntPtr(dropTable,Offset(dropTableType,"GetItemDisabledState"),1);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"non-executable list disabled accessor refused");Marshal.WriteIntPtr(dropTable,Offset(dropTableType,"GetItemDisabledState"),(nint)(delegate* unmanaged<nint,int,byte>)&DropdownDisabled);
                Marshal.WriteIntPtr(dropLabels,8,1);ds=DropRead(dropNode);Check(ds.GetProperty("scanIncomplete").GetBoolean()&&ds.GetProperty("selectedLabel").ValueKind==System.Text.Json.JsonValueKind.Null,"unreadable dropdown labels remain unknown with incomplete scan");Check(DropRefuses(()=>DropSelect(1,"upper",1)),"unreadable target label cannot match a selection guard");Marshal.WriteIntPtr(dropLabels,8,dropLabel1);
                Marshal.WriteIntPtr(dropListNode,Offset(nodeType,"ParentNode"),1);Check(DropRefuses(()=>DropRead(dropNode)),"dropdown cannot bind a foreign list owner");Marshal.WriteIntPtr(dropListNode,Offset(nodeType,"ParentNode"),dropNode);
                Marshal.WriteIntPtr(dropListNode,Offset(compNodeType,"Component"),1);Check(DropRefuses(()=>DropRead(dropNode)),"dropdown inner list component pointer mismatch refused");Marshal.WriteIntPtr(dropListNode,Offset(compNodeType,"Component"),dropList);
                Marshal.WriteInt32(dropList,Offset(listType,"ListLength"),1025);Check(DropRefuses(()=>DropRead(dropNode)),"dropdown list count bounded before option access");Marshal.WriteInt32(dropList,Offset(listType,"ListLength"),2);
                Marshal.WriteInt32(dropList,Offset(listType,"SelectedItemIndex"),2);Check(DropRefuses(()=>DropRead(dropNode)),"invalid dropdown selected index refused");Marshal.WriteInt32(dropList,Offset(listType,"SelectedItemIndex"),1);
                Marshal.WriteInt32(dropNode,Offset(nodeType,"NodeFlags"),0);Check(DropRefuses(()=>DropSelect(0,"lower",1)),"hidden disabled dropdown refused before native selection");
                Check(dropdownCalls==2,"all rejected dropdown paths invoke no native selector");
            }finally{dropdownAddressValue.SetValue(dropdownAddress,originalDropdownAddress);dropDispatchValue.SetValue(dropDispatchAddress,originalDropDispatch);dropdownButtonValue.SetValue(dropdownButtonAddress,originalDropdownButton);}
            var mapApi=plugin.GetType("DalamudMCP.Tools.MapTools")!;
            var pruneRoots=new List<nint>();
            for(var hidden=0;hidden<210;hidden++){
                var hiddenNode=Allocate(Size(compNodeType));var hiddenControl=Allocate(Size(listType));var hiddenInfo=Allocate(Size(componentInfo));Component(hiddenNode,hiddenControl,hiddenInfo,"List");Marshal.WriteInt32(hiddenNode,Offset(nodeType,"NodeFlags"),0);
                var hiddenChildren=Allocate(20*8);Marshal.WriteIntPtr(hiddenControl,uldOffset+Offset(uld,"NodeList"),hiddenChildren);Marshal.WriteInt16(hiddenControl,uldOffset+Offset(uld,"NodeListCount"),20);
                for(var childIndex=0;childIndex<20;childIndex++){var hiddenChild=Allocate(Size(nodeType));Marshal.WriteInt32(hiddenChild,Offset(nodeType,"NodeId"),childIndex+1);Marshal.WriteInt32(hiddenChild,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible")));Marshal.WriteIntPtr(hiddenChildren,childIndex*8,hiddenChild);}
                pruneRoots.Add(hiddenNode);
            }
            var visibleQuery=Query("{\"visibleOnly\":true}",500);var fullHiddenQuery=Query("{}",500);
            foreach(var hiddenRoot in pruneRoots){foreach(var q in new[]{visibleQuery,fullHiddenQuery}){object?[] wa={Pointer.Box((void*)hiddenRoot,walk.GetParameters()[0].ParameterType),Pointer.Box(null,walk.GetParameters()[1].ParameterType),0,12,false,q,Array.Empty<uint>(),true};walk.Invoke(null,wa);}}
            var visibleVisited=queryType.GetProperty("Visited",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(visibleQuery)!;
            Check((int)visibleVisited.GetType().GetProperty("Count")!.GetValue(visibleVisited)! == 210&&Count(visibleQuery)==0&&!(bool)queryType.GetProperty("ScanIncomplete",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(visibleQuery)!,"visible-only traversal prunes 4200 detached hidden children without consuming the 4096-node scan budget");
            Check((bool)queryType.GetProperty("ScanIncomplete",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(fullHiddenQuery)!&&Count(fullHiddenQuery)>0,"unfiltered hidden-node discovery retains its original traversal and explicit scan limit");
            var walkAddon=ui.GetMethod("WalkAddon",BindingFlags.NonPublic|BindingFlags.Static)!;
            var lateUnit=Allocate(Size(unitType));var lateRoots=Allocate(531*8);for(var i=0;i<530;i++)Marshal.WriteIntPtr(lateRoots,i*8,pruneRoots[0]);
            var lateText=Allocate(Size(textType));var lateBytes=Allocate(512);Marshal.Copy(System.Text.Encoding.UTF8.GetBytes("late root label"),0,lateBytes,15);Marshal.WriteInt16(lateText,Offset(nodeType,"Type"),Convert.ToInt16(Enum.Parse(typeField.FieldType,"Text")));Marshal.WriteInt32(lateText,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible")));Marshal.WriteIntPtr(lateText,textOffset,lateBytes);Marshal.WriteIntPtr(lateRoots,530*8,lateText);
            Marshal.WriteIntPtr(lateUnit,unitUld+Offset(uld,"NodeList"),lateRoots);Marshal.WriteInt16(lateUnit,unitUld+Offset(uld,"NodeListCount"),531);Marshal.WriteIntPtr(lateUnit,Offset(unitType,"RootNode"),pruneRoots[0]);
            var lateQuery=Query("{\"visibleOnly\":true,\"label\":\"late root label\"}",10);walkAddon.Invoke(null,new object[]{lateUnit,true,12,false,lateQuery});Check(Count(lateQuery)==1&&!(bool)queryType.GetProperty("ScanIncomplete",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(lateQuery)!,"visible discovery reaches root entry531 without truncating a dynamic addon at512");
            var unreadableAddonQuery=Query();walkAddon.Invoke(null,new object[]{(nint)1,true,12,false,unreadableAddonQuery});Check((bool)queryType.GetProperty("ScanIncomplete",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(unreadableAddonQuery)!,"unreadable addon discovery remains explicitly incomplete");
            var parameterApi=plugin.GetType("DalamudMCP.Tools.NativeUiEvents")!;var parameterRead=parameterApi.GetMethod("Parameter",BindingFlags.NonPublic|BindingFlags.Static)!;
            var paramNode=Allocate(Size(nodeType));var paramEvent=Allocate(Size(dropEventType));var paramOther=Allocate(Size(dropEventType));
            var paramTypeOffset=Offset(dropEventType,"State")+Offset(dropEventType.GetField("State")!.FieldType,"EventType");
            var requestedType=Enum.Parse(dropEventType.GetField("State")!.FieldType.GetField("EventType")!.FieldType,"ButtonClick");
            uint Parameter(nint p)=>(uint)parameterRead.Invoke(null,new[]{(object)p,requestedType})!;
            Check(Parameter(paramNode)==uint.MaxValue,"unregistered UI event retains historical sentinel fallback");
            Marshal.WriteIntPtr(paramNode,dropEventOffset,paramEvent);Marshal.WriteByte(paramEvent,paramTypeOffset,Convert.ToByte(requestedType));
            Check(Parameter(paramNode)==0,"exact registered ButtonClick parameter zero is preserved");
            Marshal.WriteInt32(paramEvent,Offset(dropEventType,"Param"),123);Check(Parameter(paramNode)==123,"nonzero registered event parameter is preserved");
            Marshal.WriteInt32(paramEvent,Offset(dropEventType,"Param"),-1);Check(Parameter(paramNode)==uint.MaxValue,"registered unsigned maximum close parameter is preserved");
            Marshal.WriteByte(paramEvent,paramTypeOffset,0);Marshal.WriteInt32(paramEvent,Offset(dropEventType,"Param"),55);Marshal.WriteIntPtr(paramEvent,Offset(dropEventType,"NextEvent"),paramOther);Marshal.WriteByte(paramOther,paramTypeOffset,Convert.ToByte(requestedType));
            Check(Parameter(paramNode)==0,"exact zero wins over an earlier unrelated nonzero event");
            Marshal.WriteByte(paramOther,paramTypeOffset,0);Check(Parameter(paramNode)==55,"missing exact event preserves first nonzero legacy fallback");
            Marshal.WriteByte(paramEvent,paramTypeOffset,Convert.ToByte(requestedType));Marshal.WriteByte(paramOther,paramTypeOffset,Convert.ToByte(requestedType));
            Check(DropRefuses(()=>Parameter(paramNode)),"conflicting exact event parameters refuse automatic dispatch");
            Marshal.WriteInt32(paramOther,Offset(dropEventType,"Param"),55);Check(Parameter(paramNode)==55,"duplicate exact parameter remains unambiguous");
            var strictRead=parameterApi.GetMethod("RegisteredParameter",BindingFlags.NonPublic|BindingFlags.Static)!;
            var addonListener=Allocate(Size(T("AtkEventListener")));var unrelatedListener=Allocate(Size(T("AtkEventListener")));
            Marshal.WriteIntPtr(paramEvent,Offset(dropEventType,"Listener"),unrelatedListener);
            Marshal.WriteIntPtr(paramOther,Offset(dropEventType,"Listener"),addonListener);
            Marshal.WriteInt32(paramOther,Offset(dropEventType,"Param"),0);
            uint Strict(nint listener)=>(uint)strictRead.Invoke(null,new[]{(object)paramNode,requestedType,listener})!;
            Check(Strict(addonListener)==0,"strict dispatch accepts the addon's registered zero, ignoring a different listener");
            Marshal.WriteByte(paramOther,paramTypeOffset,0);
            Check(DropRefuses(()=>Strict(addonListener)),"strict dispatch never falls back to another listener or event");
            Marshal.WriteIntPtr(paramOther,Offset(dropEventType,"NextEvent"),paramEvent);Check(DropRefuses(()=>Parameter(paramNode)),"cyclic automatic event discovery is bounded");Marshal.WriteIntPtr(paramOther,Offset(dropEventType,"NextEvent"),0);
            Marshal.WriteIntPtr(paramEvent,Offset(dropEventType,"NextEvent"),1);Check(DropRefuses(()=>Parameter(paramNode)),"unreadable event link refuses automatic dispatch");
            Check(DropRefuses(()=>Parameter(1)),"unreadable UI event node refused before native field access");
            var eventChain=Enumerable.Range(0,65).Select(_=>Allocate(Size(dropEventType))).ToArray();
            for(var i=0;i<63;i++)Marshal.WriteIntPtr(eventChain[i],Offset(dropEventType,"NextEvent"),eventChain[i+1]);Marshal.WriteIntPtr(paramNode,dropEventOffset,eventChain[0]);
            Check(Parameter(paramNode)==uint.MaxValue,"last event within 64-entry discovery budget is accepted");Marshal.WriteIntPtr(eventChain[63],Offset(dropEventType,"NextEvent"),eventChain[64]);Check(DropRefuses(()=>Parameter(paramNode)),"oversized automatic event chain refuses dispatch");
            var rowApi=plugin.GetType("DalamudMCP.Tools.ListRowTools")!;var rowRead=rowApi.GetMethod("ReadAt",BindingFlags.NonPublic|BindingFlags.Static)!;var rowActivate=rowApi.GetMethod("ActivateAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var treeControlType=T("AtkComponentTreeList");var rendererControlType=T("AtkComponentListItemRenderer");
            var rowListNode=Allocate(Size(compNodeType));var rowListControl=Allocate(Size(treeControlType));var rowListInfo=Allocate(Size(componentInfo));
            var rowNode=Allocate(Size(compNodeType));var rowControl=Allocate(Size(rendererControlType));var rowInfo=Allocate(Size(componentInfo));
            Component(rowListNode,rowListControl,rowListInfo,"TreeList");Component(rowNode,rowControl,rowInfo,"ListItemRenderer");Marshal.WriteInt32(rowListNode,Offset(nodeType,"NodeId"),9);Marshal.WriteInt32(rowNode,Offset(nodeType,"NodeId"),61004);Marshal.WriteIntPtr(rowNode,Offset(nodeType,"ParentNode"),rowListNode);
            var rowListNodes=Allocate(8);Marshal.WriteIntPtr(rowListNodes,rowNode);Marshal.WriteIntPtr(rowListControl,uldOffset+Offset(uld,"NodeList"),rowListNodes);Marshal.WriteInt16(rowListControl,uldOffset+Offset(uld,"NodeListCount"),1);
            Marshal.WriteInt32(rowListControl,Offset(listType,"ListLength"),8);Marshal.WriteInt32(rowControl,Offset(rendererControlType,"ListItemIndex"),6);
            var rowTextNode=Allocate(Size(textType));var rowTextBytes=Allocate(512);Marshal.Copy(System.Text.Encoding.UTF8.GetBytes("observed destination"),0,rowTextBytes,20);Marshal.WriteInt16(rowTextNode,Offset(nodeType,"Type"),Convert.ToInt16(Enum.Parse(typeField.FieldType,"Text")));Marshal.WriteInt32(rowTextNode,Offset(nodeType,"NodeId"),6);Marshal.WriteInt32(rowTextNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible")));Marshal.WriteIntPtr(rowTextNode,Offset(nodeType,"ParentNode"),rowNode);Marshal.WriteIntPtr(rowTextNode,textOffset,rowTextBytes);
            var rowTexts=Allocate(8);Marshal.WriteIntPtr(rowTexts,rowTextNode);Marshal.WriteIntPtr(rowControl,uldOffset+Offset(uld,"NodeList"),rowTexts);Marshal.WriteInt16(rowControl,uldOffset+Offset(uld,"NodeListCount"),1);
            var rowUnit=Allocate(Size(unitType));var rowUnitTable=Allocate(Size(dropReceiverTableType));Marshal.WriteIntPtr(rowUnitTable,Offset(dropReceiverTableType,"ReceiveEvent"),(nint)(delegate* unmanaged<nint,byte,int,nint,nint,void>)&ContextEvent);Marshal.WriteIntPtr(rowUnit,0,rowUnitTable);
            var rowEvent=Allocate(Size(dropEventType));Marshal.WriteByte(rowEvent,Offset(dropEventType,"State")+Offset(dropEventType.GetField("State")!.FieldType,"EventType"),dropEventKind);Marshal.WriteIntPtr(rowEvent,Offset(dropEventType,"Listener"),rowUnit);Marshal.WriteIntPtr(rowListNode,dropEventOffset,rowEvent);
            var rowTable=Allocate(Size(dropTableType));Marshal.WriteIntPtr(rowListControl,0,rowTable);Marshal.WriteIntPtr(rowTable,Offset(dropTableType,"GetItemRenderer"),(nint)(delegate* unmanaged<nint,int,nint>)&ListRowRenderer);Marshal.WriteIntPtr(rowTable,Offset(dropTableType,"GetItemDisabledState"),(nint)(delegate* unmanaged<nint,int,byte>)&ListRowDisabled);Marshal.WriteIntPtr(rowTable,Offset(dropTableType,"SelectItem"),(nint)(delegate* unmanaged<nint,int,byte,void>)&ListRowSelect);
            listRowList=rowListControl;listRowRenderer=rowControl;listRowSelectedOffset=Offset(listType,"SelectedItemIndex");listRowIndexOffset=Offset(rendererControlType,"ListItemIndex");
            listRowText=rowTextBytes;
            System.Text.Json.JsonElement ReadRow()=>System.Text.Json.JsonDocument.Parse(rowRead.Invoke(null,new object[]{rowUnit,rowListNode,rowNode})!.ToString()!).RootElement.Clone();
            System.Text.Json.JsonElement ActivateRow(int index=6,string text="observed destination",bool dry=false)=>System.Text.Json.JsonDocument.Parse(rowActivate.Invoke(null,new object[]{rowUnit,rowListNode,rowNode,index,text,dry})!.ToString()!).RootElement.Clone();
            try{
                dropDispatchValue.SetValue(dropDispatchAddress,(nint)(delegate* unmanaged<nint,int,byte,void>)&ListRowEvent);
                var rr=ReadRow();Check(rr.GetProperty("rowIndex").GetInt32()==6&&rr.GetProperty("texts")[0].GetProperty("text").GetString()=="observed destination","TreeList row identity comes from renderer index6, never node61004 or text node6");
                Check(!ActivateRow(dry:true).GetProperty("inputDispatched").GetBoolean()&&listRowSelectCalls==0&&listRowEvents==0,"row activation dry run validates SDK renderer and sends no input");
                rr=ActivateRow();Check(rr.GetProperty("inputDispatched").GetBoolean()&&listRowSelectCalls==1&&listRowEvents==1&&listRowSelectedArgument==6&&listRowEventArgument==6,"row activation selects and emits SDK event for authoritative index6");
                ActivateRow();Check(listRowSelectCalls==1&&listRowEvents==2,"already selected row activates once without redundant selection");
                Check(DropRefuses(()=>ActivateRow(61004)),"renderer node id cannot masquerade as an actual row index");
                Check(DropRefuses(()=>ActivateRow(text:"stale label")),"stale list row text is refused");
                listRowDisabled=true;Check(DropRefuses(()=>ActivateRow()),"SDK-disabled list row refuses activation");listRowDisabled=false;
                Marshal.WriteByte(rowListControl,Offset(treeControlType,"LayoutRefreshPending"),1);Check(DropRefuses(()=>ActivateRow()),"TreeList pending layout refuses activation");Marshal.WriteByte(rowListControl,Offset(treeControlType,"LayoutRefreshPending"),0);
                Marshal.WriteInt32(rowNode,Offset(nodeType,"NodeFlags"),0);Check(DropRefuses(()=>ActivateRow()),"hidden disabled renderer refuses activation");Marshal.WriteInt32(rowNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
                Marshal.WriteIntPtr(rowNode,Offset(nodeType,"ParentNode"),1);Check(DropRefuses(()=>ReadRow()),"foreign list parent is refused");Marshal.WriteIntPtr(rowNode,Offset(nodeType,"ParentNode"),rowListNode);
                Marshal.WriteIntPtr(rowControl,Offset(compType,"OwnerNode"),1);Check(DropRefuses(()=>ReadRow()),"foreign list renderer owner is refused");Marshal.WriteIntPtr(rowControl,Offset(compType,"OwnerNode"),rowNode);
                Marshal.WriteInt32(rowControl,listRowIndexOffset,8);Check(DropRefuses(()=>ReadRow()),"out-of-range renderer index refused");Marshal.WriteInt32(rowControl,listRowIndexOffset,6);
                Marshal.WriteInt32(rowListControl,listRowSelectedOffset,8);Check(DropRefuses(()=>ReadRow()),"invalid current list selection refused before SDK access");Marshal.WriteInt32(rowListControl,listRowSelectedOffset,6);
                Marshal.WriteIntPtr(rowTextNode,textOffset,1);rr=ReadRow();Check(rr.GetProperty("scanIncomplete").GetBoolean()&&DropRefuses(()=>ActivateRow()),"unreadable row text remains unknown and blocks activation");Marshal.WriteIntPtr(rowTextNode,textOffset,rowTextBytes);
                Marshal.WriteIntPtr(rowEvent,Offset(dropEventType,"Listener"),1);Check(DropRefuses(()=>ActivateRow()),"foreign list click listener refused");Marshal.WriteIntPtr(rowEvent,Offset(dropEventType,"Listener"),rowUnit);
                Marshal.WriteIntPtr(rowEvent,Offset(dropEventType,"NextEvent"),rowEvent);Check(DropRefuses(()=>ActivateRow()),"cyclic list click event chain refused");Marshal.WriteIntPtr(rowEvent,Offset(dropEventType,"NextEvent"),0);
                Marshal.WriteIntPtr(rowTable,Offset(dropTableType,"SelectItem"),1);Check(DropRefuses(()=>ActivateRow()),"non-executable list selector refuses activation");Marshal.WriteIntPtr(rowTable,Offset(dropTableType,"SelectItem"),(nint)(delegate* unmanaged<nint,int,byte,void>)&ListRowSelect);
                Check(listRowSelectCalls==1&&listRowEvents==2,"rejected row paths send no selection or event");
                Marshal.WriteInt32(rowListControl,listRowSelectedOffset,0);listRowRecycled=true;rr=ActivateRow();Check(rr.GetProperty("selectionDispatched").GetBoolean()&&!rr.GetProperty("inputDispatched").GetBoolean()&&listRowEvents==2,"recycled row after selection never emits the old item's activation");listRowRecycled=false;Marshal.WriteInt32(rowControl,listRowIndexOffset,6);
                Marshal.WriteInt32(rowListControl,listRowSelectedOffset,0);listRowIgnore=true;rr=ActivateRow();Check(!rr.GetProperty("inputDispatched").GetBoolean()&&listRowEvents==2,"selection without transition never activates an unselected item");listRowIgnore=false;
                Marshal.WriteInt32(rowListControl,listRowSelectedOffset,0);listRowChangeText=true;rr=ActivateRow();Check(!rr.GetProperty("inputDispatched").GetBoolean()&&listRowEvents==2,"same-index renderer with replaced text after selection never activates stale content");listRowChangeText=false;Marshal.WriteByte(rowTextBytes,111);
                Marshal.WriteByte(rowListInfo,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"List")));Check(ReadRow().GetProperty("rowIndex").GetInt32()==6,"same guarded renderer query supports ordinary native List");
                // ContextMenu's registered popup listener is embedded beside AtkUnitBase, not the unit itself.
                var popupListener=Allocate(Size(T("AtkEventListener")));Marshal.WriteIntPtr(popupListener,0,rowUnitTable);
                Marshal.WriteIntPtr(rowEvent,Offset(dropEventType,"Listener"),popupListener);
                var popupActivate=rowApi.GetMethod("ActivatePopupAt",BindingFlags.NonPublic|BindingFlags.Static)!;
                System.Text.Json.JsonElement Popup(Action guard,nint receiver)=>System.Text.Json.JsonDocument.Parse(popupActivate.Invoke(null,new object[]{rowUnit,rowListNode,rowNode,6,"observed destination",false,receiver,guard})!.ToString()!).RootElement.Clone();
                var menuApi=plugin.GetType("DalamudMCP.Tools.ArmouryContextMenu")!;var uniquePopup=menuApi.GetMethod("UniqueListener",BindingFlags.NonPublic|BindingFlags.Static)!;
                Check((nint)uniquePopup.Invoke(null,new object[]{rowListNode})! == popupListener,"inventory menu discovers its unique registered embedded popup listener");
                Check(DropRefuses(()=>ActivateRow(dry:true)),"ordinary row tool still refuses an unrelated popup listener");
                var popupEvents=listRowEvents;var businessChecks=0;
                var popupResult=Popup(()=>businessChecks++,popupListener);
                Check(popupResult.GetProperty("inputDispatched").GetBoolean()&&listRowEvents==popupEvents+1&&businessChecks==1,"typed popup invokes its exact listener only after the source business guard");
                Check(DropRefuses(()=>Popup(()=>businessChecks++,rowUnit)),"popup rejects a listener that no longer matches the registered event");
                var rejected=false;popupEvents=listRowEvents;
                try{Popup(()=>throw new InvalidOperationException("source item changed"),popupListener);}catch(TargetInvocationException e){rejected=e.InnerException is InvalidOperationException;}
                Check(rejected&&listRowEvents==popupEvents,"changed inventory target in the final guard never dispatches the menu action");
                Marshal.WriteIntPtr(rowEvent,Offset(dropEventType,"NextEvent"),rowEvent);
                Check(DropRefuses(()=>uniquePopup.Invoke(null,new object[]{rowListNode})),"inventory popup listener discovery refuses a cyclic event chain");
                Marshal.WriteIntPtr(rowEvent,Offset(dropEventType,"NextEvent"),0);
                var nativeMenuActivate=menuApi.GetMethod("ActivateAt",BindingFlags.NonPublic|BindingFlags.Static)!;
                Check(DropRefuses(()=>nativeMenuActivate.Invoke(null,new object[]{(nint)1,"observed destination",(Action)(()=>{})})),"inventory popup adapter refuses unreadable unit state before SDK calls");
            }finally{dropDispatchValue.SetValue(dropDispatchAddress,originalDropDispatch);}
            var readMap=mapApi.GetMethod("ReadAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var imageApi=plugin.GetType("DalamudMCP.Tools.NativeUiImage")!;var imageRead=imageApi.GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Static)!;
            System.Text.Json.JsonElement Image(nint p)=>System.Text.Json.JsonDocument.Parse(imageRead.Invoke(null,new object[]{p})!.ToString()!).RootElement.Clone();
            var imageType=T("AtkImageNode");var imagePartsType=T("AtkUldPartsList");var imagePartType=T("AtkUldPart");var imageAssetType=T("AtkUldAsset");var imageTextureType=T("AtkTexture");var imageResourceType=T("AtkTextureResource");
            var imageNode=Allocate(Size(imageType));var imageParts=Allocate(Size(imagePartsType));var imagePartArray=Allocate(4096*Size(imagePartType));var imageAsset=Allocate(Size(imageAssetType));var imageResource=Allocate(Size(imageResourceType));
            Marshal.WriteInt16(imageNode,Offset(nodeType,"Type"),Convert.ToInt16(Enum.Parse(typeField.FieldType,"Image")));Marshal.WriteIntPtr(imageNode,Offset(imageType,"PartsList"),imageParts);Marshal.WriteInt16(imageNode,Offset(imageType,"PartId"),1);
            Marshal.WriteInt32(imageParts,Offset(imagePartsType,"Id"),44);Marshal.WriteInt32(imageParts,Offset(imagePartsType,"PartCount"),2);Marshal.WriteIntPtr(imageParts,Offset(imagePartsType,"Parts"),imagePartArray);
            var selectedPart=imagePartArray+Size(imagePartType);Marshal.WriteIntPtr(selectedPart,Offset(imagePartType,"UldAsset"),imageAsset);Marshal.WriteInt16(selectedPart,Offset(imagePartType,"U"),48);Marshal.WriteInt16(selectedPart,Offset(imagePartType,"V"),52);Marshal.WriteInt16(selectedPart,Offset(imagePartType,"Width"),52);Marshal.WriteInt16(selectedPart,Offset(imagePartType,"Height"),52);
            Marshal.WriteInt32(imageAsset,Offset(imageAssetType,"Id"),7);var imageTextureOffset=Offset(imageAssetType,"AtkTexture");Marshal.WriteByte(imageAsset,imageTextureOffset+Offset(imageTextureType,"TextureType"),1);Marshal.WriteIntPtr(imageAsset,imageTextureOffset+Offset(imageTextureType,"Resource"),imageResource);Marshal.WriteInt32(imageResource,Offset(imageResourceType,"IconId"),1234);Marshal.WriteInt32(imageResource,Offset(imageResourceType,"TexPathHash"),567);
            var im=Image(imageNode);Check(im.GetProperty("available").GetBoolean()&&im.GetProperty("partId").GetInt32()==1&&im.GetProperty("partsListId").GetInt32()==44&&im.GetProperty("u").GetInt32()==48&&im.GetProperty("v").GetInt32()==52,"image snapshot reads selected SDK atlas part and rectangle");
            Check(im.GetProperty("assetId").GetInt32()==7&&im.GetProperty("iconId").GetInt32()==1234&&im.GetProperty("texturePathHash").GetInt32()==567,"image local asset identity is distinct from typed Resource icon id");
            foreach(var noIcon in new[]{0U,uint.MaxValue}){Marshal.WriteInt32(imageResource,Offset(imageResourceType,"IconId"),unchecked((int)noIcon));im=Image(imageNode);Check(im.GetProperty("iconId").ValueKind==System.Text.Json.JsonValueKind.Null&&im.GetProperty("nativeIconId").GetUInt32()==noIcon,"image resource sentinel is raw metadata, not a resolved icon id: "+noIcon);}Marshal.WriteInt32(imageResource,Offset(imageResourceType,"IconId"),1234);
            Marshal.WriteIntPtr(imageAsset,imageTextureOffset+Offset(imageTextureType,"Resource"),1);im=Image(imageNode);Check(im.GetProperty("available").GetBoolean()&&!im.GetProperty("resourceAvailable").GetBoolean(),"unreadable image resource cannot invalidate known part geometry or fabricate icon identity");
            Marshal.WriteByte(imageAsset,imageTextureOffset+Offset(imageTextureType,"TextureType"),3);im=Image(imageNode);Check(im.GetProperty("textureType").GetString()=="KernelTexture"&&!im.TryGetProperty("resourceAvailable",out _),"kernel texture union is never dereferenced as a Resource");
            Marshal.WriteByte(imageAsset,imageTextureOffset+Offset(imageTextureType,"TextureType"),2);im=Image(imageNode);Check(im.GetProperty("textureType").GetString()=="Crest"&&!im.TryGetProperty("resourceAvailable",out _),"crest texture union is never dereferenced as a Resource");
            Marshal.WriteIntPtr(selectedPart,Offset(imagePartType,"UldAsset"),1);im=Image(imageNode);Check(im.GetProperty("available").GetBoolean()&&!im.GetProperty("assetAvailable").GetBoolean(),"unreadable image asset leaves part metadata available");Marshal.WriteIntPtr(selectedPart,Offset(imagePartType,"UldAsset"),imageAsset);
            Marshal.WriteIntPtr(imageParts,Offset(imagePartsType,"Parts"),1);Check(!Image(imageNode).GetProperty("available").GetBoolean(),"unreadable selected image part refused");Marshal.WriteIntPtr(imageParts,Offset(imagePartsType,"Parts"),imagePartArray);
            Marshal.WriteInt32(imageParts,Offset(imagePartsType,"PartCount"),0);Check(!Image(imageNode).GetProperty("available").GetBoolean(),"empty image parts array refused");Marshal.WriteInt32(imageParts,Offset(imagePartsType,"PartCount"),4097);Check(!Image(imageNode).GetProperty("available").GetBoolean(),"image parts count bounded to SDK observation budget");Marshal.WriteInt32(imageParts,Offset(imagePartsType,"PartCount"),2);
            Marshal.WriteInt16(imageNode,Offset(imageType,"PartId"),2);Check(!Image(imageNode).GetProperty("available").GetBoolean(),"image part id at count boundary refused");Marshal.WriteInt16(imageNode,Offset(imageType,"PartId"),1);
            Marshal.WriteIntPtr(imageParts,Offset(imagePartsType,"Parts"),unchecked((nint)(-8)));Check(Image(imageNode).GetProperty("reason").GetString()!.Contains("overflow"),"image part pointer addition overflow refused before read");Marshal.WriteIntPtr(imageParts,Offset(imagePartsType,"Parts"),imagePartArray);
            Marshal.WriteInt32(imageParts,Offset(imagePartsType,"PartCount"),4096);Marshal.WriteInt16(imageNode,Offset(imageType,"PartId"),4095);Marshal.WriteInt16(imagePartArray+4095*Size(imagePartType),Offset(imagePartType,"Width"),17);Check(Image(imageNode).GetProperty("width").GetInt32()==17,"last in-budget image atlas part is readable");
            Marshal.WriteIntPtr(imageNode,Offset(imageType,"PartsList"),1);Check(!Image(imageNode).GetProperty("available").GetBoolean(),"invalid image parts-list pointer refused");
            Marshal.WriteInt16(imageNode,Offset(nodeType,"Type"),Convert.ToInt16(Enum.Parse(typeField.FieldType,"Text")));Check(!Image(imageNode).GetProperty("available").GetBoolean(),"text node cannot be cast to an image");Check(!Image(1).GetProperty("available").GetBoolean(),"invalid image pointer is guarded before fields are accessed");
            string Map(nint p,int start=0,int limit=40)=>readMap.Invoke(null,new object[]{p,start,limit})!.ToString()!;
            System.Text.Json.JsonElement MapJson(nint p,int start=0,int limit=40)=>System.Text.Json.JsonDocument.Parse(Map(p,start,limit)).RootElement.Clone();
            Check(!MapJson(1).GetProperty("available").GetBoolean(),"invalid map-agent pointer returns unavailable");
            var mapType=fcs.GetType("FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMap")!;
            var mapMemory=Allocate(Size(mapType));
            Marshal.WriteInt32(mapMemory,Offset(mapType,"CurrentMapId"),12);Marshal.WriteInt32(mapMemory,Offset(mapType,"SelectedMapId"),11);
            Marshal.WriteInt32(mapMemory,Offset(mapType,"CurrentTerritoryId"),129);Marshal.WriteInt32(mapMemory,Offset(mapType,"SelectedTerritoryId"),128);
            Marshal.WriteByte(mapMemory,Offset(mapType,"MapMarkerCount"),3);
            var markerType=fcs.GetType("FFXIVClientStructs.FFXIV.Client.UI.Agent.MapMarkerInfo")!;
            var markerBase=fcs.GetType("FFXIVClientStructs.FFXIV.Client.UI.Agent.MapMarkerBase")!;
            var markersStart=Offset(mapType,"_mapMarkers");
            for(var i=0;i<3;i++){var m=mapMemory+markersStart+i*Size(markerType);Marshal.WriteInt32(m,Offset(markerBase,"IconId"),60000+i);Marshal.WriteInt16(m,Offset(markerBase,"X"),(short)(-100+i));Marshal.WriteInt16(m,Offset(markerBase,"Y"),(short)(200+i));}
            var mapPage=MapJson(mapMemory,0,2);
            Check(mapPage.GetProperty("currentMapId").GetInt32()==12&&mapPage.GetProperty("selectedMapId").GetInt32()==11&&mapPage.GetProperty("selectedTerritoryId").GetInt32()==128,"map snapshot distinguishes current territory/map from selected territory/map");
            Check(mapPage.GetProperty("count").GetInt32()==2&&mapPage.GetProperty("nextMarkerOffset").GetInt32()==2&&mapPage.GetProperty("truncated").GetBoolean(),"map marker pagination preserves remaining native indices");
            Check(mapPage.GetProperty("markers")[0].GetProperty("nativeX").GetInt32()==-100&&mapPage.GetProperty("markers")[1].GetProperty("iconId").GetInt32()==60001,"SDK map marker layout preserves signed coordinates and icon identity");
            mapPage=MapJson(mapMemory,2,2);
            Check(mapPage.GetProperty("count").GetInt32()==1&&mapPage.GetProperty("markers")[0].GetProperty("arrayIndex").GetInt32()==2&&mapPage.GetProperty("nextMarkerOffset").ValueKind==System.Text.Json.JsonValueKind.Null,"last map page has no duplicate or fabricated marker");
            Check(MapJson(mapMemory,132).GetProperty("count").GetInt32()==0,"map offset beyond active count returns an empty page");
            Marshal.WriteByte(mapMemory,Offset(mapType,"MapMarkerCount"),133);mapPage=MapJson(mapMemory);
            Check(mapPage.GetProperty("scanIncomplete").GetBoolean()&&mapPage.GetProperty("count").GetInt32()==0,"oversized map count cannot read past SDK fixed marker array");
            Marshal.WriteByte(mapMemory,Offset(mapType,"MapMarkerCount"),132);
            Check(MapJson(mapMemory,131,132).GetProperty("count").GetInt32()==1,"last in-capacity static map marker remains readable");
            var readMapLabel=mapApi.GetMethod("LabelAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            Check(readMapLabel.Invoke(null,new object[]{(nint)1})==null,"unreadable map marker subtext is optional and guarded");
            var mapLabel=Allocate(512);new Span<byte>((void*)mapLabel,512).Fill(65);
            Check(readMapLabel.Invoke(null,new object[]{mapLabel})==null,"nonterminated map subtext is not reported as a complete label");
            Marshal.WriteByte(mapLabel,4,0);Check((string?)readMapLabel.Invoke(null,new object[]{mapLabel})=="AAAA","bounded NUL-terminated map subtext is preserved");
            foreach(var invalidPage in new[]{(-1,40),(133,40),(0,0),(0,133)}){var refused=false;try{Map(mapMemory,invalidPage.Item1,invalidPage.Item2);}catch(TargetInvocationException e){refused=e.InnerException?.GetType().Name=="ToolException";}Check(refused,"invalid map marker page refused before access: "+invalidPage);}
            var mapInteger=mapApi.GetMethod("Integer",BindingFlags.NonPublic|BindingFlags.Static)!;
            foreach(var invalidNumber in new[]{"{\"maxMarkers\":1.5}","{\"maxMarkers\":\"40\"}","{\"maxMarkers\":null}","{\"maxMarkers\":2147483648}"}){var refused=false;try{mapInteger.Invoke(null,new object?[]{parse.Invoke(null,new[]{invalidNumber}),"maxMarkers",40,1,132});}catch(TargetInvocationException e){refused=e.InnerException?.GetType().Name=="ToolException";}Check(refused,"strict map page argument refused: "+invalidNumber);}
            var readNumber=numberApi.GetMethod("TryRead",BindingFlags.NonPublic|BindingFlags.Static)!;
            var numberType=T("AtkComponentNumericInput");var numberData=numberType.GetField("Data")!.FieldType;
            var numberNode=Allocate(Size(compNodeType));var numberControl=Allocate(Size(numberType));var numberInfo=Allocate(Size(componentInfo));
            Marshal.WriteInt16(numberNode,Offset(nodeType,"Type"),1000);
            Marshal.WriteIntPtr(numberNode,Offset(compNodeType,"Component"),numberControl);
            Marshal.WriteIntPtr(numberControl,Offset(compType,"OwnerNode"),numberNode);
            Marshal.WriteIntPtr(numberControl,Offset(numberType,"OwnerAddon"),unit);
            Marshal.WriteByte(numberControl,uldOffset+Offset(uld,"BaseType"),Convert.ToByte(Enum.Parse(baseType,"Component")));
            Marshal.WriteIntPtr(numberControl,uldOffset+Offset(uld,"Objects"),numberInfo);
            Marshal.WriteByte(numberInfo,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"NumericInput")));
            var minimumOffset=Offset(numberType,"Data")+Offset(numberData,"Min");var maximumOffset=Offset(numberType,"Data")+Offset(numberData,"Max");
            Marshal.WriteInt32(numberControl,Offset(numberType,"Value"),1);Marshal.WriteInt32(numberControl,minimumOffset,1);Marshal.WriteInt32(numberControl,maximumOffset,65);
            bool Number(nint p,nint owner,out int v,out int lo,out int hi){object?[] a={p,owner,(nint)0,0,0,0};var ok=(bool)readNumber.Invoke(null,a)!;v=(int)a[3]!;lo=(int)a[4]!;hi=(int)a[5]!;return ok;}
            Check(Number(numberNode,unit,out var nv,out var nmin,out var nmax)&&nv==1&&nmin==1&&nmax==65,"numeric input reads current value and live SDK limits in one guarded copy");
            Check(!Number(numberNode,1,out _,out _,out _),"numeric input bound to a different addon refused");
            Marshal.WriteIntPtr(numberControl,Offset(compType,"OwnerNode"),1);Check(!Number(numberNode,unit,out _,out _,out _),"numeric input with foreign owner node refused");Marshal.WriteIntPtr(numberControl,Offset(compType,"OwnerNode"),numberNode);
            Marshal.WriteByte(numberInfo,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"TextInput")));Check(!Number(numberNode,unit,out _,out _,out _),"text input cannot be cast to numeric input");Marshal.WriteByte(numberInfo,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"NumericInput")));
            Marshal.WriteInt32(numberControl,minimumOffset,66);Check(!Number(numberNode,unit,out _,out _,out _),"inverted native numeric limits refused");
            Marshal.WriteInt32(numberControl,minimumOffset,-10);Marshal.WriteInt32(numberControl,maximumOffset,20);Marshal.WriteInt32(numberControl,Offset(numberType,"Value"),-2);
            Check(Number(numberNode,unit,out nv,out nmin,out nmax)&&nv==-2&&nmin==-10&&nmax==20,"signed native numeric values remain signed");
            Marshal.WriteIntPtr(numberNode,Offset(compNodeType,"Component"),1);Check(!Number(numberNode,unit,out _,out _,out _)&&!Number(1,unit,out _,out _,out _),"unreadable numeric component and node are refused");
            var integer=numberApi.GetMethod("Integer",BindingFlags.NonPublic|BindingFlags.Static)!;
            int Integer(string input)=>(int)integer.Invoke(null,new object[]{parse.Invoke(null,new[]{input})!,"value"})!;
            bool BadInteger(string input){try{Integer(input);return false;}catch(TargetInvocationException e){return e.InnerException?.GetType().Name=="ToolException";}}
            Check(Integer("{\"value\":2147483647}")==int.MaxValue&&Integer("{\"value\":-2147483648}")==int.MinValue,"numeric integer parser accepts exact signed 32-bit boundaries");
            foreach(var invalid in new[]{"{}","{\"value\":null}","{\"value\":\"2\"}","{\"value\":true}","{\"value\":1.5}","{\"value\":2147483648}","{\"value\":-2147483649}"})Check(BadInteger(invalid),"invalid/coerced numeric value refused: "+invalid);
            var range=numberApi.GetMethod("CheckRange",BindingFlags.NonPublic|BindingFlags.Static)!;
            bool Range(int value,int min,int max){try{range.Invoke(null,new object[]{value,min,max});return true;}catch(TargetInvocationException e){if(e.InnerException?.GetType().Name=="ToolException")return false;throw;}}
            Check(Range(1,1,65)&&Range(65,1,65)&&!Range(0,1,65)&&!Range(66,1,65),"numeric limits are inclusive and refuse out-of-range values without clamping");
            Check(Range(int.MinValue,int.MinValue,int.MaxValue)&&Range(int.MaxValue,int.MinValue,int.MaxValue)&&!Range(1,2,1),"numeric range guard handles extreme values without arithmetic overflow");
            var contextApi=plugin.GetType("DalamudMCP.Tools.ContextMenuTools")!;
            var dispatchContext=contextApi.GetMethod("DispatchAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var contextUnit=Allocate(Size(unitType));var contextNode=Allocate(Size(compNodeType));var contextControl=Allocate(Size(T("AtkComponentDragDrop")));var contextInfo=Allocate(Size(componentInfo));
            Marshal.WriteInt16(contextNode,Offset(nodeType,"Type"),1000);
            Marshal.WriteInt32(contextNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
            Marshal.WriteIntPtr(contextNode,Offset(compNodeType,"Component"),contextControl);
            Marshal.WriteIntPtr(contextControl,Offset(compType,"OwnerNode"),contextNode);
            var contextIconNode=Allocate(Size(compNodeType));var contextIcon=Allocate(Size(T("AtkComponentIcon")));var contextChildren=Allocate(8);
            Marshal.WriteInt16(contextIconNode,Offset(nodeType,"Type"),1000);Marshal.WriteInt32(contextIconNode,Offset(nodeType,"NodeId"),2);
            Marshal.WriteIntPtr(contextIconNode,Offset(nodeType,"ParentNode"),contextNode);
            Marshal.WriteIntPtr(contextIconNode,Offset(compNodeType,"Component"),contextIcon);Marshal.WriteIntPtr(contextIcon,Offset(compType,"OwnerNode"),contextIconNode);
            Marshal.WriteIntPtr(contextControl,Offset(T("AtkComponentDragDrop"),"AtkComponentIcon"),contextIcon);
            Marshal.WriteIntPtr(contextControl,Offset(T("AtkComponentDragDrop"),"AtkDragDropInterface")+Offset(T("AtkDragDropInterface"),"ComponentNode"),contextIconNode);
            Marshal.WriteIntPtr(contextChildren,contextIconNode);Marshal.WriteIntPtr(contextControl,uldOffset+Offset(uld,"NodeList"),contextChildren);Marshal.WriteInt16(contextControl,uldOffset+Offset(uld,"NodeListCount"),1);
            Marshal.WriteByte(contextControl,uldOffset+Offset(uld,"BaseType"),Convert.ToByte(Enum.Parse(baseType,"Component")));
            Marshal.WriteIntPtr(contextControl,uldOffset+Offset(uld,"Objects"),contextInfo);
            Marshal.WriteByte(contextInfo,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"DragDrop")));
            var eventType=T("AtkEvent");var eventManager=nodeType.GetField("AtkEventManager")!.FieldType;
            var contextNativeEvent=Allocate(Size(eventType));var secondContextEvent=Allocate(Size(eventType));
            var clickEvent=Convert.ToByte(Enum.Parse(eventType.GetField("State")!.FieldType.GetField("EventType")!.FieldType,"DragDropClick"));
            var eventTypeOffset=Offset(eventType,"State")+Offset(eventType.GetField("State")!.FieldType,"EventType");
            foreach(var nativeEvent in new[]{contextNativeEvent,secondContextEvent}){Marshal.WriteByte(nativeEvent,eventTypeOffset,clickEvent);Marshal.WriteIntPtr(nativeEvent,Offset(eventType,"Listener"),contextUnit);}
            var nodeEventOffset=Offset(nodeType,"AtkEventManager")+Offset(eventManager,"Event");
            Marshal.WriteIntPtr(contextNode,nodeEventOffset,contextNativeEvent);
            var listenerType=T("AtkEventListener");var listenerTable=listenerType.GetNestedType("AtkEventListenerVirtualTable")!;
            var contextTable=Allocate(Size(listenerTable));var receiveSlot=Offset(listenerTable,"ReceiveEvent");
            var contextCallback=(nint)(delegate* unmanaged<nint,byte,int,nint,nint,void>)&ContextEvent;
            Marshal.WriteIntPtr(contextUnit,Offset(listenerType,"VirtualTable"),contextTable);Marshal.WriteIntPtr(contextTable,receiveSlot,contextCallback);
            var dragData=T("AtkEventData").GetNestedType("AtkDragDropData")!;
            contextButtonOffset=Offset(dragData,"MouseButtonId");contextModifierOffset=Offset(dragData,"MouseModifier");
            contextNodeOffset=Offset(dragData,"ComponentNode");contextInterfaceOffset=Offset(dragData,"DragDropInterface");eventNodeOffset=Offset(eventType,"Node");
            void Context(bool dryRun)=>dispatchContext.Invoke(null,new object[]{contextUnit,contextNode,dryRun});
            bool ContextRefused(){try{Context(false);return false;}catch(TargetInvocationException e){return e.InnerException?.GetType().Name=="ToolException";}}
            Context(true);Check(contextCalls==0,"context-menu dry run validates but sends no native input");
            Context(false);
            Check(contextCalls==1&&contextEventType==clickEvent&&contextParam==0,"one registered DragDropClick is sent and parameter zero is preserved");
            Check(contextButton==1&&contextModifier==0&&contextDataNode==contextIconNode&&contextDataInterface==contextControl+Offset(T("AtkComponentDragDrop"),"AtkDragDropInterface")&&contextEventNode==contextNode,"right-click payload distinguishes the interface's inner Icon node from the outer registered-event node");
            Marshal.WriteIntPtr(contextIconNode,Offset(nodeType,"ParentNode"),1);Check(ContextRefused(),"DragDrop interface bound to a foreign inner Icon is refused");Marshal.WriteIntPtr(contextIconNode,Offset(nodeType,"ParentNode"),contextNode);
            Marshal.WriteIntPtr(contextNativeEvent,Offset(eventType,"Listener"),1);Check(ContextRefused(),"foreign context listener refused");Marshal.WriteIntPtr(contextNativeEvent,Offset(eventType,"Listener"),contextUnit);
            Marshal.WriteIntPtr(contextNativeEvent,Offset(eventType,"NextEvent"),secondContextEvent);Check(ContextRefused(),"ambiguous DragDropClick notifications refused");
            Marshal.WriteIntPtr(contextNativeEvent,Offset(eventType,"NextEvent"),contextNativeEvent);Check(ContextRefused(),"cyclic drag/drop event chain refused");Marshal.WriteIntPtr(contextNativeEvent,Offset(eventType,"NextEvent"),0);
            Marshal.WriteIntPtr(contextNode,nodeEventOffset,0);Check(ContextRefused(),"missing registered context event refused");Marshal.WriteIntPtr(contextNode,nodeEventOffset,contextNativeEvent);
            Marshal.WriteIntPtr(contextControl,Offset(compType,"OwnerNode"),1);Check(ContextRefused(),"context control with wrong owner refused");Marshal.WriteIntPtr(contextControl,Offset(compType,"OwnerNode"),contextNode);
            Marshal.WriteByte(contextInfo,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"Button")));Check(ContextRefused(),"ordinary button cannot be cast to a DragDrop control");Marshal.WriteByte(contextInfo,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"DragDrop")));
            Marshal.WriteInt32(contextNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Enabled")));Check(ContextRefused(),"hidden context control refused");
            Marshal.WriteInt32(contextNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible")));Check(ContextRefused(),"disabled context control refused");Marshal.WriteInt32(contextNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
            Marshal.WriteIntPtr(contextTable,receiveSlot,1);Check(ContextRefused(),"non-executable context dispatch refused before invocation");
            Check(contextCalls==1,"refused context paths never invoke native input");
            var supportsContext=contextApi.GetMethod("Supports",BindingFlags.NonPublic|BindingFlags.Static)!;
            bool SupportsContext(string name)=>(bool)supportsContext.Invoke(null,new object[]{name})!;
            Check(SupportsContext("InventoryGrid0")&&!SupportsContext("_ActionBar")&&!SupportsContext("InventoryEventGrid0"),"context input is limited to carried-bag grids, never hotbar or key-item controls");
            var readContext=contextApi.GetMethod("ReadContextAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var nativeContext=fcs.GetType("FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentInventoryContext")!;
            var nativeItem=fcs.GetType("FFXIVClientStructs.FFXIV.Client.Game.InventoryItem")!;
            var contextMemory=Allocate(Size(nativeContext));var contextItem=Allocate(Size(nativeItem));
            var bagValue=Convert.ToInt32(Enum.Parse(nativeContext.GetField("TargetInventoryId")!.FieldType,"Inventory1"));
            Marshal.WriteInt32(contextMemory,Offset(nativeContext,"AddonId"),9);
            Marshal.WriteInt32(contextMemory,Offset(nativeContext,"OwnerAddonId"),111);
            Marshal.WriteInt32(contextMemory,Offset(nativeContext,"TargetInventoryId"),bagValue);
            Marshal.WriteInt32(contextMemory,Offset(nativeContext,"TargetInventorySlotId"),4);
            Marshal.WriteIntPtr(contextMemory,Offset(nativeContext,"TargetInventorySlot"),contextItem);
            Marshal.WriteInt32(contextItem,Offset(nativeItem,"Container"),bagValue);
            Marshal.WriteInt16(contextItem,Offset(nativeItem,"Slot"),4);
            Marshal.WriteInt32(contextItem,Offset(nativeItem,"ItemId"),21800);
            Marshal.WriteInt32(contextItem,Offset(nativeItem,"Quantity"),205);
            string ReadContext(nint p,uint menu=9)=>readContext.Invoke(null,new object[]{p,menu})!.ToString()!.Replace(" ","").Replace("\r","").Replace("\n","");
            Check(ReadContext(contextMemory).Contains("\"available\":true")&&ReadContext(contextMemory).Contains("\"nativeItemId\":21800"),"context query binds the live native item to matching container and slot");
            Check(ReadContext(contextMemory,10).Contains("\"available\":false"),"context query refuses a different visible menu identity");
            Marshal.WriteInt16(contextItem,Offset(nativeItem,"Slot"),5);Check(ReadContext(contextMemory).Contains("\"available\":false"),"moved context slot is unavailable rather than a guessed target");Marshal.WriteInt16(contextItem,Offset(nativeItem,"Slot"),4);
            Marshal.WriteInt32(contextItem,Offset(nativeItem,"Quantity"),0);Check(ReadContext(contextMemory).Contains("\"available\":false"),"empty context item is unavailable");Marshal.WriteInt32(contextItem,Offset(nativeItem,"Quantity"),205);
            Marshal.WriteIntPtr(contextMemory,Offset(nativeContext,"TargetInventorySlot"),0);Check(ReadContext(contextMemory).Contains("\"available\":false"),"dummy context target is not substituted for a real slot");
            Marshal.WriteIntPtr(contextMemory,Offset(nativeContext,"TargetInventorySlot"),1);Check(ReadContext(contextMemory).Contains("\"available\":false")&&ReadContext(1).Contains("\"available\":false"),"unreadable context and item pointers return unavailable without native calls");
            var inventoryApi=plugin.GetType("DalamudMCP.Tools.InventoryUiTools")!;
            var readInventory=inventoryApi.GetMethod("ReadAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var setInventory=inventoryApi.GetMethod("SetAt",BindingFlags.NonPublic|BindingFlags.Static)!;
            var uiModule=fcs.GetType("FFXIVClientStructs.FFXIV.Client.UI.UIModuleInterface")!;
            var uiTable=uiModule.GetNestedType("UIModuleInterfaceVirtualTable")!;
            var moduleMemory=Allocate(Size(uiModule));var tableMemory=Allocate(Size(uiTable));
            inventoryModule=moduleMemory;
            Marshal.WriteIntPtr(moduleMemory,Offset(uiModule,"VirtualTable"),tableMemory);
            var stateSlot=Offset(uiTable,"IsInventoryOpen");var openSlot=Offset(uiTable,"OpenInventory");var closeSlot=Offset(uiTable,"CloseInventory");
            Marshal.WriteIntPtr(tableMemory,stateSlot,(nint)(delegate* unmanaged<nint,byte>)&InventoryState);
            var openCallback=(nint)(delegate* unmanaged<nint,byte,void>)&InventoryOpen;
            Marshal.WriteIntPtr(tableMemory,openSlot,openCallback);
            Marshal.WriteIntPtr(tableMemory,closeSlot,(nint)(delegate* unmanaged<nint,void>)&InventoryClose);
            bool InventoryIsOpen(nint p)=>(bool)readInventory.Invoke(null,new object[]{p})!;
            object SetInventory(bool open)=>setInventory.Invoke(null,new object[]{moduleMemory,open})!;
            bool InventoryRefused(nint p,bool? open){try{if(open.HasValue)setInventory.Invoke(null,new object[]{p,open.Value});else readInventory.Invoke(null,new object[]{p});return false;}catch(TargetInvocationException e){return e.InnerException?.GetType().Name=="ToolException";}}
            Check(!InventoryIsOpen(moduleMemory),"inventory state uses installed SDK slot with an executable isolated stub");
            SetInventory(true);
            Check(inventoryOpen&&inventoryOpenCalls==1&&inventoryType==0,"inventory opens through exact SDK method with normal-bag type zero");
            SetInventory(true);
            Check(inventoryOpenCalls==1,"opening an already open inventory does not toggle or dispatch again");
            SetInventory(false);
            Check(!inventoryOpen&&inventoryCloseCalls==1,"inventory close reads actual resulting state");
            SetInventory(false);
            Check(inventoryCloseCalls==1,"closing an already closed inventory is idempotent");
            ignoreInventoryOpen=true;var noTransition=SetInventory(true).ToString()!.Replace(" ","").Replace("\r","").Replace("\n","");ignoreInventoryOpen=false;
            Check(noTransition.Contains("\"observed\":false")&&noTransition.Contains("\"opened\":false"),"successful native dispatch without transition is not reported as an opened bag");
            Marshal.WriteIntPtr(tableMemory,openSlot,1);
            Check(InventoryRefused(moduleMemory,true),"non-executable inventory opener refused before invocation");
            Marshal.WriteIntPtr(tableMemory,openSlot,openCallback);
            Marshal.WriteIntPtr(tableMemory,stateSlot,0);
            Check(InventoryRefused(moduleMemory,null),"unresolved inventory state function is unknown rather than closed");
            Marshal.WriteIntPtr(moduleMemory,Offset(uiModule,"VirtualTable"),1);
            Check(InventoryRefused(moduleMemory,null)&&InventoryRefused(1,null),"unreadable inventory module and vtable refused without native access");
            var visibilityApi=plugin.GetType("DalamudMCP.Tools.NativeUiVisibility")!;
            var readVisibility=visibilityApi.GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Static)!;
            bool? Visible(nint p)=>(bool?)readVisibility.Invoke(null,new object?[]{p,null});
            var visibleFlag=Convert.ToInt32(Enum.Parse(flagType,"Visible"));
            var vchild=Allocate(Size(nodeType));var vparent=Allocate(Size(nodeType));
            Marshal.WriteInt32(vchild,Offset(nodeType,"NodeFlags"),visibleFlag);
            Marshal.WriteInt32(vparent,Offset(nodeType,"NodeFlags"),visibleFlag);
            Marshal.WriteIntPtr(vchild,Offset(nodeType,"ParentNode"),vparent);
            Check(Visible(vchild)==true,"visible child under visible parent is effectively visible");
            Marshal.WriteInt32(vparent,Offset(nodeType,"NodeFlags"),0);
            Check(Visible(vchild)==false,"self-visible child under hidden panel is effectively hidden");
            Marshal.WriteIntPtr(vparent,Offset(nodeType,"ParentNode"),1);
            Check(Visible(vchild)==false,"known hidden ancestor stays hidden even if its own parent is unreadable");
            Marshal.WriteInt32(vparent,Offset(nodeType,"NodeFlags"),visibleFlag);
            Check(Visible(vchild)==null,"unreadable visible ancestry is unknown rather than visible");
            Marshal.WriteIntPtr(vparent,Offset(nodeType,"ParentNode"),vchild);
            Check(Visible(vchild)==null,"cyclic visible ancestry is unknown without looping");
            Check(Visible(0)==null&&Visible(1)==null,"null and unmapped visibility pointers are unknown");
            var chain=Enumerable.Range(0,65).Select(_=>Allocate(Size(nodeType))).ToArray();
            for(var i=0;i<chain.Length;i++){Marshal.WriteInt32(chain[i],Offset(nodeType,"NodeFlags"),visibleFlag);if(i+1<chain.Length)Marshal.WriteIntPtr(chain[i],Offset(nodeType,"ParentNode"),chain[i+1]);}
            Check(Visible(chain[1])==true&&Visible(chain[0])==null,"visibility accepts 64 ancestors and bounds longer chains");
            var combine=visibilityApi.GetMethod("Combine",BindingFlags.NonPublic|BindingFlags.Static)!;
            bool? Combined(bool? a,bool? b)=>(bool?)combine.Invoke(null,new object?[]{a,b});
            Check(Combined(false,null)==false&&Combined(null,false)==false&&Combined(true,null)==null&&Combined(true,true)==true,"scope visibility preserves hidden and unknown states");
            Marshal.WriteInt32(vchild,Offset(nodeType,"NodeId"),9001);
            Marshal.WriteIntPtr(vchild,Offset(nodeType,"ParentNode"),vparent);
            Marshal.WriteIntPtr(vparent,Offset(nodeType,"ParentNode"),0);
            Marshal.WriteInt32(vparent,Offset(nodeType,"NodeFlags"),0);
            var hiddenQuery=Query("{\"visibleOnly\":true}");
            walk.Invoke(null,new object?[]{Pointer.Box((void*)vchild,walk.GetParameters()[0].ParameterType),Pointer.Box(null,walk.GetParameters()[1].ParameterType),0,12,true,hiddenQuery,Array.Empty<uint>(),true});
            Check(Count(hiddenQuery)==0,"visibleOnly query excludes a self-visible child beneath a hidden panel");
            var rawHiddenQuery=Query();
            walk.Invoke(null,new object?[]{Pointer.Box((void*)vchild,walk.GetParameters()[0].ParameterType),Pointer.Box(null,walk.GetParameters()[1].ParameterType),0,12,true,rawHiddenQuery,Array.Empty<uint>(),true});
            var rawElements=Elements(rawHiddenQuery);var firstHidden=rawElements.GetType().GetProperty("Item",new[]{typeof(int)})!.GetValue(rawElements,new object[]{0})!;
            var fieldItem=firstHidden.GetType().GetProperty("Item",new[]{typeof(string)})!;
            Check(fieldItem.GetValue(firstHidden,new object[]{"visible"})!.ToString()=="False"&&fieldItem.GetValue(firstHidden,new object[]{"selfVisible"})!.ToString()=="True","full query distinguishes effective visibility from the local flag");
            Marshal.WriteInt32(vparent,Offset(nodeType,"NodeFlags"),visibleFlag);
            Marshal.WriteIntPtr(vparent,Offset(nodeType,"ParentNode"),1);
            var unknownQuery=Query("{\"visibleOnly\":true}");
            walk.Invoke(null,new object?[]{Pointer.Box((void*)vchild,walk.GetParameters()[0].ParameterType),Pointer.Box(null,walk.GetParameters()[1].ParameterType),0,12,true,unknownQuery,Array.Empty<uint>(),true});
            Check(Count(unknownQuery)==0&&(bool)queryType.GetProperty("ScanIncomplete",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(unknownQuery)!,"unknown ancestry is excluded and marks the query incomplete");
            Marshal.WriteIntPtr(vchild,Offset(nodeType,"ParentNode"),0);
            var detachedQuery=Query("{\"visibleOnly\":true}");
            walk.Invoke(null,new object?[]{Pointer.Box((void*)vchild,walk.GetParameters()[0].ParameterType),Pointer.Box(null,walk.GetParameters()[1].ParameterType),0,12,true,detachedQuery,new uint[]{42},false});
            Check(Count(detachedQuery)==0,"detached component subtree inherits hidden owner scope");
            var unknownScopeQuery=Query("{\"visibleOnly\":true}");
            walk.Invoke(null,new object?[]{Pointer.Box((void*)vchild,walk.GetParameters()[0].ParameterType),Pointer.Box(null,walk.GetParameters()[1].ParameterType),0,12,true,unknownScopeQuery,new uint[]{42},null});
            Check(Count(unknownScopeQuery)==0&&(bool)queryType.GetProperty("ScanIncomplete",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(unknownScopeQuery)!,"detached component subtree preserves unknown owner visibility");
            var textApi=plugin.GetType("DalamudMCP.Tools.TextInputTools")!;
            var readInput=textApi.GetMethod("TryReadInput",BindingFlags.NonPublic|BindingFlags.Static)!;
            bool ReadInput(nint p,nint owner,out string? value){object?[] a={p,owner,(nint)0,null};var ok=(bool)readInput.Invoke(null,a)!;value=(string?)a[3];return ok;}
            var textInput=Allocate(Size(T("AtkComponentTextInput")));
            Marshal.WriteIntPtr(compNode,Offset(compNodeType,"Component"),textInput);
            Marshal.WriteByte(textInput,uldOffset+Offset(uld,"BaseType"),Convert.ToByte(Enum.Parse(baseType,"Component")));
            Marshal.WriteIntPtr(textInput,uldOffset+Offset(uld,"Objects"),info);
            Marshal.WriteIntPtr(textInput,Offset(compType,"OwnerNode"),compNode);
            Marshal.WriteIntPtr(textInput,Offset(T("AtkComponentTextInput"),"OwnerAddon"),unit);
            Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"TextInput")));
            var nativeText=Marshal.StringToCoTaskMemUTF8("枫木");
            var stringOffset=Offset(T("AtkComponentTextInput"),"EvaluatedString")+Offset(utf,"StringPtr");
            try
            {
                Marshal.WriteIntPtr(textInput,stringOffset,nativeText);
                Check(ReadInput(compNode,unit,out var value)&&value=="枫木","native TextInput reads actual evaluated Chinese text");
                Check(!ReadInput(compNode,(nint)1,out _),"text input belonging to another addon refused");
                Marshal.WriteIntPtr(textInput,Offset(compType,"OwnerNode"),1);
                Check(!ReadInput(compNode,unit,out _),"text input with mismatched owner node refused");
                Marshal.WriteIntPtr(textInput,Offset(compType,"OwnerNode"),compNode);
                Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"NumericInput")));
                Check(!ReadInput(compNode,unit,out _),"numeric input cannot be cast to TextInput");
                Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"TextInput")));
                Marshal.WriteIntPtr(textInput,stringOffset,1);
                Check(!ReadInput(compNode,unit,out _),"invalid evaluated string pointer refused before native invocation");
                Marshal.WriteIntPtr(compNode,Offset(compNodeType,"Component"),1);
                Check(!ReadInput(compNode,unit,out _),"unreadable text component refused");
                Check(!ReadInput(1,unit,out _),"unmapped text node refused");
            }
            finally{Marshal.FreeCoTaskMem(nativeText);}
            var usable=textApi.GetMethod("IsUsable",BindingFlags.NonPublic|BindingFlags.Static)!;
            bool Usable(nint p)=>(bool)usable.Invoke(null,new object[]{p})!;
            Marshal.WriteIntPtr(compNode,Offset(nodeType,"ParentNode"),0);
            Check(Usable(compNode),"visible enabled control is usable");
            Marshal.WriteIntPtr(compNode,Offset(nodeType,"ParentNode"),compNode);
            Check(!Usable(compNode),"cyclic text input ancestry refused");
            Marshal.WriteIntPtr(compNode,Offset(nodeType,"ParentNode"),1);
            Check(!Usable(compNode),"unreadable text input ancestry refused");
            Marshal.WriteIntPtr(compNode,Offset(nodeType,"ParentNode"),0);
            Marshal.WriteInt32(compNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible")));
            Check(!Usable(compNode),"disabled text input refused");
            Marshal.WriteInt32(compNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
            Check(!Usable(compNode),"hidden text input refused");
            Marshal.WriteInt32(compNode,Offset(nodeType,"NodeFlags"),Convert.ToInt32(Enum.Parse(flagType,"Visible"))|Convert.ToInt32(Enum.Parse(flagType,"Enabled")));
            var plain=textApi.GetMethod("PlainText",BindingFlags.NonPublic|BindingFlags.Static)!;
            object JsonArg(string input)=>parse.Invoke(null,new[]{input})!;
            string Plain(object a)=>(string)plain.Invoke(null,new object[]{a,"text"})!;
            bool RejectPlain(object a){try{Plain(a);return false;}catch(TargetInvocationException e){return e.InnerException?.GetType().Name=="ToolException";}}
            object TextArg(string text){var a=JsonArg("{}");jtype.GetProperty("Item",new[]{typeof(string)})!.SetValue(a,Activator.CreateInstance(json.GetType("Newtonsoft.Json.Linq.JValue")!,new object[]{text}),new object[]{"text"});return a;}
            Check(Plain(TextArg(""))=="","empty text explicitly clears native input");
            Check(Plain(TextArg(new string('木',85))).Length==85,"255 UTF8 bytes of Chinese accepted");
            Check(RejectPlain(TextArg(new string('木',86))),"258 UTF8 bytes of Chinese refused");
            Check(Plain(TextArg(new string('a',256))).Length==256,"256 ASCII bytes accepted");
            Check(RejectPlain(TextArg(new string('a',257))),"oversized ASCII text refused");
            Check(RejectPlain(TextArg("a\0b"))&&RejectPlain(TextArg("a\nb"))&&RejectPlain(TextArg("\u0002")),"NUL newline and SeString control payloads refused");
            Check(RejectPlain(TextArg("\u2028"))&&RejectPlain(TextArg("\u2029")),"Unicode line and paragraph separators refused");
            Check(RejectPlain(TextArg("\uD800")),"invalid Unicode surrogate refused");
            Check(RejectPlain(JsonArg("{\"text\":123}"))&&RejectPlain(JsonArg("{}")),"non-string and missing native text refused");
            var checkboxApi=plugin.GetType("DalamudMCP.Tools.CheckboxTools")!;
            var readCheckbox=checkboxApi.GetMethod("TryReadCheckbox",BindingFlags.NonPublic|BindingFlags.Static)!;
            bool ReadCheckbox(nint pointer,out bool checkedState){object?[] values={pointer,(nint)0,false};var result=(bool)readCheckbox.Invoke(null,values)!;checkedState=(bool)values[2]!;return result;}
            var checkbox=Allocate(Size(T("AtkComponentCheckBox")));
            Marshal.WriteIntPtr(compNode,Offset(compNodeType,"Component"),checkbox);
            Marshal.WriteByte(checkbox,uldOffset+Offset(uld,"BaseType"),Convert.ToByte(Enum.Parse(baseType,"Component")));
            Marshal.WriteIntPtr(checkbox,uldOffset+Offset(uld,"Objects"),info);
            Marshal.WriteIntPtr(checkbox,Offset(compType,"OwnerNode"),compNode);
            Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"CheckBox")));
            Check(ReadCheckbox(compNode,out var checkedState)&&!checkedState,"unchecked SDK checkbox read without native invocation");
            Marshal.WriteInt32(checkbox,Offset(T("AtkComponentButton"),"Flags"),1<<18);
            Check(ReadCheckbox(compNode,out checkedState)&&checkedState,"checked state follows installed SDK button flag");
            Marshal.WriteIntPtr(checkbox,Offset(compType,"OwnerNode"),1);
            Check(!ReadCheckbox(compNode,out _),"checkbox with mismatched owner refused");
            Marshal.WriteIntPtr(checkbox,Offset(compType,"OwnerNode"),compNode);
            Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"Button")));
            Check(!ReadCheckbox(compNode,out _),"ordinary button cannot become checkbox by cast");
            Marshal.WriteByte(info,Offset(componentInfo,"ComponentType"),Convert.ToByte(Enum.Parse(kind,"CheckBox")));
            Marshal.WriteIntPtr(compNode,Offset(compNodeType,"Component"),1);
            Check(!ReadCheckbox(compNode,out _),"unreadable checkbox component refused");
            Check(!ReadCheckbox(1,out _),"unmapped checkbox node refused");
            Marshal.WriteIntPtr(compNode,Offset(compNodeType,"Component"),checkbox);
            var findCheckbox=checkboxApi.GetMethod("Find",BindingFlags.NonPublic|BindingFlags.Static)!;
            nint FindCheckbox(uint id)=>(nint)Pointer.Unbox(findCheckbox.Invoke(null,new object?[]{Marshal.PtrToStructure(unit+unitUld,uld),id})!);
            Marshal.WriteInt32(compNode,Offset(nodeType,"NodeId"),3);
            Check(FindCheckbox(3)==compNode&&FindCheckbox(4)==0,"checkbox node search uses exact scoped ULD ids");
            Marshal.WriteInt16(unit,unitUld+Offset(uld,"NodeListCount"),4097);
            Check(FindCheckbox(3)==0,"oversized checkbox ULD array refused");
            Marshal.WriteInt16(unit,unitUld+Offset(uld,"NodeListCount"),1);
            Marshal.WriteIntPtr(unit,unitUld+Offset(uld,"NodeList"),1);
            Check(FindCheckbox(3)==0,"unmapped checkbox ULD array refused");
            var repeated=Allocate(16);Marshal.WriteIntPtr(repeated,compNode);Marshal.WriteIntPtr(repeated,8,compNode);
            Marshal.WriteIntPtr(unit,unitUld+Offset(uld,"NodeList"),repeated);
            Marshal.WriteInt16(unit,unitUld+Offset(uld,"NodeListCount"),2);
            Check(FindCheckbox(3)==0,"ambiguous checkbox node ids refused");
            var boolean=checkboxApi.GetMethod("StrictBoolean",BindingFlags.NonPublic|BindingFlags.Static)!;
            bool Bool(string input)=> (bool)boolean.Invoke(null,new object?[]{parse.Invoke(null,new[]{input}),"checked",null})!;
            Check(Bool("{\"checked\":true}")&&!Bool("{\"checked\":false}"),"checkbox accepts native JSON booleans");
            foreach(var input in new[]{"{}","{\"checked\":null}","{\"checked\":1}","{\"checked\":\"false\"}"}){
                var refused=false;try{Bool(input);}catch(TargetInvocationException e){refused=e.InnerException?.GetType().Name=="ToolException";}
                Check(refused,"checkbox missing/coerced boolean refused: "+input);
            }
            // Child IDs resolve by their discovered ULD path, never by a global fallback.
            var probe=plugin.GetType("DalamudMCP.Tools.AddonProbeTools")!;
            var findNode=probe.GetMethod("FindNode",BindingFlags.NonPublic|BindingFlags.Static)!;
            nint Resolve(uint id,uint[] path)=>(nint)Pointer.Unbox(findNode.Invoke(null,new object?[]{Pointer.Box((void*)unit,findNode.GetParameters()[0].ParameterType),id,null,path})!);
            Marshal.WriteIntPtr(unit,unitUld+Offset(uld,"NodeList"),nodeArray);
            Marshal.WriteInt16(unit,unitUld+Offset(uld,"NodeListCount"),1);
            Marshal.WriteInt32(node,Offset(nodeType,"NodeId"),2);
            var children=Allocate(8);Marshal.WriteIntPtr(children,node);
            Marshal.WriteIntPtr(checkbox,uldOffset+Offset(uld,"NodeList"),children);
            Marshal.WriteInt16(checkbox,uldOffset+Offset(uld,"NodeListCount"),1);
            Check(Resolve(3,Array.Empty<uint>())==compNode&&Resolve(2,new uint[]{3})==node,"scoped resolver uses exact top-level and component ULD arrays");
            var innerNode=Allocate(Size(compNodeType));var inner=Allocate(Size(compType));
            Marshal.WriteInt16(innerNode,Offset(nodeType,"Type"),1000);
            Marshal.WriteInt32(innerNode,Offset(nodeType,"NodeId"),5);
            Marshal.WriteIntPtr(innerNode,Offset(compNodeType,"Component"),inner);
            Marshal.WriteIntPtr(inner,Offset(compType,"OwnerNode"),innerNode);
            var innerChildren=Allocate(8);Marshal.WriteIntPtr(innerChildren,node);
            Marshal.WriteIntPtr(inner,uldOffset+Offset(uld,"NodeList"),innerChildren);
            Marshal.WriteInt16(inner,uldOffset+Offset(uld,"NodeListCount"),1);
            Marshal.WriteIntPtr(children,innerNode);
            Check(Resolve(2,new uint[]{3,5})==node&&Resolve(2,new uint[]{3})==0,"nested component path prevents a same-id fallback into another scope");
            var scopedQuery=Query("{\"allNodes\":true,\"detail\":\"compact\"}");
            walk.Invoke(null,new object?[]{Pointer.Box((void*)compNode,walk.GetParameters()[0].ParameterType),Pointer.Box((void*)unit,walk.GetParameters()[1].ParameterType),0,12,true,scopedQuery,Array.Empty<uint>(),true});
            Check(Elements(scopedQuery).ToString()!.Replace(" ","").Replace("\r","").Replace("\n","").Contains("\"componentPath\":[3,5]"),"native discovery preserves the full nested component path");
            var limitedQuery=Query();
            walk.Invoke(null,new object?[]{Pointer.Box((void*)compNode,walk.GetParameters()[0].ParameterType),Pointer.Box((void*)unit,walk.GetParameters()[1].ParameterType),0,0,true,limitedQuery,Array.Empty<uint>(),true});
            Check((bool)queryType.GetProperty("ScanIncomplete",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(limitedQuery)!&&Count(limitedQuery)==1,"depth-limited native traversal explicitly reports incomplete coverage");
            Marshal.WriteIntPtr(inner,Offset(compType,"OwnerNode"),1);
            Check(Resolve(2,new uint[]{3,5})==0,"component path refuses mismatched native ownership");
            Marshal.WriteIntPtr(inner,Offset(compType,"OwnerNode"),innerNode);
            var duplicated=Allocate(16);Marshal.WriteIntPtr(duplicated,node);Marshal.WriteIntPtr(duplicated,8,node);
            Marshal.WriteIntPtr(inner,uldOffset+Offset(uld,"NodeList"),duplicated);
            Marshal.WriteInt16(inner,uldOffset+Offset(uld,"NodeListCount"),2);
            Check(Resolve(2,new uint[]{3,5})==0,"component path refuses duplicate IDs within one scope");
            Marshal.WriteIntPtr(inner,uldOffset+Offset(uld,"NodeList"),innerChildren);
            Marshal.WriteInt16(inner,uldOffset+Offset(uld,"NodeListCount"),1);
            Marshal.WriteIntPtr(innerChildren,compNode);
            Check(Resolve(2,new uint[]{3,5,3})==0,"component path refuses cyclic native ownership traversal");
            Marshal.WriteIntPtr(innerChildren,node);
            var pathMethod=probe.GetMethod("ReadComponentPath",BindingFlags.NonPublic|BindingFlags.Static)!;
            foreach(var input in new[]{"{\"componentPath\":[-1]}","{\"componentPath\":[\"3\"]}","{\"componentPath\":[4294967296]}","{\"componentPath\":null}","{\"componentPath\":[],\"componentId\":3}"}){
                var refused=false;try{pathMethod.Invoke(null,new[]{parse.Invoke(null,new[]{input})});}catch(TargetInvocationException e){refused=e.InnerException?.GetType().Name=="ToolException";}
                Check(refused,"malformed/conflicting component path refused: "+input);
            }
            var tooDeep="{\"componentPath\":["+string.Join(',',Enumerable.Repeat("3",41))+"]}";
            var pathRefused=false;try{pathMethod.Invoke(null,new[]{parse.Invoke(null,new[]{tooDeep})});}catch(TargetInvocationException e){pathRefused=e.InnerException?.GetType().Name=="ToolException";}
            Check(pathRefused,"component path length is bounded before native traversal");
            var questManagerType=fcs.GetType("FFXIVClientStructs.FFXIV.Client.Game.QuestManager")!;
            var managerMemory=Allocate(Size(questManagerType));
            var repType=fcs.GetType("FFXIVClientStructs.FFXIV.Application.Network.WorkDefinitions.BeastReputationWork")!;
            var repOffset=Offset(questManagerType,"_beastReputation");
            Marshal.WriteByte(managerMemory,repOffset+Offset(repType,"Rank"),4);
            Marshal.WriteInt16(managerMemory,repOffset+Offset(repType,"Value"),123);
            var managerBox=Marshal.PtrToStructure(managerMemory,questManagerType)!;
            var sdkRep=questManagerType.GetMethod("GetBeastReputationById")!;
            var reputationPtr=(nint)Pointer.Unbox(sdkRep.Invoke(managerBox,new object[]{1U})!);
            Check(Marshal.ReadByte(reputationPtr,Offset(repType,"Rank"))==4&&Marshal.ReadInt16(reputationPtr,Offset(repType,"Value"))==123,"installed SDK reputation accessor resolves the correct synthetic work record");
            var allowanceMethod=plugin.GetType("DalamudMCP.Tools.TribalQuestTools")!.GetMethod("ReadAllowance",BindingFlags.NonPublic|BindingFlags.Static)!;
            object?[] allowanceArgs={Pointer.Box((void*)managerMemory,allowanceMethod.GetParameters()[0].ParameterType),null};
            var allowance=allowanceMethod.Invoke(null,allowanceArgs);
            Check(allowance==null&&((string?)allowanceArgs[1])?.Contains("GetBeastTribeAllowance")==true,"unresolved SDK allowance function returns unknown with its reason, never a fabricated quota");
            GC.KeepAlive(managerBox);
            var tableType=Assembly.LoadFrom(Path.Combine(sdk,"Dalamud.dll")).GetType("Dalamud.Game.Addon.Lifecycle.AddonVirtualTable")!;
            var table=System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(tableType);
            var tableFlags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
            void SetPointer(string name,nint pointer){var field=tableType.GetField(name,tableFlags)!;field.SetValue(table,Pointer.Box((void*)pointer,field.FieldType));}
            var ownerFieldName=tableType.GetField("atkUnitBase",tableFlags)!=null?"atkUnitBase":"<AtkUnitBase>k__BackingField";
            var modified=Allocate(32);var original=Allocate(32);
            SetPointer(ownerFieldName,unit);SetPointer("<ModifiedVirtualTable>k__BackingField",modified);SetPointer("<OriginalVirtualTable>k__BackingField",original);
            var dispatch=plugin.GetType("DalamudMCP.Tools.AddonDispatchTools")!.GetMethod("FindOriginal",BindingFlags.NonPublic|BindingFlags.Static)!;
            nint FindOriginal(System.Collections.IEnumerable entries,nint owner,nint current)=>(nint)dispatch.Invoke(null,new object?[]{entries,owner,current})!;
            Check(FindOriginal(new object?[]{null,"unsupported",table},unit,modified)==original,"original dispatch uses exact SDK table and matching owner/current table");
            Check(FindOriginal(new[]{table},(nint)1,modified)==0,"unrelated addon lifecycle table refused");
            Check(FindOriginal(new[]{table},unit,(nint)1)==0,"stale or replaced modified vtable refused");
            Check(FindOriginal(Array.Empty<object>(),unit,modified)==0,"empty lifecycle registry returns unavailable");
            var many=Enumerable.Repeat<object?>(null,1025).ToArray();many[1024]=table;
            Check(FindOriginal(many,unit,modified)==0,"lifecycle table search bounded to 1024 entries");
            many[1023]=table;Check(FindOriginal(many,unit,modified)==original,"last in-budget lifecycle table is discoverable");
            SetPointer("<OriginalVirtualTable>k__BackingField",0);
            Check(FindOriginal(new[]{table},unit,modified)==0,"missing original table returns unavailable without native invocation");
        }
        finally{foreach(var p in allocations)Marshal.FreeHGlobal(p);}
        var page=VirtualAlloc(0,4096,0x3000,0x04);
        if(page==0)throw new Exception("VirtualAlloc failed");
        try
        {
            Marshal.WriteInt64(page,123456789);
            Check(MemoryProbe.TryReadStruct<ulong>((ulong)page,out _)==123456789,"complete native scalar read succeeds");
            Check(MemoryProbe.TryReadStruct<ulong>((ulong)page+4092,out var error)==null&&error!.Contains("incomplete"),"partial page-end struct refused before unmarshalling");
            Check(MemoryProbe.TryReadStruct<ulong>(1,out _)==null,"unmapped native struct refused");
            Check(MemoryProbe.TryReadValue<ulong>((ulong)page,out var val,out var valErr)&&val==123456789&&valErr==null,"zero-alloc TryReadValue succeeds");
            Check(!MemoryProbe.TryReadValue<ulong>((ulong)page+4092,out _,out valErr)&&valErr!=null&&valErr.Contains("incomplete"),"zero-alloc TryReadValue refuses partial page-end struct with incomplete");
            Check(!MemoryProbe.TryReadValue<ulong>(1,out _,out _),"zero-alloc TryReadValue refuses unmapped address");
        }
        finally{VirtualFree(page,0,0x8000);}
        Console.WriteLine($"{checks}/{checks} checks passed");return 0;
    }
}
