using Devices;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

static partial class FileCrash
{
    static string Landing(string dir,bool direct)=>direct?Path.Combine(Inbox(dir),"拖放位置","中文 #1"):Inbox(dir);
    static string Settings(string dir)=>Path.Combine(Profile(dir),"devices.json");
    static Registry SavedDrop(string dir)=>JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(Settings(dir)))!;
    static void SaveDrop(string dir,params Peer[] peers)=>
        File.WriteAllBytes(Settings(dir),JsonSerializer.SerializeToUtf8Bytes(new Registry("",peers)));

    // The parent kills only its own child, after the real drag protocol has
    // opened a partial object. Never touch the user's clipboard or desktop.
    static async Task DropWorker(string dir,int mode)
    {
        bool pointer=mode<=-8,direct=pointer || mode is -5 or -7,group=mode is -6 or -7 or -9;
        string root=LocalEntry.Canonical(Inbox(dir));
        string folder=Directory.CreateDirectory(Landing(dir,direct)).FullName;
        int port;
        using(var listener=new TcpListener(IPAddress.Loopback,0)){
            listener.Start();
            port=((IPEndPoint)listener.LocalEndpoint).Port;
        }
        using var b=new Link(Profile(dir),IPAddress.Loopback,"Receiver",port,0,receiver:new InputSink(_=>false));
        using var a=new Link(Path.Combine(dir,"source"),IPAddress.Loopback,"From",0,port,sender:true);
        var pair=new[]{a,b};
        foreach(var side in pair){
            side.Run(new("screens","""[{"Key":"screen","X":0,"Y":0,"W":1100,"H":900}]"""));
            side.Run(new("add"));
        }
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"code");
        foreach(var side in pair)side.Run(new("trustBoth","",side.View().Ticket,[1]));
        await Wait(()=>pair.All(n=>n.View().FileDrag?.Supported==true),"drag support");
        var target=a.View().Online;
        var sender=b.View().Online;
        a.Run(new("dragSend","on",target));
        if(pointer)b.Run(new("dropAtPointer","on",sender));
        else b.Run(new("dragFolder","set",sender,Encoding.UTF8.GetBytes(root)));
        if(direct)b.Run(new("dragDirect","on",sender));
        using var pulse=new Timer(_=>{
            var state=a.View();
            a.Run(new("input","pulse",state.InputSession));
            b.Run(new("macInput","pulse",b.View().InputSession));
            if(state.FileDrag?.Outgoing is {} item)a.Run(new("dragPulse",item.File.Token,state.InputSession));
        },null,0,150);
        await Wait(()=>a.View().FileDrag?.CanStart==true && b.View().FileDrag?.Direct==direct,"drag approval");

        string path=Path.Combine(dir,group?"原件":"原件.bin");
        string last=Path.Combine(dir,"last.bin");
        if(group){
            a.Run(new("dragSendGroups","on",target));
            b.Run(new("dragReceiveGroups","on",sender));
            await Wait(()=>a.View().FileDrag?.Batch?.Ready==true &&
                b.View().FileDrag?.Batch?.Receiving==true,"batch permission");
            Directory.CreateDirectory(Path.Combine(path,"空 目录"));
            File.WriteAllText(Path.Combine(path,"文档 1.txt"),"original bytes");
            File.WriteAllBytes(Path.Combine(path,"zero.bin"),[]);
            File.WriteAllBytes(last,[7,8,9]);
        }else File.WriteAllBytes(path,new byte[3*1024*1024+9]);
        string session=a.View().InputSession;
        string token=Guid.NewGuid().ToString("N");
        var point=new DragPoint("screen",230,300);
        a.Run(new("dragStart",token,session,JsonSerializer.SerializeToUtf8Bytes(new{
            point.Screen,point.X,point.Y,Path=group?null:path,Paths=group?new[]{path,last}:null})));
        await Wait(()=>b.View().FileDrag?.Incoming?.File.Token==token,"metadata");
        void Accept(bool release)=>b.Run(new("dragTarget",token,session,
            JsonSerializer.SerializeToUtf8Bytes(new{Step=1,Released=release,Path=folder,Direct=direct})));
        Accept(false);
        await Wait(()=>a.View().FileDrag?.Outgoing?.Ready==true && b.View().FileDrag?.Incoming?.Confirmed==true,"echo");
        var stop=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        b.Changed+=s=>{
            if(group){
                if(s.TransferFile is not {Phase:"save",Entries:5})return;
                // This callback holds the link lock. Expansion runs on a
                // worker but cannot commit yet. The last root file is closed
                // only after its receipt is written. Do not use a cached
                // directory listing to measure an open record on Windows.
                bool Expanded(){
                    try{
                        string wrapper=Directory.EnumerateDirectories(folder,".dualdesk-*.part").SingleOrDefault();
                        if(wrapper==null)return false;
                        using var file=new FileStream(Path.Combine(wrapper,"items","last.bin"),
                            FileMode.Open,FileAccess.Read,FileShare.None);
                        return file.Length==3 && file.ReadByte()==7 && file.ReadByte()==8 && file.ReadByte()==9;
                    }catch(IOException){return false;}
                }
                if(!SpinWait.SpinUntil(Expanded,7000)){
                    Console.WriteLine("incomplete");
                    return;
                }
            }else if(s.TransferFile is not {Phase:"receive",Offset:>0})return;
            Console.WriteLine("written");
            Console.In.ReadLine();
            stop.TrySetResult();
        };
        a.Run(new("dragRelease",token,session,JsonSerializer.SerializeToUtf8Bytes(point)));
        await Wait(()=>b.View().FileDrag?.Incoming?.Released==true,"drop");
        Accept(true);
        await stop.Task.WaitAsync(TimeSpan.FromSeconds(25));
    }

    internal static async Task Drops()
    {
        DirectoryTrial.Run();
        foreach(int mode in new[]{-5,-4,-7,-6,-8,-9}){
            var root=Directory.CreateTempSubdirectory(Parent);
            try{
                string dir=root.FullName;
                await Crash(dir,false,group:mode);
                bool pointer=mode<=-8,direct=pointer || mode is -5 or -7,group=mode is -6 or -7 or -9;
                string folder=Landing(dir,direct);
                var original=SavedDrop(dir).Peers.Single();
                Check(original.DropAtPointer==pointer && (pointer ? original.DragFolder==null : original.DragFolder!=null && original.DragDirect==direct) &&
                    original.ReceiveFolder==null && original.GroupFolder==null,"expected only drag permission");
                string partial=Directory.EnumerateFileSystemEntries(folder,".dualdesk-*.part").Single();
                string receipt=Directory.EnumerateFiles(Profile(dir),"*.pending").Single();
                string keep=Path.Combine(folder,".dualdesk-"+Guid.NewGuid().ToString("N")+".part");
                File.WriteAllText(keep,"unrelated");
                string final=Path.Combine(folder,group?"收到的文件（2 项）":"原件.bin");
                Check(original.DragReceiveGroups==group && Path.GetFileName(receipt).StartsWith("drop-"),"grant scope");
                SaveDrop(dir,original);
                using var restart=new Link(Profile(dir),IPAddress.Loopback,"Receiver",0,0,initialSuspension:["lock","display"]);
                restart.Run(new("resume","display"));
                await Task.Delay(150);
                Check(File.Exists(receipt) && Path.Exists(partial),"locked cleanup");
                restart.Run(new("resume","lock"));
                await Wait(()=>!Path.Exists(partial) && !File.Exists(receipt),"interrupted drag not reclaimed",4000);
                Check(!Path.Exists(final) && File.ReadAllText(keep)=="unrelated" &&
                    Directory.EnumerateFileSystemEntries(folder).Single()==keep &&
                    (group ? File.ReadAllText(Path.Combine(dir,"原件","文档 1.txt"))=="original bytes" :
                        new FileInfo(Path.Combine(dir,"原件.bin")).Length==3*1024*1024+9) &&
                    restart.View().TransferFile==null && restart.View().RetryFile==null,"unrelated file, replay or final");
                Console.WriteLine($"PASS interrupted drag reclaimed only after unlock, same name pattern untouched direct={direct} batch={group} pointer={pointer}");
            }finally{await Cleanup(root);}
        }
    }
}
