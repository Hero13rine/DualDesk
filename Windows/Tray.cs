#if WINDOWS
using Microsoft.Win32;

static class Tray {
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Prefs=@"Software\DualDesk";
    static readonly string Command="\""+Environment.ProcessPath+"\" --background";
    static long lastContact;
    static string status="等待 Mac";
    static string? local;
    static int busy;
    static readonly object gate=new();
    static string? requested,receipt;
    static long expiry;
    static string feedback="";
    static long until;
    public static bool Login {
        get {using var key=Registry.CurrentUser.OpenSubKey(RunKey);return key?.GetValue("DualDesk") as string==Command;}
    }
    public static bool Online => Interlocked.Read(ref lastContact)>0 && Environment.TickCount64-Interlocked.Read(ref lastContact)<12500;
    public static bool Busy => Volatile.Read(ref busy)!=0 || Preview.Active || Waiting;
    public static bool Waiting {get {lock(gate) return Environment.TickCount64<expiry;}}
    public static string Note {get {lock(gate) {
        if(!Waiting && (receipt!=null || requested!=null)) {
            receipt=requested=null;
            NoteFor("请求超时，请核对 Mac 状态和两端版本。");
        }
        return Environment.TickCount64<until ? feedback:"";
    }}}
    static void NoteFor(string message,int ms=7000) {
        lock(gate) {feedback=message;until=Environment.TickCount64+ms;}
    }
    public static void Authenticated()=>Interlocked.Exchange(ref lastContact,Environment.TickCount64);
    public static void Disconnected(){
        Interlocked.Exchange(ref lastContact,0);
        lock(gate){requested=receipt=null;expiry=0;}
    }
    public static void Status(string value)=>Interlocked.Exchange(ref status,value);
    public static string? Dequeue()=>Interlocked.Exchange(ref local,null);
    public static void Complete(string result) {
        NoteFor("本机操作 · "+result);
        Interlocked.Exchange(ref busy,0);
    }
    public static void Local(string mode) {
        if(Busy || Interlocked.Exchange(ref busy,1)!=0)return;
        Interlocked.Exchange(ref local,mode);
    }
    public static void Request(string mode) {
        if(!Online || Busy || mode is not ("Dell" or "Restore"))return;
        lock(gate){
            receipt=null;requested=mode;
            expiry=Environment.TickCount64+9000;
            NoteFor("等待 Mac 接收切换请求…",9000);
        }
    }
    public static void Outcome(string id,bool ok) {
        lock(gate) {
            if(id!=receipt || !Waiting)return;
            receipt=null;expiry=0;
            NoteFor(ok?"Mac 已确认切换完成。":"Mac 未确认切换，请检查输入源与屏幕布局。");
        }
    }
    public static string? TakeMode(string id) {
        lock(gate) {
            var action=requested;
            requested=null;
            if(action==null || !Waiting || !Online || Preview.Active) return null;
            receipt=id;expiry=Environment.TickCount64+20000;
            NoteFor("请求已发送，等待 Mac 确认…",20000);
            return action;
        }
    }
    public static void SetInput(bool enabled) {
        Live.InputAllowed=enabled;
        try {using var prefs=Registry.CurrentUser.CreateSubKey(Prefs);prefs.SetValue("Input",enabled?1:0,RegistryValueKind.DWord);}
        catch {NoteFor("键鼠权限已临时更改，无法保存。");}
    }
    public static void SetLogin(bool enabled) {
        try {
            using var run=Registry.CurrentUser.CreateSubKey(RunKey);
            if(enabled) run.SetValue("DualDesk",Command);
            else if(Login) run.DeleteValue("DualDesk",false);
        } catch {MessageBox.Show("无法更改登录启动设置。","DualDesk");}
    }

    public static void Run(bool background,Action work) {
        Application.EnableVisualStyles();
        using(var prefs=Registry.CurrentUser.OpenSubKey(Prefs))
            Live.InputAllowed=prefs?.GetValue("Input") is not 0;
        using var panel=new Dashboard();
        void Show(){panel.Show();panel.WindowState=FormWindowState.Normal;panel.Activate();panel.RefreshState();}
        using var menu=new ContextMenuStrip();
        var label=new ToolStripMenuItem("等待 Mac"){Enabled=false};
        menu.Items.Add(label);
        menu.Items.Add("打开控制面板",null,(_,_)=>Show());
        menu.Items.Add(new ToolStripSeparator());
        var mac=menu.Items.Add("Mac 主工作",null,(_,_)=>Request("Dell"));
        var win=menu.Items.Add("Windows 双屏",null,(_,_)=>Request("Restore"));
        var recovery=new ToolStripMenuItem("本机回退（不切换输入源）");
        recovery.DropDownItems.Add("仅 Dell",null,(_,_)=>Local("Dell"));
        recovery.DropDownItems.Add("恢复双屏",null,(_,_)=>Local("Restore"));
        menu.Items.Add(recovery);
        var input=new ToolStripMenuItem("允许画中画键鼠");
        input.Click+=(_,_)=>SetInput(!Live.InputAllowed);
        menu.Items.Add(input);
        var login=new ToolStripMenuItem("登录时启动");
        login.Click+=(_,_)=>SetLogin(!Login);
        menu.Items.Add(login);
        menu.Items.Add("退出 DualDesk",null,(_,_)=>{
            if(Busy){MessageBox.Show("请先关闭画中画并等待切换完成。","DualDesk");return;}
            panel.AllowExit=true;
            Application.ExitThread();
        });
        using var tray=new NotifyIcon {Icon=panel.Icon,Text="DualDesk",ContextMenuStrip=menu,Visible=true};
        tray.MouseClick+=(_,e)=>{if(e.Button==MouseButtons.Left)Show();};
        void Update() {
            var text=Online?Volatile.Read(ref status):"等待 Mac · 自动重连";
            label.Text=text;
            tray.Text="DualDesk · "+text;
            input.Checked=Live.InputAllowed;
            login.Checked=Login;
            mac.Enabled=win.Enabled=Online && !Busy;
            recovery.Enabled=!Busy;
            if(panel.Visible) panel.RefreshState();
        }
        using var timer=new System.Windows.Forms.Timer {Interval=650};
        menu.Opening+=(_,_)=>Update();
        timer.Tick+=(_,_)=>Update();
        timer.Start();
        _=Task.Run(work);
        if(!background) Show();
        try {Application.Run();} finally {tray.Visible=false;}
    }
}
#endif
