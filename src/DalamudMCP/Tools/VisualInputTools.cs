using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Buffers.Binary;
using System.Threading.Tasks;
using System.Threading;
using DalamudMCP.Mcp;
using DalamudMCP.Runtime;
using Newtonsoft.Json.Linq;

namespace DalamudMCP.Tools;

/// <summary>Independent screenshots and screenshot-relative plugin input using the existing owned-input scheduler.</summary>
internal static class VisualInputTools
{
    private sealed record Frame(byte[] Rgba,int Width,int Height,int SourceWidth,int SourceHeight,double X,double Y,double ExtentWidth,double ExtentHeight,
        ScreenshotViewport? Viewport,DateTime Captured);
    internal static void Register(ToolRegistry registry,GameServices svc,ScreenshotTools screenshots,CancellationToken lifetime)
    {
        var sync = new object();
        var frames = new Dictionary<string, Frame>();
        var frameOrder = new Queue<string>();
        long next = 0;
        Frame Lookup(string id)
        {
            lock(sync)return frames.TryGetValue(id,out var frame)&&DateTime.UtcNow-frame.Captured<TimeSpan.FromSeconds(60)?frame:throw new ToolException("Screenshot reference expired or belongs to a previous MCP instance");
        }
        registry.AddAsync("capture","Capture and crop game pixels","Capture the restored game window (including plugin UI) via Windows Graphics Capture, save/cache-fallback screenshots, or crop a cached screenshot reference (4 images, 64 MiB, 60s). Use read_addon_text for native UI text.",
            Json.SchemaWithEnum("area",new[]{"client","window"},"client (default) or window.",false,
                ("screenshot","string","Optional cached screenshot reference",false),
                ("region","object","Integer x,y,width,height in image pixels",false),
                ("maxDimension","integer","256..3840, default 1600 (1920 with save/window options)",false),
                ("save","boolean","Save PNG to captures folder (default false)",false),
                ("ttlSeconds","integer","Saved-file TTL, 60-86400s (default 600)",false),
                ("includeDalamudUi","boolean","Must be true (already composed)",false),
                ("timeoutMs","integer","Deadline, 100-10000ms (default 3000)",false),
                ("allowCached","boolean","Fallback to cached image on failure (default false)",false),
                ("maxCacheAgeMs","integer","Max cache age, 0-60000ms (default 15000)",false),
                ("includeImage","boolean","Include PNG (default true; false needs save=true)",false),
                ("imageContent","boolean","Native image content (default true)",false)),async args=>
            {
                var hasMaxDim = args["maxDimension"] is not null;
                if (hasMaxDim) _ = RuntimeCatalog.Int(args, "maxDimension", 256, 3840, 1600);
                var area = args["area"] is null ? null
                    : args["area"]!.Type == JTokenType.String ? args.Value<string>("area")!.Trim().ToLowerInvariant()
                    : throw new ToolException("area must be a string");
                if (area is not null && area.Length > 0 && area is not ("client" or "window"))
                    throw new ToolException("area must be client or window");
                var useScreenshotOptions =
                    area == "window" ||
                    args["save"]?.Type == JTokenType.Boolean && args.Value<bool>("save") ||
                    args["includeImage"]?.Type == JTokenType.Boolean && !args.Value<bool>("includeImage") ||
                    args["imageContent"]?.Type == JTokenType.Boolean && !args.Value<bool>("imageContent") ||
                    args["allowCached"]?.Type == JTokenType.Boolean && args.Value<bool>("allowCached") ||
                    args["timeoutMs"] is not null ||
                    args["maxCacheAgeMs"] is not null ||
                    args["includeDalamudUi"] is not null ||
                    args["ttlSeconds"] is not null;
                if (useScreenshotOptions)
                {
                    if (args["screenshot"] is not null || args["region"] is not null)
                        throw new ToolException("screenshot/region cannot be combined with save/window/cache capture options");
                    return await screenshots.CaptureAsync(args).ConfigureAwait(false);
                }

                Frame frame;
                if(args.Value<string>("screenshot") is {} id)frame=Lookup(id);
                else
                {
                    var shot=(await screenshots.GetClientFrameAsync(RuntimeCatalog.Int(args,"maxDimension",256,3840,1600)).ConfigureAwait(false)).Frame;
                    frame=new Frame(DecodeOwnPng(shot.Png,shot.Width,shot.Height),shot.Width,shot.Height,shot.SourceWidth,shot.SourceHeight,
                        0,0,shot.SourceWidth,shot.SourceHeight,shot.Viewport,shot.CapturedAtUtc.UtcDateTime);
                }
                if(args["region"] is { Type: not JTokenType.Null } regionTok)
                {
                    if (regionTok is not JObject region)
                        throw new ToolException("region must be an object with integer x, y, width, height");
                    var x=RuntimeCatalog.Int(region,"x",0,frame.Width-1,0);var y=RuntimeCatalog.Int(region,"y",0,frame.Height-1,0);
                    var w=RuntimeCatalog.Int(region,"width",1,frame.Width-x,frame.Width-x);var h=RuntimeCatalog.Int(region,"height",1,frame.Height-y,frame.Height-y);
                    var rgba=new byte[checked(w*h*4)];for(var row=0;row<h;row++)frame.Rgba.AsSpan(((y+row)*frame.Width+x)*4,w*4).CopyTo(rgba.AsSpan(row*w*4));
                    frame=frame with{Rgba=rgba,Width=w,Height=h,X=frame.X+x*frame.ExtentWidth/frame.Width,Y=frame.Y+y*frame.ExtentHeight/frame.Height,ExtentWidth=w*frame.ExtentWidth/frame.Width,ExtentHeight=h*frame.ExtentHeight/frame.Height};
                }
                var reference="shot-"+System.Threading.Interlocked.Increment(ref next);
                lock(sync)
                {
                    foreach(var expired in frames.Where(p=>DateTime.UtcNow-p.Value.Captured>TimeSpan.FromSeconds(60)).Select(p=>p.Key).ToArray())frames.Remove(expired);
                    while(frames.Count>=4||frames.Values.Sum(f=>(long)f.Rgba.Length)+frame.Rgba.Length>64*1024*1024)
                    {
                        if(frames.Count==0)throw new ToolException("Image exceeds screenshot cache budget");
                        while(frameOrder.Count>0&&!frames.Remove(frameOrder.Dequeue())) { }
                        if(frameOrder.Count==0&&frames.Count>0)frames.Remove(frames.Keys.First());
                    }
                    frames.Add(reference,frame);
                    frameOrder.Enqueue(reference);
                }
                return new McpPngResult(new{ screenshot=reference,width=frame.Width,height=frame.Height,sourceWidth=frame.SourceWidth,sourceHeight=frame.SourceHeight,capturedAtUtc=frame.Captured,cached=args["screenshot"] is not null,region=new{x=frame.X,y=frame.Y,width=frame.ExtentWidth,height=frame.ExtentHeight},backend=WindowCaptureProcess.Backend,independent=true,inputMappingAvailable=frame.Viewport is not null},ScreenshotPixels.EncodePng(frame.Rgba,frame.Width,frame.Height));
            });
        var actionSchema=new JObject{["type"]="array",["minItems"]=1,["maxItems"]=32,["items"]=new JObject{["type"]="object",["properties"]=new JObject{
            ["action"]=new JObject{["type"]="string",["enum"]=new JArray("move","click","double_click","drag","scroll","key","text","wait")},
            ["x"]=new JObject{["type"]="number"},["y"]=new JObject{["type"]="number"},["endX"]=new JObject{["type"]="number"},["endY"]=new JObject{["type"]="number"},
            ["button"]=new JObject{["type"]="integer",["minimum"]=0,["maximum"]=2},["frames"]=new JObject{["type"]="integer",["minimum"]=2,["maximum"]=120},
            ["key"]=new JObject{["type"]="string"},["ctrl"]=new JObject{["type"]="boolean"},["shift"]=new JObject{["type"]="boolean"},["alt"]=new JObject{["type"]="boolean"},["text"]=new JObject{["type"]="string"},["wheel"]=new JObject{["type"]="number"}},["required"]=new JArray("action")}};
        var schema=Json.SchemaWithEnum("action",new[]{"Play","Command"},"Operation",true,("target","string","Dear ImGui plugin UI only; defaults to plugin",false),("screenshot","string","Optional capture reference for image-pixel coordinates; at most 15 seconds old",false),("actions","array","Structured Dear ImGui actions",false),("command","string","Exact discovered slash command",false),("expectedWindow","string","Exact observed plugin window guard",false));
        ((JObject)schema["properties"]!)["actions"]=actionSchema;
        schema["properties"]!["target"]!["enum"] = new JArray("plugin");
        registry.AddAsync("input","Play structured plugin input","Dear ImGui only (Play) or exact slash command (Command). Preempted by user input; screenshot references map pixels to viewport (max 15s old). For native game UI, use callbacks or typed adapters.",schema,async args=>
        {
            lifetime.ThrowIfCancellationRequested();
            if (args["target"] is { } target && (target.Type != JTokenType.String || target.Value<string>() != "plugin"))
                throw new ToolException("input only targets Dear ImGui (target=plugin). For native game UI, discover the addon with list_loaded_addons and use a supported native operation or a verified fire_addon_callback contract. Add an adapter if the action is unsupported.");
            if(args.Value<string>("action")=="Command")
            {
                var cmd=args.Value<string>("command")??throw new ToolException("command required");
                return await FrameworkWorkflow.Frame(svc.Framework, () =>
                {
                    if (!svc.Config.AllowMutatingTools) throw new ToolException("mutation access is closed");
                    return registry.Find("slash_command")!.Handler!(new JObject{["command"]=cmd});
                }, lifetime).ConfigureAwait(false);
            }
            if(args.Value<string>("action")!="Play")throw new ToolException("Unknown input action");
            if(args["actions"] is not JArray actions||actions.Count is <1 or >32||actions.Any(a=>a is not JObject))throw new ToolException("actions must contain 1..32 objects");
            var copy=(JArray)actions.DeepClone();
            if(args.Value<string>("screenshot") is {} id)
            {
                var frame=Lookup(id);
                if(DateTime.UtcNow-frame.Captured>TimeSpan.FromSeconds(15)||frame.Viewport is not {} view||!ReferenceEquals(view,screenshots.Viewport))
                    throw new ToolException("Screenshot is stale or its plugin viewport mapping is unavailable; capture again after the viewport settles");
                foreach(var step in copy.OfType<JObject>())foreach(var pair in new[]{("x","y"),("endX","endY")})
                {
                    if(step[pair.Item1] is null&&step[pair.Item2] is null)continue;
                    if(step[pair.Item1] is null||step[pair.Item2] is null)throw new ToolException("Both coordinates are required");
                    var x=step.Value<double>(pair.Item1);var y=step.Value<double>(pair.Item2);
                    if(!double.IsFinite(x)||!double.IsFinite(y)||x<0||x>=frame.Width||y<0||y>=frame.Height)throw new ToolException("Input lies outside referenced screenshot");
                    step[pair.Item1]=view.X+(frame.X+x*frame.ExtentWidth/frame.Width)/frame.SourceWidth*view.Width;
                    step[pair.Item2]=view.Y+(frame.Y+y*frame.ExtentHeight/frame.Height)/frame.SourceHeight*view.Height;
                }
            }
            return await ImGuiInputTools.PlayBatchAsync(copy,args.Value<string>("expectedWindow")).ConfigureAwait(false);
        },true);
    }
    // Only decodes PNGs emitted by ScreenshotPixels: RGBA8, noninterlaced, Sub-filtered rows.
    internal static byte[] DecodeOwnPng(byte[] png,int width,int height)
    {
        if(width<1||height<1||(long)width*height>14745600)throw new ToolException("PNG dimensions exceed budget");
        using var compressed=new MemoryStream();
        for(var offset=8;offset+12<=png.Length;)
        {
            var length=BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(offset,4));if(length<0||length>png.Length-offset-12)throw new ToolException("Invalid cached PNG");
            if(png.AsSpan(offset+4,4).SequenceEqual("IDAT"u8))compressed.Write(png,offset+8,length);offset+=length+12;
        }
        compressed.Position=0;using var zlib=new ZLibStream(compressed,CompressionMode.Decompress);var rgba=new byte[checked(width*height*4)];var row=new byte[checked(width*4+1)];
        for(var y=0;y<height;y++){zlib.ReadExactly(row);if(row[0]!=1)throw new ToolException("Unsupported cached PNG filter");for(var x=0;x<width*4;x++)rgba[y*width*4+x]=unchecked((byte)(row[x+1]+(x<4?0:rgba[y*width*4+x-4])));}
        return rgba;
    }
}
