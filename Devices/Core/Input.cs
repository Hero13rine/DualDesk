using System.Text.Json;

namespace Devices;

// Coordinates span the virtual desktop. Keys are a subset of Windows virtual keys.
public readonly record struct Stroke(string Kind, int X, int Y = 0)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => Kind switch {
        "enter" or "leave" => X == 0 && Y == 0,
        "unicode" => X is >=32 and <=0x10ffff and not (>=0xd800 and <=0xdfff) and not 127 && Y==0,
        "move" => X is >= 0 and <= 65535 && Y is >= 0 and <= 65535,
        "wheel" or "horizontal" => X is >= -1200 and <= 1200 && Y == 0,
        "button" => X is >= 1 and <= 5 && Y is 0 or 1,
        "key" => Y is 0 or 1 && X is 8 or 9 or 13 or 16 or 17 or 18 or 20 or 27 or >= 32 and <= 40 or
            45 or 46 or >= 48 and <= 57 or >= 65 and <= 91 or
            >= 96 and <= 107 or >= 109 and <= 126 or 144 or 226 or >= 186 and <= 192 or >= 219 and <= 222,
        _ => false
    };
}

public sealed class InputSink(Func<Stroke,bool> inject)
{
    public Func<(int Width,int Height)>? Desktop { get; init; }
    public Func<MonitorRect,bool>? Focused { get; init; }
    readonly List<Stroke> held = new();
    internal bool HoldingInput => held.Count!=0;
    internal bool OnlyLeft => held is [{Kind:"button",X:1,Y:1}];
    internal bool HoldingKey => held.Any(s=>s.Kind=="key");
    public bool Apply(Stroke s)
    {
        if (!s.Valid || s.Kind is "enter" or "leave") return false;
        if (s.Kind is "unicode" or "move" or "wheel" or "horizontal") return inject(s);
        var down = s with { Y = 1 };
        if (s.Y == 0 && !held.Contains(down)) return true;
        if (!inject(s)) return false;
        if (s.Y == 0) held.Remove(down);
        else if (!held.Contains(down)) held.Add(down);
        return true;
    }
    public bool Release()
    {
        for (int i = held.Count - 1; i >= 0; i--)
            if (inject(held[i] with { Y = 0 })) held.RemoveAt(i);
        return held.Count == 0;
    }
}

