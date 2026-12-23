using Devices;
using System.Net;
using System.Text.Json;

if(args is ["--file-cost"]){await FileCost.Run();return;}
if(args is [] or ["--device-trust"])await DeviceTrust.Run();
if(args is ["--device-trust"])return;
if(args is [] or ["--receive-folders"])await ReceiveFolderTests.Run();
if(args is ["--receive-folders"])return;
if(args is ["--drag-crash"]){await FileCrash.Drops();return;}
if(args is [] or ["--directory-identity"])DirectoryTrial.Run();
if(args is ["--directory-identity"])return;
if(args is [] or ["--file-drag"] or ["--drag-route"])DragRouteTests.Run();
if(args is ["--drag-route"])return;
if(args is [])await GroupDrag.Run(smoke:true);
if(args is ["--group-drag-stress"]){await GroupDrag.Run(stress:true);return;}
if(args is ["--group-drag"]){await GroupDrag.Run();return;}
if(args is [])await CrossDrag.Run(smoke:true);
if(args is ["--file-drag"]){await CrossDrag.Run();return;}
if(args is []){FileCrash.Storage();FileCrash.GroupStorage();}
if(args is ["--file-worker",var filePort]){await FileCrash.Child(int.Parse(filePort));return;}
if(args is ["--group-crash"]){await FileCrash.Groups();return;}
if(args is ["--file-crash"]){await FileCrash.Run();return;}
if(args is ["--recovery-child",var folderName,var localPort,var targetPort]){
    await Recovery.Child(folderName,int.Parse(localPort),int.Parse(targetPort)); return;
}
if(args is ["--recovery",var cycles,var restarts,var idleSeconds]){
    await Recovery.Run(int.Parse(cycles),int.Parse(restarts),int.Parse(idleSeconds)); return;
}
if(args is [])await RetryFiles.Run(smoke:true);
if(args is ["--retry-files"]){await RetryFiles.Run();return;}
if(args is ["--retry-expiry"]){await RetryFiles.Run(true);return;}
if(args is [] or ["--file-progress"])FileProgress.Measurement();
if(args is ["--file-progress"]){await FileProgress.Run();return;}
if(args is ["--group-expiry"]){await GroupPaste.Run(true);return;}
if(args is [] or ["--group-paste"])await GroupPaste.Run();
if(args is ["--group-paste"])return;
if(args is ["--group-stress"]){await FileGroups.Stress();return;}
if(args is ["--storage"]){FileGroups.Storage();return;}
if(args is [] or ["--file-groups"])await FileGroups.Run();
if(args is ["--file-groups"])return;
if(args is ["--native-paste"]){await NativePaste.Run();return;}
if(args is ["--transfer-budget"]){BusyLink.Budgets();return;}
if(args is ["--mixed-stop"]){await BusyLink.Interrupt();return;}
if(args is ["--mixed-load"]){await BusyLink.Run();return;}
if(args is ["--mixed-load",var limit,var jitter,var transfer]){
    await BusyLink.Run(int.Parse(limit),int.Parse(jitter),int.Parse(transfer));return;
}
if(args is ["--mixed-load",var speed,var variance,var kib,var waitForFile]){
    await BusyLink.Run(int.Parse(speed),int.Parse(variance),int.Parse(kib),int.Parse(waitForFile));return;
}
if(args is ["--mixed-load",..])throw new ArgumentException("--mixed-load [KiB/s jitter_ms file_KiB [wait_ms]]");
if(args is [] or ["--poll-rounds"])LinkFaults.PollHeaders();
if(args is [] or ["--poll-rounds"])await RoundHeaderTrial.Run();
if(args is ["--poll-rounds"]){await LinkFaults.Run(true);return;}
if(args is ["--link-faults"]){await LinkFaults.Run();return;}
if(args is ["--slow-clipboard"]){await SlowClipboard.Run();return;}
if(args is [] or ["--file-paste"])await FilePaste.Run();
if(args is ["--file-paste"])return;
if(args is [] or ["--scene-picture"])await ScenePicture.Run();
if(args is ["--scene-picture"])return;
ViewOnlyPreference.Run();
SlowClipboard.HeaderBudget();
BusyLink.Budgets();
if(args is ["--view-only"]){ await TwinPicture.Run(); return; }
await SamePlatform.Run();
await TwinPicture.Run();
if(args is ["--same-platform"]) return;
if (Link.CaptureDelay(12,false)!=22 || Link.CaptureDelay(100,false)!=0 || Link.CaptureDelay(100,true)!=33 ||
    Link.PictureBudget(200000,0,true,2,2)!=131072 || Link.PictureBudget(200000,0,true,2,1)!=65536 ||
    Link.PictureBudget(200000,0,true,2,-1)!=0 || Link.PictureBudget(200000,0,true,-1,0)!=65536 ||
    Link.PictureBudget(200000,0,false,-1,0)!=200000 || Link.PictureBudget(200000,131072,true,2,2)!=68928)
    throw new Exception("picture pacing or negotiated block count");
Console.WriteLine("PASS frame pacing, busy clipboard, shared burst limit and old peer fallback");
var probeFrame=new byte[1024*1024];
new Random(9).NextBytes(probeFrame);
foreach(int budget in new[]{Link.PictureBudget(probeFrame.Length,0,false),Link.PictureBudget(probeFrame.Length,0,true)})
{
    using var channel=new SlowStream();
    var output=new byte[probeFrame.Length];
    long longest=0;
    for(int offset=0;offset<probeFrame.Length;offset+=budget)
    {
        channel.SetLength(0);
        var timer=System.Diagnostics.Stopwatch.StartNew();
        await Link.WriteBlocks(channel,probeFrame.AsMemory(offset,budget),true,()=>true,default);
        channel.WriteByte(42);
        channel.Position=0;
        if(!await Link.ReadBlocks(channel,output.AsMemory(offset,budget),true,default) || channel.ReadByte()!=42)
            throw new Exception("lost control boundary");
        longest=Math.Max(longest,timer.ElapsedMilliseconds);
    }
    if(!probeFrame.SequenceEqual(output)) throw new Exception("picture corruption");
    Console.WriteLine($"PASS simulated 512 KiB/s + 10 ms per block, budget={budget}, max control wait={longest} ms");
}

if(Link.PictureBudget(96000,65536,true)!=30464 || Link.PictureBudget(96000,0,true)!=65536 ||
    Link.PictureBudget(96000,0,false)!=96000) throw new Exception("frame budget");
foreach(int offset in new[]{-1,96000,int.MaxValue})
{
    try { Link.PictureBudget(96000,offset,true); throw new Exception("bad offset accepted"); }
    catch(InvalidDataException) {}
}

string[] wpfImage = ["Bitmap","System.Drawing.Bitmap","System.Windows.Media.Imaging.BitmapSource"];
if (!ClipboardFormats.TryClassify(wpfImage, out var isImage) || !isImage ||
    ClipboardFormats.TryClassify(wpfImage[1..], out _) ||
    !ClipboardFormats.TryClassify(["UnicodeText",wpfImage[1]], out _) ||
    ClipboardFormats.TryClassify(["PrivateEditorOnly"],out _) ||
    ClipboardFormats.TryClassify(["UnicodeText","FileGroupDescriptorW"],out _) ||
    ClipboardFormats.TryClassify(["UnicodeText","PasswordManager"],out _) ||
    !ClipboardFormats.TryClassify(["UnicodeText","Vendor.unknown","HTML Format"],out _) ||
    ClipboardFormats.TryClassify([..wpfImage,"ExcludeClipboardContentFromMonitorProcessing"], out _) ||
    ClipboardFormats.TryClassify([..wpfImage,"FileDrop"], out _) ||
    !ClipboardFormats.TryClassify([..wpfImage,"Unknown"], out _) ||
    !ClipboardFormats.TryClassify(["UnicodeText","Locale"],out var textIsImage) || textIsImage)
    throw new Exception("Windows clipboard format regression");
Console.WriteLine("PASS Windows WPF bitmap aliases, standalone aliases, unknown, file and sensitive formats");

// A stop between TLS writes must not consume the next file or clipboard header.
foreach(var (abortable,blocks) in new[]{(false,3),(true,3),(true,0),(true,1),(true,2)})
{
    byte[] frame=new byte[2*65536+13];
    Array.Fill(frame,(byte)37);
    using var wire=new MemoryStream();
    int permits=blocks;
    await Link.WriteBlocks(wire,frame,abortable,()=>permits-->0,default);
    if (!abortable && !wire.ToArray().SequenceEqual(frame)) throw new Exception("legacy frame changed");
    if (blocks<3 && wire.Length!=blocks*65537+1) throw new Exception("data after revocation");
    wire.WriteByte(99);
    wire.Position=0;
    var output=new byte[frame.Length];
    bool complete=await Link.ReadBlocks(wire,output,abortable,default);
    if (complete!=(blocks==3) || complete && !output.SequenceEqual(frame) || wire.ReadByte()!=99)
        throw new Exception("frame boundary after stop");
}
foreach(var invalid in new byte[][]{[2],[1,5]})
{
    try {
        await Link.ReadBlocks(new MemoryStream(invalid),new byte[4],true,default);
        throw new Exception("invalid frame accepted");
    } catch(Exception e) when(e is EndOfStreamException or InvalidDataException) {}
}
Console.WriteLine("PASS cancelled picture before and between blocks, next message, invalid blocks and legacy payload");

var pc = new Peer("B","Same","192.0.2.1",new string('A',64));
var hint = Link.Hint(pc,"B",150);
if (!Link.MatchesHint(pc with { Address="192.0.2.9" },hint,151) ||
    Link.MatchesHint(pc with { Id="A" },hint,150) || Link.MatchesHint(pc,hint,152) ||
    Link.MatchesHint(pc with { Epoch=new string('B',64) },hint,150))
    throw new Exception("unexpected discovery hint match");
Console.WriteLine("PASS address-independent discovery hints reject stale slot, wrong peer and re-pair");
var rect=new MonitorRect("1",0,0,1280,720);
if (Desk.Valid([rect,rect with { Key="2" }]) || Desk.Valid([rect,rect with { X=-1280 }]) ||
    Desk.Valid([rect with { W=-1 }]) || Desk.Valid([rect,null]) ||
    !Desk.Valid([rect,rect with { X=-1280, Key="2" }])) throw new Exception("display validation");
Console.WriteLine("PASS reject overlapping, duplicate and malformed panels");
foreach (var (shift,x,y,dx,dy) in new[]{
    (new Offset(1280,0),0,300,-1,0),(new Offset(-1280,0),1279,300,1,0),
    (new Offset(0,720),511,0,0,-1),(new Offset(0,-720),511,719,0,1)})
{
    var walk=new SeamTravel(new Desk([rect],[rect],shift,"t"));
    if(walk.Enter(x,y,dx,dy,true) || walk.Enter(x,y,-dx,-dy,false) ||
        !walk.Enter(x,y,dx,dy,false) || !walk.Position.Valid ||
        walk.Advance(-40*dx,-40*dy,true) || !walk.Advance(-dx,-dy,false) ||
        walk.ReturnPoint!=new Offset(x-2*dx,y-2*dy)) throw new Exception("edge round trip");

    // The last peer move and leave can both land between two polls.
    // Across is already false, even after a long crossing.
    var path=new SeamTravel(new Desk([rect],[rect],shift,"echo"));
    var inside=new PointerSample(new(x-dx,y-dy),7);
    var edge=new PointerSample(new(x,y),8);
    if(edge.EnterFrom(inside,8,path) || (edge with {Revision=7}).EnterFrom(inside,8,path) ||
       (edge with {Revision=12}).EnterFrom(inside,12,path)) throw new Exception("remote landing echoed back");
    var localSample=inside with {Revision=8};
    if(localSample.EnterFrom(edge,8,path) || !edge.EnterFrom(localSample,8,path))
        throw new Exception("local reversal blocked");
}
Console.WriteLine("PASS Windows outbound four edges, held input and safe landing");
Console.WriteLine("PASS remote landing, mid-poll injection, coalesced moves and immediate local reversal on four edges");
foreach(var (distance,inset) in new[]{(3,2),(11,8),(22,19),(999,32)}) {
    var path=new SeamTravel(new Desk([rect],[rect],new Offset(1280,0),"return"));
    if(!path.Enter(0,300,-1,0,false) || !path.Advance(distance,0,false) ||
       path.ReturnPoint!=new Offset(inset,300)) throw new Exception("unconsumed return displacement");
}
Console.WriteLine("PASS Windows return follows unconsumed motion with bounded landing");
foreach(var (side,delta) in new[]{("left",new Offset(1,0)),("right",new Offset(-1,0)),("top",new Offset(0,1)),("bottom",new Offset(0,-1))})
{
    var native=new MonitorRect("w",-100,-200,1920,1440);
    var custom=new Desk([rect],[native],new(0,0),"fit");
    custom=custom with { Shift=custom.Beside(side) };
    var board=custom with { FitSide=side };
    var x=delta.X==0 ? 1600 : delta.X>0 ? 1819:-100;
    var y=delta.Y==0 ? 1130 : delta.Y>0 ? 1239:-200;
    var travel=new SeamTravel(board);
    if(board.ContactSide(board.Shift)!=side || !travel.Enter(x,y,delta.X,delta.Y,false)
        || Math.Abs((delta.X==0 ? travel.Position.X:travel.Position.Y)/65535.0-
        (delta.X==0 ? 1700.0/1919 : 1330.0/1439))>0.003 ||
        !travel.Advance(-delta.X*10,-delta.Y*10,false) ||
        ! (travel.ReturnPoint.X>=native.X && travel.ReturnPoint.X<native.Right &&
          travel.ReturnPoint.Y>=native.Y && travel.ReturnPoint.Y<native.Bottom) ||
        (x-travel.ReturnPoint.X)*delta.X+(y-travel.ReturnPoint.Y)*delta.Y is <2 or >32)
        throw new Exception("proportional seam "+side);
    if(new SeamTravel(custom).Enter(x,y,delta.X,delta.Y,false)) throw new Exception("unexpected full edge in custom mode");
}
Console.WriteLine("PASS proportional Windows entry and return across four unequal edges, negative origin, custom gaps");
var zig=new SeamTravel(new Desk([rect,rect with { Key="2",Y=-720,X=300 }],
    [rect with { H=1440 }],new(-1280,-720),"z"));
