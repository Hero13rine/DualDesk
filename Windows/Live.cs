using System.Net.Sockets;
using System.Security.Cryptography;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
#if WINDOWS
using System.Drawing.Imaging;
#endif

// Video uses odd nonces. Even nonces are reserved for input and frame receipts.
static class Live {
    public static volatile bool InputAllowed=true;
    static byte[] Nonce(ulong n) {
        var b=new byte[12];
        BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(4),n);
        return b;
    }
    public static void Run(TcpClient client, byte[] key, bool wide,bool hd,bool benchmark) {
        var net=client.GetStream();
        byte[] raw=new byte[21], command=new byte[5];
        using var rx=new AesGcm(key,16);
        using var tx=new AesGcm(key,16);
        ulong input=0;
        void Read() {
            net.ReadExactly(raw);
            rx.Decrypt(Nonce(input),raw.AsSpan(0,5),raw.AsSpan(5),command);
            input+=2;
        }
        Read();
        if(command[0]!=0) return;
        #if WINDOWS
        using var layout=new Wide();
        var screen=wide ? layout.Start() : Screen.PrimaryScreen!.Bounds;
        if(!wide && screen.Width>=screen.Height || screen.Height>4096) return;
        bool Valid() => Screens.Read(out var d,out var h)!="Blocked" && (wide?h:d)?.Bounds==screen;
        if(!Valid()) return;
        using var native=hd?new HD(screen):null;
        using var capture=hd?null:new FrameGrabber(screen,wide?1280:540,wide?720:960);
        using var pointer=new DesktopInput(screen);
        if(wide) Wide.Stage="live";
        #else
        var fixture=File.ReadAllBytes("build/preview.png");
        var tiles=hd ? Enumerable.Range(0,4).Select(i=>File.ReadAllBytes($"build/test/tile{i}.jpg")).ToArray():[];
        var received=new List<byte>();
        #endif
        using var window=new SemaphoreSlim(3,3);
        using var cancel=new CancellationTokenSource();
        client.ReceiveTimeout=3000;
        client.SendTimeout=2500;
        var reader=Task.Factory.StartNew(()=>{
            try {
                while(true) {
                    Read();
                    if(command[0]==10) {
                        #if WINDOWS
                        if(!InputAllowed) pointer.Release();
                        #endif
                        window.Release();continue;
                    }
                    #if WINDOWS
                    if(InputAllowed) pointer.Apply(command); else pointer.Release();
                    #else
                    received.Add(command[0]);
                    #endif
                }
            } catch(Exception e) when(e is IOException or SocketException or ObjectDisposedException or CryptographicException) {}
            finally {
                cancel.Cancel();
                #if WINDOWS
                pointer.Release();
                #endif
            }
        },TaskCreationOptions.LongRunning);
        var clock=Stopwatch.StartNew();
        double next=0,checkAt=0;
        #if WINDOWS
        double cost=0;
        int samples=0;
        #endif
        using var jpeg=new MemoryStream(256*1024);
        byte[] packet=new byte[256*1024];
        try {
            for(ulong n=1;!cancel.IsCancellationRequested;n+=2) {
                if(!window.Wait(2000,cancel.Token)) break;
                double now=clock.Elapsed.TotalMilliseconds;
                if(next-now>=1) Thread.Sleep((int)(next-now));
                next=Math.Max(next+1000.0/60,clock.Elapsed.TotalMilliseconds);
                jpeg.SetLength(0);
                #if WINDOWS
                if(clock.Elapsed.TotalMilliseconds>=checkAt) {
                    if(!Valid()) break;
                    checkAt=clock.Elapsed.TotalMilliseconds+200;
                }
                double before=clock.Elapsed.TotalMilliseconds;
                if(native!=null) native.Encode(jpeg,benchmark);
                else capture!.Encode(jpeg);
                cost+=clock.Elapsed.TotalMilliseconds-before;
                if(++samples==30) {
                    if(wide) Wide.Stage=(native?.PathName??"live")+"-"+(int)Math.Round(cost/samples)+"ms";
                    samples=0;cost=0;
                }
                #else
                _=checkAt;
                if(hd) {
                    if(n==3) jpeg.WriteByte(0);
                    else {
                        jpeg.Write("DDH1"u8);
                        jpeg.Write(new byte[]{10,0,5,160});
                        for(int i=0;i<4;i++) {
                            var len=new byte[4];
                            bool changed=n==1 || i==0;
                            if(changed) BinaryPrimitives.WriteInt32BigEndian(len,tiles[i].Length);
                            jpeg.Write(len);
                            if(changed) jpeg.Write(tiles[i]);
                        }
                    }
                } else jpeg.Write(fixture);
                #endif
                int size=(int)jpeg.Length;
                if(packet.Length<size+20) packet=new byte[size+20];
                BinaryPrimitives.WriteInt32BigEndian(packet,size+16);
                tx.Encrypt(Nonce(n),jpeg.GetBuffer().AsSpan(0,size),packet.AsSpan(4,size),packet.AsSpan(4+size,16));
                net.Write(packet,0,size+20);
            }
        } finally {
            try {client.Client.Shutdown(SocketShutdown.Both);} catch(SocketException) {}
            reader.GetAwaiter().GetResult();
            #if !WINDOWS
            if(received.Take(9).SequenceEqual(new byte[]{3,4,3,5,8,9,11,12,13})) File.WriteAllText("build/test/live.ok","pass");
            if(received.Take(12).SequenceEqual(new byte[]{4,3,5,8,12,8,9,13,4,13,4,13})) File.WriteAllText("build/test/canvas.ok","pass");else Console.WriteLine(string.Join(",",received.Take(16)));
            #endif
        }
    }
}
#if WINDOWS
sealed class FrameGrabber : IDisposable {
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd,IntPtr dc);
    [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc,int mode);
    [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dc,int x,int y,int w,int h,IntPtr src,int sx,int sy,int sw,int sh,uint rop);
    readonly Rectangle screen;
    readonly Bitmap frame;
    readonly Graphics graphics;
    readonly IntPtr desktop;
    Bitmap? full;
    Graphics? fallback;
    public FrameGrabber(Rectangle screen,int width,int height) {
        this.screen=screen;
        frame=new Bitmap(width,height,PixelFormat.Format32bppRgb);
        graphics=Graphics.FromImage(frame);
        desktop=GetDC(IntPtr.Zero);
    }
    public void Encode(Stream target) {
        bool copied=false;
        if(desktop!=IntPtr.Zero && full==null) {
            var dc=graphics.GetHdc();
            try {
                SetStretchBltMode(dc,3);
                copied=StretchBlt(dc,0,0,frame.Width,frame.Height,desktop,screen.X,screen.Y,screen.Width,screen.Height,0x00CC0020);
            } finally {graphics.ReleaseHdc(dc);}
        }
        if(!copied) {
            full??=new Bitmap(screen.Width,screen.Height);
            fallback??=Graphics.FromImage(full);
            fallback.CopyFromScreen(screen.Location,Point.Empty,screen.Size);
            graphics.DrawImage(full,0,0,frame.Width,frame.Height);
        }
        frame.Save(target,ImageFormat.Jpeg);
    }
    public void Dispose() {
        if(desktop!=IntPtr.Zero) ReleaseDC(IntPtr.Zero,desktop);
        fallback?.Dispose();full?.Dispose();graphics.Dispose();frame.Dispose();
    }
}
#endif
