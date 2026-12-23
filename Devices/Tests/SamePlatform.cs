using Devices;
using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

static class SamePlatform
{
    public static async Task Run()
    {
        foreach(bool mac in new[]{true,false})
        foreach(bool legacy in new[]{true,false})
        {
            var root=Directory.CreateTempSubdirectory();
            try { await Pair(root.FullName,mac,legacy); }
            finally { root.Delete(true); }
        }
    }

    static async Task Pair(string root,bool mac,bool legacy)
    {
        string name=mac?"Mac":"Windows";
        Console.WriteLine($"Testing {name} ↔ {name}, V11 ↔ V{(legacy?10:11)}");
        var received=new[]{new ConcurrentQueue<Stroke>(),new ConcurrentQueue<Stroke>()};
        var clips=new[]{new ConcurrentQueue<Transfer>(),new ConcurrentQueue<Transfer>()};
        Link Make(int i)
        {
            var node=new Link(Path.Combine(root,i.ToString()),IPAddress.Loopback,"Twin",49731+i,49732-i,
                receiver:mac?null:new InputSink(s=>{ received[i].Enqueue(s); return true; }),
                sender:mac,inputVersion:i==1 && legacy?10:11,macPicture:true,samePicture:i==0,
                capture:mac?null:_=>throw new Exception("unexpected capture"));
            node.ReverseReceived+=batch=>{ foreach(var s in batch.Events) received[i].Enqueue(s); };
            node.Received+=clips[i].Enqueue;
            node.Run(new("screens",JsonSerializer.Serialize(new[]{new MonitorRect("Panel",-100*i,0,1200+i*400,800+i*100)})));
            node.Run(new("add"));
            return node;
        }
        using var a=Make(0);
        using var b=Make(1);
        Link[] nodes=[a,b];
        async Task Wait(Func<bool> test,string label)
        {
            for(int n=0;n<160;n++) { if(test()) return; await Task.Delay(50); }
            throw new Exception($"{name} {label}: {a.View().Status} / {b.View().Status}");
        }
        bool Both(Func<Snapshot,bool> test)=>nodes.All(node=>test(node.View()));
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
        var follower=string.CompareOrdinal(a.View().Id,b.View().Id)<0 ? b : a;
        foreach(var node in nodes)
            node.Run(new("yes",mac && node==follower ? "left" : "",node.View().Ticket));
        await Wait(()=>Both(s=>s.Modern),"connected");
        if(!Both(s=>s.DeviceTitle().Contains(s.Online[..6]))) throw new Exception("ambiguous device label");
        foreach(var node in nodes) node.Run(new("remember","全部",node.View().Online));
        await Wait(()=>Both(s=>s.Sharing.Count==4),"clipboard");
        if(!Both(s=>!s.CanPicture && !s.InputAvailable && !s.ReverseAvailable && !s.Shared &&
            s.CanShare==!legacy && s.CanFiles==!legacy && s.SamePlatform==!legacy)) throw new Exception("capability mismatch");
        for(int i=0;i<2;i++)
        {
            var node=nodes[i];
            string direction=i==0?"发送文本":"发送图片";
            byte[] data=[1,2,3,(byte)i];
            node.Run(new("copy",direction,node.View().Sharing[direction],data));
            await Wait(()=>clips[1-i].TryPeek(out var t) && t.Data.SequenceEqual(data),"clipboard bytes");
        }
        if(legacy) { Console.WriteLine("PASS V10 clipboard fallback without input, files or picture"); return; }

        bool Aligned() => a.View().Board is {} x && b.View().Board is {} y && x.Key==y.Key &&
            x.Source.SequenceEqual(y.Target) && x.Target.SequenceEqual(y.Source) &&
            x.Shift.X==-y.Shift.X && x.Shift.Y==-y.Shift.Y;
        await Wait(()=>Aligned() && (!mac || follower.View().Board.Shift.X<0),"opposite native layouts");
        var scene=new Scene("","Single","本机","发送","保持","保持","保持","保持","保持");
        a.Run(new("saveScene",JsonSerializer.Serialize(scene),b.View().Id));
        a.Run(new("previewScene",a.View().Scenes.Single().Id,b.View().Id));
        if(a.View().Review is not {KeysChanged:false} plan || !plan.Summary.Contains("跳过单向"))
            throw new Exception("unsupported single direction");
        a.Run(new("bindDisplay","Panel|DP",b.View().Id));
        b.Run(new("bindDisplay","Panel|HDMI",a.View().Id));
        await Wait(()=>Both(s=>s.Handoff?.RemoteId.Length>0),"same monitor ID handoff");
        a.Run(new("takeDisplay",a.View().Handoff.RemoteId,b.View().Id));
        await Wait(()=>b.View().Handoff?.Phase=="offer","handoff confirmation");
        b.Run(new("cancelDisplay",b.View().Handoff.Token,a.View().Id));
        await Wait(()=>Both(s=>s.Handoff?.Phase==""),"cancel handoff");
        for(int i=0;i<2;i++)
        {
            var from=nodes[i]; var to=nodes[1-i];
            string src=Path.Combine(root,"source"+i),dst=Path.Combine(root,"copy"+i);
            var bytes=new byte[70000]; new Random(i).NextBytes(bytes);
            File.WriteAllBytes(src,bytes);
            from.Run(new("offerFile",src,to.View().Id));
            await Wait(()=>to.View().TransferFile?.Phase=="wait","offer");
            if(File.Exists(dst)) throw new Exception("premature file");
            to.Run(new("acceptFile",to.View().TransferFile.Token,from.View().Id,Encoding.UTF8.GetBytes(dst)));
            await Wait(()=>Both(s=>s.TransferFile==null) && File.Exists(dst),"file completion");
            if(!File.ReadAllBytes(dst).SequenceEqual(bytes)) throw new Exception("file bytes");
        }
        string action=mac?"input":"macInput";
        using var pulse=new Timer(_=>{
            foreach(var node in nodes) node.Run(new(action,"pulse",node.View().InputSession));
        },null,0,150);
        a.Run(new("shareKeys","",b.View().Id));
        await Wait(()=>b.View().PadBlocked,"one side waiting");
        if(!Both(s=>!s.Shared)) throw new Exception("unilateral control");
        b.Run(new("shareKeys","",a.View().Id));
        bool Live()=>Both(s=>s.Shared) && a.View().InputSession==b.View().InputSession;
        await Wait(Live,"shared");
        var token=a.View().InputSession;
        a.Run(new("beside","top",b.View().Id));
        await Wait(()=>Live() && Aligned() && a.View().InputSession!=token && a.View().Board.Shift.Y<0,"layout change");
        b.Run(new("alignment","fit",a.View().Id));
        await Wait(()=>Live() && a.View().Board.FitSide=="top" && b.View().Board.FitSide=="bottom","peer fit");
        for(int i=0;i<2;i++)
        {
            var from=nodes[i]; var to=nodes[1-i];
            void Send(string value)=>from.Run(new(action,value,from.View().InputSession));
            Send("enter,0,0"); Send("move,101,202"); Send("key,65,1");
            await Wait(()=>received[1-i].Contains(new Stroke("key",65,1)) &&
                from.View().Across==mac && to.View().Across!=mac && from.View().OnMac!=mac && to.View().OnMac==mac,"ownership");
            if(!received[1-i].Contains(new Stroke("move",101,202))) throw new Exception("missing movement");
            if(i==0) Send("leave,0,0");
            else from.Run(new("stop"));
            await Wait(()=>Both(s=>!s.Across && !s.OnMac) && (i==0?Live():Both(s=>!s.Shared)),"return or disconnect");
            if(!mac && !received[1-i].Contains(new Stroke("key",65,0))) throw new Exception("held key");
        }
        await Wait(()=>Both(s=>s.Online==""),"fully disconnected");
        b.Run(new("connect","",a.View().Id));
        await Wait(()=>Live() && Aligned() && Both(s=>!s.Across && !s.OnMac && s.Sharing.Count==4),"neutral reconnect");
        if(a.View().Board.FitSide!="top" || b.View().Board.FitSide!="bottom")
            throw new Exception("reconnect lost layout");
        var old=a.View().InputSession;
        foreach(var node in nodes)
            node.Run(new("screens","""[{"Key":"Panel","X":0,"Y":0,"W":1024,"H":768}]"""));
        await Wait(()=>Live() && Aligned() && a.View().InputSession!=old &&
            Both(s=>s.Board.Target[0].W==1024 && s.Board.Source[0].W==1024),"identical displays");
        var current=a.View().InputSession;
        a.Run(new(action,"enter,0,0",old));
        await Task.Delay(150);
        if(!Both(s=>!s.Across && !s.OnMac && s.InputSession==current)) throw new Exception("stale session");
        a.Run(new(action,"enter,0,0",current));
        b.Run(new(action,"enter,0,0",current));
        await Wait(()=>Live() && Both(s=>s.InputSession!=current && !s.Across && !s.OnMac),"simultaneous crossing");
        a.Run(new("suspend","lock"));
        await Wait(()=>Both(s=>!s.Shared),"lock");
        a.Run(new("resume","lock"));
        await Wait(()=>Live() && Both(s=>!s.Across && !s.OnMac && s.Sharing.Count==4),"unlock");
        a.Run(new("deny","接收键鼠输入",b.View().Id));
        await Wait(()=>Both(s=>!s.Shared && s.Sharing.Count==4),"revoke input only");
        Console.WriteLine($"PASS {name} twins: clipboard, files, layout, shared input, disconnect, reconnect and revoke");
    }
}
