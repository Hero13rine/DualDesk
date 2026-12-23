using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;

namespace Devices;

public sealed record Peer(string Id, string Name, string Address, string Epoch,
    string Alias = "", string[]? Grants = null, string Placement = "", bool AutoInput = false, string[]? Sync = null,
    Dictionary<string,Offset>? Layouts = null, Desk? LastDesk = null, bool AutoReverse=false, bool PadTrusted=false, Dictionary<string,string>? Fitted=null, DisplayPort? Port=null, Scene[]? Scenes=null,
    string[]? TrustedScreens=null, string[]? TrustedModes=null, string? TrustedBinding=null, string? ReceiveFolder=null, bool SendFilesTrusted=false, string[]? LegacyInputScopes=null,
    bool CopyFiles=false, bool PasteFiles=false,bool SystemPaste=false,bool SendGroupsTrusted=false,string? GroupFolder=null,
    bool CopyGroups=false,bool PasteGroups=false,bool DragSend=false,DragFolder? DragFolder=null,bool DragDirect=false,
    bool DragSendGroups=false,bool DragReceiveGroups=false, bool AllScreens=false, bool AllHandoffs=false,bool DropAtPointer=false);
public sealed record Registry(string Selected, Peer[] Peers);
public sealed record Candidate(string Name, string Address);
public sealed record Command(string Action, string Value = "", string Id = "", byte[]? Data = null);
public sealed record Snapshot(string Name, string Id, string[] Addresses, string Status,
    string Online, int Remaining, Candidate[] Candidates, string Code, string Pending,
    string Ticket, string Selected, PeerView[] Peers, string[] Features, bool Clipboard, string[] Wanted, Dictionary<string,string> Sharing, bool InputAvailable, bool InputWanted, string InputSession, string Edge, int DesktopWidth, int DesktopHeight, bool Across, bool ExtendedInput, bool WindowsKey,
    bool InputRequests, string InputRequest, string RequestedEdge, string PairPlacement, bool Confirmed,
    bool Modern, Desk? Board, MonitorRect[] Monitors, int Flash, bool ReverseAvailable, string ReverseRequest, string ReverseToken, bool CanCrossMac, bool MacEdge, bool OnMac, bool CanShare=false, bool Shared=false, bool CanFit=false, string LastStop="", bool PadBlocked=false, bool CanPicture=false, Picture? Picture=null, bool PictureControl=false, HandoffView? Handoff=null, Scene[]? Scenes=null, SceneReview? Review=null,string SceneNotice="",bool CanFiles=false,FileView? TransferFile=null,string FileMessage="",bool SamePlatform=false, DisplaySession? Hardware=null,ScreenItem[]? ScreenMenu=null,string PeerVersion="",bool PictureAllowed=false,bool ViewOnly=false,bool PeerViewOnly=false,bool Switching=false,string Recovery="",bool ExternalInput=false,string PictureWarning="", FileClipboardView? FileClipboard=null,RetryView? RetryFile=null,FileDragState? FileDrag=null,ReceiveFolders? AutoReceive=null);
public sealed record PeerView(string Id, string Name, string Address, string Alias, string[] Grants, string Placement, bool AutoInput, string[] Sync, Desk? LastDesk, bool AutoReverse=false, bool PadTrusted=false, bool SendFilesTrusted=false,bool SendGroupsTrusted=false,bool FullyTrusted=false);

public static class DeviceLabels
{
    public static string DeviceTitle(this Snapshot s)
    {
        var p=s.Peers.FirstOrDefault(x=>x.Id==(s.Online=="" ? s.Selected:s.Online));
        if(p==null) return "另一台电脑";
        string Title(PeerView x)=>x.Alias=="" ? x.Name:x.Alias;
        var label=Title(p);
        return label==s.Name || s.Peers.Any(x=>x.Id!=p.Id && Title(x)==label)
            ? label+" · "+p.Id[..Math.Min(p.Id.Length,6)] : label;
    }
}

