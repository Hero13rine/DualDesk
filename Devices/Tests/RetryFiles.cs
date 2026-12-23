using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Devices;

static class RetryFiles
{
    static async Task Wait(Func<bool> check,string label,int ms=16000){
        var elapsed=Stopwatch.StartNew();
        while(!check()){
            if(elapsed.ElapsedMilliseconds>ms)throw new TimeoutException(label);
            await Task.Delay(12);
        }
    }
    static void Check(bool value,string tag){
        if(!value)throw new InvalidDataException(tag);
    }
    internal static async Task Run(bool longWait=false,bool smoke=false){
        var root=Directory.CreateTempSubdirectory("DualDeskRetry-");
        try{await Network(root.FullName,longWait,smoke);}
        finally{root.Delete(true);}
    }

    static async Task Network(string root,bool longWait,bool smoke)
    {
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var dst=new Link(Path.Combine(root,"dst"),IPAddress.Loopback,"Receiver",port,0,receiver:new InputSink(_=>true));
        using var relay=new SlowClipboard.Relay(port);
        using var src=new Link(Path.Combine(root,"src"),IPAddress.Loopback,"Sender",0,relay.Port,sender:true);
        var pair=new[]{src,dst};
        bool Both(Func<Snapshot,bool> check)=>pair.All(n=>check(n.View()));
        bool Ready()=>Both(s=>s.Online!="" && s.CanFiles && s.FileClipboard is {Groups:true});
        bool Free()=>Both(s=>s.TransferFile==null);
        string Candidate()=>src.View().RetryFile?.Token ?? "";
        var hint=new RetryView("sample","Folder",4194304,8);
        Check(hint.Detail=="Folder · 8 项 · 4 MiB","human-readable retry size");
        foreach(var n in pair)n.Run(new("add"));
        src.Run(new("pair","127.0.0.1"));
        await Wait(()=>src.View().Code!="" && src.View().Code==dst.View().Code,"pair");
        foreach(var n in pair)n.Run(new("yes","",n.View().Ticket));
        await Wait(Ready,"ready");
        string a=src.View().Id,b=dst.View().Id;
        string folder=Directory.CreateDirectory(Path.Combine(root,"batch")).FullName;
        string output=Directory.CreateDirectory(Path.Combine(root,"output")).FullName;
        string name="result.bin",path=Path.Combine(folder,name),saved=Path.Combine(output,name);
        var bytes=new byte[512*1024+3];
        new Random(44).NextBytes(bytes);
        File.WriteAllBytes(path,bytes);
        Directory.CreateDirectory(Path.Combine(folder,"empty"));
        bool accepted=false,acceptedGroup=false;
        int deliveries=0;
        dst.Changed+=s=>{if(s.TransferFile is {Phase:"receive"})Interlocked.Increment(ref deliveries);};

        async Task<string> Break(bool group=false)
        {
            relay.Limit=256*1024;
            if(group)src.Run(new("offerGroup","",b,JsonSerializer.SerializeToUtf8Bytes(new[]{folder})));
            else src.Run(new("offerFile",path,b));
            if(group?!acceptedGroup:!accepted){
                await Wait(()=>dst.View().TransferFile is {Phase:"wait"},"confirm");
                dst.Run(new("acceptFile",dst.View().TransferFile.Token,a,Encoding.UTF8.GetBytes(group?output:saved)));
                if(group)acceptedGroup=true;else accepted=true;
            }
            await Wait(()=>Both(s=>s.TransferFile is {Offset:>0}),"first bytes");
            string old=src.View().TransferFile.Token;
            Interlocked.Exchange(ref relay.Cut,1);
            await Wait(()=>Both(s=>s.Online=="") && Free(),"cut",6000);
            Check(Candidate()=="","hidden offline");
            int oldCount=deliveries;
            relay.Limit=0;
            await Wait(Ready,"reconnect");
            await Task.Delay(360);
            Check(Free() && deliveries==oldCount && !Directory.EnumerateFiles(output,"*.part").Any(),"auto replay or stale output");
            var retry=Candidate();
            Check(dst.View().RetryFile==null,"receiver offered to send");
            string visible=JsonSerializer.Serialize(src.View().RetryFile);
            Check(!visible.Contains(root) && !visible.Contains("Path"),"private path");
            Check(retry!="" && retry!=old,"missing manual retry after accepted direct transfer was interrupted");
            return retry;
        }

        var first=await Break();
        Check(!File.Exists(saved),"partial output");
        if(longWait){
            var clock=Stopwatch.StartNew();
            await Task.Delay(580000);
            Check(Candidate()==first,"early expiry");
            await Wait(()=>Candidate()=="","retry expiry",28000);
            src.Run(new("retryFile",first,b));
            Check(Free() && !File.Exists(saved),"expired action");
            Console.WriteLine($"PASS manual retry expired after {clock.Elapsed.TotalSeconds:F1}s from reconnect check");
            return;
        }
        src.Run(new("retryFile",first,a));
        src.Run(new("retryFile","stale",b));
        Check(Candidate()==first && Free(),"wrong device or token");
        File.WriteAllText(saved,"existing");
        src.Run(new("retryFile",first,b));
        var active=src.View().TransferFile?.Token;
        Check(active!=null && active!=first && Candidate()=="","fresh retry");
        src.Run(new("retryFile",first,b));
        Check(src.View().TransferFile?.Token==active,"duplicate retry");
        await Wait(Free,"retry complete");
        string duplicate=Path.Combine(output,"result (1).bin");
        Check(File.ReadAllText(saved)=="existing" && File.ReadAllBytes(duplicate).SequenceEqual(bytes),"collision handling");
        src.Run(new("retryFile",first,b));
        Check(Free(),"reused token");
        Console.WriteLine("PASS no auto replay, manual retry once on correct peer with fresh token, original file preserved");

        string changed=await Break();
        var stamp=File.GetLastWriteTimeUtc(path);
        File.Move(path,path+".before");
        File.WriteAllBytes(path,new byte[bytes.Length]);
        File.SetLastWriteTimeUtc(path,stamp);
        src.Run(new("retryFile",changed,b));
        Check(Candidate()=="" && Free() && src.View().FileMessage.Contains("重新选择"),"changed source");
        File.Delete(path);
        File.Move(path+".before",path);
        Console.WriteLine("PASS replacement with identical name, length and write time requires a new selection");

        if(smoke)return;
        string group=await Break(true);
        src.Run(new("retryFile",group,b));
        await Wait(Free,"group retry");
        var received=Path.Combine(output,"batch");
        Check(File.ReadAllBytes(Path.Combine(received,name)).SequenceEqual(bytes) &&
            Directory.Exists(Path.Combine(received,"empty")),"group layout");
        Console.WriteLine("PASS group retry verifies original selection and keeps empty directories");

        string expanded=await Break(true);
        File.WriteAllText(Path.Combine(folder,"new.txt"),"never selected");
        Directory.SetLastWriteTimeUtc(folder,DateTime.UtcNow.AddHours(-1));
        src.Run(new("retryFile",expanded,b));
        await Wait(Free,"changed group");
        Check(Candidate()=="" && Directory.EnumerateDirectories(output).Count()==1 &&
            !Directory.EnumerateFiles(output,"new.txt",SearchOption.AllDirectories).Any(),"expanded selection");
        Console.WriteLine("PASS changed directory cannot silently expand a retry");

        var older=await Break();
        Interlocked.Exchange(ref relay.Cut,1);
        await Wait(()=>Both(s=>s.Online==""),"second disconnect");
        await Wait(Ready,"second reconnect");
        string dismiss=Candidate();
        Check(dismiss!="" && dismiss!=older,"rotation across connections");
        src.Run(new("retryFile",older,b));
        Check(Free() && Candidate()==dismiss,"stale retry after another connection");
        Console.WriteLine("PASS repeated reconnection invalidates stale controls without an automatic transfer");
        src.Run(new("dismissRetry",first,b));
        Check(Candidate()==dismiss,"wrong dismiss");
        src.Run(new("dismissRetry",dismiss,b));
        src.Run(new("retryFile",dismiss,b));
        Check(Free() && Candidate()=="","dismiss");
        string revoke=await Break();
        src.Run(new("deny","发送文件",b));
        src.Run(new("allow","发送文件",b));
        src.Run(new("retryFile",revoke,b));
        Check(Free() && Candidate()=="","revoke");
        Console.WriteLine("PASS dismissal and permission revocation permanently invalidate retry");

        string pause=await Break();
        src.Run(new("suspend","session"));
        src.Run(new("resume","session"));
        await Wait(Ready,"resume");
        src.Run(new("retryFile",pause,b));
        Check(Free() && Candidate()=="","suspended");
        Console.WriteLine("PASS suspend and resume cannot restart an old transfer");

        relay.Limit=256*1024;
        src.Run(new("offerFile",path,b));
        await Wait(()=>Both(s=>s.TransferFile is {Offset:>0}),"cancel bytes");
        dst.Run(new("cancelFile",dst.View().TransferFile.Token,a));
        await Wait(Free,"cancelled");
        Check(Candidate()=="" && !Directory.EnumerateFiles(output,"*.part").Any(),"cancel retry");
        Console.WriteLine("PASS ordinary cancellation has no retry and no pending file");

        string beforeStop=await Break();
        src.Run(new("stop"));
        src.Run(new("connect","127.0.0.1",b));
        await Wait(Ready,"manual stop then reconnect");
        src.Run(new("retryFile",beforeStop,b));
        Check(Free() && Candidate()=="","manual stop");
        Console.WriteLine("PASS manual disconnect discards pending send before later reconnect");

        string beforeForget=await Break();
        src.Run(new("forget","",b));
        Check(src.View().Peers.Length==0 && src.View().Online=="" && Candidate()=="","forgotten");
        src.Run(new("retryFile",beforeForget,b));
        Check(Free(),"stale after forget");
        Console.WriteLine("PASS removing pairing invalidates a pending selection");
    }
}
