using Devices;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

static class TwinPicture
{
    sealed class Camera(byte[] data):IPictureSource
    {
        public byte[] Next()=>data;
        public void Dispose(){}
    }

    static void Bands()
    {
        var screen=new MonitorRect("test",0,0,800,600);
        byte[] full=[.."DDH1"u8,3,32,2,88, 0,0,0,1,1, 0,0,0,1,2, 0,0,0,1,3, 0,0,0,1,4];
        byte[] delta=[..full[..8],..new byte[16]];
        if(!PictureBands.Parse(full,screen,false).Select(b=>b[0]).SequenceEqual(new byte[]{1,2,3,4}) ||
           PictureBands.Parse(delta,screen,true).Any(b=>b.Count!=0)) throw new Exception("band order");
        foreach(byte[] bad in new byte[][]{delta,full[..^1],[..full,0],[..full[..8],255,..full[9..]],[..full[..5],31,..full[6..]]}){
            try{PictureBands.Parse(bad,screen,false);throw new Exception("accepted malformed frame");}
            catch(InvalidDataException){}
        }
        Console.WriteLine("PASS Windows DDH1 band order, delta, missing base, truncation, size and dimensions");
    }

    public static async Task Run()
    {
        Bands();
        foreach(bool mac in new[]{true,false}){
            var root=Directory.CreateTempSubdirectory();
            try {
                await Pair(root.FullName,mac,false);
                await Pair(root.FullName,mac,true);
            } finally {root.Delete(true);}
        }
    }

