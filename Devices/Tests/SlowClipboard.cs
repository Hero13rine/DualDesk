using Devices;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

// A loopback-only relay throttles encrypted test traffic. No adapter, firewall
// or system-wide network change. Each connection has fresh buffers.
static class SlowClipboard
{
    public static void HeaderBudget(){
        var wants=new[]{"发送文本","接收文本","发送图片","接收图片"}.ToDictionary(d=>d,_=>new string('1',32));
        var max=new Link.Offer(wants,long.MaxValue/2,"发送图片",new string('2',64),4194304,"R1",
            new string('3',32),"bottom",65535,65535,11,"+"+new string('4',32),false,2,2,false,1);
        int n=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(max,Link.OfferJson).Length;
        if(n>512)throw new Exception($"offer header overflow: {n}");
        Console.WriteLine($"PASS four grants, full key and affirmative input reply fit in {n}/512 bytes");
    }

    sealed class Camera : IPictureSource
    {
        public byte[] Next()=>new byte[8192];
        public void Dispose(){}
    }

    internal sealed class Relay : IDisposable
    {
        readonly TcpListener listener=new(IPAddress.Loopback,0);
        readonly CancellationTokenSource stop=new();
        public int Port=>((IPEndPoint)listener.LocalEndpoint).Port;
        public volatile int Limit;
        public long Sent;
        public volatile bool Stall;
        public int Jitter,Delayed;
        public volatile int Latency;
        public long Traffic;
        public volatile int BlockDirection;
        public int Cut,Pauses,Connections,Repeats;
        public volatile int RetryEvery;
        public Relay(int destination){
            listener.Start();
            _=Run(destination);
        }
        async Task Run(int destination){
            while(!stop.IsCancellationRequested){
                try {
                    using var incoming=await listener.AcceptTcpClientAsync(stop.Token);
                    using var server=new TcpClient(AddressFamily.InterNetwork);
                    await server.ConnectAsync(IPAddress.Loopback,destination,stop.Token);
                    server.NoDelay=incoming.NoDelay=true;
                    Interlocked.Increment(ref Connections);
                    using var session=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    var up=Pump(incoming.GetStream(),server.GetStream(),true,session.Token);
                    var down=Pump(server.GetStream(),incoming.GetStream(),false,session.Token);
                    await Task.WhenAny(up,down);
                    session.Cancel();
                    await Task.WhenAll(up,down);
                } catch(Exception e) when(e is IOException or SocketException or OperationCanceledException or ObjectDisposedException){}
            }
        }
        async Task Pump(NetworkStream from,NetworkStream to,bool up,CancellationToken ct){
            var bytes=new byte[16384];
            var random=new Random(up?3800:3801);
            int tick=0;
            while(true){
                int n=await from.ReadAsync(bytes,ct);
                if(n==0)return;
                if(Interlocked.Exchange(ref Cut,0)!=0)throw new IOException("connection closed by test relay");
                int direction=up ? 1:2;
                if(BlockDirection==direction)Interlocked.Increment(ref Pauses);
                while(Stall || BlockDirection==direction)await Task.Delay(20,ct);
                // Model a late retransmission. Never remove bytes from a TLS
                // record or claim that this measures real packet loss.
                int period=RetryEvery;
                if(period>0 && ++tick%period==0){
                    Interlocked.Increment(ref Repeats);
                    await Task.Delay(90,ct);
                }
                if(Jitter>0) await Task.Delay(random.Next(Jitter+1),ct);
                int latency=Latency;
                if(latency>0){
                    await Task.Delay(latency,ct);
                    Interlocked.Increment(ref Delayed);
                }
                int rate=Limit;
                if(rate!=0 && n>=512)await Task.Delay(TimeSpan.FromSeconds(n/(double)rate),ct);
                await to.WriteAsync(bytes.AsMemory(0,n),ct);
                Interlocked.Add(ref Traffic,n);
                if(up) Interlocked.Add(ref Sent,n);
            }
        }
        public void Dispose(){stop.Cancel();listener.Stop();}
    }

    static async Task Wait(Func<bool> predicate,string label,int ms=12000)
    {
        var clock=Stopwatch.StartNew();
        while(!predicate()){
            if(clock.ElapsedMilliseconds>ms)throw new TimeoutException(label);
            await Task.Delay(15);
        }
    }

