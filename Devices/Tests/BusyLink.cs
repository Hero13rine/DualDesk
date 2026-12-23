using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Devices;

// The relay delays only the encrypted streams between these two test clients.
// Jitter is applied per relay read. These are synthetic payloads, not display FPS.
static class BusyLink
{
    public static void Budgets()
    {
        int Count(int a,int b)=>TransferBudget.Count(65536,a,b);
        if(Count(0,8)!=65536 || Count(4,0)!=65536 || Count(8,32)!=8192 ||
           Count(32,8)!=8192 || Count(128,128)!=65536 || TransferBudget.Count(7,8,4)!=7)
            throw new Exception("limit negotiation");
        foreach(int invalid in new[]{-1,1,5,65,129,int.MaxValue}){
            try{Count(invalid,8);throw new Exception("invalid window");}
            catch(InvalidDataException){}
        }
        Slots();
        var budget=new TransferBudget();
        budget.ChargeFile(7);
        if(!budget.FileAdvanced)throw new Exception("no immediate file continuation");
        budget.Begin(false,true);
        budget.Charge(8192);
        if(budget.FileAdvanced)throw new Exception("picture triggered file pacing");
        budget.ChargeFile(0);
        if(budget.FileAdvanced)throw new Exception("empty file triggered pacing");
        if(budget.Limit!=128 || budget.FileLimit!=128)throw new Exception("unrestricted");
        budget.Begin(true,true);
        if(budget.Limit!=8 || budget.FileLimit!=16)throw new Exception("initial");
        budget.Charge(8192);
        if(budget.FileLimit!=8)throw new Exception("split");
        budget.Charge(8192);
        budget.Finish(230);
        budget.Begin(true,true);
        if(budget.Limit!=4)throw new Exception("shrink");
        for(int i=0;i<15;i++){
            budget.Begin(true,true);
            budget.Charge(budget.Limit*1024);
            budget.Charge(budget.FileLimit*1024);
            budget.Finish(15);
        }
        if(budget.Limit!=32 || budget.FileLimit!=64)throw new Exception("fast link");
        budget.Begin(true,false);
        if(budget.Limit!=64)throw new Exception("single stream");
        budget.Begin(true,true);
        if(budget.Limit!=8)throw new Exception("second stream");
        for(int i=0;i<10;i++){
            budget.Begin(true,true,true);
            if(budget.Limit!=4)throw new Exception("promoted picture while starting a file");
            budget.Charge(4096);
            if(budget.FileLimit!=4)throw new Exception("initial payload exceeded 8 KiB");
            budget.Finish(5);
        }
        for(int i=0;i<12;i++){
            budget.Begin(true,true);
            budget.Charge(budget.Limit*1024);
            budget.Charge(budget.FileLimit*1024);
            budget.Finish(10);
        }
        if(budget.Limit!=32 || budget.FileLimit!=64)throw new Exception("no recovery");
        budget.Begin(true,false,true);
        if(budget.FileLimit!=8)throw new Exception("file-only start");
        budget.Begin(false,true,true);
        if(budget.FileLimit!=128)throw new Exception("no active input");
        Console.WriteLine("PASS file start interrupts picture-only growth, bounded first payload, recovery and idle throughput");
        Console.WriteLine("PASS negotiated transfer size, fast and slow rounds, old peers, invalid fields and new concurrency");
    }

    static void Slots(){
        var b=new TransferBudget();
        void Round(TransferBudget.Slot peer,TransferBudget.Slot expected,double ms){
            b.Select(b.Proposal,peer);
            if(b.Selected!=expected)throw new Exception("unexpected payload schedule");
            b.Begin(true,true);
            if(expected!=TransferBudget.Slot.Both && (b.Limit!=8 || b.FileLimit!=8))
                throw new Exception("unexpected slot size");
            b.Charge(8192);
            b.Finish(ms);
            if(b.Selected!=TransferBudget.Slot.Both)throw new Exception("stale slot");
        }
        const TransferBudget.Slot both=TransferBudget.Slot.Both,picture=TransferBudget.Slot.Picture,file=TransferBudget.Slot.File;
        Round(picture,both,180);  // peer asks before local pressure
        Round(both,both,180);    // old peer
        Round(file,both,180);    // different choices
        Round(picture,picture,90);
        Round(file,file,90);
        Round(picture,picture,30);
        Round(file,both,30);     // recovered
        try{b.Select(both,(TransferBudget.Slot)3);throw new Exception("unknown slot");}
        catch(InvalidDataException){}
        Console.WriteLine("PASS slow combined rounds alternate only by mutual agreement, legacy fallback and recovery");
    }

