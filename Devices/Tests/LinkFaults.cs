using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Devices;

static class LinkFaults
{
    sealed class Screen:IPictureSource
    {
        public byte[] Next()=>new byte[24576];
        public void Dispose(){}
    }

    static async Task Wait(Func<bool> check,string tag,int ms=15000){
        var watch=Stopwatch.StartNew();
        while(!check()){
            if(watch.ElapsedMilliseconds>=ms)throw new TimeoutException(tag);
            await Task.Delay(10);
        }
    }

    internal static void PollHeaders()
    {
        var empty=new Link.Offer(new(),7,"","",0,"S1","","",0,0,11);
        string Pack(Link.Offer value)=>"poll/"+System.Text.Json.JsonSerializer.Serialize(value,Link.OfferJson);
        var valid=Pack(empty);
        if(Link.ReadPoll("ping",true)!=null || Link.ReadPoll(valid,true)?.Clock!=7)throw new Exception("poll format");
        var codec=new Link.PollCodec();
        var wants=new Dictionary<string,string>{{"发送文本",new string('1',32)}};
        var a=empty with {Wants=codec.Snapshot(wants)};
        var first=codec.Encode(a);
        var decoded=codec.Decode(first,true);
        if(decoded?.Wants["发送文本"]!=wants["发送文本"] ||
            !ReferenceEquals(first,codec.Encode(empty with {Wants=codec.Snapshot(wants)})) ||
            !ReferenceEquals(decoded,codec.Decode(first,true)))throw new Exception("unchanged poll");
        wants["发送文本"]=new string('2',32);
        var b=empty with {Wants=codec.Snapshot(wants)};
        if(b.Wants==a.Wants || codec.Decode(codec.Encode(b),true)?.Wants["发送文本"]!=wants["发送文本"] ||
            codec.Decode(codec.Encode(b with {Clock=8}),true)?.Clock!=8 ||
            codec.Decode(codec.Encode(b with {B=true}),true)?.B!=true ||
            codec.Decode("ping",true)!=null)throw new Exception("stale poll");
        Console.WriteLine("PASS repeated polls reuse only identical headers, rotated grant, clock and input changes observed");
        foreach(var pair in new[]{
            (valid,false),(valid+new string(' ',513),true),(valid+new string('字',175),true),
            (Pack(empty with {Direction="发送文本",Length=1}),true),(Pack(empty with {Key="stale"}),true),
            (Pack(empty with {Clock=-1}),true),(Pack(empty with {Wants=new(){{"unknown","no"}}}),true)}){
            codec.Decode(valid,true);
            try{codec.Decode(pair.Item1,pair.Item2);}
            catch(InvalidDataException){continue;}
            throw new Exception("unsupported poll accepted");
        }
        Console.WriteLine("PASS negotiated polls only, UTF-8 size bound, no stale keys, data or invalid offers");
    }

