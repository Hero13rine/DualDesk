using Devices;
using System.Net;
using System.Net.Sockets;

static class RoundHeaderTrial
{
    internal static async Task Run()
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var ct=timeout.Token;
        using var server=new TcpListener(IPAddress.Loopback,0);
        server.Start();
        using var peer=new TcpClient();
        await peer.ConnectAsync((IPEndPoint)server.LocalEndpoint,ct);
        using var accepted=await server.AcceptTcpClientAsync(ct);
        using var signal=new SemaphoreSlim(0,1);
        var header=new Link.RoundHeader();
        var stream=accepted.GetStream();
        var output=peer.GetStream();
        // A previous wait must be gone before the very next local move.
        for(int i=0;i<256;i++)
        {
            var receiving=header.Wait(stream,signal,30000,ct);
            await output.WriteAsync(new byte[]{1,2,0,3},ct);
            await receiving;
            if(await header.Read(stream,ct)!=258 || await header.Read(stream,ct)!=3)
                throw new Exception("lost or duplicated header");
            signal.Release();
            if(signal.CurrentCount!=1)throw new Exception("orphaned input waiter");
            await header.Wait(stream,signal,30000,ct);
            if(signal.CurrentCount!=0)throw new Exception("prior local input missed");
        }
        var local=header.Wait(stream,signal,30000,ct);
        await output.WriteAsync(new byte[]{0},ct);
        signal.Release();
        await local;
        await output.WriteAsync(new byte[]{7},ct);
        if(await header.Read(stream,ct)!=7)throw new Exception("partial prefix lost");
        await header.Wait(stream,signal,1,ct);
        await output.WriteAsync(new byte[]{0,9},ct);
        if(await header.Read(stream,ct)!=9)throw new Exception("heartbeat stalled");
        var disconnected=header.Wait(stream,signal,30000,ct);
        peer.Close();
        try { await disconnected; throw new Exception("disconnect ignored"); }
        catch(IOException) {}
        Console.WriteLine("PASS idle round peer wake, local wake, split header, heartbeat and disconnect");
    }
}
