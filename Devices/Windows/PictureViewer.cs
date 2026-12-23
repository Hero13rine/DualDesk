using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Devices;

// One window per accepted session. Acknowledge the frame only after UI delivery.
sealed class PictureViewer
{
    readonly Link link;
    readonly Dispatcher dispatcher;
    PictureWindow? window;
    public bool Controlling => window?.Controlling==true;

    public PictureViewer(Link link, Dispatcher dispatcher)
    {
        this.link=link;
        this.dispatcher=dispatcher;
        link.Frame+=frame=>dispatcher.InvokeAsync(()=>Present(frame));
    }

    public void Update(Snapshot s)
    {
        var current=s.Picture is {Live:true,Sending:false} p ? p:null;
        if(window!=null && window.Picture.Token!=current?.Token) window.Close();
        if(current==null) return;
        if(window==null){
            var opened=new PictureWindow(link,s,current);
            window=opened;
            opened.Closed+=(_,_)=>{if(window==opened) window=null;};
            opened.Show();
        }
        window?.Refresh(s);
    }

    internal static BitmapSource Decode(ArraySegment<byte> data,int width,int height)
    {
        using var stream=new MemoryStream(data.Array!,data.Offset,data.Count,false);
        var decoder=new JpegBitmapDecoder(stream,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
        if(decoder.Frames.Count!=1 || decoder.Frames[0].PixelWidth!=width || decoder.Frames[0].PixelHeight!=height)
            throw new InvalidDataException();
        var image=new WriteableBitmap(decoder.Frames[0]);
        image.Freeze();
        return image;
    }

    void Present(PictureFrame frame)
    {
        var s=link.View();
        if(s.Picture is not {Live:true,Sending:false} p || p.Token!=frame.PictureToken) return;
        try {
            if(window?.Picture.Token!=p.Token) throw new InvalidOperationException();
            window.Display(frame.Bytes);
            link.Run(new("displayed",p.Token,s.Online));
        } catch(Exception) {
            link.Run(new("closePicture",p.Token,s.Online));
        }
    }
}

sealed class PictureWindow : Window
{
    public Picture Picture {get;}
    readonly Link link;
    readonly string peer;
    readonly Image image=new(){Stretch=Stretch.Uniform,Focusable=true};
    readonly TextBlock note=new(){VerticalAlignment=VerticalAlignment.Center};
    readonly DispatcherTimer pulse=new(){Interval=TimeSpan.FromMilliseconds(220)};
    string session="";
    public bool Controlling=>session!="";

    public PictureWindow(Link service,Snapshot s, Picture picture)
    {
        link=service;
        peer=s.Online;
        Picture=picture;
        var m=picture.Screen;
        Title=$"{s.DeviceTitle()} · 屏幕 {Array.IndexOf(s.Board!.Source,m)+1} · {m.W} × {m.H}";
        Width=760; Height=510; MinWidth=350; MinHeight=235;
        WindowStartupLocation=WindowStartupLocation.CenterScreen;
        var content=new DockPanel();
        var bar=new DockPanel{Margin=new Thickness(12,9,12,9)};
        var pin=new CheckBox{Content="置顶",VerticalAlignment=VerticalAlignment.Center};
        pin.Click+=(_,_)=>Topmost=pin.IsChecked==true;
        DockPanel.SetDock(pin,Dock.Right);
        bar.Children.Add(pin);
        bar.Children.Add(note);
        DockPanel.SetDock(bar,Dock.Top);
        content.Children.Add(bar);
        content.Children.Add(new Grid{Background=Brushes.Black,Children={image}});
        Content=content;
        image.MouseDown+=(_,e)=>Button(e,true);
        image.MouseUp+=(_,e)=>Button(e,false);
        image.MouseMove+=(_,e)=>{if(Controlling) Move(e);};
        image.MouseWheel+=(_,e)=>{if(Controlling && Move(e)) Emit("wheel",Math.Clamp(e.Delta,-1200,1200));};
        image.MouseLeave+=(_,_)=>Release();
        image.LostKeyboardFocus+=(_,_)=>Release();
        Deactivated+=(_,_)=>Release();
        image.PreviewKeyDown+=(_,e)=>Keyboard(e,true);
        image.PreviewKeyUp+=(_,e)=>Keyboard(e,false);
        pulse.Tick+=(_,_)=>{
            if(!Controlling) return;
            if(!IsActive || !image.IsKeyboardFocused || !Allowed(link.View())) { Release();return; }
            link.Run(new("pictureInput","pulse",session));
        };
        Closed+=(_,_)=>{
            Release();
            pulse.Stop();
            image.Source=null;
            link.Run(new("closePicture",Picture.Token,peer));
        };
        pulse.Start();
    }

