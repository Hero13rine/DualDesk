using System.Net.Sockets;
using System.Text.Json;

namespace Devices;

// R1 is the original Windows receiver. Reverse control never reuses its forward grants.
public sealed record ReverseBatch(string Token, Stroke[] Events,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool IdleOnly=false);

public sealed partial class Link
{
    record ReverseFrame(string Request, string Reply, string Token, Stroke[] Events, string Layout="", string Ready="");
    public event Action<ReverseBatch>? ReverseReceived;
    readonly List<Stroke> reverseQueue = new();
    bool reverseAvailable, canCrossMac, macEdge, onMac;
    bool restoreReverse;
    string lastReady="";
    string ReverseGrant => role=="S1" ? ReceiveInput : SendInput;
    // A saved two-way choice falls back to the forward path only on older peers.
    bool ReverseEnabled => !Current.AutoInput && Current.AutoReverse && Current.Grants?.Contains(ReverseGrant)==true;
    string LayoutId
    {
        get
        {
            if(desk==null) return "";
            bool flip=samePlatform && !LayoutLeader;
            var shift=flip ? Invert(desk.Shift)! : desk.Shift;
            string side=flip ? Opposite(desk.FitSide) : desk.FitSide;
            return $"{desk.Key}:{shift.X}:{shift.Y}"+(side=="" ? "" : ":"+side);
        }
    }
    bool Transition(Stroke s)
    {
        if(!macEdge) return ReverseValid(s);
        if(s.Kind is "enter" or "leave")
        {
            if(!s.Valid || onMac==(s.Kind=="enter")) return false;
            onMac=!onMac;
            Publish();
            return true;
        }
        return onMac && ReverseValid(s);
    }
    string reverseRequest="", reverseToken="", declined="";
    long reverseStart, reversePulse, reverseContact;

    void StopReverse()
    {
        if (role=="S1" && reverseRequest!="") declined=reverseRequest;
        macEdge=onMac=false;
        reverseRequest=reverseToken="";
        reverseQueue.Clear();
    }

    void DisableReverse()
    {
        restoreReverse=false;
        StopReverse();
        if (online!="" && Current.AutoReverse) Replace(Current with { AutoReverse=false });
    }
    void BeginReverse(bool edgeMode)
    {
        macEdge=edgeMode;
        reverseRequest=Guid.NewGuid().ToString("N");
        reverseStart=Now;
        status="正在连接 Mac 键鼠";
    }
    void ApproveReverse()
    {
        reverseToken=Guid.NewGuid().ToString("N");
        reverseContact=Now;
        status=macEdge ? "跨屏已就绪" : "控制区已连接";
    }
    void ReverseCommand(Command cmd)
    {
        if (!reverseAvailable || online=="" || cmd.Id!=online) return;
        if (cmd.Action=="disableMac")
        {
            DisableReverse();
            status="Windows 键鼠已关闭";
            return;
        }
        if (cmd.Action=="rememberMac" && canCrossMac && desk!=null && reverseRequest=="" &&
            request=="" && intent=="" && !releasePending)
        {
            Grant(Current,[ReverseGrant]);
            Replace(Current with { AutoReverse=true, AutoInput=false });
            dirty=true;
            if (role=="R1") BeginReverse(true);
            else status="已允许这台电脑跨屏";
            return;
        }
        if ((cmd.Action=="requestMac" || cmd.Action=="requestMacEdge" && canCrossMac && desk!=null) && role=="R1" && reverseRequest=="" &&
            intent=="" && request=="" && !releasePending)
        {
            Grant(Current,[SendInput]);
            BeginReverse(cmd.Action=="requestMacEdge");
        }
        else if (cmd.Value!="" && cmd.Value==reverseRequest)
        {
            if (cmd.Action is "allowMac" or "trustMac" && role=="S1" && reverseToken=="" && intent=="")
            {
                if(cmd.Action=="trustMac")
                {
                    Grant(Current,[ReceiveInput]);
                    if(macEdge) { Replace(Current with { AutoReverse=true, AutoInput=false }); dirty=true; }
                    else Replace(Current with { PadTrusted=true });
                }
                ApproveReverse();
            }
            if (cmd.Action=="stopMac")
            {
                if(macEdge) DisableReverse(); else StopReverse();
                status="反向控制已停止";
            }
        }
    }

    void QueueReverse(Command cmd)
    {
        if (role!="R1" || reverseToken=="" || reverseToken!=cmd.Id) return;
        if (cmd.Value=="pulse") { reversePulse=Now; return; }
        if (cmd.Value.Split(',') is [var kind,var x,var y] && int.TryParse(x,out var a) &&
            int.TryParse(y,out var b) && reverseQueue.Count<128 && Transition(new(kind,a,b)))
        {
            var s=new Stroke(kind,a,b);
            if (kind=="move" && reverseQueue.Count>0 && reverseQueue[^1].Kind=="move") reverseQueue[^1]=s;
            else reverseQueue.Add(s);
            if (inputReady.CurrentCount==0) inputReady.Release();
            return;
        }
        StopReverse();
        status="输入异常或积压，已停止";
        Publish();
    }

