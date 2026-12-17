using System.Diagnostics;
using System.Security.Cryptography;
using System.Runtime.InteropServices;
using System.Text;

static class Agent {

    static readonly string Local=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DualDesk");
    static readonly string Script=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"HKCDisplaySwitch","Switch.ps1");
    static readonly ECDsa Controller=ECDsa.Create();
    static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    static bool IsPreview(string action) => Preview.IsHD(action) || action.StartsWith("LivePip:",StringComparison.Ordinal) || action.StartsWith("LiveAux:",StringComparison.Ordinal) || action.StartsWith("Preview:",StringComparison.Ordinal) || action.StartsWith("WidePip:",StringComparison.Ordinal);
    public static string? Validate(string text,long now) {
        var p=text.Split('|');
        if(p.Length!=4 || !long.TryParse(p[0],out var t) || t<now-12 || t>now+5 ||
           !Guid.TryParseExact(p[1],"D",out _) || !IsPreview(p[2]) && p[2] is not ("Status" or "Dell" or "Restore" or "Check" or "TestRestore")) return null;
        try {
            return Controller.VerifyData(Encoding.UTF8.GetBytes(string.Join('|',p[..3])),Convert.FromBase64String(p[3]),HashAlgorithmName.SHA256)
                ? p[2] : null;
        } catch(FormatException) {return null;}
    }
    static bool Claim(string id,string dir) {
        try {
            using var f = File.Open(Path.Combine(dir,id),FileMode.CreateNew,FileAccess.Write,FileShare.None);
            return true;
        } catch(IOException) {return false;}
    }
    static bool Run(string action) {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe")) {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(Script)!
        };
        foreach(var arg in new[]{"-NoProfile","-NonInteractive","-File",Script,action}) start.ArgumentList.Add(arg);
        using var p=Process.Start(start)!;
        if(!p.WaitForExit(9000)) {p.Kill(true); return false;}
        return p.ExitCode==0;
    }

    public static string Execute(string action) {
        string before=Screens.State();
        if(action=="Status") return before;
        if(before=="Blocked") return before;
        if(!File.Exists(Script)) return "Missing";
        if(action is "Check" or "TestRestore") return Run(action) ? "Validated" : "Failed";
        var goal=action=="Dell" ? "Dell" : "Dual";
        if(before==goal) return before;
        if(!Run(action=="Dell" ? "Check" : "TestRestore") || Screens.State()!=before || !Run(action)) return "Failed";
        for(int n=0;n<16;n++) {
            Thread.Sleep(250);
            if(Screens.State()==goal) return goal;
        }
        return "Unknown";
    }
    static void Check(bool pass) {if(!pass) throw new Exception("Test failed");}
    #if WINDOWS
    static string Describe(string state) => state switch {
        "Dell" or "DellWide" or "DellWide2"=>"仅 Dell",
        "Wide"=>"横屏画中画",
        "Dual"=>"Windows 双屏",
        "Missing"=>"缺少 Switch.ps1",
        "Blocked"=>"需检查显示器布局",
        "Failed"=>"脚本执行失败",
        "Validated"=>"配置校验通过",
        _=>"状态待确认"
    };
    static void LocalControl() {
        if(Wide.Running || Tray.Dequeue() is not string action) return;
        try {Tray.Complete(Describe(Execute(action)));}
        catch {Tray.Complete("本机切换失败");}
    }
    #endif
    [STAThread]
    public static void Main(string[] args) {
        #if !WINDOWS
        Device.Parse(File.ReadAllText("build/test/mock.pair"),Controller);
        if(args.Length==2 && args[0]=="--test") {
            var text=File.ReadAllText(args[1]);
            long t=long.Parse(text.Split('|')[0]);
            Check(Validate(text,t)=="Status");
            Check(Validate(text,t+13)==null && Validate(text,t-6)==null);
            Check(Validate(text.Replace("Status","Dell"),t)==null && Validate(text+"|x",t)==null);
            Check(Validate(text.Replace("Status","Other"),t)==null);
            var dir=Directory.CreateTempSubdirectory();
            var id=text.Split('|')[1];
            Check(Claim(id,dir.FullName) && !Claim(id,dir.FullName));
            dir.Delete(true);
            Console.WriteLine("PASS Swift -> .NET, expiry, tamper, whitelist, replay");return;
        }
        #endif
        #if WINDOWS
        Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
        #endif
        #if WINDOWS
        using var mutex=new Mutex(true,@"Local\DualDeskAgent",out var first);
        if(!first) { MessageBox.Show("DualDesk 已在运行。请先关闭旧版窗口或查看系统托盘。","DualDesk");return; }
        Directory.CreateDirectory(Local);
        if(!Device.Load(Local,Controller)) return;
        Tray.Run(args.Contains("--background"),() => {
            try { Wide.Recover(); } catch { Tray.Status("请检查 Dell 布局"); }
            while(true) {
                try { Connect(Local);Tray.Status("已断线，正在重连"); }
                catch(Exception e) { Tray.Status("等待 Mac · "+e.GetType().Name); }
                Tray.Disconnected();
                for(int i=0;i<15;i++){LocalControl();Thread.Sleep(200);}
            }
        });
        #endif
    }

    public static void Connect(string dir) {
        #if WINDOWS
        var host=Device.Mac;
        using var signer = new ECDsaCng(CngKey.Exists("DualDesk.Device") ? CngKey.Open("DualDesk.Device") : CngKey.Create(CngAlgorithm.ECDsaP256,"DualDesk.Device"));
        #else
        var host="127.0.0.1";
        using var signer=ECDsa.Create(ECCurve.NamedCurves.nistP256);
        #endif
        string pub=Convert.ToBase64String(signer.ExportSubjectPublicKeyInfo());
        using var client=new System.Net.Sockets.TcpClient{NoDelay=true,ReceiveTimeout=4000,SendTimeout=4000};
        if(!client.ConnectAsync(host,Device.ControlPort).Wait(3000)) return;
        using var stream=client.GetStream();
        Console.WriteLine("已连接 Mac，等待签名验证");
        var last=Now;
        bool verified=false;
        long cleanup=0;
        #if !WINDOWS
        bool hdFixture=false;int statusCount=0;
        #endif
        while(Now-last<25) {
            #if WINDOWS
            LocalControl();
            #endif
            if(!client.Client.Poll(200000,System.Net.Sockets.SelectMode.SelectRead)) continue;
            var line=new StringBuilder();
            while(true) {
                int b=stream.ReadByte();
                if(b==10) break;
                if(b<32 || b>126 || line.Length>512 || Now-last>30) return;
                line.Append((char)b);
            }
            string text=line.ToString();
            if(Validate(text,Now) is not string action || (!verified && action!="Status")) return;
            string id=text.Split('|')[1];
            if(action!="Status" && !Claim(id,dir)) return;
            if(Now>=cleanup) {
                foreach(var f in Directory.EnumerateFiles(dir))
                    if(Guid.TryParseExact(Path.GetFileName(f),"D",out _) && File.GetLastWriteTimeUtc(f)<DateTime.UtcNow.AddMinutes(-5)) File.Delete(f);
                cleanup=Now+60;
            }
            if(!verified) Console.WriteLine("Mac 已认证");
            verified=true;
            string result;
            #if !WINDOWS
            if(action.StartsWith("LivePip:")) hdFixture=true;
            #endif
            if(IsPreview(action)) result=Preview.Start(action);
            else {
                #if WINDOWS
                result=Wide.Running && action!="Status" ? "Wide" : Execute(action);
                if(action=="Status") {
                    result=Wide.Status(result);
                    if(Wide.Running) result="Wide"+result[result.IndexOf('~')..];
                    if(!Wide.Running && Tray.TakeMode() is string mode) result+="~"+mode;
                }
                #else
                result=action=="Restore" ? "Dual" : action=="Status" ? (hdFixture?"DellWide2~fast-hd-idle~1080x1920@0,0":"DellWide2~fast-idle~1080x1920@0,0"):"Dell";
                if(action=="Status") {
                    statusCount++;
                    result+=statusCount switch {1=>"~Restore",2=>"~Dell",3=>"~Bad",4=>"~Restore",_=>""};
                }
                #endif
            }
            if(action is "Dell" or "Restore") Console.WriteLine($"{DateTime.Now:T}  {result}");
            #if WINDOWS
            Tray.Authenticated();
            if(!IsPreview(action)) Tray.Status("已认证 · "+Describe(result.Split('~')[0]));
            #endif
            string body=id+"|"+result;
            string sig=Convert.ToBase64String(signer.SignData(Encoding.UTF8.GetBytes(body),HashAlgorithmName.SHA256));
            stream.Write(Encoding.UTF8.GetBytes(body+"|"+pub+"|"+sig+"\n"));
            last=Now;
        }
    }
}