    bool Allowed(Snapshot s)=>s.Picture?.Token==Picture.Token && s.Shared && s.PictureAllowed && !s.Across &&
        (!Controlling ? !s.OnMac : session==s.ReverseToken+Picture.Token);
    public void Refresh(Snapshot s)
    {
        if(Controlling && !Allowed(s)) Release();
        note.Text=image.Source==null ? "正在等待画面" : Controlling ? "正在操作画面 · Esc 释放" :
            Allowed(s) ? "点击画面直接操作" : s.ViewOnly ? "本机只看 · 可在托盘中更改" :
            s.PeerViewOnly ? s.DeviceTitle()+" 当前限制为只看" : "只看 · 检查两端键鼠共享和只看设置";
    }
    // Keep the delta cache on this window only. A new token creates a new window.
    WriteableBitmap? desktop;
    byte[]? pixels;
    public void Display(byte[] data)
    {
        bool first=image.Source==null;
        var m=Picture.Screen;
        if(Picture.FromMac) image.Source=PictureViewer.Decode(data,m.W,m.H);
        else {
            var bands=PictureBands.Parse(data,m,desktop!=null);
            int height=m.H/4, stride=m.W*4;
            desktop ??= new WriteableBitmap(m.W,m.H,96,96,PixelFormats.Bgr32,null);
            pixels ??= new byte[stride*height];
            for(int i=0;i<bands.Length;i++){
                if(bands[i].Count==0) continue;
                var frame=PictureViewer.Decode(bands[i],m.W,height);
                var rgb=new FormatConvertedBitmap(frame,PixelFormats.Bgr32,null,0);
                rgb.CopyPixels(pixels,stride,0);
                desktop.WritePixels(new Int32Rect(0,i*height,m.W,height),pixels,stride,0);
            }
            image.Source=desktop;
        }
        if(first) Refresh(link.View());
    }
    void Release()
    {
        if(!Controlling) return;
        Emit("leave",0);
        session="";
        Refresh(link.View());
    }
    void Emit(string kind,int x,int y=0)
    {
        if(Controlling) link.Run(new("pictureInput",$"{kind},{x},{y}",session));
    }
    bool Move(MouseEventArgs e)
    {
        var p=e.GetPosition(image);
        var m=Picture.Screen;
        double scale=Math.Min(image.ActualWidth/m.W,image.ActualHeight/m.H);
        double w=m.W*scale,h=m.H*scale;
        double x=p.X-(image.ActualWidth-w)/2,y=p.Y-(image.ActualHeight-h)/2;
        if(x<0 || y<0 || x>=w || y>=h){Release();return false;}
        int Map(double n,double size)=>(int)Math.Clamp(Math.Round(n*65535/Math.Max(1,size-1)),0,65535);
        Emit("move",Map(x,w),Map(y,h));
        return true;
    }
    void Button(MouseButtonEventArgs e,bool down)
    {
        int b=e.ChangedButton switch {MouseButton.Left=>1,MouseButton.Right=>2,MouseButton.Middle=>3,_=>0};
        if(b==0 || image.Source==null) return;
        if(!Controlling){
            var s=link.View();
            if(!down || !Allowed(s) || !IsActive || !image.Focus()) return;
            session=s.ReverseToken+Picture.Token;
            Emit("enter",0);
            Refresh(s);
        }
        if(Move(e)) Emit("button",b,down ? 1:0);
        e.Handled=true;
    }
    void Keyboard(KeyEventArgs e,bool down)
    {
        if(!Controlling) return;
        e.Handled=true;
        var key=e.Key==Key.System ? e.SystemKey:e.Key;
        if(key==Key.Escape){Release();return;}
        int vk=key switch {Key.LeftCtrl or Key.RightCtrl=>17, Key.LeftShift or Key.RightShift=>16,
            Key.LeftAlt or Key.RightAlt=>18, _=>KeyInterop.VirtualKeyFromKey(key)};
        if(new Stroke("key",vk).Valid) Emit("key",vk,down ? 1:0);
    }
}
