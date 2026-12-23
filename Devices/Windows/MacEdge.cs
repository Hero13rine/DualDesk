using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Devices;

// Waiting for a seam only needs the local pointer position. Both hooks exist
// exclusively during an authorized crossing, on the dispatcher message loop.
sealed class MacEdge : IDisposable
{
    delegate IntPtr Hook(int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll",SetLastError=true)] static extern IntPtr SetWindowsHookExW(int type,Hook callback,IntPtr module,uint thread);
    [DllImport("kernel32.dll")] static extern IntPtr GetModuleHandleW(IntPtr name);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr handle);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hook,int code,IntPtr message,IntPtr data);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
    [DllImport("user32.dll")] static extern bool GetClipCursor(out Rect r);

    readonly Link link;
    readonly DispatcherTimer poll=new(DispatcherPriority.Input) { Interval=TimeSpan.FromMilliseconds(10) };
    readonly CursorParking parking=new();
    readonly Hook mouse,keyboard;
    readonly HashSet<int> held=new();
    PointerSample previous;
    Point anchor;
    IntPtr mouseHandle,keyHandle;
    SeamTravel? travel;
    string token="",peer="",request="";
    long nextPulse,quietUntil;
    bool away,shared;

    public Func<bool>? InPicture {get;set;}
    public Action? CheckFilePress {get;set;}
    public MacEdge(Link service)
    {
        link=service;
        mouse=Mouse;
        keyboard=Keyboard;
        poll.Tick+=(_,_)=>Tick();
    }
    public void Update(Snapshot s)
    {
        var next=s.MacEdge ? s.ReverseToken : "";
        if(next==token) return;
        Reset();
        if(next=="" || s.Board==null) return;
        shared=s.Shared;
        token=next;
        peer=s.Online;
        request=s.ReverseRequest;
        travel=new(s.Board);
        var revision=RemoteInput.MoveRevision;
        if(!GetCursorPos(out var p)) { Cancel(); return; }
        previous=new(p,revision);
        quietUntil=Environment.TickCount64+250;
        nextPulse=0;
        poll.Start();
    }
    static bool Busy(Point p)
    {
        for(int k=1;k<255;k++) if(GetAsyncKeyState(k)<0) return true;
        var v=Forms.SystemInformation.VirtualScreen;
        if(!GetClipCursor(out var clip) || clip.Left>v.Left || clip.Top>v.Top ||
            clip.Right<v.Right || clip.Bottom<v.Bottom) return true;
        var window=GetForegroundWindow();
        if(window==IntPtr.Zero) return true;
        if(window==GetShellWindow()) return false;
        if(!GetWindowRect(window,out var r)) return true;
        var screen=Forms.Screen.FromPoint(p).Bounds;
        // Maximized applications normally leave the taskbar visible.
        return r.Left<=screen.Left && r.Top<=screen.Top && r.Right>=screen.Right &&
            r.Bottom>=screen.Bottom && (!IsZoomed(window) || r.Right==screen.Right);
    }
    void Tick()
    {
        long now=Environment.TickCount64;
        if(now>=nextPulse)
        {
            if(link.View().ReverseToken!=token) { Reset(); return; }
            link.Run(new("macInput","pulse",token));
            nextPulse=now+180;
        }
        var revision=RemoteInput.MoveRevision;
        if(!GetCursorPos(out var p)) { Cancel(); return; }
        if(away)
        {
            // A lost hook, secure desktop or another pointer owner must fail locally.
            if(p!=anchor) Cancel(2);
            return;
        }
        CheckFilePress?.Invoke();
        var old=previous;
        previous=new(p,revision);
        if(InPicture?.Invoke()==true) { quietUntil=now+250;return; }
        if(p==old.Position || now<quietUntil || travel==null) return;
        var b=Forms.Screen.FromPoint(p).Bounds;
        if(p.X!=b.Left && p.X!=b.Right-1 && p.Y!=b.Top && p.Y!=b.Bottom-1) return;
        if(!b.Contains(old.Position) || link.View().Across || Busy(p)) return;
        if(!previous.EnterFrom(old,RemoteInput.MoveRevision,travel)) return;
        anchor=new(b.Left+b.Width/2,b.Top+b.Height/2);
        away=true;
        if(!SetCursorPos(anchor.X,anchor.Y)) { Cancel(); return; }
        var module=GetModuleHandleW(IntPtr.Zero);
        mouseHandle=SetWindowsHookExW(14,mouse,module,0);
        keyHandle=SetWindowsHookExW(13,keyboard,module,0);
        if(mouseHandle==IntPtr.Zero || keyHandle==IntPtr.Zero) { Cancel(); return; }
        parking.Park();
        if(shared) Send(travel.Position with { Kind="enterAt" });
        else {
            Send(new("enter",0));
            Send(travel.Position);
        }
    }
    void Send(Stroke s)=>link.Run(new("macInput",$"{s.Kind},{s.X},{s.Y}",token));
    void Return()
    {
        away=false;
        if(mouseHandle!=IntPtr.Zero) UnhookWindowsHookEx(mouseHandle);
        if(keyHandle!=IntPtr.Zero) UnhookWindowsHookEx(keyHandle);
        mouseHandle=keyHandle=IntPtr.Zero;
        held.Clear();
        if(travel!=null)
        {
            // The new position is also the origin for an immediate reversal.
            var p=travel.ReturnPoint;
            previous=new(new Point(p.X,p.Y),RemoteInput.MoveRevision);
            SetCursorPos(p.X,p.Y);
        }
        parking.Restore();
    }
    void Reset()
    {
        poll.Stop();
        if(away) Return();
        token="";
        travel=null;
    }
    void Cancel(byte reason=0)
    {
        Reset();
        link.Run(new(shared && reason!=1 ? "captureLost" : "stopMac",request,peer,[reason]));
    }
    IntPtr Mouse(int code,IntPtr message,IntPtr data)
    {
        if(code<0 || !away || travel==null) return CallNextHookEx(IntPtr.Zero,code,message,data);
        try
        {
            int m=message.ToInt32();
            if(m==0x200)
            {
                int dx=Marshal.ReadInt32(data)-anchor.X, dy=Marshal.ReadInt32(data,4)-anchor.Y;
                if(travel.Advance(dx,dy,held.Count!=0)) { Return(); Send(new("leave",0)); }
                else if(dx!=0 || dy!=0) Send(travel.Position);
            }
            else if(m==0x20a) Send(new("wheel",Math.Clamp(Marshal.ReadInt32(data,8)>>16,-1200,1200)));
            else if(m is 0x201 or 0x202 or 0x204 or 0x205 or 0x207 or 0x208)
            {
                int button=(m-0x201)/3+1;
                bool down=(m-0x201)%3==0;
                if(down) held.Add(-button); else held.Remove(-button);
                Send(new("button",button,down?1:0));
            }
        }
        catch { Cancel(); }
        return new IntPtr(1);
    }
    IntPtr Keyboard(int code,IntPtr message,IntPtr data)
    {
        if(code<0 || !away) return CallNextHookEx(IntPtr.Zero,code,message,data);
        try
        {
            int vk=Marshal.ReadInt32(data);
            bool down=message.ToInt32() is 0x100 or 0x104;
            if(vk==27) { if(down) Cancel(1); return new IntPtr(1); }
            if(down) held.Add(vk); else held.Remove(vk);
            int mapped=vk switch { 160 or 161=>16,162 or 163=>17,164 or 165=>18,_=>vk };
            if(vk>=160 && vk<=165 && held.Contains(vk^1)) return new IntPtr(1);
            var stroke=new Stroke("key",mapped,down?1:0);
            if(stroke.Valid) Send(stroke);
        }
        catch { Cancel(); }
        return new IntPtr(1);
    }
    public void Dispose() { Reset(); parking.Dispose(); }
}
