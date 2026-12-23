using Devices;
using System.Net;
using System.Text.Json;

static class DeviceTrust
{
    static async Task Wait(Func<bool> ok,string reason){
        for(int n=0;n<400;n++){if(ok())return;await Task.Delay(25);}
        throw new TimeoutException(reason);
    }
    static void Check(bool ok,string reason){if(!ok)throw new Exception(reason);}
    // Core-only endpoints. No native adapter is loaded or asked to change outputs.
    static async Task Displays(DirectoryInfo root)
    {
        using var a=new Link(Path.Combine(root.FullName,"mac"),IPAddress.Loopback,"A",42293,42294,sender:true);
        using var b=new Link(Path.Combine(root.FullName,"win"),IPAddress.Loopback,"B",42294,42293,receiver:new InputSink(_=>true));
        var nodes=new[]{a,b};
        foreach(var n in nodes){
            n.Run(new("screens",JsonSerializer.Serialize(new MonitorRect[]{new("panel",0,0,800,600)})));
            n.Run(new("displayAdapter","available"));
            n.Run(new("add"));
        }
        a.Run(new("pair","127.0.0.1"));
        await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"display code");
        foreach(var n in nodes)n.Run(new("pairAll","",n.View().Ticket));
        bool Idle()=>nodes.All(n=>n.View().Hardware?.Phase=="idle" && n.View().Handoff?.Phase=="");
        await Wait(Idle,"display idle");
        var aid=a.View().Id;
        var bid=b.View().Id;
        a.Run(new("displayStart","dual",bid));
        await Wait(()=>a.View().Hardware?.Phase=="check","trusted handoff reaches layout checks");
        a.Run(new("displayStop",a.View().Hardware.Token,bid));
        await Wait(Idle,"stop handoff");
        // Simulate native callbacks without opening either display adapter.
        async Task<string> Dual(){
            a.Run(new("displayStart","dual",bid));
            await Wait(()=>a.View().Hardware?.Phase=="check","dual preflight");
            string token=a.View().Hardware!.Token;
            a.Run(new("displayChecked",token,bid));
            await Wait(()=>b.View().Hardware?.Phase=="prepare","dual prepare");
            b.Run(new("displayReady",token,aid));
            await Wait(()=>a.View().Hardware?.Phase=="switch","DP ready");
            a.Run(new("displayActive",token,bid));
            await Wait(()=>b.View().Hardware?.Phase=="active","dual active");
            return token;
        }
        bool Returning(string token)=>nodes.All(n=>n.View().Hardware is {Mode:"dual",Phase:"returning"} h && h.Token==token);
        string prior="";
        foreach(var from in nodes){
            string token=await Dual();
            from.Run(new("displayStop",token,from.View().Online));
            Check(from.View().Hardware?.Phase=="returning","must not release DP on stop");
            await Wait(()=>Returning(token),"both adapters retain lease until HDMI check");
            b.Run(new("displayReturned",token,aid));
            a.Run(new("displayReturned",prior,bid));
            a.Run(new("displayStop",token,bid));
            await Task.Delay(250);
            Check(Returning(token),"stale or duplicate return");
            a.Run(new("displayReturned",token,bid));
            await Wait(Idle,"Mac readback releases DP");
            prior=token;
        }
        string failed=await Dual();
        b.Run(new("displayStop",failed,aid));
        await Wait(()=>Returning(failed),"return before failed readback");
        a.Run(new("displayError",failed,bid));
        await Wait(Idle,"failed HDMI still releases DP");
        string early=await Dual();
        a.Run(new("displayStop",early,bid));
        await Wait(()=>Returning(early),"return before local override");
        var release=b.View().ScreenMenu.Single(m=>m.Title=="立即结束等待");
        b.Run(new("screenShortcut",release.Key,aid));
        await Wait(Idle,"Windows can release locally");
        string timed=await Dual();
        a.Run(new("displayStop",timed,bid));
        await Wait(()=>Returning(timed),"return without native callback");
        b.Run(new("screenShortcut",release.Key,aid));
        Check(Returning(timed),"old release menu");
        await Task.Delay(4500);
        Check(Returning(timed),"release before deadline");
        await Wait(Idle,"timeout cannot strand Windows on DP");
        Console.WriteLine("PASS ordered dual return from both endpoints, stale and duplicate messages, failed readback, local release and timeout");
        string interrupted=await Dual();
        b.Run(new("displayStop",interrupted,aid));
        await Wait(()=>Returning(interrupted),"return before disconnect");
        a.Run(new("stop"));
        await Wait(()=>nodes.All(n=>n.View().Hardware==null),"disconnect releases both adapters");
        a.Run(new("connect","",bid));
        await Wait(Idle,"no return replay after reconnect");
        a.Run(new("displayReturned",interrupted,bid));
        Check(Idle(),"late HDMI callback");
        Console.WriteLine("PASS disconnect during return, reconnect without replay, late HDMI callback");
        a.Run(new("bindDisplay","panel|HDMI",bid));
        b.Run(new("bindDisplay","panel|DP",aid));
        await Wait(()=>nodes.All(n=>n.View().Handoff?.RemoteId.Length>0),"binding");
        a.Run(new("takeDisplay",a.View().Handoff.RemoteId,bid));
        await Wait(()=>a.View().Handoff?.Phase=="switch","trusted manual handoff");
        a.Run(new("cancelDisplay",a.View().Handoff.Token,bid));
        await Wait(Idle,"manual cancellation");
        b.Run(new("deny","接收显示交接",aid));
        a.Run(new("displayStart","dual",bid));
        await Wait(()=>b.View().Hardware?.Phase=="offer","revoked handoff requires consent");
        Console.WriteLine("PASS full trust keeps layout checks and manual guidance, revoke restores display approval");
    }

    public static async Task Run()
    {
        var root=Directory.CreateTempSubdirectory("DD-Trust-");
        try{
            await Displays(root);
            Link Make(int i){
                var node=new Link(Path.Combine(root.FullName,i.ToString()),IPAddress.Loopback,"Test",42291+i,42292-i,
                    sender:true,macPicture:true,samePicture:true);
                node.Run(new("screens",JsonSerializer.Serialize(new MonitorRect[]{new("panel",0,0,800,600)})));
                return node;
            }
            using var a=Make(0);
            using var b=Make(1);
            Link[] nodes=[a,b];
            async Task Pair(){
                foreach(var n in nodes)n.Run(new("add"));
                a.Run(new("pair","127.0.0.1"));
                await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"code");
            }
            bool Ready()=>nodes.All(n=>n.View() is {CanPicture:true,Board:not null,Picture:null});
            bool Full(Link n)=>n.View().Peers.Single().FullyTrusted;
            string Id(Link n)=>n.View().Online;
            await Pair();
            string old=a.View().Ticket;
            a.Run(new("pairAll","",old));
            b.Run(new("cancel","",b.View().Ticket));
            await Wait(()=>nodes.All(n=>n.View().Remaining==0),"cancel");
            Check(nodes.All(n=>n.View().Peers.Length==0),"partial pairing");
            await Pair();
            a.Run(new("pairAll","",old));
            Check(!a.View().Confirmed,"old ticket");
            a.Run(new("yes","",a.View().Ticket));
            b.Run(new("pairAll","",b.View().Ticket));
            await Wait(Ready,"ready");
            Check(!Full(a) && a.View().Peers.Single().Grants.Length==0 && Full(b),"independent legacy and full trust");
            var p=b.View().Peers.Single();
            Check(p.Grants.Distinct().Count()==12 && p.PadTrusted && p.SendFilesTrusted && p.SendGroupsTrusted &&
                !p.AutoInput && !p.AutoReverse && p.Sync.Length==0 && !b.View().Shared &&
                b.View().TransferFile==null && b.View().AutoReceive?.Single==null,"trust started sharing");
            Console.WriteLine("PASS rejected pairing, stale ticket, mixed consent, idle full trust");
            a.Run(new("trustDevice","","wrong"));
            Check(!Full(a),"wrong id");
            a.Run(new("trustDevice","",Id(a)));
            Check(Full(a) && !a.View().Shared && a.View().Wanted.Length==0,"upgrade");
            a.Run(new("watch","panel",Id(a)));
            await Wait(()=>b.View().Picture?.Live==true,"view without extra consent");
            b.Run(new("deny","发送屏幕画面",Id(b)));
            await Wait(Ready,"screen revocation");
            Check(!Full(b) && b.View().Peers.Single().SendFilesTrusted,"independent denial");
            b.Run(new("allow","发送屏幕画面",Id(b)));
            a.Run(new("watch","panel",Id(a)));
            await Wait(()=>b.View().Picture!=null,"prompt after revoke");
            Check(!b.View().Picture.Live,"stale scope");
            b.Run(new("closePicture",b.View().Picture.Token,Id(b)));
            await Wait(Ready,"dismiss");
            b.Run(new("deny","发送文件",Id(b)));
            b.Run(new("deny","接收显示交接",Id(b)));
            b.Run(new("deny","接收键鼠输入",Id(b)));
            b.Run(new("stop"));
            await Wait(()=>a.View().Online=="","stop");
            b.Run(new("connect","",a.View().Id));
            await Wait(Ready,"reconnect");
            Check(Full(a) && !Full(b) && b.View().Peers.Single() is {SendFilesTrusted:false,SendGroupsTrusted:false,PadTrusted:false},"reconnect");
            using var restored=new Link(Path.Combine(root.FullName,"1"),IPAddress.Loopback,"Test",0,0,initialSuspension:["test"]);
            using var kept=new Link(Path.Combine(root.FullName,"0"),IPAddress.Loopback,"Test",0,0,initialSuspension:["test"]);
            Check(Full(kept) && !Full(restored) && !restored.View().Peers.Single().Grants.Contains("接收显示交接"),"reload");
            Console.WriteLine("PASS explicit device upgrade, no repeated screen prompt, revocation, reconnect and profile reload");
        }finally{root.Delete(true);}
    }
}
