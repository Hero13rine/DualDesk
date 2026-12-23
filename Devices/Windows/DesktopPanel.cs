using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Shapes;
using System.Text.Json;
using System.Runtime.InteropServices;
using Forms=System.Windows.Forms;

namespace Devices;

static class ScreenService
{
    [DllImport("user32.dll")]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct DeviceInfo
    {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string name,int index,ref DeviceInfo data,int flags);

    static string Identity(string name,bool strict)
    {
        for(int i=0;i<32;i++)
        {
            DeviceInfo info=new() {Size=Marshal.SizeOf<DeviceInfo>()};
            if(!EnumDisplayDevices(name,i,ref info,1)) break;
            if((info.Flags&1)!=0 && !string.IsNullOrEmpty(info.Id)) return info.Id;
        }
        if (strict) throw new InvalidOperationException();
        return name;
    }
    public static void Refresh(Link link)
    {
        link.Run(new("screens",JsonSerializer.Serialize(Current())));
    }
    internal static string KeyForPath(string path)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(path)))[..24];
    public static MonitorRect[] Current(bool strict=false) => Forms.Screen.AllScreens.Select(s=>{
            var b=s.Bounds;
            var key=KeyForPath(Identity(s.DeviceName,strict));
            return new MonitorRect(key,b.X,b.Y,b.Width,b.Height);
        }).OrderBy(s=>s.Key,StringComparer.Ordinal).ToArray();


    sealed class TagWindow:Forms.Form
    {
        protected override bool ShowWithoutActivation=>true;
        protected override Forms.CreateParams CreateParams {
            get { var cp=base.CreateParams; cp.ExStyle|=0x08000020; return cp; }
        }
    }
    public static async void Identify(MonitorRect[] screens)
    {
        var tags=screens.Select((s,i)=>{
            var tag=new TagWindow {
                FormBorderStyle=Forms.FormBorderStyle.None, ShowInTaskbar=false, TopMost=true,
                BackColor=System.Drawing.Color.Teal, ForeColor=System.Drawing.Color.White,
                StartPosition=Forms.FormStartPosition.Manual,
                Bounds=new System.Drawing.Rectangle(s.X+s.W/2-120,s.Y+s.H/2-48,240,96)
            };
            tag.Controls.Add(new Forms.Label {
                Dock=Forms.DockStyle.Fill,TextAlign=System.Drawing.ContentAlignment.MiddleCenter,
                Font=new System.Drawing.Font("Segoe UI",19),Text="Windows "+(i+1)
            });
            tag.Show();
            return tag;
        }).ToArray();
        await System.Threading.Tasks.Task.Delay(2000);
        foreach(var tag in tags) tag.Dispose();
    }
    public static CheckBox Login()
    {
        const string path=@"Software\Microsoft\Windows\CurrentVersion\Run";
        const string name="DualDeskDevices";
        string value="\""+Environment.ProcessPath+"\"";
        var check=new CheckBox {Content="登录时启动",Margin=new Thickness(6,8,0,16)};
        try {
            using var existing=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(path);
            check.IsChecked=existing?.GetValue(name) as string==value;
        } catch { check.IsEnabled=false; }
        check.Click+=(_,_)=>{
            try {
                using var key=Microsoft.Win32.Registry.CurrentUser.CreateSubKey(path);
                if(check.IsChecked==true) key.SetValue(name,value);
                else key.DeleteValue(name,false);
            } catch {
                check.IsChecked=check.IsChecked!=true;
                MessageBox.Show("无法更新登录启动设置。");
            }
        };
        return check;
    }
}

sealed class DesktopPanel : Canvas
{
    readonly Link link;
    Snapshot state;
    Desk? offline;
    double zoom=1, scale=1;
    Vector pan,drag;
    bool? source;
    Point origin;

