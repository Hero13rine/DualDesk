using System.Net.Sockets;
using System.Security.Cryptography;
#if WINDOWS
using System.Drawing.Imaging;
#endif
using System.Runtime.InteropServices;
using System.Buffers.Binary;

static class Preview {
    static int active;
    public static bool Active=>Volatile.Read(ref active)!=0;
    public static bool IsHD(string action) => action.StartsWith("SharpHD:",StringComparison.Ordinal) ||
        action.StartsWith("BenchHD:",StringComparison.Ordinal) || action.StartsWith("SharpPV:",StringComparison.Ordinal);
    static bool IsWide(string action) => action.StartsWith("SharpHD:",StringComparison.Ordinal) ||
        action.StartsWith("BenchHD:",StringComparison.Ordinal) || action.StartsWith("LivePip:",StringComparison.Ordinal);
    public static string Start(string action) {
        if(Interlocked.Exchange(ref active,1)!=0) return "Busy";
        #if WINDOWS
        Wide.Running=IsWide(action) || action.StartsWith("WidePip:",StringComparison.Ordinal);
        #endif
        var mine=ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var pub=Convert.ToBase64String(mine.ExportSubjectPublicKeyInfo());
        _=Task.Run(()=>{
            try {Stream(action,mine);}
            catch(Exception ex){Console.WriteLine("预览结束 "+ex.GetType().Name);}
            finally {
                #if WINDOWS
                Wide.Running=false;
                #endif
                mine.Dispose();Interlocked.Exchange(ref active,0);}
        });
        return pub;
    }
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr extra);
    static byte[] Counter(ulong n) {
        byte[] b=new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(4),n);return b;
    }
    public static void Stream(string action,ECDiffieHellman mine) {

        using var remote=ECDiffieHellman.Create();
        remote.ImportSubjectPublicKeyInfo(Convert.FromBase64String(action[8..]),out _);
        var key=mine.DeriveKeyFromHash(remote.PublicKey,HashAlgorithmName.SHA256);
        using var cipher=new AesGcm(key,16);
        #if WINDOWS
        var host=Device.Mac;
        #else
        var host="127.0.0.1";
        #endif
        using var client=new TcpClient{NoDelay=true,ReceiveTimeout=6000,SendTimeout=5000};
        if(!client.ConnectAsync(host,Device.StreamPort).Wait(5000)) return;
        if(IsHD(action) || action.StartsWith("Live",StringComparison.Ordinal)) {
            Live.Run(client,key,IsWide(action),IsHD(action),action.StartsWith("BenchHD:",StringComparison.Ordinal));return;
        }
        using var net=client.GetStream();
        Console.WriteLine("Dell 预览会话");
        #if WINDOWS
        bool wide=Wide.Running;
        if(wide && !client.Client.Poll(5000000,SelectMode.SelectRead)) return;
        using var layout=new Wide();
        var screen=wide ? layout.Start() : Screen.PrimaryScreen!.Bounds;
        if(wide) Wide.Stage="bitmap";
        if(!wide && screen.Width>=screen.Height || screen.Height>4096) return;
        using var source=new Bitmap(screen.Width,screen.Height);
        using var scaled=new Bitmap(wide?1280:540,wide?720:960);
        using var a=Graphics.FromImage(source);
        using var b=Graphics.FromImage(scaled);
        #endif
        byte[] input=new byte[21],plain=new byte[5],length=new byte[4];
        for(ulong n=0;;n+=2) {
            net.ReadExactly(input);
            cipher.Decrypt(Counter(n),input.AsSpan(0,5),input.AsSpan(5),plain);
            #if WINDOWS
            var state=Screens.Read(out var dell,out var hkc);
            if(state=="Blocked" || (wide?hkc:dell)?.Bounds!=screen) {
                if(wide) Wide.Stage="layout-changed";
                return;
            }
            if(wide) Wide.Stage="capture";
            if(Live.InputAllowed && plain[0] is 1 or 2) {
                int x=BinaryPrimitives.ReadUInt16BigEndian(plain.AsSpan(1)),y=BinaryPrimitives.ReadUInt16BigEndian(plain.AsSpan(3));
                if(SetCursorPos(screen.X+x*(screen.Width-1)/65535,screen.Y+y*(screen.Height-1)/65535)) {
                    uint down=plain[0]==1 ? 2u:8u;
                    mouse_event(down,0,0,0,0);mouse_event(down*2,0,0,0,0);
                }
            }
            a.CopyFromScreen(screen.Location,Point.Empty,screen.Size);
            if(wide) Wide.Stage="scale";
            b.DrawImage(source,0,0,scaled.Width,scaled.Height);
            using var jpg=new MemoryStream();
            scaled.Save(jpg,ImageFormat.Jpeg);
            if(wide) Wide.Stage="stream";
            #else
            if(n==2 && !plain.SequenceEqual(new byte[]{1,63,255,127,255})) throw new Exception("coordinate mismatch");
            using var jpg=new MemoryStream();
            jpg.Write(File.ReadAllBytes("build/preview.png"));
            #endif
            int count=(int)jpg.Length;
            byte[] packet=new byte[count+16];
            cipher.Encrypt(Counter(n+1),jpg.GetBuffer().AsSpan(0,count),packet.AsSpan(0,count),packet.AsSpan(count));
            BinaryPrimitives.WriteInt32BigEndian(length,packet.Length);
            net.Write(length);net.Write(packet);
            Thread.Sleep(80);
        }
    }
}
