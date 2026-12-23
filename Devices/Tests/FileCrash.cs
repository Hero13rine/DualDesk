using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Devices;

static partial class FileCrash
{
    const string Parent="DualDeskInterrupted-";
    static async Task Wait(Func<bool> check,string name,int timeout=19000){
        var timer=Stopwatch.StartNew();
        while(!check()){
            if(timer.Elapsed.TotalMilliseconds>timeout)throw new TimeoutException(name);
            await Task.Delay(12);
        }
    }
    static void Check(bool ok,string label){if(!ok)throw new InvalidDataException(label);}
    static string TempRoot(string root)=>Path.Combine(root,"private");
    static string Inbox(string root)=>Path.Combine(root,"inbox");
    static string Profile(string root)=>Path.Combine(root,"profile");
    internal static async Task Child(int port)
    {
        if(!Console.IsInputRedirected || !Console.IsOutputRedirected)throw new ArgumentException();
        var isolated=new DirectoryInfo(Path.GetTempPath());
        if(isolated.Name!="private" || isolated.Parent is not {} parent ||
           !parent.Name.StartsWith(Parent,StringComparison.Ordinal))throw new ArgumentException();
        string root=parent.FullName;
        if(port is >=-9 and <=-4){await DropWorker(root,port);return;}
        if(port is -2 or -3){
            Directory.CreateDirectory(Profile(root));
            using var save=Expand(root,port==-3);
            Console.WriteLine("written");
            await Console.In.ReadLineAsync();
            return;
        }
        if(port==-1){
            var staged=new Link.PendingFile(Directory.CreateDirectory(Profile(root)).FullName,Inbox(root),8192);
            staged.Append(new byte[4096]);
            staged.Stream.Flush(true);
            Console.WriteLine("written");
            await Console.In.ReadLineAsync();
            GC.KeepAlive(staged);
            return;
        }
        if(port==0){
            using var scratch=Link.FileGroup.Scratch();
            scratch.Write(new byte[512*1024+5]);
            scratch.Flush(true);
            Console.WriteLine("written");
            await Console.In.ReadLineAsync();
            return;
        }
        using var link=new Link(Profile(root),IPAddress.Loopback,"Receiver",port,0,receiver:new InputSink(_=>true));
        link.Run(new("add"));
        Console.WriteLine("ready");
        await Wait(()=>link.View().Code!="","pair");
        Console.WriteLine(link.View().Code);
        if(await Console.In.ReadLineAsync()!="confirm")return;
        link.Run(new("yes","",link.View().Ticket));
        await Wait(()=>link.View().TransferFile?.Phase=="wait","offer");
        var state=link.View();
        string path=Path.Combine(Inbox(root),"complete.bin");
        link.Run(new("acceptFile",state.TransferFile.Token,state.Online,Encoding.UTF8.GetBytes(path)));
        await Wait(()=>link.View().TransferFile is {Phase:"receive",Offset:>0},"first block");
        Console.WriteLine("written");
        await Console.In.ReadLineAsync();
    }

