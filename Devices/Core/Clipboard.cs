using System.Net.Sockets;
using System.Text.Json;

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
    Transfer? queued;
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
        ResetShared(); canShare=remoteOffering=false; retrySharedAt=0;
        EndInput();
        ClearDesk();
        StopReverse(); reverseAvailable=canCrossMac=restoreReverse=false; lastReady=""; declined="";
        request = requestedEdge = answer = "";
        inputRequests = inputAvailable = extendedInput = windowsKey = false;
        wanted.Clear();
        sharing.Clear();
        queued = null;
        clock = 0;
        clipboard = samePlatform = false;
    }

    void Pause(string direction)
    {
        wanted.Remove(direction);
        sharing.Remove(direction);
        if (queued?.Direction == direction) queued = null;
    }

    static int Limit(string direction) => direction.EndsWith("图片", StringComparison.Ordinal) ? 4194304 : 262144;

    void Copy(Command cmd)
    {
        if (!cmd.Value.StartsWith("发送", StringComparison.Ordinal) ||
            !sharing.TryGetValue(cmd.Value, out var key) || key != cmd.Id) return;
        queued = null;
        clock++;
        if (cmd.Data is { Length: > 0 } bytes && bytes.Length <= Limit(cmd.Value))
        {
            queued = new(cmd.Value, key, bytes);
            if (status.StartsWith("已跳过") || status.Contains("未同步，请在两端"))
                status = "剪贴板共享中";
        }
        else status = "已跳过不支持的格式或超限内容";
    }

    record Offer(Dictionary<string,string> Wants, long Clock, string Direction, string Key, int Length, string? R, string? N, string? E, int W, int H, int V = 0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? Answer = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool B=false,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        int P=0,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        int F=0);

    // Keep four simultaneous clipboard grants plus the input reply inside the 512-byte header.
    static readonly JsonSerializerOptions OfferJson = new() {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.Create(
            System.Text.Unicode.UnicodeRanges.BasicLatin, System.Text.Unicode.UnicodeRanges.CjkUnifiedIdeographs)
    };

    async Task ShareRound(TcpClient client, Wire wire, CancellationToken ct)
    {
        Transfer? sent;
        Offer local;
        lock (gate)
        {
            if (active != client) return;
            PrepareDesk();
            sent = queued;
            queued = null;
            var size = intent != "" ? sink?.Desktop?.Invoke() ?? default : default;
            local = new(new(wanted), clock, sent?.Direction ?? "", sent?.Session ?? "", sent?.Data.Length ?? 0, role, intent, edge, size.Width, size.Height, role=="" ? 5 : inputVersion, answer == "" || Offering ? null : answer, Offering, PictureOffer, FileOffer);
        }
        var header = await wire.Exchange(JsonSerializer.Serialize(local,OfferJson), ct);
        var remote = JsonSerializer.Deserialize<Offer>(header) ?? throw new InvalidDataException();
        if (remote.Wants == null || remote.Wants.Any(p => !Directions.Contains(p.Key) ||
            !Guid.TryParseExact(p.Value, "N", out _)) || remote.Clock is < 0 or > long.MaxValue/2 ||
            remote.Length < 0 || remote.Length > 0 && (remote.Direction is not ("发送文本" or "发送图片")
                || remote.Length > Limit(remote.Direction))) throw new InvalidDataException();

        // Negotiate the common input dialect independently of the TLS pairing protocol.
        if(remote.V>local.V) remote=remote with { V=local.V };
        bool mixed=remote.V>=9 && (local.R,remote.R) is ("S1","R1") or ("R1","S1");
        bool same=remote.V>=11 && local.R is "S1" or "R1" && local.R==remote.R;
        bool compatible=mixed || same;
        lock (gate)
        {
            if (active!=client) return;
            if (modern && samePlatform!=same) throw new InvalidDataException();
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
                if(!files) FinishFile("另一台电脑不支持文件传输");
                Publish();
            }
            bool supportsPicture=mixed && local.P>0 && remote.P is 1 or 2;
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
            await SharedRound(client,wire,local,remote,ct);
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
        if (mixed && local.P>0 && remote.P is 1 or 2 && (local.P==2 || remote.P==2))
            await PictureRound(client,wire,sent!=null || remote.Length>0,ct);
        if (compatible && local.F>0 && remote.F is 1 or 2 && (local.F==2 || remote.F==2))
            await FileRound(client,wire,ct);
        string receive = remote.Length > 0 ? Other(remote.Direction) : "";
        bool accept;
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
            // Resolve simultaneous copies by logical sequence, then by authenticated identity.
            accept = receive != "" && sharing.TryGetValue(receive, out var token) && token == remote.Key &&
                (remote.Clock > clock || remote.Clock == clock && sent != null && string.CompareOrdinal(id, online) < 0);
            clock = Math.Max(clock,remote.Clock);
            if (accept) Receiving?.Invoke(new(receive,remote.Key,[]));
        }
        if (sent == null && remote.Length == 0) return;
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
}