    static async Task Polls(Link sender,Link target,SlowClipboard.Relay relay,
        ConcurrentQueue<Stroke> input,ConcurrentQueue<Transfer> clipboard)
    {
        bool Both(Func<Snapshot,bool> pred)=>pred(sender.View()) && pred(target.View());
        string targetId=target.View().Id,senderId=sender.View().Id;
        string key=sender.View().InputSession;
        void Send(string value)=>sender.Run(new("input",value,key));
        relay.Latency=30;
        Send("enter,0,0");
        Send("move,1,1");
        await Wait(()=>input.Contains(new("move",1,1)),"first move");
        int start=relay.Delayed;
        var samples=new List<long>();
        for(int i=2;i<=13;i++){
            var timer=Stopwatch.StartNew();
            Send($"move,{i},1");
            await Wait(()=>input.Contains(new("move",i,1)),"move after poll");
            samples.Add(timer.ElapsedMilliseconds);
        }
        int reads=relay.Delayed-start;
        relay.Latency=0;
        Send("leave,0,0");
        await Wait(()=>Both(s=>s.Shared && !s.Across && !s.OnMac),"leave");
        samples.Sort();
        Console.WriteLine($"STATS poll movements={samples.Count} delayed reads={reads} latency=30ms p50={samples[5]}ms max={samples[^1]}ms");
        if(reads>6*samples.Count || input.Count(e=>e.Kind=="move")!=13)
            throw new Exception("unexpected exchanges or duplicate moves");
        Console.WriteLine("PASS ordered motion uses fewer round trips while permissions are unchanged");

        sender.Run(new("allow","发送文件",targetId));
        target.Run(new("deny","接收文件",senderId));
        sender.Run(new("check","发送文件",targetId));
        await Wait(()=>sender.View().Status.Contains("另一台电脑未允许"),"remote refusal");
        target.Run(new("allow","接收文件",senderId));
        await Task.Delay(120);
        sender.Run(new("check","发送文件",targetId));
        target.Run(new("check","接收文件",senderId));
        await Wait(()=>Both(s=>s.Status.Contains("双方已允许")),"crossing probes");
        sender.Run(new("deny","发送文件",targetId));
        sender.Run(new("check","发送文件",targetId));
        await Wait(()=>sender.View().Status.Contains("本机未允许"),"local refusal");
        Console.WriteLine("PASS optional polling preserves remote refusal, concurrent checks and local refusal");

        for(int i=0;i<12;i++){
            var expected=target.View().Flash+1;
            var data=new byte[32768+(i%3)+1];
            Array.Fill(data,(byte)(65+i));
            if(i%2==0)sender.Run(new("identify"));
            sender.Run(new("copy","发送文本",sender.View().Sharing["发送文本"],data));
            if(i%2==1)sender.Run(new("identify"));
            await Wait(()=>target.View().Flash==expected && !clipboard.IsEmpty,"update plus clipboard");
            if(!clipboard.TryDequeue(out var message) || !message.Data.SequenceEqual(data))throw new Exception("clipboard payload");
            await Task.Delay(60);
            if(!clipboard.IsEmpty || !Both(s=>s.Shared && s.InputSession==key) || relay.Connections!=1)
                throw new Exception("replayed payload or session interrupted");
        }
        Console.WriteLine("PASS crossed display updates and multi-round clipboard payloads, 12/12 once on one TLS session");
    }

    public static async Task Run(bool pollOnly=false){
        var root=Directory.CreateTempSubdirectory("DualDeskNetworkTrial-");
        try{await Check(root.FullName,pollOnly);}
        finally{root.Delete(true);}
    }

