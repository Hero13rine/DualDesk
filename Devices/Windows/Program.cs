using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Forms = System.Windows.Forms;

namespace Devices;

static class Program
{
    static System.Drawing.Icon? LoadTrayIcon()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("DualDesk.AppIcon.ico");
        return stream == null ? null : new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize);
    }

    internal static ImageSource? LoadBrandImage()
    {
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("DualDesk.AppIcon.ico");
        if (stream == null) return null;
        var decoder = System.Windows.Media.Imaging.BitmapDecoder.Create(
            stream,
            System.Windows.Media.Imaging.BitmapCreateOptions.PreservePixelFormat,
            System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
        return decoder.Frames.OrderByDescending(f => f.PixelWidth).FirstOrDefault();
    }
    [STAThread]
    static void Main(string[] args)
    {
#pragma warning disable WPF0001 // Follow the OS Fluent theme on .NET 10.
        ScreenService.SetProcessDpiAwarenessContext(new IntPtr(-4));
        if(args is ["--inspect"]){
            Console.WriteLine(FixedDisplay.Controller.Inspect());
            return;
        }
        if(args is ["--layout-watch",var parent] && int.TryParse(parent,out var pid)){
            FixedDisplay.Controller.Watch(pid);
            return;
        }
        var app = new Application { ThemeMode = ThemeMode.System };
#pragma warning restore WPF0001
        try
        {
            using var link = new Link(Path.Combine(Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData), "DualDeskDevices"), initialSuspension:[DesktopSession.Desktop], macPicture:true,samePicture:true, capture:screen=>new PictureSource(screen), receiver:new InputSink(RemoteInput.Send) { Desktop = RemoteInput.Desktop, Focused=RemoteInput.Focused });
            using var hardware=new FixedDisplay.Controller(link,app.Dispatcher);
            ScreenService.Refresh(link);
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged+=(_,_)=>app.Dispatcher.InvokeAsync(()=>{
                ScreenService.Refresh(link);
                hardware.Recheck();
            });
            Microsoft.Win32.SystemEvents.PowerModeChanged+=(_,e)=>{
                if(e.Mode==Microsoft.Win32.PowerModes.Resume) app.Dispatcher.InvokeAsync(hardware.Recheck);
            };
            long escapeStart = 0;
            using var escape = new System.Threading.Timer(_ => {
                if (!RemoteInput.Escape) { escapeStart = 0; return; }
                var current = link.View();
                if (!current.InputWanted || current.Shared && !current.Across) { escapeStart = 0; return; }
                if (escapeStart == 0) escapeStart = Environment.TickCount64;
                if (Environment.TickCount64 - escapeStart >= 650) link.Run(new("endInput","",current.InputSession));
            });
            link.Changed += state => escape.Change(state.InputWanted && (!state.Shared || state.Across) ? 0 : -1,30);
            using var customIcon = LoadTrayIcon();
            using var tray = new Forms.NotifyIcon {
                Icon = customIcon ?? System.Drawing.SystemIcons.Application, Visible = true,
                Text = "DualDesk · 暂无共享", ContextMenuStrip = new Forms.ContextMenuStrip()
            };
            using var bridge = new ClipboardBridge(link,app.Dispatcher);
            using var parking = new CursorParking();
            using var edgeSender = new MacEdge(link);
            var viewer=new PictureViewer(link,app.Dispatcher);
            using var fileDrag=new DesktopFileDrag(link);
            edgeSender.CheckFilePress=fileDrag.CheckPress;
            edgeSender.InPicture=()=>viewer.Controlling || fileDrag.Occupied;
            var window = new Dashboard(link);
            void Restore() { window.Show(); window.WindowState = WindowState.Normal; window.Activate(); }
            tray.MouseClick += (_,e) => { if(e.Button==Forms.MouseButtons.Left) Restore(); };
            var menu=tray.ContextMenuStrip;
            TrayPanel? panel=null;
            menu.Opening+=(_,e)=>{
                e.Cancel=true;
                app.Dispatcher.InvokeAsync(()=>{
                    panel?.Close();
                    panel=new TrayPanel(link,hardware,Restore);
                    panel.Closed+=(_,_)=>panel=null;
                    panel.Show();
                });
            };
            string pendingDisplay="", pendingRequest = "", pendingPicture="", pendingFile="";
            tray.BalloonTipClicked += (_,_) => Restore();
            link.Changed += s => app.Dispatcher.InvokeAsync(() => {
                if (s.InputRequest != "" && pendingRequest != s.InputRequest && !window.IsActive)
                    tray.ShowBalloonTip(5000,"DualDesk","收到键鼠请求，打开设备中心查看并决定是否允许。",Forms.ToolTipIcon.Info);
                pendingRequest = s.InputRequest;
                if (s.Picture is {Live:false,Sending:true} ask && pendingPicture!=ask.Token && !window.IsActive)
                    tray.ShowBalloonTip(5000,"DualDesk","收到画中画请求，请在设备中心核对屏幕。",Forms.ToolTipIcon.Info);
                pendingPicture=s.Picture?.Token ?? "";
                if(s.TransferFile is {Phase:"wait"} file && file.Token!=pendingFile && !window.IsActive)
                    tray.ShowBalloonTip(5000,"DualDesk","收到文件，请在设备中心选择保存位置。",Forms.ToolTipIcon.Info);
                pendingFile=s.TransferFile?.Token ?? "";
                if(s.Hardware is {Phase:"offer"} offer && pendingDisplay!=offer.Token){
                    pendingDisplay=offer.Token;
                    Restore();
                }
                hardware.Update(s);
                parking.Update(s);
                viewer.Update(s);
                edgeSender.Update(s);
                fileDrag.Update(s);
                var tip = s.Online == "" ? "DualDesk · 未连接 · 暂无共享" : "DualDesk · 已连接 · " + Dashboard.Sharing(s);
                if(tip.Length>127)tip=tip[..126]+"…";
                if(tray.Text!=tip)tray.Text=tip;
                window.Render(s);
            });
            // Install the adapters before a verified desktop can resume the first connection.
            using var desktop=new DesktopSession(link);
            app.Run(window);
        }
        catch (Exception)
        {
            MessageBox.Show("无法启动设备服务。请检查是否重复启动、端口被占用或配置不可读。","DualDesk");
        }
    }
}

