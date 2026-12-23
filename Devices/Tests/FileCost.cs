using Devices;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

// A diagnostic, not a timing gate. Both endpoints run in this process.
// Generate and compare test bytes outside the timed transfer.
static class FileCost
{
    internal static async Task Run()
    {
        var root=Directory.CreateTempSubdirectory("DualDeskCost-");
        try {
            await Measure(root.CreateSubdirectory("cost").FullName,false);
            await Measure(root.CreateSubdirectory("overlap").FullName,true);
        }
        finally { root.Delete(true); }
    }
    static async Task Measure(string dir,bool overlap)
    {
        using var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var relay=overlap ? new SlowClipboard.Relay(port){Limit=2*1024*1024} : null;
        int delivered=0,beats=0,reverse=0;
        using var b=new Link(Path.Combine(dir,"b"),IPAddress.Loopback,"B",port,0,
            receiver:new InputSink(s=>{ if(s.Kind=="move")Volatile.Write(ref delivered,s.X);return true; }));
        using var a=new Link(Path.Combine(dir,"a"),IPAddress.Loopback,"A",0,relay?.Port??port,sender:true);
        var aid=a.View().Id;
        var bid=b.View().Id;
        a.ReverseReceived+=frame=>{
            if(frame.Events.Length==0)Interlocked.Increment(ref beats);
            foreach(var s in frame.Events)if(s.Kind=="move")Volatile.Write(ref reverse,s.X);
        };
        async Task Wait(Func<bool> ready,string stage){
            var clock=Stopwatch.StartNew();
            while(!ready()){
                if(clock.Elapsed.TotalSeconds>30)throw new TimeoutException(stage);
                await Task.Delay(3);
            }
        }
        foreach(var n in new[]{a,b}){
            n.Run(new("screens","""[{"Key":"Panel","X":0,"Y":0,"W":1280,"H":720}]"""));
            n.Run(new("add"));
        }
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
        foreach(var n in new[]{a,b})n.Run(new("trustBoth","",n.View().Ticket,[1]));
        await Wait(()=>a.View().Shared && b.View().Shared && a.View().CanFiles,"shared");
        string key=a.View().InputSession;
        using var pulse=new Timer(_=>{
            a.Run(new("input","pulse",key));
            b.Run(new("macInput","pulse",key));
        },null,0,170);
        using var process=Process.GetCurrentProcess();
        var clock=new Stopwatch();
        TimeSpan cpu=default;
        long alloc=0;
        int startBeats=0,collections=0;
        void Start(){
            process.Refresh();
            cpu=process.TotalProcessorTime;
            alloc=GC.GetTotalAllocatedBytes(true);
            collections=GC.CollectionCount(0);
            startBeats=Volatile.Read(ref beats);
            clock.Restart();
        }
        void Finish(string name){
            clock.Stop();
            long delta=GC.GetTotalAllocatedBytes(true)-alloc;
            int gc=GC.CollectionCount(0)-collections;
            process.Refresh();
            double ms=(process.TotalProcessorTime-cpu).TotalMilliseconds;
            Console.WriteLine($"STATS {Link.Product} {name} elapsed_ms={clock.Elapsed.TotalMilliseconds:F1} cpu_ms={ms:F1} allocated={delta} gc0={gc} empty_batches={Volatile.Read(ref beats)-startBeats}");
            if(key=="" || a.View().InputSession!=key || b.View().InputSession!=key)throw new Exception("input interrupted");
        }
        string source=Path.Combine(dir,"sample.bin");
        async Task Copy(int size,string label){
            var bytes=new byte[size];
            new Random(63).NextBytes(bytes);
            File.WriteAllBytes(source,bytes);
            string path=Path.Combine(dir,label+".bin");
            a.Run(new("offerFile",source,bid));
            await Wait(()=>b.View().TransferFile?.Phase=="wait","offer");
            var accept=new Command("acceptFile",b.View().TransferFile.Token,aid,Encoding.UTF8.GetBytes(path));
            Start();
            b.Run(accept);
            if(overlap){
                await Wait(()=>b.View().TransferFile is {Offset:>0},"moving bytes");
                b.Run(new("macInput","enterAt,100,110",key));
                for(int i=1;i<=10;i++){
                    b.Run(new("macInput",$"move,{100+i},110",key));
                    await Wait(()=>Volatile.Read(ref reverse)==100+i,"reverse input during transfer");
                }
                b.Run(new("macInput","leave,0,0",key));
                await Wait(()=>!a.View().OnMac && !b.View().OnMac,"release");
                if(b.View().TransferFile is not {Phase:"receive"})throw new Exception("no overlap");
            }
            await Wait(()=>File.Exists(path) && a.View().TransferFile==null && b.View().TransferFile==null,"confirmation");
            Finish(label);
            if(!File.ReadAllBytes(path).SequenceEqual(bytes))throw new Exception("wrong bytes");
            b.Run(new("clearSingleFolder",b.View().AutoReceive.Token,aid));
        }
        if(overlap){
            await Copy(4*1024*1024+13,"overlap");
            Console.WriteLine("PASS reverse moves and release during file transfer, bytes verified");
            return;
        }
        await Copy(524301,"warmup");
        // The initial interval can include background compilation at startup.
        for(int i=0;i<4;i++){
            Start();
            await Task.Delay(5000);
            Finish("idle"+i);
        }
        Start();
        a.Run(new("input","enterAt,100,110",key));
        for(int i=1;i<=150;i++){
            a.Run(new("input",$"move,{100+i},110",key));
            await Task.Delay(12);
        }
        await Wait(()=>Volatile.Read(ref delivered)==250,"final input");
        a.Run(new("input","leave,0,0",key));
        await Wait(()=>!a.View().Across && !b.View().Across,"return");
        Finish("motion");
        for(int i=1;i<=3;i++)await Copy(8*1024*1024+13,"file"+i);
        Console.WriteLine("PASS shared input and verified file payloads with short final blocks");
    }
}
