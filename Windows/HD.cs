#if WINDOWS
using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading.Tasks;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Drawing.Imaging;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static Vortice.Direct3D11.D3D11;
using static Vortice.DXGI.DXGI;

sealed class DesktopCopy:IDisposable {
    ID3D11Device device=null!;
    ID3D11DeviceContext context=null!;
    IDXGIOutputDuplication duplicate=null!;
    ID3D11Texture2D? cpu;
    readonly Rectangle screen;
    public DesktopCopy(Rectangle rect) {
        screen=rect;
        try {
            using var factory=CreateDXGIFactory1<IDXGIFactory1>();
            for(uint i=0;factory.EnumAdapters1(i,out var adapter).Success;i++) {
                using(adapter) {
                    for(uint j=0;adapter.EnumOutputs(j,out var output).Success;j++) {
                        using(output) {
                            var r=output.Description.DesktopCoordinates;
                            if(r.Left!=rect.Left || r.Top!=rect.Top || r.Right!=rect.Right || r.Bottom!=rect.Bottom) continue;
                            D3D11CreateDevice(adapter,DriverType.Unknown,DeviceCreationFlags.BgraSupport,
                                new[]{FeatureLevel.Level_11_0},out device,out context).CheckError();
                            using var o=output.QueryInterface<IDXGIOutput1>();
                            duplicate=o.DuplicateOutput(device);
                            return;
                        }
                    }
                }
            }
            throw new InvalidOperationException();
        } catch {Dispose();throw;}
    }
    public bool Read(bool bench,Action<IntPtr,int> encode) {
        var result=duplicate.AcquireNextFrame(cpu==null?800u:bench?0u:15u,out var info,out var resource);
        if(result.Success) {
            try {
                using var texture=resource.QueryInterface<ID3D11Texture2D>();
                var desc=texture.Description;
                if(desc.Width!=screen.Width || desc.Height!=screen.Height || desc.Format!=Format.B8G8R8A8_UNorm)
                    throw new InvalidOperationException();
                if(cpu==null) {
                    desc.Usage=ResourceUsage.Staging;
                    desc.CPUAccessFlags=CpuAccessFlags.Read;
                    desc.BindFlags=BindFlags.None;
                    desc.MiscFlags=ResourceOptionFlags.None;
                    cpu=device.CreateTexture2D(desc);
                }
                context.CopyResource(cpu,texture);
            } finally {resource.Dispose();duplicate.ReleaseFrame();}
        } else if(result.Code!=unchecked((int)0x887A0027) || cpu==null) throw new InvalidOperationException();
        else if(!bench) return false;
        context.Map(cpu,0,MapMode.Read,Vortice.Direct3D11.MapFlags.None,out var mapped).CheckError();
        try {encode(mapped.DataPointer,checked((int)mapped.RowPitch));}
        finally {context.Unmap(cpu,0);}
        return result.Success;
    }
    public void Dispose() {cpu?.Dispose();duplicate?.Dispose();context?.Dispose();device?.Dispose();}
}

