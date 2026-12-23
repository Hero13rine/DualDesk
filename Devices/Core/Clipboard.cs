using System.Net.Sockets;
using System.Text.Json;
using System.Text;

namespace Devices;

public sealed record Transfer(string Direction, string Session, byte[] Data);

public sealed partial class Link
{
    static readonly string[] Directions = ["发送文本","接收文本","发送图片","接收图片"];
    static string Other(string d) => (d.StartsWith("发送", StringComparison.Ordinal) ? "接收" : "发送") + d[2..];
    readonly Dictionary<string,string> wanted = new();
    readonly Dictionary<string,string> sharing = new();
    bool clipboard;
    bool samePlatform;
    // The native adapter stays fixed. Only ordering of shared state needs a tie-break.
    bool LayoutLeader => samePlatform ? string.CompareOrdinal(id,online)<0 : role=="S1";
    long clock;
    sealed class ClipboardItem(Transfer transfer,long revision)
    {
        public readonly Transfer Value=transfer;
        public readonly long Revision=revision;
        public int Offset;
        public Memory<byte> Block => Value.Data.AsMemory(Offset,Math.Min(32768,Value.Data.Length-Offset));
    }
    ClipboardItem? queued,partialClip;
    int bulkRound;
    bool? clipboardSlices;
    public event Action<Transfer>? Receiving;
    public event Action<Transfer>? Received;

    void ResetSharing()
    {
        EndPicture(); rejected=""; canPicture=false;
        review=null; sceneNotice="";
        if (job!=null)
        {
            interruptedFilePeer=online;
            FinishFile("文件传输中断，请核对接收目录后重新发送");
        }
        else if (interruptedFilePeer=="") fileMessage="";
        lastFile=lastResult=""; canFiles=false;
        ResetFolderSettings();
        ResetFileClipboard();
        ResetShared(); canShare=remoteOffering=false; retrySharedAt=0;
        EndInput();
        ClearDesk();
        StopReverse(); reverseAvailable=canCrossMac=restoreReverse=false; lastReady=""; declined="";
        request = requestedEdge = answer = "";
        inputRequests = inputAvailable = extendedInput = windowsKey = false;
        wanted.Clear();
        sharing.Clear();
        queued=partialClip=null;
        bulkRound=0;
        clipboardSlices=null;
        clock = 0;
        clipboard = samePlatform = false;
    }

    void Pause(string direction)
    {
        wanted.Remove(direction);
        sharing.Remove(direction);
        if (queued?.Value.Direction == direction) queued = null;
        if (partialClip?.Value.Direction == direction) partialClip=null;
    }

    static int Limit(string direction) => direction is SendFile or SendGroup or ReceiveFile or ReceiveGroupRef ? 2048 : direction.EndsWith("图片", StringComparison.Ordinal) ? 4194304 : 262144;

    void Copy(Command cmd)
    {
        if (!cmd.Value.StartsWith("发送", StringComparison.Ordinal) ||
            ClipSession(cmd.Value) is not {Length:>0} key || key!=cmd.Id) return;
        ClearReferences();
        queued=partialClip=null;
        clock++;
        if(cmd.Value==SendGroup){
            CopyGroupReference(cmd.Data,key);
            return;
        }
        if(cmd.Value==SendFile){
            CopyReference(cmd.Data,key);
            return;
        }
        if (cmd.Data is { Length: > 0 } bytes && bytes.Length <= Limit(cmd.Value))
        {
            queued = new(new(cmd.Value, key, bytes),clock);
            if (status.StartsWith("已跳过") || status.Contains("未同步，请在两端"))
                status = "剪贴板共享中";
        }
        else status = "已跳过不支持的格式或超限内容";
    }

    internal record Offer(Dictionary<string,string> Wants, long Clock, string Direction, string Key, int Length, string? R, string? N, string? E, int W, int H, int V = 0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? Answer = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool B=false,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        int P=0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        int F=0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool Q=false,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        int C=0);

    // Keep four simultaneous clipboard grants plus the input reply inside the 512-byte header.
    internal static readonly JsonSerializerOptions OfferJson = new() {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(
            System.Text.Unicode.UnicodeRanges.BasicLatin, System.Text.Unicode.UnicodeRanges.CjkUnifiedIdeographs)
    };

