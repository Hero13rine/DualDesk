using System.Linq;
using System.Windows.Controls;

namespace Devices;

sealed partial class Dashboard
{
    StackPanel HardwarePanel(Snapshot s,DisplaySession h)
    {
        var panel=new StackPanel();
        void Send(string action) => link.Run(new(action,h.Token,s.Online));
        if(h.Plan!=null) panel.Children.Add(Label("已验证布局 · "+h.Plan.Description));
        string mode=h.Mode=="wide" ? "临时扩展画中画":"Windows 双屏";
        var transition=s.ScreenMenu?.FirstOrDefault(i=>i.Kind=="cancelSwitch" || i.Kind=="dual" && s.Picture!=null);
        if(transition!=null) panel.Children.Add(ActionButton(transition.Title,()=>link.Run(new("screenShortcut",transition.Key,s.Online))));
        if(h.Phase=="idle" && transition==null){
            if(h.Note!="") panel.Children.Add(Label(h.Note));
            if(s.Picture==null && s.Handoff?.Phase=="")
                panel.Children.Add(ActionButton("使用 Windows 双屏",()=>link.Run(new("displayStart","dual",s.Online))));
        } else if(h.Phase=="idle") return panel;
        else if(h.Phase=="offer"){
            panel.Children.Add(Label(s.DeviceTitle()+" 请求"+mode+"。请确认同一台 HKC 的 DP 连接本机，HDMI 连接 Mac，可用实体按键回切。"));
            panel.Children.Add(Label(h.Mode=="wide" ? "临时扩展并共享右侧扩展屏画面，不授予键鼠控制。":"将按已验证布局启用横屏，Mac 将切换到 DP。"));
            panel.Children.Add(Row(ActionButton("允许并记住此模式",()=>Send("displayAccept"),true),
                ActionButton("拒绝布局调整",()=>Send("displayStop"))));
        } else if(h.Phase=="returning"){
            panel.Children.Add(Label("正在切回 Mac · 等待 HDMI"));
            panel.Children.Add(ActionButton("立即结束等待",()=>Send("displayRelease")));
        } else {
            panel.Children.Add(Label(mode+" · "+(h.Phase=="active" ? "已启用":h.Phase=="ask" ? "等待 Mac 确认":"正在核对布局")));
            panel.Children.Add(ActionButton(h.Phase=="active" ? "恢复原布局":"取消布局调整",()=>Send("displayStop")));
        }
        return panel;
    }

    Expander DisplayPanel(Snapshot s)
    {
        var h=s.Handoff!;
        var stack=new StackPanel();
        void Send(string action,string value) => link.Run(new(action,value,s.Online));
        string Name(string port) => port=="" ? "未绑定" : port;
        stack.Children.Add(Label($"本机 {Name(h.Local)}   ·   {s.DeviceTitle()} {Name(h.Remote)}"));
        stack.Children.Add(Label(h.Note));
        if (h.Phase=="")
        {
            if (h.Local=="")
            {
                var screens=new ComboBox { ItemsSource=s.Monitors.Select((m,i)=>$"屏幕 {i+1} · {m.W} × {m.H}").ToArray() };
                var port=new TextBox {MaxLength=24,Width=146};
                var bind=ActionButton("确认绑定",()=>{
                    if(screens.SelectedIndex>=0) Send("bindDisplay",s.Monitors[screens.SelectedIndex].Key+"|"+port.Text);
                });
                void RefreshBinding() => bind.IsEnabled=screens.SelectedIndex>=0 && !string.IsNullOrWhiteSpace(port.Text);
                screens.SelectionChanged+=(_,_)=>RefreshBinding();
                port.TextChanged+=(_,_)=>RefreshBinding();
                RefreshBinding();
                stack.Children.Add(screens);
                stack.Children.Add(Row(Label("接口名称 "),port,bind));
            }
            else
            {
                if(h.Remote!="") stack.Children.Add(ActionButton("在本机使用",()=>Send("takeDisplay",h.RemoteId)));
                stack.Children.Add(ActionButton("解除绑定",()=>Send("unbindDisplay","")));
            }
        }
        else
        {
            if(h.Phase=="offer") stack.Children.Add(ActionButton("可回切，允许并记住",()=>Send("allowDisplay",h.Token),true));
            if(h.Phase=="switch") stack.Children.Add(ActionButton("已看到本机画面",()=>Send("seenDisplay",h.Token),true));
            stack.Children.Add(ActionButton("取消交接",()=>Send("cancelDisplay",h.Token)));
        }
        return new Expander {Header="共享显示器 · 手动交接",Content=stack,IsExpanded=h.Phase!="" || h.Note.Contains("人工确认") || h.Note.StartsWith("请选择")};
    }
}
