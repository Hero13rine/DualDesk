using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

[assembly:System.Runtime.CompilerServices.InternalsVisibleTo("Tests")]
namespace Devices;

public sealed partial class Link
{
    // The pairing transcript is unique to this relationship. The short-lived
    // hint can only suggest an address. TLS and the epoch still decide trust.
    internal static byte[] Hint(Peer peer,string sender,long slot) =>
        HMACSHA256.HashData(Convert.FromHexString(peer.Epoch),
            Encoding.ASCII.GetBytes($"DualDesk/locate/{sender}/{slot}"));

    internal static bool MatchesHint(Peer peer,byte[] hint,long slot) =>
        hint.Length==32 && Enumerable.Range(-1,3).Any(i=>
            CryptographicOperations.FixedTimeEquals(hint,Hint(peer,peer.Id,slot+i)));

    string? foundAddress;
    bool waitForHint;
    internal void ObserveHint(string address,byte[] hint,long slot)
    {
        lock(gate)
        {
            if (paused || active!=null || adding!=null || !Valid(address) ||
                registry.Peers.FirstOrDefault(p=>p.Id==registry.Selected) is not {} peer ||
                peer.Address==address && !waitForHint || !MatchesHint(peer,hint,slot)) return;
            foundAddress=address;
            nextTry=0;
        }
    }
    async Task Locate()
    {
        var ct=lifetime.Token;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                using var udp=new UdpClient(Port) { EnableBroadcast=true };
                var receive=udp.ReceiveAsync(ct).AsTask();
                long next=0;
                while (!ct.IsCancellationRequested)
                {
                    byte[]? beacon=null;
                    long slot=DateTimeOffset.UtcNow.ToUnixTimeSeconds()/60;
                    lock (gate)
                    {
                        if (Now>=next)
                        {
                            if (adding!=null) beacon=Encoding.UTF8.GetBytes("DD2 "+name);
                            else if (!paused && active==null && registry.Peers.FirstOrDefault(p=>p.Id==registry.Selected) is {} p)
                                beacon=Hint(p,id,slot);
                            if (beacon!=null) next=Now+(adding!=null ? 2000 : 8000);
                        }
                    }
                    if (beacon!=null) await udp.SendAsync(beacon,new IPEndPoint(IPAddress.Broadcast,Port),ct);
                    if (await Task.WhenAny(receive,Task.Delay(800,ct))!=receive) continue;
                    var packet=await receive;
                    receive=udp.ReceiveAsync(ct).AsTask();
                    string address=packet.RemoteEndPoint.Address.ToString();
                    if (packet.Buffer.Length>180 || !Valid(address)) continue;
                    lock(gate)
                    {
                        if (adding!=null)
                        {
                            if (addresses.Contains(address) || found.Count>=32) continue;
                            var text=Encoding.UTF8.GetString(packet.Buffer);
                            if (text.StartsWith("DD2 ",StringComparison.Ordinal))
                                found[address]=new(Clean(text[4..]),address);
                        }
                        else ObserveHint(address,packet.Buffer,slot);
                    }
                }
            }
            catch(OperationCanceledException) { return; }
            catch(SocketException) { await Task.Delay(2500); }
        }
    }
}
