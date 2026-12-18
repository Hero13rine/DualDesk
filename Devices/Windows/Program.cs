using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Devices;

static class Program
{
    [STAThread]
    static void Main()
    {
#pragma warning disable WPF0001 // Follow the OS Fluent theme on .NET 10.
        var app = new Application { ThemeMode = ThemeMode.System };
#pragma warning restore WPF0001
        try
        {
            using var link = new Link(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "DualDeskDevices"), receiver:new InputSink(RemoteInput.Send) { Desktop = RemoteInput.Desktop });
            using var escape = new System.Threading.Timer(_ => {
                if (link.View().InputWanted && RemoteInput.Escape) link.Run(new("endInput"));
            });
            link.Changed += state => escape.Change(state.InputWanted ? 0 : -1,30);
            using var tray = new Forms.NotifyIcon {
                Icon = System.Drawing.SystemIcons.Application, Visible = true,
                Text = "DualDesk · 暂无共享", ContextMenuStrip = new Forms.ContextMenuStrip()
            };
            using var bridge = new ClipboardBridge(link,app.Dispatcher);
            using var parking = new CursorParking();
            var window = new Dashboard(link);
            void Restore() { window.Show(); window.WindowState = WindowState.Normal; window.Activate(); }
            tray.Click += (_,_) => Restore();
            tray.ContextMenuStrip.Items.Add("打开设备中心", null, (_,_) => Restore());
            tray.ContextMenuStrip.Items.Add("停止键鼠", null, (_,_) => link.Run(new("endInput")));
            tray.ContextMenuStrip.Items.Add("停止剪贴板", null, (_,_) => link.Run(new("pauseClipboard")));
            tray.ContextMenuStrip.Items.Add("停止并断开", null, (_,_) => link.Run(new("stop")));
            tray.ContextMenuStrip.Items.Add("退出 DualDesk", null, (_,_) => app.Shutdown());
            link.Changed += s => app.Dispatcher.InvokeAsync(() => {
                parking.Update(s);
                tray.Text = s.Online == "" ? "DualDesk · 未连接 · 暂无共享" : "DualDesk · 已连接 · " + Dashboard.Sharing(s);
                window.Render(s);
            });
            app.Run(window);
        }
        catch (Exception)
        {
            MessageBox.Show("无法启动设备服务。请检查是否重复启动、端口被占用或配置不可读。","DualDesk");
        }
    }
}

sealed class Dashboard : Window
{
    readonly Link link;
    readonly StackPanel sidebar = new() { Margin = new Thickness(16,28,16,16) };
    readonly StackPanel page = new() { Margin = new Thickness(32,28,32,32) };
    readonly TextBlock status = Label("");
    readonly TextBlock timer = Label("");
    readonly TextBox address = new() { MinWidth = 210, MaxLength = 15 };
    readonly TextBox alias = new() { MinWidth = 210, MaxLength = 40 };
    string selection = "", previous = "", signature = "";

