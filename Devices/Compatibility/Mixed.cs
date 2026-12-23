extern alias old;
using System.Net;
using Devices;
using V1=old::Devices;

static async Task Wait(Func<bool> check)
{
    for(int i=0;i<160;i++)
    {
        if(check()) return;
        await Task.Delay(50);
    }
    throw new Exception("mixed preview timeout");
}

foreach(bool same in new[]{false,true})
foreach(bool oldMac in new[]{true,false})
{
    var root=Directory.CreateTempSubdirectory();
    try
    {
        using var one=new V1.Link(Path.Combine(root.FullName,"old"),IPAddress.Loopback,"old",49721,49722,
            sender:oldMac,receiver:oldMac ? null : new V1.InputSink(_=>true){Desktop=()=>(1280,800)});
        bool newMac=same ? oldMac : !oldMac;
        using var two=new Link(Path.Combine(root.FullName,"new"),IPAddress.Loopback,"new",49722,49721,
            sender:newMac,macPicture:true,samePicture:true,receiver:!newMac ? new InputSink(_=>true){Desktop=()=>(1280,800)} : null,
            capture:_=>throw new Exception("old client triggered capture"));
        const string screen="""[{"Key":"one","X":0,"Y":0,"W":1280,"H":800}]""";
        one.Run(new("screens",screen));
        two.Run(new("screens",screen));
        one.Run(new("add"));
        two.Run(new("add"));
        if(oldMac) one.Run(new("pair","127.0.0.1"));
        else two.Run(new("pair","127.0.0.1"));
        await Wait(()=>one.View().Code!="" && one.View().Code==two.View().Code);
        one.Run(new("yes","",one.View().Ticket));
        two.Run(new("yes","",two.View().Ticket));
        await Wait(()=>one.View().CanShare==!same && two.View().CanShare==!same && one.View().Board!=null && two.View().Board!=null);
        if(two.View().CanPicture || two.View().CanFiles || two.View().AutoReceive!=null || two.View().Handoff!=null)
            throw new Exception("advertised unsupported features");
        foreach(var kind in new[]{"文本","图片"})
        {
            one.Run(new("clipKind",kind,two.View().Id,[1]));
            two.Run(new("clipKind",kind,one.View().Id,[1]));
        }
        await Wait(()=>one.View().Sharing.Count==4 && two.View().Sharing.Count==4);
        bool received=false;
        one.Received+=item=>received=item.Data.SequenceEqual(new byte[]{1,2,3});
        two.Run(new("copy","发送文本",two.View().Sharing["发送文本"],[1,2,3]));
        await Wait(()=>received);
        byte[] image=new byte[128*1024+17];
        new Random(33).NextBytes(image);
        int images=0;
        one.Received+=item=>{if(item.Direction=="接收图片" && image.SequenceEqual(item.Data))Interlocked.Increment(ref images);};
        two.Received+=item=>{if(item.Direction=="接收图片" && image.SequenceEqual(item.Data))Interlocked.Increment(ref images);};
        one.Run(new("copy","发送图片",one.View().Sharing["发送图片"],image));
        await Wait(()=>images==1);
        two.Run(new("copy","发送图片",two.View().Sharing["发送图片"],image));
        await Wait(()=>images==2);
        Console.WriteLine("PASS preview.1 bidirectional contiguous image fallback");
        if(same)
        {
            two.Run(new("shareKeys","",one.View().Id));
            if(two.View().Shared || two.View().InputWanted || two.View().ReverseAvailable)
                throw new Exception("legacy same-platform input");
            Console.WriteLine("PASS preview.1 "+(oldMac?"Mac":"Windows")+" same-platform TLS and clipboard only");
            continue;
        }
        one.Run(new("shareKeys","",two.View().Id));
        two.Run(new("shareKeys","",one.View().Id));
        await Wait(()=>one.View().Shared && two.View().Shared);
        one.Run(new("stopKeys","",two.View().Id));
        await Wait(()=>!two.View().Shared && two.View().Sharing.Count==4);
        Console.WriteLine("PASS preview.1 "+(oldMac?"Mac":"Windows")+" mixed TLS, clipboard, input and capability fallback");
    }
    finally { root.Delete(true); }
}
