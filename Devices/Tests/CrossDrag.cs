using Devices;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Collections.Concurrent;

static class CrossDrag
{
    static void Check(bool ok,string name){if(!ok)throw new InvalidDataException(name);}
    static async Task Wait(Func<bool> test,string stage,int milliseconds=14500){
        var clock=Stopwatch.StartNew();
        while(!test()){
            if(clock.ElapsedMilliseconds>milliseconds)throw new TimeoutException(stage);
            await Task.Delay(15);
        }
    }
    static async Task Restart(bool pointer=false){
        var root=Directory.CreateTempSubdirectory("DualDeskDragRestart-");
        try{
            var socket=new TcpListener(IPAddress.Loopback,0);
            socket.Start();
            int port=((IPEndPoint)socket.LocalEndpoint).Port;
            socket.Stop();
            string inbox=root.CreateSubdirectory("inbox").FullName;
            string path=Path.Combine(root.FullName,"source.bin");
            File.WriteAllText(path,"restart");
            string lastSession="",lastToken="";
            for(int round=0;round<3;round++){
                using var b=new Link(Path.Combine(root.FullName,"b"),IPAddress.Loopback,"B",port,0,receiver:new InputSink(_=>false));
                using var a=new Link(Path.Combine(root.FullName,"a"),IPAddress.Loopback,"A",0,port,sender:true);
                Link[] pair=[a,b];
                bool Both(Func<Snapshot,bool> test)=>pair.All(n=>test(n.View()));
                using var pulse=new Timer(_=>{
                    a.Run(new("input","pulse",a.View().InputSession));
                    b.Run(new("macInput","pulse",b.View().InputSession));
                },null,0,150);
                foreach(var node in pair){
                    node.Run(new("screens","""[{"Key":"Monitor","X":0,"Y":0,"W":1600,"H":900}]"""));
                    if(round==0)node.Run(new("add"));
                }
                if(round==0){
                    a.Run(new("pair","127.0.0.1"));
                    await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"restart pairing");
                    foreach(var node in pair)node.Run(new("trustBoth","",node.View().Ticket,[1]));
                }
                await Wait(()=>Both(s=>s.FileDrag?.Batch?.Supported==true),"restart negotiation",25000);
                Check(Both(s=>s.InputSession!=lastSession && s.FileDrag is {Incoming:null,Outgoing:null} &&
                    s.TransferFile==null && s.RetryFile==null),"stale state after start");
                if(round==0){
                    a.Run(new("dragSend","on",a.View().Online));
                    if(pointer)b.Run(new("dropAtPointer","on",b.View().Online));
                    else b.Run(new("dragFolder","set",b.View().Online,Encoding.UTF8.GetBytes(inbox)));
                    b.Run(new("dragDirect","on",b.View().Online));
                    a.Run(new("dragSendGroups","on",a.View().Online));
                    b.Run(new("dragReceiveGroups","on",b.View().Online));
                    await Wait(()=>a.View().FileDrag is {CanStart:true,Batch.Ready:true} &&
                        b.View().FileDrag is {Direct:true,Batch.Receiving:true},"enabled before restart");
                    lastSession=a.View().InputSession;
                    lastToken=Guid.NewGuid().ToString("N");
                    var payload=JsonSerializer.SerializeToUtf8Bytes(new{Screen="Monitor",X=44,Y=22,Path=path});
                    a.Run(new("dragStart",lastToken,lastSession,payload));
                    await Wait(()=>b.View().FileDrag.Incoming?.File.Token==lastToken,"before interruption");
                    Check(pair.All(node=>!File.ReadAllText(Path.Combine(root.FullName,node==a?"a":"b","devices.json")).Contains(lastToken)),
                        "gesture in persistent profile");
                }else if(round==1){
                    await Wait(()=>a.View().FileDrag is {CanStart:true,Send:true,Routes.Length:1,Batch.Ready:true} &&
                        b.View().FileDrag is {CanStart:false,RemoteSend:true,Direct:true,Batch.Receiving:true} drag &&
                        drag.AtPointer==pointer && (drag.Folder=="")==pointer && a.View().FileDrag.RemotePointer==pointer,"restore two independent scopes");
                    a.Run(new("dragRelease",lastToken,lastSession,
                        JsonSerializer.SerializeToUtf8Bytes(new{Screen="Monitor",X=44,Y=22})));
                    await Task.Delay(150);
                    Check(!Directory.EnumerateFileSystemEntries(inbox).Any(),"replayed file");
                    a.Run(new("dragSend","off",a.View().Online));
                    b.Run(new(pointer?"dropAtPointer":"dragFolder","off",b.View().Online));
                    await Wait(()=>Both(s=>s.FileDrag is {Send:false,Folder:"",RemoteSend:false,RemoteReceive:false}),"withdraw");
                    lastSession=a.View().InputSession;
                }else{
                    Check(Both(s=>s.FileDrag is {CanStart:false,Send:false,Folder:"",Routes:null,Direct:false,Batch.Send:false,Batch.Receive:false}),"withdrawals after restart");
                    Console.WriteLine("PASS two paired profile restarts, single and batch approvals retained then withdrawn, no gesture or transfer replay");
                }
            }
        }finally{root.Delete(true);}
    }
    internal static async Task Run(bool smoke=false){
        if(!smoke){await Restart();await Restart(true);}
        foreach(var (first,second) in new[]{(true,false),(false,false),(true,true)}){
            var root=Directory.CreateTempSubdirectory("DualDeskDrag-");
            try{await Pair(root,first,second,smoke || first==second);}
            finally{root.Delete(true);}
            if(smoke)break;
        }
    }
    static async Task Pair(DirectoryInfo root,bool first,bool second,bool smoke){
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var strokes=new ConcurrentQueue<Stroke>();
        Link Client(string id,bool mac,int listen,int target){
            var link=new Link(Path.Combine(root.FullName,id),IPAddress.Loopback,"Twin",listen,target,sender:mac,
                receiver:mac ? null : new InputSink(e=>{strokes.Enqueue(e);return true;}));
            link.ReverseReceived+=batch=>{foreach(var e in batch.Events)strokes.Enqueue(e);};
            return link;
        }
        using var b=Client("b",second,port,0);
        using var relay=new SlowClipboard.Relay(port);
        using var a=Client("a",first,0,relay.Port);
        var pair=new[]{a,b};
        bool Both(Func<Snapshot,bool> test)=>pair.All(n=>test(n.View()));
        using var pulse=new Timer(_=>{
            a.Run(new(first?"input":"macInput","pulse",a.View().InputSession));
            b.Run(new(second?"input":"macInput","pulse",b.View().InputSession));
        },null,0,160);
        foreach(var node in pair){
            node.Run(new("screens","""[{"Key":"Panel","X":-20,"Y":0,"W":1280,"H":720}]"""));
            node.Run(new("add"));
        }
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
        foreach(var node in pair)node.Run(new("trustBoth","",node.View().Ticket,[1]));
        await Wait(()=>Both(s=>s.Shared && s.CanFiles && s.FileClipboard!=null),"ready");
        string dest=root.CreateSubdirectory("target").FullName;
        string src=Path.Combine(root.FullName,"报告 01.txt");
        File.WriteAllText(src,"test copy");
        string token="",session="";
        string child=Directory.CreateDirectory(Path.Combine(dest,"资料 01")).FullName;
        string other=root.CreateSubdirectory("other").FullName;
        byte[] Point(string path="",int x=12,string screen="Panel")=>
            JsonSerializer.SerializeToUtf8Bytes(new {Screen=screen,X=x,Y=100,Path=path});
        byte[] At(DragView view,string path,bool? direct=null)=>JsonSerializer.SerializeToUtf8Bytes(new {
            view.Step,view.Released,Path=path,Direct=direct ?? (path!=dest && path!=other)});
        void Direct(bool on)=>b.Run(new("dragDirect",on?"on":"off",b.View().Online));
        void Source(string action,byte[] data=null)=>a.Run(new(action,token,session,data));
        DragView Pending()=>b.View().FileDrag?.Incoming ?? throw new Exception("no target");
        void Target(string path,bool? direct=null)=>b.Run(new("dragTarget",token,session,At(Pending(),path,direct)));
        bool Clean()=>Both(s=>s.FileDrag is {Incoming:null,Outgoing:null} && s.TransferFile==null);
        async Task Start(){
            await Wait(()=>Clean() && a.View().FileDrag.CanStart,"drag allowed");
            token=Guid.NewGuid().ToString("N");
            session=a.View().InputSession;
            Source("dragStart",Point(src));
            await Wait(()=>b.View().FileDrag?.Incoming?.File.Token==token,"metadata");
        }
        async Task Accept(string path){
            Target(path);
            await Wait(()=>a.View().FileDrag?.Outgoing?.Ready==true &&
                b.View().FileDrag?.Incoming?.Confirmed==true,"round-trip target approval");
        }
        async Task Release(int x=12){
            Source("dragRelease",Point(x:x));
            await Wait(()=>b.View().FileDrag?.Incoming?.Released==true,"release reached receiver");
        }
        void NoBytes(){
            Check(Both(s=>s.TransferFile==null) && !Directory.EnumerateFiles(dest,"*",SearchOption.AllDirectories).Any() &&
                !Directory.EnumerateFiles(other).Any(),"unexpected early delivery");
        }
        await Wait(()=>Both(s=>s.FileDrag?.Supported==true),"drag negotiation");
        Check(Both(s=>s.FileDrag is {Send:false,Folder:"",CanStart:false}),"defaults");
        session=a.View().InputSession;
        token=Guid.NewGuid().ToString("N");
        Source("dragStart",Point(src));
        Check(Clean(),"unauthorized drag");
        if(first && !second){
            b.Run(new("dragSend","on",b.View().Online));
            a.Run(new("dropAtPointer","on",a.View().Online));
            await Wait(()=>Both(s=>s.FileDrag.ReturnEnabled),"shared mouse return negotiation");
            void Input(string command)=>a.Run(new("input",command,session));
            string id=Guid.NewGuid().ToString("N");
            byte[] file=JsonSerializer.SerializeToUtf8Bytes(new {Screen="Panel",X=1250,Y=140,Path=src,Returning=true});
            void Back(string action,byte[] data)=>b.Run(new(action,id,session,data));
            Input("enterAt,1200,8000");
            await Wait(()=>Both(s=>s.Across),"Mac pointer on Windows");
            Back("dragStart",file);
            Check(Clean() && !b.View().FileDrag.CanStart,"no remote button");
            Input("button,1,1");
            await Wait(()=>strokes.Contains(new Stroke("button",1,1)),"remote hold");
            Back("dragStart",file);
            await Wait(()=>a.View().FileDrag.Incoming?.Returning==true,"returning metadata");
            Back("dragRelease",Point());
            Check(!b.View().FileDrag.Outgoing.Released,"OLE release alone");
            Input("carry:"+id+",710,320");
            await Wait(()=>a.View().FileDrag.Incoming?.Point.X==710,"held return position");
            Input("drop:"+id+",415,220");
            await Wait(()=>Both(s=>!s.Across) && a.View().FileDrag.Incoming?.Point.X==415 &&
                strokes.Contains(new Stroke("button",1,0)),"Mac release at final point");
            var end=a.View().FileDrag.Incoming;
            Check(!end.Released && end.Point.Y==220,"no OLE proof yet");
            Back("dragRelease",Point());
            a.Run(new("dragTarget",id,session,At(end,child)));
            await Wait(()=>a.View().FileDrag.Incoming?.Released==true,"paired release proof");
            a.Run(new("dragTarget",id,session,At(a.View().FileDrag.Incoming,child)));
            string copied=Path.Combine(child,Path.GetFileName(src));
            await Wait(()=>Clean() && File.Exists(copied),"returned transfer");
            Check(File.ReadAllText(copied)=="test copy" && strokes.Count==3 &&
                strokes.Count(s=>s.Kind=="move")==1,"real input confined to Windows before return");
            File.Delete(copied);
            strokes.Clear();
            id=Guid.NewGuid().ToString("N");
            Input("enterAt,1200,8000");
            Input("button,1,1");
            await Wait(()=>b.View().FileDrag.CanStart && b.View().Across,"new Windows drag");
            Back("dragStart",file);
            await Wait(()=>a.View().FileDrag.Incoming?.Returning==true,"second return");
            Input("carry:"+id+",810,321");
            await Wait(()=>a.View().FileDrag.Incoming?.Point.X==810,"new position");
            b.Run(new("dragSend","off",b.View().Online));
            await Wait(Clean,"return revoked");
            Back("dragRelease",Point());
            Input("button,1,0");
            Input("leave,0,0");
            await Wait(()=>Both(s=>!s.Across) && strokes.Contains(new Stroke("button",1,0)),"revoked return released");
            NoBytes();
            strokes.Clear();
            a.Run(new("dropAtPointer","off",a.View().Online));
            await Wait(()=>Both(s=>!s.FileDrag.ReturnEnabled),"return withdrawn");
            Console.WriteLine("PASS Mac-controlled Windows return needs a held button, matched gesture, exact point and native release");
        }
        a.Run(new("dragSend","on",a.View().Online));
        await Wait(()=>b.View().FileDrag?.RemoteSend==true,"one side enabled");
        Check(!a.View().FileDrag.CanStart,"one-sided transfer");
        Direct(true);
        Check(!b.View().FileDrag.Direct,"enabled without a folder");
        b.Run(new("dragFolder","set",b.View().Online,Encoding.UTF8.GetBytes(dest)));
        await Wait(()=>a.View().FileDrag?.CanStart==true,"two sides enabled");
        Check(!b.View().FileDrag.CanStart && Both(s=>s.FileClipboard is {Copy:false,Paste:false} &&
            s.Peers.Single().SendFilesTrusted==false && s.Peers.Single().SendGroupsTrusted==false),"wrong grants");
        var dragFolder=b.View().FileDrag.Folder;
        b.Run(new("setSingleFolder",b.View().AutoReceive.Token,b.View().Online,Encoding.UTF8.GetBytes(other)));
        Check(b.View().AutoReceive.Single==LocalEntry.Canonical(other),"direct folder not set");
        b.Run(new("clearSingleFolder",b.View().AutoReceive.Token,b.View().Online));
        Check(b.View().AutoReceive.Single==null && b.View().FileDrag.Folder==dragFolder &&
            b.View().InputSession==session && a.View().FileDrag.CanStart,"auto receive changed drag or input");
        Console.WriteLine("PASS direct folder changes preserve drag destination and shared input");
        Source("dragStart",Point(src,x:50000));
        Check(Clean(),"outside physical screen");
        Source("dragStart",Point(src,screen:"missing"));
        Check(Clean(),"unknown screen");
        Console.WriteLine("PASS opt-in at both ends, one direction only, no direct transfer or clipboard scope expansion");

        await Start();
        Target(child,false);
        Check(!Pending().Ready,"child accepted with card-only scope");
        Target(child);
        Check(!Pending().Ready,"unapproved direct hover");
        Target(dest,true);
        Check(!Pending().Ready,"unapproved window with same folder");
        await Accept(dest);
        Direct(true);
        Direct(false);
        Check(Pending().Ready,"unrelated card canceled");
        await Release();
        Target(dest,true);
        await Wait(Clean,"mode changed");
        NoBytes();
        Direct(true);
        Check(b.View().FileDrag.Direct && !a.View().FileDrag.Direct,"direct at receiving device only");
        await Start();
        Target(child,false);
        Check(!Pending().Ready,"child misrepresented as card");
        await Accept(child);
        Direct(false);
        await Wait(Clean,"disable direct");
        NoBytes();
        Direct(true);
        await Start();
        Target(dest,true);
        await Wait(()=>Pending().Confirmed,"same-folder window");
        await Release();
        Target(dest,false);
        await Wait(Clean,"changed to card");
        NoBytes();
        await Start();
        await Accept(child);
        b.Run(new("dragFolder","set",b.View().Online,Encoding.UTF8.GetBytes(dest)));
        await Wait(()=>Clean() && !b.View().FileDrag.Direct,"scope changed");
        Direct(true);
        await Start();
        Target(dest+"2",true);
        Check(!Pending().Ready,"unrelated prefix");
        Console.WriteLine("PASS card exact folder, window approval opt-in, mode pinned through release, independent withdrawal");
        Source("dragCancel");
        await Wait(Clean,"card only");
        // A fixed-folder permission cannot authorize a pointer drop.
        Check(!b.View().FileDrag.AtPointer && !a.View().FileDrag.RemotePointer,"legacy scope expanded");
        b.Run(new("dropAtPointer","on",b.View().Online));
        await Wait(()=>a.View().FileDrag.RemotePointer && b.View().FileDrag is {AtPointer:true,Folder:""},"pointer grant");
        await Start();
        Target(dest,false);
        Check(!Pending().Ready,"fixed fallback in pointer mode");
        Target(child,true);
        await Wait(()=>Pending().Confirmed,"initial hover");
        Source("dragRelease",Point(x:470));
        await Wait(()=>Pending().Point.X==470,"last point did not reach receiver");
        Source("dragMove",Point(x:355));
        Check(Pending().Point.X==470 && !Pending().Ready && !Pending().Released,"prior approval carried over");
        NoBytes();
        Target(other,true);
        await Wait(()=>Pending().Released,"fast release");
        NoBytes();
        Target(other,true);
        var placed=Path.Combine(other,Path.GetFileName(src));
        await Wait(()=>File.Exists(placed) && Clean(),"pointer outside previous folder");
        Check(File.ReadAllText(placed)=="test copy" && File.Exists(src) &&
            !Directory.EnumerateFileSystemEntries(child).Any(),"wrong destination");
        File.Delete(placed);
        await Start();
        Source("dragRelease",Point());
        Target("",true);
        await Wait(Clean,"invalid hit should expire",3500);
        NoBytes();
        await Start();
        Target(other,true);
        await Wait(()=>Pending().Confirmed,"hover again");
        await Release();
        Target(child,true);
        await Wait(Clean,"changed target after release");
        NoBytes();
        await Start();
        Target(child,true);
        await Wait(()=>Pending().Confirmed,"revoke hover");
        b.Run(new("dropAtPointer","off",b.View().Online));
        await Wait(()=>Clean() && !a.View().FileDrag.CanStart,"revoke pointer");
        NoBytes();
        Check(b.View().AutoReceive.Single==null && b.View().FileDrag.Folder=="","pointer remembered folder");
        b.Run(new("dragFolder","set",b.View().Online,Encoding.UTF8.GetBytes(dest)));
        Direct(true);
        await Wait(()=>a.View().FileDrag.CanStart && !a.View().FileDrag.RemotePointer,"legacy receiving");
        Console.WriteLine("PASS pointer release locks last pixel, independent folders, no card, timeout, changed target, revoke");
        if(smoke){
            await Start();
            await Accept(child);
            NoBytes();
            await Release();
            Target(child);
            string saved=Path.Combine(child,Path.GetFileName(src));
            await Wait(()=>File.Exists(saved) && Clean(),"smoke transfer");
            Check(File.ReadAllText(saved)=="test copy" && File.ReadAllText(src)=="test copy" &&
                strokes.IsEmpty && Both(s=>s.Shared && s.SamePlatform==(first==second)),"smoke bytes");
            Console.WriteLine($"PASS drop by {(first==second ? first?"Mac pair":"Windows pair":"mixed roles")}, no input");
            return;
        }
        await Start();
        NoBytes();
        Check(Pending().File is {Name:"报告 01.txt",Length:9,Entries:0} && !Pending().Ready,"metadata");
        Check(Pending().Detail=="报告 01.txt · 9 字节","file summary");
        Target(other,true);
        Check(!Pending().Ready,"outside allowed folder");
        await Accept(child);
        NoBytes();
        var old=Pending();
        Source("dragMove",Point(x:130));
        await Wait(()=>Pending().Point.X==130,"pointer advanced");
        b.Run(new("dragTarget",token,session,At(old,child)));
        Check(!Pending().Ready && !Pending().Confirmed && !a.View().FileDrag.Outgoing.Ready,"stale target");
        Source("dragRelease",Point(x:130));
        await Wait(Clean,"unconfirmed cancellation");
        NoBytes();
        Console.WriteLine("PASS hover metadata only, stale hover denied after motion, no release outside approved target");

        await Start();
        await Accept(child);
        await Release();
        Target(dest);
        await Wait(Clean,"different location");
        NoBytes();
        await Start();
        await Accept(child);
        await Release();
        Directory.Move(child,child+"x");
        Directory.CreateDirectory(child);
        Target(child);
        await Wait(Clean,"swapped folder");
        NoBytes();
        Console.WriteLine("PASS release rechecks both location and directory identity, even at the same path");

        await Start();
        await Accept(child);
        await Release();
        File.Move(src,src+".old");
        File.Copy(src+".old",src);
        Target(child);
        await Wait(Clean,"replaced source");
        NoBytes();
        Console.WriteLine("PASS replaced source retained and no data delivered");
        await Start();
        await Accept(child);
        var prior=token;
        Source("dragCancel");
        await Wait(Clean,"escape");
        await Start();
        a.Run(new("dragCancel",prior,session));
        Check(a.View().FileDrag.Outgoing.File.Token==token,"late cancel");
        b.Run(new("dragCancel",token,session));
        await Wait(Clean,"receiver cancellation");
        NoBytes();
        await Start();
        await Accept(child);
        await Wait(Clean,"lost source pulse",4300);
        NoBytes();
        Console.WriteLine("PASS cancel at either end, stale cancellation ignored, lost drag pulse times out");

        await Start();
        await Accept(child);
        b.Run(new("dragSend","on",b.View().Online));
        a.Run(new("dragFolder","set",a.View().Online,Encoding.UTF8.GetBytes(other)));
        await Wait(()=>a.View().FileDrag?.RemoteSend==true && b.View().FileDrag?.RemoteReceive==true,"reverse scopes");
        Check(a.View().FileDrag.Outgoing?.Ready==true && Pending().Ready,"independent permissions");
        b.Run(new("dragFolder","off",b.View().Online));
        await Wait(()=>Clean() && !a.View().FileDrag.CanStart,"withdraw receiver");
        Check(b.View().FileDrag.CanStart,"reverse preserved");
        NoBytes();
        b.Run(new("dragFolder","set",b.View().Online,Encoding.UTF8.GetBytes(dest)));
        Check(!b.View().FileDrag.Direct,"restored a withdrawn approval");
        Direct(true);
        await Start();
        await Accept(child);
        a.Run(new("deny","发送文件",a.View().Online));
        await Wait(()=>Clean() && !b.View().FileDrag.RemoteSend,"revoke sender");
        Check(!a.View().FileDrag.Send,"send setting after revoke");
        NoBytes();
        a.Run(new("dragSend","on",a.View().Online));
        Console.WriteLine("PASS independent send and receive scopes, revoke at either end before drop");

        string bad=Path.Combine(root.FullName,"oversize.txt");
        using(var outputFile=File.Create(bad))outputFile.SetLength(64L*1024*1024+1);
        foreach(var path in new[]{bad,other,src+".missing"}){
            token=Guid.NewGuid().ToString("N");
            session=a.View().InputSession;
            Source("dragStart",Point(path));
            Check(Clean(),"invalid source");
        }
        if(!OperatingSystem.IsWindows()){
            string alias=Path.Combine(dest,"alias");
            Directory.CreateSymbolicLink(alias,other);
            string symlink=Path.Combine(root.FullName,"softlink");
            File.CreateSymbolicLink(symlink,src);
            Source("dragStart",Point(symlink));
            Check(Clean(),"linked source");
            await Start();
            Target(alias);
            Check(!Pending().Ready,"linked destination");
            Source("dragCancel");
            await Wait(Clean,"cancel alias");
            Directory.Delete(alias);
        }
        Console.WriteLine("PASS missing, oversized and non-file sources refused, link checks on Mac");

        await Start();
        await Accept(child);
        a.Run(new("input","enter,4,4",session));
        await Wait(()=>Clean() && Both(s=>s.Shared && s.InputSession!=session),"conflicting input");
        NoBytes();
        await Start();
        await Accept(child);
        var late=At(Pending(),child);
        Interlocked.Exchange(ref relay.Cut,1);
        await Wait(()=>Clean() && Both(s=>s.Shared && s.InputSession!=session) && a.View().FileDrag.CanStart,"reconnect",24000);
        Source("dragRelease",Point());
        b.Run(new("dragTarget",token,session,late));
        await Task.Delay(180);
        NoBytes();
        Console.WriteLine("PASS conflicting input and cut during hover, stale release and target ignored on reconnect");

        // One side initiating its own file drag must not accept the other one.
        relay.Stall=true;
        token=Guid.NewGuid().ToString("N");
        session=a.View().InputSession;
        Source("dragStart",Point(src));
        b.Run(new("dragStart",Guid.NewGuid().ToString("N"),session,Point(src)));
        Check(Both(s=>s.FileDrag?.Outgoing!=null),"simultaneous sources");
        relay.Stall=false;
        await Wait(Clean,"collision");
        NoBytes();
        await Start();
        await Accept(child);
        b.Run(new("suspend","lock"));
        await Wait(()=>!b.View().Shared && a.View().FileDrag?.Outgoing==null,"suspend receiver");
        b.Run(new("resume","lock"));
        await Wait(()=>Clean() && Both(s=>s.Shared && s.InputSession!=session) && a.View().FileDrag.CanStart,"resume receiver",24000);
        NoBytes();
        Console.WriteLine("PASS simultaneous drags and simulated session lock cancel both gestures");

        byte[] data=new byte[1024*1024+37];
        new Random(48).NextBytes(data);
        File.WriteAllBytes(src,data);
        async Task Interrupt(bool cut,bool option=false){
            await Start();
            await Accept(child);
            await Release();
            relay.Limit=512*1024;
            Target(child);
            await Wait(()=>b.View().TransferFile?.Offset>0,"moving bytes");
            if(cut)Interlocked.Exchange(ref relay.Cut,1);
            else if(option)Direct(false);
            else b.Run(new("dragFolder","off",b.View().Online));
            relay.Limit=0;
            await Wait(()=>Clean() && Both(s=>s.Shared && (!cut || s.InputSession!=session)),"abort midstream",24000);
            Check(Both(s=>s.RetryFile==null),"drag offered as a retry");
            NoBytes();
            if(!cut){
                if(!option)b.Run(new("dragFolder","set",b.View().Online,Encoding.UTF8.GetBytes(dest)));
                Check(!b.View().FileDrag.Direct,"window remains enabled after revoke");
                Direct(true);
            }
        }
        await Interrupt(false,true);
        await Interrupt(false);
        await Interrupt(true);
        Console.WriteLine("PASS revoke and disconnect after first block, no partial, no retry or replay");

        string conflict=Path.Combine(child,Path.GetFileName(src));
        string output=Path.Combine(child,"报告 01 (1).txt");
        File.WriteAllText(conflict,"preserve");
        await Start();
        await Accept(child);
        await Release();
        var confirmed=At(Pending(),child);
        Target(child);
        await Wait(()=>File.Exists(output) && Clean(),"commit");
        b.Run(new("dragTarget",token,session,confirmed));
        Source("dragRelease",Point());
        await Task.Delay(300);
        Check(File.ReadAllText(conflict)=="preserve" && File.ReadAllBytes(output).SequenceEqual(data) &&
            File.ReadAllBytes(src).SequenceEqual(data) && Directory.EnumerateFileSystemEntries(child).Count()==2 &&
            Both(s=>s.Shared && s.InputSession==session && !s.Across && !s.OnMac && s.RetryFile==null) &&
            strokes.IsEmpty,"wrong files, input or replay");
        string back=Path.Combine(other,Path.GetFileName(output));
        string reverse=Guid.NewGuid().ToString("N");
        await Wait(()=>b.View().FileDrag.CanStart,"return trip");
        b.Run(new("dragStart",reverse,session,Point(output)));
        await Wait(()=>a.View().FileDrag?.Incoming?.File.Token==reverse,"return hover");
        a.Run(new("dragTarget",reverse,session,At(a.View().FileDrag.Incoming,other)));
        await Wait(()=>b.View().FileDrag?.Outgoing?.Ready==true,"return approved");
        b.Run(new("dragRelease",reverse,session,Point()));
        await Wait(()=>a.View().FileDrag?.Incoming?.Released==true,"return drop");
        a.Run(new("dragTarget",reverse,session,At(a.View().FileDrag.Incoming,other)));
        await Wait(()=>File.Exists(back) && Clean(),"return commit");
        Check(File.ReadAllBytes(back).SequenceEqual(data) && File.ReadAllBytes(output).SequenceEqual(data) &&
            strokes.IsEmpty && Both(s=>s.Shared && s.InputSession==session),"return copy");
        Console.WriteLine($"PASS reverse direction, {data.Length} bytes identical, no input injection");
        var reg=JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(Path.Combine(root.FullName,"b","devices.json"))).Peers.Single();
        Check(reg.ReceiveFolder==null && reg.GroupFolder==null && reg.DragFolder!=null && reg.DragDirect,"drag changed receiver settings");
        b.Run(new("deny","接收文件",b.View().Online));
        await Wait(()=>b.View().FileDrag is {Folder:"",Direct:false,Send:true},"withdraw window through file denial");
        b.Run(new("allow","接收文件",b.View().Online));
        Check(b.View().FileDrag is {Folder:"",Direct:false},"grant restored old scope");
        Console.WriteLine($"PASS confirmed release once, SHA-checked {data.Length} bytes, source and existing destination intact, no mouse injection");
    }
}