if(zig.Enter(1279,100,1,0,false) || zig.Enter(1279,721,1,0,false) ||
    !zig.Enter(1279,920,1,0,false) || zig.Advance(400,-500,false) ||
    zig.Advance(-2000,0,false) || zig.Advance(0,500,false) || !zig.Advance(-400,0,false))
    throw new Exception("negative L-shaped gap or corner");
Console.WriteLine("PASS Windows outbound gap, stagger and corner protection");
int injections = 0;
var retry = new InputSink(_ => ++injections != 2);
if (!new Stroke("key",91,1).Valid || retry.Apply(new("key",255,1)) || retry.Apply(new("move",-1)) ||
    !retry.Apply(new("button",2)) || !retry.Apply(new("key",65,1)) ||
    retry.Release() || !retry.Release() || !retry.Release() || injections != 3)
    throw new Exception("input validation, unmatched up or release retry");
Console.WriteLine("PASS rejected input, unmatched up, release retry and idempotence");
var root = Directory.CreateTempSubdirectory();
try
{
    using(var sleeping=new Link(Path.Combine(root.FullName,"asleep"),IPAddress.Loopback,"Sleeping",0,0,sender:true,
        initialSuspension:["lock","screens"])){
        var t=Guid.NewGuid().ToString("N");
        sleeping.Run(new("resume","screens"));
        sleeping.Run(new("beginRecovery",t));
        sleeping.Run(new("add"));
        if(sleeping.View() is not {Remaining:0,Recovery:""}) throw new Exception("locked start");
        sleeping.Run(new("resume","lock"));
        if(sleeping.View().Recovery!="") throw new Exception("replayed recovery");
        sleeping.Run(new("beginRecovery",t));
        if(sleeping.View().Recovery!=t) throw new Exception("offline recovery unavailable");
        sleeping.Run(new("suspend","sleep"));
        sleeping.Run(new("endRecovery",t));
        sleeping.Run(new("resume","sleep"));
        if(sleeping.View().Recovery!="") throw new Exception("recovery stuck after wake");
        Console.WriteLine("PASS suspended launch, nested wake, offline recovery and completion during sleep");
        sleeping.Run(new("suspend","desktop"));
        sleeping.Run(new("suspend","sleep"));
        sleeping.Run(new("suspend","session"));
        sleeping.Run(new("resume","sleep"));
        sleeping.Run(new("resume","session"));
        sleeping.Run(new("resume","session"));
        sleeping.Run(new("add"));
        if(sleeping.View().Remaining!=0)throw new Exception("unverified desktop resumed on wake or session connect");
        sleeping.Run(new("resume","desktop"));
        sleeping.Run(new("add"));
        if(sleeping.View().Remaining==0)throw new Exception("verified desktop did not recover");
        sleeping.Run(new("cancel"));
        Console.WriteLine("PASS duplicate connect, resume before verification and recovery after desktop check");
    }
    var ownMac=Path.Combine(root.FullName,"ownMac");
    var ownWin=Path.Combine(root.FullName,"ownWin");
    async Task Eventually(Func<bool> ok,string label)
    {
        for(int i=0;i<100;i++) {
            if(ok()) { Console.WriteLine("PASS "+label); return; }
            await Task.Delay(100);
        }
        throw new Exception(label);
    }
    {
        // Mixed pair, separate screen identities, no operating system capture or input.
        var macPanel=new MonitorRect("macInternal",0,0,1470,956);
        using var origin=new Link(Path.Combine(root.FullName,"mac-camera"),IPAddress.Loopback,"Mac",49781,49782,sender:true,macPicture:true);
        using var viewer=new Link(Path.Combine(root.FullName,"win-viewer"),IPAddress.Loopback,"PC",49782,49781,
            receiver:new InputSink(_=>true){Desktop=()=>(1280,720)},capture:_=>throw new Exception("wrong camera"),macPicture:true);
        var macId=origin.View().Id;var pcId=viewer.View().Id;
        var credits=new System.Collections.Concurrent.ConcurrentQueue<MacFrameRequest>();
        var delivered=new System.Collections.Concurrent.ConcurrentQueue<PictureFrame>();
        var keys=new System.Collections.Concurrent.ConcurrentQueue<Stroke>();
        origin.MacFrameRequested+=credits.Enqueue;
        viewer.Frame+=delivered.Enqueue;
        origin.ReverseReceived+=batch=>{foreach(var e in batch.Events) keys.Enqueue(e);};
        origin.Run(new("screens",JsonSerializer.Serialize(new[]{macPanel})));
        viewer.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
        origin.Run(new("add"));viewer.Run(new("add"));
        viewer.Run(new("pair","127.0.0.1"));
        await Eventually(()=>origin.View().Code!="" && viewer.View().Code==origin.View().Code,"reverse picture pair");
        foreach(var n in new[]{origin,viewer}) n.Run(new("yes","",n.View().Ticket));
        await Eventually(()=>viewer.View().ScreenMenu.Any(i=>i.Kind=="watch" && i.Title.Contains("1470")),"Mac display available from Windows");
        viewer.Run(new("watch",rect.Key,macId));
        if(viewer.View().Picture!=null) throw new Exception("wrong source");
        async Task<string> RequestMac(){
            viewer.Run(new("watch",macPanel.Key,macId));
            var token=viewer.View().Picture.Token;
            await Eventually(()=>origin.View().Picture?.Token==token,"Mac receives selected screen");
            return token;
        }
        var refused=await RequestMac();
        origin.Run(new("closePicture",refused,pcId));
        await Eventually(()=>viewer.View().Picture==null && credits.IsEmpty,"reverse rejection before capture");
        var approved=await RequestMac();
        origin.Run(new("showScreen",refused,pcId));
        if(!credits.IsEmpty) throw new Exception("old approval");
        origin.Run(new("showScreen",approved,pcId));
        await Eventually(()=>credits.Count==1 && viewer.View().Picture?.Live==true,"reverse approval grants one capture only");
        credits.TryDequeue(out var firstCredit);
        var synthetic=new byte[148000];synthetic[0]=20;synthetic[^1]=95;
        origin.Run(new("macFrame",firstCredit.MacDemand,refused,synthetic));
        origin.Run(new("macFrame","old",approved,synthetic));
        await Task.Delay(140);
        if(!delivered.IsEmpty) throw new Exception("stale image accepted");
        origin.Run(new("macFrame",firstCredit.MacDemand,approved,synthetic));
        await Eventually(()=>delivered.TryPeek(out var frame) && frame.PictureToken==approved && frame.Bytes.SequenceEqual(synthetic),"reverse frame reassembly");
        if(viewer.View().Shared) throw new Exception("screen grant implies input");
        viewer.Run(new("displayed",approved,macId));
        origin.Run(new("shareKeys","",pcId));
        viewer.Run(new("shareKeys","",macId));
        await Eventually(()=>origin.View().Shared && viewer.View().Shared,"separate input grant");
        var session=viewer.View().ReverseToken;
        void Input(string value)=>viewer.Run(new("pictureInput",value,session+approved));
        Input("enter,0,0");Input("move,100,240");Input("button,1,1");Input("button,1,0");Input("leave,0,0");
        await Eventually(()=>keys.Count==5 && keys.First().Kind=="pip:"+approved && keys.Last().Kind=="leave","scoped reverse input, first click and release");
        viewer.Run(new("viewOnly","on"));
        Input("enter,0,0");Input("move,4,6");
        await Eventually(()=>origin.View().PeerViewOnly,"view only at Windows");
        if(keys.Count!=5) throw new Exception("view only leak");
        viewer.Run(new("closePicture",approved,macId));
        await Eventually(()=>origin.View().Picture==null,"Windows closes Mac capture");
        credits.Clear();
        _=await RequestMac();
        await Eventually(()=>credits.Count==1 && viewer.View().Picture?.Live==true,"Mac permission remembered");
        origin.Run(new("deny","发送屏幕画面",pcId));
        await Eventually(()=>viewer.View().Picture==null,"Mac revoke stops viewer");
        credits.Clear();
        var renewed=await RequestMac();
        if(!credits.IsEmpty || origin.View().Picture.Live) throw new Exception("revoked consent reused");
        origin.Run(new("showScreen",renewed,pcId));
        await Eventually(()=>credits.Count==1,"renewed grant");
        origin.Run(new("stop"));
        await Eventually(()=>viewer.View().Picture==null && origin.View().Picture==null,"disconnect cancels reverse capture");
    }
    {
        int opened=0,closed=0,frames=0;
        bool pictureFocus=true;
        var pipEvents=new System.Collections.Concurrent.ConcurrentQueue<Stroke>();
        using var viaWin=new SlowClipboard.Relay(49712);
        using var viaMac=new SlowClipboard.Relay(49711);
        using var mac=new Link(Path.Combine(root.FullName,"view"),IPAddress.Loopback,"Mac",49711,viaWin.Port,sender:true);
        using var win=new Link(Path.Combine(root.FullName,"source"),IPAddress.Loopback,"PC",49712,viaMac.Port,
            receiver:new InputSink(s=>{pipEvents.Enqueue(s);return true;}){Focused=_=>pictureFocus,Desktop=()=>(1280,720)},capture:m=>{
                Interlocked.Increment(ref opened);
                return new TestScreen(()=>Interlocked.Increment(ref closed));
            });
        string mid=mac.View().Id,wid=win.View().Id;
        foreach(var node in new[]{mac,win}) {
            node.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
            node.Run(new("add"));
        }
        win.Run(new("pair","127.0.0.1"));
        await Eventually(()=>mac.View().Code!="" && mac.View().Code==win.View().Code,"picture pairing");
        foreach(var node in new[]{mac,win}) node.Run(new("yes","",node.View().Ticket));
        await Eventually(()=>mac.View().CanPicture && mac.View().Board!=null,"picture capability");
        win.Run(new("watch",rect.Key,mid));
        if(win.View().Picture!=null || win.View().ScreenMenu.Any(i=>i.Kind=="watch")) throw new Exception("unsupported reverse picture");
        Console.WriteLine("PASS no reverse viewing on original adapters");
        mac.Frame+=frame=>{
            if (frame.Bytes.Length==96000 && frame.Bytes[0]==7 && frame.Bytes[^1]==93) Interlocked.Increment(ref frames);
        };
        async Task<string> Ask() {
            mac.Run(new("watch",rect.Key,wid));
            var token=mac.View().Picture.Token;
            await Eventually(()=>win.View().Picture?.Token==token,"specific screen request");
            return token;
        }
        mac.Run(new("watch","missing",wid));
        if(mac.View().Picture!=null) throw new Exception("unknown screen");
        Command Shortcut(Link node,string title) {
            var s=node.View();
            var item=s.ScreenMenu.Single(entry=>entry.Title.StartsWith(title,StringComparison.Ordinal));
            if(item.Key=="") throw new Exception("inactive screen action "+title);
            return new("screenShortcut",item.Key,s.Online);
        }
        var selectMonitor=Shortcut(mac,"查看 Windows 屏幕 1");
        mac.Run(selectMonitor with { Id=mid });
        if(mac.View().Picture!=null || win.View().ScreenMenu.Any(x=>x.Title.StartsWith("查看 Windows")))
            throw new Exception("wrong menu direction or identity");
        mac.Run(selectMonitor);
        await Eventually(()=>win.View().Picture!=null,"screen selection from Mac menu");
        var previousApproval=Shortcut(win,"允许共享并记住");
        win.Run(Shortcut(win,"拒绝共享"));
        await Eventually(()=>mac.View().Picture==null && opened==0,"reject without capture");
        var second=await Ask();
        win.Run(previousApproval);
        if(win.View().Picture.Live) throw new Exception("stale approval");
        win.Run(Shortcut(win,"允许共享并记住"));
        await Eventually(()=>frames==1 && !mac.View().InputWanted && !win.View().InputWanted,"read-only frame");
        await Task.Delay(400);
        if(frames!=1) throw new Exception("unbounded display queue");
        mac.Run(new("displayed",second,wid));
        await Eventually(()=>frames==2,"display credit");
        mac.Run(new("controlPicture",second,wid));
        await Eventually(()=>win.View().InputRequest!="","separate picture input request");
        win.Run(new("acceptInput",win.View().InputRequest,mid));
        await Eventually(()=>mac.View().InputSession!="","picture control");
        mac.Run(Shortcut(mac,"停止画中画"));
        await Eventually(()=>closed==1 && !mac.View().InputWanted && !win.View().InputWanted,"close releases control and camera");
        var third=await Ask();
        if(!win.View().Picture.Live) throw new Exception("same screen prompted again");
        await Eventually(()=>frames==3,"new stream");
        win.Run(new("deny","发送屏幕画面",mid));
        await Eventually(()=>mac.View().Picture==null && closed==2,"revoke screen grant");
        var fourth=await Ask();
        if(win.View().Picture.Live) throw new Exception("screen grant survived revocation");
        win.Run(new("showScreen",fourth,mid));
        await Eventually(()=>frames==4,"screen restored");
        win.Run(new("screens","[]"));
        await Eventually(()=>mac.View().Picture==null && closed==3,"screen removed stops capture");
        win.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
        await Eventually(()=>mac.View().Board!=null,"topology restored");
        var fifth=await Ask();
        if(!win.View().Picture.Live) throw new Exception("remembered screen missing");
        await Eventually(()=>frames==5,"remembered screen after topology return");
        mac.Run(new("stop"));
        await Eventually(()=>closed==4 && win.View().Picture==null,"disconnect releases screen");
        mac.Run(new("connect","",wid));
        await Eventually(()=>mac.View().CanPicture && mac.View().Picture==null && win.View().Picture==null,"reconnect without capture");
        await Eventually(()=>mac.View().Handoff!=null && win.View().Handoff!=null,"manual handoff negotiated");
        mac.Run(new("displayAdapter","available"));
        mac.Run(new("displayStart","dual",wid));
        if(mac.View().Hardware!=null) throw new Exception("unsupported hardware");
        win.Run(new("displayAdapter","available"));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle" && win.View().Hardware?.Phase=="idle","display profile requires two adapters");
        var recovery=Guid.NewGuid().ToString("N");
        var staleRecovery=Guid.NewGuid().ToString("N");
        win.Run(new("beginRecovery",recovery));
        mac.Run(new("beginRecovery","invalid"));
        if(win.View().Recovery!="" || mac.View().Recovery!="") throw new Exception("invalid recovery");
        mac.Run(new("beginRecovery",recovery));
        await Eventually(()=>mac.View().Recovery==recovery && win.View().Hardware==null,"local recovery withdraws adapter");
        mac.Run(new("beginRecovery",staleRecovery));
        mac.Run(new("endRecovery",staleRecovery));
        mac.Run(new("watch",rect.Key,wid));
        mac.Run(new("displayStart","dual",wid));
        win.Run(new("displayStart","dual",mid));
        await Eventually(()=>mac.View() is {Hardware:null,Picture:null,ScreenMenu.Length:0} s &&
            s.Recovery==recovery && win.View().Hardware==null,"recovery rejects competing operations and stale completion");
        mac.Run(new("endRecovery",recovery));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle" && win.View().Hardware?.Phase=="idle","recovery restores availability");
        var beforeSleep=Shortcut(mac,"使用 Windows 双屏");
        mac.Run(new("suspend","lock"));
        mac.Run(new("suspend","screens"));
        mac.Run(new("displayAdapter","blocked"));
        mac.Run(new("resume","screens"));
        mac.Run(beforeSleep);
        if(mac.View().Online!="" || mac.View().Hardware!=null) throw new Exception("premature wake");
        mac.Run(new("resume","lock"));
        await Eventually(()=>mac.View().CanPicture && mac.View().Board!=null && win.View().Hardware==null,"wake retains withdrawn adapter");
        mac.Run(new("displayAdapter","available"));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle" && win.View().Hardware?.Phase=="idle","wake rechecks both screens, no switch replay");
        mac.Run(beforeSleep);
        if(mac.View().Hardware?.Phase!="idle") throw new Exception("stale wake shortcut");
        var oldDual=Shortcut(mac,"使用 Windows 双屏");
        mac.Run(oldDual);
        await Eventually(()=>win.View().Hardware?.Phase=="offer","layout needs peer consent");
        mac.Run(new("beginRecovery",recovery));
        if(mac.View().Recovery!="") throw new Exception("recovery during handoff");
        var rejectedDisplay=win.View().Hardware.Token;
        win.Run(Shortcut(win,"拒绝布局调整"));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle","layout rejection");
        if(mac.View().Handoff==null || win.View().Handoff==null) throw new Exception("controls lost after rejection");
        mac.Run(Shortcut(mac,"临时扩展画中画"));
        await Eventually(()=>win.View().Hardware?.Phase=="offer","wide after rejection without reconnect");
        var wideToken=win.View().Hardware.Token;
        win.Run(new("displayAccept",wideToken,mid));
        await Eventually(()=>mac.View().Hardware?.Phase=="check","wide preflight");
        mac.Run(new("displayChecked",wideToken,wid));
        await Eventually(()=>win.View().Hardware?.Phase=="prepare","wide prepare");
        win.Run(new("screens",JsonSerializer.Serialize(new[]{new MonitorRect("A",0,0,1080,1920),new MonitorRect("B",1080,0,2560,1440)})));
        win.Run(new("displayReady",wideToken,mid));
        await Eventually(()=>win.View().Picture is {Live:true,Screen.Key:"B"},"wide permission includes only the verified extension");
        await Eventually(()=>win.View().Hardware?.Phase=="active","active wide tray");
        if(mac.View().ScreenMenu.Any(x=>x.Title=="使用 Windows 双屏"))
            throw new Exception("dual during temporary preview");
        await Eventually(()=>mac.View().Picture?.Live==true,"wide is live");
        mac.Run(new("beginRecovery",recovery));
        if(mac.View().Recovery!="") throw new Exception("recovery during picture");
        mac.Run(Shortcut(mac,"收回画中画并切到"));
        await Eventually(()=>mac.View().Switching && win.View().Hardware?.Phase=="idle" && mac.View().Picture==null,"switch waits for native restore");
        win.Run(new("screens",JsonSerializer.Serialize(new[]{new MonitorRect("A",0,0,1080,1920)})));
        win.Run(new("layoutRestored",rejectedDisplay,mid));
        await Task.Delay(240);
        if(!mac.View().Switching || win.View().Hardware?.Phase!="idle") throw new Exception("stale restore");
        win.Run(new("layoutRestored",wideToken,mid));
        await Eventually(()=>win.View().Hardware?.Phase=="offer","matching restore requests dual once without inheriting consent");
        win.Run(Shortcut(win,"拒绝布局调整"));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle","reject transition");
        win.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
        await Eventually(()=>mac.View().Board?.Target.Length==1,"wide restore");
        mac.Run(new("displayStart","wide",wid));
        await Eventually(()=>mac.View().Hardware?.Phase=="check","wide uses saved mode");
        mac.Run(new("displayStop",mac.View().Hardware.Token,wid));
        await Eventually(()=>win.View().Hardware?.Phase=="idle","wide check cancelled");
        mac.Run(new("displayStart","dual",wid));
        await Eventually(()=>win.View().Hardware?.Phase=="offer","wide cannot enable dual");
        win.Run(new("displayStop",win.View().Hardware.Token,mid));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle","dual cancelled");
        win.Run(Shortcut(win,"使用 Windows 双屏"));
        await Eventually(()=>mac.View().Hardware?.Phase=="offer","Windows tray layout request");
        var lease=mac.View().Hardware.Token;
        mac.Run(new("displayAccept",rejectedDisplay,wid));
        if(mac.View().Hardware.Phase!="offer") throw new Exception("stale display consent");
        mac.Run(new("displayAccept",lease,wid));
        mac.Run(new("displayChecked",lease,wid));
        await Eventually(()=>win.View().Hardware?.Phase=="prepare","Mac preflight before layout");
        win.Run(new("displayReady",lease,mid));
        await Eventually(()=>mac.View().Hardware?.Phase=="switch","Windows ready before DDC");
        mac.Run(new("displayActive",lease,wid));
        await Eventually(()=>win.View().Hardware?.Phase=="active","dual lease established");
        var oldRestore=Shortcut(win,"恢复 Mac 桌面");
        if(Shortcut(mac,"恢复 Mac 桌面").Value=="") throw new Exception("missing restore");
        mac.Run(new("stop"));
        if(mac.View().ScreenMenu.Length!=0) throw new Exception("offline menu");
        await Eventually(()=>win.View().Hardware==null,"disconnect clears display lease");
        mac.Run(new("connect","",wid));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle" && win.View().Hardware?.Phase=="idle" && win.View().Handoff!=null,"reconnect never replays display");
        mac.Run(oldDual);
        win.Run(oldRestore);
        if(mac.View().Hardware.Phase!="idle" || win.View().Hardware.Phase!="idle")
            throw new Exception("replayed menu");
        Console.WriteLine("PASS scoped menu actions, stale approval, rejection, wide stop, bidirectional dual and reconnect");
        // Independent profile. No physical settings, port values or raw hardware IDs cross the link.
        var main24=new MonitorRect("Main24",0,0,1200,1920);
        var side24=new MonitorRect("Side24",-1920,90,1920,1080);
        var plan24=new DisplayPlan(main24,side24);
        if(!plan24.Valid() || !plan24.Matches([side24,main24],"dual") ||
            !plan24.Matches([main24,side24 with {X=1200,Y=0}],"wide") ||
            plan24.Matches([main24,side24 with {Key="Wrong"}],"dual") ||
            plan24.Matches([main24,side24],"wide") ||
            plan24.Matches([main24,side24,rect],"dual") ||
            (plan24 with {Shared=side24 with {X=1201}}).Valid() ||
            (plan24 with {Shared=side24 with {Y=1920}}).Valid() ||
            (plan24 with {Shared=side24 with {Key=main24.Key}}).Valid() ||
            (plan24 with {Shared=side24 with {H=1079}}).Valid() ||
            (plan24 with {Shared=side24 with {W=int.MaxValue}}).Valid()) throw new Exception("display plan validation");
        Console.WriteLine("PASS display plan left, right, vertical offset, ID mismatch, duplicate, extra and invalid geometry");
        void Native24(DisplayPlan verified)=>win.Run(new("displayAdapter","available","",JsonSerializer.SerializeToUtf8Bytes(verified)));
        void Screens24(params MonitorRect[] list)=>win.Run(new("screens",JsonSerializer.Serialize(list)));
        Native24(plan24 with {Shared=side24 with {Key=main24.Key}});
        await Eventually(()=>mac.View().Hardware==null,"invalid native plan withdraws the adapter");
        Screens24(main24);
        Native24(plan24);
        await Eventually(()=>mac.View().Hardware?.Plan==plan24 && mac.View().Hardware.Phase=="idle","Windows supplies a validated layout");
        mac.Run(Shortcut(mac,"临时扩展画中画"));
        await Eventually(()=>win.View().Hardware?.Phase=="offer","old wide grant cannot authorize a new pair");
        var request24=win.View().Hardware.Token;
        win.Run(new("displayAccept",request24,mid));
        await Eventually(()=>mac.View().Hardware?.Phase=="check","plan confirmed");
        mac.Run(new("displayChecked",request24,wid));
        await Eventually(()=>win.View().Hardware?.Phase=="prepare","native plan ready to extend");
        Screens24(plan24.Panel("wide"),main24);
        win.Run(new("displayReady",request24,mid));
        await Eventually(()=>win.View().Picture is { Live:true,Screen.Key:"Side24" } && mac.View().Picture?.Live==true,"dynamic extension selects only the matching identity");
        mac.Run(Shortcut(mac,"收回画中画并切到"));
        await Eventually(()=>win.View().Hardware?.Phase=="idle" && mac.View().Switching,"custom plan waits for return");
        Screens24(main24 with {Key="NotMain"});
        win.Run(new("layoutRestored",request24,mid));
        await Task.Delay(350);
        if(!mac.View().Switching || win.View().Hardware.Phase!="idle") throw new Exception("wrong primary passed");
        Screens24(main24);
        await Eventually(()=>win.View().Hardware?.Phase=="offer","restored identity required before switching");
        win.Run(new("displayStop",win.View().Hardware.Token,mid));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle","custom dual rejected");
        mac.Run(Shortcut(mac,"临时扩展画中画"));
        await Eventually(()=>mac.View().Hardware?.Phase=="check","scoped wide approval reused");
        mac.Run(new("displayChecked",mac.View().Hardware.Token,wid));
        await Eventually(()=>win.View().Hardware?.Phase=="prepare","second native preflight");
        Screens24(main24,plan24.Panel("wide") with {Key="WrongPanel"});
        win.Run(new("displayReady",win.View().Hardware.Token,mid));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle" && mac.View().Picture==null,"same resolution, wrong screen rejected");
        Screens24(main24);
        await Eventually(()=>mac.View().Board?.Target is [var m] && m==main24,"profile back to one screen");
        var oldProfileButton=Shortcut(mac,"临时扩展画中画");
        var changedPlan=plan24 with {Shared=side24 with {Key="Replaced"}};
        Native24(changedPlan);
        await Eventually(()=>mac.View().Hardware?.Plan==changedPlan,"profile replaced");
        mac.Run(oldProfileButton);
        if(mac.View().Hardware.Phase!="idle") throw new Exception("profile mismatch reused menu");
        mac.Run(Shortcut(mac,"临时扩展画中画"));
        await Eventually(()=>win.View().Hardware?.Phase=="offer","replaced display requires a new grant");
        win.Run(new("displayStop",win.View().Hardware.Token,mid));
        await Eventually(()=>mac.View().Hardware?.Phase=="idle","reject replaced display");
        win.Run(new("displayAdapter","available"));
        Screens24(rect);
        await Eventually(()=>mac.View().Hardware is {Phase:"idle",Plan:null} && mac.View().Board?.Target is [var m] && m==rect,"legacy adapter remains usable");
        mac.Run(new("bindDisplay","missing|HDMI 1",wid));
        if(mac.View().Handoff.Local!="") throw new Exception("bound unknown output");
        mac.Run(new("bindDisplay",rect.Key+"|HDMI 1",wid));
        win.Run(new("bindDisplay",rect.Key+"|DP 2",mid));
        await Eventually(()=>win.View().Handoff.Remote=="HDMI 1" && mac.View().Handoff.Remote=="DP 2","two independent interface labels");
        async Task ExchangeDisplay(Link destination,Link source,bool cancel) {
            destination.Run(Shortcut(destination,"手动交接到本机"));
            await Eventually(()=>source.View().Handoff?.Phase=="offer","request requires return path");
            var token=source.View().Handoff.Token;
            destination.Run(new("seenDisplay",token,source.View().Id));
            source.Run(new("allowDisplay","stale",destination.View().Id));
            if(destination.View().Handoff.Phase!="ask" || source.View().Handoff.Phase!="offer") throw new Exception("premature confirmation");
            source.Run(new(cancel?"cancelDisplay":"allowDisplay",token,destination.View().Id));
            if(!cancel) {
                await Eventually(()=>destination.View().Handoff?.Phase=="switch","manual input guidance");
                destination.Run(new("seenDisplay",token,source.View().Id));
            }
            await Eventually(()=>destination.View().Handoff?.Phase=="" && source.View().Handoff?.Phase=="" &&
                source.View().Handoff.Note.Contains(cancel?"未知":"人工确认"),"bilateral completion or cancellation");
        }
        await ExchangeDisplay(mac,win,true);
        await ExchangeDisplay(mac,win,false);
        await ExchangeDisplay(win,mac,false);
        mac.Run(new("takeDisplay",mac.View().Handoff.RemoteId,wid));
        await Eventually(()=>win.View().Handoff.Phase=="ready","manual return path remembered");
        win.Run(new("screens",JsonSerializer.Serialize(new[]{rect with {W=1600}})));
        await Eventually(()=>mac.View().Handoff?.Local=="" && win.View().Handoff?.Local=="" &&
            mac.View().Handoff.Phase=="" && win.View().Handoff.Phase=="","topology invalidates both bindings");
        void SaveScene(Scene item) => mac.Run(new("saveScene",JsonSerializer.Serialize(item),wid));
        SceneReview Review(Scene item) {
            mac.Run(new("previewScene",item.Id,wid));
            return mac.View().Review;
        }
        void Apply(SceneReview plan) => mac.Run(new("applyScene",plan.Token,wid));
        SaveScene(new("","阅读","另一台电脑","推荐","推荐","关闭","发送","推荐","推荐"));
        var reading=mac.View().Scenes.Single();
        SaveScene(reading with {Id=""});
        if (mac.View().Scenes.Length!=1 || win.View().Scenes.Length!=0 || mac.View().Wanted.Length!=0)
            throw new Exception("preset leaked or auto applied");
        var blocked=Review(reading);
        if(!blocked.Summary.Contains("音频 · 发送") || !blocked.Summary.Contains("应用窗口 · 发送") ||
           !blocked.Summary.Contains("缺少")) throw new Exception("recommendation or grant");
        Apply(blocked);
        if(mac.View().Wanted.Length!=0 || mac.View().InputWanted) throw new Exception("preset elevated permissions");
        mac.Run(new("allow","发送文本",wid));
        var staleScene=Review(reading);
        mac.Run(new("deny","发送文本",wid));
        Apply(staleScene);
        if(!mac.View().SceneNotice.Contains("重新预览")) throw new Exception("stale plan");
        SaveScene(reading with {Name="专注",Text="发送",Keys="保持",Main="本机",Audio="关闭"});
        var focus=mac.View().Scenes.Single();
        if(focus.Id!=reading.Id || focus.Name!="专注" || !Review(focus).Summary.Contains("音频 · 关闭"))
            throw new Exception("rename or explicit off");
        mac.Run(new("allow","发送文本",wid));
        win.Run(new("allow","接收文本",mid));
        win.Run(new("share","接收文本",mid));
        Apply(Review(focus));
        await Eventually(()=>mac.View().Sharing.Count==1 && win.View().Sharing.Count==1,"approved one-way preset");
        var held=mac.View().Sharing["发送文本"];
        SaveScene(focus with {Id="",Name="音频",Text="保持",Images="保持",Audio="接收"});
        Apply(Review(mac.View().Scenes.Last()));
        if(mac.View().Sharing["发送文本"]!=held || mac.View().Scenes.Length!=2) throw new Exception("unrelated session restarted");
        mac.Run(new("deleteScene",focus.Id,wid));
        if(mac.View().Scenes.Length!=1 || mac.View().Sharing["发送文本"]!=held) throw new Exception("delete changed session");
        var sound=mac.View().Scenes.Single();
        SaveScene(sound with {Main="本机",Keys="推荐",Audio="关闭"});
        var mainPlan=Review(mac.View().Scenes.Single());
        if(!mainPlan.NeedsInput || !mainPlan.Summary.Contains("→ 发送")) throw new Exception("main recommends correct direction");
        Apply(mainPlan);
        if(!mac.View().Peers.Single().AutoInput || mac.View().Peers.Single().AutoReverse ||
            mac.View().Sharing["发送文本"]!=held) throw new Exception("main changed unrelated clipboard");
        SaveScene(sound with {Main="另一台电脑",Keys="关闭",Audio="关闭"});
        var off=Review(mac.View().Scenes.Single());
        if(off.NeedsInput || !off.Summary.Contains("→ 关闭")) throw new Exception("explicit off");
        Apply(off);
        if(mac.View().Peers.Single().AutoInput) throw new Exception("keyboard remained enabled");
        Console.WriteLine("PASS scene main changes only recommended items and preserves clipboard");
        var last=Review(mac.View().Scenes.Single());
        mac.Run(new("stop"));
        mac.Run(new("connect","",wid));
        await Eventually(()=>mac.View().Modern && mac.View().Scenes.Length==1 && mac.View().Review==null,"local scene survives reconnect without review");
        Apply(last);
        if(mac.View().Review!=null) throw new Exception("review replay");
        await Eventually(()=>mac.View().CanFiles && win.View().CanFiles,"file capability");
        var dir=Directory.CreateDirectory(Path.Combine(root.FullName,"synthetic")).FullName;
        var sourcePath=Path.Combine(dir,"样本.bin");
        var destPath=Path.Combine(dir,"received.bin");
        byte[] payload=new byte[240003];
        new Random(34).NextBytes(payload);
        File.WriteAllBytes(sourcePath,payload);
        async Task<string> OfferFile(Link from,Link to) {
            from.Run(new("offerFile",sourcePath,to.View().Id));
            await Eventually(()=>to.View().TransferFile?.Phase=="wait","file requires local destination");
            return to.View().TransferFile.Token;
        }
        void AcceptFile(Link to,Link from,string token,string path) =>
            to.Run(new("acceptFile",token,from.View().Id,System.Text.Encoding.UTF8.GetBytes(path)));
        foreach(var (from,to) in new[]{(mac,win),(win,mac)}) {
            var fileToken=await OfferFile(from,to);
            AcceptFile(to,from,"expired",destPath);
            AcceptFile(to,from,fileToken,sourcePath);
            if(to.View().TransferFile.Phase!="wait" || File.Exists(destPath)) throw new Exception("overwrite or stale");
            AcceptFile(to,from,fileToken,destPath);
            await Eventually(()=>from.View().FileMessage.Contains("校验并保存") && to.View().TransferFile==null,"verified file copy");
            if(!File.ReadAllBytes(destPath).SequenceEqual(payload) || !File.ReadAllBytes(sourcePath).SequenceEqual(payload))
                throw new Exception("file content");
            File.Delete(destPath);
            var duplicate=Path.Combine(dir,"样本 (1).bin");
            from.Run(new("offerFile",sourcePath,to.View().Id));
            await Eventually(()=>from.View().TransferFile==null && File.Exists(duplicate),"remembered receive directory");
            if(!File.ReadAllBytes(duplicate).SequenceEqual(payload)) throw new Exception("collision bytes");
            File.Delete(duplicate);
            to.Run(new("deny","接收文件",from.View().Id));
            to.Run(new("allow","接收文件",from.View().Id));
        }
        var rejectFile=await OfferFile(mac,win);
        win.Run(new("cancelFile",rejectFile,mid));
        await Eventually(()=>mac.View().TransferFile==null && !File.Exists(destPath),"decline without creating file");
        var modified=await OfferFile(mac,win);
        File.WriteAllBytes(sourcePath,[]);
        AcceptFile(win,mac,modified,destPath);
        await Eventually(()=>win.View().TransferFile==null && !File.Exists(destPath),"changed source rejected");
        win.Run(new("deny","接收文件",mid));
        var emptyFile=await OfferFile(mac,win);
        AcceptFile(win,mac,emptyFile,destPath);
        await Eventually(()=>mac.View().TransferFile==null && File.Exists(destPath) && new FileInfo(destPath).Length==0,"empty file");
        File.Delete(destPath);
        File.WriteAllBytes(sourcePath,new byte[2*1024*1024]);
        win.Run(new("deny","接收文件",mid));
        // Exercise conflicts and cancellation during transfer, from either connection direction.
        viaWin.Limit=viaMac.Limit=2*1024*1024;
        var raceToken=await OfferFile(mac,win);
        AcceptFile(win,mac,raceToken,destPath);
        await Eventually(()=>win.View().TransferFile?.Offset>0,"write before target conflict");
        File.WriteAllBytes(destPath,[42]);
        await Eventually(()=>mac.View().TransferFile==null && win.View().TransferFile==null &&
            File.ReadAllBytes(destPath).SequenceEqual(new byte[]{42}) && !Directory.EnumerateFiles(dir,"*.part").Any(),
            "new target after acceptance is preserved");
        File.Delete(destPath);
        var fakeLink=Path.Combine(dir,"alias.dat");
        File.CreateSymbolicLink(fakeLink,sourcePath);
        foreach(var rejected in new[]{dir,fakeLink})
        {
            mac.Run(new("offerFile",rejected,wid));
            if(mac.View().TransferFile!=null) throw new Exception("non-regular source");
        }
        using(var oversized=File.Create(sourcePath)) oversized.SetLength(64L*1024*1024+1);
        mac.Run(new("offerFile",sourcePath,wid));
        if(mac.View().TransferFile!=null) throw new Exception("oversized source");
        Console.WriteLine("PASS directory, symlink and size restrictions");
        File.WriteAllBytes(sourcePath,new byte[8*1024*1024]);
        foreach(var action in new[]{"cancelFile","deny","stop"}) {
            win.Run(new("deny","接收文件",mid));
            var part=await OfferFile(mac,win);
            AcceptFile(win,mac,part,destPath);
            await Eventually(()=>win.View().TransferFile?.Offset>0,"partial write");
            mac.Run(new(action,action=="deny"?"发送文件":part,wid));
            await Eventually(()=>win.View().TransferFile==null && !File.Exists(destPath) &&
                !Directory.EnumerateFiles(dir,"*.part").Any(),"no residue after "+action);
        }
        viaWin.Limit=viaMac.Limit=0;
        mac.Run(new("connect","",wid));
        await Eventually(()=>mac.View().CanFiles && win.View().CanFiles && win.View().TransferFile==null,"reconnect without file replay");
        if(!mac.View().FileMessage.Contains("中断") || !win.View().FileMessage.Contains("中断"))
            throw new Exception("lost interruption notice on reconnect");
        Console.WriteLine("PASS same-peer reconnect keeps interruption notice without replay");
        win.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
        await Eventually(()=>mac.View().CanShare && win.View().CanShare && mac.View().Board!=null && win.View().Board!=null,"shared layout before picture");
        using var pictureHeartbeat=new System.Threading.Timer(_=>{
            mac.Run(new("input","pulse",mac.View().InputSession));
            win.Run(new("macInput","pulse",win.View().ReverseToken));
        },null,0,150);
        mac.Run(new("shareKeys","",wid));
        win.Run(new("shareKeys","",mid));
        await Eventually(()=>mac.View().Shared && win.View().Shared,"shared pair before picture");
        string shared=mac.View().InputSession;
        mac.Run(new("beginRecovery",recovery));
        await Eventually(()=>!mac.View().Shared && !win.View().Shared && mac.View().Recovery==recovery,"recovery releases idle input without revocation");
        mac.Run(new("endRecovery",recovery));
        await Eventually(()=>mac.View().Shared && win.View().Shared && shared!=mac.View().InputSession,"recovery re-arms shared input with a new session");
        shared=mac.View().InputSession;
        var pip=await Ask();
        if(!win.View().Picture.Live) throw new Exception("screen trust lost after reconnect");
        await Eventually(()=>mac.View().Picture?.Live==true,"view while sharing keys");
        win.Run(new("viewOnly","on"));
        await Eventually(()=>mac.View().PeerViewOnly && !mac.View().PictureAllowed && mac.View().Shared,"Windows view-only keeps edge ready");
        win.Run(new("viewOnly","off"));
        mac.Run(new("viewOnly","on"));
        await Eventually(()=>win.View().PeerViewOnly && !win.View().PictureAllowed,"Mac view-only");
        mac.Run(new("viewOnly","off"));
        await Eventually(()=>win.View().PictureAllowed && mac.View().PictureAllowed,"resume scoped picture");
        pipEvents.Clear();
        void SendPip(string op)=>mac.Run(new("pictureInput",op,shared+pip));
        SendPip("enter,0,0");
        SendPip("button,1,1");
        SendPip("key,17,1");
        await Eventually(()=>pipEvents.Count==2 && win.View().Across,"held key and drag before Deskflow");
        mac.Run(new("externalInput","on"));
        mac.Run(new("controlPicture",pip,wid));
        await Eventually(()=>!mac.View().Shared && !win.View().Shared && win.View().PeerViewOnly &&
            pipEvents.Count==4 && mac.View().ExternalInput && mac.View().Picture?.Token==pip && !mac.View().PictureAllowed,
            "external keyboard releases key and drag, keeps picture live");
        if(!mac.View().Peers.Single().AutoInput || !mac.View().Peers.Single().AutoReverse ||
            !pipEvents.ToArray().Skip(2).SequenceEqual(new Stroke[]{new("key",17,0),new("button",1,0)}))
            throw new Exception("Deskflow lost settings or held input");
        mac.Run(new("viewOnly","on"));
        mac.Run(new("externalInput","off"));
        await Eventually(()=>mac.View().Shared && win.View().Shared && mac.View().InputSession!=shared &&
            !mac.View().PictureAllowed && mac.View().ViewOnly,"external keyboard exit preserves explicit view-only");
        mac.Run(new("viewOnly","off"));
        await Eventually(()=>win.View().PictureAllowed && mac.View().PictureAllowed,"resume without replacing camera");
        SendPip("enter,0,0");
        SendPip("key,65,1");
        await Task.Delay(150);
        if(pipEvents.Count!=4 || win.View().Across) throw new Exception("external keyboard stale input");
        shared=mac.View().InputSession;
        pipEvents.Clear();
        mac.Run(new("pictureInput","enter,0,0",shared+second));
        SendPip("button,1,1");
        await Task.Delay(100);
        if(!pipEvents.IsEmpty || mac.View().Across) throw new Exception("stale or unarmed picture input");
        SendPip("enter,0,0");
        SendPip("move,12000,34000");
        SendPip("button,1,1");
        SendPip("key,65,1");
        await Eventually(()=>pipEvents.Count==3 && win.View().Across,"picture click with shared keys");
        SendPip("leave,0,0");
        await Eventually(()=>!win.View().Across && pipEvents.Count==5,"picture releases held key and button");
        if(!pipEvents.ToArray().SequenceEqual(new Stroke[]{new("move",12000,34000),new("button",1,1),new("key",65,1),new("key",65,0),new("button",1,0)}))
            throw new Exception("picture stroke order");
        mac.Run(new("input","enter,0,0",shared));
        await Eventually(()=>win.View().Across,"edge reuses shared session after picture");
        mac.Run(new("input","leave,0,0",shared));
        await Eventually(()=>!win.View().Across && mac.View().InputSession==shared,"edge returns without disabling sharing");
        SendPip("enter,0,0");
        SendPip("button,1,1");
        await Eventually(()=>win.View().Across && pipEvents.Count==6,"second picture entry");
        win.Run(new("closePicture",pip,mid));
        await Eventually(()=>mac.View().Picture==null && pipEvents.Count==7 && win.View().Shared && !win.View().Across,"closing picture releases shared drag and restores neutral");
        pip=await Ask();
        await Eventually(()=>mac.View().Picture?.Live==true && mac.View().Shared,"new picture after shared exit");
        shared=mac.View().InputSession;
        pipEvents.Clear();
        SendPip("enter,0,0");
        SendPip("unicode,20013,0");
        SendPip("unicode,128578,0");
        SendPip("key,17,1");
        await Eventually(()=>pipEvents.Count==3,"Chinese and supplementary Unicode in picture");
        pictureFocus=false;
        await Eventually(()=>pipEvents.Count==4 && !win.View().Across && win.View().LastStop.Contains("前台窗口"),"focus loss releases Ctrl before another key");
        if(pipEvents.Last()!=new Stroke("key",17,0)) throw new Exception("focus leaked");
        await Eventually(()=>mac.View().Shared && win.View().Shared,"share rearmed after focus loss");
        shared=mac.View().InputSession;
        SendPip("enter,0,0");
        SendPip("key,65,1");
        await Eventually(()=>!win.View().Across && mac.View().InputSession!=shared && win.View().LastStop.Contains("前台窗口"),"wrong foreground rejects key and preserves reason");
        if(pipEvents.Count!=4) throw new Exception("key leaked to other screen");
        mac.Run(new("retryPicture",pip,wid));
        await Eventually(()=>mac.View().Picture is {Live:true} fresh && fresh.Token!=pip,"explicit retry after camera disposal");
        var lastPreview=mac.View().Picture.Token;
        mac.Run(new("retryPicture",lastPreview,wid));
        mac.Run(new("stop"));
        if(mac.View().Switching) throw new Exception("pending retry survived disconnect");
        mac.Run(new("connect","",wid));
        await Eventually(()=>mac.View().CanPicture && mac.View().Picture==null && !win.View().Switching,"disconnect cancels pending retry");
        mac.Run(new("forget","",wid));
        if(mac.View().Scenes.Length!=0) throw new Exception("forgotten peer retained scenes");
        Console.WriteLine("PASS scene isolation, permission revocation, recommendation, overrides, rename, delete and review invalidation");
    }
    if(args is ["--collaboration"]) return;
    string savedToken="";
    for(int launch=0;launch<3;launch++)
    {
        using var m=new Link(ownMac,IPAddress.Loopback,"Mac",49701,49702,sender:true);
        using var w=new Link(ownWin,IPAddress.Loopback,"Windows",49702,49701,receiver:new InputSink(_=>true));
        m.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
        w.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
        if(launch==0)
        {
            m.Run(new("add"));w.Run(new("add"));w.Run(new("pair","127.0.0.1"));
            await Eventually(()=>m.View().Code!="" && w.View().Code==m.View().Code,"private pair code");
            m.Run(new("trustReverse","",m.View().Ticket,[1]));
            w.Run(new("trustReverse","",w.View().Ticket,[1]));
        }
        await Eventually(()=>w.View().Sharing.Count==2 && w.View().Board!=null,"paired text after launch "+launch);
        if(launch<2)
        {
            await Eventually(()=>w.View().ReverseToken!="" && !m.View().OnMac && w.View().ReverseToken!=savedToken,
                "new reverse token without approval after launch "+launch);
            savedToken=w.View().ReverseToken;
            if(launch==1) m.Run(new("deny","接收键鼠输入",w.View().Id));
        }
        else
        {
            await Task.Delay(900);
            if(w.View().ReverseRequest!="" || m.View().ReverseRequest!="" || m.View().Peers.Single().AutoReverse)
                throw new Exception("revocation ignored");
            Console.WriteLine("PASS revocation survives full restart without automatic request");
        }
    }
    for(int run=0;run<2;run++)
    {
        using var left=new Link(Path.Combine(root.FullName,"bothA"),IPAddress.Loopback,"A",49701,49702,sender:true);
        using var right=new Link(Path.Combine(root.FullName,"bothB"),IPAddress.Loopback,"B",49702,49701,receiver:new InputSink(_=>true));
        foreach(var node in new[]{left,right}) node.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
        if(run==0)
        {
            left.Run(new("add"));right.Run(new("add"));left.Run(new("pair","127.0.0.1"));
            await Eventually(()=>left.View().Code!="" && left.View().Code==right.View().Code,"shared pair code");
            foreach(var node in new[]{left,right}) node.Run(new("trustBoth","",node.View().Ticket,[1]));
        }
        await Eventually(()=>left.View().Shared && right.View().Shared && right.View().InputSession!=savedToken &&
            left.View().Sharing.Count==2 && !left.View().OnMac && !left.View().Across,"mutual pairing and neutral start "+run);
        if(run==0) left.Run(new("alignment","fit",right.View().Id));
        await Eventually(()=>left.View().Shared && right.View().Shared && left.View().Board?.Projected!=null &&
            right.View().Board?.FitSide==left.View().Board.FitSide,"fitted mode saved across restart "+run);
        savedToken=left.View().InputSession;
    }
    // Exercise both roles with a capped input dialect over real loopback TLS.
    foreach(int version in new[]{3,4,8,9})
    foreach(bool oldMac in new[]{false,true})
    {
        string test=$"V{version} "+(oldMac?"Mac":"Windows");
        using var m=new Link(Path.Combine(root.FullName,test+"A"),IPAddress.Loopback,"A",49701,49702,
            sender:true,inputVersion:oldMac?version:10);
        using var w=new Link(Path.Combine(root.FullName,test+"B"),IPAddress.Loopback,"B",49702,49701,
            receiver:new InputSink(_=>true){ Desktop=()=>(1280,800) },inputVersion:oldMac?10:version);
        foreach(var node in new[]{m,w}) {
            node.Run(new("screens",JsonSerializer.Serialize(new[]{rect})));
            node.Run(new("add"));
        }
        m.Run(new("pair","127.0.0.1"));
        await Eventually(()=>m.View().Code!="" && m.View().Code==w.View().Code,test+" pair");
        var newer=oldMac?w:m;
        var older=oldMac?m:w;
        newer.Run(new("trustBoth","",newer.View().Ticket));
        older.Run(new(version==8?"trust":"yes","",older.View().Ticket));
        await Eventually(()=>m.View().InputAvailable && w.View().InputAvailable,test+" input negotiated");
        if(m.View().CanFiles || w.View().CanFiles || m.View().CanPicture || w.View().CanPicture) throw new Exception("legacy picture");
        if(version==9) {
            await Eventually(()=>older.View().PadBlocked && older.View().ReverseAvailable && !older.View().CanFit,
                test+" one-sided sharing reports pad unavailable on first connection");
            older.Run(new(oldMac?"enableInput":"requestMac","",newer.View().Id));
            if(older.View().InputWanted || older.View().ReverseRequest!="" || older.View().Peers.Single().Grants.Length!=0)
                throw new Exception("blocked pad changed permissions");
            newer.Run(new("stopKeys","",older.View().Id));
            await Eventually(()=>!older.View().PadBlocked,test+" pad available after stop");
            continue;
        }
        if(version<5) {
            m.Run(new("enableInput","",w.View().Id));
            if(version==4) {
                await Eventually(()=>w.View().InputRequest!="",test+" manual request");
                w.Run(new("acceptInput",w.View().InputRequest,m.View().Id));
            } else w.Run(new("enableInput","",m.View().Id));
        }
        await Eventually(()=>m.View().InputSession!="" && m.View().InputSession==w.View().InputSession &&
            !newer.View().CanShare && !newer.View().PadBlocked && (version<5 || m.View().Edge!="") &&
            newer.View().Peers.Single() is {AutoInput:true,AutoReverse:true},test+" forward fallback retains preferences");
        newer.Run(new("endInput","",newer.View().InputSession));
        await Eventually(()=>!m.View().InputWanted && !w.View().InputWanted,test+" manual stop");
    }
    var legacyDir = Directory.CreateDirectory(Path.Combine(root.FullName,"legacy")).FullName;
    File.WriteAllText(Path.Combine(legacyDir,"devices.json"),"""
        {"Selected":"","Peers":[{"Id":"one","Name":"Same","Address":"192.0.2.1","Epoch":"a","Alias":"Laptop","Grants":["发送文本"]},
        {"Id":"two","Name":"Same","Address":"192.0.2.2","Epoch":"b"}]}
        """);
    using (var loaded = new Link(legacyDir,IPAddress.Loopback,"Test",0,0,sender:true))
    {
        loaded.Run(new("place","top","one"));
        var peers = loaded.View().Peers;
        if (peers[0].Placement!="top" || peers[1].Placement!="" || peers[0].Alias!="Laptop" ||
            !peers[0].Grants.SequenceEqual(["发送文本"])) throw new Exception("layout migration");
        Console.WriteLine("PASS old records retain grants and isolate same-name layouts");
    }
    using (var one=new Link(Path.Combine(root.FullName,"same1"),IPAddress.Loopback,"Mac1",49701,49702,sender:true))
    using (var two=new Link(Path.Combine(root.FullName,"same2"),IPAddress.Loopback,"Mac2",49702,49701,sender:true))
    {
        one.Run(new("add")); two.Run(new("add")); one.Run(new("pair","127.0.0.1"));
        for(int i=0;i<80 && (one.View().Code=="" || two.View().Code=="");i++) await Task.Delay(100);
        if(one.View().Code=="" || one.View().Code!=two.View().Code) throw new Exception("same role pairing");
        one.Run(new("yes","",one.View().Ticket)); two.Run(new("yes","",two.View().Ticket));
        for(int i=0;i<80 && (!one.View().Modern || !two.View().Modern);i++) await Task.Delay(100);
        one.Run(new("sync","文本",two.View().Id)); two.Run(new("sync","文本",one.View().Id));
        for(int i=0;i<80 && one.View().Sharing.Count!=2;i++) await Task.Delay(100);
        if(one.View().Sharing.Count!=2 || one.View().ReverseAvailable || two.View().ReverseAvailable)
            throw new Exception("same role capability mismatch");
        Console.WriteLine("PASS same role clipboard stays connected without reverse control");
    }
    using var expiry = new Link(Path.Combine(root.FullName,"expiry"), IPAddress.Loopback, "Test", 49703,49704,discoveryMs:500);
    expiry.Run(new("add"));
    using var a = new Link(Path.Combine(root.FullName,"a"), IPAddress.Loopback, "Same", 49701,49702,sender:true);
    var events = new System.Collections.Concurrent.ConcurrentQueue<Stroke>();
    int desktopWidth = 1080;
    var sink = new InputSink(s => { events.Enqueue(s); return true; }) {
        Desktop = () => (Volatile.Read(ref desktopWidth),1920)
    };
    Link OpenB(string folder) => new Link(Path.Combine(root.FullName,folder), IPAddress.Loopback, "Same", 49702,49701,receiver:sink);
    using var first = OpenB("b");
    var b = first;
    async Task Until(Func<bool> check, string label)
    {
        for (int i = 0; i < 120; i++)
        {
            if (check()) { Console.WriteLine("PASS " + label); return; }
            await Task.Delay(100);
        }
        throw new Exception(label + " " + a.View().Status + " / " + b.View().Status);
    }
    async Task Start()
    {
        a.Run(new("add"));
        b.Run(new("add"));
        a.Run(new("pair","127.0.0.1","left"));
        await Until(() => a.View().Code != "" && a.View().Code == b.View().Code, "mutual TLS + matching codes");
    }
    await Start();
    await Until(() => expiry.View().Remaining == 0 && expiry.View().Status.Contains("超时"), "expiry closes add mode");
    var old = a.View().Ticket;
    a.Run(new("yes","",old));
    await Task.Delay(500);
    b.Run(new("cancel","",b.View().Ticket));
    await Until(() => a.View().Remaining == 0 && a.View().Peers.Length + b.View().Peers.Length == 0, "one-sided approval cancelled");
    await Start();
    a.Run(new("yes","",old));
    b.Run(new("yes","",b.View().Ticket));
    await Task.Delay(800);
    await Until(() => a.View().Peers.Length == 0 && b.View().Peers.Length == 0, "stale confirmation");
    if (a.View().PairPlacement != "left" || b.View().PairPlacement != "") throw new Exception("pair draft");
    a.Run(new("yes","left",a.View().Ticket));
    await Until(() => a.View().Online == b.View().Id && b.View().Online == a.View().Id, "pair");
    var bid = b.View().Id;
    var aid = a.View().Id;
    if (a.View().Peers.Single().Placement != "left" || a.View().InputWanted || a.View().Peers.Single().Grants.Length != 0)
        throw new Exception("placement must not grant control");
    await Until(()=>a.View().ReverseAvailable && b.View().ReverseAvailable,"V6 reverse control negotiated");
    var reverseEvents=new System.Collections.Concurrent.ConcurrentQueue<Stroke>();
    a.ReverseReceived+=batch=>{ foreach(var stroke in batch.Events) reverseEvents.Enqueue(stroke); };
    b.Run(new("requestMac","",aid));
    await Until(()=>a.View().ReverseRequest!="","explicit reverse request");
    var firstRequest=a.View().ReverseRequest;
    a.Run(new("stopMac",firstRequest,bid));
    await Until(()=>b.View().ReverseRequest=="","Mac declined reverse control");
    b.Run(new("requestMac","",aid));
    await Until(()=>a.View().ReverseRequest!="" && a.View().ReverseRequest!=firstRequest,"fresh reverse request");
    a.Run(new("allowMac",firstRequest,bid));
    a.Run(new("enableInput","",bid));
    if (a.View().ReverseToken!="" || a.View().InputWanted) throw new Exception("stale approval or conflicting direction");
    a.Run(new("allowMac",a.View().ReverseRequest,bid));
    await Until(()=>b.View().ReverseToken!="","one-time reverse approval");
    var tokenMac=b.View().ReverseToken;
    b.Run(new("macInput","key,66,1","stale"));
    foreach(var stroke in new[]{"move,1,2","move,30,50","key,65,1","button,1,1","wheel,120,0"})
        b.Run(new("macInput",stroke,tokenMac));
    await Until(()=>reverseEvents.Any(s=>s.Kind=="wheel"),"Windows to Mac synthetic input");
    if(reverseEvents.Any(s=>s.X==66) || !reverseEvents.Contains(new Stroke("move",30,50)) ||
       !reverseEvents.Contains(new Stroke("button",1,1))) throw new Exception("reverse events");
    await Until(()=>b.View().ReverseRequest=="" && a.View().ReverseRequest=="","lost sender pulse stops reverse");
    b.Run(new("requestMac","",aid));
    await Until(()=>a.View().ReverseRequest!="","request after timeout");
    a.Run(new("allowMac",a.View().ReverseRequest,bid));
    await Until(()=>b.View().ReverseToken!="","new reverse token");
    b.Run(new("macInput","key,66,1",tokenMac));
    b.Run(new("suspend","lock"));
    await Until(()=>a.View().Online=="" && a.View().ReverseToken=="" && b.View().ReverseToken=="","disconnect clears both reverse sessions");
    b.Run(new("resume","lock"));
    await Until(()=>a.View().ReverseAvailable && b.View().ReverseAvailable,"reverse capable after reconnect");
    if (a.View().ReverseRequest!="" || b.View().ReverseRequest!="" || reverseEvents.Any(s=>s.X==66) ||
        a.View().Peers.Single().Grants.Length!=0) throw new Exception("reverse control resumed without consent");
    if(!b.View().Peers.Single().Grants.Contains("发送键鼠输入")) throw new Exception("missing reverse send grant");
    b.Run(new("deny","发送键鼠输入",aid));
    foreach (string side in new[] {"top","bottom","left","right"})
    {
        a.Run(new("place",side,bid));
        if (a.View().Peers.Single().Placement != side) throw new Exception("place " + side);
    }
    a.Run(new("place","unknown",bid));
    using (var reopened = new Link(Path.Combine(root.FullName,"a"),IPAddress.Loopback,"Same",0,0,sender:true))
        if (reopened.View().Peers.Single().Placement != "right" || reopened.View().InputWanted)
            throw new Exception("persistent layout");
    Console.WriteLine("PASS pair layout, four directions, invalid side and restart without control");
    a.Run(new("allow","接收音频",bid));
    a.Run(new("allow","发送键鼠输入",bid));
    a.Run(new("deny","发送键鼠输入",bid));
    a.Run(new("allow","未知功能",bid));
    a.Run(new("alias","Studio",bid));
    await Until(() => a.View().Peers.Single().Grants.SequenceEqual(["接收音频"]) &&
        b.View().Peers.Single().Grants.Length == 0, "direction, deny and unknown capability");
    a.Run(new("check","发送文本",bid));
    await Until(() => a.View().Status.Contains("本机未允许"), "local denial");
    a.Run(new("check","接收音频",bid));
    await Until(() => a.View().Status.Contains("另一台电脑未允许"), "remote denial");
    b.Run(new("allow","发送音频",aid));
    a.Run(new("check","接收音频",bid));
    await Until(() => a.View().Status.Contains("双方已允许"), "complementary grants");
    b.Run(new("deny","发送音频",aid));
    a.Run(new("check","接收音频",bid));
    await Until(() => a.View().Status.Contains("另一台电脑未允许"), "remote revocation");
    await Until(() => a.View().Clipboard && b.View().Clipboard,"negotiated clipboard");
    var inboxA = new System.Collections.Concurrent.ConcurrentQueue<Transfer>();
    var inboxB = new System.Collections.Concurrent.ConcurrentQueue<Transfer>();
    a.Received += inboxA.Enqueue;
    b.Received += inboxB.Enqueue;
    void Enable(Link target, string dir)
    {
        var peer = target.View().Online;
        target.Run(new("allow",dir,peer));
        target.Run(new("share",dir,peer));
    }
    static void Copy(Link target, string dir, byte[] data) =>
        target.Run(new("copy",dir,target.View().Sharing.GetValueOrDefault(dir) ?? "absent",data));
    var sample = System.Text.Encoding.UTF8.GetBytes("合成文本 🚲");
    Enable(a,"发送文本");
    await Task.Delay(550);
    Copy(a,"发送文本",sample);
    await Until(() => a.View().Sharing.Count == 0 && inboxB.IsEmpty,"no one-sided capture");
    Enable(b,"接收文本");
    await Until(() => a.View().Sharing.Count == 1 && b.View().Sharing.Count == 1,"one-way text ready");
    Copy(b,"发送文本",sample);
    Copy(a,"发送图片",[1,2,3]);
    await Task.Delay(650);
    if (!inboxA.IsEmpty || !inboxB.IsEmpty) throw new Exception("unauthorized clipboard delivery");
    for (int i=1;i<=2;i++)
    {
        Copy(a,"发送文本",sample);
        await Until(() => inboxB.Count == i && inboxB.Last().Data.SequenceEqual(sample), "explicit identical copy " + i);
    }
    Enable(a,"接收文本");
    Enable(b,"发送文本");
    Enable(b,"发送图片");
    Enable(a,"接收图片");
    await Until(() => a.View().Sharing.Count == 3 && b.View().Sharing.Count == 3,"reverse text and image opt-in");
    Copy(b,"发送文本",sample);
    await Until(() => inboxA.Count == 1 && inboxA.Last().Data.SequenceEqual(sample),"reverse text");
    byte[] picture = new byte[1024*1024+17];
    new Random(42).NextBytes(picture);
    Copy(b,"发送图片",picture);
    await Until(() => inboxA.Count == 2 && inboxA.Last().Data.SequenceEqual(picture),"binary framing over TLS");
    var previousSession = a.View().Sharing["发送文本"];
    a.Run(new("pause","发送文本",bid));
    await Until(() => b.View().Sharing.Count == 2 && !b.View().Wanted.Contains("接收文本"),"stop single direction");
    Enable(a,"发送文本");
    Enable(b,"接收文本");
    await Until(() => a.View().Sharing.Count == 3 && b.View().Sharing.Count == 3,"explicit restart");
    a.Run(new("copy","发送文本",previousSession,sample));
    Copy(b,"发送图片",new byte[4194305]);
    await Task.Delay(700);
    if (inboxB.Count != 2 || inboxA.Count != 2) throw new Exception("stale or oversize");
    a.Run(new("deny","接收图片",bid));
    await Until(() => b.View().Sharing.Count == 2 && !b.View().Wanted.Contains("发送图片"),"image revocation keeps text");
    Copy(a,"发送文本",[65]);
    Copy(b,"发送文本",[66]);
    await Until(() => inboxA.Count + inboxB.Count >= 5,"concurrent copy makes progress");
    await Task.Delay(600);
    if (inboxA.Count + inboxB.Count != 5) throw new Exception("concurrent copy conflict");
    a.Run(new("pauseAll"));
    await Until(() => a.View().Sharing.Count + b.View().Sharing.Count == 0, "stop both directions");
    await Until(() => a.View().InputAvailable && b.View().InputAvailable,"input negotiation");
    a.Run(new("startInput","",bid));
    if (a.View().InputWanted) throw new Exception("missing input grant");
    a.Run(new("sync","全部",bid));
    b.Run(new("sync","文本",aid));
    await Until(()=>a.View().Sharing.Count==2 && b.View().Sharing.Count==2,"quick text only");
    b.Run(new("sync","全部",aid));
    await Until(()=>a.View().Sharing.Count==4 && b.View().Sharing.Count==4,"quick full clipboard");
    async Task Approve()
    {
        await Until(()=>b.View().InputRequest != "" && b.View().RequestedEdge == a.View().Edge,"request matches placement");
        b.Run(RemoteInput.Toggle(b.View()));
    }
    a.Run(new("enableInput","left",bid));
    b.Run(new("enableInput","",aid));
    if (a.View().InputWanted || b.View().InputWanted) throw new Exception("stale layout or blind accept");
    a.Run(new("enableInput","right",bid));
    await Until(()=>b.View().InputRequest != "" && !b.View().InputWanted && a.View().InputSession=="","request alone grants no control");
    var staleApproval = RemoteInput.Toggle(b.View());
    b.Run(new("rejectInput",b.View().InputRequest,aid));
    await Until(()=>!a.View().InputWanted && b.View().Sharing.Count==4 && b.View().Peers.Single().Grants.All(x=>x!="接收键鼠输入"),"reject preserves clipboard without grant");
    a.Run(new("enableInput","right",bid));
    await Until(()=>b.View().InputRequest != "","retry request");
    b.Run(staleApproval);
    if (b.View().InputWanted) throw new Exception("stale approval");
    a.Run(new("endInput"));
    await Until(()=>b.View().InputRequest == "","withdraw pending request");
    a.Run(new("enableInput","right",bid));
    await Approve();
    await Until(()=>a.View().ExtendedInput && b.View().WindowsKey && a.View().WindowsKey && a.View().InputSession!="","quick edge start");
    a.Run(new("place","bottom",bid));
    if (a.View().Peers.Single().Placement!="right") throw new Exception("active placement changed");
    Copy(b,"发送文本",sample);
    await Until(()=>inboxA.Count + inboxB.Count == 6,"clipboard alongside approved input with four grants");
    foreach(var stroke in new[]{"enter,0,0","key,17,1","key,67,1","key,67,0","key,17,0","key,112,1","key,112,0",
        "button,3,1","move,500,600","horizontal,120,0","leave,0,0"})
        a.Run(new("input",stroke,a.View().InputSession));
    await Until(()=>events.Count==10 && events.Last()==new Stroke("button",3),"shortcut, function, horizontal and middle drag release");
    events.Clear();
    var streamToken = a.View().InputSession;
    a.Run(new("input","enter,0,0",streamToken));
    for (int i=1; i<=900; i++)
    {
        if (i==451) a.Run(new("input","button,1,1",streamToken));
        a.Run(new("input",$"move,{i},300",streamToken));
    }
    a.Run(new("input","leave,0,0",streamToken));
    await Until(()=>!b.View().Across && events.LastOrDefault()==new Stroke("button",1),"burst returns and releases");
    var burst = events.ToList();
    var down = burst.IndexOf(new Stroke("button",1,1));
    var positions = burst.Where(s=>s.Kind=="move").Select(s=>s.X).ToArray();
    if (down<1 || burst[down-1]!=new Stroke("move",450,300) || burst[^2]!=new Stroke("move",900,300)
        || !positions.SequenceEqual(positions.Distinct().Order()))
        throw new Exception("coalescing crossed a button boundary or replayed motion");
    events.Clear();
    a.Run(new("endInput"));
    await Until(()=>!b.View().InputWanted && b.View().Sharing.Count==4,"keyboard stop preserves clipboard");
    a.Run(new("pauseClipboard"));
    await Until(()=>b.View().Sharing.Count==0,"quick sync stop");
    var legacy = b.View() with { InputRequests = false };
    if (RemoteInput.Toggle(legacy).Action!="enableInput" || RemoteInput.Toggle(legacy with { InputWanted=true }).Action!="endInput")
        throw new Exception("legacy Windows wait and cancel");
    async Task<string> StartInput()
    {
        a.Run(new("startInput","",bid));
        await Approve();
        await Until(() => a.View().InputSession != "" && a.View().InputSession == b.View().InputSession,"explicit takeover");
        return a.View().InputSession;
    }
    async Task<string> StartEdge()
    {
        a.Run(new("startEdge","right",bid));
        await Approve();
        await Until(() => a.View().InputSession != "" && a.View().InputSession == b.View().InputSession &&
            b.View().Edge == "right" && a.View().DesktopWidth == 1080 && a.View().DesktopHeight == 1920,
            "edge negotiation with portrait desktop");
        return a.View().InputSession;
    }
    // Both platform lock handlers issue pauseAll. Exercise each side with held input.
    foreach (var locking in new[] { a, b })
    {
        var lockToken = await StartEdge();
        foreach (var stroke in new[]{"enter,0,0","key,91,1","key,86,1","key,86,0","key,91,0","key,17,1","button,1,1"})
            a.Run(new("input",stroke,lockToken));
        await Until(()=>events.Count==6,"Win+V followed by held Ctrl and mouse");
        locking.Run(new("pauseAll"));
        await Until(()=>!a.View().InputWanted && !b.View().InputWanted && !b.View().Across,
            "lock command stops both peers");
        a.Run(new("input","key,65,1",lockToken));
        await Task.Delay(300);
        if (a.View().Online!=bid || b.View().Online!=aid || a.View().InputWanted || b.View().InputWanted ||
            !events.SequenceEqual(new Stroke[]{new("key",91,1),new("key",86,1),new("key",86),new("key",91),
                new("key",17,1),new("button",1,1),new("button",1),new("key",17)}))
            throw new Exception("lock release, stale input or automatic restart");
        events.Clear();
    }
    Console.WriteLine("PASS sender and receiver lock commands release held input without replay");
    await StartInput();
    var oldStop = RemoteInput.Toggle(b.View());
    b.Run(oldStop);
    await Until(()=>!a.View().InputWanted && !b.View().InputWanted,"Windows panel stops active input");
    a.Run(new("startEdge","unknown",bid));
    if (a.View().InputWanted) throw new Exception("invalid edge");
    var edgeToken = await StartEdge();
    b.Run(oldStop);
    if (b.View().InputSession != edgeToken) throw new Exception("stale Windows stop");
    a.Run(new("input","key,65,1",edgeToken));
    await Until(() => !b.View().InputWanted && !a.View().InputWanted && events.IsEmpty,"no injection before entry");
    edgeToken = await StartEdge();
    foreach(var stroke in new[]{"enter,0,0","move,120,32767","key,17,1","button,1,1"})
        a.Run(new("input",stroke,edgeToken));
    await Until(()=>b.View().Across && events.Count==3,"edge enters control");
    a.Run(new("input","leave,0,0",edgeToken));
    await Until(()=>!b.View().Across && b.View().InputSession==edgeToken &&
        events.Skip(3).SequenceEqual(new Stroke[]{new("button",1),new("key",17)}),"return releases and keeps session");
    var returned = b.View();
    if (!RemoteInput.Returned(edgeToken,returned) ||
        RemoteInput.Returned("",returned) || RemoteInput.Returned("stale",returned) ||
        RemoteInput.Returned(edgeToken,returned with { Across=true }) ||
        RemoteInput.Returned(edgeToken,returned with { Edge="" }) ||
        RemoteInput.Returned(edgeToken,returned with { InputSession="" }))
        throw new Exception("cursor visibility transition");
    Console.WriteLine("PASS park Windows pointer only on same-session edge return");
    a.Run(new("input","enter,0,0",edgeToken));
    a.Run(new("input","key,16,1",edgeToken));
    await Until(()=>b.View().Across && events.Count==6,"re-entry without restart");
    Volatile.Write(ref desktopWidth,1920);
    await Until(()=>!a.View().InputWanted && !b.View().InputWanted && events.Count==7 &&
        events.Last()==new Stroke("key",16),"layout change releases and cancels");
    Volatile.Write(ref desktopWidth,0);
    a.Run(new("startEdge","left",bid));
    await Approve();
    await Until(()=>!a.View().InputWanted && !b.View().InputWanted,"receiver without edge dimensions fails closed");
    events.Clear();
    var token = await StartInput();
    foreach (var stroke in new[]{"key,16,1","key,16,1","button,1,1","move,500,900","wheel,-120,0"})
        a.Run(new("input",stroke,token));
    await Until(() => events.Count == 5,"ordered drag and repeat");
    b.Run(new("deny","接收键鼠输入",aid));
    await Until(() => !a.View().InputWanted && events.Count == 7,"receiver revoke releases once");
    if (!events.Skip(5).SequenceEqual(new Stroke[]{new("button",1),new("key",16)})) throw new Exception("release order");
    b.Run(new("allow","接收键鼠输入",aid));
    var fresh = await StartInput();
    a.Run(new("input","key,65,1",token));
    a.Run(new("input","key,66,1",fresh));
    await Until(() => events.Count == 9 && !b.View().InputWanted && events.Last() == new Stroke("key",66),"stale input ignored and stalled sender released");
    Enable(a,"发送文本");
    Enable(b,"接收文本");
    await Until(() => a.View().Sharing.Count == 1 && b.View().Sharing.Count == 1,"ready before disconnect");
    fresh = await StartInput();
    a.Run(new("input","button,2,1",fresh));
    await Until(() => events.Count == 10,"input alongside clipboard");
    b.Dispose();
    await Until(() => a.View().Online == "" && events.Count == 11 && events.Last() == new Stroke("button",2) && !a.View().InputWanted, "disconnect releases input");
    using var restored = OpenB("b");
    b = restored;
    await Until(() => a.View().Online == bid && b.View().Online == aid, "restart and automatic reconnect");
    await Until(() => a.View().Clipboard && b.View().Clipboard &&
        a.View().Wanted.Length + b.View().Wanted.Length == 0, "reconnect starts idle");
    await Until(() => b.View().InputAvailable && a.View().InputAvailable,"renegotiated input, no replay");
    fresh = await StartInput();
    a.Run(new("input","key,17,1",fresh));
    await Until(() => events.Count == 12,"held Ctrl before sender disconnect");
    a.Run(new("stop"));
    await Until(() => b.View().Online == "" && !b.View().InputWanted && events.Count == 13 &&
        events.Last() == new Stroke("key",17),"receiver releases on transport loss");
    b.Dispose();
    await Until(() => a.View().Online == "", "offline");
    using var replacement = OpenB("c");
    b = replacement;
    b.Run(new("add"));
    a.Run(new("connect","127.0.0.1",bid));
    await Until(() => a.View().Status.Contains("身份验证失败") && a.View().Peers.Single().Alias == "Studio"
        && b.View().Code == "" && a.View().Online == "", "same address, same name, different key");
    b.Run(new("stop"));
    b.Dispose();
    a.Run(new("forget","",bid));
    await Until(() => a.View().Peers.Length == 0, "offline revocation");
    using var stale = OpenB("b");
    b = stale;
    b.Run(new("connect","",aid));
    await Task.Delay(1200);
    await Until(() => a.View().Online == "" && b.View().Online == "", "revoked credentials");
    b.Run(new("forget","",aid));
    await Start();
    a.Run(new("yes","",a.View().Ticket));
    b.Run(new("yes","",b.View().Ticket));
    await Until(() => a.View().Online == bid && b.View().Online == aid &&
        a.View().Peers.Single().Grants.Length == 0 && a.View().Peers.Single().Placement == "", "new pairing resets permissions and layout");
    void Screens(Link l,string screen) => l.Run(new("screens",screen));
    const string leftPanel="""[{"Key":"A","X":0,"Y":0,"W":1280,"H":800},{"Key":"B","X":0,"Y":-800,"W":1280,"H":800}]""";
    const string portrait="""[{"Key":"C","X":0,"Y":0,"W":1080,"H":1920}]""";
    Volatile.Write(ref desktopWidth,1080);
    Screens(a,leftPanel);
    Screens(b,portrait);
    await Until(()=>a.View().Board!=null && b.View().Board!=null && a.View().Modern,"V5 topology");
    var key=a.View().Board.Key;
    b.Run(new("arrange",key+",-1100,-670",aid));
    await Until(()=>a.View().Board?.Shift==new Offset(-1080,-670) &&
        b.View().Board?.Shift==a.View().Board.Shift,"receiver drag, snap and synchronize");
    a.Run(new("arrange",key+",1260,-890",bid));
    await Until(()=>b.View().Board?.Shift==new Offset(1280,-890),"sender drag and stagger");
    await Until(()=>a.View().CanCrossMac && b.View().CanCrossMac,"V7 edge capability");
    var beforeFit=a.View().Board.Shift;
    b.Run(new("alignment","fit",aid));
    await Until(()=>a.View().Board?.FitSide=="right" && b.View().Board?.Projected?[0].H==1600,"Windows aligns both screen groups");
    a.Run(new("arrange",key+",-1480,-890",bid));
    await Until(()=>a.View().Board?.FitSide=="left" && b.View().Board?.FitSide=="left" &&
        a.View().Board?.Shift==beforeFit,"aligned drag changes side without overwriting custom offset");
    a.Run(new("alignment","custom",bid));
    await Until(()=>a.View().Board?.FitSide=="" && b.View().Board?.FitSide=="" &&
        b.View().Board?.Shift==beforeFit && a.View().Board?.Shift==beforeFit,"restore staggered offsets after alignment");
    await Task.Delay(600);
    b.Run(new("requestMacEdge","",aid));
    await Until(()=>a.View().MacEdge && a.View().ReverseRequest!="" && b.View().Peers.Single().Grants.Contains("发送键鼠输入"),"edge request grants send independently of pad");
    a.Run(new("allowMac",a.View().ReverseRequest,bid));
    await Until(()=>b.View().ReverseToken!="","edge approval");
    var macEdgeToken=b.View().ReverseToken;
    reverseEvents.Clear();
    void EdgeEvent(string value)=>b.Run(new("macInput",value,macEdgeToken));
    EdgeEvent("enter,0,0"); EdgeEvent("move,400,500"); EdgeEvent("key,65,1"); EdgeEvent("key,65,0");
    await Until(()=>a.View().OnMac && reverseEvents.Count==4,"edge takeover and input");
    EdgeEvent("leave,0,0");
    await Until(()=>!a.View().OnMac && reverseEvents.Count==5 && a.View().MacEdge,"return without ending approval");
    EdgeEvent("enter,0,0");
    await Until(()=>a.View().OnMac,"re-enter Mac");
    b.Run(new("beside","left",aid));
    await Until(()=>!a.View().MacEdge && !b.View().MacEdge && !a.View().OnMac,"layout change releases reverse control");
    await Until(()=>a.View().Board?.Shift.X==-1080 && a.View().Board?.Shift==b.View().Board?.Shift,
        "both received new position before next edit");
    EdgeEvent("key,66,1");
    if(reverseEvents.Any(x=>x.X==66)) throw new Exception("stale crossing");
    a.Run(new("arrange",key+",1260,-890",bid));
    await Until(()=>b.View().Board?.Shift==new Offset(1280,-890),"restore test layout");
    await Task.Delay(600);
    // Per-pair decisions survive a transport loss. A new token must not inherit held input.
    b.Run(new("rememberMac","",aid));
    await Until(()=>a.View().MacEdge && a.View().ReverseToken=="","temporary approval did not upgrade");
    a.Run(new("trustMac",a.View().ReverseRequest,bid));
    await Until(()=>b.View().ReverseToken!="" && a.View().Peers.Single().AutoReverse &&
        b.View().Peers.Single().AutoReverse,"remember Windows keyboard on both ends");
    var remembered=b.View().ReverseToken;
    b.Run(new("macInput","enter,0,0",remembered));
    await Until(()=>a.View().OnMac,"takeover before reconnect");
    b.Run(new("suspend","lock"));
    await Until(()=>a.View().Online=="","release on lock before automatic recovery");
    b.Run(new("resume","lock"));
    await Until(()=>b.View().ReverseToken!="" && b.View().ReverseToken!=remembered && !a.View().OnMac,
        "remembered reverse edge resumes idle with fresh token");
    b.Run(new("stopMac",b.View().ReverseRequest,aid));
    await Until(()=>a.View().ReverseRequest=="" && !b.View().Peers.Single().AutoReverse,"sender stop disables automatic restart");
    b.Run(new("rememberMac","",aid));
    await Until(()=>b.View().ReverseToken!="","manual on needs no second approval");
    a.Run(new("disableMac","",bid));
    await Until(()=>b.View().ReverseRequest=="" && !a.View().Peers.Single().AutoReverse,"receiver can stop anytime");
    b.Run(new("disableMac","",aid));
    b.Run(new("requestMac","",aid));
    await Until(()=>a.View().ReverseRequest!="" && a.View().ReverseToken=="","pad requires its own first opt-in");
    a.Run(new("trustMac",a.View().ReverseRequest,bid));
    await Until(()=>b.View().ReverseToken!="","remember pad");
    b.Run(new("deny","发送键鼠输入",aid));
    await Until(()=>a.View().ReverseRequest=="" && !b.View().Peers.Single().Grants.Contains("发送键鼠输入"),"sender revocation closes pad");
    b.Run(new("requestMac","",aid));
    await Until(()=>b.View().ReverseToken!="" && b.View().Peers.Single().Grants.Contains("发送键鼠输入"),"explicit reopen restores send grant with trusted pad");
    a.Run(new("deny","接收键鼠输入",bid));
    await Until(()=>b.View().ReverseRequest=="" && !a.View().Peers.Single().PadTrusted,"revoke clears remembered pad");
    foreach(var end in new[]{a,b})
    {
        string target=end==a?bid:aid;
        end.Run(new("clipKind","图片",target,[1]));
        end.Run(new("clipKind","文本",target,[1]));
    }
    await Until(()=>b.View().Sharing.Count==4,"separate text and image switches");
    a.Run(new("clipKind","文本",bid,[0]));
    await Until(()=>a.View().Sharing.Count==2 && a.View().Sharing.Keys.All(k=>k.EndsWith("图片")),"text off keeps images");
    a.Run(new("pauseClipboard")); b.Run(new("pauseClipboard"));
    a.Run(new("remember","全部",bid));
    b.Run(new("remember","文本",aid));
    a.Run(new("always","",bid));
    await Until(()=>b.View().InputRequest!="" && a.View().InputSession=="","no automatic escalation");
    b.Run(new("always",b.View().InputRequest,aid));
    await Until(()=>a.View().InputSession!="" && a.View().Sharing.Count==2,"remember trusted edge and text");
    var heldToken=a.View().InputSession;
    a.Run(new("input","enter,0,0",heldToken));
    a.Run(new("input","key,65,1",heldToken));
    await Until(()=>b.View().Across && events.Last()==new Stroke("key",65,1),"active before sleep");
    b.Run(new("suspend","lock"));
    b.Run(new("suspend","sleep"));
    b.Run(new("resume","sleep"));
    await Until(()=>a.View().Online=="" && events.Last()==new Stroke("key",65),"lock releases and blocks wake");
    b.Run(new("resume","lock"));
    await Until(()=>a.View().InputSession!="" && a.View().InputSession!=heldToken && !b.View().Across &&
        b.View().Sharing.Count==2,"unlock restores readiness only");
    heldToken=a.View().InputSession;
    Screens(a,"[]");
    await Until(()=>b.View().InputSession=="" && a.View().Board==null,"hot unplug releases");
    Screens(a,leftPanel);
    await Until(()=>a.View().InputSession!="" && a.View().InputSession!=heldToken &&
        a.View().Board?.Shift==new Offset(1280,-890),"replug restores saved desk and fresh session");
    heldToken=a.View().InputSession;
    b.Run(new("beside","top",aid));
    await Until(()=>a.View().InputSession!="" && a.View().InputSession!=heldToken &&
        a.View().Board?.Shift==b.View().Board?.Shift && b.View().Sharing.Count==2,"live reposition preserves clipboard");
    heldToken=a.View().InputSession;
    Screens(b,portrait.Replace("C","D"));
    await Until(()=>a.View().InputSession!="" && a.View().InputSession!=heldToken &&
        a.View().Board?.Target[0].Key=="D","equal size display change forces renegotiation");
    a.Run(new("arrange",key+",-1080,-670",bid));
    if (a.View().Board.Shift==new Offset(-1080,-670)) throw new Exception("stale drag accepted");
    heldToken=a.View().InputSession;
    Screens(a,"[]");
    Screens(a,leftPanel);
    await Until(()=>a.View().InputSession!="" && a.View().InputSession!=heldToken,
        "coalesced detach and attach recovers same arrangement");
    a.Run(new("identify"));
    await Until(()=>b.View().Flash==1 && a.View().Flash==1,"identify both desktops without echo");
    a.Run(new("pauseClipboard"));
    a.Run(new("endInput"));
    await Until(()=>!b.View().InputWanted && b.View().Sharing.Count==0,"manual stop wins");
    b.Run(new("suspend","lock"));
    b.Run(new("resume","lock"));
    await Until(()=>a.View().Board!=null && b.View().Online==aid,"reconnect after stop");
    await Task.Delay(1200);
    if (a.View().InputWanted || a.View().Sharing.Count!=0) throw new Exception("stop was undone");
    Console.WriteLine("PASS stopped features stay disabled");
    a.Run(new("forget","",bid));
    b.Run(new("forget","",aid));
    await Start();
    a.Run(new("trust","",a.View().Ticket,[1]));
    b.Run(new("trust","",b.View().Ticket,[1]));
    await Until(()=>a.View().InputSession!="" && b.View().Sharing.Count==2 && b.View().InputRequest=="",
        "one pairing confirms remembered input and text");
    b.Dispose();
    await Until(()=>a.View().Online=="" && a.View().Peers.Single().LastDesk!=null,"offline preview retained");
    // On the isolated receiver, simulate a stored address which no longer works.
    var db=Path.Combine(root.FullName,"b","devices.json");
    var saved=JsonSerializer.Deserialize<Registry>(File.ReadAllText(db));
    var staleAddress=saved.Peers.Single() with { Address="127.0.0.2" };
    File.WriteAllText(db,JsonSerializer.Serialize(saved with { Peers=[staleAddress] }));
    using var restarted=OpenB("b");
    b=restarted;
    b.ObserveHint("127.0.0.1",Link.Hint(staleAddress,aid,150),150);
    if (b.View().Peers.Single().Address!="127.0.0.2") throw new Exception("hint persisted before TLS");
    Screens(b,portrait);
    await Until(()=>a.View().InputSession!="" && b.View().Sharing.Count==2 && !b.View().Across,
        "receiver restart restores opted-in features");
    if(b.View().Peers.Single().Address!="127.0.0.1" || b.View().Online!=aid ||
        !b.View().Peers.Single().AutoInput) throw new Exception("authenticated relocation");
    Console.WriteLine("PASS stale address updated after TLS and retained pairing preferences");
    b.Run(new("deny","接收键鼠输入",aid));
    await Until(()=>!a.View().InputWanted && !b.View().Peers.Single().AutoInput,"revocation removes persistent permission");
    b.Run(new("suspend","lock"));
    await Until(()=>a.View().Online=="","lock again");
    b.Run(new("resume","lock"));
    await Until(()=>a.View().Sharing.Count==2 && a.View().Board!=null,"other features restored");
    await Task.Delay(600);
    if (b.View().InputRequest!="" || a.View().InputWanted) throw new Exception("re-request after revoke");
    Console.WriteLine("PASS no prompt or control after receiver revocation");
    b.Run(new("requestMac","",aid));
    await Until(()=>a.View().ReverseRequest!="","reverse request alongside text sync");
    a.Run(new("allowMac",a.View().ReverseRequest,bid));
    await Until(()=>b.View().ReverseToken!="" && b.View().Sharing.Count==2,"text stays on during reverse session");
    a.Run(new("deny","接收键鼠输入",bid));
    await Until(()=>a.View().ReverseToken=="" && b.View().ReverseToken=="" && b.View().Sharing.Count==2,
        "reverse revocation stops only input");
    await Until(()=>a.View().CanShare && b.View().CanShare,"mutual input advertised");
    a.Run(new("shareKeys","",bid));
    await Until(()=>b.View().PadBlocked && b.View().ReverseAvailable && b.View().InputAvailable,"one-sided sharing blocks pad explicitly");
    b.Run(new("requestMac","",aid));
    if(b.View().InputRequest!="" || b.View().ReverseRequest!="" || a.View().Shared)
        throw new Exception("one-way trust must not authorize mutual input");
    b.Run(new("shareKeys","",aid));
    await Until(()=>a.View().Shared && b.View().Shared && a.View().InputSession==b.View().ReverseToken,"one mutual session");
    var dual=a.View().InputSession;
    using var keepAlive=new System.Threading.Timer(_=>{
        a.Run(new("input","pulse",a.View().InputSession));
        b.Run(new("macInput","pulse",b.View().ReverseToken));
    },null,0,150);
    var order=new System.Collections.Concurrent.ConcurrentQueue<string>();
    void WindowsState(Snapshot state) {
        if(state.Across) order.Enqueue(events.LastOrDefault()==new Stroke("move",555,666) ? "landed":"early");
    }
    void MacState(Snapshot state) { if(state.OnMac) order.Enqueue("shown"); }
    void MacBatch(ReverseBatch batch) {
        if(batch.Events is [{ Kind:"enter" }, { Kind:"move", X:101,Y:202 }, ..]) order.Enqueue("position");
    }
    b.Changed+=WindowsState;
    a.Run(new("input","enterAt,555,666",dual));
    await Until(()=>b.View().Across && order.TryPeek(out var s) && s=="landed","Windows lands before ownership notification");
    b.Changed-=WindowsState;
    order.Clear();
    a.Run(new("input","key,65,1",dual));
    await Until(()=>b.View().Across && events.Last()==new Stroke("key",65,1),"Mac crosses first");
    a.Run(new("input","leave,0,0",dual));
    await Until(()=>!b.View().Across && events.Last()==new Stroke("key",65,0),"leave releases held input");
    a.Changed+=MacState;
    a.ReverseReceived+=MacBatch;
    b.Run(new("macInput","enterAt,101,202",dual));
    b.Run(new("macInput","move,303,404",dual));
    await Until(()=>a.View().OnMac && reverseEvents.Last()==new Stroke("move",303,404),"Windows crosses without switching modes");
    a.Changed-=MacState;
    a.ReverseReceived-=MacBatch;
    if(!order.Take(2).SequenceEqual(new[]{"position","shown"})) throw new Exception("split or hidden landing");
    Console.WriteLine("PASS Mac receives entry and first position together before state, preserving follow-up motion");
    b.Run(new("macInput","leave,0,0",dual));
    await Until(()=>!a.View().OnMac && a.View().InputSession==dual,"return to neutral");
    a.Run(new("input","enter,0,0",dual));
    b.Run(new("macInput","enter,0,0",dual));
    await Until(()=>a.View().Shared && b.View().Shared && a.View().InputSession!=dual && !a.View().Across && !b.View().OnMac,"simultaneous entry releases both");
    a.Run(new("input","enter,0,0",dual));
    await Task.Delay(220);
    if(b.View().Across) throw new Exception("old shared session replayed");
    a.Run(new("suspend","lock"));
    await Until(()=>!b.View().Shared,"mutual session stops on lock");
    a.Run(new("resume","lock"));
    await Until(()=>a.View().Shared && b.View().Shared && !a.View().OnMac && !b.View().Across,"automatic neutral reconnect");
    var previousToken=b.View().ReverseRequest;
    b.Run(new("captureLost",previousToken,aid,[2]));
    await Until(()=>a.View().Shared && b.View().Shared && a.View().InputSession==b.View().ReverseToken &&
        b.View().ReverseToken!=previousToken && b.View().LastStop.Contains("指针") &&
        !a.View().Across && !b.View().OnMac,"capture loss returns to idle without disabling sharing");
    var lost=a.View().InputSession;
    a.Run(new("input","enter,0,0",lost));
    a.Run(new("input","key,65,1",lost));
    await Until(()=>b.View().Across && events.Last()==new Stroke("key",65,1),"held key before Mac capture loss");
    a.Run(new("captureLost",lost,bid,[4]));
    if(!a.View().LastStop.Contains("主线程排队超时")) throw new Exception("lost Mac queue diagnosis");
    await Until(()=>a.View().Shared && a.View().InputSession!=lost && a.View().InputSession==b.View().ReverseToken &&
        a.View().Peers.Single() is {AutoInput:true,AutoReverse:true} && !b.View().Across &&
        events.Last()==new Stroke("key",65,0),"Mac interruption releases and restores neutral session");
    a.Run(new("captureLost",lost,bid));
    if(!a.View().Shared) throw new Exception("stale capture loss");
    b.Run(new("stopMac",b.View().ReverseRequest,aid,[1]));
    if(!b.View().LastStop.Contains("紧急停止")) throw new Exception("missing local interruption reason");
    await Until(()=>!a.View().Shared && !b.View().Shared && !b.View().Peers.Single().AutoInput && !b.View().Peers.Single().AutoReverse,"Esc stops both directions");
    b.Run(new("shareKeys","",aid));
    await Until(()=>a.View().Shared && b.View().Shared,"one switch to resume");
    a.Run(new("deny","接收键鼠输入",bid));
    await Until(()=>!a.View().Shared && !b.View().Shared && b.View().Sharing.Count==2 && !a.View().Peers.Single().AutoInput,"mutual revocation keeps clipboard");
    keepAlive.Change(-1,-1);
    a.Run(new("stop"));
    await Until(() => b.View().Online == "" && a.View().Peers.Length == 1, "stop retains trust");
    b.Dispose();
    using var incompatible = new Link(Path.Combine(root.FullName,"b"), IPAddress.Loopback, "Same", 49702,49701,protocolVersion:3);
    b = incompatible;
    a.Run(new("connect","",bid));
    await Until(() => a.View().Status.Contains("协议不兼容") && a.View().Online == "" &&
        b.View().Online == "", "incompatible version fails closed");
}
finally { root.Delete(true); }

sealed class TestScreen(Action close) : IPictureSource
{
    public byte[] Next() { var b=new byte[96000]; b[0]=7; b[^1]=93; return b; }
    public void Dispose() => close();
}

sealed class SlowStream : MemoryStream
{
    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> data,CancellationToken ct=default)
    {
        if(data.Length>1) await Task.Delay(10+data.Length*1000/524288,ct);
        await base.WriteAsync(data,ct);
    }
}
