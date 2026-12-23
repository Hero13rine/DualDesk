using System.Text.Json;

namespace Devices;

// Native rectangles stay intact within each desktop. X/Y translate the target
// into the source coordinate system, including negative native origins.
public sealed record MonitorRect(string Key, int X, int Y, int W, int H)
{
    internal int Right => X + W;
    internal int Bottom => Y + H;
    internal bool Intersects(MonitorRect b) => X < b.Right && Right > b.X && Y < b.Bottom && Bottom > b.Y;
}
public sealed record Offset(int X, int Y);
public sealed partial record Desk(MonitorRect[] Source, MonitorRect[] Target, Offset Shift, string Key, string FitSide="")
{
    public static bool Valid(MonitorRect[]? screens) =>
        screens is { Length: > 0 and <= 16 } &&
        screens.All(m => m is { Key.Length: > 0 and <= 64, W: >= 64 and <= 65535, H: >= 64 and <= 65535,
            X: >= -65535 and <= 65535, Y: >= -65535 and <= 65535 } &&
            m.Key.All(char.IsAsciiLetterOrDigit) && screens.All(b => b!=null && (ReferenceEquals(m,b) || !m.Intersects(b)))) &&
        screens.Select(m => m.Key).Distinct().Count() == screens.Length &&
        screens.Max(m=>m.Right)-screens.Min(m=>m.X)<=65535 && screens.Max(m=>m.Bottom)-screens.Min(m=>m.Y)<=65535;

    public bool Touches(Offset shift)
    {
        if (Math.Abs((long)shift.X)>200000 || Math.Abs((long)shift.Y)>200000) return false;
        bool adjacent=false;
        foreach(var panel in Target)
        {
            var b=panel with { X=panel.X+shift.X, Y=panel.Y+shift.Y };
            foreach (var a in Source)
            {
                if (a.Intersects(b)) return false;
                var w=Math.Min(a.Right,b.Right)-Math.Max(a.X,b.X);
                var h=Math.Min(a.Bottom,b.Bottom)-Math.Max(a.Y,b.Y);
                if (w==0 && h>=24 || h==0 && w>=24) adjacent=true;
            }
        }
        return adjacent;
    }

    public Offset Snap(Offset p)
    {
        Offset? best = null;
        double score = double.MaxValue;
        void Try(int x,int y)
        {
            double deltaX = (double)x-p.X, deltaY = (double)y-p.Y;
            double distance = deltaX*deltaX + deltaY*deltaY;
            if (distance >= score) return;
            var candidate=new Offset(x,y);
            if (!Touches(candidate)) return;
            best=candidate;
            score = distance;
        }
        static int Align(int value,int min,int max,int start,int end)
        {
            var near = new[]{start,end,(start+end)/2}.MinBy(v=>Math.Abs((long)v-value));
            return Math.Clamp(Math.Abs((long)near-value)<=40 ? near : value,min,max);
        }
        foreach (var a in Source)
        foreach (var b in Target)
        {
            int y = Align(p.Y,a.Y-b.Bottom+24,a.Bottom-b.Y-24,a.Y-b.Y,a.Bottom-b.Bottom);
            int x = Align(p.X,a.X-b.Right+24,a.Right-b.X-24,a.X-b.X,a.Right-b.Right);
            Try(a.Right-b.X,y);
            Try(a.X-b.Right,y);
            Try(x,a.Bottom-b.Y);
            Try(x,a.Y-b.Bottom);
            // A second panel may obstruct the nearest point on this edge.
            Try(a.Right-b.X,a.Y-b.Y);
            Try(a.X-b.Right,a.Y-b.Y);
            Try(a.X-b.X,a.Bottom-b.Y);
            Try(a.X-b.X,a.Y-b.Bottom);
        }
        return best!;
    }

    public Offset Beside(string side)
    {
        var a = Source; var b = Target;
        int x = (a.Min(r=>r.X)+a.Max(r=>r.Right)-b.Min(r=>r.X)-b.Max(r=>r.Right))/2;
        int y = (a.Min(r=>r.Y)+a.Max(r=>r.Bottom)-b.Min(r=>r.Y)-b.Max(r=>r.Bottom))/2;
        return Snap(side switch {
            "left" => new(a.Min(r=>r.X)-b.Max(r=>r.Right),y),
            "top" => new(x,a.Min(r=>r.Y)-b.Max(r=>r.Bottom)),
            "bottom" => new(x,a.Max(r=>r.Bottom)-b.Min(r=>r.Y)),
            _ => new(a.Max(r=>r.Right)-b.Min(r=>r.X),y)
        });
    }
}