public sealed partial class Link
{
    const string SendInput = "发送键鼠输入", ReceiveInput = "接收键鼠输入";
    readonly List<Stroke> strokes = new();
    // Only the sender paces an active session. A wakeup carries no input or authority.
    readonly SemaphoreSlim inputReady = new(0,1);
    readonly InputSink? sink;
    readonly string role;
    bool inputAvailable, extendedInput, windowsKey, inputRequests;
    // Receiver replies only to the nonce and placement actually displayed for approval.
    string request = "", requestedEdge = "", answer = "";
    string intent = "", session = "";
    long lastPulse;
    bool releasePending;
    string edge = "";
    int width, height;
    bool across;
    bool receivingPicture, picturePositioned, externalInput;
    readonly PicturePreference picturePreference;
    bool viewOnly=>picturePreference.ViewOnly;
    void SetViewOnly(bool enabled){
        if(enabled) ReleasePictureInput();
        picturePreference.Set(enabled);
        if(viewOnly){
            if(!enabled) ReleasePictureInput();
            if(role=="R1" && remoteScreen?.Scoped!=true && picture!=null){
                EndPicture();
                status="旧版查看端无法区分跨屏与画中画输入，已停止画面";
            }
        }
        dirty=true;
    }
    bool PictureAllowed=>!externalInput && !viewOnly && remoteScreen is {Scoped:true,ViewOnly:false};
    void ReleasePictureInput(){
        if(sharedPicture || receivingPicture && sharedToken!="") ResetShared();
        if(pictureControl || receivingPicture) EndInput();
    }
    static bool IsPictureStart(Stroke s)=>s.Kind?.StartsWith("pip:",StringComparison.Ordinal)==true;
    bool StartPictureInput(Stroke s){
        if(!SendingPicture || !PictureAllowed || picture is not {Live:true} p || s.Kind!="pip:"+p.Token || !sink!.Release()) return false;
        picturePositioned=false;
        receivingPicture=true;
        return true;
    }
    const string FocusLost="请将前台窗口移到共享屏幕，再点击画面";
    bool PictureFocusLost => receivingPicture && picture is {Live:true} p && sink!.Focused?.Invoke(p.Screen)==false;
    bool Inject(Stroke s,out bool focusLost){
        focusLost=false;
        if(!receivingPicture) return s.Kind!="unicode" && sink!.Apply(s);
        if(!PictureAllowed || picture is not {Live:true} p) return false;
        // Windows viewers send coordinates relative to the selected screen. Convert
        // on the source using native bounds, independent of layout fit and zoom.
        if(samePlatform){
            if(s.Kind=="move"){
                var m=p.Screen;
                int left=monitors.Min(r=>r.X),top=monitors.Min(r=>r.Y);
                static int Map(int value,int start,int size,int span) =>
                    (int)(((start+Math.Round(value*(size-1)/65535.0)+0.5)*65536)/span);
                s=new("move",Map(s.X,m.X-left,m.W,monitors.Max(r=>r.Right)-left),
                             Map(s.Y,m.Y-top,m.H,monitors.Max(r=>r.Bottom)-top));
                picturePositioned=true;
            }
            if(!picturePositioned) return false;
        }
        if(s.Kind is "key" or "unicode" && PictureFocusLost){
            focusLost=true;
            NoteStop(FocusLost);
            return false;
        }
        return sink!.Apply(s);
    }
    bool ApplyInput(Stroke s)
    {
        if (IsPictureStart(s)) return edge=="" && StartPictureInput(s);
        if (!s.Valid) return false;
        if (s.Kind is "enter" or "leave")
        {
            if (edge == "" || across == (s.Kind == "enter") || !sink!.Release()) return false;
            across = !across;
            Publish();
            return true;
        }
        return (edge == "" || across) && Inject(s,out _);
    }
    void EndInput()
    {
        pictureControl=false;
        receivingPicture=false;
        if (inputRequests && role == "R1")
        {
            if (request != "") answer = "-" + request;
            else if (answer.StartsWith('+')) answer = "-" + answer[1..];
        }
        request = requestedEdge = "";
        intent = session = edge = "";
        width = height = 0;
        across = false;
        strokes.Clear();
        releasePending = sink?.Release() == false;
    }

    void EnqueueInput(Command cmd)
    {
        if (role != "S1" || session == "" || cmd.Id != session) return;
        if (cmd.Value == "pulse") { lastPulse = Now; return; }
        if (cmd.Value.Split(',') is [var kind,var x,var y] && int.TryParse(x,out int a) && int.TryParse(y,out int b)
            && new Stroke(kind,a,b) is { Valid:true } s && strokes.Count < 128)
        {
            if (kind == "move" && strokes.Count > 0 && strokes[^1].Kind == kind) strokes[^1] = s;
            else strokes.Add(s);
            if (inputReady.CurrentCount == 0) inputReady.Release();
            return;
        }
        EndInput();
        status = "输入异常或积压，已停止";
        Publish();
    }