    // One codec per TLS connection. Retain only the last payload-free
    // offer in each direction, never a permission decision or input.
    internal sealed class PollCodec
    {
        Offer? local,remote;
        string sent="",received="";

        public Dictionary<string,string> Snapshot(Dictionary<string,string> current)
        {
            // The snapshot is read-only after capture. Compare identifiers
            // as well as directions: revoke + re-enable rotates the session.
            if(local?.Wants is not {} previous || previous.Count!=current.Count)return new(current);
            foreach(var (key,value) in current)
                if(previous.GetValueOrDefault(key)!=value)return new(current);
            return previous;
        }

        public string Encode(Offer value)
        {
            if(value==local)return sent;
            sent="poll/"+JsonSerializer.Serialize(value,OfferJson);
            local=value;
            return sent;
        }

        public Offer? Decode(string message,bool negotiated)
        {
            if(negotiated && remote!=null && message==received)return remote;
            remote=ReadPoll(message,negotiated);
            received=remote==null ? "" : message;
            return remote;
        }
    }

    Offer LocalOffer(Transfer? sent,PollCodec? polls=null)
    {
        var size = intent != "" ? sink?.Desktop?.Invoke() ?? default : default;
        return new(polls?.Snapshot(wanted) ?? new(wanted), clock, sent?.Direction ?? "", sent?.Session ?? "", sent?.Data.Length ?? 0, role, intent, edge, size.Width, size.Height, role=="" ? 5 : inputVersion, answer == "" || Offering ? null : answer, Offering, PictureOffer, FileOffer, samePlatform && samePicture && (role=="R1" || macPicture),1);
    }

    static Offer ReadOffer(string header)
    {
        var remote=JsonSerializer.Deserialize<Offer>(header) ?? throw new InvalidDataException();
        if (remote.Wants == null || remote.Wants.Any(p => !Directions.Contains(p.Key) ||
            !Guid.TryParseExact(p.Value, "N", out _)) || remote.Clock is < 0 or > long.MaxValue/2 ||
            remote.Length < 0 || remote.Length > 0 && (remote.Direction is not ("发送文本" or "发送图片" or SendFile or SendGroup)
                || remote.Length > Limit(remote.Direction))) throw new InvalidDataException();

        return remote;
    }

    // The embedded offer has the original byte limit even though desk
    // updates allow a larger envelope. No clipboard payload is legal here.
    internal static Offer? ReadPoll(string message,bool negotiated)
    {
        if(!message.StartsWith("poll/",StringComparison.Ordinal))return null;
        if(!negotiated || Encoding.UTF8.GetByteCount(message.AsSpan(5))>512)
            throw new InvalidDataException();
        var offer=ReadOffer(message[5..]);
        if(offer.Length!=0 || offer.Direction!="" || offer.Key!="")throw new InvalidDataException();
        return offer;
    }

    sealed record Poll(Offer Local,Offer Remote);

