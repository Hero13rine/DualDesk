using System.Net;
using System.Text;
using System.Text.Json;
using Devices;

static class FileGroups
{
    static async Task Wait(Func<bool> check,string tag,int ms=16000){
        for(int i=0;i<ms/20;i++){
            if(check())return;
            await Task.Delay(20);
        }
        throw new TimeoutException(tag);
    }
    static void Check(bool ok,string tag){if(!ok)throw new InvalidDataException(tag);}
    internal static void Storage()
    {
        var temp=Directory.CreateTempSubdirectory("DualDeskIndex-");
        try{
            string root=temp.FullName;
            var folder=Directory.CreateDirectory(Path.Combine(root,"资料 #1"));
            folder.CreateSubdirectory("空文件夹");
            string file=Path.Combine(folder.FullName,"空 格.txt");
            File.WriteAllText(file,"合成内容");
            File.WriteAllBytes(Path.Combine(folder.FullName,"empty.bin"),[]);
            var dest=Directory.CreateDirectory(Path.Combine(root,"target"));
            var profile=temp.CreateSubdirectory("profile").FullName;
            Link.FileGroup Scan(params string[] selected)=>Link.FileGroup.Scan(JsonSerializer.SerializeToUtf8Bytes(selected),default);
            void Refuse(Action action){
                try{action();}
                catch(Exception e)when(e is IOException or ArgumentException or JsonException){return;}
                throw new Exception("unsafe selection or index accepted");
            }
            var batch=Scan(folder.FullName);
            Check(batch.Count==4 && batch.Name==folder.Name,"source tree");
            for(int i=0;i<2;i++){
                using var archive=batch.Pack(default);
                Check(archive.Length==batch.Length,"wire length");
                using var receive=new Link.GroupReceive(dest.FullName,batch.Name,profile);
                receive.Expand(archive,batch.Count,default);
                var name=receive.Commit();
                Check(!dest.EnumerateFileSystemInfos(".dualdesk-*.part").Any() &&
                    !Directory.EnumerateFiles(profile,"group-*.pending").Any(),"batch visible before cleanup");
                Check(name==folder.Name+(i==0?"":" (1)"),"collision");
                var saved=Path.Combine(dest.FullName,name);
                Check(Directory.Exists(Path.Combine(saved,"空文件夹")) &&
                    File.ReadAllText(Path.Combine(saved,"空 格.txt"))=="合成内容" &&
                    new FileInfo(Path.Combine(saved,"empty.bin")).Length==0,"contents");
            }
            Console.WriteLine("PASS completed group leaves no wrapper or receipt before reporting success");
            Console.WriteLine("PASS group storage preserves Unicode, spaces, empty file, empty directory and an existing folder");
            using(var archive=batch.Pack(default)){
                using var receive=new Link.GroupReceive(dest.FullName,batch.Name,profile);
                receive.Expand(archive,batch.Count,default);
            }
            Check(!dest.EnumerateFileSystemInfos("*.part").Any(),"staging");
            using(var archive=batch.Pack(default)){
                using var receive=new Link.GroupReceive(dest.FullName,batch.Name,profile);
                receive.Expand(archive,batch.Count,default);
                string stage=dest.EnumerateDirectories(".dualdesk-*.part").Single().FullName;
                string other=Path.Combine(stage,"unrelated.txt");
                File.WriteAllText(other,"keep");
                string final=Path.Combine(dest.FullName,receive.Commit());
                receive.Dispose();
                Check(receive.WrapperLeft && File.ReadAllText(other)=="keep" &&
                    File.ReadAllText(Path.Combine(final,"空 格.txt"))=="合成内容","foreign item or committed group lost");
            }
            Console.WriteLine("PASS unexpected wrapper contents preserved and reported without rolling back a completed group");
            File.WriteAllText(file,"changed after scan");
            Refuse(()=>batch.Pack(default).Dispose());
            File.WriteAllText(Path.Combine(folder.FullName,".hidden"),"hidden");
            Refuse(()=>Scan(folder.FullName));
            Refuse(()=>Scan(file,file));
            if(!OperatingSystem.IsWindows()){
                string link=Path.Combine(root,"link");
                File.CreateSymbolicLink(link,file);
                Refuse(()=>Scan(link,file));
                var wrapper=Directory.CreateDirectory(Path.Combine(root,"wrapper"));
                Directory.CreateSymbolicLink(Path.Combine(wrapper.FullName,"embedded"),folder.FullName);
                Refuse(()=>Scan(wrapper.FullName));
            }
            Console.WriteLine("PASS abort removes only staging, changed content, hidden entries and repeated source rejected");
            foreach(string bad in new[]{"../file","/etc","file:stream","a//b","C:/test","a/..","a/file.","Startup","CON","a/LaunchAgents","a/other/file","a\\file","a/.secret","a/Link.LNK","a/address.url","a/finder.App","a/COM¹.dat","a/lpt²"}){
                Refuse(()=>Link.FileGroup.Validate([new("a",-1),new(bad,0)],0));
            }
            Refuse(()=>Link.FileGroup.Validate([new("A",-1),new("a",-1)],0));
            Refuse(()=>Link.FileGroup.Validate([new("café",-1),new("cafe\u0301",-1)],0));
            Refuse(()=>Link.FileGroup.Validate([new("z",0),new("z/c",0)],0));
            Refuse(()=>Link.FileGroup.Validate([new("z",-1),new("z/c",long.MaxValue)],1));
            Refuse(()=>Link.FileGroup.Validate([new("z",-1),new("z/c",0)],1));
            Refuse(()=>Link.FileGroup.Validate(Enumerable.Range(0,4097).Select(i=>new Link.GroupEntry("item"+i,0)).ToArray(),0));
            Refuse(()=>Link.FileGroup.ReadIndex(new MemoryStream([0xff,0xff,0xff,0x7f]),1,out _));
            Refuse(()=>Link.FileGroup.ReadIndex(new MemoryStream([8,0,0,0,0]),1,out _));
            Console.WriteLine("PASS index rejects absolute, parent, invalid, colliding, undeclared, excessive, truncated and inconsistent entries");
        } finally{temp.Delete(true);}
    }

