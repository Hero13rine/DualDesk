using Devices;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

static class FilePaste
{
    public static async Task Run()
    {
        foreach(var (first,second) in new[]{(true,false),(false,false),(true,true)}){
            var root=Directory.CreateTempSubdirectory("DualDeskFileClip-");
            try{await Check(root.FullName,first,second);}
            finally{root.Delete(true);}
        }
    }

    static async Task Check(string root,bool first,bool second)
    {
        Link Client(bool mac,string name,int port,int other)=>new(Path.Combine(root,name),IPAddress.Loopback,"Twin",port,other,
            sender:mac,receiver:mac ? null : new InputSink(_=>false));
        using var relay=new SlowClipboard.Relay(38754);
        using var a=Client(first,"a",38753,relay.Port);
        using var b=Client(second,"b",38754,38753);
        Link[] pair=[a,b];
        string system=first==second ? first?"Mac pair":"Windows pair" : "mixed";
        string path=Path.Combine(root,"合成 文件 #1.txt");
        string folder=Directory.CreateDirectory(Path.Combine(root,"dest")).FullName;
        byte[] payload=new byte[1024*1024+13];
        new Random(35).NextBytes(payload);
        File.WriteAllBytes(path,payload);
        bool Both(Func<Snapshot,bool> test)=>pair.All(n=>test(n.View()));
        async Task Wait(Func<bool> check,string label){
            for(int i=0;i<480;i++){ if(check())return;await Task.Delay(25); }
            throw new Exception(label+" "+a.View().FileMessage+" / "+b.View().FileMessage+" "+a.View().LastStop+" / "+b.View().LastStop);
        }
        void Assert(bool condition,string label){if(!condition)throw new Exception(system+" "+label);}
        void Mode(Link n,string mode)=>n.Run(new("fileClipboard",mode,n.View().Online));
        void Copy(Link n,string file)=>n.Run(new("copy","发送文件",n.View().FileClipboard!.Send,Encoding.UTF8.GetBytes(file)));
        void Paste(Link n,string token,string dest)=>n.Run(new("pasteFile",token,n.View().Online,Encoding.UTF8.GetBytes(dest)));
        void Clean()=>Assert(!Directory.EnumerateFiles(folder,"*.part").Any(),"incomplete file");
        bool Ready()=>Both(s=>s.FileClipboard is {Send.Length:64,Receive.Length:64});
        async Task<FileReference> Announce(Link src,Link dst,string file){
            Copy(src,file);
            var offered=src.View().FileClipboard?.Outgoing ?? throw new Exception("copy "+src.View().FileMessage);
            await Wait(()=>dst.View().FileClipboard?.Incoming==offered,"metadata");
            Assert(offered.Name==Path.GetFileName(file) && offered.Length==new FileInfo(file).Length,"metadata");
            return offered;
        }
        async Task Deliver(Link n,FileReference item,string name,byte[] expected){
            var dest=Path.Combine(folder,name);
            Paste(n,item.Token,dest);
            Assert(n.View().TransferFile is {Phase:"pull",Offset:0},"no pull");
            await Wait(()=>Both(s=>s.TransferFile==null) && File.Exists(dest),"receive");
            Assert(File.ReadAllBytes(dest).SequenceEqual(expected),"wrong content");
            Clean();
        }
        var events=new ConcurrentQueue<Transfer>();
        b.Received+=events.Enqueue;
        foreach(var n in pair)n.Run(new("add"));
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
        foreach(var n in pair)n.Run(new("yes","",n.View().Ticket));
        await Wait(()=>Both(s=>s.FileClipboard!=null),"negotiation");
        foreach(var n in pair){
            n.Run(new("allow","发送文件",n.View().Online));
            n.Run(new("allow","接收文件",n.View().Online));
            n.Run(new("clipKind","文本",n.View().Online,[1]));
        }
        await Wait(()=>Both(s=>s.Sharing.Count==2),"text");
        Assert(Both(s=>s.FileClipboard is {Send:"",Receive:"",Copy:false,Paste:false}),"file permission widened");
        Mode(a,"send"); Mode(b,"receive");
        await Wait(()=>a.View().FileClipboard is {Send.Length:64,Receive:""} &&
            b.View().FileClipboard is {Send:"",Receive.Length:64},"single direction");
        Copy(b,path);
        Assert(b.View().FileClipboard!.Outgoing==null,"reverse copy");
        var item=await Announce(a,b,path);
        await Wait(()=>!events.IsEmpty,"metadata delivery");
        var metadata=events.Single();
        Assert(metadata.Direction=="接收文件" && JsonSerializer.Deserialize<FileReference>(metadata.Data)==item &&
            metadata.Data.Length<512 && !Encoding.UTF8.GetString(metadata.Data).Contains(root),"path or data sent early");
        await Task.Delay(350);
        Assert(Both(s=>s.TransferFile==null) && !Directory.EnumerateFileSystemEntries(folder).Any(),"early transfer");
        Console.WriteLine($"PASS {system}: separate grants, one-way clipboard, metadata only ({metadata.Data.Length} bytes)");
        var wrong=Path.Combine(folder,"wrong");
        Paste(b,Guid.NewGuid().ToString("N"),wrong);
        Assert(b.View().TransferFile==null && !File.Exists(wrong),"stale paste");
        await Deliver(b,item,"一.txt",payload);
        Paste(b,item.Token,Path.Combine(folder,"一.txt"));
        Assert(b.View().TransferFile==null && b.View().FileMessage.Contains("已存在"),"overwrite");
        await Deliver(b,item,"二.txt",payload);
        Assert(File.ReadAllBytes(path).SequenceEqual(payload),"modified original");
        var saved=JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(Path.Combine(root,"b","devices.json")))!.Peers.Single();
        Assert(saved.ReceiveFolder==null && !saved.SendFilesTrusted,"paste changed direct file consent");
        Mode(a,"both");Mode(b,"both");
        await Wait(Ready,"both");
        var empty=Path.Combine(root,"空文件.txt");
        File.WriteAllBytes(empty,[]);
        await Deliver(a,await Announce(b,a,empty),"空.txt",[]);
        Console.WriteLine($"PASS {system}: repeat paste, conflict, source preserved, reverse empty file, no auto-save grant");
        if(first==second)return;
        var application=await Announce(a,b,path);
        Assert(!await b.PasteIntoApplication(a.View().Id,application.Token,wrong,default),"implicit system paste");
        b.Run(new("systemPaste","on",a.View().Id));
        Assert(b.CanPasteIntoApplication(a.View().Id,application.Token) &&
            !b.CanPasteIntoApplication(b.View().Id,application.Token),"system paste scope");
        // Keep a real block in flight long enough to interrupt even on fast loopback.
        relay.Limit=1024*1024;
        using(var cancel=new CancellationTokenSource()){
            var request=b.PasteIntoApplication(a.View().Id,application.Token,wrong,cancel.Token);
            await Wait(()=>b.View().TransferFile is {Offset:>0},"cancel native");
            cancel.Cancel();
            Assert(!await request && !File.Exists(wrong),"abort native");
            Clean();
        }
        relay.Limit=0;
        await Wait(()=>Both(s=>s.TransferFile==null),"native cancellation acknowledged");
        string oldAttempt=application.Token+Guid.NewGuid().ToString("N");
        string attempt=application.Token+Guid.NewGuid().ToString("N");
        var active=b.DeliverApplicationPaste(new("pasteApplication",attempt,a.View().Id,Encoding.UTF8.GetBytes(wrong)));
        b.Run(new("cancelApplication",oldAttempt,a.View().Id));
        b.Run(new("cancelApplication",attempt,b.View().Id));
        Assert(b.View().TransferFile!=null,"stale owner interrupted a new request");
        b.Run(new("cancelApplication",attempt,a.View().Id));
        Assert(await active is {Delivered:false} && !File.Exists(wrong),"owner exit left a native paste running");
        Clean();
        await Wait(()=>Both(s=>s.TransferFile==null),"owner cancellation acknowledged");
        Assert(b.CanPasteIntoApplication(a.View().Id,application.Token),"lost panel reference on owner exit");
        Console.WriteLine("PASS only matching device, reference and owner request can cancel native paste");
        var delayed=b.PasteIntoApplication(a.View().Id,application.Token,wrong,default);
        b.Run(new("systemPaste","off",a.View().Id));
        Assert(!await delayed && !File.Exists(wrong) && b.View().FileClipboard!.Paste,"stop native");
        Clean();
        await Wait(()=>Both(s=>s.TransferFile==null),"native stop acknowledged");
        Console.WriteLine("PASS application paste is opt-in, device-scoped and independently cancellable");
        b.Run(new("systemPaste","on",a.View().Id));
        var nativePath=Path.Combine(folder,"native.txt");
        using(var deadline=new CancellationTokenSource(12000)){
            Assert(await b.PasteIntoApplication(a.View().Id,application.Token,nativePath,deadline.Token) &&
                File.ReadAllBytes(nativePath).SequenceEqual(payload),"native file commit");
        }
        await Wait(()=>Both(s=>s.TransferFile==null),"native confirmation");
        b.Run(new("deny","接收文件",a.View().Id));
        Assert(!b.View().FileClipboard!.Native && !b.CanPasteIntoApplication(a.View().Id,application.Token),"native revoke");
        await Wait(()=>a.View().FileClipboard?.Send=="","sender observed revoke");
        Mode(b,"both");
        await Wait(Ready,"re-authorization");
        Assert(!b.View().FileClipboard!.Native,"native grant restored without selection");
        Console.WriteLine("PASS application delivery after integrity check, revoke removes system paste preference");
        var missing=await Announce(a,b,path);
        File.Delete(path);
        Paste(b,missing.Token,wrong);
        await Wait(()=>Both(s=>s.TransferFile==null) && b.View().FileClipboard!.Incoming==null,"deleted original");
        Assert(!File.Exists(wrong),"missing file committed");
        Clean();
        File.WriteAllBytes(path,payload);
        var old=await Announce(a,b,path);
        b.Run(new("copy","发送文本",b.View().Sharing["发送文本"],[1,2,3]));
        await Wait(()=>Both(s=>s.FileClipboard is {Incoming:null,Outgoing:null}),"reverse text supersedes");
        Paste(b,old.Token,wrong);
        Assert(b.View().TransferFile==null,"paste after text");
        await Announce(a,b,path);
        a.Run(new("skip"));
        await Wait(()=>b.View().FileClipboard!.Incoming==null,"sensitive update");
        Console.WriteLine("PASS deleted source, subsequent local text and skipped content invalidate file reference");
        // Keep a real block in flight long enough to interrupt even on fast loopback.
        relay.Limit=1024*1024;
        foreach(var action in new[]{"cancel","deny","suspend"}){
            var next=await Announce(a,b,path);
            string previous=b.View().FileClipboard!.Receive;
            Paste(b,next.Token,wrong);
            await Wait(()=>b.View().TransferFile is {Phase:"receive",Offset:>0},"started delivery");
            if(action=="cancel")b.Run(new("cancelFile",b.View().TransferFile!.Token,b.View().Online));
            if(action=="deny")a.Run(new("deny","发送文件",a.View().Online));
            if(action=="suspend")b.Run(new("suspend","trial"));
            await Wait(()=>Both(s=>s.TransferFile==null),"stopped delivery");
            Assert(!File.Exists(wrong),"partial delivery");
            Clean();
            if(action=="suspend"){
                b.Run(new("resume","trial"));
                await Wait(Ready,"resume");
            }
            if(action=="deny"){
                await Wait(()=>b.View().FileClipboard!.Receive=="","remote revoked");
                Assert(a.View().FileClipboard!.Receive!="" && Both(s=>s.Sharing.Count==2),"unrelated revoke");
                Mode(a,"both");await Wait(Ready,"restore");
            }
            if(action!="cancel"){
                Assert(b.View().FileClipboard!.Receive!=previous && Both(s=>s.FileClipboard!.Incoming==null),"stale session");
                Paste(b,next.Token,wrong);
                Assert(b.View().TransferFile==null,"replayed paste");
            }
            Console.WriteLine($"PASS {action} during file paste, no partial file or stale request");
        }
        await Deliver(a,await Announce(b,a,path),"回传.bin",payload);
        a.Run(new("pauseClipboard"));
        await Wait(()=>b.View().FileClipboard is {Send:"",Receive:""},"stop clipboard");
        Assert(a.View().FileClipboard is {Copy:false,Paste:false} && a.View().Sharing.Count==0,"preferences");
        Assert(!File.ReadAllText(Path.Combine(root,"a","devices.json")).Contains(item.Token),"stored reference");
        Console.WriteLine("PASS nonempty reverse transfer after restart, pause and no reference history");
    }
}
