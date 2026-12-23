using System.Net.Sockets;
using System.Text.Json;

namespace Devices;

public sealed record Picture(string Token, MonitorRect Screen, bool Live, bool FromMac=false, bool Sending=false);
public sealed record MacFrameRequest(string MacDemand,string Token);
public sealed record PictureFrame(string PictureToken, byte[] Bytes);
public interface IPictureSource : IDisposable
{
    byte[] Next();
}

public sealed partial class Link
{
    const int FrameLimit = 12 * 1024 * 1024;
    readonly Func<MonitorRect,IPictureSource>? capture;
    public event Action<PictureFrame>? Frame;
    Picture? picture;
    readonly bool macPicture, samePicture;
    bool CanMacPicture => canPicture && macPicture && remoteScreen?.MacPicture==true;
    bool SendingPicture => picture?.Sending==true;
    bool PeerIsMac => samePlatform ? role=="S1" : role=="R1";
    bool CanWatch => PeerIsMac ? CanMacPicture : canPicture;
    static bool FitsPicture(MonitorRect m,bool fromMac) =>
        m.W is >0 and <=4096 && m.H is >0 and <=4096 && (fromMac || m.H%4==0);
    bool rejectedMac;
    string macDemand="";
    public event Action<MacFrameRequest>? MacFrameRequested;

    // One capture credit outstanding at a time. Never queue desktop frames on the helper pipe.
    void RequestMacFrame()
    {
        if(!SendingPicture || picture is not {Live:true,FromMac:true} p) return;
        macDemand=Guid.NewGuid().ToString("N");
        pictureSince=Now;
        MacFrameRequested?.Invoke(new(macDemand,p.Token));
    }
    void ReceiveMacFrame(Command cmd)
    {
        if(macDemand=="" || cmd.Value!=macDemand || !SendingPicture ||
            picture is not {Live:true,FromMac:true} p || cmd.Id!=p.Token) return;
        macDemand="";
        if(cmd.Data is not {Length:>0 and <=FrameLimit} || !monitors.Contains(p.Screen) ||
           !ScreenAllowed(p.Screen) || !CanMacPicture)
        {
            EndPicture();
            status="Mac 采集已停止，请检查屏幕录制权限与所选屏幕";
            Publish();
            return;
        }
        readyFrame=cmd.Data;
        if(inputReady.CurrentCount==0) inputReady.Release();
    }
    bool canPicture, awaitingDisplay, pictureControl;
    string rejected = "", closingCamera="";
    long pictureSince;
    CancellationTokenSource? recording;
    byte[]? readyFrame;
    SemaphoreSlim? frameDemand;
    byte[]? assembling;
    bool fastPictureRound;
    bool pictureDataThisRound;
    int pictureOffset; // Sender and receiver each track their own approved stream.

    int PictureOffer => inputVersion < 10 || !(role=="S1" || capture!=null && role=="R1")
        ? 0 : picture==null && rejected=="" ? 1 : 2;

    void EndPicture()
    {
        if(picture!=null){
            if(recording!=null) closingCamera=picture.Token;
            else stoppedPicture=picture.Token;
            dirty=true;
        }
        if (picture!=null && SendingPicture) { rejected=picture.Token; rejectedMac=picture.FromMac; }
        macDemand="";
        ReleasePictureInput();
        recording?.Cancel();
        recording=null;
        bool leased=picture!=null && display is {Mode:"wide",Phase:"active" or "ready"};
        picture=null;
        if(leased) FinishDisplay();
        fastPictureRound=false;
        awaitingDisplay=false;
        assembling=null;
        pictureOffset=0;
        readyFrame=null;
    }

    bool ScreenAllowed(MonitorRect screen) => Current.Grants?.Contains("发送屏幕画面")==true &&
        (Current.AllScreens || Current.TrustedScreens?.Contains(screen.Key)==true ||
         // Only the verified right-hand extension during this hardware session.
         display is {Mode:"wide",Phase:"ready" or "active"} && Current.TrustedModes?.Contains(ModeScope(display))==true &&
         Current.Grants.Contains("接收显示交接") && monitors.Length==2 &&
         Extension(display.Plan,monitors)==screen);

    void PictureCommand(Command cmd)
    {
        if (recovery!="" || !canPicture || online=="") return;
        bool fromMac=PeerIsMac;
        if (cmd.Action=="watch" && CanWatch && cmd.Id==online && picture==null && phase=="" &&
            desk!=null && otherScreens.SingleOrDefault(m=>m.Key==cmd.Value) is {} screen && FitsPicture(screen,fromMac))
        {
            Grant(Current,["接收屏幕画面"]);
            picture=new(Guid.NewGuid().ToString("N"),screen,false,fromMac);
            pictureSince=Now;
            status=fromMac ? "正在连接 Mac 画面":"正在连接 Windows 画面";
        }
        else if (picture!=null && cmd.Value==picture.Token && cmd.Id==online)
        {
            if (cmd.Action=="showScreen" && SendingPicture && !picture.Live)
            {
                if(!ScreenAllowed(picture.Screen))
                    Remember(Current with {TrustedScreens=(Current.TrustedScreens ?? []).Union([picture.Screen.Key]).ToArray()},"发送屏幕画面");
                picture=picture with { Live=true };
                status="正在共享所选屏幕";
                if(picture.FromMac){
                    Publish();
                    RequestMacFrame();
                    return;
                }
                recording=new();
                var source=picture;
                var cancel=recording;
                var demand=frameDemand=new SemaphoreSlim(0,1);
                _=Task.Run(()=>Produce(source,cancel,demand));
            }
            else if (cmd.Action=="closePicture")
            {
                EndPicture();
                status="画中画已停止";
            }
        }
    }