    sealed class Screen : IPictureSource
    {
        public byte[] Next()=>new byte[128*1024+7];
        public void Dispose(){}
    }

    static async Task Wait(Func<bool> ok,string what,int ms=15000){
        long start=Environment.TickCount64;
        while(!ok()){
            if(Environment.TickCount64-start>ms)throw new TimeoutException(what);
            await Task.Delay(5);
        }
    }

    public static async Task Run(int rate=96,int jitter=0,int size=512,int acceptDelay=0){
        if(acceptDelay is <0 or >10000)throw new ArgumentException("delay before accepting a file 0..10000 ms");
        if(rate is <0 or >65536 || jitter is <0 or >100 || size is <128 or >65535)
            throw new ArgumentException("rate 0..65536 KiB/s, jitter 0..100 ms, file 128..65535 KiB");
        var root=Directory.CreateTempSubdirectory("DualDeskMixedTraffic-");
        try{await Check(root.FullName,rate,jitter,size,acceptDelay);}
        finally{root.Delete(true);}
    }

    internal static async Task Interrupt(){
        foreach(string action in new[]{"file","picture","disconnect"}){
            var root=Directory.CreateTempSubdirectory("DualDeskMixedStop-");
            try{await Check(root.FullName,192,0,256,0,action);}
            finally{root.Delete(true);}
        }
    }