sealed class Band:IDisposable {
    [DllImport("turbojpeg",CallingConvention=CallingConvention.Cdecl)] static extern IntPtr tjInitCompress();
    [DllImport("turbojpeg",CallingConvention=CallingConvention.Cdecl)] static extern int tjCompress2(IntPtr h,IntPtr pixels,int width,int pitch,int height,int format,ref IntPtr buffer,ref uint size,int subsamp,int quality,int flags);
    [DllImport("turbojpeg",CallingConvention=CallingConvention.Cdecl)] static extern void tjFree(IntPtr ptr);
    [DllImport("turbojpeg",CallingConvention=CallingConvention.Cdecl)] static extern int tjDestroy(IntPtr h);
    IntPtr handle,buffer;
    uint capacity;
    byte[]? previous;
    bool native=true;
    public readonly MemoryStream Data=new();
    public unsafe void Encode(IntPtr pixels,int w,int pitch,int h,bool force) {
        Data.SetLength(0);
        var span=new ReadOnlySpan<byte>((void*)pixels,checked(pitch*(h-1)+w*4));
        if(!force && previous!=null && span.SequenceEqual(previous)) return;
        previous??=new byte[span.Length];
        if(previous.Length!=span.Length) previous=new byte[span.Length];
        span.CopyTo(previous);
        if(native) {
            try {
                if(handle==IntPtr.Zero) handle=tjInitCompress();
                // TJPF_BGRX=3, TJSAMP_444=0, retain full resolution chroma.
                uint size=capacity;
                if(handle!=IntPtr.Zero && tjCompress2(handle,pixels,w,pitch,h,3,ref buffer,ref size,0,89,0)==0) {
                    capacity=size;
                    Data.Write(new ReadOnlySpan<byte>((void*)buffer,checked((int)size)));return;
                }
            } catch(DllNotFoundException) {} catch(EntryPointNotFoundException) {}
            native=false;
        }
        using var bmp=new Bitmap(w,h,pitch,PixelFormat.Format32bppRgb,pixels);
        using var opts=new EncoderParameters(1);
        opts.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,94L);
        bmp.Save(Data,ImageCodecInfo.GetImageEncoders().First(x=>x.MimeType=="image/jpeg"),opts);
    }
    public bool Native=>native;
    public void Dispose() {
        Data.Dispose();
        if(buffer!=IntPtr.Zero) tjFree(buffer);
        if(handle!=IntPtr.Zero) tjDestroy(handle);
    }
}

sealed class HD:IDisposable {
    readonly Band[] bands=[new(),new(),new(),new()];
    readonly Rectangle screen;
    DesktopCopy? dx;
    Bitmap? bitmap;
    Graphics? graphics;
    int changes;
    public HD(Rectangle rect) {
        screen=rect;
        if(rect.Height%4!=0 || rect.Width>4096 || rect.Height>4096) throw new InvalidOperationException();
        try {dx=new DesktopCopy(rect);} catch {dx=null;}
    }
    public string PathName=>(dx==null?"gdi":"dx")+(bands.All(x=>x.Native)?"444":"jpg")+"-"+changes;
    public void Encode(MemoryStream dest,bool benchmark) {
        bool updated=false;
        void Pack(IntPtr pixels,int pitch) {
            int h=screen.Height/4;
            Parallel.For(0,4,i=>bands[i].Encode(pixels+i*h*pitch,screen.Width,pitch,h,benchmark));
            if(!bands.Any(b=>b.Data.Length>0)) return;
            updated=true;
            dest.Write("DDH1"u8);
            Span<byte> number=stackalloc byte[4];
            BinaryPrimitives.WriteUInt16BigEndian(number,(ushort)screen.Width);
            BinaryPrimitives.WriteUInt16BigEndian(number[2..],(ushort)screen.Height);
            dest.Write(number);
            foreach(var band in bands) {
                BinaryPrimitives.WriteInt32BigEndian(number,(int)band.Data.Length);
                dest.Write(number);
                band.Data.WriteTo(dest);
            }
        }
        if(dx!=null) {
            try {if(dx.Read(benchmark,Pack)) changes++;}
            catch {dx.Dispose();dx=null;dest.SetLength(0);}
        }
        if(dx==null) {
            bitmap??=new Bitmap(screen.Width,screen.Height,PixelFormat.Format32bppRgb);
            graphics??=Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(screen.Location,Point.Empty,screen.Size);
            var data=bitmap.LockBits(new Rectangle(Point.Empty,screen.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try {Pack(data.Scan0,data.Stride);} finally {bitmap.UnlockBits(data);}
        }
        if(!updated) dest.WriteByte(0);
    }
    public void Dispose(){dx?.Dispose();graphics?.Dispose();bitmap?.Dispose();foreach(var band in bands) band.Dispose();}
}
#endif
