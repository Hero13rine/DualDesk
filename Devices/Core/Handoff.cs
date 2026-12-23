using System.Text.Json;

namespace Devices;

// Never infer an input from an OS display number. Both ports are user labels.
public sealed record DisplayPort(string Key,string Port,string Layout,string Nonce);
public sealed record HandoffView(string Local,string Remote,string Phase,string Token,string Note,string RemoteId);
public sealed partial class Link
{
    sealed record ExchangeState(DisplayPort? Binding,string Phase,string Token,string Target);
    ExchangeState? partner;
    string cancelled="", phase="", turn="", target="", outcome="";
    long deadline;
    static bool ValidPort(string? name) => name is {Length:>0 and <=24} &&
        name.Trim()==name && name.All(c=>char.IsLetterOrDigit(c) || " -_./".Contains(c));
    DisplayPort? Bound => online!="" && desk!=null && Current.Port is {} p && p.Layout==desk.Key &&
        monitors.Any(m=>m.Key==p.Key) ? p : null;
    string? BindingScope => Bound is {} local && partner?.Binding is {} remote
        ? JsonSerializer.Serialize(new[]{local,remote}) : null;
    ExchangeState DisplayState() => new(Bound,phase,phase=="" ? cancelled : turn,target);
    HandoffView? HandoffStatus()
    {
        if (partner==null || desk==null || online=="") return null;
        var local=Bound?.Port ?? "";
        var remote=partner.Binding?.Port ?? "";
        string note=phase switch {
            "ask"=>"正在核对回切方式。请先保留两端的本机操作入口。",
            "offer"=>"请核对同一台显示器和两个接口。确认可用显示器按键切回本机后再允许。",
            "ready"=>"请用显示器按键切源。保留当前输出，看到画面后在目标电脑确认。",
            "switch"=>"请用显示器按键切到 "+local+"。无画面请切回 "+remote+" 并取消。",
            _=>outcome!="" ? outcome : Current.Port!=null && local=="" ? "布局已改变，请重新绑定。"
                : "仅引导手动切源。双方保留当前布局，物理输入源未读取。"
        };
        return new(local,remote,phase,turn,note,partner.Binding?.Nonce ?? "");
    }
    void ClearHandoff(string note="")
    {
        cancelled=turn;
        phase=turn=target="";
        deadline=0;
        outcome=note;
        dirty=true;
    }
    void CancelHandoff()
    {
        ClearHandoff("交接已停止。输入源未知，请用显示器按键恢复原接口。");
    }
    void HandoffCommand(Command cmd)
    {
        if (cmd.Id!=online || online=="" || desk==null || partner==null) return;
        if (cmd.Action=="bindDisplay" && phase=="" && cmd.Value.Split('|') is [var key,var port] &&
            monitors.Any(m=>m.Key==key) && ValidPort(port))
        {
            Replace(Current with {TrustedBinding=null,Port=new(key,port,desk.Key,Guid.NewGuid().ToString("N"))});
            ClearHandoff();
        }
        else if (cmd.Action=="bindDisplay")
            outcome="请选择当前屏幕和 1–24 位接口名称，可用字母、数字、空格及 -_./";
        else if (cmd.Action=="unbindDisplay")
        {
            Replace(Current with {TrustedBinding=null,Port=null});
            ClearHandoff();
        }
        else if (cmd.Action=="takeDisplay" && recovery=="" && phase=="" && Bound!=null && partner.Binding is {} other &&
                 cmd.Value==other.Nonce && partner.Phase is "" or "seen")
        {
            Grant(Current,["发送显示交接"]);
            phase="ask";
            target=other.Nonce;
            turn=Guid.NewGuid().ToString("N");
            deadline=Now+60000;
            dirty=true;
            outcome="";
        }
        else if (cmd.Value==turn && turn!="")
        {
            if (cmd.Action=="cancelDisplay") CancelHandoff();
            if (cmd.Action=="allowDisplay" && phase=="offer")
            {
                Remember(Current with {TrustedBinding=BindingScope},"接收显示交接");
                phase="ready";
                dirty=true;
            }
            if (cmd.Action=="seenDisplay" && phase=="switch")
            {
                phase="seen";
                outcome="本机已人工确认画面。物理输入源未读取。";
                dirty=true;
            }
        }
    }
    void ReadHandoff(ExchangeState? next)
    {
        if (next==null || desk==null || next.Binding is {} p &&
            (p.Layout!=desk.Key || !otherScreens.Any(m=>m.Key==p.Key) || !ValidPort(p.Port) ||
             !Guid.TryParseExact(p.Nonce,"N",out _)))
        {
            partner=null;
            if(phase!="") CancelHandoff();
            return;
        }
        if (next.Token==null || next.Target==null || next.Phase is not ("" or "ask" or "offer" or "ready" or "switch" or "seen") ||
            next.Phase!="" && !Guid.TryParseExact(next.Token,"N",out _)) throw new InvalidDataException();
        bool changed=partner?.Binding!=next.Binding;
        partner=next;
        if (changed && phase!="") { CancelHandoff(); return; }
        if (changed) outcome="";
        if (next.Phase=="ask" && recovery!="" && phase=="") { cancelled=next.Token; return; }
        if (next.Phase=="ask" && phase=="" && next.Token!=cancelled && next.Binding!=null && Bound?.Nonce==next.Target && next.Target!=null)
        {
            phase=Current.Grants?.Contains("接收显示交接")==true && BindingScope is {} scope &&
                (Current.AllHandoffs || Current.TrustedBinding==scope) ? "ready":"offer";
            turn=next.Token;
            target=next.Binding.Nonce;
            deadline=Now+60000;
            dirty=true;
            outcome="";
            return;
        }
        if (phase=="") return;
        if (next.Phase=="" && phase=="ask" && next.Token!=turn) return; // an unrelated update may precede the reply
        if (next.Phase=="" && phase=="seen" && next.Token==turn) { ClearHandoff(outcome); return; }
        if (next.Token!=turn || next.Target!=Bound?.Nonce || next.Binding?.Nonce!=target)
        {
            CancelHandoff();
            return;
        }
        if (next.Phase=="") { CancelHandoff(); return; }
        if (phase=="ask" && next.Phase=="ready") { phase="switch"; dirty=true; }
        if (phase=="ready" && next.Phase=="seen") ClearHandoff("目标电脑已人工确认画面。物理输入源未读取。");
    }
}