    static async Task Check(string root,int rate,int jitter,int size,int acceptDelay,string interrupt=""){
        var strokes=new ConcurrentQueue<Stroke>();
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var source=new Link(Path.Combine(root,"source"),IPAddress.Loopback,"Source",port,0,
            receiver:new InputSink(s=>{strokes.Enqueue(s);return true;}),capture:_=>new Screen());
        using var relay=new SlowClipboard.Relay(port);
        using var viewer=new Link(Path.Combine(root,"viewer"),IPAddress.Loopback,"Viewer",0,relay.Port,sender:true);
        var pair=new[]{source,viewer};
        bool Both(Func<Snapshot,bool> test)=>pair.All(n=>test(n.View()));
        int frames=0;
        viewer.Frame+=frame=>{
            if(frame.Bytes.Length!=128*1024+7)throw new InvalidDataException("frame");
            Interlocked.Increment(ref frames);
            viewer.Run(new("displayed",frame.PictureToken,viewer.View().Online));
        };
        using var pulse=new Timer(_=>{
            viewer.Run(new("input","pulse",viewer.View().InputSession));
            source.Run(new("macInput","pulse",source.View().InputSession));
        },null,0,160);
        foreach(var n in pair){
            n.Run(new("screens","""[{"Key":"Panel","X":0,"Y":0,"W":1280,"H":720}]"""));
            n.Run(new("add"));
        }
        viewer.Run(new("pair","127.0.0.1"));
        await Wait(()=>viewer.View().Code!="" && viewer.View().Code==source.View().Code,"pair");
        foreach(var n in pair)n.Run(new("trustBoth","",n.View().Ticket,[1]));
        await Wait(()=>Both(s=>s.Shared && s.Sharing.Count==2 && s.CanFiles),"input");
        string key=viewer.View().InputSession;
        string sourceId=source.View().Id,viewerId=viewer.View().Id;
        var bytes=new byte[1024*size+21];
        new Random(38).NextBytes(bytes);
        string src=Path.Combine(root,"Synthetic #38.bin");
        string dest=Path.Combine(root,"Received.bin");
        File.WriteAllBytes(src,bytes);
        int lost=0;
        foreach(var link in pair)link.Changed+=s=>{if(s.InputSession!=key)Interlocked.Exchange(ref lost,1);};
        viewer.Run(new("watch","Panel",sourceId));
        await Wait(()=>source.View().Picture is {Sending:true,Live:false},"offer");
        source.Run(new("showScreen",source.View().Picture.Token,viewerId));
        await Wait(()=>frames>=3,"picture");
        source.Run(new("offerFile",src,viewerId));
        await Wait(()=>viewer.View().TransferFile?.Phase=="wait","offer file");
        // Make the drop sudden. A file may be accepted while a large picture
        // fragment is already in flight on an otherwise fast connection.
        int waitStart=frames;
        await Task.Delay(acceptDelay);
        int waitFrames=frames-waitStart;
        relay.Jitter=jitter;
        relay.Limit=rate*1024;
        int previous=frames;
        long baseline=Interlocked.Read(ref relay.Traffic);
        var total=Stopwatch.StartNew();
        using var process=Process.GetCurrentProcess();
        TimeSpan cpu=process.TotalProcessorTime;
        viewer.Run(new("acceptFile",viewer.View().TransferFile.Token,sourceId,Encoding.UTF8.GetBytes(dest)));
        void Send(string cmd)=>viewer.Run(new("input",cmd,key));
        if(interrupt!=""){
            relay.Latency=22;
            Send("enter,0,0");
            Send("key,65,1");
            await Wait(()=>viewer.View().TransferFile is {Offset:>=32768} && strokes.Contains(new("key",65,1)),"slow overlap");
            if(interrupt=="disconnect"){
                Interlocked.Exchange(ref relay.Cut,1);
                await Wait(()=>strokes.Contains(new("key",65,0)) &&
                    Both(s=>s.Picture==null && s.TransferFile==null && !s.Across),"release after disconnect");
            }else{
                if(interrupt=="file")source.Run(new("deny","发送文件",viewerId));
                else source.Run(new("deny","发送屏幕画面",viewerId));
                relay.Latency=0;
                relay.Limit=0;
                Send("leave,0,0");
                int baselineFrames=Volatile.Read(ref frames);
                await Wait(()=>strokes.Contains(new("key",65,0)) && Both(s=>!s.Across && s.TransferFile==null) &&
                    (interrupt=="file" ? frames>baselineFrames && Both(s=>s.Picture is {Live:true}) :
                    Both(s=>s.Picture==null) && File.Exists(dest)),"remaining stream");
                if(lost!=0 || relay.Connections!=1)throw new Exception("unrelated session restarted");
            }
            if(strokes.Count(e=>e==new Stroke("key",65,0))!=1 ||
                (interrupt=="picture" ? !File.ReadAllBytes(dest).SequenceEqual(bytes) : File.Exists(dest)) ||
                Directory.EnumerateFiles(root,"*.part",SearchOption.AllDirectories).Any())
                throw new Exception("release or file cleanup");
            Console.WriteLine($"PASS {interrupt} interruption during slow picture and file transfer, key released once");
            return;
        }
        var times=new List<long>();
        while(lost==0 && !File.Exists(dest) && total.ElapsedMilliseconds<90000){
            int i=times.Count+1;
            var latency=Stopwatch.StartNew();
            if(i==1)Send("enter,0,0");
            Send($"move,{i%60000},99");
            await Wait(()=>lost!=0 || strokes.Contains(new Stroke("move",i%60000,99)),"motion",7000);
            if(lost!=0)break;
            times.Add(latency.ElapsedMilliseconds);
            await Task.Delay(25);
        }
        long first=times.FirstOrDefault(),later=times.Skip(1).DefaultIfEmpty().Max();
        times.Sort();
        long P(double q)=>times.Count==0?-1:times[(int)Math.Ceiling(q*times.Count)-1];
        var elapsed=total.Elapsed.TotalSeconds;
        long bytesThrough=Interlocked.Read(ref relay.Traffic)-baseline;
        bool success=File.Exists(dest) && File.ReadAllBytes(dest).SequenceEqual(bytes);
        Console.WriteLine($"STATS {Link.Product}, rate={rate}KiB/s jitter=0..{jitter}ms file={bytes.Length} received={success}, input={times.Count} p50/95/max={P(.5)}/{P(.95)}/{P(1)}ms frames={frames-previous} wire={bytesThrough} elapsed={elapsed:F2}s cpu={(process.TotalProcessorTime-cpu).TotalSeconds:F2}s rss={process.WorkingSet64} lost={lost} first={first}ms laterMax={later}ms wait={acceptDelay}ms waitFrames={waitFrames}");
        if(lost!=0)throw new Exception("shared session interrupted "+source.View().LastStop+" / "+viewer.View().LastStop);
        if(!success || times.Count<1 || frames==previous || !Both(s=>s.Shared && s.Picture is {Live:true}))throw new Exception("traffic incomplete");
        Send("leave,0,0");
        await Wait(()=>Both(s=>s.Shared && !s.Across && s.TransferFile==null),"finish");
        Console.WriteLine("PASS concurrent synthetic picture, input and verified file without session loss");
    }
}
