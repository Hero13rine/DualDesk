using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Devices;

// WPF events from this window only. No desktop hooks, pointer capture or global key polling.
sealed class MacPad : Window
{
    readonly Link link;
    readonly string peer, request;
    readonly TextBlock message = new() { HorizontalAlignment=HorizontalAlignment.Center,
        VerticalAlignment=VerticalAlignment.Center, TextAlignment=TextAlignment.Center,
        FontSize=19, Foreground=Brushes.White, IsHitTestVisible=false };
    readonly Border pad = new() { Focusable=true, Background=new SolidColorBrush(Color.FromRgb(29,59,86)),
        CornerRadius=new CornerRadius(12), Margin=new Thickness(16) };
    readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromMilliseconds(200) };
    string token="";
    bool armed, closed;

    public MacPad(Link service, Snapshot state)
    {
        link=service;
        peer=state.Online;
        request=state.ReverseRequest;
        Title="DualDesk  ·  控制 Mac 主屏  ·  Esc 退出";
        Width=800; Height=490; MinWidth=440; MinHeight=260;
        WindowStartupLocation=WindowStartupLocation.CenterOwner;
        pad.Child=message;
        Content=pad;
        message.Text="首次使用请在 Mac 上允许控制\n等待期间不转发键鼠";
        pad.MouseDown+=(_,e)=>{
            if (!IsActive || token=="" || closed) return;
            e.Handled=true;
            if (!armed)
            {
                if (e.ChangedButton!=MouseButton.Left || Keyboard.Modifiers!=ModifierKeys.None || !pad.Focus()) return;
                armed=true;
                message.Text="正在控制 Mac 主屏\nCtrl 对应 ⌘   ·   Esc 或移出控制区停止";
                Move(e);
                return;
            }
            Move(e);
            Button(e,1);
        };
        pad.MouseUp+=(_,e)=>{ if (armed) Button(e,0); };
        pad.MouseMove+=(_,e)=>{ if (armed) Move(e); };
        pad.MouseWheel+=(_,e)=>{ if (armed) Emit("wheel",Math.Clamp(e.Delta,-1200,1200)); };
        pad.MouseLeave+=(_,_)=>{ if (armed) Finish(); };
        pad.LostKeyboardFocus+=(_,_)=>{ if (armed) Finish(); };
        Deactivated+=(_,_)=>Finish();
        PreviewKeyDown+=(_,e)=>KeyEvent(e,1);
        PreviewKeyUp+=(_,e)=>KeyEvent(e,0);
        Closed+=(_,_)=>{ closed=true; timer.Stop(); link.Run(new("stopMac",request,peer)); };
        timer.Tick+=(_,_)=>{
            if (closed) return;
            var s=link.View();
            if (s.Online!=peer || s.ReverseRequest!=request || !IsActive) { Finish(); return; }
            if (s.ReverseToken=="") return;
            if (token=="")
            {
                token=s.ReverseToken;
                message.Text="点击定位并接管 Mac 主屏\n首次点击只定位，请看 Mac 屏幕操作";
            }
            link.Run(new("macInput","pulse",token));
        };
        Loaded+=(_,_)=>timer.Start();
    }
    void Finish()
    {
        if (closed) return;
        closed=true;
        timer.Stop();
        link.Run(new("stopMac",request,peer));
        Dispatcher.BeginInvoke(new Action(()=>{ if (IsVisible) Close(); }));
    }
    void Emit(string kind,int x,int y=0)
    {
        if (!closed && IsActive && armed && pad.IsKeyboardFocused)
            link.Run(new("macInput",$"{kind},{x},{y}",token));
    }
    void Move(MouseEventArgs e)
    {
        var p=e.GetPosition(pad);
        int Scale(double v,double n)=>(int)Math.Clamp(v*65535/Math.Max(1,n-1),0,65535);
        Emit("move",Scale(p.X,pad.ActualWidth),Scale(p.Y,pad.ActualHeight));
    }
    void Button(MouseButtonEventArgs e,int down)
    {
        int b=e.ChangedButton switch { MouseButton.Left=>1, MouseButton.Right=>2, MouseButton.Middle=>3, _=>0 };
        if (b!=0) Emit("button",b,down);
        e.Handled=true;
    }
    void KeyEvent(KeyEventArgs e,int down)
    {
        var key=e.Key==Key.System ? e.SystemKey : e.Key;
        if (key==Key.Escape) { e.Handled=true; Finish(); return; }
        if (!armed) return;
        e.Handled=true;
        int vk=key switch {
            Key.LeftCtrl or Key.RightCtrl=>17, Key.LeftShift or Key.RightShift=>16,
            Key.LeftAlt or Key.RightAlt=>18, _=>KeyInterop.VirtualKeyFromKey(key)
        };
        if (new Stroke("key",vk,down).Valid) Emit("key",vk,down);
    }
}
