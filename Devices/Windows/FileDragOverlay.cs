using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Devices;

// The band and the expanded native drop canvas keep the same HWND. The remote
// marker is a separate click-through window, with no drag or keyboard handler.
sealed class FileDragOverlay:Window
{
    [DllImport("user32.dll")] static extern IntPtr SetWindowLongPtrW(IntPtr handle,int index,IntPtr value);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtrW(IntPtr handle,int index);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr handle);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out NativeRect bounds);
    [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int Left,Top,Right,Bottom; }
    public DragSeam? Seam {get;}
    public DragDrawing Surface {get;}=new();
    public double Scale=>Math.Max(1,GetDpiForWindow(handle)/96.0);
    readonly IntPtr handle;

    public FileDragOverlay(DragSeam? seam)
    {
        Seam=seam;
        WindowStyle=WindowStyle.None;
        AllowsTransparency=true;
        ResizeMode=ResizeMode.NoResize;
        ShowInTaskbar=false;
        ShowActivated=false;
        Focusable=false;
        WindowStartupLocation=WindowStartupLocation.Manual;
        Left=Top=-30000;
        Width=Height=12;
        Topmost=true;
        // Keep a nonzero hit surface for native drops, without a visible band.
        Background=seam==null ? Brushes.Transparent:new SolidColorBrush(Color.FromArgb(1,0,0,0));
        Content=Surface;
        AllowDrop=seam!=null;
        handle=new WindowInteropHelper(this).EnsureHandle();
        const int extended=-20;
        const long tool=0x80,noActivate=0x08000000,transparent=0x20;
        var flags=GetWindowLongPtrW(handle,extended).ToInt64()|tool|noActivate|(seam==null?transparent:0);
        SetWindowLongPtrW(handle,extended,new IntPtr(flags));
        if((GetWindowLongPtrW(handle,extended).ToInt64()&flags)!=flags)
            throw new InvalidOperationException("无法建立拖放提示窗口");
    }
    public bool Place(DragArea rect)
    {
        if(!IsVisible)Show();
        // Per-monitor V2. Correct once after a WM_DPICHANGED caused by
        // the first placement. Fail closed if the HWND cannot cover the area.
        for(int i=0;i<2;i++){
            if(!SetWindowPos(handle,new IntPtr(-1),rect.X,rect.Y,rect.W,rect.H,0x10|0x200))break;
            if(GetWindowRect(handle,out var box) && box.Left==rect.X && box.Top==rect.Y &&
               box.Right==rect.X+rect.W && box.Bottom==rect.Y+rect.H)return true;
        }
        return false;
    }
    public bool Cover(MonitorRect screen)=>Place(new(screen.X,screen.Y,screen.W,screen.H));
}

