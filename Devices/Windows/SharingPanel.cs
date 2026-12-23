using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Markup;

namespace Devices;

sealed partial class Dashboard
{
    // Static template only. Peer names and status are always assigned as plain text.
    static readonly ControlTemplate SwitchTemplate=(ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
            xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ToggleButton">
          <Grid Width="46" Height="32" Background="Transparent">
            <Border x:Name="Track" CornerRadius="11" Height="22" Width="42" Background="#758194">
              <Ellipse x:Name="Knob" Width="16" Height="16" Fill="White" Margin="3" HorizontalAlignment="Left"/>
            </Border>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsChecked" Value="True">
              <Setter TargetName="Track" Property="Background" Value="#206CD5"/>
              <Setter TargetName="Knob" Property="HorizontalAlignment" Value="Right"/>
            </Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.36"/></Trigger>
            <Trigger Property="IsKeyboardFocused" Value="True">
              <Setter TargetName="Track" Property="BorderBrush" Value="Orange"/>
              <Setter TargetName="Track" Property="BorderThickness" Value="1"/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    UIElement SharingPanel(Snapshot s,PeerView peer)
    {
        var rows=new StackPanel();
        string id=peer.Id;
        Border Feature(string symbol,string title,string note,bool on,bool enabled,Action<bool> change)
        {
            var line=new DockPanel { Margin=new Thickness(11,7,11,7),MinHeight=42 };
            var toggle=new ToggleButton { Template=SwitchTemplate,IsChecked=on,IsEnabled=enabled,
                VerticalAlignment=VerticalAlignment.Center,ToolTip=title };
            AutomationProperties.SetName(toggle,title);
            toggle.Click+=(_,_)=>change(toggle.IsChecked==true);
            DockPanel.SetDock(toggle,Dock.Right);
            line.Children.Add(toggle);
            var icon=new Border { Width=34,Height=34,Margin=new Thickness(0,0,12,0),CornerRadius=new CornerRadius(9),
                Background=new SolidColorBrush(Color.FromArgb(30,45,140,220)),
                Child=new TextBlock { Text=symbol,FontSize=17,FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center } };
            line.Children.Add(icon);
            var text=new StackPanel();
            text.Children.Add(new TextBlock { Text=title,FontSize=14,FontWeight=FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text=note,FontSize=12,Opacity=.78,TextWrapping=TextWrapping.Wrap });
            line.Children.Add(text);
            var tint=title=="键鼠共享" ? Color.FromRgb(51,124,230) : Color.FromRgb(14,161,157);
            return new Border { Child=line,CornerRadius=new CornerRadius(14),BorderThickness=new Thickness(1),
                Margin=new Thickness(4,5,4,5),
                Background=new SolidColorBrush(Color.FromArgb(on?(byte)21:(byte)6,tint.R,tint.G,tint.B)),
                BorderBrush=new SolidColorBrush(Color.FromArgb(on?(byte)90:(byte)40,tint.R,tint.G,tint.B)) };
        }
        bool mac=peer.AutoInput || s.Edge!="";
        bool win=peer.AutoReverse || s.MacEdge;
        bool both=peer.AutoInput && peer.AutoReverse;
        var top=new UniformGrid { Columns=s.FileClipboard==null ? 1:2 };
        rows.Children.Add(top);
        if(s.CanShare)
        {
            string note=s.Shared ? (s.Across ? "正在使用 "+s.DeviceTitle()+" 的键鼠" : s.OnMac ? "正在使用本机的键鼠 · Esc 停止" :
                "双向就绪") : both ? "等待另一台电脑开启共享" : "沿接缝跨屏";
            top.Children.Add(Feature("\uE765","键鼠共享",note,both,
                both || s.Board!=null && (!s.InputWanted || s.Edge!="") && (s.ReverseRequest=="" || s.MacEdge),
                on=>link.Run(new(on?"shareKeys":"stopKeys","",id))));
            if(!both && (mac || win))
                rows.Children.Add(Row(Label("单向共享 · 使用"+(mac?s.DeviceTitle()+" 的":"本机")+"键鼠",12),
                    ActionButton("关闭单向共享",()=>link.Run(new("stopKeys","",id)))));
        }
        else if(s.InputAvailable)
        {
            top.Children.Add(Feature("\uE765","键鼠共享","旧版设备 · 使用 Mac 键鼠",mac || win,true,
                on=>link.Run(new(on?"always":"stopKeys","",id))));
        }
        if(s.FileClipboard is {} files){
            bool on=files.Copy || files.Paste;
            string note=on ? ClipboardFilesStatus(files).Replace("文件剪贴板 · ","") : "粘贴时传输文件";
            top.Children.Add(Feature("\uE8B7","文件剪贴板",note,on,true,
                enable=>link.Run(new("fileClipboard",enable?"both":"off",id))));
        }
        var clips=new UniformGrid { Columns=2 };
        foreach(string kind in new[]{"文本","图片"})
        {
            bool on=s.Wanted.Any(d=>d.EndsWith(kind));
            var active=s.Sharing.Keys.Where(d=>d.EndsWith(kind)).ToArray();
            string detail=active.Length==2 ? "双向同步中" : active.FirstOrDefault() ?? (on ? "等待另一台电脑开启" : "同步新复制的"+kind);
            clips.Children.Add(Feature(kind=="文本"?"\uE77F":"\uEB9F",kind+"剪贴板",detail,on,true,
                enable=>link.Run(new("clipKind",kind,id,enable?[1]:[0]))));
        }
        rows.Children.Add(clips);
        return rows;
    }
}
