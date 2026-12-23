using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Threading.Tasks;
using System.Windows.Threading;
using Pixel=System.Drawing.Point;

namespace Devices;

// Only the source participates in the OS drag loop. The destination displays
// a local, non-activating guide and validates its own folder on every release.
sealed class DesktopFileDrag:IDisposable
{
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Pixel p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    readonly Link link;
    readonly DispatcherTimer timer=new(DispatcherPriority.Input){Interval=TimeSpan.FromMilliseconds(12)};
    readonly List<FileDragOverlay> gates=new();
    FileDragOverlay? active,guide,marker;
    readonly WindowDrop window=new();
    bool compact,busy;
    MonitorRect? screen;
    DragCapture? capture;
    string session="",peer="",incoming="";
    FileDragState? state;
    bool wasDown,blocked,returning;
    Pixel press;
    IntPtr owner;
    internal sealed record Target(int Step,bool Released,string Path,bool Direct=false);
    internal static Target CardTarget(DragView view,MonitorRect screen,double scale,string folder)
    {
        bool hit=view.Point.Screen==screen.Key && DragArea.Card(screen,scale).Contains(view.Point.X,view.Point.Y);
        return new(view.Step,view.Released,hit?folder:"");
    }
    Target? approval;

    static bool Held(int key)=>GetAsyncKeyState(key)<0;
    static bool ExtraButton=>Held(2)||Held(4)||Held(5)||Held(6);
    static bool Modifier=>Held(16)||Held(17)||Held(18)||Held(91)||Held(92);
    static bool OtherKey(){
        for(int code=2;code<255;code++)if(Held(code))return true;
        return false;
    }
    bool Safe=>owner!=IntPtr.Zero && GetForegroundWindow()==owner && !Modifier && !ExtraButton && !Held(27);
    DragContact Contact(bool verifyDesktop=false)=>new(Environment.TickCount64,Held(1),Safe,
        !verifyDesktop || DesktopSession.Available());
    public bool Occupied=>capture!=null || incoming!="";
    public DesktopFileDrag(Link link)
    {
        this.link=link;
        timer.Tick+=(_,_)=>{try{Poll();}catch(Exception e)when(WindowError(e)){Stop(true);}};
    }
    static bool WindowError(Exception e)=>e is InvalidOperationException or ExternalException or
        System.ComponentModel.Win32Exception or ArgumentException or NotSupportedException;

    public void Update(Snapshot data)
    {
        if(!data.Shared || data.InputSession=="" || data.FileDrag is not {Supported:true} next){Stop(true);return;}
        if(session!=data.InputSession){Stop(true);session=data.InputSession;}
        peer=data.DeviceTitle();
        state=next;
        if(capture==null && !Held(1))blocked=false;
        returning=data.Across && next.ReturnEnabled;
        if(capture is {Tracking:true} source){
            source.Gesture.FinishAtPointer=next.RemotePointer && next.Batch?.Scanning!=true;
            source.Observe(next.Outgoing,next.Send && next.RemoteReceive && data.TransferFile==null,Contact());
            Reconcile();
        }else if(!next.CanStart && capture==null)ClearGates();
        try{Receive(next,data.Monitors);}
        catch(Exception e)when(WindowError(e)){
            if(next.Incoming!=null)link.Run(new("dragCancel",next.Incoming.File.Token,session));
            ClearGuide();
        }
        timer.IsEnabled=capture!=null || next.Incoming!=null || gates.Count>0 || CanWatch && Held(1);
    }
    // Idle sessions already sample the pointer for screen crossing. Reuse
    // that tick until a press, then keep the independent native drop guard.
    bool CanWatch=>state is {CanStart:true,Routes:{Length:>0}};
    public void CheckPress()
    {
        if(!timer.IsEnabled && CanWatch && Held(1))timer.Start();
    }
    void Respond(Target? target)
    {
        if(target==null || target==approval || incoming=="")return;
        if(target.Released && !DesktopSession.Available()){
            link.Run(new("dragCancel",incoming,session));
            ClearGuide();
            return;
        }
        approval=target;
        link.Run(new("dragTarget",incoming,session,JsonSerializer.SerializeToUtf8Bytes(target)));
    }
    void Receive(FileDragState next,MonitorRect[] monitors)
    {
        if(next.Incoming is not {} view || !next.AtPointer && next.Folder==""){ClearGuide();return;}
        var local=monitors.FirstOrDefault(r=>r.Key==view.Point.Screen);
        if(local==null || local.W<260 || local.H<160)throw new InvalidOperationException();
        if(incoming!=view.File.Token || guide==null || local!=screen || compact!=next.Direct){
            ClearGuide();
            if(!DesktopSession.Available())throw new InvalidOperationException();
            incoming=view.File.Token;
            screen=local;
            guide=new(null);
            compact=next.Direct;
            if(next.AtPointer){
                if(!guide.Place(DragDrawing.Follow(local,1,view.Point)))throw new InvalidOperationException();
            }else if(compact){
                if(!guide.Place(DragArea.Card(local,1)) || !guide.Place(DragArea.Card(local,guide.Scale)))
                    throw new InvalidOperationException();
            }else if(!guide.Cover(local))throw new InvalidOperationException();
        }
        double scale=guide.Scale;
        if(!guide.IsVisible || local.W/scale<260 || local.H/scale<160)throw new InvalidOperationException();
        if(next.AtPointer && !guide.Place(DragDrawing.Follow(local,scale,view.Point)))throw new InvalidOperationException();
        var card=CardTarget(view,local,scale,next.Folder);
        var answer=window.Update(session,view,next.Folder,compact,card,Environment.TickCount64);
        if(window.OutsideCard){
            // Neither of our windows may obscure the pixel being queried.
            marker??=new(null);
            var box=DragDrawing.ArrowBounds(local,scale,view.Point);
            if(!marker.Place(box))throw new InvalidOperationException();
        }else marker?.Hide();
        Redraw();
        Respond(answer);
        Probe();
    }
    void Redraw()
    {
        if(guide==null || screen==null || state?.Incoming is not {} view)return;
        guide.Surface.Receiver(view,screen,guide.Scale,state.Folder,compact ? window:null);
        if(window.OutsideCard && marker!=null)
            marker.Surface.Arrow(DragDrawing.ArrowBounds(screen,guide.Scale,view.Point),view.Point,
                view.Ready && view.Confirmed && window.Path!=null);
    }
    void Probe()
    {
        if(!window.OutsideCard || state?.Incoming is not {} view)return;
        long now=Environment.TickCount64;
        if(window.Expire(now,view.Ready) is {} expired){
            Redraw();
            Respond(expired);
        }else if(!busy && window.Next(now) is {} ticket)Locate(ticket);
    }
    async void Locate(WindowDrop.Ticket ticket)
    {
        // One outstanding MTA lookup, even if a Shell extension hangs.
        busy=true;
        WindowDrop.Place? result;
        try{result=await Task.Run(()=>ExplorerDrop.Locate(ticket));}
        finally{busy=false;}
        if(window.Resolve(ticket,result,Environment.TickCount64) is not {} answer)return;
        Redraw();
        Respond(answer);
    }
    void ClearGuide()
    {
        window.Clear();
        marker?.Close();
        marker=null;
        guide?.Close();
        guide=null;
        screen=null;
        incoming="";
        approval=null;
    }