sealed class DragDrawing:FrameworkElement
{
    static readonly Brush Navy=new SolidColorBrush(Color.FromArgb(248,18,36,59));
    static readonly Brush Blue=new SolidColorBrush(Color.FromRgb(77,189,255));
    static readonly Brush Green=new SolidColorBrush(Color.FromRgb(71,235,173));
    string title="",folder="";
    bool ready,arrow,right,down;
    WindowDrop? window;
    public static DragArea Follow(MonitorRect screen,double scale,DragPoint p)
    {
        int width=Math.Min(screen.W-16,(int)Math.Ceiling(260*scale));
        int height=(int)Math.Ceiling(48*scale),offset=(int)Math.Ceiling(24*scale)+5;
        int x=Math.Clamp(p.X-20,screen.X+8,screen.X+screen.W-width-8);
        return new(x,p.Y+offset+height<=screen.Y+screen.H?p.Y+offset:p.Y-height-offset,width,height);
    }
    public static DragArea ArrowBounds(MonitorRect screen,double scale,DragPoint p)
    {
        int width=(int)Math.Ceiling(24*scale);
        return new(p.X+(p.X+3+width<=screen.X+screen.W?3:-3-width),
                   p.Y+(p.Y+3+width<=screen.Y+screen.H?3:-3-width),width,width);
    }
    public void Arrow(DragArea bounds,DragPoint p,bool ok)
    {
        bool nextRight=bounds.X>p.X,nextDown=bounds.Y>p.Y;
        if(arrow && right==nextRight && down==nextDown && ready==ok)return;
        arrow=true;
        right=nextRight;
        down=nextDown;
        ready=ok;
        InvalidateVisual();
    }
    DragView? hovering;
    MonitorRect? display;
    double scale=1;
    bool? band;
    public void ReturnBand(bool? confirmed)
    {
        if(band==confirmed)return;
        band=confirmed;
        InvalidateVisual();
    }
    public void Source(string text,bool ok)
    {
        if(title==text && ready==ok)return;
        title=text;ready=ok;
        InvalidateVisual();
    }
    public void Receiver(DragView view,MonitorRect screen,double factor,string path,WindowDrop? probe=null)
    {
        hovering=view;
        display=screen;
        scale=factor;
        folder=path;
        window=probe;
        ready=view.Ready && view.Confirmed && (probe?.OutsideCard!=true || probe.Path!=null);
        InvalidateVisual();
    }
    protected override void OnRender(DrawingContext draw)
    {
        base.OnRender(draw);
        var accent=ready?Green:Blue;
        void Text(Rect frame,string value,double y,double size,Brush ink,bool bold=false){
            var face=new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"),FontStyles.Normal,
                bold?FontWeights.SemiBold:FontWeights.Normal,FontStretches.Normal);
            var line=new FormattedText(value,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,face,
                size,ink,VisualTreeHelper.GetDpi(this).PixelsPerDip){
                MaxTextWidth=Math.Max(1,frame.Width-26),MaxLineCount=1,
                TextAlignment=TextAlignment.Center,Trimming=TextTrimming.CharacterEllipsis
            };
            draw.DrawText(line,new Point(frame.X+13,frame.Y+y));
        }
        if(arrow){
            Point Aim(double x,double y)=>new(right?x:ActualWidth-x,down?y:ActualHeight-y);
            var shape=new StreamGeometry();
            using(var path=shape.Open()){
                path.BeginFigure(Aim(2,2),true,true);
                foreach(var p in new[]{Aim(21,8),Aim(13,11),Aim(19,18),Aim(17,20),Aim(10,13),Aim(8,21)})
                    path.LineTo(p,true,false);
            }
            draw.DrawGeometry(accent,new Pen(Brushes.Black,1.5),shape);
        }else if(hovering is {} view && display is {} screen){
            var box=DragArea.Card(screen,scale);
            var rect=window!=null ? new Rect(2,2,Math.Max(1,ActualWidth-4),Math.Max(1,ActualHeight-4)) :
                new Rect((box.X-screen.X)/scale,(box.Y-screen.Y)/scale,box.W/scale,box.H/scale);
            draw.DrawRoundedRectangle(Navy,new Pen(accent,2),rect,15,15);
            if(folder==""){
                string target=window?.Path is {} pathName ? "复制到 "+Path.GetFileName(pathName) :
                    window?.Waiting==true ? "正在识别位置…" : "此处无法接收";
                Text(rect,target,1,14,accent,true);
                Text(rect,view.Detail,22,12,Brushes.White);
                return;
            }
            var pt=view.Point;
            bool looking=window?.OutsideCard==true;
            string action=view.Released?"正在核对接收位置…":ready?
                (looking?"松开鼠标，复制到窗口中的文件夹":"松开鼠标，复制到这里"):
                !looking ? box.Contains(pt.X,pt.Y)?"正在确认，请停留…":"拖到这里接收副本":
                window!.Waiting?"正在识别资源管理器位置…":window.Path!=null?"正在确认，请停留…":"移到文件列表空白处或这张卡片";
            Text(rect,action,9,16,accent,true);
            string label=Path.GetFileName(folder);
            if(looking && window?.Path is {} path && path.Length>folder.Length)
                label+="  ›  "+path[(folder.Length+1)..].Replace("\\","  ›  ");
            Text(rect,label,38,15,Brushes.White,true);
            Text(rect,view.Detail+"   ·   Esc 取消",68,13,Brushes.Gainsboro);
            if(looking)return;
            var p=new Point((pt.X-(window!=null?box.X:screen.X))/scale,(pt.Y-(window!=null?box.Y:screen.Y))/scale);
            draw.DrawEllipse(null,new Pen(Brushes.Black,5),p,9,9);
            draw.DrawEllipse(null,new Pen(accent,3),p,9,9);
            draw.DrawEllipse(accent,null,p,2,2);
        }else if(band is bool confirmed){
            draw.DrawRoundedRectangle(confirmed?Green:Blue,null,new Rect(1,1,Math.Max(1,ActualWidth-2),Math.Max(1,ActualHeight-2)),3,3);
        }else if(title.Length!=0){
            draw.DrawRectangle(new SolidColorBrush(Color.FromArgb(28,0,0,0)),null,new Rect(RenderSize));
            double w=Math.Max(1,Math.Min(440,ActualWidth-20));
            var rect=new Rect((ActualWidth-w)/2,Math.Max(14,ActualHeight*0.11),w,56);
            draw.DrawRoundedRectangle(Navy,new Pen(accent,2),rect,15,15);
            Text(rect,title,16,15,Brushes.White,true);
        }
    }
}