    async Task ShareRound(TcpClient client,Wire wire,TransferBudget budget,Poll? poll,CancellationToken ct)
    {
        ClipboardItem? sending=null;
        Offer local,remote;
        if(poll!=null){
            local=poll.Local;
            remote=poll.Remote;
        }else{
            lock(gate){
                if(active!=client)return;
                PrepareDesk();
                sending=queued;
                local=LocalOffer(sending?.Value);
            }
            remote=ReadOffer(await wire.Exchange(JsonSerializer.Serialize(local,OfferJson),ct));
        }
        Transfer? sent=sending?.Value;

        // Negotiate the common input dialect independently of the TLS pairing protocol.
        if(remote.V>local.V) remote=remote with { V=local.V };
        bool mixed=remote.V>=9 && (local.R,remote.R) is ("S1","R1") or ("R1","S1");
        bool same=remote.V>=11 && local.R is "S1" or "R1" && local.R==remote.R;
        bool compatible=mixed || same;
        // V11 alone includes peers that skip picture rounds for like adapters.
        bool supportsPicture=(mixed || same && local.Q && remote.Q) && local.P>0 && remote.P is 1 or 2;
        bool slices=local.C==1 && remote.C==1;
        bool bulk=sent!=null || remote.Length>0;
        bool deferPicture;
        lock (gate)
        {
            if (active!=client) return;
            if (modern && samePlatform!=same) throw new InvalidDataException();
            if(clipboardSlices is {} previousSlices && previousSlices!=slices)throw new InvalidDataException();
            clipboardSlices=slices;
            // Give one in four bulk rounds back to the picture. Every round still processes input.
            bulkRound=bulk && slices ? (bulkRound+1)%4 : 0;
            deferPicture=bulk && (!slices || bulkRound!=0);
            samePlatform=same;
            if (modern && remote.V<5) throw new InvalidDataException();
            if (!modern && remote.V>=5)
            {
                modern=dirty=restore=true;
                Publish();
            }
            bool files=compatible && local.F>0 && remote.F is 1 or 2;
            if(files!=canFiles)
            {
                canFiles=files;
                ResetFolderSettings();
                RefreshFileClipboard();
                if(!files) FinishFile("另一台电脑不支持文件传输");
                Publish();
            }
            if (supportsPicture!=canPicture)
            {
                canPicture=supportsPicture;
                if (!canPicture) { EndPicture(); rejected=""; }
                Publish();
            }
            if(canShare && !compatible) throw new InvalidDataException();
            if(compatible && (!canShare || remoteOffering!=remote.B))
            {
                // V9 skips both legacy rounds even when just one peer offers sharing.
                canFit=remote.V>=10;
                canShare=true;
                extendedInput=windowsKey=true;
                inputAvailable=inputRequests=!same;
                if(!same && !reverseAvailable) restoreReverse=true;
                reverseAvailable=canCrossMac=!same;
                remoteOffering=remote.B;
                Publish();
            }
            if(!local.B && !remote.B && sharedToken!="") { ResetShared(); Publish(); }
        }
        if(compatible && (local.B || remote.B))
            await SharedRound(client,wire,local,remote,budget,ct);
        else if(!same)
        {
            await InputRound(client,wire,local,remote,ct);
            if (remote.V>=6 && (local.R,remote.R) is ("S1","R1") or ("R1","S1"))
            {
                // A negotiated forward session already exchanged its input frame.
                if (string.IsNullOrEmpty(local.N) || string.IsNullOrEmpty(remote.N))
                    await ReverseRound(client,wire,remote.V,ct);
            }
            else if (reverseAvailable) throw new InvalidDataException();
        }
        bool pictureRound=supportsPicture && (local.P==2 || remote.P==2);
        bool fileRound=compatible && local.F>0 && remote.F is 1 or 2 && (local.F==2 || remote.F==2);
        lock(gate){
            if(active!=client)return;
            bool starting=fileRound && job is { View.Offset:0 } &&
                (job.View.Phase=="send" || Now-job.Contact<250 &&
                    job.View.Phase is "offer" or "pull" or "wait" or "receive");
            budget.Begin(sharedToken!="" || session!="" || reverseToken!="",pictureRound && fileRound,starting);
        }
        if(pictureRound && budget.Selected!=TransferBudget.Slot.File)await PictureRound(client,wire,deferPicture,budget,ct);
        if(fileRound && budget.Selected!=TransferBudget.Slot.Picture)await FileRound(client,wire,budget,ct);
        string receive = remote.Length > 0 ? Other(remote.Direction) : "";
        bool accept;
        ClipboardItem? incomingItem;
        lock (gate)
        {
            if (active != client) return;
            bool changed = false;
            foreach (var direction in local.Wants.Keys)
            {
                if (wanted.GetValueOrDefault(direction) != local.Wants[direction]) continue;
                string? key = null;
                if (remote.Wants.TryGetValue(Other(direction), out var other))
                    key = direction.StartsWith("发送", StringComparison.Ordinal)
                        ? local.Wants[direction] + other : other + local.Wants[direction];
                if (sharing.TryGetValue(direction, out var previous))
                {
                    if (key == previous) continue;
                    Pause(direction);
                    if (modern && Current.Sync?.Contains(direction)==true)
                        wanted[direction]=Guid.NewGuid().ToString("N");
                    status = "另一台电脑已停止" + direction;
                    changed = true;
                }
                else if (key != null)
                {
                    sharing[direction] = key;
                    status = "剪贴板已启用，仅同步新复制的内容";
                    changed = true;
                }
            }
            if (changed) Publish();
            // Only a continuation of this exact revision can reuse the native
            // clipboard baseline. A fresh local copy supersedes an incomplete one.
            bool continuation=slices && partialClip is {} prior && prior.Revision==remote.Clock &&
                prior.Value.Direction==receive && prior.Value.Session==remote.Key && prior.Value.Data.Length==remote.Length;
            accept = receive != "" && ClipSession(receive) is {Length:>0} token && token == remote.Key &&
                (remote.Clock > clock || remote.Clock == clock && (continuation ||
                    sent!=null && string.CompareOrdinal(id,online)<0));
            if((accept && !continuation || remote.Clock>clock) && ClearReferences())Publish();
            clock=Math.Max(clock,remote.Clock);
            if(!continuation || !accept)partialClip=null;
            if(!slices && ReferenceEquals(queued,sending))queued=null;
            if(accept && !continuation){
                if(slices)partialClip=new(new(receive,remote.Key,new byte[remote.Length]),remote.Clock);
                Receiving?.Invoke(new(receive,remote.Key,[]));
            }
            incomingItem=partialClip;
        }
        if (!bulk) return;
        if(slices){
            await ClipboardSlice(client,wire,sending,incomingItem,ct);
            return;
        }
        // Prior clients expect one contiguous exchange following ok/skip.
        bool send = await wire.Exchange(accept ? "ok" : "skip", ct) == "ok" && sent != null;
        byte[] incoming = accept ? new byte[remote.Length] : [];
        // Limit a single write so local stop can interrupt a large transfer.
        int outbound = send ? sent!.Data.Length : 0;
        const int chunk = 32768;
        for (int i = 0; i < Math.Max(outbound, incoming.Length); i += chunk)
        {
            lock (gate)
            {
                if (active != client || send && sharing.GetValueOrDefault(sent!.Direction) != sent.Session ||
                    accept && sharing.GetValueOrDefault(receive) != remote.Key) throw new OperationCanceledException();
            }
            await wire.Duplex(i < outbound ? sent!.Data.AsMemory(i,Math.Min(chunk,outbound-i)) : default,
                i < incoming.Length ? incoming.AsMemory(i,Math.Min(chunk,incoming.Length-i)) : default, ct);
        }
        lock (gate)
        {
            if (accept && active == client && clock == remote.Clock && sharing.GetValueOrDefault(receive) == remote.Key)
                Received?.Invoke(new(receive,remote.Key,incoming));
        }
    }