    // Both peers decide framing from the exchanged offers, even if Stop races this round.
    async Task InputRound(System.Net.Sockets.TcpClient client, Wire wire, Offer local, Offer remote, CancellationToken ct)
    {
        string payload = "[]";
        bool pair = (local.R,remote.R) is ("S1","R1") or ("R1","S1");
        bool framed = pair && Guid.TryParseExact(local.N,"N",out _) && Guid.TryParseExact(remote.N,"N",out _);
        var source = role == "S1" ? local : remote;
        var target = role == "S1" ? remote : local;
        var side = source.E ?? "";
        bool requests = pair && remote.V >= 4;
        bool ready = framed && (!requests || target.Answer == "+" + source.N && target.E == side);
        string key = role == "S1" ? local.N + remote.N : remote.N + local.N;
        lock (gate)
        {
            if (client != active) return;
            bool extended = pair && remote.V >= 2;
            bool win = pair && remote.V >= 3;
            bool changed = inputRequests != requests || inputAvailable != pair || extendedInput != extended || windowsKey != win;
            if (pair && inputAvailable && inputRequests != requests) throw new InvalidDataException();
            inputRequests = requests;
            windowsKey = win;
            extendedInput = extended;
            inputAvailable = pair;
            if (requests && role == "R1" && intent == "")
            {
                string next = Guid.TryParseExact(remote.N,"N",out _) && (side == "" || IsSide(side))
                    && answer != "-" + remote.N ? remote.N! : "";
                if (next != "" && next == request && requestedEdge != side)
                    throw new InvalidDataException();
                if (next != request)
                {
                    status = next == "" ? "另一台电脑已取消键鼠请求" : "收到键鼠共享请求";
                    request = next;
                    requestedEdge = next == "" ? "" : side;
                    bool trusted=modern ? (requestedEdge=="" ? Current.PadTrusted : !Mutual && desk!=null && Current.AutoInput)
                        : Current.LegacyInputScopes?.Contains(requestedEdge)==true;
                    if (request!="" && trusted &&
                        Current.Grants?.Contains(ReceiveInput)==true && !releasePending) AnswerInput();
                    changed = true;
                }
            }
            if (requests && intent != "" && intent == local.N &&
                (role == "S1" ? remote.Answer == "-" + intent : !ready))
            {
                status = role == "S1" ? (session == "" ? "另一台电脑已拒绝键鼠请求" : "另一台电脑已停止键鼠共享") : "键鼠请求已结束";
                EndInput();
                changed = true;
            }
            if (intent != "" && intent == local.N)
            {
                bool validEdge = side == "" || (side is "left" or "right" or "top" or "bottom" &&
                    target.W is >= 64 and <= 65535 && target.H is >= 64 and <= 65535);
                if (ready && (!validEdge || session != "" && (side != edge ||
                    edge != "" && (width != target.W || height != target.H))))
                {
                    EndInput();
                    status = "跨屏不可用或布局已变化，请更新双方应用或重新开始";
                    changed = true;
                }
                else if (!pair || session != "" && (!ready || key != session))
                {
                    EndInput();
                    changed = true;
                }
                else if (ready && session == "")
                {
                    status = "键鼠共享已连接";
                    session = key;
                    if(role=="S1" && pictureControl && picture!=null)
                        strokes.Add(new("pip:"+picture.Token,0));
                    edge = side;
                    if (edge != "") (width,height) = (target.W,target.H);
                    lastPulse = Now;
                    changed = true;
                }
                if (session != "" && role == "S1")
                {
                    // A move arriving during the header exchange is already in this batch.
                    inputReady.Wait(0);
                    payload = JsonSerializer.Serialize(strokes);
                    strokes.Clear();
                }
            }
            if (changed) Publish();
        }
        if (!framed) return;
        var incoming = await wire.Exchange(payload,ct,8192);
        var batch = JsonSerializer.Deserialize<Stroke[]>(incoming);
        if (batch == null || batch.Length > 128 || role == "S1" && batch.Length != 0)
            throw new InvalidDataException();
        lock (gate)
        {
            if (!ready || active != client || session != key || role != "R1") return;
            lastPulse = Now;
            foreach (var s in batch)
                if (!ApplyInput(s))
                {
                    status = "无法执行输入，已停止";
                    EndInput();
                    Publish();
                    break;
                }
        }
    }
}
