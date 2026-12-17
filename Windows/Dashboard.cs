#if WINDOWS
using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;

sealed class Dashboard:Form {
    static readonly Color Ink=Color.FromArgb(25,38,61),Muted=Color.FromArgb(79,98,123),
        Blue=Color.FromArgb(27,91,189),Green=Color.FromArgb(0,114,92);
    readonly Label connection,layout,details,hint,local;
    readonly Button mac,dual,single,restore;
    readonly CheckBox input,login;
    public bool AllowExit;
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);
    static Icon Logo() {
        using var image=new Bitmap(64,64);
        using var g=Graphics.FromImage(image);
        g.SmoothingMode=SmoothingMode.AntiAlias;
        using var brush=new SolidBrush(Blue);
        g.FillEllipse(brush,0,0,64,64);
        using var pen=new Pen(Color.White,4);
        g.DrawRectangle(pen,12,20,26,19);
        g.FillRectangle(brush,31,27,18,22);
        g.DrawRectangle(pen,31,27,18,22);
        var handle=image.GetHicon();
        try {using var icon=Icon.FromHandle(handle);return (Icon)icon.Clone();}
        finally {DestroyIcon(handle);}
    }
    Label TextAt(string text,int x,int y,int w,int h,float size=10,bool bold=false) {
        var label=new Label{Text=text,Bounds=new Rectangle(x,y,w,h),TextAlign=ContentAlignment.MiddleLeft,
            ForeColor=bold?Ink:Muted,Font=new Font(Font.FontFamily,size,bold?FontStyle.Bold:FontStyle.Regular),AutoEllipsis=true};
        Controls.Add(label);return label;
    }
    Button ActionAt(string text,int x,int y,int width,Action action,bool primary=false) {
        var b=new Button{Text=text,Bounds=new Rectangle(x,y,width,primary?46:34),FlatStyle=FlatStyle.Flat,
            BackColor=primary?Blue:Color.White,ForeColor=primary?Color.White:Ink,Cursor=Cursors.Hand};
        b.FlatAppearance.BorderColor=Color.FromArgb(195,208,226);
        b.FlatAppearance.BorderSize=primary?0:1;
        b.Click+=(_,_)=>{action();RefreshState();};
        Controls.Add(b);return b;
    }
    CheckBox Choice(string title,int x,int y,Action<bool> apply) {
        var box=new CheckBox{Text=title,Bounds=new Rectangle(x,y,210,30)};
        box.Click+=(_,_)=>apply(box.Checked);
        Controls.Add(box);return box;
    }
    public Dashboard() {
        SuspendLayout();
        AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=new Font("Microsoft YaHei UI",10f);
        ForeColor=Ink;BackColor=Color.FromArgb(245,248,252);
        Text="DualDesk   ·   0.6.1";Icon=Logo();
        ClientSize=new Size(496,524);
        FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
        StartPosition=FormStartPosition.CenterScreen;
        TextAt("DualDesk",24,16,222,40,20,true);
        connection=TextAt("",240,23,232,30);
        connection.TextAlign=ContentAlignment.MiddleRight;
        layout=TextAt("",24,74,448,36,15,true);
        details=TextAt("",24,111,448,28);
        mac=ActionAt("Mac 主工作",24,159,216,()=>Tray.Request("Dell"),true);
        dual=ActionAt("Windows 双屏",256,159,216,()=>Tray.Request("Restore"),true);
        hint=TextAt("",24,211,448,44,9);
        TextAt("本机回退",24,266,150,30,11,true);
        local=TextAt("仅更改 Windows 输出，保留 HKC 输入源。",24,297,448,25,9);
        single=ActionAt("仅 Dell",24,330,216,()=>Tray.Local("Dell"));
        restore=ActionAt("恢复双屏",256,330,216,()=>Tray.Local("Restore"));
        input=Choice("允许画中画键鼠",24,391,Tray.SetInput);
        login=Choice("登录时启动",256,391,Tray.SetLogin);
        TextAt("配对指纹   "+Device.Fingerprint,24,434,445,26,9);
        TextAt("关闭窗口后继续运行。单击托盘图标可重新打开。",24,470,448,30,9);
        FormClosing+=(_,e)=>{
            if(!AllowExit && e.CloseReason==CloseReason.UserClosing){e.Cancel=true;Hide();}
        };
        ResumeLayout();
    }
    public void RefreshState() {
        var online=Tray.Online;
        connection.Text=online?"●  Mac 已认证":"○  等待 Mac 连接";
        connection.ForeColor=online?Green:Muted;
        var state=Screens.Read(out var dell,out var hkc);
        bool busy=Tray.Busy,valid=state is "Dell" or "Dual";
        bool script=File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HKCDisplaySwitch","Switch.ps1"));
        layout.Text=Wide.Running?"横屏画中画":state switch{"Dell"=>"Windows 仅使用 Dell","Dual"=>"Windows 双屏",_=>"请检查屏幕布局"};
        details.Text=valid && dell!=null ? $"Dell  {dell.Bounds.Width} × {dell.Bounds.Height}"+(hkc==null?"":$"     ·     HKC  {hkc.Bounds.Width} × {hkc.Bounds.Height}"):"需要 Dell 竖屏为主屏，HKC 为可选横屏。";
        hint.Text=Preview.Active?"正在使用画中画，请先关闭画中画再切换。":
            !script?"未找到 HKCDisplaySwitch 下的 Switch.ps1，屏幕切换已停用。":
            Tray.Note!=""?Tray.Note:busy?"正在切换，请稍候…":
            online?"由 Mac 同步切换输入源和桌面。请保持 Mac 内屏打开。":"Mac 离线时可用下方本机回退，按显示器按键选择输入源。";
        mac.Enabled=dual.Enabled=online && !busy && script && valid;
        single.Enabled=!busy && script && state=="Dual";
        restore.Enabled=!busy && script && state=="Dell";
        input.Checked=Live.InputAllowed;login.Checked=Tray.Login;
    }
}
#endif
