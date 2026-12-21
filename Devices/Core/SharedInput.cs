using System.Net.Sockets;
using System.Text.Json;

namespace Devices;

public sealed partial class Link
{
    // V9 peers exchange the same frame. Ownership lasts from enter to leave,
    // independent of the TLS initiator and of the native input adapter.
    record SharedFrame(string Layout,string Nonce,string Token,Stroke[] Events);
    bool canShare, remoteOffering;
    long retrySharedAt;
    bool PadBlocked => Mutual || remoteOffering;
    string nonce="", sharedToken="", owner="";
    long sharedPulse, sharedContact;
    // Scoped entry is negotiated separately. It grants no extra input rights
    // and ends with the same ordered leave as ordinary edge crossing.
    bool sharedPicture;
    long picturePulse;
    void PictureInput(Command cmd)
    {
        if(!PictureAllowed || SendingPicture || samePlatform || sharedToken=="" || !Offering ||
           picture is not {Live:true} p || cmd.Id!=sharedToken+p.Token) return;
        if(cmd.Value=="enter,0,0"){
            if(sharedPicture || owner!="" || outgoing.Count!=0) return;
            if(outgoing.Count>=128) { ResetShared(); Publish(); return; }
            outgoing.Add(new("pip:"+p.Token,0));
            sharedPicture=true;
            picturePulse=Now;
            return;
        } else if(!sharedPicture) return;
        if(cmd.Value=="pulse"){ picturePulse=Now; return; }
        if(cmd.Value=="leave,0,0") sharedPicture=false;
        SharedCommand(new(role=="S1" ? "input":"macInput",cmd.Value,sharedToken));
    }
    readonly List<Stroke> outgoing=new();
    bool Mutual => canShare && online!="" && Current.AutoInput && Current.AutoReverse;
    bool Offering => !externalInput && recovery=="" && Mutual && desk!=null && !releasePending && suspended.Count==0 &&
        intent=="" && request=="" && reverseRequest=="" &&
        Current.Grants?.Contains(SendInput)==true && Current.Grants.Contains(ReceiveInput);
    void ResetShared()
    {
        nonce="";
        if(sharedToken=="") return;
        sharedPicture=receivingPicture=false;
        sharedToken=owner="";
        outgoing.Clear();
        releasePending=sink?.Release()==false;
    }
    void SetShared(bool enabled)
    {
        retrySharedAt=0;
        ResetShared();
        EndInput();
        StopReverse();
        if(enabled) Grant(Current,[SendInput,ReceiveInput]);
        Replace(Current with { AutoInput=enabled,AutoReverse=enabled });
        restoreReverse=false;
        dirty=true;
        status=enabled ? "等待另一台电脑开启键鼠共享" : "键鼠共享已关闭";
    }
    void SharedCommand(Command cmd)
    {
        if(sharedToken=="" || cmd.Id!=sharedToken || cmd.Action!=(role=="S1" ? "input":"macInput")) return;
        if(cmd.Value=="pulse") { sharedPulse=Now; return; }
        if(cmd.Value.Split(',') is [var kind,var x,var y] && int.TryParse(x,out int a) && int.TryParse(y,out int b)
            && new Stroke(kind,a,b) is {Valid:true} s && outgoing.Count<128 && (owner=="" || owner==role))
        {
            if(kind=="move" && outgoing.Count>0 && outgoing[^1].Kind=="move") outgoing[^1]=s;
            else outgoing.Add(s);
            if(inputReady.CurrentCount==0) inputReady.Release();
            return;
        }
        NoteStop(owner!="" && owner!=role ? "双方同时触边，已交还本机" : "键鼠事件异常或积压");
        ResetShared();
        Publish();
    }
    bool AcceptSequence(Stroke[] events,string source,ref string activeSource)
    {
        foreach(var s in events)
        {
            if(IsPictureStart(s) && activeSource=="" && !samePlatform && PictureAllowed &&
               picture is {Live:true} p && s.Kind=="pip:"+p.Token && source==(p.FromMac ? "R1":"S1")){
                activeSource=source;
                continue;
            }
            if(!s.Valid) return false;
            if(s.Kind=="enter" && activeSource=="") activeSource=source;
            else if(s.Kind=="leave" && activeSource==source) activeSource="";
            else if(activeSource!=source || s.Kind is "leave" or "enter" || !samePlatform && source=="R1" && !ReverseValid(s)) return false;
        }
        return true;
    }
    async Task SharedRound(TcpClient client,Wire wire,Offer local,Offer remote,CancellationToken ct)
    {
        SharedFrame packet;
        lock(gate)
        {
            if(active!=client) return;
            if(intent!="" || request!="" || reverseRequest!="") { EndInput(); StopReverse(); Publish(); }
            if(!local.B || !remote.B)
            {
                if(sharedToken!="") { NoteStop("另一台电脑暂停了键鼠共享"); ResetShared(); Publish(); }
                return;
            }
            if(!Offering) { ResetShared(); Publish(); }
            if(nonce=="") nonce=Guid.NewGuid().ToString("N");
            // Keep advertising the user's choice while a failed Mac tap backs off.
            // An empty layout blocks both sides from arming a replacement session.
            packet=new(Offering && Now>=retrySharedAt ? LayoutId : "",nonce,sharedToken,outgoing.ToArray());
            outgoing.Clear();
        }
        var raw=await wire.Exchange(JsonSerializer.Serialize(packet),ct,8192);
        var other=JsonSerializer.Deserialize<SharedFrame>(raw);
        if(other?.Events==null || other.Events.Length>128 || !Guid.TryParseExact(other.Nonce,"N",out _))
            throw new InvalidDataException();
        lock(gate)
        {
            if(active!=client || nonce!=packet.Nonce || !Offering) return;
            string key=LayoutLeader ? nonce+other.Nonce : other.Nonce+nonce;
            if(other.Layout!=LayoutId || packet.Layout!=LayoutId)
            {
                if(sharedToken!="") { ResetShared(); Publish(); }
                return;
            }
            if(sharedToken!=key)
            {
                ResetShared();
                if(releasePending) { Publish(); return; }
                nonce=packet.Nonce;
                sharedToken=key;
                sharedPulse=sharedContact=Now;
                status="键鼠共享就绪";
                Publish();
                return;
            }
            sharedContact=Now;
            // Ownership is local to the adapter, not the advertised role of the peer.
            // Across always means Mac sending or Windows receiving, even with two like adapters.
            string peerSource=role=="S1" ? "R1" : "S1";
            var next=owner;
            // Contending attempts cancel both before clicks or keys reach either desktop.
            if(other.Token!=key || packet.Events.Length!=0 && other.Events.Length!=0 ||
               !AcceptSequence(packet.Events,role,ref next) || !AcceptSequence(other.Events,peerSource,ref next))
            {
                NoteStop(packet.Events.Length!=0 && other.Events.Length!=0 ? "双方同时触边，已交还本机" : "键鼠会话或输入顺序变化，已释放");
                ResetShared(); Publish(); return;
            }
            if(next!=owner) { owner=next; Publish(); }
            if(role=="S1") {
                foreach(var s in other.Events){
                    if(IsPictureStart(s)) receivingPicture=true;
                    if(s.Kind=="leave") receivingPicture=false;
                }
                ReverseReceived?.Invoke(new(key,other.Events));
            }
            else foreach(var s in other.Events)
            {
                if(s.Kind is "enter" or "leave") receivingPicture=false;
                bool focusLost=false;
                if(IsPictureStart(s) ? StartPictureInput(s) :
                   s.Kind is "enter" or "leave" ? sink!.Release() : Inject(s,out focusLost)) continue;
                if(!focusLost)
                    NoteStop("系统无法执行键鼠输入");
                ResetShared(); Publish(); break;
            }
        }
    }
}
