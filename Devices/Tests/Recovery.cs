using Devices;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

// Two real processes, each with a disposable profile. No native input,
// clipboard, capture, power management or LAN adapters are involved.
static class Recovery
{
    const string Panel="""[{"Key":"Synthetic","X":0,"Y":0,"W":1280,"H":800}]""";
    static async Task Wait(Func<bool> ready,string stage,int timeout=16000)
    {
        var clock=Stopwatch.StartNew();
        while(!ready()){
            if(clock.ElapsedMilliseconds>=timeout)throw new TimeoutException(stage);
            await Task.Delay(25);
        }
    }

    sealed class Observation
    {
        public int Changes;
        public Observation(Link link,string role){
            string initial=link.View().InputSession;
            link.Changed+=s=>{
                if(s.InputSession!=initial && Interlocked.Increment(ref Changes)==1)
                    Console.Error.WriteLine($"IDLE {role} {DateTime.UtcNow:O} online={s.Online!=""} shared={s.Shared} cause={s.LastStop}");
            };
        }
    }

    internal static async Task Child(string path,int local,int remote)
    {
        if(!Console.IsInputRedirected || !Console.IsOutputRedirected ||
           !Path.GetFullPath(path).StartsWith(Path.Combine(Path.GetTempPath(),"DualDeskRecovery-"),StringComparison.Ordinal) ||
           Path.GetFileName(path)!="sender")throw new ArgumentException("test profile required");
        using var link=new Link(path,IPAddress.Loopback,"Sender",local,remote,sender:true);
        link.Run(new("screens",Panel));
        using var pulse=new Timer(_=>link.Run(new("input","pulse",link.View().InputSession)),null,0,160);
        Observation observer=null;
        Console.WriteLine("started");
        while(await Console.In.ReadLineAsync() is {} cmd){
            switch(cmd){
                case "pair":
                    link.Run(new("add"));
                    link.Run(new("pair","127.0.0.1"));
                    await Wait(()=>link.View().Code!="","sender pairing");
                    Console.WriteLine(link.View().Code); // private pipe to the matching parent only
                    continue;
                case "confirm":
                    link.Run(new("trustBoth","",link.View().Ticket,[1]));
                    break;
                case "ready":
                    await Wait(()=>link.View() is {Shared:true,Across:false,OnMac:false,Sharing.Count:2},"sender neutral");
                    break;
                case "observe":observer=new Observation(link,"sender");break;
                case "consistent":
                    if(observer==null || Volatile.Read(ref observer.Changes)!=0)throw new Exception("sender idle discontinuity");
                    break;
                case "hold":
                    string token=link.View().InputSession;
                    foreach(string action in new[]{"enter,0,0","move,101,202","key,17,1","button,1,1"})
                        link.Run(new("input",action,token));
                    break;
                case "leave":link.Run(new("input","leave,0,0",link.View().InputSession));break;
                case "clip":
                    link.Run(new("copy","发送文本",link.View().Sharing["发送文本"],"synthetic"u8.ToArray()));
                    break;
                case "quit":return;
                default:throw new ArgumentException();
            }
            Console.WriteLine("ok");
        }
    }