    void Poll()
    {
        if(capture!=null){
            capture.Tick(Contact(true));
            Reconcile();
            if(state==null && capture==null)timer.Stop();
        }
        if(incoming!="" && (Held(27) || !DesktopSession.Available())){
            link.Run(new("dragCancel",incoming,session));
            ClearGuide();
            return;
        }
        if(incoming!=""){Probe();return;}
        if(capture!=null)return;
        if(!Held(1)){
            if(wasDown || gates.Count>0)ClearGates();
            blocked=wasDown=false;
            timer.Stop();
            return;
        }
        if(blocked || state is not {CanStart:true,Routes:{Length:>0} routes})return;
        if(ExtraButton || Modifier || Held(27) || !GetCursorPos(out var p)){
            ClearGates();
            blocked=true;
            return;
        }
        if(!wasDown){press=p;wasDown=true;}
        // A remote left press is not yet a drag either. A first sample at
        // the seam can still prepare a native target for a fast crossing.
        if(gates.Count>0 || !PrepareGates(press,p,routes))return;
        if(!DesktopSession.Available())return;
        foreach(var seam in routes){
            if(seam.From.W<260 || seam.From.H<160)continue;
            var gate=new FileDragOverlay(seam);
            gates.Add(gate);
            gate.Surface.IsHitTestVisible=false;
            gate.PreviewDragEnter+=Enter;
            gate.PreviewDragOver+=Over;
            gate.PreviewDrop+=Drop;
            gate.PreviewDragLeave+=Leave;
            if(!gate.Place(seam.Gate)){ClearGates();blocked=true;break;}
        }
    }
    internal static bool PrepareGates(Pixel press,Pixel current,DragSeam[] routes)=>
        Math.Abs(press.X-current.X)+Math.Abs(press.Y-current.Y)>5 ||
        routes.Any(r=>r.Gate.Contains(current.X,current.Y));

