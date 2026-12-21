using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Devices.FixedDisplay;

// Isolated 1.0 hardware profile. Never substitute the primary or first enumerated monitor.
static class Device
{
    public const string Primary="DEL40F4", Shared="HKC2773";
}
static class Agent
{
    public static string Execute(string action)
    {
        string before=Screens.State();
        return before=="Blocked" ? before : Layout.Execute(action,before);
    }
}

sealed class Controller : IDisposable
{
    readonly Link link;
    readonly Dispatcher dispatcher;
    Task tail=Task.CompletedTask;
    string token="";
    DisplayPlan? appliedPlan;
    Wide? wide;
    bool owned;
    Process? watcher;
    int revision;
    public bool CanRestore {get;private set;}
    public string Readiness {get;private set;}="正在检查本机回退能力";
    static string CheckLayout(){
        try {
            if(Wide.Pending || File.Exists(marker)) return "Pending";
            return Screens.State() switch {
                "Dell"=>Agent.Execute("TestRestore"),
                "Dual"=>"Dual",
                _=>"Unsupported"
            };
        } catch {return "Failed";}
    }
    public static string Inspect(){
        // Runs before the app, pairing service, clipboard, watcher or recovery is initialized.
        string availability=CheckLayout();
        var state=Screens.Read(out var main,out var external);
        return System.Text.Json.JsonSerializer.Serialize(new{
            Layout=state=="Dell"?"Single":state,Validation=availability,Plan=Layout.ReadPlan()?.Description,
            Main=main?.Bounds.Size,Extension=external?.Bounds.Size
        });
    }
    void ReportLayout(string result){
        var plan=result=="Validated" ? Layout.ReadPlan():null;
        if(result=="Validated" && plan==null) result="Failed";
        CanRestore=plan!=null;
        Readiness=result switch {
            "Validated"=>"已验证 · "+plan!.Description,
            "Dual"=>"请将共享横屏紧靠主屏左侧或右侧，再保存双屏布局",
            "Pending"=>"上次操作尚未结束，请先恢复本机布局",
            "Unsupported"=>"未识别适配接线，可在设备中心使用手动交接",
            "Missing"=>"首次使用请在系统中扩展到共享横屏，放在主屏左侧或右侧，再从托盘保存",
            _=>"原布局无法验证，请先在系统中恢复双屏并重新保存"
        };
        link.Run(new("displayAdapter",plan!=null?"available":"blocked","",plan==null?null:JsonSerializer.SerializeToUtf8Bytes(plan)));
    }
    // A desktop change or wake only requests a read-only validation. Never replay a switch.
    public async void Recheck(){
        int next=++revision;
        await Task.Delay(900);
        if(next!=revision || !tail.IsCompleted) return;
        var current=link.View();
        if(owned && current.Hardware is {Phase:"active",Plan:{} plan} h && h.Token==token &&
            !plan.Matches(current.Monitors,h.Mode)){
            link.Run(new("displayError",h.Token,current.Online));
            return;
        }
        if(owned || token!="" || current is {Hardware.Token.Length:>0} or {Switching:true}) return;
        var result=await Task.Run(CheckLayout);
        if(next==revision && tail.IsCompleted && !owned && token=="" &&
            link.View() is not ({Hardware.Token.Length:>0} or {Switching:true})) ReportLayout(result);
    }
    static readonly string marker=Path.Combine(Path.GetDirectoryName(Wide.Marker)!,"dual.pending");
    internal static bool DualPending=>File.Exists(marker);
    static bool Recover()
    {
        try {
            Wide.Recover();
            if(File.Exists(marker) && Agent.Execute("Dell")=="Dell") File.Delete(marker);
            return !Wide.Pending && !File.Exists(marker);
        } catch { return false; }
    }
    public static void Watch(int pid)
    {
        try {
            using var parent=Process.GetProcessById(pid);
            if(parent.MainModule?.FileName!=Environment.ProcessPath) return;
            parent.WaitForExit();
        } catch(ArgumentException) { }
        catch { return; }
        if(Wide.Pending || File.Exists(marker)) Recover();
    }
    public Controller(Link link,Dispatcher dispatcher)
    {
        this.link=link;
        this.dispatcher=dispatcher;
        tail=Task.Run(()=>{
            Recover();
            ReportLayout(CheckLayout());
        });
    }
    void Cleanup()
    {
        if(!owned) return;
        try { wide?.Dispose(); } catch { }
        wide=null;
        owned=!Recover();
        if(owned){
            link.Run(new("displayAdapter","blocked"));
            dispatcher.InvokeAsync(()=>System.Windows.MessageBox.Show("未能恢复原布局。请从托盘重试恢复本机显示布局，或打开系统显示设置。","DualDesk"));
        }
        dispatcher.InvokeAsync(()=>ScreenService.Refresh(link));
    }
    public bool NeedsRecovery=>Wide.Pending || File.Exists(marker) || owned;
    public void Local(bool dual)
    {
        if(!tail.IsCompleted || link.View() is {Hardware.Token.Length:>0} or {Picture:not null} or {Switching:true} or {Handoff.Phase.Length:>0}) return;
        link.Run(new("displayAdapter","blocked"));
        tail=Task.Run(()=>{
            try {
                if(owned || Wide.Running || Wide.Pending || File.Exists(marker)) throw new InvalidOperationException();
                string expected=dual ? "Dual":"Dell";
                if(Agent.Execute(dual?"Restore":"Dell")!=expected || Screens.State()!=expected ||
                    !dual && Agent.Execute("TestRestore")!="Validated") throw new InvalidOperationException();
                ReportLayout(CheckLayout());
            } catch {
                dispatcher.InvokeAsync(()=>System.Windows.MessageBox.Show("请核对两块屏幕的身份和排列。共享横屏应紧靠主屏左侧或右侧。用系统显示设置恢复后重试。未切换信号源。","DualDesk"));
            } finally { dispatcher.InvokeAsync(()=>{ScreenService.Refresh(link);Recheck();}); }
        });
    }
    public void Restore()
    {
        var state=link.View();
        if(state.Hardware is {Token.Length:>0} || state.Picture!=null || state.Switching || state.Handoff?.Phase.Length>0) return;
        tail=tail.ContinueWith(_=>{
            Cleanup();
            if(Recover()) ReportLayout(CheckLayout());
        },TaskScheduler.Default);
    }
    public void Update(Snapshot state)
    {
        var h=state.Hardware;
        if(token!="" && token!=h?.Token){
            string previous=token;
            var expected=appliedPlan;
            appliedPlan=null;
            token="";
            tail=tail.ContinueWith(_=>{
                Cleanup();
                if(!owned && expected!=null && Screens.State()=="Dell" && Layout.ReadPlan()==expected)
                    dispatcher.InvokeAsync(()=>{
                        ScreenService.Refresh(link);
                        link.Run(new("layoutRestored",previous,state.Online));
                    });
                else link.Run(new("displayAdapter","blocked"));
            },TaskScheduler.Default);
        }
        if(h?.Phase!="prepare" || token==h.Token) return;
        token=h.Token;
        appliedPlan=h.Plan;
        tail=tail.ContinueWith(_=>Prepare(state.Online,h),TaskScheduler.Default);
    }
    void Prepare(string peer,DisplaySession h)
    {
        try {
            if(link.View().Hardware!=h || h.Plan==null || owned || Screens.State()!="Dell" || Layout.ReadPlan()!=h.Plan)
                throw new InvalidOperationException();
            if(watcher==null || watcher.HasExited){
                watcher?.Dispose();
                watcher=Process.Start(new ProcessStartInfo(Environment.ProcessPath!,"--layout-watch "+Environment.ProcessId){UseShellExecute=false});
            }
            if(watcher==null || watcher.HasExited || link.View().Hardware!=h) throw new InvalidOperationException();
            owned=true;
            if(h.Mode=="wide"){
                wide=new Wide();
                var rect=wide.Start();
                var goal=h.Plan.Panel("wide");
                if(rect!=new System.Drawing.Rectangle(goal.X,goal.Y,goal.W,goal.H)) throw new InvalidOperationException();
            } else {
                File.WriteAllText(marker,"Dell");
                if(Agent.Execute("Restore")!="Dual" || Screens.State()!="Dual") throw new InvalidOperationException();
            }
            Thread.Sleep(650);
            if(link.View().Hardware!=h || watcher.HasExited) { Cleanup(); link.Run(new("displayError",h.Token,peer)); return; }
            dispatcher.InvokeAsync(()=>{
                ScreenService.Refresh(link);
                var current=link.View();
                if(current.Hardware!=h) return;
                bool ready=h.Plan.Matches(current.Monitors,h.Mode);
                link.Run(new(ready?"displayReady":"displayError",h.Token,peer));
            });
        } catch {
            Cleanup();
            link.Run(new("displayError",h.Token,peer));
        }
    }
    public void Dispose()
    {
        revision++;
        tail.ContinueWith(_=>Cleanup(),TaskScheduler.Default).Wait(TimeSpan.FromSeconds(12));
        watcher?.Dispose();
    }
}
