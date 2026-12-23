using Devices;
using System.Net;
using System.Text;
using System.Text.Json;

static class ReceiveFolderTests
{
    static async Task Wait(Func<bool> ready,string stage)
    {
        for(int i=0;i<750;i++){
            if(ready())return;
            await Task.Delay(20);
        }
        throw new TimeoutException(stage);
    }
    static void Check(bool ok,string stage){if(!ok)throw new InvalidDataException(stage);}

    internal static async Task Run()
    {
        var root=Directory.CreateTempSubdirectory("DualDeskFolders-");
        try{await Clients(root);}
        finally{root.Delete(true);}
    }

    static async Task Clients(DirectoryInfo root)
    {
        string Folder(string name)=>LocalEntry.Canonical(root.CreateSubdirectory(name).FullName);
        string first=Folder("单文件"),next=Folder("替换 目录"),groups=Folder("批量"),other=Folder("其他位置");
        string profile=Folder("profile"),source=Folder("资料");
        string file=Path.Combine(source,"sample.txt");
        File.WriteAllText(file,"test");
        Peer Saved()=>JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(Path.Combine(profile,"devices.json"))).Peers.Single();
        using var a=new Link(Folder("sender"),IPAddress.Loopback,"A",42183,42184,sender:true);
        Link Receiver()=>new Link(profile,IPAddress.Loopback,"B",42184,42183,receiver:new InputSink(_=>true));
        var b=Receiver();
        try{
            string aid=a.View().Id,bid=b.View().Id;
            ReceiveFolders Settings()=>b.View().AutoReceive;
            bool Ready()=>Settings()!=null && a.View().FileClipboard?.Groups==true && b.View().FileClipboard?.Groups==true;
            bool Idle()=>a.View().TransferFile==null && b.View().TransferFile==null;
            void Set(string action,string path=null,string token=null)=>b.Run(new(action,token ?? Settings().Token,aid,
                path==null ? null:Encoding.UTF8.GetBytes(path)));
            void Send(bool group=false){
                if(group)a.Run(new("offerGroup","",bid,JsonSerializer.SerializeToUtf8Bytes(new[]{source})));
                else a.Run(new("offerFile",file,bid));
            }
            foreach(var n in new[]{a,b})n.Run(new("add"));
            a.Run(new("pair","127.0.0.1"));
            await Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
            foreach(var n in new[]{a,b})n.Run(new("yes","",n.View().Ticket));
            await Wait(Ready,"ready");
            var initial=Settings();
            b.Run(new("setSingleFolder",initial.Token,bid,Encoding.UTF8.GetBytes(first)));
            Set("setSingleFolder",Folder(".hidden"));
            Set("setGroupFolder",file);
            Check(Settings().Single==null && Settings().Group==null && Settings().Notice!="" &&
                !b.View().Peers.Single().Grants.Contains("接收文件"),"invalid folder granted");
            Send();
            await Wait(()=>b.View().TransferFile?.Phase=="wait","first confirmation");
            Set("setSingleFolder",first);
            Check(Settings().Single==null,"changed during pending offer");
            b.Run(new("cancelFile",b.View().TransferFile.Token,aid));
            await Wait(Idle,"reject");
            Check(!Directory.EnumerateFileSystemEntries(first).Any(),"refusal wrote data");
            Console.WriteLine("PASS wrong device, invalid paths, pending offer and first refusal grant no folder");

            Set("setSingleFolder",first);
            Set("setGroupFolder",other,initial.Token);
            Check(Settings().Single==first && Settings().Group==null && b.View().FileClipboard.Paste==false &&
                a.View().AutoReceive.Single==null,"single scope");
            Send();
            await Wait(()=>Idle() && File.Exists(Path.Combine(first,"sample.txt")),"preselected file");
            Set("setSingleFolder",next);
            Set("setSingleFolder",Path.Combine(root.FullName,"missing"));
            Check(Settings().Single==next && Settings().Notice!="","failed replacement");
            Set("setGroupFolder",groups);
            var prior=Settings();
            Check(prior.Group==groups && prior.Single==next && prior.Notice=="","folder selection");
            b.Dispose();
            await Wait(()=>a.View().Online=="","disconnect");
            b=Receiver();
            await Wait(Ready,"reconnect");
            Set("setSingleFolder",other,prior.Token);
            Check(Settings().Single==next && Settings().Group==groups && Idle(),"restart or late picker");
            File.WriteAllText(Path.Combine(next,"sample.txt"),"original");
            Send();
            await Wait(()=>Idle() && File.Exists(Path.Combine(next,"sample (1).txt")),"file after restart");
            Check(File.ReadAllText(Path.Combine(next,"sample.txt"))=="original" &&
                File.ReadAllText(Path.Combine(next,"sample (1).txt"))=="test" &&
                Directory.GetFiles(first).Length==1,"collision or old folder");
            Console.WriteLine("PASS preselection, replacement, restart and stale picker preserve independent folders and existing files");

            b.Run(new("fileClipboard","receive",aid));
            b.Run(new("systemPaste","on",aid));
            var before=Saved();
            Set("clearSingleFolder");
            Check(before.PasteFiles && before.SystemPaste && Saved().PasteFiles && Saved().SystemPaste &&
                Saved().ReceiveFolder==null && Settings().Group==groups,"clear single scope");
            Send(true);
            await Wait(()=>Idle() && File.Exists(Path.Combine(groups,"资料","sample.txt")),"automatic group");
            Set("setGroupFolder",other);
            Send(true);
            await Wait(()=>Idle() && File.Exists(Path.Combine(other,"资料","sample.txt")),"changed group");
            Send();
            await Wait(()=>b.View().TransferFile?.Phase=="wait","single reapproval");
            var pending=Settings();
            b.Run(new("acceptFile",b.View().TransferFile.Token,aid,Encoding.UTF8.GetBytes(Path.Combine(first,"accepted.txt"))));
            await Wait(Idle,"accepted again");
            Set("clearSingleFolder",token:pending.Token);
            Check(Settings().Single==first,"stale clear after manual approval");
            Set("clearGroupFolder");
            Send(true);
            await Wait(()=>b.View().TransferFile?.Phase=="wait","group reapproval");
            b.Run(new("cancelFile",b.View().TransferFile.Token,aid));
            await Wait(Idle,"cancel batch");
            Check(Settings().Group==null && Settings().Single==first && Saved().SystemPaste,"clear group scope");
            Console.WriteLine("PASS reset asks again only for selected kind and preserves native paste settings");

            var old=Settings();
            b.Run(new("deny","接收文件",aid));
            Set("setGroupFolder",groups,old.Token);
            Check(Settings().Single==null && Settings().Group==null && !Saved().Grants.Contains("接收文件"),"late picker after deny");
            b.Run(new("stop"));
            b.Run(new("setSingleFolder",old.Token,aid,Encoding.UTF8.GetBytes(first)));
            Check(Settings()==null && Saved().ReceiveFolder==null,"offline mutation");
            Console.WriteLine("PASS revocation and disconnect invalidate pending folder commands");
        }finally{b.Dispose();}
    }
}