    static Process Start(string root,int port)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){
            UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true};
        if(Path.GetFileNameWithoutExtension(start.FileName)=="dotnet")start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        start.ArgumentList.Add("--file-worker");
        start.ArgumentList.Add(port.ToString());
        foreach(var name in new[]{"TMPDIR","TMP","TEMP"})start.Environment[name]=TempRoot(root);
        return Process.Start(start)!;
    }

    static async Task Crash(string root,bool scratch,bool storage=false,int group=0)
    {
        Directory.CreateDirectory(TempRoot(root));
        Directory.CreateDirectory(Inbox(root));
        var listener=new TcpListener(IPAddress.Loopback,0);
        listener.Start();
        int port=((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var child=Start(root,group!=0?group:storage?-1:scratch?0:port);
        scratch|=storage || group!=0;
        using var relay=scratch?null:new SlowClipboard.Relay(port);
        using var src=scratch?null:new Link(Path.Combine(root,"sender"),IPAddress.Loopback,"Source",0,relay.Port,sender:true);
        async Task<string> Read()=>await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(25));
        try{
            if(!scratch){
                Check(await Read()=="ready","ready");
                src.Run(new("add"));
                src.Run(new("pair","127.0.0.1"));
                string code=await Read();
                await Wait(()=>src.View().Code!="","source code");
                Check(code==src.View().Code,"pair mismatch");
                await child.StandardInput.WriteLineAsync("confirm");
                src.Run(new("yes","",src.View().Ticket));
                await Wait(()=>src.View().CanFiles,"connected");
                string source=Path.Combine(root,"source.bin");
                File.WriteAllBytes(source,new byte[3*1024*1024+7]);
                relay.Limit=256*1024;
                src.Run(new("offerFile",source,src.View().Online));
            }
            Check(await Read()=="written","bytes received");
            child.Kill();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }finally{
            if(!child.HasExited){
                child.Kill();
                await child.WaitForExitAsync();
            }
        }
    }

    internal static void Storage()
    {
        if(!LocalEntry.Supported)return;
        var temp=Directory.CreateTempSubdirectory(Parent);
        try{
            var profile=temp.CreateSubdirectory("profile").FullName;
            var folder=temp.CreateSubdirectory("inbox").FullName;
            var dest=Path.Combine(folder,"delivered.bin");
            void Clean()=>Check(!Directory.EnumerateFiles(folder,"*.part").Any() &&
                !Directory.EnumerateFiles(profile,"*.pending").Any(),"unexpected residue");
            foreach(int size in new[]{0,1,7,31,32,33,4095,65553}){
                var file=new Link.PendingFile(profile,folder,size);
                var buffer=new byte[size];
                new Random(size).NextBytes(buffer);
                try{
                    for(int i=0;i<size;i+=13)file.Append(buffer.AsSpan(i,Math.Min(13,size-i)));
                    Link.TransferRecords.Recover(profile,[folder],()=>true);
                    Check(Directory.EnumerateFiles(folder,"*.part").Count()==1 &&
                        Directory.EnumerateFiles(profile,"*.pending").Count()==1,"active object reclaimed");
                    file.Commit(dest);
                }finally{Check(file.Finish(),"closing");}
                Check(File.ReadAllBytes(dest).SequenceEqual(buffer),"commit lost content");
                File.Delete(dest);
                Clean();
            }
            Console.WriteLine("PASS protected active file, empty, short, exact and split header, full bytes, receipt removal");
            File.WriteAllText(dest,"keep");
            foreach(int size in new[]{0,12,32,4096}){
                var item=new Link.PendingFile(profile,folder,size);
                try{
                    item.Append(new byte[size]);
                    item.Commit(dest);
                    throw new Exception("replaced destination");
                }catch(IOException){}
                finally{Check(item.Finish(),"cleanup after collision");}
                Check(File.ReadAllText(dest)=="keep","name collision");
                Clean();
            }
            var cancel=new Link.PendingFile(profile,folder,33333);
            cancel.Append([1,2,3]);
            Check(cancel.Finish(),"cancel");
            Clean();
            Console.WriteLine("PASS failed final move preserves destination, cancel cleans up data and receipt");

            var big=new Link.PendingFile(profile,folder,64*1024*1024);
            var path=Path.Combine(folder,"64MiB.bin");
            byte[] chunk=new byte[65536];
            var clock=Stopwatch.StartNew();
            var random=new Random(45);
            using var hash=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            try{
                for(int i=0;i<1024;i++){
                    random.NextBytes(chunk);
                    hash.AppendData(chunk);
                    big.Append(chunk);
                }
                big.Commit(path);
            }finally{Check(big.Finish(),"large delivery");}
            using(var file=File.OpenRead(path))
                Check(file.Length==64L*1024*1024 &&
                    hash.GetHashAndReset().SequenceEqual(System.Security.Cryptography.SHA256.HashData(file)),"large file");
            Clean();
            Console.WriteLine($"PASS 64 MiB written and independently verified in {clock.ElapsedMilliseconds}ms");

            if(OperatingSystem.IsMacOS()){
                var moved=new Link.PendingFile(profile,folder,4096);
                string original=Directory.EnumerateFiles(folder,"*.part").Single();
                File.Move(original,Path.Combine(folder,"elsewhere.bin"));
                File.WriteAllText(original,"replacement");
                moved.Append(new byte[4096]);
                try{moved.Commit(Path.Combine(folder,"must-not-save.bin"));throw new Exception("swapped object committed");}
                catch(IOException){}
                Check(!moved.Finish() && File.ReadAllText(original)=="replacement","swapped path removed");
                Console.WriteLine("PASS replaced temporary path during live transfer cannot be committed or removed");
            }
        }finally{temp.Delete(true);}
    }

    static async Task Cleanup(DirectoryInfo root)
    {
        for(int step=0;;step++){
            try{if(Directory.Exists(root.FullName))Directory.Delete(root.FullName,true);return;}
            catch(IOException)when(step<20){await Task.Delay(50);}
        }
    }

    static async Task Safety()
    {
        foreach(string scenario in new[]{"unknown","marker","replace","folder","ignore","corrupt","symlink"}){
            if(scenario=="symlink" && !OperatingSystem.IsMacOS())continue;
            var root=Directory.CreateTempSubdirectory(Parent);
            try{
                string dir=root.FullName;
                await Crash(dir,false,true);
                string folder=Inbox(dir),profile=Profile(dir);
                var path=Directory.EnumerateFiles(folder,"*.part").Single();
                string record=Directory.EnumerateFiles(profile,"*.pending").Single();
                var since=Stopwatch.StartNew();
                byte[] data;
                int failures=0;
                while(true){
                    try{
                        data=File.ReadAllBytes(path);
                        break;
                    }catch(IOException e)when(since.ElapsedMilliseconds<3000){
                        if(failures++==0)Console.WriteLine($"STATS transient worker handle code={e.HResult:X}");
                        await Task.Delay(20);
                    }
                }
                Console.WriteLine($"STATS worker file readable in {since.ElapsedMilliseconds}ms, retries={failures}");
                Check(data.Length==4096 && !data.AsSpan(0,32).SequenceEqual(new byte[32]),"unmarked payload");
                string info=File.ReadAllText(record);
                Check(!info.Contains(folder) && !info.Contains("inbox") && !info.Contains("complete.bin"),"private path logged");
                string elsewhere=Path.Combine(dir,"keep.bin");
                switch(scenario){
                    case "marker":File.WriteAllBytes(path,new byte[data.Length]);break;
                    case "replace":File.Move(path,elsewhere);File.WriteAllBytes(path,data);break;
                    case "folder":
                        Directory.Move(folder,folder+"-old");
                        Directory.CreateDirectory(folder);
                        File.Move(Path.Combine(folder+"-old",Path.GetFileName(path)),path);
                        break;
                    case "corrupt":File.WriteAllText(record,"not-json");break;
                    case "symlink":File.Move(path,elsewhere);File.CreateSymbolicLink(path,elsewhere);break;
                }
                byte[] before=File.ReadAllBytes(path);
                string[] approved=scenario=="unknown"?[TempRoot(dir)]:[folder];
                Link.TransferRecords.Recover(profile,approved,()=>scenario!="ignore");
                Check(File.Exists(path) && File.ReadAllBytes(path).SequenceEqual(before),"unconfirmed cleanup "+scenario);
                if(scenario is "unknown" or "ignore"){
                    Link.TransferRecords.Recover(profile,[folder],()=>true);
                    Check(!File.Exists(path) && !File.Exists(record),"later approved folder not reclaimed");
                }
                Console.WriteLine("PASS preserve pending object with unverified evidence: "+scenario);
            }finally{await Cleanup(root);}
        }
    }

    static Link.GroupReceive Expand(string root,bool multiple)
    {
        string folder=Directory.CreateDirectory(Path.Combine(root,"未交付")).FullName;
        Directory.CreateDirectory(Path.Combine(folder,"空 目录"));
        File.WriteAllText(Path.Combine(folder,"文 档.txt"),"group file");
        File.WriteAllBytes(Path.Combine(folder,"empty.bin"),[]);
        string extra=Path.Combine(root,"extra.dat");
        File.WriteAllBytes(extra,new byte[4001]);
        string[] paths=multiple?[folder,extra]:[folder];
        var batch=Link.FileGroup.Scan(JsonSerializer.SerializeToUtf8Bytes(paths),default);
        using var archive=batch.Pack(default);
        var save=new Link.GroupReceive(Inbox(root),batch.Name,Profile(root));
        save.Expand(archive,batch.Count,default);
        return save;
    }

    static void Permissions(string dir,bool grant){
        var peer=new Peer("id","Source","","",Grants:grant?["接收文件"]:[],GroupFolder:Inbox(dir));
        File.WriteAllBytes(Path.Combine(Profile(dir),"devices.json"),JsonSerializer.SerializeToUtf8Bytes(new Registry("",[peer])));
    }

    internal static void GroupStorage()
    {
        if(!LocalEntry.Supported)return;
        var root=Directory.CreateTempSubdirectory(Parent);
        try{
            string dir=root.FullName;
            var folder=root.CreateSubdirectory("inbox").FullName;
            var profile=root.CreateSubdirectory("profile").FullName;
            foreach(bool multiple in new[]{true,false}){
                string stage;
                using(var active=Expand(dir,multiple)){
                    stage=Directory.EnumerateDirectories(folder,"*.part").Single();
                    Link.TransferRecords.Recover(profile,[folder],()=>true,true);
                    Check(Directory.Exists(stage) && Directory.EnumerateFiles(profile,"*.pending").Count()==1,"active group reclaimed");
                    Check(Directory.GetFiles(stage,"文 档.txt",SearchOption.AllDirectories).Length==1,"active group content");
                    if(multiple){
                        var result=Path.Combine(folder,active.Commit());
                        Check(File.ReadAllText(Path.Combine(result,"未交付","文 档.txt"))=="group file" &&
                            Directory.EnumerateFileSystemEntries(result).Count()==2,"marker copied to destination");
                    }
                }
                Check(!Directory.Exists(stage) && !Directory.EnumerateFiles(profile,"*.pending").Any(),"group receipts after close");
            }
            bool blocked=false;
            try{LocalEntry.CreateFolder(folder);}catch(IOException){blocked=true;}
            Check(blocked,"adopted existing folder");
            Console.WriteLine("PASS active group, commit without markers, abort, receipt cleanup, refuse existing folder");
        }finally{root.Delete(true);}
    }

    static async Task GroupSafety(string scenario)
    {
        var root=Directory.CreateTempSubdirectory(Parent);
        try{
            string dir=root.FullName;
            await Crash(dir,false,group:-2);
            string folder=Inbox(dir),profile=Profile(dir);
            string stage=Directory.EnumerateDirectories(folder,"*.part").Single();
            string claim=Directory.EnumerateFiles(profile,"group-*.pending").Single();
            string marker=Path.Combine(stage,".owner");
            string file=Path.Combine(stage,"未交付","文 档.txt");
            string keep=Path.Combine(dir,"keep.txt");
            var timer=Stopwatch.StartNew();
            byte[] record;
            while(true){
                try{record=File.ReadAllBytes(claim);break;}
                catch(IOException)when(timer.ElapsedMilliseconds<2500){await Task.Delay(20);}
            }
            string text=Encoding.UTF8.GetString(record);
            Check(!text.Contains("inbox") && !text.Contains("未交付") && !text.Contains("文 档") &&
                !text.Contains("group file"),"sensitive material in record");
            string[] approved=[folder];
            switch(scenario){
                case "extra":File.WriteAllText(Path.Combine(stage,"my data.txt"),"user bytes");break;
                case "edited":
                    var stamp=File.GetLastWriteTimeUtc(file);
                    File.WriteAllText(file,"other data");
                    File.SetLastWriteTimeUtc(file,stamp);
                    break;
                case "renamed":File.Move(file,file+".saved");break;
                case "replaced":File.Move(file,keep);File.Copy(keep,file);break;
                case "missing":File.Delete(file);break;
                case "mark":File.WriteAllBytes(marker,new byte[32]);break;
                case "record":File.WriteAllBytes(claim,record[..^1]);break;
                case "root":
                    Directory.Move(stage,stage+"-old");
                    Directory.CreateDirectory(stage);
                    foreach(string entry in Directory.GetFileSystemEntries(stage+"-old")){
                        string path=Path.Combine(stage,Path.GetFileName(entry));
                        if(Directory.Exists(entry))Directory.Move(entry,path);else File.Move(entry,path);
                    }
                    break;
                case "parent":
                    Directory.Move(folder,folder+"-old");
                    Directory.CreateDirectory(folder);
                    Directory.Move(Path.Combine(folder+"-old",Path.GetFileName(stage)),stage);
                    break;
                case "unknown":approved=[TempRoot(dir)];break;
                case "symlink":File.Move(file,keep);File.CreateSymbolicLink(file,keep);break;
            }
            string[] Snapshot()=>Directory.GetFileSystemEntries(stage,"*",SearchOption.AllDirectories)
                .Order().Select(p=>Directory.Exists(p)?p:p+" "+Convert.ToHexString(File.ReadAllBytes(p))).ToArray();
            var before=Snapshot();
            if(scenario=="denied"){
                Permissions(dir,false);
                using var link=new Link(profile,IPAddress.Loopback,"Receiver",0,0);
                await Task.Delay(300);
            }else{
                int seen=0;
                Link.TransferRecords.Recover(profile,approved,()=>scenario!="pause" || ++seen<5,true);
            }
            Check(File.Exists(claim) && Snapshot().SequenceEqual(before),"changed group reclaimed: "+scenario);
            if(scenario is "unknown" or "denied" or "pause"){
                Link.TransferRecords.Recover(profile,[folder],()=>true);
                Check(Directory.Exists(stage),"single-file permission widened");
                Link.TransferRecords.Recover(profile,[folder],()=>true,true);
                Check(!Directory.Exists(stage) && !File.Exists(claim),"explicit selection after "+scenario);
            }
            Console.WriteLine("PASS preserve unconfirmed group: "+scenario);
        }finally{await Cleanup(root);}
    }

    internal static async Task Groups()
    {
        GroupStorage();
        foreach(string scenario in new[]{"extra","edited","renamed","replaced","missing","mark","record",
            "root","parent","unknown","denied","pause","symlink"}){
            if(scenario!="symlink" || OperatingSystem.IsMacOS())await GroupSafety(scenario);
        }
        foreach(int mode in new[]{-2,-3}){
            var root=Directory.CreateTempSubdirectory(Parent);
            try{
                string dir=root.FullName;
                await Crash(dir,false,group:mode);
                string folder=Inbox(dir);
                string stage=Directory.EnumerateDirectories(folder,"*.part").Single();
                var other=Directory.CreateDirectory(Path.Combine(folder,".dualdesk-"+Guid.NewGuid().ToString("N")+".part"));
                File.WriteAllText(Path.Combine(other.FullName,"unrelated"),"preserve");
                Permissions(dir,true);
                using var restart=new Link(Profile(dir),IPAddress.Loopback,"Receiver",0,0,
                    initialSuspension:["locked"]);
                await Task.Delay(100);
                Check(Directory.Exists(stage),"reclaimed while locked");
                restart.Run(new("resume","locked"));
                await Wait(()=>!Directory.Exists(stage) && !Directory.EnumerateFiles(Profile(dir),"*.pending").Any(),"group reclamation",6000);
                Console.WriteLine($"STATS interrupted group multi={mode==-3} before=1 after={(Directory.Exists(stage)?1:0)}");
                Check(!Directory.Exists(stage),"group directory left after restart");
                Check(!Directory.EnumerateFiles(Profile(dir),"*.pending").Any(),"remaining group record");
                Check(File.ReadAllText(Path.Combine(other.FullName,"unrelated"))=="preserve" &&
                    Directory.EnumerateFileSystemEntries(folder).Count()==1,"unrelated directory");
                Console.WriteLine($"PASS interrupted expanded group recovered after unlock, unrelated directory untouched multi={mode==-3}");
            }finally{await Cleanup(root);}
        }
    }

    internal static async Task Run(){
        Storage();
        await Safety();
        if(!LocalEntry.Supported)throw new PlatformNotSupportedException("requires native file identity");
        bool ok=true;
        foreach(bool scratch in new[]{true,false}){
            var root=Directory.CreateTempSubdirectory(Parent);
            try{
                var dir=root.FullName;
                await Crash(dir,scratch);
                if(scratch){
                    int Count()=>Directory.EnumerateFiles(TempRoot(dir),"DualDeskGroup-*.part").Count();
                    var clock=Stopwatch.StartNew();
                    int initial=Count();
                    await Wait(()=>Count()==0,"temporary scratch after worker exit",3000);
                    Console.WriteLine($"STATS interrupted scratch initial={initial} after=0 ms={clock.ElapsedMilliseconds}");
                }else{
                    string output=Inbox(dir);
                    int before=Directory.EnumerateFiles(output,"*.part").Count();
                    string unrelated=Path.Combine(output,".dualdesk-"+Guid.NewGuid().ToString("N")+".part");
                    File.WriteAllText(unrelated,"unrelated");
                    using var restart=new Link(Profile(dir),IPAddress.Loopback,"Receiver",0,0,
                        receiver:new InputSink(_=>true),initialSuspension:["locked"]);
                    await Task.Delay(250);
                    Check(Directory.EnumerateFiles(output,"*.part").Count()==before+1,"cleanup started while locked");
                    string claim=Directory.EnumerateFiles(Profile(dir),"*.pending").Single();
                    using(var held=new FileStream(claim,FileMode.Open,FileAccess.Read,FileShare.None)){
                        restart.Run(new("resume","locked"));
                        await Task.Delay(260);
                        Check(Directory.EnumerateFiles(output,"*.part").Count()==before+1,"busy claim ignored");
                    }
                    await Wait(()=>Directory.EnumerateFiles(output,"*.part").Count()==1 &&
                        !Directory.EnumerateFiles(Profile(dir),"*.pending").Any(),"cleanup after resume",5000);
                    int after=Directory.EnumerateFiles(output,"*.part").Count()-1;
                    Check(File.ReadAllText(unrelated)=="unrelated" && !File.Exists(Path.Combine(output,"complete.bin")),"unrelated data");
                    Console.WriteLine($"STATS interrupted file before={before} after={after}");
                    ok&=before==1 && after==0;
                    Console.WriteLine("PASS defer recovery across lock and busy receipt, keep unrelated file");
                }
            }finally{await Cleanup(root);}
        }
        Check(ok,"temporary data remains after forced exit and restart");
        Console.WriteLine("PASS forced exit of scratch and receiver with isolated restart");
    }
}