    public static async Task Stress()
    {
        var root=Directory.CreateTempSubdirectory("DualDeskMany-");
        try{
            var source=root.CreateSubdirectory("目录 & 归档 #1");
            var destination=root.CreateSubdirectory("dest");
            var files=new List<string>();
            var random=new Random(39);
            for(int i=0;i<32;i++){
                var child=source.CreateSubdirectory("第 "+i+" 组");
                for(int j=0;j<64;j++){
                    byte[] content=new byte[(i*64+j)%129];
                    random.NextBytes(content);
                    var file=Path.Combine(child.FullName,"条目 #"+j+".dat");
                    File.WriteAllBytes(file,content);
                    files.Add(file);
                }
            }
            var big=Path.Combine(source.FullName,"超过单文件上限.bin");
            var bytes=new byte[1024*1024];
            using(var data=File.Create(big)){
                for(int i=0;i<70;i++){random.NextBytes(bytes);data.Write(bytes);}
                data.Write([1,2,3]);
            }
            files.Add(big);
            using var a=new Link(Path.Combine(root.FullName,"a"),IPAddress.Loopback,"From",42185,42186,sender:true);
            using var b=new Link(Path.Combine(root.FullName,"b"),IPAddress.Loopback,"To",42186,42185,receiver:new InputSink(_=>true));
            var pair=new[]{a,b};
            foreach(var n in pair)n.Run(new("add"));
            a.Run(new("pair","127.0.0.1"));
            await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
            foreach(var n in pair)n.Run(new("yes","",n.View().Ticket));
            await Wait(()=>pair.All(n=>n.View().FileClipboard is {Groups:true}),"ready");
            using var process=System.Diagnostics.Process.GetCurrentProcess();
            var start=System.Diagnostics.Stopwatch.StartNew();
            var cpu=process.TotalProcessorTime;
            a.Run(new("offerGroup","",a.View().Online,JsonSerializer.SerializeToUtf8Bytes(new[]{source.FullName})));
            await Wait(()=>b.View().TransferFile?.Phase=="wait" || a.View().TransferFile==null,"scanning",60000);
            var offer=b.View().TransferFile;
            Check(offer!=null && offer.Entries==2082 && offer.Length>70*1024*1024,"index "+a.View().FileMessage);
            Console.WriteLine($"STATS index entries={offer.Entries} bytes={offer.Length} in {start.Elapsed.TotalSeconds:F2}s");
            b.Run(new("acceptFile",offer.Token,b.View().Online,Encoding.UTF8.GetBytes(destination.FullName)));
            long offset=0;
            string previous="";
            while(b.View().TransferFile is {} current){
                if(current.Phase!=previous){
                    Console.WriteLine($"STATS {current.Phase} t={start.Elapsed.TotalSeconds:F2}s");
                    previous=current.Phase;
                }
                Check(current.Offset>=offset && current.Offset<=current.Length && start.Elapsed.TotalSeconds<360,"progress or timeout");
                offset=current.Offset;
                await Task.Delay(50);
            }
            await Wait(()=>a.View().TransferFile==null,"finish");
            double elapsed=start.Elapsed.TotalSeconds;
            double busy=(process.TotalProcessorTime-cpu).TotalSeconds;
            var final=Path.Combine(destination.FullName,source.Name);
            Check(Directory.Exists(final) && destination.EnumerateFileSystemInfos().Count()==1,"complete group "+b.View().FileMessage);
            long total=0;
            foreach(string file in files){
                string target=Path.Combine(final,Path.GetRelativePath(source.FullName,file));
                using var original=File.OpenRead(file);
                using var copy=File.OpenRead(target);
                total+=original.Length;
                Check(original.Length==copy.Length &&
                    System.Security.Cryptography.SHA256.HashData(original).SequenceEqual(System.Security.Cryptography.SHA256.HashData(copy)),"altered content");
            }
            Check(Directory.EnumerateFiles(final,"*",SearchOption.AllDirectories).Count()==files.Count,"count");
            string peak=process.PeakWorkingSet64>0?process.PeakWorkingSet64.ToString():"n/a";
            Console.WriteLine($"PASS files={files.Count} bytes={total} time={elapsed:F2}s rate={total/1048576.0/elapsed:F2}MiB/s cpu={busy:F2}s peak={peak} verified=all");
        }finally{root.Delete(true);}
    }

