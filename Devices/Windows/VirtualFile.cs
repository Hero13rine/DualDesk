using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Devices;

// An Explorer virtual file, never a local path. Format negotiation and the
// descriptor must remain cheap even when the sender is not currently online.
[ComVisible(true),ClassInterface(ClassInterfaceType.None)]
sealed class VirtualFile : IDataObject
{
    const int Format=unchecked((int)0x80040064),Index=unchecked((int)0x80040068),
        Medium=unchecked((int)0x80040069),Aspect=unchecked((int)0x8004006B),
        NotImplemented=unchecked((int)0x80004001),NoAdvise=unchecked((int)0x80040003),
        Unavailable=unchecked((int)0x80040007);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalAlloc(uint flags,UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr memory);
    [DllImport("shlwapi.dll",ExactSpelling=true)] static extern IntPtr SHCreateMemStream(byte[] bytes,uint size);
    static short Code(string name)=>unchecked((short)System.Windows.DataFormats.GetDataFormat(name).Id);
    static readonly short Descriptor=Code("FileGroupDescriptorW"), Contents=Code("FileContents"),
        Preferred=Code("Preferred DropEffect"), History=Code("CanIncludeInClipboardHistory"),
        Cloud=Code("CanUploadToCloudClipboard"), Private=Code("ExcludeClipboardContentFromMonitorProcessing");
    static FORMATETC Item(short code)=>new(){
        cfFormat=code, dwAspect=DVASPECT.DVASPECT_CONTENT, lindex=code==Contents?0:-1,
        tymed=code==Contents ? TYMED.TYMED_ISTREAM:TYMED.TYMED_HGLOBAL
    };
    readonly FORMATETC[] formats=[Item(Descriptor),Item(Contents),Item(Preferred),Item(History),Item(Cloud),Item(Private)];
    readonly string name;
    readonly long length;
    readonly Func<bool> current;
    readonly Func<byte[]?> request;
    internal VirtualFile(string name,long length,Func<bool> current,Func<byte[]?> request)
    {
        if(string.IsNullOrWhiteSpace(name) || name.Length>=260 || name is "." or ".." ||
            name.IndexOfAny(Path.GetInvalidFileNameChars())!=-1 || length<0)throw new ArgumentException();
        this.name=name;
        this.length=length;
        this.current=current;
        this.request=request;
    }

    byte[] Describe()
    {
        // FILEGROUPDESCRIPTORW count + one FILEDESCRIPTORW (592 bytes).
        using var stream=new MemoryStream(596);
        using var writer=new BinaryWriter(stream);
        writer.Write(1);
        writer.Write(0x80000044u); // FD_UNICODE | FD_FILESIZE | FD_ATTRIBUTES
        writer.Write(new byte[32]);
        writer.Write(128); // FILE_ATTRIBUTE_NORMAL
        writer.Write(new byte[24]);
        writer.Write((uint)(length>>32));
        writer.Write((uint)length);
        writer.Write(Encoding.Unicode.GetBytes(name.PadRight(260,'\0')));
        return stream.ToArray();
    }

    static IntPtr Global(byte[] bytes)
    {
        var memory=GlobalAlloc(0x0042,(UIntPtr)bytes.Length);
        if(memory==IntPtr.Zero)throw new OutOfMemoryException();
        try{
            IntPtr address=GlobalLock(memory);
            if(address==IntPtr.Zero)throw new OutOfMemoryException();
            try{Marshal.Copy(bytes,0,address,bytes.Length);}
            finally{GlobalUnlock(memory);}
            return memory;
        }catch{GlobalFree(memory);throw;}
    }

    public int QueryGetData(ref FORMATETC query)
    {
        if(query.dwAspect!=DVASPECT.DVASPECT_CONTENT)return Aspect;
        if(query.ptd!=IntPtr.Zero || !current())return Format;
        foreach(var supported in formats){
            if(query.cfFormat!=supported.cfFormat)continue;
            if((query.tymed & supported.tymed)==0)return Medium;
            if(query.lindex!=supported.lindex && !(query.cfFormat==Contents && query.lindex==-1))return Index;
            return 0;
        }
        return Format;
    }

    public void GetData(ref FORMATETC query,out STGMEDIUM result)
    {
        result=default;
        int error=QueryGetData(ref query);
        if(error!=0)throw new COMException(null,error);
        if(query.cfFormat==Contents){
            var bytes=request();
            if(bytes==null)throw new COMException(null,Unavailable);
            try{
                if(!current() || bytes.LongLength!=length)throw new COMException(null,Unavailable);
                var stream=SHCreateMemStream(bytes,(uint)bytes.Length);
                if(stream==IntPtr.Zero)throw new OutOfMemoryException();
                result=new STGMEDIUM{tymed=TYMED.TYMED_ISTREAM,unionmember=stream};
            }finally{Array.Clear(bytes);}
            return;
        }
        var value=query.cfFormat==Descriptor ? Describe() :
            BitConverter.GetBytes(query.cfFormat==Preferred || query.cfFormat==Private ? 1:0);
        result=new STGMEDIUM{tymed=TYMED.TYMED_HGLOBAL,unionmember=Global(value)};
    }

    public void GetDataHere(ref FORMATETC format,ref STGMEDIUM medium)=>throw new COMException(null,NotImplemented);
    public int GetCanonicalFormatEtc(ref FORMATETC value,out FORMATETC output){output=value;output.ptd=IntPtr.Zero;return 0x40130;}
    public void SetData(ref FORMATETC format,ref STGMEDIUM medium,bool release)=>throw new COMException(null,NotImplemented);
    public IEnumFORMATETC EnumFormatEtc(DATADIR direction)=>direction==DATADIR.DATADIR_GET ?
        new FormatList(formats,0) : throw new COMException(null,NotImplemented);
    public int DAdvise(ref FORMATETC f,ADVF flags,IAdviseSink sink,out int connection){connection=0;return NoAdvise;}
    public void DUnadvise(int connection)=>throw new COMException(null,NoAdvise);
    public int EnumDAdvise(out IEnumSTATDATA? data){data=null;return NoAdvise;}

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    sealed class FormatList(FORMATETC[] values,int start) : IEnumFORMATETC
    {
        int index=start;
        public int Next(int count,FORMATETC[] result,int[]? received)
        {
            int n=Math.Min(Math.Min(values.Length-index,Math.Max(0,count)),result.Length);
            Array.Copy(values,index,result,0,n);
            index+=n;
            if(received is {Length:>0})received[0]=n;
            return n==count?0:1;
        }
        public int Skip(int count)
        {
            int n=Math.Min(values.Length-index,Math.Max(0,count));
            index+=n;
            return n==count ? 0 : 1;
        }
        public int Reset(){index=0;return 0;}
        public void Clone(out IEnumFORMATETC result)=>result=new FormatList(values,index);
    }
}