    static async Task Check(string root,bool pollOnly){
        var input=new ConcurrentQueue<Stroke>();
        var clipboard=new ConcurrentQueue<Transfer>();
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var target=new Link(Path.Combine(root,"target"),IPAddress.Loopback,"Target",port,0,
            receiver:new InputSink(e=>{input.Enqueue(e);return true;}),capture:_=>new Screen());
        using var relay=new SlowClipboard.Relay(port);
        using var sender=new Link(Path.Combine(root,"sender"),IPAddress.Loopback,"Sender",0,relay.Port,sender:true);
        var pair=new[]{target,sender};
        bool Both(Func<Snapshot,bool> pred)=>pair.All(n=>pred(n.View()));
        int listen=1;
        using var pulse=new Timer(_=>{
            sender.Run(new("input","pulse",sender.View().InputSession));
            if(Volatile.Read(ref listen)!=0)target.Run(new("macInput","pulse",target.View().InputSession));
        },null,0,160);
        int frames=0;
        sender.Frame+=f=>{
            Interlocked.Increment(ref frames);
            sender.Run(new("displayed",f.PictureToken,sender.View().Online));
        };
        target.Received+=clipboard.Enqueue;
        foreach(var n in pair){
            n.Run(new("screens","""[{"Key":"Panel","X":0,"Y":0,"W":1280,"H":720}]"""));
            n.Run(new("add"));
        }
        sender.Run(new("pair","127.0.0.1"));
        await Wait(()=>target.View().Code!="" && target.View().Code==sender.View().Code,"pair");
        foreach(var n in pair)n.Run(new("trustBoth","",n.View().Ticket,[1]));
        await Wait(()=>Both(s=>s.Shared && s.Sharing.Count==2 && s.FileClipboard!=null),"ready");
        string targetId=target.View().Id,senderId=sender.View().Id;
        if(pollOnly){
            await Polls(sender,target,relay,input,clipboard);
            return;
        }
        Stroke[] down=[new("key",17,1),new("key",16,1),new("key",18,1),new("key",91,1),new("button",1,1)];
        var edges=down.Concat(down.Reverse().Select(e=>e with {Y=0})).ToArray();
        void Send(string eventText,string key)=>sender.Run(new("input",eventText,key));
        async Task<string> Hold(){
            input.Clear();
            string key=sender.View().InputSession;
            Send("enter,0,0",key);
            Send("move,17,39",key);
            foreach(var e in down)Send($"{e.Kind},{e.X},1",key);
            await Wait(()=>input.Contains(down[^1]),"modifier hold");
            return key;
        }
        async Task Verify(string key){
            await Wait(()=>Both(s=>s.Shared && !s.OnMac && !s.Across && s.InputSession!=key && s.Sharing.Count==2),"neutral reconnect",20000);
            Send("enter,0,0",key);
            Send("key,88,1",key);
            await Task.Delay(250);
            if(!input.Where(e=>e.Kind is "key" or "button").SequenceEqual(edges) ||
               !Both(s=>s.Shared && !s.OnMac && !s.Across) || !clipboard.IsEmpty)throw new Exception("stale input or clipboard");
        }
        // Both idle and active are now below the lease at two 380 ms
        // exchanges. Preserve the original delay and also cross the deadline.
        string idle=sender.View().InputSession;
        int changes=0;
        void Observe(Snapshot s){if(s.InputSession!=idle)Interlocked.Increment(ref changes);}
        foreach(var n in pair)n.Changed+=Observe;
        var beats=new ConcurrentQueue<long>();
        void MacBeat(ReverseBatch b){
            if(b.Token==idle && b.Events.Length==0)beats.Enqueue(Environment.TickCount64);
        }
        sender.ReverseReceived+=MacBeat;
        beats.Enqueue(Environment.TickCount64);
        relay.Latency=380;
        await Wait(()=>Volatile.Read(ref relay.Delayed)>=28,"delayed messages");
        relay.Latency=0;
        long traffic=Interlocked.Read(ref relay.Traffic);
        await Wait(()=>Interlocked.Read(ref relay.Traffic)>traffic+6000,"normal pace");
        sender.ReverseReceived-=MacBeat;
        long[] stamps=beats.ToArray();
        long gap=stamps.Zip(stamps.Skip(1),(a,b)=>b-a).DefaultIfEmpty(9999).Max();
        foreach(var n in pair)n.Changed-=Observe;
        if(changes!=0 || !Both(s=>s.Shared && s.InputSession==idle && !s.Across && !s.OnMac) ||
           !input.IsEmpty || relay.Connections!=1)
            throw new Exception($"idle changed {changes} times with {relay.Delayed} delayed reads, {target.View().LastStop}");
        if(gap>=1200)throw new Exception($"Mac receiver heartbeat gap {gap}ms");
        Console.WriteLine($"PASS Mac idle heartbeat gap at most {gap}ms");
        Send("enter,0,0",idle);
        Send("key,88,1",idle);
        Send("key,88,0",idle);
        Send("leave,0,0",idle);
        await Wait(()=>input.Contains(new("key",88,0)),"first tap");
        if(!input.SequenceEqual(new Stroke[]{new("key",88,1),new("key",88,0)}) ||
           !Both(s=>s.Shared && s.InputSession==idle && !s.Across && !s.OnMac))throw new Exception("first input after slow idle");
        Console.WriteLine($"PASS {relay.Delayed} encrypted reads delayed 380ms each, idle session unchanged and first key applied once");
        {
            string key=await Hold();
            int start=relay.Delayed;
            relay.Latency=380;
            await Wait(()=>relay.Delayed>=start+12,"ongoing progress");
            if(input.Contains(edges[^1]) || !Both(s=>s.Shared && s.InputSession==key))
                throw new Exception("premature release on compact rounds");
            Console.WriteLine("PASS held modifiers and mouse remain under the lease with 380ms per relay read");
            var watch=Stopwatch.StartNew();
            relay.Latency=760;
            await Wait(()=>input.Contains(edges[^1]),"busy deadline despite progress",3600);
            relay.Latency=0;
            long release=watch.ElapsedMilliseconds;
            await Verify(key);
            Console.WriteLine($"PASS 760ms per relay read while held, all modifiers and mouse released by {release}ms");
        }
        {
            input.Clear();
            string key=sender.View().InputSession;
            int before=relay.Pauses;
            relay.BlockDirection=2;
            await Wait(()=>relay.Pauses>before,"idle no progress");
            await Wait(()=>!sender.View().Shared,"idle timeout",3000);
            relay.BlockDirection=0;
            await Wait(()=>Both(s=>s.Shared && s.InputSession!=key && !s.Across && !s.OnMac),"restored");
            Send("enter,0,0",key);
            Send("key,88,1",key);
            await Task.Delay(160);
            if(!input.IsEmpty || relay.Connections!=1)throw new Exception("expired idle input");
            Console.WriteLine("PASS stalled idle stream resets readiness and rejects old commands");
        }
        {
            string key=await Hold();
            var watch=Stopwatch.StartNew();
            Volatile.Write(ref listen,0);
            await Wait(()=>input.Contains(edges[^1]),"missing local pulse",3000);
            Volatile.Write(ref listen,1);
            long release=watch.ElapsedMilliseconds;
            await Verify(key);
            if(relay.Connections!=1)throw new Exception("lost underlying stream");
            Console.WriteLine($"PASS local listener paused, release by {release}ms despite uninterrupted peer responses");
        }
        // A one-way pause shorter than the link timeout must still release all
        // held input, even when the encrypted stream subsequently drains.
        foreach(int direction in new[]{1,2}){
            string key=await Hold();
            int before=relay.Pauses;
            relay.BlockDirection=direction;
            await Wait(()=>relay.Pauses>before,"pause");
            var delay=Stopwatch.StartNew();
            Send("key,89,1",key);
            await Wait(()=>input.Contains(edges[^1]),"release on one-way delay",3200);
            long release=delay.ElapsedMilliseconds;
            relay.BlockDirection=0;
            await Verify(key);
            if(relay.Connections!=1)throw new Exception("one-way pause disconnected");
            Console.WriteLine($"PASS one-way pause {direction}, all modifiers and mouse released in {release}ms, stale queue dropped on same TLS");
        }
        relay.Jitter=3;
        relay.RetryEvery=23;
        string stable=sender.View().InputSession;
        for(int i=0;i<20;i++){
            byte[] sample=[42,(byte)i];
            sender.Run(new("copy","发送文本",sender.View().Sharing["发送文本"],sample));
            await Wait(()=>!clipboard.IsEmpty,"synthetic text");
            if(!clipboard.TryDequeue(out var message) || !message.Data.SequenceEqual(sample) || !Both(s=>s.InputSession==stable))
                throw new Exception("unexpected clipboard or input session");
        }
        relay.Jitter=relay.RetryEvery=0;
        if(relay.Repeats==0)throw new Exception("no delayed reads");
        Console.WriteLine($"PASS 20 ordered clipboard events during jitter with {relay.Repeats} delayed relay reads");
        sender.Run(new("watch","Panel",targetId));
        await Wait(()=>target.View().Picture is {Live:false,Sending:true},"screen offer");
        target.Run(new("showScreen",target.View().Picture.Token,senderId));
        await Wait(()=>frames>1,"picture");
        string src=Path.Combine(root,"source.bin"),dest=Path.Combine(root,"received.bin");
        File.WriteAllBytes(src,new byte[1024*1024+3]);
        sender.Run(new("fileClipboard","send",targetId));
        target.Run(new("fileClipboard","receive",senderId));
        await Wait(()=>sender.View().FileClipboard?.Send.Length==64 && target.View().FileClipboard?.Receive.Length==64,"clipboard");
        sender.Run(new("copy","发送文件",sender.View().FileClipboard.Send,Encoding.UTF8.GetBytes(src)));
        await Wait(()=>target.View().FileClipboard?.Incoming!=null && !clipboard.IsEmpty,"reference");
        clipboard.Clear();
        string reference=target.View().FileClipboard.Incoming.Token;
        string old=await Hold();
        relay.Limit=256*1024;
        target.Run(new("pasteFile",reference,senderId,Encoding.UTF8.GetBytes(dest)));
        await Wait(()=>target.View().TransferFile is {Offset:>0},"first file bytes");
        var timer=Stopwatch.StartNew();
        Interlocked.Exchange(ref relay.Cut,1);
        await Wait(()=>input.Contains(edges[^1]) && Both(s=>s.Online=="" && s.TransferFile==null && s.Picture==null),"abrupt close",5000);
        long closed=timer.ElapsedMilliseconds;
        relay.Limit=0;
        await Verify(old);
        target.Run(new("pasteFile",reference,senderId,Encoding.UTF8.GetBytes(dest)));
        if(!Both(s=>s.Picture==null && s.TransferFile==null && s.RetryFile==null && s.FileClipboard?.Incoming==null && s.FileClipboard?.Outgoing==null) ||
            File.Exists(dest) || Directory.EnumerateFiles(root,"*.part").Any() || relay.Connections!=2)throw new Exception("stale file or picture");
        Console.WriteLine($"PASS cut mid-file with picture, release by {closed}ms, neutral by {timer.ElapsedMilliseconds}ms, no replay or partial file");
    }
}
