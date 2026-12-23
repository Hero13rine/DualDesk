using Devices;
using System.Text.Json;
using System.Net;
using System.Text;
using System.Collections.Concurrent;

static class GroupPaste
{
    static async Task Wait(Func<bool> ready,string label,int ms=14000)
    {
        var duration=System.Diagnostics.Stopwatch.StartNew();
        while(!ready()){
            if(duration.ElapsedMilliseconds>ms)throw new TimeoutException(label);
            await Task.Delay(12);
        }
    }

    public static async Task Run(bool expiry=false)
    {
        var dir=Directory.CreateTempSubdirectory("DualDeskGroupClip-");
        try{
            await Check(dir.FullName,true,false,expiry);
            if(expiry)return;
            await Check(dir.FullName,true,true);
            await Check(dir.FullName,false,false);
        }finally{dir.Delete(true);}
    }

    static async Task Check(string temp,bool first,bool second,bool expiry=false){
        string root=Directory.CreateDirectory(Path.Combine(temp,Guid.NewGuid().ToString("N"))).FullName;
        string system=first==second ? first?"Mac":"Windows" : "mixed";
        Link Node(bool sender,int port,int remote,string name)=>new(Path.Combine(root,name),IPAddress.Loopback,
            name,port,remote,sender:sender,receiver:sender?null:new InputSink(_=>true));
        using var relay=new SlowClipboard.Relay(42282);
        using var a=Node(first,42281,relay.Port,"a");
        using var b=Node(second,42282,42281,"b");
        var events=new ConcurrentQueue<Transfer>();
        b.Received+=events.Enqueue;
        var pair=new[]{a,b};
        bool Both(Func<Snapshot,bool> ok)=>pair.All(n=>ok(n.View()));
        void Assert(bool valid,string msg){
            if(!valid)throw new Exception(msg+" "+a.View().FileMessage+" | "+b.View().FileMessage);
        }
        void Mode(Link n,string value)=>n.Run(new("fileClipboard",value,n.View().Online));
        void Set(Link n,string value)=>n.Run(new("groupClipboard",value,n.View().Online));
        foreach(var n in pair)n.Run(new("add"));
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
        foreach(var n in pair)n.Run(new("yes","",n.View().Ticket));
        await Wait(()=>Both(s=>s.FileClipboard is {Groups:true}),"group transfer");
        string source=Directory.CreateDirectory(Path.Combine(root,"目录 #1")).FullName;
        string sub=Directory.CreateDirectory(Path.Combine(source,"资料 和 照片")).FullName;
        Directory.CreateDirectory(Path.Combine(sub,"空"));
        string file=Path.Combine(sub,"不提前公开的条目.bin");
        byte[] payload=new byte[1024*1024+31];
        new Random(41).NextBytes(payload);
        File.WriteAllBytes(file,payload);
        string extra=Path.Combine(root,"另一个文件.txt");
        File.WriteAllBytes(extra,[]);
        var dest=Directory.CreateDirectory(Path.Combine(root,"copies"));
        foreach(var n in pair)Mode(n,"both");
        await Wait(()=>Both(s=>s.FileClipboard is {Send.Length:64,Receive.Length:64}),"single");
        Assert(Both(s=>s.FileClipboard is {GroupClipboard:true,SendGroup:"",ReceiveGroup:""}),"groups inherited");
        string single=a.View().FileClipboard.Send;
        void Copy(Link from,string token,params string[] list)=>
            from.Run(new("copy","发送多项",token,JsonSerializer.SerializeToUtf8Bytes(list)));
        void Paste(Link to,FileReference item,string path)=>to.Run(new("pasteFile",item.Token,to.View().Online,Encoding.UTF8.GetBytes(path)));
        async Task<FileReference> Announce(Link from,Link to,params string[] list){
            string prior=to.View().FileClipboard?.Incoming?.Token;
            Copy(from,from.View().FileClipboard.SendGroup,list);
            await Wait(()=>to.View().FileClipboard?.Incoming is {Entries:>0} m && m.Token!=prior,"reference");
            return to.View().FileClipboard.Incoming;
        }
        Peer Saved(string dir)=>JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(Path.Combine(root,dir,"devices.json")))!.Peers.Single();
        async Task Done()=>await Wait(()=>Both(s=>s.TransferFile==null),"finished");
        bool Ready()=>Both(s=>s.FileClipboard is {SendGroup.Length:64,ReceiveGroup.Length:64});
        Set(a,"send");
        Copy(a,single,source);
        Assert(Both(s=>s.FileClipboard is {SendGroup:"",ReceiveGroup:"",Scanning:false,Outgoing:null}),"unnegotiated folder");
        Set(b,"receive");
        await Wait(()=>a.View().FileClipboard is {SendGroup.Length:64,ReceiveGroup:""} &&
            b.View().FileClipboard is {ReceiveGroup.Length:64,SendGroup:""},"batch clipboard");
        Assert(a.View().FileClipboard.Send==single && Saved("a").CopyGroups && !Saved("a").PasteGroups,"scope");
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        var entry=await Announce(a,b,source,extra);
        await Wait(()=>!events.IsEmpty,"metadata");
        var metadata=events.Single();
        using var descriptor=JsonDocument.Parse(metadata.Data);
        Assert(metadata.Direction=="接收多项" && metadata.Data.Length<512 &&
            descriptor.RootElement.EnumerateObject().Count()==4 && entry.Entries==5 &&
            entry.Name=="收到的文件（2 项）" && JsonSerializer.Deserialize<FileReference>(metadata.Data)==entry,"metadata scope");
        Assert(Both(s=>s.TransferFile==null) && !dest.EnumerateFileSystemInfos().Any(),"early content");
        b.Run(new("systemPaste","on",b.View().Online));
        Assert(b.View().FileClipboard.Native && !b.CanPasteIntoApplication(a.View().Id,entry.Token) &&
            !await b.PasteIntoApplication(a.View().Id,entry.Token,dest.FullName,default),"native paste widened");
        Console.WriteLine($"PASS {system} group session is opt-in per direction, {metadata.Data.Length} metadata bytes, no native paste");
        if(expiry){
            await Task.Delay(TimeSpan.FromSeconds(590));
            Assert(a.View().FileClipboard?.Outgoing==entry && b.View().FileClipboard?.Incoming==entry,"premature expiry");
            await Wait(()=>Both(s=>s.FileClipboard is {Incoming:null,Outgoing:null}),"expiry",25000);
            Paste(b,entry,dest.FullName);
            Assert(Both(s=>s.TransferFile==null) && !dest.EnumerateFileSystemInfos().Any() &&
                elapsed.Elapsed.TotalSeconds>=599,"expired group accepted");
            Console.WriteLine($"PASS expired without starting a transfer or creating a destination in {elapsed.Elapsed.TotalSeconds:F1}s");
            var fresh=await Announce(a,b,source);
            Assert(fresh.Token!=entry.Token,"reused expired reference");
            return;
        }
        for(int i=0;i<2;i++){
            Paste(b,entry,dest.FullName);
            Assert(b.View().TransferFile?.Phase=="pull","request");
            await Done();
            var folder=Path.Combine(dest.FullName,entry.Name+(i==0?"":" (1)"));
            Assert(File.ReadAllBytes(Path.Combine(folder,Path.GetRelativePath(root,file))).SequenceEqual(payload) &&
                Directory.Exists(Path.Combine(folder,Path.GetRelativePath(root,sub),"空")) &&
                new FileInfo(Path.Combine(folder,Path.GetFileName(extra))).Length==0,"intact copies");
        }
        Assert(Saved("b").GroupFolder==null && Saved("b").ReceiveFolder==null &&
            !Saved("a").SendGroupsTrusted && File.ReadAllBytes(file).SequenceEqual(payload),"direct permission widened");
        Console.WriteLine($"PASS {system} repeat paste as a new folder, empty file and nested empty directory, auto-save unchanged");
        Set(b,"send");
        Set(a,"receive");
        await Wait(Ready,"both directions");
        var reverse=await Announce(b,a,source);
        Paste(a,reverse,dest.FullName);
        await Done();
        Assert(File.ReadAllBytes(Path.Combine(dest.FullName,Path.GetRelativePath(root,file))).SequenceEqual(payload) &&
            a.View().FileClipboard.Outgoing==null,"reverse");
        Console.WriteLine($"PASS {system} reverse folder retained name and superseded older outgoing group");
        if(first==second)return;
        var stale=await Announce(a,b,source);
        File.WriteAllText(file,"updated");
        Paste(b,stale,dest.FullName);
        await Done();
        await Wait(()=>b.View().FileClipboard.Incoming==null,"invalidated after source changed");
        Assert(dest.EnumerateFileSystemInfos().Count()==3 && a.View().FileMessage.Contains("来源"),"changed source");
        File.WriteAllBytes(file,payload);
        string many=Directory.CreateDirectory(Path.Combine(root,"many")).FullName;
        for(int i=0;i<256;i++)File.WriteAllText(Path.Combine(many,$"entry{i}"),"x");
        Copy(a,a.View().FileClipboard.SendGroup,many);
        a.Run(new("skip"));
        await Task.Delay(650);
        Assert(Both(s=>s.FileClipboard is {Outgoing:null,Incoming:null,Scanning:false}),"replayed after skip");
        Copy(a,a.View().FileClipboard.SendGroup,many);
        Set(a,"stopSend");
        await Wait(()=>b.View().FileClipboard.ReceiveGroup=="","cancel scan on pause");
        Set(a,"send");
        await Wait(Ready,"resume group");
        Assert(Both(s=>s.FileClipboard is {Outgoing:null,Incoming:null,Scanning:false}),"resumed stale scan");
        Console.WriteLine("PASS changed source, skipped private copy and paused scan cannot leave a reference");
        // Keep a real block in flight long enough to interrupt even on fast loopback.
        relay.Limit=1024*1024;
        foreach(string action in new[]{"cancel","stopReceive","revoke","suspend"}){
            var item=await Announce(a,b,source,extra);
            string key=a.View().FileClipboard.SendGroup;
            Paste(b,item,dest.FullName);
            await Wait(()=>b.View().TransferFile is {Phase:"receive",Offset:>0},"first block");
            if(action=="cancel")b.Run(new("cancelFile",b.View().TransferFile.Token,b.View().Online));
            if(action=="stopReceive")Set(b,"stopReceive");
            if(action=="revoke")a.Run(new("deny","发送文件",a.View().Online));
            if(action=="suspend")b.Run(new("suspend","trial"));
            await Done();
            Assert(dest.EnumerateFileSystemInfos().Count()==3,"partial folder");
            if(action=="cancel"){
                Assert(b.View().FileClipboard.Incoming==item,"cannot retry");
            }else{
                if(action=="stopReceive"){
                    await Wait(()=>a.View().FileClipboard.SendGroup=="","permission revoked");
                    Assert(a.View().FileClipboard.Send==single && a.View().FileClipboard.ReceiveGroup!="","stopped other direction");
                    Set(b,"receive");
                }
                if(action=="revoke"){
                    await Wait(()=>b.View().FileClipboard.ReceiveGroup=="","revoked group");
                    Assert(!Saved("a").CopyGroups && Saved("a").PasteGroups,"revoked preferences");
                    Mode(a,"both");
                    Assert(!a.View().FileClipboard.CopyGroups,"re-grant widened scope");
                    Set(a,"send");
                }
                if(action=="suspend")b.Run(new("resume","trial"));
                await Wait(Ready,"restore",22000);
                Copy(a,key,source);
                Paste(b,item,dest.FullName);
                Assert(a.View().FileClipboard.SendGroup!=key &&
                    Both(s=>s.TransferFile==null && s.FileClipboard is {Incoming:null,Outgoing:null,Scanning:false}),"old group session");
            }
            Console.WriteLine($"PASS {action} while pasting leaves neither partial output nor replayed transfer");
        }
        Set(a,"stopSend");
        a.Run(new("copy","发送文件",a.View().FileClipboard.Send,Encoding.UTF8.GetBytes(extra)));
        await Wait(()=>b.View().FileClipboard.Incoming is {Entries:0},"single still available");
        Assert(b.CanPasteIntoApplication(a.View().Id,b.View().FileClipboard.Incoming.Token),"native single file lost");
        a.Run(new("pauseClipboard"));
        await Wait(()=>b.View().FileClipboard is {Incoming:null,ReceiveGroup:"",SendGroup:""},"stop");
        Assert(!Saved("a").CopyGroups && !Saved("a").PasteGroups,"pause preferences");
        Console.WriteLine("PASS single-file clipboard and native opt-in independent of group paste");
    }
}