public sealed partial class Link : IDisposable
{
    const int Port = 49632;
    readonly int targetPort;
    readonly int protocol, inputVersion;
    readonly int windowMs;
    static readonly string[] Features = ["文本", "图片", "文件", "音频", "窗口画面", "屏幕画面", "键鼠输入", "显示交接"];
    // A single local decision for the current feature set. Never implicitly
    // include new capabilities, start sharing, or choose a destination path.
    static readonly string[] DeviceDirections = new[] {"文本","图片","文件","屏幕画面","键鼠输入","显示交接"}
        .SelectMany(kind=>new[]{"发送"+kind,"接收"+kind}).ToArray();
    static bool FullyTrusted(Peer p) => p is {AllScreens:true,AllHandoffs:true,PadTrusted:true,
        SendFilesTrusted:true,SendGroupsTrusted:true,Grants:not null} && DeviceDirections.All(p.Grants.Contains);
    static Peer TrustDevice(Peer p) => p with {
        Grants=(p.Grants ?? []).Union(DeviceDirections).ToArray(), PadTrusted=true,
        SendFilesTrusted=true,SendGroupsTrusted=true,AllScreens=true,AllHandoffs=true
    };
    bool pairAll;
    readonly object gate = new();
    readonly string file;
    readonly string name;
    readonly string id;
    string[] addresses;
    readonly X509Certificate2 cert;
    readonly IPAddress bind;
    readonly TcpListener listener;
    readonly CancellationTokenSource lifetime = new();
    readonly SemaphoreSlim slots = new(8);
    readonly Dictionary<string, Candidate> found = new();
    Registry registry;
    CancellationTokenSource? adding;
    long expires;
    string status = "选择添加设备，在两台电脑上打开添加页";
    string probe = "";
    long revision;
    string code = "", pending = "", ticket = "", online = "";
    TaskCompletionSource? confirmation;
    string pairPlacement = "";
    static bool IsSide(string? side) => side is "left" or "right" or "top" or "bottom";
    TcpClient? active;
    CancellationTokenSource? dial;
    bool paused;
    long nextTry;
    public event Action<Snapshot>? Changed;
    static string Pin(X509Certificate2 c) => c.GetCertHashString(HashAlgorithmName.SHA256);
    static string Clean(string s) => new(s.Where(c => char.IsLetterOrDigit(c) || " -_().·".Contains(c)).Take(40).ToArray());
    static long Now => Environment.TickCount64;

