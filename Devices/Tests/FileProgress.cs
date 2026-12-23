using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Devices;

static class FileProgress
{
    public static void Measurement()
    {
        var rate=new FileMeter();
        if(rate.CheckStall(10000))throw new Exception("waiting for consent");
        rate.Begin(10000);
        rate.Begin(10150);
        if(rate.Advance(10199,100,false) || rate.Rate!=0)throw new Exception("early sample");
        if(!rate.Advance(10500,32768,false) || rate.Rate!=65536)throw new Exception("first sample");
        for(int i=1;i<=12;i++){
            if(!rate.Advance(10500+500*i,32768+65536*i,false))throw new Exception("sample");
        }
        if(rate.Rate!=131072 || rate.CheckStall(18499) || !rate.CheckStall(18500) ||
            rate.Rate!=0 || rate.CheckStall(18501))throw new Exception("rolling speed or stall");
        if(!rate.Advance(18600,900000,false) || rate.Waiting || rate.Rate!=0 ||
           !rate.Advance(19000,940000,false) || rate.Rate!=100000 ||
           !rate.Advance(19001,940001,true))throw new Exception("restart");
        var view=new FileView("test","payload",4194304,1048576,"send",BytesPerSecond:262144);
        if(view.SecondsLeft!=12 || !view.ProgressText.Contains("25%") || !view.ProgressText.Contains("256 KiB/s") ||
           !view.ProgressText.Contains("12 秒") || (view with {Offset=1048575}).SecondsLeft!=13 ||
           (view with {Waiting=true}).ProgressText.Contains("/s") ||
           !(view with {Offset=393216,Length=393233}).ProgressText.Contains("还剩 17 字节") ||
           (view with {Length=0,Offset=0}).SecondsLeft!=0 ||
           (view with {Length=0,Offset=0}).ProgressText.Contains("已保存") ||
           (view with {Phase="save"}).ProgressText.Contains("/s"))throw new Exception("progress description");
        Console.WriteLine("PASS rolling speed, bounded updates, stall, resume, ETA rounding and empty file");
    }

    public static async Task Run()
    {
        var root=Directory.CreateTempSubdirectory("DualDeskRate-");
        try{await Network(root.FullName);}
        finally{root.Delete(true);}
    }

    static async Task Wait(Func<bool> ready,string label,int ms=14000){
        var elapsed=Stopwatch.StartNew();
        while(!ready()){
            if(elapsed.ElapsedMilliseconds>ms)throw new TimeoutException(label);
            await Task.Delay(10);
        }
    }

    static async Task Network(string root)
    {
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var dst=new Link(Path.Combine(root,"dst"),IPAddress.Loopback,"Destination",port,0,receiver:new InputSink(_=>true));
        using var relay=new SlowClipboard.Relay(port);
        using var src=new Link(Path.Combine(root,"src"),IPAddress.Loopback,"Source",0,relay.Port,sender:true);
        var stats=new[]{new ConcurrentQueue<FileView>(),new ConcurrentQueue<FileView>()};
        src.Changed+=s=>{if(s.TransferFile is {Phase:"send"} v)stats[0].Enqueue(v);};
        dst.Changed+=s=>{if(s.TransferFile is {Phase:"receive"} v)stats[1].Enqueue(v);};
        foreach(var n in new[]{src,dst})n.Run(new("add"));
        src.Run(new("pair","127.0.0.1"));
        await Wait(()=>src.View().Code!="" && src.View().Code==dst.View().Code,"pair");
        foreach(var n in new[]{src,dst})n.Run(new("yes","",n.View().Ticket));
        await Wait(()=>src.View().CanFiles && dst.View().CanFiles,"ready");
        var content=new byte[384*1024+17];
        new Random(42).NextBytes(content);
        string source=Path.Combine(root,"content.bin"),target=Path.Combine(root,"copy.bin");
        File.WriteAllBytes(source,content);
        src.Run(new("offerFile",source,dst.View().Id));
        await Wait(()=>dst.View().TransferFile?.Phase=="wait","offer");
        relay.Limit=128*1024;
        dst.Run(new("acceptFile",dst.View().TransferFile.Token,src.View().Id,Encoding.UTF8.GetBytes(target)));
        await Wait(()=>dst.View().TransferFile is {Offset:>0,BytesPerSecond:>0},"first rate");
        relay.Stall=true;
        await Wait(()=>stats.All(side=>side.Any(v=>v.Waiting && v.BytesPerSecond==0 && v.SecondsLeft==0)),
            "both estimates disappear",4000);
        relay.Stall=false;
        await Wait(()=>dst.View().TransferFile==null && src.View().TransferFile==null,"completion");
        if(!File.ReadAllBytes(target).SequenceEqual(content))throw new Exception("bytes");
        foreach(var side in stats){
            var updates=side.Where(s=>s.Offset>0 && s.Offset<content.Length).ToArray();
            Console.WriteLine($"STATS intermediate={updates.Length} bytes={content.Length}");
            if(!updates.Any(v=>v.BytesPerSecond>0 && v.SecondsLeft>0 && v.ProgressText.Contains("/s")) ||
                !updates.SkipWhile(v=>!v.Waiting).Any(v=>!v.Waiting && v.BytesPerSecond>0) ||
                !side.Any(v=>v.Offset==content.Length && v.SecondsLeft==0) ||
                !side.Select(v=>v.Offset).SequenceEqual(side.Select(v=>v.Offset).Order()))throw new Exception("invalid progress sequence");
            var measured=updates.Where(v=>v.BytesPerSecond>0).ToArray();
            Console.WriteLine($"PASS progress and stall on {measured[0].Phase}, {measured.Length} speed samples, last={measured[^1].BytesPerSecond}B/s eta={measured[^1].SecondsLeft}s");
        }
    }
}
