using Devices;
using System.Net;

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
    await Until(() => a.View().Status.Contains("对端未允许"), "remote denial");
    b.Run(new("allow","发送音频",aid));
    a.Run(new("check","接收音频",bid));
    await Until(() => a.View().Status.Contains("双方已允许"), "complementary grants");
    b.Run(new("deny","发送音频",aid));
    a.Run(new("check","接收音频",bid));
    await Until(() => a.View().Status.Contains("对端未允许"), "remote revocation");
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