    void Enter(object sender,DragEventArgs e)
    {
        e.Handled=true;
        e.Effects=DragDropEffects.None;
        try {
            if(active==sender){Over(sender,e);return;}
            if(sender is not FileDragOverlay {Seam:{} seam} gate)return;
            string key=session;
            var origin=GetForegroundWindow();
            bool CanEnter()=>!blocked && capture==null && session==key && origin!=IntPtr.Zero &&
                origin==GetForegroundWindow() && Held(1) && !OtherKey() && DesktopSession.Available() &&
                state is {CanStart:true} && state.Routes?.Contains(seam)==true && gates.Contains(gate);
            // Reading delayed Shell data may dispatch other desktop messages.
            if(!GetCursorPos(out var p) || !seam.AtEdge(p.X,p.Y) || !CanEnter() ||
                FileDragGesture.Read(e.Data,e.AllowedEffects,state?.Batch?.Ready==true) is not {} selection ||
                !CanEnter() || selection.Batch && state?.Batch?.Ready!=true ||
                !GetCursorPos(out p) || !seam.AtEdge(p.X,p.Y))return;
            owner=origin;
            var gesture=new FileDragGesture(seam,p.X,p.Y,key,selection,link.Run){Returning=returning};
            gesture.FinishAtPointer=state?.RemotePointer==true;
            capture=new DragCapture(gesture,Environment.TickCount64);
            active=gate;
            foreach(var item in gates)if(item!=gate)item.Hide();
            Title();
            // A Mac-controlled drag stays on its original drop strip.
            // The Mac supplies the return position through the shared link.
            if(!gesture.Returning && !gate.Cover(seam.From) || !Safe || !Held(1) || !DesktopSession.Available() ||
                !gesture.Returning && !SetCursorPos(gesture.Anchor.X,gesture.Anchor.Y)){Abort();return;}
            if(active!=gate || capture?.Gesture!=gesture || !capture.Tracking)return;
            gesture.Begin();
            e.Effects=DragDropEffects.Copy;
        }catch(Exception ex)when(WindowError(ex)){Abort();}
    }
    void Title()
    {
        if(capture==null || active==null)return;
        if(capture.Gesture.Returning){
            active.Surface.ReturnBand(capture.Ready);
            return;
        }
        active.Surface.Source(capture.Ready?"松开鼠标复制到 "+peer+"   ·   Esc 取消":
            state?.Batch?.Scanning==true ? "正在核对所选项目，请继续按住鼠标   ·   Esc 取消":
            "移到 "+peer+" 的接收位置   ·   Esc 取消",capture.Ready);
    }
    void Over(object sender,DragEventArgs e)
    {
        e.Handled=true;
        e.Effects=DragDropEffects.None;
        if(active==null){Enter(sender,e);return;}
        if(active!=sender || capture==null)return;
        if(!GetCursorPos(out var p) || !e.AllowedEffects.HasFlag(DragDropEffects.Copy)){Abort();return;}
        if(capture.Gesture.Returning){
            if(Safe)e.Effects=DragDropEffects.Copy;
            else Abort();
            return;
        }
        if(capture.Move(p.X,p.Y,Contact()))e.Effects=DragDropEffects.Copy;
        Reconcile();
    }
    void Leave(object sender,DragEventArgs e)
    {
        e.Handled=true;
        if(active==sender)Abort();
    }
    void Drop(object sender,DragEventArgs e)
    {
        e.Handled=true;
        e.Effects=DragDropEffects.None;
        if(active!=sender || capture is not {} source)return;
        if(!Safe || !DesktopSession.Available()){Abort();return;}
        var choice=FileDragGesture.Read(e.Data,e.AllowedEffects,state?.Batch?.Ready==true);
        // A Shell provider may have pumped messages while yielding the data.
        if(capture!=source)return;
        if(!GetCursorPos(out var p)){Abort();return;}
        if(source.Gesture.Returning && active?.Seam?.Gate.Contains(p.X,p.Y)!=true){Abort();return;}
        var point=source.Gesture.Returning ? source.Gesture.Anchor:new Offset(p.X,p.Y);
        if(source.Drop(point.X,point.Y,choice,Contact(true)))e.Effects=DragDropEffects.Copy;
        Reconcile();
    }
    void Abort()
    {
        if(capture is not {Tracking:true} source)return;
        source.Cancel(Contact(true));
        Reconcile();
    }
    void Reconcile()
    {
        if(capture is not {} source)return;
        if(source.Tracking){Title();return;}
        blocked=Held(1);
        if(active is {} gate){
            active=null;
            if(source.Gesture.Returning)gate.Surface.ReturnBand(null);
            else if(source.Shielding)gate.Surface.Source("拖放已取消，松开鼠标返回本机",false);
            if(!source.Gesture.Returning && source.ReturnHome && Safe && DesktopSession.Available()){
                var home=source.Gesture.Home;
                SetCursorPos(home.X,home.Y);
            }
            owner=IntPtr.Zero;
        }
        if(!source.Shielding)ClearGates();
    }
    void ClearGates()
    {
        active=null;
        capture=null;
        owner=IntPtr.Zero;
        foreach(var gate in gates){
            gate.PreviewDragEnter-=Enter;
            gate.PreviewDragOver-=Over;
            gate.PreviewDrop-=Drop;
            gate.PreviewDragLeave-=Leave;
            gate.Close();
        }
        gates.Clear();
    }
    void Stop(bool protect=false)
    {
        // Keep a canceled drop shield only until the physical release, and
        // remove it immediately on a locked or disconnected desktop.
        Abort();
        if(!protect || capture?.Shielding!=true || !DesktopSession.Available()){
            timer.Stop();
            ClearGates();
        }
        ClearGuide();
        state=null;
        session="";
        wasDown=false;
        blocked=true;
    }
    public void Dispose()=>Stop();
}
