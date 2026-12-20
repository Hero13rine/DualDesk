using System.Linq;
using System.Windows.Controls;

namespace Devices;

sealed partial class Dashboard
{
    Expander DisplayPanel(Snapshot s)
    {
        var h=s.Handoff!;
        var stack=new StackPanel();
        void Send(string action,string value) => link.Run(new(action,value,s.Online));
        string Name(string port) => port=="" ? "未绑定" : port;
        stack.Children.Add(Label($"本机 {Name(h.Local)}   ·   对方 {Name(h.Remote)}"));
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
            if(h.Phase=="offer") stack.Children.Add(ActionButton("已确认同一屏幕，可回切",()=>Send("allowDisplay",h.Token),true));
            if(h.Phase=="switch") stack.Children.Add(ActionButton("已看到本机画面",()=>Send("seenDisplay",h.Token),true));
            stack.Children.Add(ActionButton("取消交接",()=>Send("cancelDisplay",h.Token)));
        }
        return new Expander {Header="共享显示器 · 手动交接",Content=stack,IsExpanded=h.Phase!="" || h.Note.Contains("人工确认") || h.Note.StartsWith("请选择")};
    }
}
