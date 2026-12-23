using Devices;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Diagnostics;

static class GroupDrag
{
    static void Check(bool value,string why){if(!value)throw new InvalidDataException(why);}
    static async Task Wait(Func<bool> ok,string why,int limit=15000){
        var start=Stopwatch.StartNew();
        while(!ok()){
            if(start.ElapsedMilliseconds>limit)throw new TimeoutException(why);
            await Task.Delay(12);
        }
    }
    public static async Task Run(bool smoke=false,bool stress=false)
    {
        var root=Directory.CreateTempSubdirectory("DualDeskGroupDrag-");
        try{await Pair(root,smoke,stress);}
        finally{root.Delete(true);}
    }

    static async Task Pair(DirectoryInfo root,bool smoke,bool stress)
    {
        var socket=new TcpListener(IPAddress.Loopback,0);
        socket.Start();
        int port=((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        int inputs=0;
        string inbox=root.CreateSubdirectory("inbox").FullName;
        string child=Directory.CreateDirectory(Path.Combine(inbox,"子目录")).FullName;
        string album=root.CreateSubdirectory("资料 01").FullName;
        string empty=Directory.CreateDirectory(Path.Combine(album,"空文件夹")).FullName;
        string text=Path.Combine(album,"摘要.txt"),extra=Path.Combine(root.FullName,"空文件.txt");
        File.WriteAllText(text,"message");
        File.WriteAllBytes(extra,[]);
        string[] both=[album,extra];
        using var b=new Link(Path.Combine(root.FullName,"b"),IPAddress.Loopback,"B",port,0,
            receiver:new InputSink(_=>{Interlocked.Increment(ref inputs);return true;}));
        using var bridge=new SlowClipboard.Relay(port);
        using var a=new Link(Path.Combine(root.FullName,"a"),IPAddress.Loopback,"A",0,bridge.Port,sender:true);
        a.ReverseReceived+=packet=>Interlocked.Add(ref inputs,packet.Events.Length);
        var pair=new[]{a,b};
        bool Both(Func<Snapshot,bool> ok)=>pair.All(p=>ok(p.View()));
        using var pulse=new Timer(_=>{
            var view=a.View();
            a.Run(new("input","pulse",view.InputSession));
            b.Run(new("macInput","pulse",b.View().InputSession));
            if(view.FileDrag?.Outgoing is {Released:false} drag)a.Run(new("dragPulse",drag.File.Token,view.InputSession));
        },null,0,150);
        foreach(var side in pair){
            side.Run(new("screens","""[{"Key":"Panel","X":0,"Y":0,"W":1440,"H":900}]"""));
            side.Run(new("add"));
        }
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
        foreach(var side in pair)side.Run(new("trustBoth","",side.View().Ticket,[1]));
        await Wait(()=>Both(s=>s.FileDrag?.Batch?.Supported==true && s.FileClipboard?.Groups==true),"ready");
        Check(Both(s=>s.FileDrag.Batch is {Send:false,Receive:false,Ready:false}),"implicit consent");
        void Scope(Link side,string action,bool on=true)=>side.Run(new(action,on?"on":"off",side.View().Online));
        void Choose()=>b.Run(new("dragFolder","set",b.View().Online,Encoding.UTF8.GetBytes(inbox)));
        Scope(a,"dragSendGroups");
        Scope(b,"dragReceiveGroups");
        Check(Both(s=>s.FileDrag.Batch is {Send:false,Receive:false}),"batch before scope");
        Scope(a,"dragSend");
        Choose();
        Scope(b,"dragDirect");
        await Wait(()=>a.View().FileDrag.CanStart && b.View().FileDrag.Direct,"single drag");
        string session="",token="";
        void Source(string action,int x=40,string[] paths=null){
            var bytes=JsonSerializer.SerializeToUtf8Bytes(new{Screen="Panel",X=x,Y=65,Paths=paths});
            a.Run(new(action,token,session,bytes));
        }
        bool Idle()=>Both(s=>s.FileDrag is {Outgoing:null,Incoming:null} && s.TransferFile==null);
        void Start(string[] paths){
            Check(Idle(),"overlap");
            session=a.View().InputSession;
            token=Guid.NewGuid().ToString("N");
            Source("dragStart",40,paths);
        }
        Start(both);
        Check(Idle(),"unapproved batch");
        Scope(a,"dragSendGroups");
        Start(both);
        Check(Idle(),"one side only");
        Scope(b,"dragReceiveGroups");
        await Wait(()=>a.View().FileDrag.Batch?.Ready==true && b.View().FileDrag.Batch?.Receiving==true,"batch consent");
        Start(both);
        Check(a.View().FileDrag.Outgoing!=null,"batch must start with both grants");
        await Wait(()=>b.View().FileDrag.Incoming?.File.Entries==4,"batch metadata");
        Check(b.View().FileDrag.Incoming is {File.Name:"收到的文件（2 项）",Payload:7} &&
            Both(s=>s.TransferFile==null && s.FileClipboard is {Copy:false,Paste:false,CopyGroups:false,PasteGroups:false}),
            "names or permissions");
        void Target(bool direct=true){
            var incoming=b.View().FileDrag.Incoming;
            var target=JsonSerializer.SerializeToUtf8Bytes(new {incoming.Step,incoming.Released,Direct=direct,Path=direct?child:inbox});
            b.Run(new("dragTarget",token,session,target));
        }
        async Task Ready()=>await Wait(()=>Idle() && a.View().FileDrag is {CanStart:true,Batch.Ready:true} &&
            b.View().FileDrag is {Direct:true,Batch.Receiving:true},"batch readiness");
        async Task Hover(string[] entries,int step=1){
            await Ready();
            Start(entries);
            for(int i=1;i<step;i++)Source("dragMove",40+i);
            await Wait(()=>b.View().FileDrag.Incoming is {} item && item.Step==step && item.File.Token==token,"metadata");
            Check(Both(s=>s.TransferFile==null),"early transfer");
        }
        async Task Aim(bool direct=true){
            Target(direct);
            await Wait(()=>b.View().FileDrag.Incoming?.Confirmed==true,"approval");
            Check(a.View().FileDrag.Outgoing?.Ready==true && Both(s=>s.TransferFile==null),"early content");
        }
        async Task Release(bool direct=true){
            var item=b.View().FileDrag.Incoming;
            Source("dragRelease",item.Point.X);
            await Wait(()=>b.View().FileDrag.Incoming?.Released==true,"release");
            Target(direct);
        }
        void Clean(){
            Check(!Directory.EnumerateFileSystemEntries(child).Any() && Directory.EnumerateFileSystemEntries(inbox).Single()==child &&
                Both(s=>s.RetryFile==null) && inputs==0,"unexpected contents, retry or input");
        }
        await Aim();
        Clean();
        string delivered=Path.Combine(child,"收到的文件（2 项）");
        var completed=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Inspect(Snapshot state){
            if(state.TransferFile==null && Directory.Exists(delivered))
                completed.TrySetResult(!Directory.EnumerateFileSystemEntries(child,".dualdesk-*.part").Any() &&
                    !Directory.EnumerateFiles(Path.Combine(root.FullName,"b"),"group-*.pending").Any());
        }
        b.Changed+=Inspect;
        try{
            await Release();
            await Wait(()=>Idle() && Directory.Exists(delivered),"batch delivery");
            Check(await completed.Task.WaitAsync(TimeSpan.FromSeconds(2)),"staging visible in first completion notification");
        }finally{b.Changed-=Inspect;}
        Console.WriteLine("PASS first completion notification sees final directory without staging or receipt");
        void Verify(string folder){
            Check(File.ReadAllText(Path.Combine(folder,"资料 01","摘要.txt"))=="message" &&
                Directory.Exists(Path.Combine(folder,"资料 01","空文件夹")) &&
                File.ReadAllBytes(Path.Combine(folder,"空文件.txt")).Length==0 &&
                Directory.EnumerateFileSystemEntries(folder).Count()==2 &&
                Directory.EnumerateFileSystemEntries(Path.Combine(folder,"资料 01")).Count()==2 &&
                File.ReadAllText(text)=="message" && File.Exists(extra) && Directory.Exists(empty),"group structure");
        }
        Verify(delivered);
        Check(Both(s=>s.InputSession==session && !s.Across && !s.OnMac && s.RetryFile==null) && inputs==0,"unexpected actions");
        Console.WriteLine("PASS both batch grants, no clipboard or device page access, window drop preserves empty files and folders");
        foreach(var side in pair)Scope(side,"dragBoth");
        await Wait(()=>Both(s=>s.FileDrag.Both && s.FileDrag.RemotePointer && s.FileDrag.Batch.Ready),"both directions");
        await Hover(both);
        await Aim();
        await Release();
        await Wait(()=>Idle() && Directory.Exists(Path.Combine(child,"资料 01")),"unwrapped selection");
        Verify(delivered);
        Check(File.ReadAllText(Path.Combine(child,"资料 01","摘要.txt"))=="message" &&
            File.Exists(Path.Combine(child,"空文件.txt")) && Directory.EnumerateFileSystemEntries(child).Count()==3,"wrapper");
        await Hover(both);
        await Aim();
        await Release();
        await Wait(()=>Idle() && Directory.Exists(Path.Combine(child,"资料 01 (1)")),"unwrapped duplicate");
        Check(File.Exists(Path.Combine(child,"空文件 (1).txt")) &&
            Directory.EnumerateFileSystemEntries(child).Count()==5,"duplicate target or staging left");
        foreach(var suffix in new[]{""," (1)"}){
            File.Delete(Path.Combine(child,"空文件"+suffix+".txt"));
            Directory.Delete(Path.Combine(child,"资料 01"+suffix),true);
        }
        foreach(var side in pair)Scope(side,"dragBoth",false);
        await Wait(()=>Both(s=>s.FileDrag is {Send:false,AtPointer:false,Batch.Send:false,Batch.Receive:false,CanStart:false}),"stop");
        Console.WriteLine("PASS one-click bidirectional pointer mode, unwrapped mixed selection twice, no overwrite, stop");
        if(smoke)return;
        Scope(a,"dragSend");
        Choose();
        Scope(b,"dragDirect");
        Scope(a,"dragSendGroups");
        Scope(b,"dragReceiveGroups");
        await Ready();
        if(stress){
            var many=root.CreateSubdirectory("批量 4096");
            var paths=new List<string>();
            long total=0;
            var random=new Random(51);
            var folders=Enumerable.Range(0,32).Select(i=>many.CreateSubdirectory($"分组 {i}")).ToArray();
            for(int i=0;i<4062;i++){
                byte[] block=new byte[i%251];
                random.NextBytes(block);
                var file=Path.Combine(folders[i%32].FullName,$"示例 {i}.dat");
                File.WriteAllBytes(file,block);
                total+=block.Length;
                paths.Add(file);
            }
            string big=Path.Combine(many.FullName,"长文件.bin");
            using(var content=File.Create(big)){
                var block=new byte[1024*1024];
                for(int i=0;i<68;i++){random.NextBytes(block);content.Write(block);}
                total+=content.Length;
            }
            paths.Add(big);
            string over=Path.Combine(many.FullName,"超限");
            File.WriteAllBytes(over,[]);
            await Ready();
            Start([many.FullName]);
            await Wait(Idle,"4097 must fail before motion",45000);
            Check(!Directory.Exists(Path.Combine(inbox,many.Name)),"early folder");
            File.Delete(over);
            var clock=Stopwatch.StartNew();
            await Hover([many.FullName],120);
            Check(b.View().FileDrag.Incoming is {File.Entries:4096,Point.X:159} summary && summary.Payload==total,
                "boundary summary");
            long scan=clock.ElapsedMilliseconds;
            await Aim(false);
            await Release(false);
            string target=Path.Combine(inbox,many.Name);
            long last=0;
            string previous="";
            while(!Idle()){
                if(b.View().TransferFile is {} transfer){
                    if(previous!=transfer.Phase){
                        Console.WriteLine($"STATS group drag {transfer.Phase} ms={clock.ElapsedMilliseconds}");
                        previous=transfer.Phase;
                    }
                    Check(transfer.Offset>=last && transfer.Offset<=transfer.Length,"decreasing offset");
                    last=transfer.Offset;
                }
                Check(clock.Elapsed.TotalSeconds<360,"duration");
                await Task.Delay(30);
            }
            long elapsed=clock.ElapsedMilliseconds;
            Check(Directory.Exists(target) && Directory.EnumerateFileSystemEntries(target,"*",SearchOption.AllDirectories).Count()==4095 &&
                Both(s=>s.InputSession==session && s.Shared && s.RetryFile==null) && inputs==0,"boundary result");
            foreach(string file in paths){
                using var original=File.OpenRead(file);
                using var copy=File.OpenRead(Path.Combine(target,Path.GetRelativePath(many.FullName,file)));
                Check(original.Length==copy.Length &&
                    System.Security.Cryptography.SHA256.HashData(original).SequenceEqual(System.Security.Cryptography.SHA256.HashData(copy)),
                    "bulk data");
            }
            Console.WriteLine($"PASS 4097 refused, 4096 entries, 120 positions, {paths.Count} verified files, payload={total}, hover={scan}ms, elapsed={elapsed}ms, inputs={inputs}");
            return;
        }

        await Hover(both,35);
        await Aim();
        await Release();
        await Wait(Idle,"duplicate batch");
        Verify(delivered);
        Verify(delivered+" (1)");
        Directory.Delete(delivered,true);
        Directory.Delete(delivered+" (1)",true);
        await Hover([empty]);
        Check(b.View().FileDrag.Incoming is {File.Entries:1,Payload:0},"empty group");
        await Aim(false);
        await Release(false);
        await Wait(Idle,"card drop");
        string saved=Path.Combine(inbox,"空文件夹");
        Check(Directory.Exists(saved) && !Directory.EnumerateFileSystemEntries(saved).Any(),"empty folder");
        Directory.Delete(saved);
        Clean();
        Console.WriteLine("PASS latest pointer during scan, same name preserves both copies and empty folder through the card");

        await Hover(both);
        await Aim();
        Scope(b,"dragReceiveGroups",false);
        await Wait(()=>Idle() && !a.View().FileDrag.Batch.Ready,"withdraw receive");
        Check(a.View().FileDrag.CanStart && b.View().FileDrag.Direct,"lost ordinary folder");
        Scope(b,"dragReceiveGroups");
        await Hover(both);
        await Aim();
        Scope(a,"dragSendGroups",false);
        await Wait(()=>Idle() && !b.View().FileDrag.Batch.Receiving,"withdraw send");
        Check(a.View().FileDrag.CanStart,"lost single");
        Scope(a,"dragSendGroups");
        await Hover([album]);
        await Aim();
        Choose();
        await Wait(()=>Idle() && !a.View().FileDrag.Batch.Ready,"new parent");
        Check(b.View().FileDrag is {Direct:false,Batch.Receive:false},"new folder inherited prior approvals");
        Scope(b,"dragDirect");
        Scope(b,"dragReceiveGroups");
        Clean();
        Console.WriteLine("PASS withdraw each batch direction at hover, changing folders clears window and batch scopes");

        string hidden=Path.Combine(album,".hidden");
        File.WriteAllText(hidden,"test");
        await Ready();
        foreach(var invalid in new string[][]{[album],[extra],[extra,extra],Enumerable.Repeat(extra,129).ToArray()}){
            Start(invalid);
            await Wait(Idle,"invalid request");
            Clean();
        }
        File.Delete(hidden);
        await Hover(both);
        await Aim();
        var stamp=File.GetLastWriteTimeUtc(text);
        File.Move(text,extra+".old");
        File.WriteAllText(text,"replace");
        File.SetLastWriteTimeUtc(text,stamp);
        await Release();
        await Wait(Idle,"changed root entry");
        Check(File.ReadAllText(text)=="replace","replacement");
        Clean();
        File.Delete(text);
        File.Move(extra+".old",text);
        Console.WriteLine("PASS hidden member, duplicate, too many roots and swapped member after hover refused");

        var large=root.CreateSubdirectory("目录");
        for(int i=0;i<256;i++)File.WriteAllText(Path.Combine(large.FullName,$"item{i:000}.bin"),"sample");
        await Ready();
        Start([large.FullName]);
        Source("dragCancel");
        await Wait(Idle,"cancel scan");
        Start([large.FullName]);
        Source("dragRelease");
        await Wait(Idle,"early release");
        await Hover([large.FullName],42);
        Check(b.View().FileDrag.Incoming is {File.Entries:257,Payload:1536,Point.X:81},"stale scan or point");
        Source("dragCancel");
        await Wait(Idle,"escape");
        Clean();
        Console.WriteLine("PASS immediate cancellation, unconfirmed release and 41 moves during a 257-entry selection");

        byte[] bytes=new byte[1048593];
        new Random(51).NextBytes(bytes);
        File.WriteAllBytes(text,bytes);
        foreach(string kind in new[]{"send","receive","disconnect"}){
            await Hover(both);
            await Aim();
            bridge.Limit=512*1024;
            await Release();
            await Wait(()=>b.View().TransferFile?.Offset>0,"block");
            if(kind=="disconnect")Interlocked.Exchange(ref bridge.Cut,1);
            else if(kind=="send")Scope(a,"dragSendGroups",false);
            else Scope(b,"dragReceiveGroups",false);
            bridge.Limit=0;
            await Wait(()=>Idle() && Both(s=>s.Shared) && (kind!="disconnect" || a.View().InputSession!=session),"reset "+kind,27000);
            if(kind=="send")Scope(a,"dragSendGroups");
            if(kind=="receive")Scope(b,"dragReceiveGroups");
            Clean();
            await Ready();
            Check(File.ReadAllBytes(text).SequenceEqual(bytes),"lost source");
        }
        Console.WriteLine("PASS withdraw either batch direction after first data or cut transfer, no partial copy or replay");

        await Hover([album]);
        await Aim();
        await Release();
        await Wait(Idle,"final folder");
        Check(File.ReadAllBytes(Path.Combine(child,"资料 01","摘要.txt")).SequenceEqual(bytes) &&
            Directory.Exists(Path.Combine(child,"资料 01","空文件夹")) && inputs==0,"final bytes");
        Peer Saved(string name)=>JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(Path.Combine(root.FullName,name,"devices.json"))).Peers.Single();
        Check(Saved("b") is {DragReceiveGroups:true,DragSendGroups:false,DragDirect:true,GroupFolder:null,ReceiveFolder:null,PasteGroups:false}
            && Saved("a") is {DragSendGroups:true,DragReceiveGroups:false,SendGroupsTrusted:false,CopyGroups:false},"registration");
        a.Run(new("deny","发送文件",a.View().Online));
        b.Run(new("deny","接收文件",b.View().Online));
        Check(!Saved("b").DragReceiveGroups && !Saved("a").DragSendGroups,"revoke grant");
        Console.WriteLine($"PASS recovered and copied {bytes.Length} bytes, bulk drag settings independent and withdrawn");
    }
}
