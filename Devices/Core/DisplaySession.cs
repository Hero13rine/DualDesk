namespace Devices;

// This lease survives the two expected desktop changes, never a connection change.
// Only native adapters can report hardware results. Peer messages carry no DDC values.
public sealed record DisplaySession(string Token, string Mode, string Phase, string Note="",DisplayPlan? Plan=null);
public sealed partial class Link
{
    sealed record DisplayWire(string Token, string Mode, string Phase);
    // Only the original requester may continue, after the matching camera and
    // native layout have both stopped. Clear on disconnect, timeout or cancellation.
    record ScreenInfo(string Version,bool ViewOnly,string Stopped,string Restored,bool Scoped=false,bool SupportsPlan=false,DisplayPlan? Plan=null,bool MacPicture=false,bool OrderedReturn=false);
    record PendingSwitch(string Picture,string Layout,long Until,string Retry="");
    ScreenInfo? remoteScreen;
    PendingSwitch? pendingSwitch;
    string stoppedPicture="",restoredLayout="";
    public static string Product => ProductVersion.Split("-dev.") is [_,var build] ? "开发版 · Build "+build : ProductVersion;
    static readonly string ProductVersion=typeof(Link).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute),false)
        .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().First().InformationalVersion.Split('+')[0];
    ScreenInfo LocalScreen()=>new(Product,viewOnly || externalInput,stoppedPicture,restoredLayout,true,true,role=="R1" && displayAdapter ? localPlan:null,macPicture,OrderedReturn:true);
    DisplayPlan? localPlan;
    DisplayPlan? ActivePlan => role=="R1" ? localPlan:remoteScreen?.Plan;
    static string ModeScope(DisplaySession d)=>d.Plan?.Scope(d.Mode) ?? d.Mode;
    // The earlier peer only understands the original tested desk.
    static bool LegacyLayout(DisplayPlan plan)=>plan.Main is {W:1080,H:1920} &&
        plan.Shared is {W:2560,H:1440,X:-2560,Y:0};
    bool CompatiblePlan => ActivePlan==null || ActivePlan.Valid() && (remoteScreen?.SupportsPlan==true || LegacyLayout(ActivePlan));
    static bool Restored(DisplayPlan? plan,MonitorRect[]? screens)=>plan?.Single(screens) ??
        screens is [{X:0,Y:0,W:1080,H:1920}];
    static MonitorRect? Extension(DisplayPlan? plan,MonitorRect[]? screens){
        if(screens is not [_,_]) return null;
        if(plan!=null) return plan.Matches(screens,"wide") ? plan.Panel("wide"):null;
        return screens.SingleOrDefault(s=>s is {X:1080,Y:0,W:2560,H:1440});
    }
    bool CanSwitch=>DisplayAvailable && phase=="" && pendingSwitch==null && remoteScreen?.Scoped==true &&
        picture is {Live:true,FromMac:false} && (display==null || display is {Mode:"wide",Phase:"active"});
    void CancelSwitch(){
        if(pendingSwitch==null) return;
        pendingSwitch=null;
        displayNote="已取消切换，请检查原布局";
    }
    void CheckSwitch(){
        if(!PictureAllowed) ReleasePictureInput();
        if(pendingSwitch is not {} p) return;
        if((!DisplayAvailable && (p.Retry=="" || p.Layout!="")) || Now>=p.Until || display!=null || picture!=null || phase!=""){
            CancelSwitch(); return;
        }
        if(remoteScreen?.Stopped!=p.Picture || stoppedPicture!=p.Picture) return;
        if(p.Layout!="" && ((role=="R1" ? restoredLayout : remoteScreen.Restored)!=p.Layout ||
            !Restored(ActivePlan,desk?.Target))) return;
        pendingSwitch=null;
        if(p.Retry!="" && p.Layout==""){
            if(desk?.Target.Any(m=>m.Key==p.Retry)==true) PictureCommand(new("watch",p.Retry,online));
        } else DisplayCommand(new("displayStart",p.Retry=="" ? "dual":"wide",online));
    }
    string recovery="";
    bool displayAdapter, remoteAdapter;
    string finishedDisplay="", displayNote="";
    long displayDeadline;
    DisplaySession? display;
    bool DisplayAvailable => CompatiblePlan && recovery=="" && displayAdapter && remoteAdapter && !samePlatform && modern && online!="";
    DisplaySession? DisplayView() => display ?? (DisplayAvailable ? new("","","idle",displayNote,ActivePlan) : null);
    DisplayWire? DisplayPacket() => recovery!="" || !displayAdapter || samePlatform || !CompatiblePlan ? null :
        display is {} d ? new(d.Token,d.Mode,d.Phase) : new(finishedDisplay,"","idle");
    void StageDisplay(string step)
    {
        display=display! with { Phase=step };
        displayDeadline=step switch { "active"=>long.MaxValue, "returning"=>Now+12000, _=>Now+60000 };
        dirty=true;
    }
    void FinishDisplay(string note="交接已结束，请核对本机布局")
    {
        if(display==null) return;
        finishedDisplay=display.Token;
        bool stopPreview=display.Mode=="wide" && display.Phase=="active";
        display=null;
        displayNote=note;
        dirty=true;
        if(stopPreview) EndPicture();
    }
    bool CanStartDisplay(string mode) => pendingSwitch==null && DisplayAvailable && desk!=null && phase=="" && picture==null &&
        display==null && (ActivePlan==null || ActivePlan.Single(desk.Target)) && suspended.Count==0 && (mode=="dual" || mode=="wide" && canPicture);
    void DisplayCommand(Command cmd)
    {
        if(cmd.Action=="displayAdapter"){
            DisplayPlan? plan=null;
            if(cmd.Data!=null && role=="R1"){
                try {plan=System.Text.Json.JsonSerializer.Deserialize<DisplayPlan>(cmd.Data);}
                catch(System.Text.Json.JsonException){ }
                if(plan?.Valid()!=true) cmd=cmd with {Value="blocked"};
            }
            if(cmd.Value!="available") plan=null;
            if(localPlan!=plan){CancelSwitch();FinishDisplay();menuRevision++;}
            localPlan=plan;
            displayAdapter=cmd.Value=="available";
            if(!displayAdapter) { CancelSwitch(); FinishDisplay(); }
            dirty=true;
            return;
        }
        if(online=="" || cmd.Id!=online) return;
        if(cmd.Action=="retryPicture" && !SendingPicture && role=="S1" && picture is {Live:true} live && cmd.Value==live.Token &&
            remoteScreen?.Scoped==true && (display==null || CanSwitch)){
            pendingSwitch=new(cmd.Value,display?.Token ?? "",Now+20000,live.Screen.Key);
            EndPicture();
            return;
        }
        if(cmd.Action=="switchDual" && CanSwitch && cmd.Value==picture!.Token){
            pendingSwitch=new(cmd.Value,display?.Token ?? "",Now+20000);
            EndPicture();
            displayNote="正在核对原布局";
            return;
        }
        if(cmd.Action=="cancelSwitch" && pendingSwitch?.Picture==cmd.Value){ CancelSwitch(); return; }
        if(cmd.Action=="layoutRestored" && role=="R1" && cmd.Value==finishedDisplay){
            restoredLayout=cmd.Value;
            dirty=true;
            CheckSwitch();
            return;
        }
        if(cmd.Action=="displayStart" && CanStartDisplay(cmd.Value) && (role=="S1" || cmd.Value=="dual")){
            Grant(Current,["发送显示交接"]);
            display=new(Guid.NewGuid().ToString("N"),cmd.Value,"ask",Plan:ActivePlan);
            StageDisplay("ask");
            return;
        }
        if(display is not {} d || cmd.Value!=d.Token) return;
        switch(cmd.Action){
            // Keep the Windows lease (and DP signal) until the Mac adapter has checked HDMI.
            // Legacy clients and temporary desktops still end in one step.
            case "displayStop" when d.Phase=="returning": break;
            case "displayStop" when d is {Mode:"dual",Phase:"active"} && remoteScreen?.OrderedReturn==true:
                StageDisplay("returning"); break;
            case "displayStop": FinishDisplay(); break;
            case "displayReturned" when role=="S1" && d.Phase=="returning":
                FinishDisplay("已读回 HDMI，请核对实际画面和布局"); break;
            case "displayRelease" when d.Phase=="returning":
                FinishDisplay("已结束等待，请核对输入源和布局"); break;
            case "displayError": FinishDisplay("交接失败，请核对接线、输入源及系统布局"); break;
            case "displayAccept" when d.Phase=="offer":
                Remember(Current with {TrustedModes=(Current.TrustedModes ?? []).Union([ModeScope(d)]).ToArray()},
                    d.Mode=="wide" ? ["接收显示交接","发送屏幕画面"] : ["接收显示交接"]);
                StageDisplay(role=="S1" ? "check":"consent"); break;
            case "displayChecked" when role=="S1" && d.Phase=="check":
                StageDisplay("checked"); break;
            case "displayReady" when role=="R1" && d.Phase=="prepare":
                if(d.Plan!=null && !d.Plan.Matches(monitors,d.Mode)) FinishDisplay("屏幕或布局变化，已取消交接");
                else StageDisplay("ready");
                break;
            case "displayActive" when role=="S1" && d.Phase=="switch":
                StageDisplay("active"); break;
        }
    }
    void ReadDisplay(DisplayWire? w)
    {
        remoteAdapter=w!=null && !samePlatform;
        if(display is {} prior && prior.Plan!=ActivePlan){FinishDisplay("适配布局已改变，请重新确认");return;}
        if(!DisplayAvailable || w==null){ FinishDisplay(); return; }
        if(w.Phase=="idle"){
            if(display!=null && w.Token==display.Token)
                FinishDisplay(display.Phase=="active" ? "另一台电脑已结束交接，请核对本机布局":"另一台电脑已停止或拒绝交接");
            return;
        }
        if(!Guid.TryParseExact(w.Token,"N",out _) || w.Mode is not ("wide" or "dual")) return;
        if(display==null){
            if(w.Phase=="ask" && w.Token!=finishedDisplay && CanStartDisplay(w.Mode) && (role=="R1" || w.Mode=="dual")){
                display=new(w.Token,w.Mode,"offer",Plan:ActivePlan);
                bool allowed=Current.Grants?.Contains("接收显示交接")==true &&
                    (Current.AllHandoffs || Current.TrustedModes?.Contains(ModeScope(display))==true) &&
                    (w.Mode!="wide" || Current.Grants.Contains("发送屏幕画面"));
                StageDisplay(!allowed ? "offer" : role=="S1" ? "check":"consent");
            }
            return;
        }
        if(w.Token!=display.Token || w.Mode!=display.Mode){
            if(w.Phase=="ask") FinishDisplay("同时发起请求，请重试");
            return;
        }
        switch(role,display.Phase,w.Phase){
            case ("S1","ask","consent"): StageDisplay("check"); break;
            case ("R1","ask" or "consent","checked"): StageDisplay("prepare"); break;
            case ("S1","checked","ready") when display.Mode=="dual":
                if(display.Plan!=null && !display.Plan.Matches(desk?.Target,"dual")) FinishDisplay("双屏与确认布局不符");
                else StageDisplay("switch");
                break;
            case ("S1","checked","ready") when display.Mode=="wide":
                if(Extension(display.Plan,desk?.Target) is {} panel && canPicture && picture==null){
                    StageDisplay("active");
                    PictureCommand(new("watch",panel.Key,online));
                } else FinishDisplay("未找到临时扩展屏，已取消");
                break;
            case ("R1","ready","active"): StageDisplay("active"); break;
            // A fast Mac return may replace the active snapshot before Windows sees it.
            case (_,"active","returning") or ("R1","ready","returning")
                when display.Mode=="dual" && remoteScreen?.OrderedReturn==true:
                StageDisplay("returning"); break;
        }
    }
}