    public Link(string dir, IPAddress? local = null, string? label = null, int port = Port, int remotePort = Port,
                int protocolVersion = 2, int discoveryMs = 90000, InputSink? receiver = null, bool sender = false, int inputVersion = 11, Func<MonitorRect,IPictureSource>? capture = null, IEnumerable<string>? initialSuspension=null, bool externalKeyboard=false, bool macPicture=false, bool samePicture=false)
    {
        this.capture=capture;
        this.macPicture=macPicture;
        this.samePicture=samePicture;
        externalInput=externalKeyboard && sender && receiver==null;
        sink = receiver;
        role = receiver != null ? "R1" : sender ? "S1" : "";
        protocol = protocolVersion;
        this.inputVersion = inputVersion is >=3 and <=11 ? inputVersion : throw new ArgumentOutOfRangeException(nameof(inputVersion));
        windowMs = discoveryMs;
        bind = local ?? IPAddress.Any;
        name = Clean(label ?? Environment.MachineName);
        addresses = local != null ? [local.ToString()] : ActiveAddresses();
        Directory.CreateDirectory(dir);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(dir, (UnixFileMode)448);
        file = Path.Combine(dir, "devices.json");
        registry = File.Exists(file) ? JsonSerializer.Deserialize<Registry>(File.ReadAllBytes(file))! : new("", []);
        // Normalize the legacy relative scene choice without changing user-defined names.
        foreach (var p in registry.Peers)
            if (p.Scenes is {} scenes)
                for(int i=0;i<scenes.Length;i++)
                    if(scenes[i].Main=="\u5bf9\u65b9") scenes[i]=scenes[i] with {Main="另一台电脑"};
        var key = Path.Combine(dir, "identity.pfx");
        bool newProfile=!File.Exists(key) && !File.Exists(file);
        if (!File.Exists(key))
        {
            using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=DualDesk", signing, HashAlgorithmName.SHA256);
            using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));
            File.WriteAllBytes(key + ".new", created.Export(X509ContentType.Pfx));
            File.Move(key + ".new", key);
        }
        cert = X509CertificateLoader.LoadPkcs12FromFile(key, null);
        id = Pin(cert);
        picturePreference=new(dir,newProfile);
        targetPort = remotePort;
        // Observe the initial session before either inbound or outbound reconnect is possible.
        if(initialSuspension!=null) suspended.UnionWith(initialSuspension);
        if(suspended.Count>0){
            paused=true;
            status="系统会话已暂停";
        }
        listener = new(bind, port);
        listener.Start();
        RecoverFiles();
        _ = Accept();
        _ = Tick();
        if (role != "") _ = WatchInput();
        if (bind==IPAddress.Any && port==Port) _ = Locate();
    }

    static string[] ActiveAddresses() => System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a))
            .Select(a => a.ToString()).ToArray();

    void Save(Registry value)
    {
        File.WriteAllBytes(file + ".new", JsonSerializer.SerializeToUtf8Bytes(value));
        File.Move(file + ".new", file, true);
        registry = value;
    }

    public Snapshot View()
    {
        lock (gate)
        {
            bool live=sharedToken!="";
            var screens=live ? desk!.Target : [];
            return new(name, id, addresses, releasePending ? "输入释放失败，正在重试，请检查本机键鼠" : status, online,
                adding == null ? 0 : Math.Max(1, (int)((expires - Now + 999) / 1000)),
                found.Values.ToArray(), code, pending, ticket, registry.Selected,
                registry.Peers.Select(p => new PeerView(p.Id,p.Name,p.Address,p.Alias,p.Grants ?? [],IsSide(p.Placement) ? p.Placement : "",p.AutoInput,p.Sync ?? [],p.LastDesk,p.AutoReverse,p.PadTrusted,p.SendFilesTrusted,p.SendGroupsTrusted,FullyTrusted(p))).ToArray(), Features, clipboard, wanted.Keys.ToArray(), new(sharing), inputAvailable, live || intent != "", live ? sharedToken : session, live ? "shared" : edge,
                live ? screens.Max(r=>r.Right)-screens.Min(r=>r.X) : width, live ? screens.Max(r=>r.Bottom)-screens.Min(r=>r.Y) : height,
                live ? owner=="S1" : across, extendedInput, windowsKey,
                inputRequests, request, requestedEdge, pairPlacement, confirmation?.Task.IsCompletedSuccessfully == true,modern,desk,monitors,flash,reverseAvailable,live ? sharedToken : reverseRequest,
                live ? sharedToken : reverseToken,canCrossMac,live || macEdge,live ? owner=="R1" : onMac,canShare,live,canFit,lastStop,PadBlocked,canPicture,picture,pictureControl,HandoffStatus(),
                online=="" ? [] : Current.Scenes ?? [],review,sceneNotice,canFiles,job?.View,fileMessage,samePlatform,DisplayView(),MenuItems(),Clean(remoteScreen?.Version ?? ""),PictureAllowed,viewOnly,remoteScreen?.ViewOnly==true,pendingSwitch!=null,recovery,externalInput,picturePreference.Warning,ClipboardFiles(),RetryOption(),DragState(),FolderSettings());
        }
    }

    // Local, in-memory diagnostic only. Never include peer data or input payloads.
    string lastStop="";
    void NoteStop(string reason) => lastStop=DateTime.Now.ToString("MM-dd HH:mm:ss")+"  "+reason;
    void Publish() => Changed?.Invoke(View());
    void EndAdd()
    {
        pairInput=pairReverse=pairText=pairAll=false;
        adding?.Cancel();
        adding = null;
        found.Clear();
        confirmation?.TrySetCanceled();
        confirmation = null;
        pending = code = ticket = pairPlacement = "";
    }

    void Stop()
    {
        foundAddress=null;
        waitForHint=false;
        interruptedSend=null;
        ResetSharing();
        dial?.Cancel();
        dial = null;
        active?.Dispose();
        active = null;
        online = "";
        paused = true;
        probe = "";
        revision++;
    }

    public void Run(Command cmd)
    {
        lock (gate)
        {
            if(cmd.Action=="screenShortcut"){
                if(ResolveScreenItem(cmd) is not {} action) return;
                cmd=action;
            }
            var peer = registry.Peers.FirstOrDefault(p => p.Id == cmd.Id);
            try
            {
                // Local helper pipe only. The hardware worker waits for this exact acknowledgement.
                if(cmd.Action=="endRecovery" && recovery==cmd.Value){
                    recovery="";
                    dirty=true;
                    Publish();
                    return;
                }
                if(cmd.Action=="externalInput" && role=="S1" && cmd.Value is "on" or "off"){
                    bool activeTool=cmd.Value=="on";
                    if(activeTool==externalInput) return;
                    externalInput=activeTool;
                    if(activeTool){
                        ResetShared();
                        EndInput();
                        StopReverse();
                        NoteStop("Deskflow 正在运行，DualDesk 已释放键鼠");
                    }
                    // Only re-negotiate remembered preferences. Never replay a pad or a click.
                    restore=dirty=true;
                    Publish();
                    return;
                }
                if (suspended.Count>0 && cmd.Action is not ("displayAdapter" or "resume" or "suspend" or "screens" or "stop" or "forget" or "deny")) return;
                if ((recovery!="" || externalInput) && cmd.Action is "enableInput" or "always" or "startInput" or "startEdge" or "shareKeys"
                    or "controlPicture" or "allowMac" or "trustMac" or "rememberMac") return;
                if (reverseRequest!="" && cmd.Action is "enableInput" or "always" or "startInput" or "startEdge" or "acceptInput") return;
                if(cmd.Action is "dragStart" or "dragMove" or "dragPulse" or "dragTarget" or "dragRelease" or "dragCancel"){
                    DragCommand(cmd);
                    return;
                }
                if(cmd.Action=="macFrame"){ ReceiveMacFrame(cmd); return; }
                if(cmd.Action=="pictureInput"){ PictureInput(cmd); return; }
                if(sharedToken!="" && cmd.Action is "input" or "macInput") { SharedCommand(cmd); return; }
                if(PadBlocked && cmd.Action is "startInput" or "always" or "rememberMac" or "requestMacEdge" or "startEdge" or "enableInput" or "requestMac") return;
                switch (cmd.Action)
                {
                    case "beginRecovery" when role=="S1" && Guid.TryParseExact(cmd.Value,"N",out _) &&
                        recovery=="" && display==null && pendingSwitch==null && picture==null && phase=="" &&
                        owner=="" && outgoing.Count==0 && !releasePending && intent=="" && request=="" && reverseRequest=="":
                        ResetShared();
                        if(!releasePending) recovery=cmd.Value;
                        dirty=true;
                        break;
                    case "shareKeys" when canShare && online!="" && cmd.Id==online && desk!=null && !releasePending:
                        SetShared(true);
                        break;
                    case "captureLost" when sharedToken!="" && cmd.Value==sharedToken && cmd.Id==online:
                        if(role=="S1") retrySharedAt=Now+1200;
                        // Swift MacReceiver.Failure is scoped to the local helper pipe.
                        NoteStop(role=="S1" ? cmd.Data switch {
                            [3] => "Mac 键鼠接收超时，已交还本机",
                            [4] => "Mac 键鼠输入在主线程排队超时，已交还本机",
                            [5] => "Mac 键鼠接收状态异常，已交还本机",
                            _ => "Mac 输入监听或权限中断，已交还本机"
                        } :
                            cmd.Data is [2] ? "Windows 指针离开捕获位置，已交还本机" : "Windows 输入捕获中断，已交还本机");
                        ResetShared();
                        status="已释放键鼠，等待重新跨屏";
                        break;
                    case "stopKeys" when online!="" && cmd.Id==online:
                    case "endInput" when Mutual && (cmd.Id=="" || cmd.Id==sharedToken):
                    case "stopMac" when sharedToken!="" && cmd.Value==sharedToken && cmd.Id==online:
                        NoteStop(cmd.Action switch {
                            "stopKeys"=>"本机关闭了键鼠共享",
                            "stopMac" when cmd.Data is [1]=>"Windows 使用紧急停止",
                            "stopMac"=>"本机无法继续接管键鼠",
                            _=>"本机停止了键鼠共享"
                        });
                        SetShared(false);
                        break;
                    case "rememberMac" or "trustMac" or "disableMac" or "requestMacEdge" or "requestMac" or "allowMac" or "stopMac":
                        ReverseCommand(cmd);
                        break;
                    case "macInput":
                        QueueReverse(cmd);
                        return;
                    case "cancelApplication":
                        // Owner exit can race a second paste of the same reference.
                        if(cmd.Id!=online || job?.SystemPaste==null || job.PasteOwner==null || job.PasteOwner!=cmd.Value)return;
                        FinishFile("系统粘贴已取消");
                        break;
                    case "systemPaste" when peer!=null && peer.Id==online && cmd.Value is "on" or "off":
                        if(cmd.Value=="on" && (!FileClipboardAvailable || !peer.PasteFiles || peer.Grants?.Contains(ReceiveFile)!=true))return;
                        Replace(peer with {SystemPaste=cmd.Value=="on"});
                        if(cmd.Value=="off" && job?.SystemPaste!=null)FinishFile("系统粘贴已关闭");
                        break;
                    case "groupClipboard" when peer!=null && peer.Id==online && CanGroupClipboard:
                        ConfigureGroupClipboard(cmd.Value);
                        break;
                    case "cancelGroupScan" when cmd.Id==groupCopySession && groupCopySession!="":
                        if(!CancelGroupScan())return;
                        fileMessage="已停止核对文件夹";
                        break;
                    case "dragBoth" or "dropAtPointer" or "dragSend" or "dragFolder" or "dragDirect" or "dragSendGroups" or "dragReceiveGroups":
                        DragPermission(cmd);
                        break;
                    case "fileClipboard" when peer!=null && peer.Id==online && (FileClipboardAvailable || cmd.Value=="off"):
                        ConfigureFileClipboard(cmd.Value);
                        break;
                    case "setSingleFolder" or "setGroupFolder" or "clearSingleFolder" or "clearGroupFolder":
                        ConfigureFolder(cmd);
                        break;
                    case "retryFile" or "dismissRetry" or "pasteFile" or "offerFile" or "offerGroup" or "cancelFile" or "acceptFile":
                        FileCommand(cmd);
                        break;
                    case "saveScene" or "deleteScene" or "previewScene" or "applyScene" or "dismissScene":
                        SceneCommand(cmd);
                        break;
                    case "viewOnly":
                        if(cmd.Value is "on" or "off") SetViewOnly(cmd.Value=="on");
                        break;
                    case "retryPicture" or "switchDual" or "cancelSwitch" or "layoutRestored" or "displayAdapter" or "displayStart" or "displayAccept" or "displayStop" or "displayChecked" or "displayReady" or "displayActive" or "displayReturned" or "displayRelease" or "displayError":
                        DisplayCommand(cmd);
                        break;
                    case "bindDisplay" or "unbindDisplay" or "takeDisplay" or "allowDisplay" or "seenDisplay" or "cancelDisplay":
                        if(display==null) HandoffCommand(cmd);
                        break;
                    case "watch" or "showScreen" or "closePicture":
                        if(display==null && pendingSwitch==null || cmd.Action!="watch") PictureCommand(cmd);
                        break;
                    case "displayed":
                        if (!SendingPicture && picture?.Token==cmd.Value && awaitingDisplay)
                        {
                            awaitingDisplay=false;
                            if (inputReady.CurrentCount==0) inputReady.Release();
                        }
                        return;
                    case "suspend":
                        if (suspended.Add(cmd.Value))
                        {
                            if(online!="") NoteStop("系统锁定、休眠或切换用户，连接已暂停");
                            Stop();
                            EndAdd();
                            status="系统会话已暂停";
                        }
                        break;
                    case "resume":
                        if (suspended.Remove(cmd.Value) && suspended.Count==0)
                        {
                            paused=registry.Selected=="";
                            nextTry=0;
                            status="系统会话已恢复";
                            RecoverFiles();
                        }
                        break;
                    case "screens" or "alignment" or "arrange" or "always" or "remember" or "beside" or "identify":
                        DeskCommand(cmd,peer);
                        break;
                    case "add" when adding == null && online == "":
                        Stop();
                        if (bind==IPAddress.Any) addresses=ActiveAddresses();
                        adding = new(windowMs);
                        expires = Now + windowMs;
                        status = "正在寻找附近设备，也可手动输入 IPv4 地址";
                        break;
                    case "cancel" when adding != null && cmd.Id == ticket:
                        EndAdd();
                        status = "已取消配对";
                        break;
                    case "pair" when adding != null && ticket == "":
                        if (Valid(cmd.Value)) Connect(cmd.Value, null, role == "S1" && IsSide(cmd.Id) ? cmd.Id : "");
                        else status = "请输入有效的 IPv4 地址";
                        break;
                    case "trustDevice" when peer!=null && peer.Id==online && modern && !FullyTrusted(peer):
                        Replace(TrustDevice(peer));
                        probe="";
                        revision++;
                        break;
                    case "pairAll" or "yes" or "trust" or "trustReverse" or "trustBoth" when ticket != "" && cmd.Id == ticket && Now < expires:
                        if (confirmation?.TrySetResult() == true)
                        {
                            pairAll=cmd.Action=="pairAll";
                            pairInput=cmd.Action is "trust" or "trustBoth";
                            pairReverse=cmd.Action is "trustReverse" or "trustBoth";
                            pairText=!pairAll && cmd.Data is [1];
                            pairPlacement = role == "S1" && IsSide(cmd.Value) ? cmd.Value : "";
                            status = "已确认，等待另一台电脑同意";
                        }
                        break;
                    case "stop":
                        if(online!="") NoteStop("本机主动断开连接");
                        Stop();
                        EndAdd();
                        Save(registry with { Selected = "" });
                        status = "已断开，自动重连已暂停";
                        break;
                    case "connect" when peer != null && adding == null:
                        var addr = cmd.Value == "" ? peer.Address : cmd.Value;
                        if (!Valid(addr)) { status = "请输入有效的 IPv4 地址"; break; }
                        Stop();
                        Save(registry with { Selected = peer.Id });
                        paused = false;
                        Connect(addr, peer);
                        break;
                    case "forget" when peer != null:
                        bool selected = registry.Selected == peer.Id;
                        if (selected) Stop();
                        Save(new(selected ? "" : registry.Selected, registry.Peers.Except([peer]).ToArray()));
                        if (selected) status = "已解除配对并撤销全部权限";
                        break;
                    case "alias" when peer != null:
                        Replace(peer with { Alias = Clean(cmd.Value).Trim() });
                        break;
                    case "sync" when clipboard && peer != null && peer.Id == online:
                        var directions = Directions.Where(d => cmd.Value == "全部" || d[2..] == cmd.Value).ToArray();
                        if (directions.Length == 0) break;
                        Grant(peer,directions);
                        foreach (var direction in directions) wanted.TryAdd(direction,Guid.NewGuid().ToString("N"));
                        status = "已开启双向同步，等待另一台电脑开启对应项目";
                        break;
                    case "place" when role == "S1" && peer != null && IsSide(cmd.Value):
                        if (peer.Id == online && intent != "") { status = "请先停止键鼠，再调整布局"; break; }
                        Replace(peer with { Placement = cmd.Value });
                        status = "已保存设备位置";
                        break;
                    case "trustLegacy" or "trustPad" or "acceptInput" or "rejectInput" when role == "R1" && inputRequests &&
                        peer != null && peer.Id == online && request != "" && request == cmd.Value && intent == "":
                        if (cmd.Action == "rejectInput")
                        {
                            EndInput();
                            status = "已拒绝键鼠请求";
                            break;
                        }
                        if (releasePending) break;
                        if(cmd.Action=="trustPad" && requestedEdge!="") break;
                        if(cmd.Action=="trustLegacy" && !modern)
                            Remember(peer with {LegacyInputScopes=(peer.LegacyInputScopes ?? []).Union([requestedEdge]).ToArray()},ReceiveInput);
                        else if(cmd.Action=="trustPad") Remember(peer with { PadTrusted=true },ReceiveInput);
                        else Grant(peer,[ReceiveInput]);
                        AnswerInput();
                        break;
                    case "controlPicture" when !SendingPicture && PictureAllowed && role=="S1" && picture is {Live:true} && picture.Token==cmd.Value &&
                        !PadBlocked && reverseRequest=="" && inputAvailable && intent=="" && !releasePending && peer?.Id==online:
                        Grant(peer,[SendInput]);
                        pictureControl=true;
                        edge="";
                        intent=Guid.NewGuid().ToString("N");
                        status="等待 Windows 允许键鼠控制";
                        break;
                    case "enableInput" when inputAvailable && peer != null && peer.Id == online && intent == "":
                        if (role == "R1" && inputRequests) break;
                        if (cmd.Value != "" && (role != "S1" || !IsSide(cmd.Value) || cmd.Value != peer.Placement)) break;
                        Grant(peer,[role == "S1" ? SendInput : ReceiveInput]);
                        if (!releasePending)
                        {
                            edge = cmd.Value;
                            intent = Guid.NewGuid().ToString("N");
                            status = inputRequests ? "等待 Windows 同意键鼠请求" : "等待另一台电脑开启键鼠共享";
                        }
                        break;
                    case "input":
                        EnqueueInput(cmd);
                        return;
                    case "endInput" when cmd.Id == "" || cmd.Id == session:
                        if (reverseRequest!="") DisableReverse();
                        else if (edge=="" && intent!="") EndInput();
                        else if (online!="" && Current.AutoInput && Current.AutoReverse) SetShared(false);
                        else if (online!="" && Current.AutoReverse) DisableReverse();
                        else DisableInput();
                        status = "键鼠共享已停止";
                        break;
                    case "startInput" or "startEdge" when inputAvailable && peer != null && peer.Id == online && intent == "":
                        if (!(role == "R1" && inputRequests) && peer.Grants?.Contains(role == "S1" ? SendInput : ReceiveInput) == true &&
                            !releasePending && (cmd.Action == "startInput" ||
                                role == "S1" && cmd.Value is "left" or "right" or "top" or "bottom"))
                        {
                            edge = cmd.Action == "startEdge" ? cmd.Value : "";
                            intent = Guid.NewGuid().ToString("N");
                        }
                        break;
                    case "clipKind" when modern && peer!=null && peer.Id==online && cmd.Value is "文本" or "图片":
                        var group=Directions.Where(d=>d.EndsWith(cmd.Value)).ToArray();
                        var enabled=cmd.Data is [1];
                        if (enabled) Grant(peer,group);
                        var prefs=Current.Sync ?? [];
                        Replace(Current with { Sync=enabled ? prefs.Union(group).ToArray() : prefs.Except(group).ToArray() });
                        foreach(var item in group)
                            if(enabled) wanted.TryAdd(item,Guid.NewGuid().ToString("N")); else Pause(item);
                        status=cmd.Value+(enabled ? "同步已开启" : "同步已关闭");
                        break;
                    case "rememberDirection" when modern && clipboard && peer != null && peer.Id == online && Directions.Contains(cmd.Value) && peer.Grants?.Contains(cmd.Value)==true:
                        Replace(peer with {Sync=(peer.Sync ?? []).Union([cmd.Value]).ToArray()});
                        wanted.TryAdd(cmd.Value,Guid.NewGuid().ToString("N"));
                        break;
                    case "share" when clipboard && peer != null && peer.Id == online:
                        if (Directions.Contains(cmd.Value) && peer.Grants?.Contains(cmd.Value) == true &&
                            wanted.TryAdd(cmd.Value,Guid.NewGuid().ToString("N")))
                            status = "等待另一台电脑开始" + Other(cmd.Value);
                        break;
                    case "pause" when cmd.Id == online:
                        ForgetSync(cmd.Value);
                        Pause(cmd.Value);
                        status = "已停止" + cmd.Value;
                        break;
                    case "pauseAll":
                        CancelSwitch();
                        FinishDisplay();
                        interruptedSend=null;
                        FinishFile("已停止文件传输");
                        if (phase!="") CancelHandoff();
                        EndPicture();
                        ResetShared();
                        DisableReverse();
                        DisableInput();
                        ForgetSync();
                        ConfigureFileClipboard("off");
                        foreach (var d in Directions) Pause(d);
                        status = "已停止所有共享";
                        break;
                    case "pauseClipboard":
                        ForgetSync();
                        ConfigureFileClipboard("off");
                        foreach (var d in Directions) Pause(d);
                        status = "已停止剪贴板共享";
                        break;
                    case "discardFileReference" when cmd.Id==pasteSession && pasteSession!="":
                        if(!InvalidateReference(false))return;
                        break;
                    case "copy":
                        Copy(cmd);
                        break;
                    case "skip" when sharing.Count>0 || copySession!="" || pasteSession!="":
                        ClearReferences();
                        queued=partialClip=null;
                        clock++;
                        status = cmd.Value switch {
                            "发送图片" => "图片未同步，请在两端开启图片同步",
                            "发送文本" => "文本未同步，请在两端开启文本同步",
                            _ => "已跳过敏感、超限或不支持的剪贴板内容"
                        };
                        break;
                    case "check" when peer != null && peer.Id == online:
                        revision++;
                        if (peer.Grants?.Contains(cmd.Value) != true)
                        {
                            probe = "";
                            status = "本机未允许该方向，未发送请求";
                            break;
                        }
                        probe = cmd.Value;
                        status = $"正在核对{probe}权限…";
                        break;
                    case "allow" or "deny" when peer != null:
                        if (!Features.Any(f => cmd.Value == "发送" + f || cmd.Value == "接收" + f)) break;
                        if(peer.Id==online && cmd.Action=="deny" && cmd.Value==ReceiveFile)ResetFolderSettings();
                        var grants = peer.Grants ?? [];
                        bool revokeBoth=peer.AutoInput && peer.AutoReverse && cmd.Action=="deny" && cmd.Value is SendInput or ReceiveInput;
                        if(revokeBoth && peer.Id==online) ResetShared();
                        bool clearDisplay=cmd.Action=="deny" && cmd.Value=="接收显示交接";
                        bool clearScreen=cmd.Action=="deny" && cmd.Value=="发送屏幕画面";
                        Replace(peer with {
                            AllScreens=peer.AllScreens && !clearScreen,
                            AllHandoffs=peer.AllHandoffs && !clearDisplay,
                            TrustedModes=clearDisplay ? null : clearScreen ? peer.TrustedModes?.Where(m=>m!="wide" && !m.StartsWith("wide|",StringComparison.Ordinal)).ToArray() : peer.TrustedModes,
                            TrustedBinding=clearDisplay ? null : peer.TrustedBinding,
                            TrustedScreens=clearScreen ? null : peer.TrustedScreens,
                            CopyGroups=peer.CopyGroups && !(cmd.Action=="deny" && cmd.Value==SendFile),
                            PasteGroups=peer.PasteGroups && !(cmd.Action=="deny" && cmd.Value==ReceiveFile),
                            CopyFiles=peer.CopyFiles && !(cmd.Action=="deny" && cmd.Value=="发送文件"),
                            SystemPaste=peer.SystemPaste && !(cmd.Action=="deny" && cmd.Value=="接收文件"),
                            PasteFiles=peer.PasteFiles && !(cmd.Action=="deny" && cmd.Value=="接收文件"),
                            SendGroupsTrusted=peer.SendGroupsTrusted && !(cmd.Action=="deny" && cmd.Value==SendFile),
                            DragSend=peer.DragSend && !(cmd.Action=="deny" && cmd.Value==SendFile),
                            DragSendGroups=peer.DragSendGroups && !(cmd.Action=="deny" && cmd.Value==SendFile),
                            DragReceiveGroups=peer.DragReceiveGroups && !(cmd.Action=="deny" && cmd.Value==ReceiveFile),
                            DropAtPointer=peer.DropAtPointer && !(cmd.Action=="deny" && cmd.Value==ReceiveFile),
                            DragDirect=peer.DragDirect && !(cmd.Action=="deny" && cmd.Value==ReceiveFile),
                            DragFolder=cmd.Action=="deny" && cmd.Value==ReceiveFile ? null : peer.DragFolder,
                            GroupFolder=cmd.Action=="deny" && cmd.Value==ReceiveFile ? null : peer.GroupFolder,
                            SendFilesTrusted=peer.SendFilesTrusted && !(cmd.Action=="deny" && cmd.Value=="发送文件"),
                            LegacyInputScopes=cmd.Action=="deny" && cmd.Value==ReceiveInput ? null : peer.LegacyInputScopes,
                            ReceiveFolder=cmd.Action=="deny" && cmd.Value=="接收文件" ? null : peer.ReceiveFolder,
                            PadTrusted=peer.PadTrusted && !(cmd.Action=="deny" && cmd.Value==ReceiveInput),
                            AutoReverse=!revokeBoth && peer.AutoReverse && !(cmd.Action=="deny" && cmd.Value==ReverseGrant),
                            AutoInput=!revokeBoth && peer.AutoInput && !(cmd.Action=="deny" && cmd.Value==InputGrant),
                            Sync=cmd.Action=="deny" ? peer.Sync?.Except([cmd.Value]).ToArray() : peer.Sync,
                            Grants = (cmd.Action == "allow" ?
                            grants.Union([cmd.Value]) : grants.Except([cmd.Value])).ToArray() });
                        if(cmd.Action=="deny" && cmd.Value==SendFile && peer.Id==interruptedSend?.Device)
                            interruptedSend=null;
                        if (peer.Id == online)
                        {
                            probe = "";
                            revision++;
                            if (cmd.Action == "deny")
                            {
                                Pause(cmd.Value);
                                if(cmd.Value is "发送文件" or "接收文件"){
                                    RefreshFileClipboard();
                                    if(cmd.Value==SendFile && dragFromHere!=null || cmd.Value==ReceiveFile && dragToHere!=null)
                                        CancelDrag("文件许可已撤销");
                                }
                                if (job!=null && cmd.Value==(job.View.Phase is "send" or "offer" or "scan" or "pack" ? "发送文件" : "接收文件"))
                                    FinishFile("文件许可已撤销");
                                if (cmd.Value is "发送显示交接" or "接收显示交接") { CancelSwitch(); CancelHandoff(); FinishDisplay(); }
                                if(cmd.Value is "发送屏幕画面" or "接收屏幕画面") CancelSwitch();
                                if (clearScreen && display?.Mode=="wide") FinishDisplay();
                                if (cmd.Value==(SendingPicture ? "发送屏幕画面":"接收屏幕画面")) EndPicture();
                                if (cmd.Value == InputGrant) { EndInput(); dirty=true; }
                                if (cmd.Value==(role=="S1" ? ReceiveInput : SendInput)) StopReverse();
                            }
                            status = "本机授权已更新";
                        }
                        break;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Stop();
                status = "保存失败，旧记录仍在。请检查目录权限后重试";
            }
            // Commands such as copy and permission changes also interrupt
            // the longer idle wait. Input and drag commands wake it directly.
            if(sharedToken!="" && SharedIdle && inputReady.CurrentCount==0)inputReady.Release();
            Publish();
        }
    }
    // Save scope and direction together. A direction alone may be from an older one-time approval.
    void Remember(Peer updated,params string[] directions)
    {
        Replace(updated with { Grants=(updated.Grants ?? []).Union(directions).ToArray() });
        probe="";
        revision++;
    }
    void Grant(Peer peer,string[] directions)
    {
        var grants = peer.Grants ?? [];
        if (directions.All(grants.Contains)) return;
        Replace(peer with { Grants = grants.Union(directions).ToArray() });
        probe = "";
        revision++;
    }
    void Replace(Peer p) => Save(registry with { Peers = registry.Peers.Select(x => x.Id == p.Id ? p : x).ToArray() });
    static bool Valid(string s) => IPAddress.TryParse(s,out var ip) && ip.AddressFamily == AddressFamily.InterNetwork
        && ip.ToString() == s && ip.GetAddressBytes()[0] is > 0 and < 224;

    async Task WatchInput()
    {
        while (!lifetime.IsCancellationRequested)
        {
            await Task.Delay(200);
            lock (gate)
            {
                if (lifetime.IsCancellationRequested) return;
                ExpireReferences();
                ExpireDrag();
                if(interruptedSend is {} prior && Now>=prior.Until){
                    interruptedSend=null;
                    if(online==prior.Device)fileMessage="重新发送已过期，请重新选择";
                    Publish();
                }
                if (job!=null && Now-job.Contact>60000) { FinishFile("文件传输超时"); Publish(); }
                else if(job?.View is {Phase:"send" or "receive"} file && file.Offset<file.Length && job.Meter.CheckStall(Now)){
                    job.View=file with {Waiting=true,BytesPerSecond=0};
                    Publish();
                }
                if(pendingSwitch!=null && Now>=pendingSwitch.Until){ CancelSwitch(); Publish(); }
                if(display!=null && Now>=displayDeadline){ FinishDisplay("交接超时，已取消"); Publish(); }
                if (phase!="" && Now>=deadline) { CancelHandoff(); Publish(); }
                if (picture!=null && (!picture.Live && Now-pictureSince>30000 || (awaitingDisplay || macDemand!="") && Now-pictureSince>5000))
                {
                    EndPicture();
                    status="画中画响应超时，已停止";
                    Publish();
                }
                // Foreground can move without another keystroke. Do not leave Ctrl held.
                if(receivingPicture && sink?.HoldingKey==true && PictureFocusLost){
                    NoteStop(FocusLost);
                    ReleasePictureInput();
                    Publish();
                }
                ExpireShared();
                if (reverseRequest!="" && (reverseToken=="" ? Now-reverseStart>30000 :
                    Now-reverseContact>1200 || role=="R1" && Now-reversePulse>1200))
                {
                    StopReverse();
                    status="反向控制超时，已停止";
                    Publish();
                }
                if (session != "" && Now - lastPulse > 1200)
                {
                    status = "键鼠响应超时，已停止";
                    EndInput();
                    Publish();
                }
                if (releasePending && sink!.Release())
                {
                    releasePending = false;
                    Publish();
                }
            }
        }
    }

    async Task Tick()
    {
        while (!lifetime.IsCancellationRequested)
        {
            await Task.Delay(1000);
            lock (gate)
            {
                if (lifetime.IsCancellationRequested) return;
                if (adding != null)
                {
                    if (adding.IsCancellationRequested || Now >= expires) { EndAdd(); status = "配对已超时，请重新添加"; }
                    Publish();
                }
                else if (!paused && active == null && dial == null && Now >= nextTry &&
                    registry.Peers.FirstOrDefault(p => p.Id == registry.Selected) is {} peer)
                {
                    if (!waitForHint || foundAddress!=null) Connect(foundAddress ?? peer.Address,peer);
                    foundAddress=null;
                }
            }
        }
    }

    public void Dispose()
    {
        lock (gate) { lifetime.Cancel(); listener.Stop(); Stop(); EndAdd(); cert.Dispose(); }
    }
}
