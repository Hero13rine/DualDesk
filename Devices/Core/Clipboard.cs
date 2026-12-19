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
    long clock;
    Transfer? queued;
    public event Action<Transfer>? Receiving;
    public event Action<Transfer>? Received;

    void ResetSharing()
    {
        EndInput();
        request = requestedEdge = answer = "";
        inputRequests = inputAvailable = extendedInput = windowsKey = false;
        wanted.Clear();
        sharing.Clear();
        queued = null;
        clock = 0;
        clipboard = false;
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
        string? Answer = null);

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
            sent = queued;
            queued = null;
            var size = intent != "" ? sink?.Desktop?.Invoke() ?? default : default;
            local = new(new(wanted), clock, sent?.Direction ?? "", sent?.Session ?? "", sent?.Data.Length ?? 0, role, intent, edge, size.Width, size.Height, 4, answer == "" ? null : answer);
        }
        var header = await wire.Exchange(JsonSerializer.Serialize(local,OfferJson), ct);
        var remote = JsonSerializer.Deserialize<Offer>(header) ?? throw new InvalidDataException();
        if (remote.Wants == null || remote.Wants.Any(p => !Directions.Contains(p.Key) ||
            !Guid.TryParseExact(p.Value, "N", out _)) || remote.Clock is < 0 or > long.MaxValue/2 ||
            remote.Length < 0 || remote.Length > 0 && (remote.Direction is not ("发送文本" or "发送图片")
                || remote.Length > Limit(remote.Direction))) throw new InvalidDataException();

        await InputRound(client,wire,local,remote,ct);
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
                    status = "对端已停止" + direction;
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
