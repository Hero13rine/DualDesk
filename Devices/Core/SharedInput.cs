using System.Net.Sockets;
using System.Text.Json;

namespace Devices;

public sealed partial class Link
{
    // V9 peers exchange the same frame. Ownership lasts from enter to leave,
    // independent of the TLS initiator and of the native input adapter.
    record SharedFrame(string Layout,string Nonce,string Token,Stroke[] Events,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        DragFrame? Drag=null,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        TransferBudget.Slot Slot=TransferBudget.Slot.Both);
    bool canShare, remoteOffering;
    long retrySharedAt;
    bool PadBlocked => Mutual || remoteOffering;
    string nonce="", sharedToken="", owner="";
    long sharedPulse, sharedContact, idleContact, notifiedIdle, lastLocalBatch;
    bool sendingStrokes,sharedLeft;
    DragFlight? Returning=>role=="S1" ? dragToHere : dragFromHere;

    // Only a verified Windows shell drag may convert an existing Mac
    // left-button hold. These coordinates never enter the OS input adapter.
    bool ReturnStroke(Stroke s,out bool drop)
    {
        drop=s.Kind?.StartsWith("drop:",StringComparison.Ordinal)==true;
        if(!ReturnEnabled || Returning is not {Returning:true,Release:""} file || returnRelease!=null ||
           s.Kind!=(drop ? "drop:" : "carry:")+file.File.Token)return false;
        return OnScreen(new(file.Point.Screen,s.X,s.Y),role=="S1" ? monitors:otherScreens);
    }
    bool MoveReturn(Stroke s)
    {
        if(!ReturnStroke(s,out bool drop) || sink?.OnlyLeft!=true || dragFromHere is not {} file)return false;
        if(file.Point.X!=s.X || file.Point.Y!=s.Y){
            dragFromHere=file with {Point=new(file.Point.Screen,s.X,s.Y),Step=file.Step+1};
            remoteDrop=null;
        }
        dragPulse=Now;
        if(!drop)return true;
        returnRelease=dragFromHere.Point;
        return sink.Release();
    }

    // A shared round includes permission and capability exchanges. Validated
    // replies can maintain readiness while idle, never extend active control.
    bool SharedIdle=>!DragActive && owner=="" && !sharedPicture && !receivingPicture && !releasePending &&
        !sendingStrokes && outgoing.Count==0 && sink?.HoldingInput!=true;

    void IdleProgress()
    {
        if(sharedToken=="" || !SharedIdle || ExpireShared())return;
        idleContact=Now;
        // The Mac receiver has an independent deadline on the local pipe.
        // Report progress only on slow rounds, with no input authority.
        if(role=="S1" && idleContact-Math.Max(sharedContact,notifiedIdle)>=300){
            notifiedIdle=idleContact;
            ReverseReceived?.Invoke(new(sharedToken,[],IdleOnly:true));
        }
    }

