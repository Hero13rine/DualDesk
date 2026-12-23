using System.Net;
using System.Text;
using System.Text.Json;
using Devices;

// Companion to ApplicationPasteTrial.swift. Use the same ordered pipe messages
// as DeskLink, but no day-to-day profile, input adapter or general clipboard.
static class NativePaste
{
    public static async Task Run()
    {
        if(!Console.IsInputRedirected || !Console.IsOutputRedirected)throw new ArgumentException();
        var root=Directory.CreateTempSubdirectory("DualDeskPasteTrial-");
        try{
            using var source=new Link(Path.Combine(root.FullName,"source"),IPAddress.Loopback,"Source",38763,38764,receiver:new InputSink(_=>false));
            using var mac=new Link(Path.Combine(root.FullName,"mac"),IPAddress.Loopback,"Receiver",38764,38763,sender:true);
            var pair=new[]{source,mac};
            async Task Wait(Func<bool> check){
                for(int i=0;i<480;i++){ if(check())return;await Task.Delay(25); }
                throw new TimeoutException("synthetic file paste");
            }
            foreach(var n in pair)n.Run(new("add"));
            source.Run(new("pair","127.0.0.1"));
            await Wait(()=>mac.View().Code!="" && mac.View().Code==source.View().Code);
            foreach(var n in pair)n.Run(new("yes","",n.View().Ticket));
            await Wait(()=>pair.All(n=>n.View().FileClipboard!=null));
            source.Run(new("fileClipboard","send",mac.View().Id));
            mac.Run(new("fileClipboard","receive",source.View().Id));
            mac.Run(new("systemPaste","on",source.View().Id));
            await Wait(()=>source.View().FileClipboard?.Send.Length==64 && mac.View().FileClipboard?.Receive.Length==64);
            string file=Path.Combine(root.FullName,"验收 1.txt");
            File.WriteAllBytes(file,Enumerable.Repeat((byte)0x69,2*1024*1024+13).ToArray());
            Console.WriteLine(JsonSerializer.Serialize(mac.View()));
            mac.Receiving+=t=>Console.WriteLine(JsonSerializer.Serialize(t));
            mac.Received+=t=>{
                Console.WriteLine(JsonSerializer.Serialize(mac.View()));
                Console.WriteLine(JsonSerializer.Serialize(t));
            };
            source.Run(new("copy","发送文件",source.View().FileClipboard!.Send,Encoding.UTF8.GetBytes(file)));
            var line=await Console.In.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30));
            if(line==null || JsonSerializer.Deserialize<Command>(line) is not {Action:"pasteApplication"} cmd ||
                pair.Any(n=>n.View().TransferFile!=null))throw new InvalidOperationException();
            Console.WriteLine(JsonSerializer.Serialize(await mac.DeliverApplicationPaste(cmd)));
            await Wait(()=>pair.All(n=>n.View().TransferFile==null));
        }finally{root.Delete(true);}
    }
}