    // One producer per approval. Keep only one frame in flight, including the UI pipe.
    async Task Produce(Picture source, CancellationTokenSource cancel, SemaphoreSlim demand)
    {
        try
        {
            var ct=cancel.Token;
            ct.ThrowIfCancellationRequested();
            using var camera=capture!(source.Screen);
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                long started=Now;
                var bytes=camera.Next();
                if (bytes.Length is 0 or >FrameLimit) throw new InvalidDataException();
                if (bytes is not [0])
                {
                    lock(gate)
                    {
                        if (recording!=cancel) return;
                        readyFrame=bytes;
                        if (inputReady.CurrentCount==0) inputReady.Release();
                    }
                    await demand.WaitAsync(ct);
                }
                // Charge encoding and transmission to the frame interval. An idle
                // desktop still backs off, including on the GDI fallback.
                int delay=CaptureDelay(Now-started,bytes is [0]);
                if (delay>0) await Task.Delay(delay,ct);
            }
        }
        catch (Exception)
        {
            lock(gate) if (recording==cancel)
            {
                EndPicture();
                status="无法采集所选屏幕，请核对显示器和分辨率";
                Publish();
            }
        }
        finally {
            cancel.Dispose();
            lock(gate) if(closingCamera==source.Token){
                closingCamera="";
                stoppedPicture=source.Token;
                dirty=true;
                CheckSwitch();
                Publish();
            }
        }
    }

    internal static int CaptureDelay(long elapsed,bool idle) =>
        idle ? 33 : (int)Math.Max(0,34-elapsed);

    // The receiver can start the next round immediately. Only the producer
    // waits for new work, with a bounded delay for remote input.
    int PictureWait() => SendingPicture ? (readyFrame==null ? 8 : 0) : (awaitingDisplay ? 8 : 0);

    // Legacy peers read a contiguous frame. Only two capable peers may insert
    // continuation bytes, so revocation can stop at a block boundary mid-frame.
    record PictureHeader(string Token,string Key,bool Live,bool Ready,int Size,bool CanAbort=false,
        bool Slices=false,int Offset=0,int Blocks=0,bool FromMac=false,bool Sending=false,int KiB=0);
    // Zero means a build 9 peer. Negative one yields this round to the
    // clipboard only when both sides understand the new field.
    internal static int PictureBudget(int total,int offset,bool slices,int local=0,int remote=0)
    {
        if (offset<0 || offset>=total || !slices && offset!=0) throw new InvalidDataException();
        if (!slices) return total;
        if (local is < -1 or > 2 || remote is < -1 or > 2) throw new InvalidDataException();
        int blocks=local==0 || remote==0 ? 1 : Math.Max(0,Math.Min(local,remote));
        return Math.Min(blocks*PayloadBlock,total-offset);
    }

    async Task PictureRound(TcpClient client, Wire wire, bool clipboardBusy,TransferBudget budget,CancellationToken ct)
    {
        PictureHeader local;
        byte[]? bytes;
        lock(gate)
        {
            if (active!=client) return;
            bytes=readyFrame;
            bool busy=owner!="" || session!="" || reverseToken!="" || outgoing.Count!=0 ||
                strokes.Count!=0 || job!=null || queued!=null;
            int blocks=clipboardBusy ? -1 : fastPictureRound && !busy ? 2 : 1;
            local=new(picture?.Token ?? rejected,picture?.Screen.Key ?? "",picture?.Live==true,
                !awaitingDisplay,bytes?.Length ?? 0,CanAbort:true,Slices:true,Offset:bytes==null ? 0 : pictureOffset,Blocks:blocks,
                FromMac:picture?.FromMac ?? (rejected!="" && rejectedMac),
                Sending:SendingPicture || picture==null && rejected!="",KiB:budget.Limit);
        }
        var other=JsonSerializer.Deserialize<PictureHeader>(await wire.Exchange(JsonSerializer.Serialize(local),ct))
            ?? throw new InvalidDataException();
        bool fromMac=local.FromMac || other.FromMac;
        // Same-system requests identify the viewer explicitly. A rejection is a sender reply.
        // Mixed pairs retain the original direction convention for Build 29 and earlier.
        bool sender=samePlatform ? (local.Token!="" ? local.Sending : !other.Sending)
                                 : fromMac ? role=="S1" : role=="R1";
        if(local.Token!="" && other.Token!="" &&
           (local.FromMac!=other.FromMac || samePlatform && local.Sending==other.Sending)){
            // Concurrent opposite requests are cancelled symmetrically. Neither side becomes a sender.
            lock(gate) if(active==client) {
                if(picture?.Token==local.Token) { EndPicture(); status="双向请求冲突，请选择一个方向重试"; Publish(); }
                rejected="";
            }
            return;
        }
        if (other.Size is <0 or >FrameLimit || other.Token!="" && !Guid.TryParseExact(other.Token,"N",out _) ||
            sender && other.Size!=0) throw new InvalidDataException();

        bool receive=false;
        lock(gate)
        {
            if (active!=client) return;
            if (sender)
            {
                if(other.Token!="" && (fromMac!=(role=="S1") || fromMac && !CanMacPicture)){
                    rejected=other.Token; rejectedMac=fromMac;
                    return;
                }
                if (picture!=null && !SendingPicture) return;
                if (picture!=null && (picture.Token!=other.Token || picture.Screen.Key!=other.Key))
                {
                    EndPicture();
                    status="另一台电脑已关闭画中画";
                    Publish();
                }
                if (other.Token=="") rejected="";
                else if (picture==null && other.Token!=rejected)
                {
                    rejected="";
                    if (!(viewOnly && remoteScreen?.Scoped!=true) &&
                        desk!=null && monitors.SingleOrDefault(m=>m.Key==other.Key) is {} screen && !other.Live &&
                        FitsPicture(screen,fromMac) && (!fromMac && !samePlatform || display==null &&
                         phase=="" && recovery=="" && pendingSwitch==null && suspended.Count==0))
                    {
                        picture=new(other.Token,screen,false,fromMac,Sending:true);
                        pictureSince=Now;
                        status="收到画中画请求";
                        if(ScreenAllowed(screen)) PictureCommand(new("showScreen",other.Token,online));
                        Publish();
                    }
                    else { rejected=other.Token; rejectedMac=fromMac; }
                }
            }
            else if (picture!=null && !SendingPicture && picture.Token==other.Token)
            {
                if (other.Key!=picture.Screen.Key || picture.Live && !other.Live)
                {
                    EndPicture();
                    status="另一台电脑已拒绝或停止共享屏幕";
                    Publish();
                }
                else if (other.Live)
                {
                    if (!picture.Live) { picture=picture with { Live=true }; status="画中画已连接"; Publish(); }
                    receive=local.Ready && local.Token==other.Token && other.Size>0;
                }
            }
        }
        // Confirm after exchanging lengths so closing either window during the
        // header round cancels the frame without tearing down the TLS session.
        if (local.Token!=other.Token || (sender ? !other.Ready || bytes==null : !local.Ready || other.Size==0)) return;
        bool proceed;
        lock(gate) proceed=active==client && picture?.Token==local.Token && (sender || receive);
        if (await wire.Exchange(proceed ? "frame" : "skip",ct)!="frame" || !proceed) return;
        // Size always describes the entire encoded frame, including for older peers.
        var header=sender ? local : other;
        int count=PictureBudget(header.Size,header.Offset,local.Slices && other.Slices,local.Blocks,other.Blocks);
        if(local.Slices && other.Slices)count=TransferBudget.Count(count,local.KiB,other.KiB);
        if (count==0) return;
        budget.Charge(count);
        pictureDataThisRound=true;
        if (sender && bytes!=null)
        {
            bool Authorized() { lock(gate) return active==client && picture?.Token==local.Token; }
            await WriteBlocks(wire.Payload,bytes.AsMemory(local.Offset,count),local.CanAbort && other.CanAbort,Authorized,ct);
            lock(gate) if (readyFrame==bytes)
            {
                pictureOffset+=count;
                if (pictureOffset<bytes.Length) return;
                pictureOffset=0;
                readyFrame=null;
                if(fromMac) RequestMacFrame(); else frameDemand!.Release();
            }
        }
        else if (!sender)
        {
            byte[] incoming;
            lock(gate)
            {
                // Even a locally closed session must drain the agreed payload.
                if (active==client && picture?.Token==other.Token)
                {
                    if (other.Offset!=pictureOffset || assembling!=null && assembling.Length!=other.Size)
                        throw new InvalidDataException();
                    incoming=assembling ??= new byte[other.Size];
                }
                else incoming=new byte[other.Size];
            }
            if (!await ReadBlocks(wire.Payload,incoming.AsMemory(other.Offset,count),local.CanAbort && other.CanAbort,ct)) return;
            lock(gate) if (receive && active==client && picture?.Token==other.Token)
            {
                pictureOffset+=count;
                if (pictureOffset<incoming.Length) return;
                pictureOffset=0;
                assembling=null;
                awaitingDisplay=true;
                pictureSince=Now;
                Frame?.Invoke(new(other.Token,incoming));
            }
        }
    }
}