    // Check before refreshing a timestamp as well as on the periodic timer.
    // A delayed callback must not make an expired key event current again.
    bool ExpireShared(bool input=false)
    {
        if(sharedToken=="")return false;
        long now=Now;
        if(sharedPicture && now-picturePulse>1200){
            NoteStop("画中画失去响应，已交还本机");
            ResetShared();
            Publish();
            return true;
        }
        long contact=!input && SharedIdle ? idleContact : sharedContact;
        if(now-sharedPulse<=1200 && now-contact<=1200)return false;
        ResetShared();
        status="共享响应超时，已释放键鼠";
        NoteStop(now-sharedPulse>1200 ? "本机键鼠监听超时" : "另一台电脑键鼠响应超时");
        Publish();
        return true;
    }
    // Scoped entry is negotiated separately. It grants no extra input rights
    // and ends with the same ordered leave as ordinary edge crossing.
    bool sharedPicture;
    long picturePulse;
    void PictureInput(Command cmd)
    {
        if(DragActive || !PictureAllowed || SendingPicture || sharedToken=="" || !Offering ||
           picture is not {Live:true} p || cmd.Id!=sharedToken+p.Token) return;
        if(ExpireShared(true))return;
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
        ResetDrag();
        if(sharedToken=="") return;
        sharedLeft=sendingStrokes=sharedPicture=receivingPicture=false;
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
        if(ExpireShared(cmd.Value!="pulse"))return;
        if(cmd.Value=="pulse") { sharedPulse=Now; return; }
        if(DragActive && role=="S1" && owner=="S1" && sharedLeft && Returning?.Returning==true &&
            cmd.Value.Split(',') is [var name,var sx,var sy] && int.TryParse(sx,out var px) && int.TryParse(sy,out var py)){
            var point=new Stroke(name,px,py);
            if(ReturnStroke(point,out _) && outgoing.Count<128){
                if(outgoing.Count>0 && outgoing[^1].Kind.StartsWith("carry:",StringComparison.Ordinal))outgoing[^1]=point;
                else outgoing.Add(point);
                WakeDrag();
                return;
            }
            // Motion already queued by the Mac tap before the offer arrived.
            if(name=="move")return;
        }
        if(DragActive){
            CancelDrag("已交还本机，拖放已取消");
            ResetShared();
            Publish();
            return;
        }
        if(cmd.Value.Split(',') is [var kind,var x,var y] && int.TryParse(x,out int a) && int.TryParse(y,out int b)
            && new Stroke(kind=="enterAt" ? "move":kind,a,b) is {Valid:true} s &&
            outgoing.Count+(kind=="enterAt" ? 2:1)<=128 && (owner=="" || owner==role))
        {
            // One local command, one wakeup. Keep the two existing wire events
            // together and preserve the landing before coalescing later motion.
            if(kind=="enterAt") outgoing.Add(new("enter",0));
            bool landing=outgoing is [.., {Kind:"enter"}, {Kind:"move"}];
            if(kind=="move" && !landing && outgoing is [.., {Kind:"move"}]) outgoing[^1]=s;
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
            if(IsPictureStart(s) && activeSource=="" && PictureAllowed &&
               picture is {Live:true} p && s.Kind=="pip:"+p.Token && (source==role)!=p.Sending){
                activeSource=source;
                continue;
            }
            if(source=="S1" && activeSource==source && sharedLeft && ReturnStroke(s,out bool drop)){
                if(drop)activeSource="";
                continue;
            }
            if(!s.Valid) return false;
            if(s.Kind=="enter" && activeSource=="") activeSource=source;
            else if(s.Kind=="leave" && activeSource==source) activeSource="";
            else if(activeSource!=source || s.Kind is "leave" or "enter" || !samePlatform && source=="R1" && !ReverseValid(s)) return false;
        }
        return true;
    }
    async Task SharedRound(TcpClient client,Wire wire,Offer local,Offer remote,TransferBudget budget,CancellationToken ct)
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
            else if(SharedIdle)IdleProgress();
            else ExpireShared(true);
            if(nonce=="") nonce=Guid.NewGuid().ToString("N");
            // Keep advertising the user's choice while a failed Mac tap backs off.
            // An empty layout blocks both sides from arming a replacement session.
            bool overlap=sharedToken!="" && local.P==2 && remote.P==2 && local.F==2 && remote.F==2 &&
                local.Length==0 && remote.Length==0 && picture is {Live:true} && pictureOffset>0 &&
                job?.View is {Phase:"send" or "receive",Offset:>0} file && file.Offset<file.Length;
            packet=new(Offering && Now>=retrySharedAt ? LayoutId : "",nonce,sharedToken,outgoing.ToArray(),LocalDragFrame(),
                overlap ? budget.Proposal : TransferBudget.Slot.Both);
            sendingStrokes=packet.Events.Length!=0;
            outgoing.Clear();
        }
        var body=JsonSerializer.Serialize(packet);
        if(packet.Slot!=TransferBudget.Slot.Both && System.Text.Encoding.UTF8.GetByteCount(body)>8192){
            packet=packet with {Slot=TransferBudget.Slot.Both};
            body=JsonSerializer.Serialize(packet);
        }
        var raw=await wire.Exchange(body,ct,8192);
        var other=JsonSerializer.Deserialize<SharedFrame>(raw);
        if(other?.Events==null || other.Events.Length>128 || !Guid.TryParseExact(other.Nonce,"N",out _))
            throw new InvalidDataException();
        // Framing depends only on the exchanged packets. A local stop during
        // the read must not cause the two ends to expect different headers.
        budget.Select(packet.Token==other.Token && packet.Layout==other.Layout ?
            packet.Slot : TransferBudget.Slot.Both,other.Slot);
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
                sharedPulse=sharedContact=idleContact=Now;
                lastLocalBatch=notifiedIdle=0;
                status="键鼠共享就绪";
                Publish();
                return;
            }
            if(ExpireShared(other.Events.Length!=0))return;
            sendingStrokes=false;
            sharedContact=idleContact=Now;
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
            var forward=role=="S1" ? packet.Events:other.Events;
            var reverse=role=="S1" ? other.Events:packet.Events;
            bool returning=ReturnEnabled && owner=="S1" && sharedLeft && reverse.Length==0 &&
                (Returning?.Returning==true || role=="S1" && other.Drag?.Flight?.Returning==true) &&
                forward.All(e=>e.Kind=="move" || ReturnStroke(e,out _));
            if((DragActive || other.Drag?.Flight!=null) && (packet.Events.Length!=0 || other.Events.Length!=0) && !returning){
                NoteStop("输入与文件拖放冲突，已交还本机");
                ResetShared();
                Publish();
                return;
            }
            bool wasReturning=ReturnSource;
            foreach(var e in forward){
                if(e.Kind=="button" && e.X==1)sharedLeft=e.Y==1;
                if(e.Kind=="leave")sharedLeft=false;
                if(e.Kind.StartsWith("drop:",StringComparison.Ordinal)){
                    sharedLeft=false;
                    if(role=="S1" && dragToHere is {} incoming)
                        returnRelease=new(incoming.Point.Screen,e.X,e.Y);
                }
            }
            bool changed=next!=owner;
            owner=next;
            changed |= ReadDragFrame(other.Drag);
            if(role=="S1") {
                foreach(var s in other.Events){
                    if(IsPictureStart(s)) receivingPicture=true;
                    if(s.Kind=="leave") receivingPicture=false;
                }
                // File bursts can complete hundreds of empty rounds per second.
                // Only coalesce local pipe heartbeats when Mac is not controlled.
                // Every input and every active reverse check is delivered as before.
                if(other.Events.Length!=0 || owner=="R1" || sharedContact-lastLocalBatch>=100){
                    lastLocalBatch=sharedContact;
                    ReverseReceived?.Invoke(new(key,other.Events));
                }
            }
            else foreach(var s in other.Events)
            {
                if(returning){
                    if(s.Kind=="move" || MoveReturn(s))continue;
                    ResetShared();Publish();return;
                }
                if(s.Kind is "enter" or "leave") receivingPicture=false;
                bool focusLost=false;
                if(IsPictureStart(s) ? StartPictureInput(s) :
                   s.Kind is "enter" or "leave" ? sink!.Release() : Inject(s,out focusLost)) continue;
                if(!focusLost)
                    NoteStop("系统无法执行键鼠输入");
                ResetShared(); Publish(); return;
            }
            // Let the adapter position or retire the cursor before rendering
            // the change of ownership on the same UI queue.
            if(changed || wasReturning!=ReturnSource) Publish();
        }
    }
}