sealed partial class Dashboard : Window
{
    readonly Link link;
    readonly DesktopPanel board;
    int flash;
    bool settingsOpen;
    string section="通用";
    internal void SettingsPage(string title,Snapshot current)
    {
        section=title;
        settingsOpen=true;
        detail.ScrollToTop();
        signature="";
        Render(current);
    }
    string editingPeer="";
    readonly StackPanel sidebar = new() { Margin = new Thickness(16,28,16,16) };
    readonly StackPanel page = new();
    readonly TextBlock status = Label("");
    readonly TextBlock timer = Label("");
    readonly TextBox address = new() { MinWidth = 210, MaxLength = 15 };
    readonly TextBox alias = new() { MinWidth = 210, MaxLength = 40 };
    string selection = "", previous = "", signature = "", lastRequest = "", lastPicture = "";
    readonly ScrollViewer detail = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    public Dashboard(Link service)
    {
        link = service;
        board=new(service);
        Title = "DualDesk";
        if (Program.LoadBrandImage() is { } brand) Icon = brand;
        Width = 1060; Height = 790; MinWidth = 810; MinHeight = 550;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        var root = new DockPanel();
        var rail = new Border {
            Background = new SolidColorBrush(Color.FromArgb(18,60,125,205)), Width = 216,
            Child = new ScrollViewer { Content = sidebar, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        DockPanel.SetDock(rail,Dock.Left);
        root.Children.Add(rail);
        detail.Content = new StackPanel { Margin = new Thickness(32,28,32,32), Children={page,sceneSlot} };
        root.Children.Add(detail);
        Content = root;
        PreviewKeyDown+=(_,e)=>{
            if (e.Key==System.Windows.Input.Key.N &&
                System.Windows.Input.Keyboard.Modifiers==System.Windows.Input.ModifierKeys.Control &&
                link.View().Online=="" && link.View().Remaining==0)
            {
                address.Clear();
                link.Run(new("add"));
                e.Handled=true;
            }
        };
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
    internal void Desktop(Snapshot state)
    {
        settingsOpen=false;
        signature="";
        detail.ScrollToTop();
        Render(state);
    }

    void Select(string value,bool settings=false)
    {
        settingsOpen=settings;
        section="通用";
        detail.ScrollToTop();
        selection = value;
        signature = "";
        address.Clear();
        Render(link.View());
    }

    static string ClipboardStatus(Snapshot s)
    {
        if (s.Wanted.Length == 0) return "两端开启后，同步新复制的内容。";
        if (s.Sharing.Count == 0) return "等待另一台电脑开启同步";
        var active = new System.Collections.Generic.List<string>();
        foreach (var kind in new[]{"文本","图片"})
        {
            bool send = s.Sharing.ContainsKey("发送"+kind), receive = s.Sharing.ContainsKey("接收"+kind);
            if (send || receive) active.Add((send && receive ? "双向同步" : send ? "发送" : "接收") + kind);
        }
        return string.Join("、",active) + (s.Sharing.Count < s.Wanted.Length ? " · 其余项目等待另一台电脑开启" : "");
    }
    public static string Sharing(Snapshot s) {
        var items = new System.Collections.Generic.List<string>();
        if (s.TransferFile!=null) items.Add("文件传输");
        if(s.FileClipboard is { } files && (files.Copy || files.Paste))items.Add(ClipboardFilesStatus(files));
        if (s.Picture!=null) items.Add(!s.Picture.Sending ? (s.Picture.Live ? "正在查看屏幕":"等待共享屏幕") : s.Picture.Live ? "正在共享屏幕" : "画中画待确认");
        if (s.Wanted.Length > 0) items.Add(ClipboardStatus(s));
        if (s.Shared) items.Add(s.OnMac ? "正在使用本机键鼠" : s.Across ? "正在使用 "+s.DeviceTitle()+" 的键鼠" : "键鼠共享就绪");
        else if (s.ReverseRequest!="") items.Add(s.ReverseToken=="" ? "等待 Mac 允许" : s.MacEdge ? (s.OnMac ? "正在控制 Mac · Esc 停止" : "跨屏到 Mac 已就绪") : "Mac 控制区已就绪");
        if (s.InputRequest != "") items.Add("键鼠待确认");
        if (!s.Shared && s.InputWanted) items.Add(s.InputSession == "" ? "等待键鼠" : s.Edge == "" ? "接收键鼠" : s.Across ? "跨屏控制中" : "跨屏就绪");
        return items.Count == 0 ? "暂无共享" : string.Join("、",items);
    }
    static UIElement LayoutPreview(string mac,string windows,string side)
    {
        var grid = new UniformGrid { Columns = side is "left" or "right" ? 2 : 1 };
        Border Card(string name,string caption,bool local)
        {
            var label = Label(name + "\n" + caption);
            label.TextAlignment = TextAlignment.Center;
            label.TextWrapping = TextWrapping.NoWrap;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            return new Border { Child = label, Margin = new Thickness(3), Padding = new Thickness(6),
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(local ? (byte)42 : (byte)18,60,125,205)) };
        }
        var source = Card(mac,"Mac · 提供键鼠",false);
        var target = Card(windows,"Windows · 本机",true);
        bool first = side is "left" or "top";
        grid.Children.Add(first ? target : source);
        grid.Children.Add(first ? source : target);
        return grid;
    }

    public void Render(Snapshot s)
    {
        if (flash!=s.Flash) { flash=s.Flash; ScreenService.Identify(s.Monitors); }
        status.Text = s.Status;
        status.Visibility=s.Online=="" || !s.Modern ||
            new[]{"失败","异常","超时","拒绝","无法","不兼容"}.Any(s.Status.Contains) ? Visibility.Visible : Visibility.Collapsed;
        timer.Text = "剩余 " + s.Remaining + " 秒";
        if (previous != s.Online && s.Online != "") {selection=s.Online; section="通用";}
        if (signature=="" && previous=="" && selection=="" && !IsLoaded) selection=s.Selected;
        if (s.Hardware?.Phase=="offer" || s.InputRequest != "" && lastRequest != s.InputRequest || s.Picture is {Live:false,Sending:true} ask && ask.Token!=lastPicture)
        {
            selection = s.Online;
            settingsOpen=false;
            detail.ScrollToTop();
        }
        lastRequest = s.InputRequest;
        lastPicture=s.Picture?.Token ?? "";
        previous = s.Online;
        // Keep the text field and keyboard focus stable across discovery ticks.
        // Only gesture identity affects buttons. Keep the controls stable as
        // point and acknowledgment state change at native pointer rates.
        static DragView? Stable(DragView? v)=>v==null?null:
            v with {Point=new("",0,0),Step=0,Released=false,Ready=false,Confirmed=false};
        var drag=s.FileDrag;
        var next = System.Text.Json.JsonSerializer.Serialize(s with { Remaining = Math.Min(1,s.Remaining), Status = "",
            FileDrag=drag==null?null:drag with {Incoming=Stable(drag.Incoming),Outgoing=Stable(drag.Outgoing)} });
        if (signature == next) return;
        signature = next;
        sidebar.Children.Clear();
        page.Children.Clear();
        UpdateScene(s);
        void Add(UIElement item) => page.Children.Add(item);
        void Nav(string title, Action action, bool accent = false)
        {
            var button = ActionButton(title,action,accent);
            button.IsEnabled = s.Remaining == 0;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Content = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
            sidebar.Children.Add(button);
        }
        if (Icon != null)
        {
            var badge = new Image {
                Source = Icon, Width = 24, Height = 24,
                Margin = new Thickness(0,0,8,4), VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(badge, BitmapScalingMode.HighQuality);
            sidebar.Children.Add(Row(badge, Label("DualDesk",22)));
        }
        else sidebar.Children.Add(Label("DualDesk",22));
        Nav("我的桌面", () => Select(""));

        sidebar.Children.Add(Label("我的设备"));
        foreach (var p in s.Peers)
            Nav((p.Alias == "" ? p.Name : p.Alias) + "\n" + (p.Id == s.Online ? "已连接" : "离线"), () => Select(p.Id));
        if (s.Online == "") Nav("＋  添加设备", () => { address.Clear(); link.Run(new("add")); },true);
        sidebar.Children.Add(new Separator {Margin=new Thickness(0,16,0,10)});
        Nav("设置",()=>Select(selection,true),settingsOpen);
        var online = s.Peers.FirstOrDefault(p => p.Id == s.Online);
        var header=new DockPanel();
        if(s.Selected!="")
        {
            var disconnect=ActionButton("断开连接",()=>link.Run(new("stop")));
            DockPanel.SetDock(disconnect,Dock.Right);
            header.Children.Add(disconnect);
        }
        header.Children.Add(Label(online==null ? "未连接" : (online.Alias=="" ? online.Name : online.Alias)+"  ·  已加密连接",18));
        Add(header);
        Add(status);
        if(s.Modern && s.InputRequest!="")
        {
            bool pad=s.RequestedEdge=="";
            Add(Label(pad ? "允许这台 Mac 通过控制区操作 Windows？" : "允许这台 Mac 跨屏控制 Windows？",17));
            if (pad) Add(Label("控制范围为整个 Windows 桌面，可在设备权限中撤销。"));
            Add(Row(ActionButton("允许并记住",()=>link.Run(new(pad?"trustPad":"always",s.InputRequest,s.Online)),true),
                ActionButton("拒绝",()=>link.Run(new("rejectInput",s.InputRequest,s.Online)))));
        }
        if (s.ReverseToken!="" && !s.MacEdge)
            Add(ActionButton("停止窗口控制",()=>link.Run(new("stopMac",s.ReverseRequest,s.Online))));
        if (s.InputWanted && s.Edge=="")
            Add(ActionButton("停止窗口控制",()=>link.Run(new("endInput","",s.InputSession))));
        if (s.Remaining > 0)
        {
            Add(Label("添加设备",26));
            Add(timer);
            if (s.Code != "")
            {
                Add(Label(s.Pending));
                Add(Label(s.Code,36));
                if (s.Confirmed) Add(Label("已确认，等待另一台电脑确认"));
                else {
                    Add(Label("仅连接你自己的可信电脑。配对后，双方可查看所有屏幕、控制键鼠、共享剪贴板、传输文件和交接显示器，无需逐项确认。功能按需使用，可在设置中关闭或解除配对。"));
                    Add(ActionButton("核对码一致，配对并信任全部功能",()=>link.Run(new("pairAll","",s.Ticket)),true));
                }
            }
            else
            {
                Add(Label("本机地址    " + string.Join("    ",s.Addresses)));
                if (s.Candidates.Length == 0) Add(Label("还没发现设备。请在另一台电脑上也打开添加页。"));
                foreach (var item in s.Candidates)
                    Add(ActionButton(item.Name + "   ·   " + item.Address, () => link.Run(new("pair",item.Address))));
                Add(new Expander { Header = "手动连接", Content = Row(address,
                    ActionButton("连接此 IPv4 地址", () => link.Run(new("pair",address.Text)))) });
            }
            Add(ActionButton("拒绝并取消", () => link.Run(new("cancel","",s.Ticket))));
            return;
        }
        var peer = selection=="" ? online : s.Peers.FirstOrDefault(p => p.Id == selection);
        if(s.Hardware is {} active && (active.Phase!="idle" || s.Switching)) Add(HardwarePanel(s,active));
        else if(!settingsOpen && s.Hardware is {Note.Length:>0} idle) Add(Label(idle.Note));
        if(s.Handoff is {Phase.Length:>0}) Add(DisplayPanel(s));
        if(settingsOpen)
        {
            if(online!=null && s.TransferFile!=null) Add(FilesPanel(s,online));
            if(s.Picture is {} live)
                Add(Row(Label(live.Sending ? "屏幕共享中  ":"画中画  "),ActionButton("停止",()=>link.Run(new("closePicture",live.Token,s.Online)))));
            Add(Row(Label("设置    ",26),ActionButton("返回桌面",()=>Desktop(link.View()))));
            if(peer!=null && peer.Id==s.Online && s.Modern){
                var tabs=new WrapPanel();
                foreach(string title in new[]{"通用","文件","屏幕","场景"})
                    tabs.Children.Add(ActionButton(title,()=>SettingsPage(title,link.View()),title==section));
                Add(tabs);
                switch(section){
                    case "文件":
                        if(s.CanFiles)Add(FileSettings(s));
                        else Add(Label("当前连接不支持文件传输。"));
                        return;
                    case "屏幕":
                        ScreenSettings(s,peer);
                        return;
                    case "场景": return; // sceneSlot follows the page and retains edits through progress updates.
                }
            }
            var general=new StackPanel();
            general.Children.Add(Label("通用",18));
            general.Children.Add(ScreenService.Login());
            if(s.LastStop!="") general.Children.Add(Label("最近一次中断    "+s.LastStop,13));
            Add(Section(general));
            if(peer==null) { Add(Label("从侧栏选择一台设备，再打开设置管理它的权限和地址。")); return; }
            DeviceOptions(s,peer);
            return;
        }
        Add(Row(Label("屏幕排列    ",20),ActionButton("识别屏幕",()=>link.Run(new("identify"))),
            ActionButton("−",()=>board.Zoom(1/1.2)),ActionButton("适应",()=>board.Zoom(0)),ActionButton("＋",()=>board.Zoom(1.2))));
        var last=s.Online=="" ? s.Peers.FirstOrDefault(p=>p.Id==selection)?.LastDesk : null;
        if (last!=null) Add(Label(s.DeviceTitle()+" 离线 · 上次的屏幕排列"));
        board.Update(s,last);
        Add(board);
        if (s.Board!=null) Add(Label(s.Board.FitSide!="" ? "两端对齐 · 拖动可换边，沿绿色接缝跨屏":"拖动调整位置，沿绿色接缝跨屏",12));
        if (peer == null)
        {
            Add(new Border {
                CornerRadius = new CornerRadius(16), Padding = new Thickness(24), Margin = new Thickness(0,16,0,22),
                Background = new LinearGradientBrush(Color.FromArgb(45,65,145,255),Color.FromArgb(22,0,180,170),30),
                Child = Label(s.Name + "\n本机  ·  " + s.Id[..12],22)
            });

            Add(Label("仅在添加设备时公开本机名称，限时 90 秒。"));
            Add(Label("核对一次配对码，按需开启共享。"));
            Add(Label("选择设备即可管理键鼠和剪贴板。"));

            return;
        }
        string id = peer.Id;
        if (s.Online==id && s.Picture is {Sending:true} picture)
        {
            var m=picture.Screen;
            int number=Array.IndexOf(s.Monitors,m)+1;
            Add(Label((picture.Live ? "正在共享" : "请求查看")+" · 屏幕 "+number+"   "+m.W+" × "+m.H,18));
            Add(Label("仅共享此屏幕画面。键鼠权限单独管理。"));
            var stop=ActionButton(picture.Live ? "停止共享屏幕":"拒绝",()=>link.Run(new("closePicture",picture.Token,id)));
            Add(picture.Live ? stop : Row(ActionButton("允许共享此屏幕并记住",()=>link.Run(new("showScreen",picture.Token,id)),true),
                stop,ActionButton("显示屏幕编号",()=>ScreenService.Identify(s.Monitors))));
        }
        if(s.Online==id && s.Picture is {Sending:false} view) {
            int number=Array.IndexOf(s.Board!.Source,view.Screen)+1;
            Add(Label((view.Live ? "正在查看":"等待共享")+" · 屏幕 "+number,18));
            Add(ActionButton(view.Live ? "停止画中画":"取消查看",()=>link.Run(new("closePicture",view.Token,id))));
        } else if(s.Online==id && s.Picture==null) {
            var actions=new WrapPanel();
            foreach(var choice in s.ScreenMenu ?? [])
                if(choice.Kind is "watch" or "dual" or "wide" or "takeDisplay")
                    actions.Children.Add(ActionButton(choice.Title,()=>link.Run(new("screenShortcut",choice.Key,id))));
            Add(actions);
        }
        if(s.Online==id && s.Modern) Add(SharingPanel(s,peer));
        if(s.Online==id && s.CanFiles) Add(FilesPanel(s,peer));
        if (s.Online != id)
            Add(Row(Label(peer.Name+"   ",18),ActionButton("连接", () => link.Run(new("connect","",id)),true)));
        if (s.Online == id && s.Clipboard && !s.Modern)
        {
            if (s.InputAvailable)
            {
                bool pending = s.InputRequest != "";
                Add(Label(pending ? "键鼠共享请求" : "键鼠共享",20));
                var side = pending ? s.RequestedEdge : s.Edge;
                if (side != "") Add(LayoutPreview(peer.Alias == "" ? peer.Name : peer.Alias,s.Name,side));
                if (s.InputRequests && !pending && !s.InputWanted)
                    Add(Label("请在 Mac 上摆放设备并发起请求。你可以在这里同意或拒绝。"));
                else
                {
                    Add(Label((pending && side == "" ? "窗口控制区请求。" : "") +
                        "允许 Mac 操作整个 Windows 桌面。请先暂停其他键鼠共享工具。本机按住 Esc 约一秒可停止。"));
                    if (pending) Add(Label("仅记住此设备的当前控制方式，可在设备权限中撤销。"));
                    var title = pending ? "允许并记住" : s.InputWanted ?
                        (s.InputSession == "" ? "取消等待键鼠" : "停止键鼠共享") : "开启键鼠共享";
                    var control = ActionButton(title, () => link.Run(pending ? new Command("trustLegacy",s.InputRequest,id) : RemoteInput.Toggle(s)),pending || s.InputWanted);
                    if (pending)
                        Add(Row(control,ActionButton("拒绝",()=>link.Run(new("rejectInput",s.InputRequest,id)))));
                    else Add(control);
                }
            }
            Add(Label("剪贴板",20));
            Add(Label(ClipboardStatus(s)));
            if (s.Wanted.Length < 4)
            {
                var quick = Row(ActionButton("双向同步文本和图片",()=>link.Run(new("sync","全部",id)),true));
                if (!s.Wanted.Contains("发送文本") || !s.Wanted.Contains("接收文本"))
                    quick.Children.Add(ActionButton("双向同步文本",()=>link.Run(new("sync","文本",id))));
                Add(quick);
            }
            var actions = new WrapPanel();
            foreach (var grant in new[] {"发送文本","接收文本","发送图片","接收图片"})
            {
                bool on = s.Wanted.Contains(grant);
                var title = s.Sharing.ContainsKey(grant) ? "停止" : on ? "取消等待 · " : "开始";
                var button = ActionButton(title + grant, () => link.Run(new(on ? "pause":"share",grant,id)),on);
                button.IsEnabled = peer.Grants.Contains(grant);
                actions.Children.Add(button);
            }
            Add(new Expander { Header = "单向共享", Content = actions });
            if (s.Wanted.Length > 0) Add(ActionButton("停止剪贴板", () => link.Run(new("pauseClipboard"))));
        }
    }

    static Border Section(UIElement content)=>new() {
        Child=content,Padding=new Thickness(18,12,18,12),Margin=new Thickness(0,8,0,8),
        Background=new SolidColorBrush(Color.FromArgb(12,100,136,174)),
        BorderBrush=new SolidColorBrush(Color.FromArgb(38,100,136,174)),
        BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(14)
    };

    void ScreenSettings(Snapshot s,PeerView peer)
    {
        string id=peer.Id;
        var group=new StackPanel();
        void Add(UIElement item)=>group.Children.Add(item);
        page.Children.Add(Section(group));
        if(s.Online==id && s.Board is {} map)
        {
            if(s.CanFit)
            {
                bool fitted=map.FitSide!="";
                var mode=new ComboBox { ItemsSource=new[]{"两端对齐","自定义"},SelectedIndex=fitted?0:1,
                    Width=200,Margin=new Thickness(24,0,0,0) };
                mode.SelectionChanged+=(_,_)=>{
                    if(mode.SelectedIndex>=0 && (mode.SelectedIndex==0)!=fitted)
                        link.Run(new("alignment",mode.SelectedIndex==0?"fit":"custom",id));
                };
                Add(Row(Label("跨屏方式"),mode));
                Add(Label(fitted ? "沿相邻边按比例跨屏。切回自定义可恢复原来的错位排列。" :
                    "按画板上的位置跨屏，只有绿色接缝可以通过。拖动屏幕组调整位置。",13));
            }
            else Add(Label("两台电脑都升级后可选择跨屏方式。",13));
            Add(new Separator {Margin=new Thickness(0,8,0,8)});
        }
        Add(new PictureChoice(s.ViewOnly,s.PictureWarning,enabled=>{
            link.Run(new("viewOnly",enabled ? "on":"off"));
            var state=link.View();
            return (state.ViewOnly,state.PictureWarning);
        }));
        if(s.Hardware is {Phase:"idle"} hw && !s.Switching)Add(HardwarePanel(s,hw));
        if(s.Handoff is {Phase:""} && s.Hardware?.Phase is null or "idle") Add(DisplayPanel(s));
    }

    void DeviceOptions(Snapshot s, PeerView peer)
    {
        string id=peer.Id;
        if(editingPeer!=id) { alias.Text=peer.Alias; address.Clear(); editingPeer=id; }
        var group=new StackPanel();
        group.Children.Add(Label(peer.Alias=="" ? peer.Name : peer.Alias,18));
        void Add(UIElement item)=>group.Children.Add(item);
        page.Children.Add(Section(group));
        if(s.Online==id && s.Modern){
            if(peer.FullyTrusted)Add(Label("已信任全部功能"));
            else {
                Add(Label("仅用于自己的电脑。信任后可直接查看所有屏幕、控制键鼠、共享剪贴板、传文件和交接显示器，保留现有开关。"));
                Add(ActionButton("信任全部功能",()=>link.Run(new("trustDevice","",id))));
            }
        }
        var options = new StackPanel();
        options.Children.Add(Label(peer.Name+"  ·  "+id[..12]));
        options.Children.Add(Row(alias,ActionButton("保存备注", () => link.Run(new("alias",alias.Text,id)))));
        options.Children.Add(Label(peer.Address));
        options.Children.Add(Row(address,ActionButton("验证新地址并连接", () => link.Run(new("connect",address.Text,id)))));
        Add(new Expander { Header = "设备详情与地址", Content = options });
        var advanced = new StackPanel();
        if (s.Online==id && s.SamePlatform)
            advanced.Children.Add(Label("两台 Windows 电脑之间可使用双向跨屏，暂不支持窗口控制区。"));
        else if (s.Online==id && s.PadBlocked)
            advanced.Children.Add(Label("窗口控制区暂不可用，请先在两端关闭键鼠共享。"));
        else if (s.ReverseAvailable && s.Online==id && !s.InputWanted && s.InputRequest=="" && s.ReverseRequest=="")
            advanced.Children.Add(ActionButton("打开 Mac 主屏控制区",()=>{
                link.Run(new("requestMac","",s.Online));
                var current=link.View();
                if (current.ReverseRequest!="" && !current.MacEdge) new MacPad(link,current) { Owner=this }.Show();
            }));
        if(s.Modern && s.Online==id)
            foreach(var direction in peer.Grants.Where(g=>g.EndsWith("文本") || g.EndsWith("图片")))
            {
                bool on=s.Wanted.Contains(direction);
                advanced.Children.Add(ActionButton((on?"停止":"开启")+direction,()=>link.Run(new(on?"pause":"rememberDirection",direction,id))));
            }
        Add(new Expander { Header = "共享权限与控制区", Content = advanced });
        advanced.Children.Add(Label("取消勾选会停止对应方向并清除相关许可。关闭接收文件还会清除接收目录设置。"));
        foreach (var feature in s.Features.Where(f=>f is "键鼠输入" or "文本" or "图片" or "屏幕画面" or "文件" or "显示交接"))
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
            advanced.Children.Add(row);
        }
        if (s.Online == id && peer.Grants.Length > 0)
        {
            var checks = new WrapPanel();
            foreach (var grant in peer.Grants)
                checks.Children.Add(ActionButton(grant, () => link.Run(new("check",grant,id))));
            advanced.Children.Add(new Expander { Header = "核对两台电脑的权限（仅检查）", Content = checks });
        }
        Add(ActionButton("解除配对", () => {
            if (MessageBox.Show(this,"解除配对并清除该设备的所有本机授权？","DualDesk",MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                link.Run(new("forget","",id));
        }));
    }
}
