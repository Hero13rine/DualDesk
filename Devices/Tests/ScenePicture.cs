using Devices;
using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

static class ScenePicture
{
    sealed class Camera : IPictureSource
    {
        public byte[] Next()=>[1,2,3];
        public void Dispose(){}
    }

    internal static async Task Run()
    {
        var dir=Directory.CreateTempSubdirectory();
        try{await Test(dir.FullName);}finally{dir.Delete(true);}
    }

    static async Task Test(string root)
    {
        var strokes=new ConcurrentQueue<Stroke>();
        using var mac=new Link(Path.Combine(root,"a"),IPAddress.Loopback,"Twin",38751,38752,sender:true);
        using var win=new Link(Path.Combine(root,"b"),IPAddress.Loopback,"Twin",38752,38751,
            receiver:new InputSink(s=>{strokes.Enqueue(s);return true;}),capture:_=>new Camera());
        var mid=mac.View().Id;
        var wid=win.View().Id;
        Link[] pair=[mac,win];
        bool Both(Func<Snapshot,bool> check)=>pair.All(n=>check(n.View()));
        async Task Wait(Func<bool> check,string label){
            for(int i=0;i<400;i++){if(check())return;await Task.Delay(25);}
            throw new Exception(label+" "+mac.View().Status+" / "+win.View().Status);
        }
        mac.Frame+=f=>mac.Run(new("displayed",f.PictureToken,wid));
        using var pulse=new Timer(_=>{
            var s=mac.View();
            mac.Run(new("input","pulse",s.InputSession));
            if(s.Picture!=null)mac.Run(new("pictureInput","pulse",s.InputSession+s.Picture.Token));
            win.Run(new("macInput","pulse",win.View().InputSession));
        },null,0,150);
        foreach(var n in pair){
            n.Run(new("screens","""[{"Key":"Panel","X":0,"Y":0,"W":800,"H":600}]"""));
            n.Run(new("add"));
        }
        mac.Run(new("pair","127.0.0.1"));
        await Wait(()=>mac.View().Code!="" && mac.View().Code==win.View().Code,"pair");
        foreach(var n in pair)n.Run(new("trustBoth","",n.View().Ticket,[1]));
        await Wait(()=>Both(s=>s.Shared && s.Sharing.Count==2 && s.CanPicture),"ready");
        var shared=mac.View().InputSession;
        string text=mac.View().Sharing["发送文本"];
        async Task<string> Watch(){
            mac.Run(new("watch","Panel",wid));
            await Wait(()=>win.View().Picture is {Sending:true},"offer");
            if(!win.View().Picture.Live)win.Run(new("showScreen",win.View().Picture.Token,mid));
            await Wait(()=>Both(s=>s.Picture?.Live==true),"view");
            return mac.View().Picture.Token;
        }
        Scene Save(string label,string keys,string audio){
            mac.Run(new("saveScene",JsonSerializer.Serialize(new Scene("",label,"本机",keys,"保持","保持",audio,"保持","保持")),wid));
            return mac.View().Scenes.Single(s=>s.Name==label);
        }
        SceneReview Preview(Scene s){
            mac.Run(new("previewScene",s.Id,wid));
            return mac.View().Review;
        }
        void Apply(SceneReview plan)=>mac.Run(new("applyScene",plan.Token,wid));
        var off=Save("暂停键鼠","关闭","保持");
        var other=Save("仅修改音频","保持","接收");
        var change=Preview(off);
        string token=await Watch();
        Apply(change);
        if(!mac.View().SceneNotice.Contains("重新预览") || !mac.View().Shared || mac.View().Picture.Token!=token)
            throw new Exception("scene approval silently changed impact after picture started");
        var stale=Preview(off);
        mac.Run(new("closePicture",token,wid));
        await Wait(()=>Both(s=>s.Picture==null),"closed");
        token=await Watch();
        Apply(stale);
        if(!mac.View().SceneNotice.Contains("重新预览") || !mac.View().Shared)throw new Exception("old preview applied to a new picture");
        Console.WriteLine("PASS keyboard scene requires a fresh preview after opening or replacing a picture");
        var keep=Preview(other);
        foreach(var action in new[]{"enter,0,0","move,12,34","button,1,1","key,17,1"})
            mac.Run(new("pictureInput",action,shared+token));
        await Wait(()=>strokes.Contains(new Stroke("key",17,1)),"held");
        Apply(keep);
        await Task.Delay(200);
        if(!Both(s=>s.Shared && s.Picture.Token==token && s.InputSession==shared && s.Across) ||
            mac.View().Sharing["发送文本"]!=text || !mac.View().SceneNotice.Contains("已应用") || strokes.Any(s=>s.Y==0))
            throw new Exception("unrelated scene disturbed active control");
        var stop=Preview(off);
        if(!stop.Summary.Contains("保留画面") || !stop.Summary.Contains("释放"))throw new Exception("missing control impact");
        Apply(stop);
        await Wait(()=>Both(s=>!s.Shared && !s.Across && s.Picture?.Token==token && s.Picture.Live) &&
            strokes.Contains(new Stroke("key",17,0)) && strokes.Contains(new Stroke("button",1,0)),"release without closing");
        if(mac.View().Sharing["发送文本"]!=text || win.View().Scenes.Length!=0 || win.View().Peers.Single().AutoInput==false)
            throw new Exception("scene leaked state");
        Console.WriteLine("PASS unrelated scene keeps held picture input, explicit stop releases and retains video and text");

        mac.Run(new("viewOnly","on"));
        mac.Run(new("externalInput","on"));
        var enable=Save("恢复键鼠","双向","保持");
        var plan=Preview(enable);
        if(plan.KeysChanged || !plan.Summary.Contains("Deskflow"))throw new Exception("external input not shown");
        Apply(plan);
        mac.Run(new("externalInput","off"));
        if(mac.View().Peers.Single().AutoInput)throw new Exception("silently armed after external keyboard exited");
        Apply(Preview(enable));
        await Wait(()=>Both(s=>s.Shared && !s.PictureAllowed && s.Picture?.Token==token),"resume while view-only");
        if(!mac.View().ViewOnly || !win.View().PeerViewOnly)throw new Exception("lost view-only preference");
        Console.WriteLine("PASS scene respects Deskflow, explicit off and view-only");
    }
}