    public static async Task Run(){
        HeaderBudget();
        var dir=Directory.CreateTempSubdirectory();
        try{await Test(dir.FullName);}
        finally{dir.Delete(true);}
    }

    static async Task Test(string root){
        var input=new ConcurrentQueue<Stroke>();
        var clips=new ConcurrentQueue<Transfer>();
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var receiver=new Link(Path.Combine(root,"b"),IPAddress.Loopback,"Receiver",port,0,
            receiver:new InputSink(s=>{input.Enqueue(s);return true;}),capture:_=>new Camera());
        using var relay=new Relay(port);
        using var sender=new Link(Path.Combine(root,"a"),IPAddress.Loopback,"Sender",0,relay.Port,sender:true);
        Link[] nodes=[sender,receiver];
        bool Both(Func<Snapshot,bool> check)=>nodes.All(n=>check(n.View()));
        receiver.Received+=clips.Enqueue;
        int imagesStarted=0,frames=0;
        receiver.Receiving+=t=>{if(t.Direction=="接收图片")Interlocked.Increment(ref imagesStarted);};
        sender.Frame+=frame=>{
            Interlocked.Increment(ref frames);
            sender.Run(new("displayed",frame.PictureToken,sender.View().Online));
        };
        using var pulse=new Timer(_=>{
            sender.Run(new("input","pulse",sender.View().InputSession));
            receiver.Run(new("macInput","pulse",receiver.View().InputSession));
        },null,0,160);
        foreach(var link in nodes){
            link.Run(new("screens","""[{"Key":"Panel","X":0,"Y":0,"W":800,"H":600}]"""));
            link.Run(new("add"));
        }
        sender.Run(new("pair","127.0.0.1"));
        await Wait(()=>sender.View().Code!="" && receiver.View().Code==sender.View().Code,"code");
        foreach(var n in nodes)n.Run(new("trustBoth","",n.View().Ticket,[1]));
        await Wait(()=>Both(s=>s.Shared && s.Sharing.Count==2),"pair");
        foreach(var n in nodes)n.Run(new("clipKind","图片",n.View().Online,[1]));
        await Wait(()=>Both(s=>s.Sharing.Count==4),"all clipboard directions");
        string key=sender.View().InputSession;
        int dropped=0;
        foreach(var link in nodes)link.Changed+=s=>{if(s.InputSession!=key)Interlocked.Exchange(ref dropped,1);};
        var bytes=new byte[4*1024*1024];
        new Random(33).NextBytes(bytes);
        void Copy(string d,byte[] data)=>sender.Run(new("copy",d,sender.View().Sharing[d],data));
        void Send(string cmd)=>sender.Run(new("input",cmd,key));
        sender.Run(new("watch","Panel",receiver.View().Id));
        await Wait(()=>receiver.View().Picture is {Live:false,Sending:true},"test screen");
        receiver.Run(new("showScreen",receiver.View().Picture.Token,sender.View().Id));
        await Wait(()=>frames>0,"synthetic frame");
        relay.Limit=512*1024;
        long before=Interlocked.Read(ref relay.Sent);
        var watch=Stopwatch.StartNew();
        Copy("发送图片",bytes);
        await Wait(()=>Interlocked.Read(ref relay.Sent)-before>=65536,"bulk begins");
        int firstFrame=frames;
        var latency=Stopwatch.StartNew();
        Send("enter,0,0");Send("move,10,20");Send("key,65,1");Send("key,65,0");Send("leave,0,0");
        await Wait(()=>input.Contains(new Stroke("key",65,0)) || dropped!=0,"key delivered");
        if(dropped!=0)throw new Exception($"keyboard session lost after {watch.ElapsedMilliseconds} ms during 4 MiB clipboard transfer");
        var elapsed=latency.ElapsedMilliseconds;
        if(!clips.IsEmpty)throw new Exception("input blocked behind entire clipboard");
        await Wait(()=>!clips.IsEmpty || dropped!=0,"complete image",28000);
        if(dropped!=0 || !clips.TryDequeue(out var item) || !bytes.SequenceEqual(item.Data) || !clips.IsEmpty)
            throw new Exception("session changed or payload mismatch");
        if(frames==firstFrame || imagesStarted!=1)throw new Exception("picture stalled or duplicate native baseline");
        Console.WriteLine($"PASS 4 MiB synthetic payload through 512 KiB/s loopback, {watch.ElapsedMilliseconds} ms, input observed in {elapsed} ms, {frames-firstFrame} concurrent frames");

        before=Interlocked.Read(ref relay.Sent);
        Copy("发送图片",bytes);
        await Wait(()=>Interlocked.Read(ref relay.Sent)-before>=65536,"second bulk begins");
        Copy("发送文本",[9,8,7]);
        await Wait(()=>!clips.IsEmpty || dropped!=0,"superseding clipboard",3500);
        if(dropped!=0 || !clips.TryDequeue(out item) || item.Data is not [9,8,7])throw new Exception("superseded item delivered");
        before=Interlocked.Read(ref relay.Sent);
        Copy("发送图片",bytes);
        await Wait(()=>Interlocked.Read(ref relay.Sent)-before>=65536,"third bulk begins");
        receiver.Run(new("clipKind","图片",sender.View().Id,[0]));
        await Wait(()=>Both(s=>s.Sharing.Count==2),"image stopped");
        Copy("发送文本",[3,2,1]);
        await Wait(()=>!clips.IsEmpty || dropped!=0,"independent text",3500);
        if(dropped!=0 || !clips.TryDequeue(out item) || item.Data is not [3,2,1] || !clips.IsEmpty)
            throw new Exception("cancellation or unrelated feature failed");
        Console.WriteLine("PASS new text supersedes partial image, revoke mid-image without losing input or text");

        receiver.Run(new("clipKind","图片",sender.View().Id,[1]));
        await Wait(()=>Both(s=>s.Sharing.Count==4),"image resumed");
        var reverse=new ConcurrentQueue<Transfer>();
        sender.Received+=reverse.Enqueue;
        receiver.Run(new("copy","发送图片",receiver.View().Sharing["发送图片"],bytes[..100003]));
        await Wait(()=>!reverse.IsEmpty,"reverse non-aligned final block");
        if(!reverse.TryDequeue(out var reply) || !reply.Data.AsSpan().SequenceEqual(bytes.AsSpan(0,100003)))throw new Exception("reverse block");
        before=Interlocked.Read(ref relay.Sent);
        Copy("发送图片",bytes);
        await Wait(()=>Interlocked.Read(ref relay.Sent)-before>=65536,"image before local copy");
        receiver.Run(new("copy","发送文本",receiver.View().Sharing["发送文本"],[5,6]));
        await Wait(()=>!reverse.IsEmpty,"local copy wins",3500);
        if(!reverse.TryDequeue(out reply) || reply.Data is not [5,6] || !clips.IsEmpty || dropped!=0)throw new Exception("stale remote copy");
        Console.WriteLine("PASS reverse final short block and local replacement during remote image");

        relay.Limit=0;
        Send("enter,0,0");Send("move,11,22");Send("key,17,1");Send("button,1,1");
        await Wait(()=>input.Contains(new Stroke("button",1,1)),"hold before stall");
        var stalled=Stopwatch.StartNew();
        relay.Stall=true;
        await Wait(()=>input.Contains(new Stroke("key",17,0)) && input.Contains(new Stroke("button",1,0)),"release on silence",3000);
        long release=stalled.ElapsedMilliseconds;
        await Wait(()=>Both(s=>s.Online=="" && s.Picture==null && !s.Shared),"heartbeat disconnect",8000);
        relay.Stall=false;
        await Wait(()=>Both(s=>s.Shared && s.Picture==null && !s.OnMac && !s.Across && s.InputSession!=key),"reconnect after stall",20000);
        input.Clear();
        Send("enter,0,0");Send("key,88,1");
        await Task.Delay(250);
        if(!input.IsEmpty || !clips.IsEmpty || !Both(s=>s.Shared && s.Picture==null))throw new Exception("stale interaction");
        Console.WriteLine($"PASS simulated two-way stall: key and button released by {release} ms, neutral reconnect by {stalled.ElapsedMilliseconds} ms, no replay");
    }
}
