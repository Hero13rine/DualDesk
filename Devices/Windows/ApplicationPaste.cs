using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using ComData=System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Devices;

// A query or a clipboard manager reading ahead is not a paste. Keep one
// short-lived edge of the paste chord only while an opted-in item is offered.
sealed class PasteGesture(bool held)
{
    long deadline=-1;
    public void Sample(bool vDown,long now,bool control=true,bool conflicting=false)
    {
        // Keep tracking V while other modifiers are released.
        if(conflicting)deadline=-1;
        else if(vDown && !held)deadline=control ? now+1200 : -1;
        held=vDown;
    }
    public bool Take(long now)
    {
        if(now>deadline)return false;
        deadline=-1;
        return true;
    }
}

// Explorer pulls through OLE on an STA of its own. Network waits here cannot
// block the dashboard, input release or cancellation in the tray.
sealed class ApplicationPaste(Link link) : IDisposable
{
    [DllImport("ole32.dll")] static extern int OleInitialize(IntPtr unused);
    [DllImport("ole32.dll")] static extern void OleUninitialize();
    [DllImport("ole32.dll")] static extern int OleSetClipboard([MarshalAs(UnmanagedType.Interface)] ComData data);
    [DllImport("ole32.dll")] static extern int OleIsCurrentClipboard([MarshalAs(UnmanagedType.Interface)] ComData data);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();

    readonly TaskCompletionSource<Dispatcher?> worker=new(TaskCreationOptions.RunContinuationsAsynchronously);
    Thread? thread;
    volatile bool closed;
    volatile string active="";
    volatile bool publishing;
    long ownSequence=-1;
    DispatcherTimer? monitor;

    static bool Down(int key)=>GetAsyncKeyState(key)<0;
    static void Sample(PasteGesture gesture)=>gesture.Sample(Down(0x56),Environment.TickCount64,Down(0x11),
        Down(0x10) || Down(0x12) || Down(0x5B) || Down(0x5C));
    public bool Publishing=>publishing;
    public bool Owns(uint sequence)=>Interlocked.Read(ref ownSequence)==sequence;

    void Start()
    {
        if(OleInitialize(IntPtr.Zero)<0){worker.TrySetResult(null);return;}
        try{
            var dispatcher=Dispatcher.CurrentDispatcher;
            worker.TrySetResult(dispatcher);
            if(!closed)Dispatcher.Run();
        }finally{OleUninitialize();}
    }

    public void Update(Snapshot state)
    {
        if(state.FileClipboard is not {Native:true,Incoming:{Entries:0} item} || active!=item.Token)active="";
    }

    public async void Publish(Snapshot s,uint expected)
    {
        if(closed || s.FileClipboard is not {Native:true,Incoming:{Entries:0} item})return;
        if(thread==null){
            thread=new Thread(Start){IsBackground=true,Name="DualDesk file clipboard"};
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        string device=s.Online;
        active=item.Token;
        var dispatcher=await worker.Task;
        if(closed || active!=item.Token)return;
        if(dispatcher==null){link.ApplicationPasteUnavailable(device,item.Token);return;}
        _=dispatcher.BeginInvoke(()=>{
            bool Current()=>!closed && active==item.Token && link.CanPasteIntoApplication(device,item.Token);
            if(!Current() || GetClipboardSequenceNumber()!=expected)return;
            var gesture=new PasteGesture(Down(0x56));
            var data=new VirtualFile(item.Name,item.Length,Current,()=>{
                Sample(gesture);
                if(!Current() || !gesture.Take(Environment.TickCount64))return null;
                return Fetch(link,device,item);
            });
            publishing=true;
            try{
                if(GetClipboardSequenceNumber()!=expected || !Current())return;
                if(OleSetClipboard(data)!=0 || OleIsCurrentClipboard(data)!=0){
                    link.ApplicationPasteUnavailable(device,item.Token);
                    return;
                }
                Interlocked.Exchange(ref ownSequence,GetClipboardSequenceNumber());
            }catch(COMException){link.ApplicationPasteUnavailable(device,item.Token);return;}
            finally{publishing=false;}
            monitor?.Stop();
            var watch=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(25)};
            watch.Tick+=(_,_)=>{
                if(!Current() || OleIsCurrentClipboard(data)!=0){
                    watch.Stop();
                    if(active==item.Token)active="";
                    return;
                }
                Sample(gesture);
            };
            monitor=watch;
            watch.Start();
        });
    }

    internal static byte[]? Fetch(Link link,string device,FileReference item)
    {
        if(!link.CanPasteIntoApplication(device,item.Token))return null;
        DirectoryInfo? scratch=null;
        string path="";
        try{
            scratch=Directory.CreateTempSubdirectory("DualDeskPaste-");
            path=Path.Combine(scratch.FullName,"content.bin");
            using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
            if(!link.PasteIntoApplication(device,item.Token,path,timeout.Token).GetAwaiter().GetResult() ||
               !link.CanPasteIntoApplication(device,item.Token))return null;
            return File.ReadAllBytes(path);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            link.ApplicationPasteUnavailable(device,item.Token);
            return null;
        }
        finally{
            try{
                if(path!="")File.Delete(path);
                scratch?.Delete();
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
        }
    }

    public void Dispose()
    {
        closed=true;
        active="";
        if(worker.Task.IsCompletedSuccessfully)worker.Task.Result?.BeginInvokeShutdown(DispatcherPriority.Send);
    }
}