public sealed partial class Link
{
    // Sent only on changes, in the existing permission round after V5 negotiation.
    sealed record DeskUpdate(MonitorRect[] Screens, string Key, Offset? Location, int Identify, int Edit, bool Ready, string FitSide="", ExchangeState? Handoff=null, DisplayWire? Hardware=null, ScreenInfo? Screen=null,FileClipboardWire? FileClipboard=null,
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool Poll=false);
    bool canFit;
    MonitorRect[] monitors = [], otherScreens = [];
    Desk? desk;
    bool modern, dirty, restore, receiverReady, aligned;
    int identify, remoteIdentify, edit, receivedEdit, flash;
    readonly HashSet<string> suspended = new();
    bool pairInput, pairReverse, pairText;

    Peer Current => registry.Peers.Single(p=>p.Id==online);
    string InputGrant => role=="S1" ? SendInput : ReceiveInput;

    void ClearDesk()
    {
        menuRevision++;
        remoteScreen=null; pendingSwitch=null; closingCamera=stoppedPicture=restoredLayout="";
        partner=null; ClearHandoff(); cancelled="";
        FinishDisplay(); remoteAdapter=false; finishedDisplay=displayNote="";
        aligned=false;
        desk=null;
        otherScreens=[];
        canFit=modern=dirty=restore=receiverReady=false;
        identify=remoteIdentify=edit=receivedEdit=0;
    }
    void Rebuild()
    {
        menuRevision++;
        EndPicture();
        partner=null; ClearHandoff();
        ResetShared();
        if (macEdge) { StopReverse(); restoreReverse=true; }
        if (edge!="" || requestedEdge!="") EndInput();
        aligned=false;
        desk=null;
        if (online=="" || !Desk.Valid(monitors) || !Desk.Valid(otherScreens)) return;
        var a = role=="S1" ? monitors : otherScreens;
        var b = role=="S1" ? otherScreens : monitors;
        // Native adapters expect local Source on Mac and local Target on Windows.
        // Both machines hash the leader's order even for identical monitor IDs.
        var ordered=samePlatform && !LayoutLeader ? new[]{b,a} : new[]{a,b};
        var key=Hash((samePlatform ? "same/" : "")+JsonSerializer.Serialize(ordered));
        var next = new Desk(a,b,new(0,0),key);
        var peer = Current;
        var saved=peer.Layouts?.GetValueOrDefault(key);
        // A position chosen while pairing on the non-leading Mac is a real edit.
        if (samePlatform && !LayoutLeader && saved==null && IsSide(peer.Placement)) edit++;
        desk=next with { Shift=saved!=null && next.Touches(saved) ? saved : next.Beside(peer.Placement) };
        if(peer.Fitted?.GetValueOrDefault(key) is string side && CanProject(next,side))
            desk=desk with { FitSide=side };
        if (peer.LastDesk?.Key!=key || peer.LastDesk.Shift!=desk.Shift || peer.LastDesk.FitSide!=desk.FitSide) Replace(peer with { LastDesk=desk });
        dirty=true;
        restore=true;
    }
    bool CanProject(Desk layout,string side)
    {
        if(!canFit || !IsSide(side) || (layout with { FitSide=side }).Projected==null) return false;
        // A very small panel may collapse in just one of the two native views.
        return !samePlatform || new Desk(layout.Target,layout.Source,Invert(layout.Shift)!,
            layout.Key,Opposite(side)).Projected!=null;
    }
    void MoveDesk(Offset position,string fit="")
    {
        if (desk==null || desk.Shift==position && desk.FitSide==fit) return;
        if (fit!="" && !CanProject(desk,fit))
        {
            status="无法对齐当前屏幕，请使用自定义排列";
            return;
        }
        ResetShared();
        if (macEdge) { StopReverse(); restoreReverse=true; }
        if (edge!="" || requestedEdge!="") EndInput();
        var p=Current;
        var layouts=new Dictionary<string,Offset>(p.Layouts ?? []) { [desk.Key]=position };
        if (layouts.Count>32) layouts.Remove(layouts.Keys.First(k=>k!=desk.Key));
        var fitted=new Dictionary<string,string>(p.Fitted ?? []);
        foreach(var key in fitted.Keys.Except(layouts.Keys).ToArray()) fitted.Remove(key);
        if(fit!="") fitted[desk.Key]=fit;
        else if(canFit) fitted.Remove(desk.Key);
        var moved=desk with { Shift=position,FitSide=fit };
        Replace(p with { Layouts=layouts,LastDesk=moved,Fitted=fitted });
        aligned=false;
        desk=moved;
        restore=dirty=true;
        status="屏幕位置已保存";
    }
    static Offset? Invert(Offset? p) => p==null ? null : new(-p.X,-p.Y);
    static string Opposite(string side) => side switch {
        "left"=>"right", "right"=>"left", "top"=>"bottom", "bottom"=>"top",
        ""=>"", _=>throw new InvalidDataException()
    };
    bool ReadDesk(string json)
    {
        var update=JsonSerializer.Deserialize<DeskUpdate>(json) ?? throw new InvalidDataException();
        if (update.Screens==null || update.Screens.Length>0 && !Desk.Valid(update.Screens)) throw new InvalidDataException();
        if (role=="S1" && update.Ready!=receiverReady)
        {
            receiverReady=update.Ready;
            if (receiverReady) restore=true;
        }
        if (!otherScreens.SequenceEqual(update.Screens))
        {
            otherScreens=update.Screens;
            Rebuild();
        }
        if (samePlatform)
        {
            // A peer describes the opposite translation, in its own desktop coordinates.
            update=update with { Location=Invert(update.Location), FitSide=Opposite(update.FitSide) };
        }
        if (!LayoutLeader && desk!=null && update.Key==desk.Key &&
            (update.Location!=desk.Shift || update.FitSide!=desk.FitSide || update.Edit!=receivedEdit)) dirty=true;
        if (update.Identify!=remoteIdentify) { remoteIdentify=update.Identify; flash++; }
        if (desk!=null && update.Key==desk.Key && update.Location is {} move &&
            (!LayoutLeader || receivedEdit!=update.Edit))
        {
            // Only accept a native, non-overlapping edge contact.
            if (!desk.Touches(move)) throw new InvalidDataException();
            MoveDesk(move,canFit ? update.FitSide : "");
        }
        // Never mint a fresh control request while the receiver is still
        // applying its previous default position for a new monitor set.
        if (LayoutLeader && desk!=null)
        {
            bool matches=update.Key==desk.Key && update.Location==desk.Shift && update.FitSide==desk.FitSide;
            if (matches && !aligned) restore=true;
            if (!matches) dirty=true;
            aligned=matches;
        }
        // Keep idle binding metadata while the independent hardware lease is pending.
        // Otherwise a rejection without topology change removes both sets of controls.
        if(display==null || update.Handoff?.Phase=="") ReadHandoff(update.Handoff);
        if(update.Screen?.Plan is {} profile && !profile.Valid()) throw new InvalidDataException();
        if(role=="S1" && remoteScreen?.Plan!=update.Screen?.Plan){CancelSwitch();menuRevision++;}
        if(remoteScreen?.SupportsPlan!=update.Screen?.SupportsPlan && localPlan!=null) dirty=true;
        remoteScreen=update.Screen;
        ReadFileClipboard(update.FileClipboard);
        ReadDisplay(update.Hardware);
        CheckSwitch();
        receivedEdit=update.Edit;
        Publish();
        return update.Poll;
    }
    void PrepareDesk()
    {
        if (!modern || !restore || recovery!="" || suspended.Count!=0 || releasePending) return;
        var p=Current;
        restore=false;
        foreach (var d in p.Sync ?? [])
            if (Directions.Contains(d) && p.Grants?.Contains(d)==true)
                wanted.TryAdd(d,Guid.NewGuid().ToString("N"));
        if (!externalInput && !samePlatform && !Mutual && reverseRequest=="" && desk!=null && role=="S1" && aligned && receiverReady && p.AutoInput && p.Grants?.Contains(SendInput)==true && intent=="")
        {
            edge=IsSide(p.Placement) ? p.Placement : "right";
            intent=Guid.NewGuid().ToString("N");
            status="正在恢复跨屏";
        }
        Publish();
    }
    void AnswerInput()
    {
        answer="+"+request;
        edge=requestedEdge;
        request=requestedEdge="";
        intent=Guid.NewGuid().ToString("N");
        status="正在建立键鼠会话";
    }
    void DisableInput()
    {
        EndInput();
        if (online!="" && Current.AutoInput) { Replace(Current with { AutoInput=false }); dirty=true; }
    }
    void ForgetSync(string? direction=null)
    {
        if (online=="" || Current.Sync is not { Length:>0 } prefs) return;
        Replace(Current with { Sync=direction==null ? [] : prefs.Except([direction]).ToArray() });
    }
    void DeskCommand(Command cmd,Peer? peer)
    {
        if (cmd.Action=="screens")
        {
            var next=JsonSerializer.Deserialize<MonitorRect[]>(cmd.Value);
            if (!Desk.Valid(next)) next=[];
            if (!monitors.SequenceEqual(next!))
            {
                monitors=next!;
                if (LayoutLeader) edit++;
                Rebuild();
                dirty=true;
            }
            return;
        }
        if (cmd.Action=="identify")
        {
            flash++;
            if (modern) { identify++; dirty=true; }
            return;
        }
        if (peer==null || peer.Id!=online || !modern) return;
        if(cmd.Action=="alignment" && canFit && desk!=null && cmd.Value is "fit" or "custom")
        {
            edit++;
            MoveDesk(desk.Shift,cmd.Value=="custom" ? "" : desk.ContactSide(desk.Shift));
            return;
        }
        if (cmd.Action=="arrange" && desk!=null && cmd.Value.Split(',') is [var key,var x,var y] &&
            key==desk.Key && int.TryParse(x,out int dx) && int.TryParse(y,out int dy))
        {
            if(desk.Projected is {} visible)
            {
                // The two modes use different origins. Apply only the drag delta
                // to the visible group and leave the saved custom offset intact.
                var a=desk.Source;
                double xDistance=(visible.Min(r=>r.X)+visible.Max(r=>r.Right)-a.Min(r=>r.X)-a.Max(r=>r.Right))/2.0
                    + dx-desk.Shift.X;
                double yDistance=(visible.Min(r=>r.Y)+visible.Max(r=>r.Bottom)-a.Min(r=>r.Y)-a.Max(r=>r.Bottom))/2.0
                    + dy-desk.Shift.Y;
                double xSpan=a.Max(r=>r.Right)-a.Min(r=>r.X)+visible.Max(r=>r.Right)-visible.Min(r=>r.X);
                double ySpan=a.Max(r=>r.Bottom)-a.Min(r=>r.Y)+visible.Max(r=>r.Bottom)-visible.Min(r=>r.Y);
                var side=Math.Abs(xDistance)/xSpan>Math.Abs(yDistance)/ySpan
                    ? (xDistance<0?"left":"right") : (yDistance<0?"top":"bottom");
                if(side!=desk.FitSide) { edit++; MoveDesk(desk.Shift,side); }
            }
            else
            {
                var next=desk.Snap(new(dx,dy));
                if(next!=desk.Shift) { edit++; MoveDesk(next); }
            }
        }
        if (cmd.Action=="beside" && desk!=null && IsSide(cmd.Value))
        {
            edit++;
            Replace(peer with { Placement=cmd.Value });
            MoveDesk(desk.Beside(cmd.Value));
        }
        if (cmd.Action=="always" && inputAvailable && desk!=null && suspended.Count==0 && !releasePending)
        {
            if (role=="R1" && cmd.Value!=request) return;
            Grant(peer,[InputGrant]);
            Replace(Current with { AutoInput=true, AutoReverse=false });
            dirty=true;
            if (role=="R1" && request!="" && requestedEdge!="") AnswerInput();
            else if (role=="S1")
            {
                EndInput();
                edge=IsSide(peer.Placement) ? peer.Placement : "right";
                intent=Guid.NewGuid().ToString("N");
                status=receiverReady ? "正在开启跨屏" : "等待另一台电脑允许跨屏";
            }
        }
        if (cmd.Action=="remember" && cmd.Value is "文本" or "全部" or "图片")
        {
            var sync=Directions.Where(d=>cmd.Value=="全部" || d[2..]==cmd.Value).ToArray();
            Grant(peer,sync);
            Replace(Current with { Sync=sync });
            foreach(var d in Directions.Except(sync)) Pause(d);
            foreach(var d in sync) wanted.TryAdd(d,Guid.NewGuid().ToString("N"));
            status="剪贴板偏好已保存";
        }
    }
}
