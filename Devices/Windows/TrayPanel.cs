using System;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Forms=System.Windows.Forms;

namespace Devices;

// Keep a stable snapshot for each opening. Link revalidates every action on click.
sealed class TrayPanel : Window
{
    readonly StackPanel body=new(){Margin=new Thickness(16)};
    Button ActionButton(string title,Action action,string glyph="")
    {
        var row=new StackPanel{Orientation=Orientation.Horizontal};
        if(glyph!="") row.Children.Add(new TextBlock{FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),Text=glyph,Margin=new Thickness(0,2,8,0)});
        row.Children.Add(new TextBlock{Text=title});
        var b=new Button{Content=row,Margin=new Thickness(3),Padding=new Thickness(9,6,9,6),HorizontalAlignment=HorizontalAlignment.Stretch};
        System.Windows.Automation.AutomationProperties.SetName(b,title);
        b.Click+=(_,_)=>{Hide();action();};
        return b;
    }
    void Caption(string label)=>body.Children.Add(new TextBlock{Text=label,Opacity=.76,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(5,6,4,6)});
    void Divide()=>body.Children.Add(new Separator{Margin=new Thickness(4,7,4,7)});
    void Pair(UIElement left,UIElement right){
        var row=new UniformGrid{Columns=2};
        row.Children.Add(left);row.Children.Add(right);body.Children.Add(row);
    }
    public TrayPanel(Link link,FixedDisplay.Controller hardware,Action home)
    {
        Title="DualDesk · 屏幕协同";
        WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;ShowInTaskbar=false;Topmost=true;
        SizeToContent=SizeToContent.Height; Width=382;
        var work=Forms.Screen.FromPoint(Forms.Cursor.Position).WorkingArea;
        Left=work.Right-400;Top=work.Bottom-600;
        Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        Loaded+=(_,_)=>{
            var scale=VisualTreeHelper.GetDpi(this).DpiScaleX;
            MaxHeight=(work.Height-28)/scale;
            Left=(work.Right-14)/scale-Width;
            Top=Math.Max((work.Top+14)/scale,(work.Bottom-14)/scale-ActualHeight);
            Activate();
        };
        Deactivated+=(_,_)=>Hide();
        KeyDown+=(_,e)=>{if(e.Key==Key.Escape) Hide();};
        var s=link.View();
        var items=s.ScreenMenu ?? [];
        Button Choice(ScreenItem item)=>ActionButton(item.Title,()=>link.Run(new("screenShortcut",item.Key,s.Online)));
        Button Main(string kind,string title,string icon){
            var item=items.FirstOrDefault(i=>i.Kind==kind);
            var b=ActionButton(title,()=>link.Run(new("screenShortcut",item!.Key,s.Online)),icon);
            b.IsEnabled=item!=null;
            b.ToolTip=item?.Title;
            return b;
        }
        var header=new DockPanel();
        var settings=ActionButton("设备中心",home,"\uE713");
        DockPanel.SetDock(settings,Dock.Right);header.Children.Add(settings);
        header.Children.Add(new Image{Source=Program.LoadBrandImage(),Width=24,Height=24,Margin=new Thickness(4,0,9,0)});
        header.Children.Add(new TextBlock{Text="DualDesk",FontWeight=FontWeights.SemiBold,FontSize=17,VerticalAlignment=VerticalAlignment.Center});
        body.Children.Add(header);
        Pair(Main("home","恢复 Mac 桌面","\uE770"),Main("dual","Windows 双屏","\uE7F4"));
        Caption(s.Online==""?"未连接":s.DeviceTitle()+" · 已连接 · "+Dashboard.Sharing(s));
        foreach(var i in items.Where(i=>i.Key=="")) Caption(i.Title);
        if(s.Hardware?.Note is {Length:>0} note) Caption(note);
        Divide();
        Caption("本机 · "+string.Join("   ",s.Monitors.Select((m,i)=>$"屏幕 {i+1}   {m.W} × {m.H}")));
        foreach(var item in items.Where(i=>i.Key!="" && i.Kind is not ("home" or "dual"))) body.Children.Add(Choice(item));
        var check=new CheckBox{Content="画中画只看 · 保留边缘跨屏",IsChecked=s.ViewOnly,Margin=new Thickness(6,9,0,6)};
        // Automation Toggle changes IsChecked without raising Click.
        check.Checked+=(_,_)=>link.Run(new("viewOnly","on"));
        check.Unchecked+=(_,_)=>link.Run(new("viewOnly","off"));
        body.Children.Add(check);
        if(s.PeerViewOnly) Caption("查看端已选择只看");
        if(s.Hardware is null or {Phase:"idle"} && s.Picture==null && !s.Switching && s.Handoff?.Phase is null or ""){
            Divide();
            Caption("本机回退 · 只调整 Windows 输出，不切换信号源");
            Caption(hardware.Readiness);
            var layout=FixedDisplay.Screens.State();
            if(layout=="Dual") body.Children.Add(ActionButton("保存双屏并仅用主屏",()=>hardware.Local(false),"\uE74E"));
            if(layout=="Dell" && hardware.CanRestore) body.Children.Add(ActionButton("恢复本机双屏",()=>hardware.Local(true),"\uE7F4"));
            if(hardware.NeedsRecovery || layout=="Blocked")
                body.Children.Add(ActionButton("恢复本机显示布局",hardware.Restore));
        }
        Divide();
        if(s.TransferFile is {} f) body.Children.Add(ActionButton("取消文件传输",()=>link.Run(new("cancelFile",f.Token,s.Online))));
        Pair(ActionButton("停止键鼠",()=>link.Run(new("endInput"))),ActionButton("停止剪贴板",()=>link.Run(new("pauseClipboard"))));
        Pair(ActionButton("停止并断开",()=>link.Run(new("stop"))),ActionButton("退出 DualDesk",()=>Application.Current.Shutdown()));
        body.Children.Add(ScreenService.Login());
        Caption("DualDesk "+typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]+(s.PeerVersion==""?"":"   ·   已连接 "+s.PeerVersion));
    }
}