    async Task ClipboardSlice(TcpClient client,Wire wire,ClipboardItem? sending,ClipboardItem? receiving,CancellationToken ct)
    {
        // Request the next sequential offset, never an arbitrary file or range.
        // Both peers use the same clock and identity tie-break, so at most one
        // sends content. The continuation byte can abort without losing framing.
        string reply=await wire.Exchange(receiving==null ? "skip" : FormattableString.Invariant($"read/{receiving.Offset}"),ct);
        if(reply!="skip" && (receiving!=null || sending==null ||
            reply!=FormattableString.Invariant($"read/{sending.Offset}")))throw new InvalidDataException();

        if(sending!=null){
            bool Current(){
                lock(gate) return active==client && queued==sending && clock==sending.Revision &&
                    ClipSession(sending.Value.Direction)==sending.Value.Session;
            }
            var block=sending.Block;
            if(reply!="skip")await WriteBlocks(wire.Payload,block,true,Current,ct);
            lock(gate){
                if(active==client && queued==sending){
                    if(reply=="skip" && sending.Value.Direction is SendFile or SendGroup && ClearReferences())Publish();
                    sending.Offset+=block.Length;
                    if(reply=="skip" || !Current() || sending.Offset==sending.Value.Data.Length)queued=null;
                }
            }
        }
        if(receiving!=null){
            var block=receiving.Block;
            bool complete=await ReadBlocks(wire.Payload,block,true,ct);
            lock(gate){
                if(active!=client || partialClip!=receiving)return;
                var value=receiving.Value;
                if(!complete || clock!=receiving.Revision || ClipSession(value.Direction)!=value.Session){
                    partialClip=null;
                    return;
                }
                receiving.Offset+=block.Length;
                if(receiving.Offset==value.Data.Length){
                    partialClip=null;
                    if(value.Direction is ReceiveFile or ReceiveGroupRef)ReadReference(value);
                    Received?.Invoke(value);
                }
            }
        }
    }
}
