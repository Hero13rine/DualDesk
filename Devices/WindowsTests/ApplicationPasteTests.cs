using Devices;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

static class ApplicationPasteTests
{
    [DllImport("shell32.dll",ExactSpelling=true)]
    static extern int SHCreateDataObject(IntPtr folder,uint count,IntPtr items,IDataObject inner,
        in Guid iid,out IDataObject result);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);

    static void Check(bool valid,string message){if(!valid)throw new Exception(message);}
    static void Wait(Func<bool> check,string message)
    {
        var start=Stopwatch.StartNew();
        while(!check()){
            if(start.Elapsed.TotalSeconds>15)throw new Exception(message);
            Thread.Sleep(20);
        }
    }

    public static void Run()
    {
        var gate=new PasteGesture(true);
        gate.Sample(true,10);
        Check(!gate.Take(10),"held before offer");
        gate.Sample(false,20);
        gate.Sample(true,30);
        Check(!gate.Take(1231),"expired gesture");
        gate.Sample(false,1300);
        gate.Sample(true,1400);
        Check(gate.Take(1500) && !gate.Take(1501),"gesture reused");
        gate.Sample(true,1520);
        Check(!gate.Take(1520),"held twice");
        gate.Sample(false,1530);
        gate.Sample(true,1540,conflicting:true);
        gate.Sample(true,1550);
        Check(!gate.Take(1550),"modified shortcut became paste");
        gate.Sample(false,1560);
        gate.Sample(true,1570,control:false);
        gate.Sample(true,1580);
        Check(!gate.Take(1580),"held V became paste");
        gate.Sample(false,1590);
        gate.Sample(true,1600);
        gate.Sample(false,1610,conflicting:true);
        Check(!gate.Take(1620),"conflicting chord did not disarm");
        gate.Sample(true,1630);
        gate.Sample(false,1640,control:false);
        Check(gate.Take(1650),"quick normal tap was lost");
        Console.WriteLine("PASS modified shortcuts and changing modifiers with V held cannot fetch");
        Console.WriteLine("PASS paste gesture is fresh and single use, no real keyboard access");

        var root=Directory.CreateTempSubdirectory("DualDeskApplication-");
        try{
            using var a=new Link(Path.Combine(root.FullName,"a"),IPAddress.Loopback,"Source",38769,38770,sender:true);
            using var b=new Link(Path.Combine(root.FullName,"b"),IPAddress.Loopback,"Destination",38770,38769,receiver:new InputSink(_=>false));
            var aid=a.View().Id;
            var bid=b.View().Id;
            a.Run(new("add"));b.Run(new("add"));a.Run(new("pair","127.0.0.1"));
            Wait(()=>a.View().Code!="" && a.View().Code==b.View().Code,"pair");
            a.Run(new("yes","",a.View().Ticket));b.Run(new("yes","",b.View().Ticket));
            Wait(()=>a.View().FileClipboard!=null && b.View().FileClipboard!=null,"availability");
            a.Run(new("fileClipboard","send",bid));b.Run(new("fileClipboard","receive",aid));
            Wait(()=>a.View().FileClipboard!.Send!="","direction");
            string source=Path.Combine(root.FullName,"跨机合成 #1.txt");
            var payload=new byte[2*1024*1024+13];
            new Random(36).NextBytes(payload);
            File.WriteAllBytes(source,payload);
            a.Run(new("copy","发送文件",a.View().FileClipboard!.Send,Encoding.UTF8.GetBytes(source)));
            Wait(()=>b.View().FileClipboard!.Incoming!=null,"file offer");
            var item=b.View().FileClipboard!.Incoming!;
            Check(ApplicationPaste.Fetch(b,aid,item)==null,"implicit native transfer");
            b.Run(new("systemPaste","on",aid));
            Check(b.CanPasteIntoApplication(aid,item.Token),"activation");
            int requests=0;
            var gesture=new PasteGesture(false);
            var inner=new VirtualFile(item.Name,item.Length,()=>b.CanPasteIntoApplication(aid,item.Token),()=>{
                if(!gesture.Take(200))return null;
                requests++;
                return ApplicationPaste.Fetch(b,aid,item);
            });
            var iid=typeof(IDataObject).GUID;
            Marshal.ThrowExceptionForHR(SHCreateDataObject(IntPtr.Zero,0,IntPtr.Zero,inner,in iid,out var shell));
            try {
                var entries=new FORMATETC[2];
                Check(inner.EnumFormatEtc(DATADIR.DATADIR_GET).Next(2,entries,new int[1])==0,"enum");
                Check(shell.QueryGetData(ref entries[0])==0 && shell.QueryGetData(ref entries[1])==0,"shell negotiation");
                shell.GetData(ref entries[0],out var descriptor);
                ReleaseStgMedium(ref descriptor);
                bool refused=false;
                try{
                    shell.GetData(ref entries[1],out var unsolicited);
                    ReleaseStgMedium(ref unsolicited);
                }catch(COMException){refused=true;}
                Check(refused && requests==0 && a.View().TransferFile==null && b.View().TransferFile==null,"prefetch");
                Console.WriteLine("PASS Shell enumeration, descriptor and unsolicited content request start no transfer");
                gesture.Sample(true,150);
                shell.GetData(ref entries[1],out var data);
                try{
                    Check(requests==1 && data.tymed==TYMED.TYMED_ISTREAM,"content");
                    var stream=(IStream)Marshal.GetObjectForIUnknown(data.unionmember);
                    try {
                        stream.Stat(out var meta,1);
                        byte[] bytes=new byte[payload.Length];
                        stream.Read(bytes,bytes.Length,IntPtr.Zero);
                        Check(meta.cbSize==payload.Length && bytes.SequenceEqual(payload),"corrupt data");
                    }finally{Marshal.FinalReleaseComObject(stream);}
                }finally{ReleaseStgMedium(ref data);}
                Console.WriteLine("PASS Shell virtual file read 2097165 bytes from verified F02 loopback after synthetic gesture");
                Wait(()=>a.View().TransferFile==null,"confirmation");
                b.Run(new("systemPaste","off",aid));
                Check(inner.QueryGetData(ref entries[1])!=0 && b.View().FileClipboard!.Paste,"native-only stop");
            }finally{Marshal.FinalReleaseComObject(shell);}
            Console.WriteLine("PASS stopping system paste invalidates the virtual file and preserves panel paste");
        }finally{root.Delete(true);}
    }
}