    static async Task Pair(string root,bool mac,bool restart)
    {
        string name=mac?"Mac":"Windows";
        var panel=new MonitorRect("Selected",-800,0,800,mac?601:600);
        var events=new[]{new ConcurrentQueue<Stroke>(),new ConcurrentQueue<Stroke>()};
        var frames=new[]{new ConcurrentQueue<PictureFrame>(),new ConcurrentQueue<PictureFrame>()};
        var credits=new[]{new ConcurrentQueue<MacFrameRequest>(),new ConcurrentQueue<MacFrameRequest>()};
        int opened=0;
        var data=new byte[153000];
        new Random(30).NextBytes(data);
        bool focused=true;
        int unsafeStartup=0;
        Link Make(int i){
            var node=new Link(Path.Combine(root,i.ToString()),IPAddress.Loopback,"Twin",38141+i,38142-i,
                sender:mac,macPicture:true,samePicture:true,
                receiver:mac?null:new InputSink(s=>{events[i].Enqueue(s);return true;}){Focused=m=>m==panel && focused},
                capture:mac?null:m=>{
                    if(m!=panel) throw new Exception("wrong screen");
                    Interlocked.Increment(ref opened);
                    return new Camera(data);
                });
            if(restart) node.Changed+=s=>{
                if(s.PictureAllowed)Interlocked.Exchange(ref unsafeStartup,1);
            };
            node.Frame+=frames[i].Enqueue;
            node.MacFrameRequested+=credits[i].Enqueue;
            node.ReverseReceived+=batch=>{foreach(var s in batch.Events) events[i].Enqueue(s);};
            node.Run(new("screens",JsonSerializer.Serialize(new MonitorRect[]{new("Main",0,0,800,600),panel})));
            return node;
        }
        using var a=Make(0);
        using var b=Make(1);
        Link[] nodes=[a,b];
        bool Both(Func<Snapshot,bool> test)=>nodes.All(n=>test(n.View()));
        async Task Wait(Func<bool> test,string label){
            for(int i=0;i<200;i++){if(test())return;await Task.Delay(40);}
            throw new Exception($"{name} {label}: {a.View().Status} / {b.View().Status}");
        }
        void Menu(Link n,string kind,int index=0){
            var s=n.View();
            n.Run(new("screenShortcut",s.ScreenMenu.Where(x=>x.Kind==kind).ElementAt(index).Key,s.Online));
        }
        using var pulse=new Timer(_=>{
            foreach(var n in nodes)n.Run(new(mac?"input":"macInput","pulse",n.View().InputSession));
        },null,0,160);
        if(!restart){
            foreach(var n in nodes)n.Run(new("add"));
            a.Run(new("pair","127.0.0.1"));
            await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
            foreach(var n in nodes)n.Run(new("yes","",n.View().Ticket));
        } else b.Run(new("connect","",a.View().Id));
        bool Ready()=>Both(s=>s.CanPicture && s.Picture==null && s.ScreenMenu.Count(i=>i.Kind=="watch")==2);
        await Wait(Ready,"both menus");
        if(restart){
            await Wait(()=>Both(s=>s.Shared),"input restored");
            await Task.Delay(350);
            if(!Ready() || opened!=0 || credits.Any(q=>!q.IsEmpty) || events.Any(q=>!q.IsEmpty)) throw new Exception("replay");
            Menu(a,"watch",1);
            await Wait(()=>Both(s=>s.Picture?.Live==true),"remembered after restart");
            if(!a.View().ViewOnly || !b.View().PeerViewOnly || !Both(s=>s.Shared && !s.PictureAllowed) ||
               Volatile.Read(ref unsafeStartup)!=0)throw new Exception("brief control window after restart");
            void Click(){
                var t=a.View().InputSession+a.View().Picture.Token;
                foreach(var v in new[]{"enter,0,0","move,10,10","button,1,1","key,65,1"})
                    a.Run(new("pictureInput",v,t));
            }
            Click();
            await Task.Delay(200);
            if(events.Any(q=>!q.IsEmpty) || !Both(s=>s.Shared && !s.Across && !s.OnMac))
                throw new Exception("input after view-only restart");
            Menu(a,"stop");
            await Wait(Ready,"stop after restart");
            a.Run(new("suspend","session"));
            await Wait(()=>Both(s=>s.Online=="" && !s.Shared),"interruption");
            a.Run(new("resume","session"));
            await Wait(()=>Ready() && Both(s=>s.Shared) && b.View().PeerViewOnly,"reconnected view-only");
            Menu(a,"watch",1);
            await Wait(()=>Both(s=>s.Picture?.Live==true),"reselect");
            Click();
            await Task.Delay(200);
            if(events.Any(q=>!q.IsEmpty) || Volatile.Read(ref unsafeStartup)!=0)
                throw new Exception("input after reselect");
            Console.WriteLine($"PASS {name} twins: only view from first negotiation, blocked click twice, edge sharing retained");
            var stale=a.View().InputSession+a.View().Picture.Token;
            b.Run(new("deny","接收键鼠输入",a.View().Id));
            await Wait(()=>Both(s=>!s.Shared && s.Picture?.Live==true),"control revoked without losing picture");
            a.Run(new("viewOnly","off"));
            await Wait(()=>Both(s=>s.PictureAllowed && !s.Shared),"preference grants no control");
            Click();
            await Task.Delay(150);
            if(events.Any(q=>!q.IsEmpty))throw new Exception("preference granted access");
            b.Run(new("shareKeys","",a.View().Id));
            await Wait(()=>Both(s=>s.Shared && s.InputSession+s.Picture.Token!=stale),"new input session");
            a.Run(new("pictureInput","enter,0,0",stale));
            a.Run(new("pictureInput","move,55,66",stale));
            await Task.Delay(150);
            if(events.Any(q=>!q.IsEmpty))throw new Exception("stale control replayed");
            b.Run(new("deny","发送屏幕画面",a.View().Id));
            await Wait(Ready,"revoke picture");
            Menu(a,"watch",1);
            await Wait(()=>b.View().Picture is {Sending:true,Live:false},"new permission after revoke");
            Menu(b,"stop");
            await Wait(Ready,"refusal");
            Console.WriteLine($"PASS {name} twins: restart, no replay, remembered selection, revocation and new consent");
            return;
        }
        // The two requests must overlap before either side receives an approval.
        Menu(a,"watch",1);
        Menu(b,"watch",1);
        await Wait(Ready,"request collision");
        Menu(a,"watch",1);
        await Wait(()=>b.View().Picture is {Live:false,Sending:true},"request");
        Menu(b,"stop");
        await Wait(Ready,"decline");
        if(opened!=0 || credits.Any(q=>!q.IsEmpty)) throw new Exception("unapproved capture");
        for(int i=0;i<2;i++){
            var viewer=nodes[i];var source=nodes[1-i];
            Menu(viewer,"watch",1);
            await Wait(()=>source.View().Picture is {Live:false,Sending:true},"approval menu");
            var p=viewer.View().Picture;
            if(p.Screen!=panel || p.Sending || p.FromMac!=mac || !Both(s=>s.Picture.Token==p.Token &&
                s.ScreenMenu.All(x=>x.Kind!="watch"))) throw new Exception("direction or menu");
            Menu(source,"showScreen");
            await Wait(()=>Both(s=>s.Picture?.Live==true),"live");
            if(mac){
                await Wait(()=>!credits[1-i].IsEmpty,"Mac credit");
                while(credits[1-i].TryDequeue(out var c))source.Run(new("macFrame",c.MacDemand,c.Token,data));
            }
            await Wait(()=>frames[i].TryPeek(out var f) && f.PictureToken==p.Token && f.Bytes.SequenceEqual(data),"frame");
            viewer.Run(new("displayed",p.Token,source.View().Id));
            if(i==0){
                if(!Both(s=>!s.Shared))throw new Exception("view granted input");
                foreach(var n in nodes)n.Run(new("shareKeys","",n.View().Online));
            }
            await Wait(()=>Both(s=>s.Shared && s.PictureAllowed),"shared");
            string token=viewer.View().InputSession+p.Token;
            void Send(string value)=>viewer.Run(new("pictureInput",value,token));
            source.Run(new("viewOnly","on"));
            await Wait(()=>viewer.View().PeerViewOnly,"view only");
            Send("enter,0,0");Send("move,1,2");Send("button,1,1");
            await Task.Delay(100);
            if(!events[1-i].IsEmpty) throw new Exception("read-only input");
            source.Run(new("viewOnly","off"));
            await Wait(()=>Both(s=>s.PictureAllowed),"interactive");
            Send("enter,0,0");Send("move,65535,0");Send("button,1,1");Send("key,65,1");
            var received=events[1-i];
            await Wait(()=>received.Contains(new Stroke("key",65,1)),"input");
            if(!received.Contains(new Stroke("button",1,1)) || !received.Contains(mac?new("move",65535,0):new("move",32747,54)))
                throw new Exception("first click or scope");
            if(i==0){
                if(!mac){
                    focused=false;
                    await Wait(()=>received.Contains(new Stroke("key",65,0)) && received.Contains(new Stroke("button",1,0)),"focus release");
                    focused=true;
                } else {
                    Send("leave,0,0");
                    await Wait(()=>received.Last().Kind=="leave","release");
                }
                Menu(viewer,"stop");
                await Wait(Ready,"viewer stop");
                Menu(viewer,"watch");
                await Wait(()=>source.View().Picture is {Live:false,Sending:true},"different screen");
                Menu(source,"stop");
                await Wait(Ready,"other screen denied");
                Menu(viewer,"watch",1);
                await Wait(()=>Both(s=>s.Picture?.Live==true),"reuse");
                Menu(source,"stop");
                await Wait(Ready,"source stop");
            } else {
                source.Run(new("viewOnly","on"));
                await Wait(()=>viewer.View().PeerViewOnly && Both(s=>s.Shared && !s.PictureAllowed && !s.OnMac && !s.Across),"release and preserve edges");
                viewer.Run(new("stop"));
                await Wait(()=>Both(s=>s.Online=="" && s.Picture==null && !s.Shared),"disconnect");
                if(!mac && !received.Contains(new Stroke("key",65,0)))throw new Exception("held key");
            }
            Console.WriteLine($"PASS {name} twin viewer {i+1}: screen 2, frame, read-only, independent input, click and release");
        }
    }
}