    static Process Start(string path,int local,int remote)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){
            UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true};
        if(Path.GetFileNameWithoutExtension(start.FileName)=="dotnet") start.ArgumentList.Add(Environment.GetCommandLineArgs()[0]);
        foreach(var arg in new[]{"--recovery-child",path,local.ToString(),remote.ToString()}) start.ArgumentList.Add(arg);
        return Process.Start(start)!;
    }

    internal static async Task Run(int cycles,int restarts,int idle)
    {
        if(cycles<0 || restarts<0 || restarts>cycles || idle<0)throw new ArgumentException("cycles, restarts, idle seconds");
        var root=Directory.CreateTempSubdirectory("DualDeskRecovery-");
        Process child=null;
        var total=Stopwatch.StartNew();
        int done=0,normal=0,killed=0,received=0,probe=0;
        var releaseTimes=new List<long>();
        var reconnectTimes=new List<long>();
        try {
            static int Port(){
                using var listener=new TcpListener(IPAddress.Loopback,0);
                listener.Start();
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            int a=Port(),b=Port();
            while(b==a)b=Port();
            var events=new ConcurrentQueue<Stroke>();
            using var receiver=new Link(Path.Combine(root.FullName,"receiver"),IPAddress.Loopback,"Receiver",a,b,
                receiver:new InputSink(e=>{events.Enqueue(e);return true;}));
            receiver.Run(new("screens",Panel));
            receiver.Received+=t=>{if(t.Data.AsSpan().SequenceEqual("synthetic"u8))Interlocked.Increment(ref received);};
            using var pulse=new Timer(_=>receiver.Run(new("macInput","pulse",receiver.View().InputSession)),null,0,160);
            Snapshot S()=>receiver.View();
            async Task Send(string cmd=null){
                if(cmd!=null)await child.StandardInput.WriteLineAsync(cmd);
                var reply=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(22));
                if(cmd=="pair")await Wait(()=>S().Code!="","receiver pairing");
                if(reply!=(cmd==null?"started":cmd=="pair"?S().Code:"ok") || string.IsNullOrEmpty(reply))
                    throw new Exception("worker failed at "+cmd);
            }
            async Task Launch(){
                child=Start(Path.Combine(root.FullName,"sender"),b,a);
                await Send();
            }
            async Task Ready(string old=""){
                await Send("ready");
                await Wait(()=>S() is {Shared:true,Across:false,OnMac:false,Sharing.Count:2,Picture:null,TransferFile:null}
                    && S().InputSession!=old,"neutral receiver");
            }
            async Task Hold(){
                events.Clear();
                await Send("hold");
                await Wait(()=>events.Contains(new Stroke("button",1,1)) && events.Contains(new Stroke("key",17,1)),"hold");
            }
            bool Released()=>events.Contains(new Stroke("key",17,0)) && events.Contains(new Stroke("button",1,0));
            void CheckRelease(){
                if(!events.Where(e=>e.Kind is "key" or "button").SequenceEqual(new Stroke[]{
                    new("key",17,1),new("button",1,1),new("button",1,0),new("key",17,0)}))
                    throw new Exception("replayed input or missing release");
            }
            await Launch();
            receiver.Run(new("add"));
            await Send("pair");
            receiver.Run(new("trustBoth","",S().Ticket,[1]));
            await Send("confirm");
            await Ready();
            Console.WriteLine($"PASS {Link.Product} isolated TLS, paired and neutral");
            for(int i=0;i<cycles;i++){
                string old=S().InputSession;
                await Hold();
                var elapsed=Stopwatch.StartNew();
                if(i<restarts){
                    if(i%2==0){await child.StandardInput.WriteLineAsync("quit");normal++;}
                    else {child.Kill();killed++;}
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(8));
                    if(i%2==0 && child.ExitCode!=0)throw new Exception("normal exit");
                    child.Dispose();child=null;
                } else {
                    receiver.Run(new("suspend","sleep"));
                    receiver.Run(new("suspend","lock"));
                    receiver.Run(new("resume","sleep"));
                }
                await Wait(()=>Released() && S().Online=="","release before reconnect");
                releaseTimes.Add(elapsed.ElapsedMilliseconds);
                if(i<restarts)await Launch();
                else receiver.Run(new("resume","lock"));
                await Ready(old);
                reconnectTimes.Add(elapsed.ElapsedMilliseconds);
                await Task.Delay(100);
                CheckRelease();
                done++;
                if(done%10==0 || done==cycles)Console.WriteLine($"PASS recovery {done}/{cycles}, normal={normal}, terminated={killed}, elapsed={total.Elapsed.TotalSeconds:F1}s");
            }
            string stable=S().InputSession;
            var observer=new Observation(receiver,"receiver");
            await Send("observe");
            void Consistent(){
                var state=S();
                if(state.InputSession!=stable || observer.Changes!=0 || received!=probe)
                    throw new Exception($"idle discontinuity: changes={observer.Changes}, stable={state.InputSession==stable}, received={received}, expected={probe}, stop={state.LastStop}");
            }
            var observation=Stopwatch.StartNew();
            var log=Stopwatch.StartNew();
            while(observation.Elapsed.TotalSeconds<idle){
                Consistent();
                await Send("consistent");
                await Hold();
                await Send("leave");
                await Wait(()=>Released() && !S().Across,"idle release");
                CheckRelease();
                await Send("clip");
                probe++;
                await Wait(()=>received==probe,"fresh clipboard after idle");
                if(probe==1 || log.Elapsed.TotalSeconds>=540){
                    log.Restart();
                    using var process=Process.GetCurrentProcess();
                    Console.WriteLine($"STATS {observation.Elapsed.TotalSeconds:F0}s probe={probe} rss={process.WorkingSet64} lastGcHeap={GC.GetGCMemoryInfo().HeapSizeBytes} handles={(OperatingSystem.IsWindows()?process.HandleCount.ToString():"n/a")} cpu={process.TotalProcessorTime.TotalSeconds:F1}s");
                }
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(idle-observation.Elapsed.TotalSeconds,0,60)));
            }
            Consistent();
            await Send("consistent");
            static string Stats(List<long> samples){
                samples.Sort();
                return samples.Count==0 ? "-" : $"{samples[(int)Math.Ceiling(.95*samples.Count)-1]}/{samples[^1]}";
            }
            Console.WriteLine($"PASS {done}/{cycles} recovery, {probe} idle probes in {observation.Elapsed.TotalSeconds:F1}s, release p95/max ms={Stats(releaseTimes)}, neutral p95/max ms={Stats(reconnectTimes)}, total={total.Elapsed.TotalSeconds:F1}s");
        } catch {
            Console.WriteLine($"FAIL completed {done}/{cycles}, probes={probe}, elapsed={total.Elapsed.TotalSeconds:F1}s");
            throw;
        } finally {
            if(child!=null){
                if(!child.HasExited){
                    child.StandardInput.Close();
                    if(!child.WaitForExit(4000)){child.Kill();child.WaitForExit();}
                }
                child.Dispose();
            }
            root.Delete(true);
        }
    }
}