    public static async Task Run(){
        Storage();
        var dir=Directory.CreateTempSubdirectory("DualDeskGroupTrial-");
        try{await Clients(dir.FullName);}
        finally{dir.Delete(true);}
    }

    static async Task Clients(string root){
        using var relay=new SlowClipboard.Relay(42182);
        using var a=new Link(Path.Combine(root,"a"),IPAddress.Loopback,"From",42181,relay.Port,sender:true);
        using var b=new Link(Path.Combine(root,"b"),IPAddress.Loopback,"To",42182,42181,receiver:new InputSink(_=>true));
        var pair=new[]{a,b};
        bool Both(Func<Snapshot,bool> ok)=>pair.All(n=>ok(n.View()));
        foreach(var n in pair)n.Run(new("add"));
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
        foreach(var n in pair)n.Run(new("yes","",n.View().Ticket));
        await Wait(()=>Both(s=>s.CanFiles && s.FileClipboard!=null),"ready");
        string folder=Directory.CreateDirectory(Path.Combine(root,"示例 项目 #1")).FullName;
        string empty=Directory.CreateDirectory(Path.Combine(folder,"空目录")).FullName;
        var nested=Directory.CreateDirectory(Path.Combine(folder,"资料","照片 & 文本"));
        string file=Path.Combine(nested.FullName,"第一份 #1.txt");
        string standalone=Path.Combine(root,"空.bin");
        byte[] bytes=new byte[1024*1024+11];
        new Random(39).NextBytes(bytes);
        File.WriteAllBytes(file,bytes);
        File.WriteAllBytes(standalone,[]);
        var destination=Directory.CreateDirectory(Path.Combine(root,"target"));
        void Offer(Link from,params string[] sources)=>from.Run(new("offerGroup","",from.View().Online,JsonSerializer.SerializeToUtf8Bytes(sources)));
        void Accept(Link to,string path)=>to.Run(new("acceptFile",to.View().TransferFile.Token,to.View().Online,Encoding.UTF8.GetBytes(path)));
        async Task Idle(int ms=15000)=>await Wait(()=>Both(s=>s.TransferFile==null),"finish "+a.View().FileMessage+" | "+b.View().FileMessage,ms);
        Peer Saved(string dir)=>JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(Path.Combine(root,dir,"devices.json")))!.Peers.Single();
        string simple=Directory.CreateDirectory(Path.Combine(root,"single")).FullName;
        a.Run(new("offerFile",standalone,a.View().Online));
        await Wait(()=>b.View().TransferFile?.Phase=="wait","single");
        Accept(b,Path.Combine(simple,"zero"));
        await Idle();
        Check(File.Exists(Path.Combine(simple,"zero")) && Saved("b").GroupFolder==null && !Saved("a").SendGroupsTrusted,"single consent");
        Offer(a,folder,standalone);
        await Wait(()=>b.View().TransferFile?.Phase=="wait","missing batch offer",8000);
        var first=b.View().TransferFile;
        Check(first.Entries==6 && b.View().FileClipboard.Groups && !destination.EnumerateFileSystemInfos().Any(),"group consent");
        Check(Directory.GetFiles(simple).Length==1,"single consent widened");
        Console.WriteLine("PASS group metadata before folder selection, single file authorization remains separate");
        Accept(b,destination.FullName);
        await Idle();
        var saved=destination.GetDirectories().Single();
        string relative=Path.GetRelativePath(root,file);
        Check(File.ReadAllBytes(Path.Combine(saved.FullName,relative)).SequenceEqual(bytes) &&
            new FileInfo(Path.Combine(saved.FullName,Path.GetFileName(standalone))).Length==0 &&
            Directory.Exists(Path.Combine(saved.FullName,Path.GetRelativePath(root,empty))),"batch transfer");
        Check(Saved("b").GroupFolder==LocalEntry.Canonical(destination.FullName) &&
            Saved("b").ReceiveFolder==simple && Saved("a").SendGroupsTrusted,"scoped grant");
        Offer(a,folder,standalone);
        await Idle();
        Check(destination.GetDirectories().Length==2 && destination.GetDirectories().All(d=>
                File.ReadAllBytes(Path.Combine(d.FullName,relative)).SequenceEqual(bytes)),"second copy");
        Console.WriteLine("PASS two automatic destinations remain independent, repeated group saves a second intact copy");
        var reverse=Directory.CreateDirectory(Path.Combine(root,"reverse"));
        Offer(b,folder);
        await Wait(()=>a.View().TransferFile?.Phase=="wait","reverse offer");
        Accept(a,reverse.FullName);
        await Idle();
        Check(File.ReadAllBytes(Path.Combine(reverse.FullName,relative)).SequenceEqual(bytes) &&
            File.ReadAllBytes(file).SequenceEqual(bytes),"reverse structure");
        Console.WriteLine("PASS reverse single folder has one root with original contents intact");
        // Keep a real block in flight long enough to interrupt even on fast loopback.
        relay.Limit=1024*1024;
        foreach(bool deny in new[]{false,true}){
            Offer(a,folder);
            await Wait(()=>b.View().TransferFile is {Offset:>0},"cancel");
            if(deny)b.Run(new("deny","接收文件",a.View().Id));
            else b.Run(new("cancelFile",b.View().TransferFile.Token,a.View().Id));
            await Idle();
            Check(destination.EnumerateFileSystemInfos().Count()==2,"partial group");
        }
        relay.Limit=0;
        Check(Saved("b").GroupFolder==null && Saved("b").ReceiveFolder==null,"revoke destinations");
        Console.WriteLine("PASS cancel and revoke never expose partial groups and remove both destination grants on revoke");
        Offer(a,folder);
        await Wait(()=>b.View().TransferFile?.Phase=="wait","changed offer");
        File.WriteAllText(file,"changed before pack");
        Accept(b,destination.FullName);
        await Idle();
        Check(destination.EnumerateFileSystemInfos().Count()==2 && a.View().FileMessage.Contains("来源"),"modified source");
        File.WriteAllBytes(file,bytes);
        Offer(a,folder);
        await Idle();
        Check(destination.EnumerateFileSystemInfos().Count()==3 && File.ReadAllBytes(Path.Combine(destination.FullName,relative)).SequenceEqual(bytes),"safe retry");
        Console.WriteLine("PASS changed source rejected at approval, explicit retry succeeds");
        b.Run(new("deny","接收文件",a.View().Id));
        Offer(a,folder);
        await Wait(()=>b.View().TransferFile?.Phase=="wait","revoke offer");
        a.Run(new("deny","发送文件",b.View().Id));
        await Idle();
        Check(!Saved("a").SendGroupsTrusted && !Saved("a").SendFilesTrusted && Both(s=>s.Online!=""),"send revoked");
        Console.WriteLine("PASS revoking sender stops pending offer and clears both direct sending choices");
    }
}