    public Dashboard(Link service)
    {
        link = service;
        Title = "DualDesk";
        Width = 930; Height = 740; MinWidth = 810; MinHeight = 550;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new DockPanel();
        var rail = new Border {
            Background = new SolidColorBrush(Color.FromArgb(18,60,125,205)), Width = 216,
            Child = new ScrollViewer { Content = sidebar, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        DockPanel.SetDock(rail,Dock.Left);
        root.Children.Add(rail);
        root.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Closing += (_,e) => {
            if (link.View().Remaining > 0) link.Run(new("stop"));
            e.Cancel = true;
            Hide();
        };
        Render(link.View());
    }

    static TextBlock Label(string text, double size = 14) => new() {
        Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
        FontWeight = size >= 18 ? FontWeights.SemiBold : FontWeights.Normal,
        Margin = new Thickness(0,5,0,9), VerticalAlignment = VerticalAlignment.Center
    };
    static Button ActionButton(string title, Action action, bool accent = false)
    {
        var button = new Button {
            Content = title, Padding = new Thickness(14,8,14,8), Margin = new Thickness(0,4,8,6),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        if (accent) { button.Background = new SolidColorBrush(Color.FromRgb(21,92,176)); button.Foreground = Brushes.White; }
        button.Click += (_,_) => action();
        return button;
    }
    static StackPanel Row(params UIElement[] items)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items)
        {
            if (LogicalTreeHelper.GetParent(item) is Panel parent) parent.Children.Remove(item);
            row.Children.Add(item);
        }
        return row;
    }
    void Select(string value)
    {
        selection = value;
        signature = "";
        address.Clear();
        Render(link.View());
    }

    public static string Sharing(Snapshot s) {
        var items = s.Sharing.Keys.ToList();
        if (s.InputWanted) items.Add(s.InputSession == "" ? "等待键鼠" : s.Edge == "" ? "接收键鼠" : s.Across ? "跨屏控制中" : "跨屏就绪");
        return items.Count == 0 ? "暂无共享" : string.Join("、",items);
    }
    public void Render(Snapshot s)
    {
        status.Text = s.Status;
        timer.Text = "剩余 " + s.Remaining + " 秒";
        if (previous != s.Online && s.Online != "") selection = s.Online;
        previous = s.Online;
        // Keep the text field and keyboard focus stable across discovery ticks.
        var next = System.Text.Json.JsonSerializer.Serialize(s with { Remaining = Math.Min(1,s.Remaining), Status = "" });
        if (signature == next) return;
        signature = next;
        sidebar.Children.Clear();
        page.Children.Clear();
        void Add(UIElement item) => page.Children.Add(item);
        void Nav(string title, Action action, bool accent = false)
        {
            var button = ActionButton(title,action,accent);
            button.IsEnabled = s.Remaining == 0;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
            sidebar.Children.Add(button);
        }
        sidebar.Children.Add(Label("DualDesk",22));
        Nav("本机与设置", () => Select(""));
        sidebar.Children.Add(Label("可信设备"));
        foreach (var p in s.Peers)
            Nav((p.Alias == "" ? p.Name : p.Alias) + "\n" + (p.Id == s.Online ? "已连接" : "离线") + " · " + p.Id[..8], () => Select(p.Id));
        if (s.Online == "") Nav("＋  添加设备", () => { address.Clear(); link.Run(new("add")); },true);
        var online = s.Peers.FirstOrDefault(p => p.Id == s.Online);
        Add(Label(online == null ? "未连接  ·  暂无共享" : online.Name + "  ·  已连接  ·  " + Sharing(s),18));
        Add(status);
        if (s.Remaining > 0)
        {
            Add(Label("添加设备",26));
            Add(timer);
            if (s.Code != "")
            {
                Add(Label(s.Pending));
                Add(Label(s.Code,36));
                Add(ActionButton("两端一致，确认配对", () => link.Run(new("yes","",s.Ticket)),true));
            }
            else
            {
                Add(Label("本机地址    " + string.Join("    ",s.Addresses)));
                if (s.Candidates.Length == 0) Add(Label("还没发现设备。请在对方电脑上也打开添加页。"));
                foreach (var item in s.Candidates)
                    Add(ActionButton(item.Name + "   ·   " + item.Address, () => link.Run(new("pair",item.Address))));
                Add(new Expander { Header = "手动连接", Content = Row(address,
                    ActionButton("连接此 IPv4 地址", () => link.Run(new("pair",address.Text)))) });
            }
            Add(ActionButton("拒绝并取消", () => link.Run(new("cancel","",s.Ticket))));
            return;
        }
        if (s.Selected != "") Add(ActionButton("停止并断开", () => link.Run(new("stop"))));
        var peer = s.Peers.FirstOrDefault(p => p.Id == selection);
        if (peer == null)
        {
            Add(new Border {
                CornerRadius = new CornerRadius(16), Padding = new Thickness(24), Margin = new Thickness(0,16,0,22),
                Background = new LinearGradientBrush(Color.FromArgb(45,65,145,255),Color.FromArgb(22,0,180,170),30),
                Child = Label(s.Name + "\n本机  ·  " + s.Id[..12],22)
            });
            Add(Label("连接与隐私",20));
            Add(Label("仅在添加设备时公开本机名称，限时 90 秒。"));
            Add(Label("配对后默认关闭所有权限。断开后可添加另一台设备。"));
            Add(Label("选择已连接设备，两端分别开始共享新复制的文本或图片。"));
            Add(new Expander { Header = "可配置的功能", Content = Label(string.Join("  ·  ",s.Features)) });
            return;
        }
        string id = peer.Id;
        alias.Text = peer.Alias;
        Add(Label(peer.Name + "  ·  " + id[..12],20));
        if (s.Online != id) Add(ActionButton("连接", () => link.Run(new("connect","",id)),true));
        var options = new StackPanel();
        options.Children.Add(Row(alias,ActionButton("保存备注", () => link.Run(new("alias",alias.Text,id)))));
        options.Children.Add(Row(address,ActionButton("验证新地址并连接", () => link.Run(new("connect",address.Text,id)))));
        Add(new Expander { Header = "本机备注与地址  ·  " + peer.Address, Content = options });
        if (s.Online == id && s.Clipboard)
        {
            if (s.InputAvailable)
            {
                Add(Label("键鼠控制",20));
                Add(Label("允许对方操作整个 Windows 桌面。请先暂停其他键鼠共享工具。本机按住 Esc 可立即停止。"));
                var control = ActionButton(s.InputWanted ? (s.InputSession == "" ? "取消等待键鼠" : "停止接收键鼠") : "开始接收键鼠",
                    () => link.Run(RemoteInput.Toggle(s)),s.InputWanted);
                control.IsEnabled = peer.Grants.Contains("接收键鼠输入");
                Add(control);
            }
            Add(Label("剪贴板",20));
            Add(Label("仅同步开始后新复制的内容，接收会覆盖本机剪贴板。请在对方开启对应方向。敏感标记无法识别所有密码。"));
            var actions = new WrapPanel();
            foreach (var grant in new[] {"发送文本","接收文本","发送图片","接收图片"})
            {
                bool on = s.Wanted.Contains(grant);
                var title = s.Sharing.ContainsKey(grant) ? "停止" : on ? "取消等待 · " : "开始";
                var button = ActionButton(title + grant, () => link.Run(new(on ? "pause":"share",grant,id)),on);
                button.IsEnabled = peer.Grants.Contains(grant);
                actions.Children.Add(button);
            }
            Add(actions);
            if (s.Wanted.Length > 0) Add(ActionButton("停止剪贴板", () => link.Run(new("pauseClipboard"))));
        }
        Add(Label("本机授权",20));
        Add(Label("发送至该设备或接收它的数据。勾选后还需开始共享。取消勾选即撤权。其他功能暂时只保存许可。"));
        foreach (var feature in s.Features)
        {
            var title = Label(feature);
            title.Width = 160;
            var row = Row(title);
            foreach (var direction in new[] {"发送","接收"})
            {
                var grant = direction + feature;
                var check = new CheckBox { Content = direction, IsChecked = peer.Grants.Contains(grant), Width = 115 };
                check.Click += (_,_) => link.Run(new(check.IsChecked == true ? "allow" : "deny",grant,id));
                row.Children.Add(check);
            }
            Add(row);
        }
        if (s.Online == id && peer.Grants.Length > 0)
        {
            var checks = new WrapPanel();
            foreach (var grant in peer.Grants)
                checks.Children.Add(ActionButton(grant, () => link.Run(new("check",grant,id))));
            Add(new Expander { Header = "核对双方权限（仅检查）", Content = checks });
        }
        Add(ActionButton("解除配对", () => {
            if (MessageBox.Show(this,"解除配对并清除该设备的所有本机授权？","DualDesk",MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                link.Run(new("forget","",id));
        }));
    }
}