    public DesktopPanel(Link service)
    {
        link=service;
        state=link.View();
        Height=222;
        ClipToBounds=true;
        var dot=new GeometryDrawing(new SolidColorBrush(Color.FromArgb(44,110,130,160)),null,
            new EllipseGeometry(new Point(9,9),1,1));
        Background=new DrawingBrush(dot) {TileMode=TileMode.Tile,ViewportUnits=BrushMappingMode.Absolute,
            Viewport=new Rect(0,0,18,18),ViewboxUnits=BrushMappingMode.Absolute,Viewbox=new Rect(0,0,18,18)};
        SizeChanged+=(_,_)=>Draw();
        MouseLeftButtonDown+=(_,e)=>{
            origin=e.GetPosition(this);
            source=state.Board!=null && e.Source is Border {Tag:bool local} ? local : null;
            CaptureMouse();
        };
        MouseMove+=(_,e)=>{
            if(!IsMouseCaptured) return;
            drag=e.GetPosition(this)-origin;
            Draw();
        };
        MouseLeftButtonUp+=(_,e)=>{
            if(!IsMouseCaptured) return;
            var shift=e.GetPosition(this)-origin;
            bool? group=source;
            ReleaseMouseCapture();
            if(group==null) pan+=shift;
            else if(state.Board is {} m && shift.Length>=3)
            {
                double factor=(group.Value ? -1 : 1)/scale;
                int x=m.Shift.X+(int)Math.Round(shift.X*factor),y=m.Shift.Y+(int)Math.Round(shift.Y*factor);
                link.Run(new("arrange",$"{m.Key},{x},{y}",state.Online));
            }
            Draw();
        };
        LostMouseCapture+=(_,_)=>{drag=default; source=null; Draw();};
    }
    public void Update(Snapshot next,Desk? last)
    {
        if(next.Board?.Key!=state.Board?.Key || next.Online!=state.Online)
        {
            ReleaseMouseCapture();
            Zoom(0);
        }
        offline=last;
        state=next;
        Draw();
    }
    public void Zoom(double multiplier)
    {
        if(multiplier==0) {pan=default;zoom=1;}
        else zoom=Math.Clamp(zoom*multiplier,0.45,3);
        Draw();
    }
    void Draw()
    {
        Children.Clear();
        var m=state.Board ?? offline;
        var a=m?.Source ?? [];
        var b=m?.DisplayTarget() ?? state.Monitors;
        var all=a.Concat(b).ToArray();
        if(all.Length==0 || ActualWidth<=80) return;
        int minX=all.Min(r=>r.X),maxX=all.Max(r=>r.X+r.W),minY=all.Min(r=>r.Y),maxY=all.Max(r=>r.Y+r.H);
        scale=zoom*Math.Min((ActualWidth-80)/(maxX-minX),(Height-64)/(maxY-minY));
        double X(int x)=>ActualWidth/2+(x-(minX+maxX)/2.0)*scale+pan.X;
        double Y(int y)=>Height/2+(y-(minY+maxY)/2.0)*scale+pan.Y;
        for(int i=0;i<all.Length;i++)
        {
            var r=all[i];
            bool mac=i<a.Length;
            int number=mac ? i+1:i-a.Length+1;
            double width=Math.Max(1,r.W*scale-6),height=Math.Max(1,r.H*scale-6);
            var native=mac ? r : m?.Target[number-1] ?? r;
            string title=number+" · "+(mac ? state.DeviceTitle():"本机 "+state.Name);
            var tint=mac ? Color.FromRgb(68,118,230):Color.FromRgb(5,158,140);
            bool active=mac ? state.Across : state.OnMac;
            var tile=new Border {
                Tag=mac, CornerRadius=new CornerRadius(12),Width=width,Height=height,ClipToBounds=true,
                Opacity=mac && offline!=null ? 0.38:1, Cursor=state.Board!=null ? Cursors.SizeAll:Cursors.Arrow,ToolTip=$"{title} · {native.W} × {native.H}",
                BorderBrush=new SolidColorBrush(Color.FromArgb(active?(byte)255:(byte)125,tint.R,tint.G,tint.B)),
                BorderThickness=new Thickness(active?3:1),
                Background=new LinearGradientBrush(Color.FromArgb(62,tint.R,tint.G,tint.B),
                    Color.FromArgb(20,tint.R,tint.G,tint.B),50),
                Child=new TextBlock {Text=(width<94 ? number.ToString():title)+(width>112 && height>64 ? $"\n{native.W} × {native.H}":""),
                    IsHitTestVisible=false,TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                    FontWeight=FontWeights.SemiBold,FontSize=14}
            };
            var move=source==null || source==mac ? drag:default;
            SetLeft(tile,X(r.X)+3+move.X);
            SetTop(tile,Y(r.Y)+3+move.Y);
            Children.Add(tile);
        }
        if(drag.Length>0 || offline!=null) return;
        foreach(var u in a)
        foreach(var v in b)
        {
            int x=Math.Max(u.X,v.X),y=Math.Max(u.Y,v.Y);
            int right=Math.Min(u.X+u.W,v.X+v.W),bottom=Math.Min(u.Y+u.H,v.Y+v.H);
            if(x==right && bottom-y>8 || y==bottom && right-x>8)
                Children.Add(new Line {X1=X(x),X2=X(right),Y1=Y(y),Y2=Y(bottom),
                    Stroke=Brushes.MediumAquamarine,StrokeThickness=3,IsHitTestVisible=false});
        }
    }
}
