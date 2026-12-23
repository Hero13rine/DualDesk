using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Devices;

public sealed partial class Link
{
    async Task Accept()
    {
        while (!lifetime.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(lifetime.Token);
                if (!slots.Wait(0)) { client.Dispose(); continue; }
                _ = Serve(client);
            }
            catch (OperationCanceledException) { return; }
            catch (SocketException) { await Task.Delay(500); }
        }
    }

    async Task Serve(TcpClient client)
    {
        try
        {
            lock (gate) if (adding == null && (paused || registry.Selected == "" || active != null)) return;
            await Session(client, null, null);
        }
        catch (Exception e) { Trace(e); }
        finally { client.Dispose(); slots.Release(); }
    }

    static void Trace(Exception e)
    {
#if DEBUG
        Console.Error.WriteLine(e.GetType().Name + " " + e.StackTrace?.Split('\n').LastOrDefault());
#endif
    }

    void Connect(string address, Peer? expected, string placement = "")
    {
        if (dial != null) return;
        status = "正在连接…";
        dial = CancellationTokenSource.CreateLinkedTokenSource(expected == null ? adding!.Token : lifetime.Token);
        _ = Dial(address, expected, dial, placement);
    }

    async Task Dial(string address, Peer? expected, CancellationTokenSource attempt, string placement)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(attempt.Token);
            timeout.CancelAfter(5000);
            await client.ConnectAsync(IPAddress.Parse(address), targetPort, timeout.Token);
            await Session(client, expected, attempt, placement);
        }
        catch (Exception e)
        {
            Trace(e);
            lock (gate) if (dial == attempt && active == null && ticket == "" && !attempt.IsCancellationRequested)
            {
                status = e is AuthenticationException ? "身份验证失败，请核对地址和设备" :
                    e is InvalidDataException ? "协议不兼容，请升级双方应用" :
                    "无法直连，请检查另一台电脑是否开启、网络隔离和防火墙";
                if (e is AuthenticationException) waitForHint=true;
                if (e is InvalidDataException) paused=true;
            }
        }
        finally
        {
            lock (gate) if (dial == attempt) { dial = null; nextTry = Now + 5000; Publish(); }
            attempt.Dispose();
        }
    }

    // The first frame of an idle round can arrive before our local input timer.
    // Start exactly one read. The exchange consumes it even if local input wins.
    internal sealed class RoundHeader
    {
        readonly byte[] bytes = new byte[2];
        Task? pending;

        public async Task Wait(Stream stream, SemaphoreSlim input, int milliseconds, CancellationToken ct)
        {
            if (input.Wait(0, ct)) return;
            pending = stream.ReadExactlyAsync(bytes, ct).AsTask();
            if (pending.IsCompleted) { await pending; return; }

            using var wake = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var local = input.WaitAsync(milliseconds, wake.Token);
            if (await Task.WhenAny(pending, local) == pending)
            {
                // Cancellation only requests removal. Join the waiter before
                // another round can signal it instead of the new input wait.
                wake.Cancel();
                try { await local; }
                catch (OperationCanceledException) when (local.IsCanceled) { }
                await pending;
            }
            else await local;
        }

        public async ValueTask<int> Read(Stream stream, CancellationToken ct)
        {
            if (pending is { } started)
            {
                pending = null;
                await started;
            }
            else await stream.ReadExactlyAsync(bytes, ct);
            return BinaryPrimitives.ReadUInt16BigEndian(bytes);
        }
    }

    // Bounded UTF-8 frames. TLS supplies ordering and integrity within a connection.
    sealed class Wire(SslStream stream)
    {
        readonly RoundHeader header = new();
        public Task WaitForInput(SemaphoreSlim input, int milliseconds, CancellationToken ct)
            => header.Wait(stream, input, milliseconds, ct);
        public Stream Payload => stream;
        public readonly PollCodec Polls=new();
        public bool SentPoll,PeerPoll;
        public bool CanPoll=>SentPoll && PeerPoll;
        // Exchange is sequential per connection. The optional pending read
        // owns only RoundHeader's two bytes, never this scratch space.
        readonly byte[] control=new byte[8192+2];
        public async Task<string> Exchange(string value, CancellationToken ct, int limit = 512)
        {
            int length=Encoding.UTF8.GetByteCount(value);
            if(length>control.Length-2)throw new InvalidDataException();
            int used=length+2;
            try{
                BinaryPrimitives.WriteUInt16BigEndian(control,(ushort)length);
                Encoding.UTF8.GetBytes(value,control.AsSpan(2));
                await stream.WriteAsync(control.AsMemory(0,used),ct);
                int n=await header.Read(stream,ct);
                if(n==0 || n>limit || n>control.Length-2)throw new InvalidDataException();
                used=Math.Max(used,n);
                await stream.ReadExactlyAsync(control.AsMemory(0,n),ct);
                return Encoding.UTF8.GetString(control,0,n);
            }finally{Array.Clear(control,0,used);}
        }
        public async Task Duplex(ReadOnlyMemory<byte> send, Memory<byte> receive, CancellationToken ct)
        {
            if(send.IsEmpty){
                if(!receive.IsEmpty)await stream.ReadExactlyAsync(receive,ct);
            }else if(receive.IsEmpty)await stream.WriteAsync(send,ct);
            else await Task.WhenAll(stream.WriteAsync(send,ct).AsTask(),stream.ReadExactlyAsync(receive,ct).AsTask());
        }
        public async Task Match(string value, CancellationToken ct)
        {
            if (await Exchange(value, ct) != value) throw new InvalidDataException();
        }
    }

    // Picture and clipboard slices use the same optional cancellation byte.
    // Once announced, a block must be fully drained even after local revocation.
    const int PayloadBlock=65536;
    static readonly byte[] more=[1], aborted=[0];

    internal static async Task WriteBlocks(Stream stream,ReadOnlyMemory<byte> frame,bool canAbort,
        Func<bool> authorized,CancellationToken ct)
    {
        while (!frame.IsEmpty)
        {
            if (!authorized())
            {
                if (!canAbort) throw new OperationCanceledException();
                await stream.WriteAsync(aborted,ct);
                return;
            }
            int n=Math.Min(PayloadBlock,frame.Length);
            if (canAbort) await stream.WriteAsync(more,ct);
            await stream.WriteAsync(frame[..n],ct);
            frame=frame[n..];
        }
    }

    internal static async Task<bool> ReadBlocks(Stream stream,Memory<byte> frame,bool canAbort,CancellationToken ct)
    {
        if (!canAbort) { await stream.ReadExactlyAsync(frame,ct); return true; }
        var flag=new byte[1];
        while (!frame.IsEmpty)
        {
            await stream.ReadExactlyAsync(flag,ct);
            if (flag[0]==0) return false;
            if (flag[0]!=1) throw new InvalidDataException();
            int n=Math.Min(PayloadBlock,frame.Length);
            await stream.ReadExactlyAsync(frame[..n],ct);
            frame=frame[n..];
        }
        return true;
    }
    async Task Session(TcpClient client, Peer? expected, CancellationTokenSource? attempt, string placement = "")
    {
        bool outgoing = attempt != null;
        string address = ((IPEndPoint)client.Client.RemoteEndPoint!).Address.ToString();
        client.NoDelay = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(attempt?.Token ?? lifetime.Token);
        timeout.CancelAfter(8000);
        var ct = timeout.Token;
        // Self-signed leaves: validate the exact authenticated certificate below,
        // before sending any trust record or negotiating capabilities.
        using var tls = new SslStream(client.GetStream(), false, (_, c, _, _) => c != null);
        const SslProtocols protocols = SslProtocols.Tls12 | SslProtocols.Tls13;
        if (outgoing)
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions {
                TargetHost = "DualDesk", ClientCertificates = new() { cert },
                EnabledSslProtocols = protocols, AllowTlsResume = false,
                LocalCertificateSelectionCallback = (_,_,_,_,_) => cert
            }, ct);
        else
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions {
                ServerCertificate = cert, ClientCertificateRequired = true,
                EnabledSslProtocols = protocols, AllowTlsResume = false
            }, ct);
        if (!tls.IsMutuallyAuthenticated || tls.RemoteCertificate == null) throw new AuthenticationException();
        string remote = tls.RemoteCertificate.GetCertHashString(HashAlgorithmName.SHA256);
        if (remote == id || (expected != null && expected.Id != remote)) throw new AuthenticationException();
        var wire = new Wire(tls);
        Peer? saved;
        CancellationTokenSource? window;
        lock (gate)
        {
            window = adding;
            saved = registry.Peers.FirstOrDefault(p => p.Id == remote);
            if (outgoing && dial != attempt) return;
            if (saved == null && (window == null || ticket != "")) return;
            if (outgoing && expected == null && saved != null)
            {
                status = "该设备已配对，请从可信设备列表连接";
                return;
            }
            if (saved != null && (paused || registry.Selected != remote || active != null)) return;
            if (!outgoing && saved != null && dial != null && string.CompareOrdinal(id,remote) < 0) return;
        }
        if (saved == null)
        {
            await wire.Match("pair", ct);
            await Pair(client, wire, window!, remote, address, outgoing, placement, ct);
        }
        else
        {
            await wire.Match("resume", ct);
            if (await wire.Exchange(saved.Epoch, ct) != saved.Epoch) throw new AuthenticationException();
            await Negotiate(wire, ct);
            lock (gate)
            {
                if (paused || active != null || registry.Selected != remote ||
                    !registry.Peers.Any(p => p.Id == remote && p.Epoch == saved.Epoch) ||
                    (outgoing && dial != attempt)) return;
                if (saved.Address != address) Replace(registry.Peers.Single(p => p.Id == remote) with { Address = address });
                Activate(client, remote);
            }
        }
        bool interrupted=false;
        try
        {
            // Older peers safely answer an unknown permission query with "unsupported".
            bool supported = false;
            using (var hello = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
            {
                hello.CancelAfter(8000);
                var offer = await wire.Exchange("check/clipboard/1",hello.Token);
                var answer = await wire.Exchange(offer == "check/clipboard/1" ? "clipboard/1" : "pong",hello.Token);
                supported = offer == "check/clipboard/1" && answer == "clipboard/1";
                lock (gate)
                {
                    if (client != active) return;
                    clipboard = supported;
                    if (!supported) status = "另一台电脑版本不支持剪贴板，请升级";
                    Publish();
                }
            }
            var budget=new TransferBudget();
            while (true)
            {
                int wait;
                bool interruptible, idleShared;
                lock (gate)
                {
                    bool sharingInput=sharedToken!="" || session!="" || reverseToken!="";
                    bool pace=sharedToken!="" ? owner=="" || owner==role : reverseToken!="" ? role=="R1" : role=="S1";
                    bool live=picture?.Live==true;
                    interruptible=live || sharingInput;
                    // The remote drag has no input owner. Let either end wake
                    // the round on motion or approval instead of sleeping at the receiver.
                    idleShared=sharedToken!="" && !live && (SharedIdle || DragActive);
                    // WaitForInput wakes on either peer's first event. Only
                    // slow the empty heartbeat, never active input or payloads.
                    bool quiet=idleShared && !DragActive && job==null && picture==null && display==null &&
                        pendingSwitch==null && phase=="" && !dirty && !restore && probe=="";
                    // Only a completed block earns an immediate next round.
                    // Keep picture pacing and never spin on a pending offer.
                    bool moreFile=budget.FileAdvanced && !live && job?.View.Phase is "send" or "receive";
                    wait=queued!=null || partialClip!=null || moreFile ? 0 : live ? PictureWait() : quiet ? 160 : sharingInput ? (pace ? 32 : 0) :
                        job?.View.Phase is "send" or "receive" ? 16 : supported ? 250 : 1800;
                }
                if (!interruptible) await Task.Delay(wait,lifetime.Token);
                else if (wait>0 && !idleShared) await inputReady.WaitAsync(wait,lifetime.Token);
                using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                heartbeat.CancelAfter(5000);
                if (idleShared && wait>0)
                    await wire.WaitForInput(inputReady,wait,heartbeat.Token);
                var roundStart=System.Diagnostics.Stopwatch.GetTimestamp();
                pictureDataThisRound=false;
                var poll=await CheckPermissions(client,wire,heartbeat.Token);
                if(supported)await ShareRound(client,wire,budget,poll,heartbeat.Token);
                var elapsed=System.Diagnostics.Stopwatch.GetElapsedTime(roundStart).TotalMilliseconds;
                budget.Finish(elapsed);
                lock (gate) if(active==client)fastPictureRound=pictureDataThisRound && elapsed<35;
            }
        }
        catch(Exception error)
        {
            interrupted=error is IOException or SocketException or OperationCanceledException;
            lock(gate) if(active==client) NoteStop(error switch {
                OperationCanceledException=>"连接响应超时",
                EndOfStreamException=>"另一台电脑关闭了连接",
                InvalidDataException=>"收到不兼容的通信数据",
                _=>"连接中断，正在重连"
            });
            throw;
        }
        finally
        {
            lock (gate) if (active == client)
            {
                if(interrupted)RememberInterruptedSend();
                else interruptedSend=null;
                ResetSharing();
                active = null;
                online = "";
                probe = "";
                revision++;
                status = "连接中断，正在等待重连";
                nextTry = Now + 1500;
                Publish();
            }
        }
    }

    // A one-shot permission check is informational only. It never starts a session.
    // Pair one query with one reply per round on this specific ordered TLS stream.
    async Task<Poll?> CheckPermissions(TcpClient client, Wire wire, CancellationToken ct)
    {
        string request;
        long version;
        bool updated;
        string packet="";
        bool canPoll=wire.CanPoll;
        Offer? offer=null;
        lock (gate)
        {
            if (active != client) return null;
            request = probe;
            version = revision;
            updated=modern;
            if (updated && dirty)
            {
                var update=new DeskUpdate(monitors,desk?.Key ?? "",desk?.Shift,identify,edit,!Mutual && Current.AutoInput && Current.Grants?.Contains(InputGrant)==true,desk?.FitSide ?? "",DisplayState(),DisplayPacket(),LocalScreen(),LocalFileClipboard(),true);
                packet=JsonSerializer.Serialize(update)+"\n";
                // Keep the existing 8192-byte bound even at the largest
                // supported layout. An omitted capability uses the old path.
                if(Encoding.UTF8.GetByteCount(packet)+Encoding.UTF8.GetByteCount(request)+6>8192)
                    packet=JsonSerializer.Serialize(update with {Poll=false})+"\n";
                else wire.SentPoll=true;
                dirty=false;
            }
            // Only coalesce a plain ping when neither an update nor local
            // clipboard bytes are pending. Confirm both capabilities first.
            else if(updated && canPoll && request=="" && !restore && queued==null && partialClip==null)
                offer=LocalOffer(null,wire.Polls);
        }
        string body=offer==null ? packet+(request==""?"ping":"check/"+request) :
            wire.Polls.Encode(offer);
        string remote=await wire.Exchange(body,ct,updated ? 8192:512);
        if(wire.Polls.Decode(remote,canPoll) is {} peer){
            if(offer!=null){
                lock(gate)if(active==client)IdleProgress();
                return new(offer,peer);
            }
            // Crossed a permission check, update or clipboard announcement.
            // Both ends now use the original reply and fresh share offers.
            remote="ping";
        }
        int split=remote.IndexOf('\n');
        if (updated && split>0)
        {
            lock(gate)
            {
                if (active!=client) return null;
                wire.PeerPoll|=ReadDesk(remote[..split]);
            }
            remote=remote[(split+1)..];
        }
        string reply = "pong";
        if (remote != "ping")
        {
            if (!remote.StartsWith("check/", StringComparison.Ordinal)) throw new InvalidDataException();
            var intent = remote[6..];
            var known = Features.SelectMany(f => new[] { "发送" + f, "接收" + f })
                .FirstOrDefault(g => g == intent);
            lock (gate)
            {
                if (active != client) return null;
                var grants = registry.Peers.Single(p => p.Id == online).Grants ?? [];
                reply = known == null ? "unsupported" :
                    grants.Contains((known.StartsWith("发送", StringComparison.Ordinal) ? "接收" : "发送") + known[2..])
                    ? "allowed" : "denied";
            }
        }
        if(reply!="unsupported")
            lock(gate)if(active==client)IdleProgress();
        string result = await wire.Exchange(reply, ct);
        if (request == "") {
            if(result=="pong")lock(gate)if(active==client)IdleProgress();
            return null;
        }
        lock (gate)
        {
            if (client != active || version != revision) return null;
            probe = "";
            status = "上次核对 · " + request + (result switch {
                "allowed" => "双方已允许",
                "denied" => "另一台电脑未允许，请开启对应方向",
                "unsupported" => "另一台电脑不支持，请升级",
                _ => throw new InvalidDataException()
            });
            Publish();
        }
        return null;
    }

    async Task Negotiate(Wire wire, CancellationToken ct)
    {
        await wire.Match($"DualDesk/{protocol}", ct);
        await wire.Match("permissions/1", ct);
    }

    void Activate(TcpClient client, string remote)
    {
        foundAddress=null;
        waitForHint=false;
        active = client;
        online = remote;
        if(interruptedSend is {} prior){
            interruptedSend=prior.Device==remote && prior.Epoch==Current.Epoch && Now<prior.Until
                ? prior with { Info=prior.Info with { Token=Guid.NewGuid().ToString("N") } } : null;
        }
        if (interruptedFilePeer!=remote) fileMessage="";
        interruptedFilePeer="";
        paused = false;
        status = "已连接";
        Publish();
    }

    static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    async Task Pair(TcpClient client, Wire wire, CancellationTokenSource window, string remote,
                    string address, bool outgoing, string placement, CancellationToken handshake)
    {
        var key = Guid.NewGuid().ToString("N");
        var approval = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (gate)
        {
            if (window != adding || ticket != "" || window.IsCancellationRequested) throw new OperationCanceledException();
            ticket = key;
            status = "正在生成核对码";
        }
        try
        {
            var label = Clean(await wire.Exchange(name, handshake));
            // Commit before revealing either random contribution, in fixed role order.
            string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
            var commitment = await wire.Exchange(Hash("commit/" + id + nonce), handshake);
            var other = await wire.Exchange(nonce, handshake);
            if (other.Length != 64 || Hash("commit/" + remote + other) != commitment) throw new AuthenticationException();
            string transcript = outgoing ? id + remote + nonce + other : remote + id + other + nonce;
            string epoch = Hash("relationship/" + transcript);
            lock (gate)
            {
                window.Token.ThrowIfCancellationRequested();
                pending = label + " · " + remote[..10];
                code = Hash("compare/" + transcript)[..10];
                confirmation = approval;
                pairPlacement = placement;
                status = "请在两端核对全部字符，一致后分别确认";
                Publish();
            }
            var ct = window.Token;
            // Detect remote cancellation even while the local user is still deciding.
            using var monitor = ct.Register(client.Dispose);
            while (true)
            {
                var state = approval.Task.IsCompletedSuccessfully ? "yes" : "waiting";
                var otherState = await wire.Exchange(state, ct);
                if (otherState == "yes" && state == "yes") break;
                if (otherState is not ("waiting" or "yes")) throw new InvalidDataException();
                await Task.Delay(300, ct);
            }
            await Negotiate(wire, ct);
            await wire.Match(epoch, ct);
            monitor.Unregister();
            lock (gate)
            {
                ct.ThrowIfCancellationRequested();
                if (window != adding || key != ticket || Now >= expires) throw new OperationCanceledException();
                string[] sync=pairText ? ["发送文本","接收文本"] : [];
                string[] grants=pairInput && pairReverse ? [..sync,SendInput,ReceiveInput] : pairInput ? [..sync,InputGrant] : pairReverse ? [..sync,ReverseGrant] : sync;
                var paired=new Peer(remote, label, address, epoch,
                    Grants:grants, Placement:pairPlacement, AutoInput:pairInput, Sync:sync, AutoReverse:pairReverse);
                Save(new(remote, [.. registry.Peers, pairAll ? TrustDevice(paired) : paired]));
                EndAdd();
                Activate(client, remote);
            }
        }
        catch (Exception e)
        {
            Trace(e);
            lock (gate) if (ticket == key)
            {
                EndAdd();
                status = Now >= expires ? "配对已超时，请重新添加" :
                    e is InvalidDataException ? "协议不兼容，请升级双方应用" :
                    "配对未完成，另一台电脑取消、连接中断或保存失败";
                Publish();
            }
            throw;
        }
    }
}