    static bool ReverseValid(Stroke s) => s.Valid && s.Kind is "move" or "key" or "wheel" or "button"
        && (s.Kind!="button" || s.X<=3);

    async Task ReverseRound(TcpClient client, Wire wire, int version, CancellationToken ct)
    {
        bool supportsEdge=version>=7;
        ReverseFrame local;
        lock (gate)
        {
            if (active!=client) return;
            if (!reverseAvailable) { reverseAvailable=true; canCrossMac=supportsEdge; restoreReverse=true; Publish(); }
            if (canCrossMac!=supportsEdge) throw new InvalidDataException();
            if (intent!="" || request!="") StopReverse();
            local=role=="R1" ? new(reverseRequest,"",reverseToken,reverseQueue.ToArray(),macEdge ? LayoutId : "")
                : new("",reverseToken!="" ? "+"+reverseRequest : declined!="" ? "-"+declined : "",reverseToken,[],macEdge ? LayoutId : "",
                    !externalInput && version>=8 && aligned && ReverseEnabled && intent=="" ? LayoutId : "");
            reverseQueue.Clear();
        }
        var payload=await wire.Exchange(JsonSerializer.Serialize(local),ct,8192);
        var msg=JsonSerializer.Deserialize<ReverseFrame>(payload) ?? throw new InvalidDataException();
        if (msg.Request==null || msg.Token==null || msg.Reply==null || msg.Events==null ||
            msg.Events.Length>128 || msg.Layout==null || msg.Ready==null || msg.Events.Any(s=>!s.Valid) ||
            msg.Request!="" && !Guid.TryParseExact(msg.Request,"N",out _) ||
            msg.Token!="" && !Guid.TryParseExact(msg.Token,"N",out _)) throw new InvalidDataException();
        lock (gate)
        {
            if (active!=client || intent!="" || request!="") return;
            var before=(reverseRequest,reverseToken);
            if (role=="S1")
            {
                if ((externalInput || recovery!="") && msg.Request!="") { declined=msg.Request; return; }
                if (msg.Request!="" && msg.Layout!="" && (!supportsEdge || !aligned || msg.Layout!=LayoutId) ||
                    reverseRequest!="" && msg.Request==reverseRequest && msg.Layout!=(macEdge ? LayoutId : ""))
                {
                    StopReverse();
                    declined=msg.Request;
                    status="屏幕布局不同步，已停止跨屏";
                    if (before.reverseRequest!="") Publish();
                    return;
                }
                if (msg.Request!=reverseRequest)
                {
                    StopReverse();
                    if (msg.Request!="" && msg.Request!=declined && msg.Token=="")
                    {
                        macEdge=msg.Layout!="";
                        reverseRequest=msg.Request;
                        reverseStart=Now;
                        if (macEdge ? ReverseEnabled : Current.PadTrusted && Current.Grants?.Contains(ReceiveInput)==true)
                            ApproveReverse();
                        else status="收到 Windows 控制请求";
                    }
                    else if (before.reverseRequest!="") status="反向控制已结束";
                }
                if (reverseToken!="" && msg.Token==reverseToken && msg.Request==reverseRequest)
                {
                    if (!msg.Events.All(Transition)) { StopReverse(); Publish(); return; }
                    reverseContact=Now;
                    ReverseReceived?.Invoke(new(reverseToken,msg.Events));
                }
            }
            else if (reverseRequest=="" && version>=8)
            {
                // Restore only after a fresh authenticated exchange with matching geometry.
                if (lastReady!=msg.Ready) { lastReady=msg.Ready; restoreReverse=true; }
                if(restoreReverse && ReverseEnabled && !releasePending && desk!=null && msg.Ready==LayoutId)
                {
                    restoreReverse=false;
                    BeginReverse(true);
                }
            }
            else if (reverseRequest!="" && local.Request==reverseRequest)
            {
                if (msg.Reply=="+"+reverseRequest && msg.Layout==(macEdge ? LayoutId : "") && msg.Token!="" && (reverseToken=="" || reverseToken==msg.Token))
                {
                    if (reverseToken=="") { restoreReverse=false; lastReady=msg.Ready; reversePulse=Now; status=macEdge ? "跨屏就绪，从绿色接缝进入 Mac" : "请点击控制区接管 Mac"; }
                    reverseToken=msg.Token;
                    reverseContact=Now;
                }
                else if (msg.Reply=="-"+reverseRequest || reverseToken!="")
                {
                    restoreReverse=false; lastReady=msg.Ready;
                    StopReverse();
                    status="Mac 已拒绝或停止控制";
                }
            }
            if (before!=(reverseRequest,reverseToken)) Publish();
        }
    }
}
