using Devices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

static class VirtualFileTests
{

    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr data);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr data);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    public static void Run()
    {
        foreach(int size in new[]{0,131107}){
            bool active=true;
            int reads=0;
            byte[] original=new byte[size];
            new Random(36).NextBytes(original);
            const string name="合成 文件 #1.txt";
            var obj=new VirtualFile(name,size,()=>active,()=>{reads++;return original.ToArray();});
            var pointer=Marshal.GetComInterfaceForObject<IDataObject,IDataObject>(obj);
            Marshal.Release(pointer);
            var formats=obj.EnumFormatEtc(DATADIR.DATADIR_GET);
            var listed=new FORMATETC[10];
            int[] count=[0];
            if(formats.Next(10,listed,count)!=1 || count[0]<5)throw new Exception("no formats");
            var title=listed[0];
            var contents=listed[1];
            for(int i=0;i<count[0];i++){
                if(obj.QueryGetData(ref listed[i])!=0)throw new Exception("unsupported format");
                if(i==1)continue;
                obj.GetData(ref listed[i],out var data);
                try{
                    var address=GlobalLock(data.unionmember);
                    try{
                        if(i==0 && (Marshal.ReadInt32(address)!=1 || Marshal.ReadInt32(address,72)!=size ||
                            Marshal.PtrToStringUni(address+76)!=name))throw new Exception("descriptor");
                        if(i is 3 or 4 && Marshal.ReadInt32(address)!=0)throw new Exception("history");
                        if(i==2 && Marshal.ReadInt32(address)!=1)throw new Exception("not copy");
                    }finally{GlobalUnlock(data.unionmember);}
                }finally{ReleaseStgMedium(ref data);}
            }
            foreach(int index in new[]{-2,1,int.MaxValue}){
                var bad=contents;
                bad.lindex=index;
                if(obj.QueryGetData(ref bad)==0)throw new Exception("index");
            }
            var unsupported=contents;
            unsupported.tymed=TYMED.TYMED_HGLOBAL;
            if(obj.QueryGetData(ref unsupported)==0 || reads!=0)throw new Exception("unexpected early read");
            Console.WriteLine("PASS Windows descriptor, copy only, history excluded, no file requests on queries");
            obj.GetData(ref contents,out var payload);
            try{
                if(payload.tymed!=TYMED.TYMED_ISTREAM || reads!=1)throw new Exception("stream");
                var file=(IStream)Marshal.GetObjectForIUnknown(payload.unionmember);
                try{
                    file.Stat(out var meta,1);
                    byte[] buffer=new byte[size];
                    if(size>0)file.Read(buffer,size,IntPtr.Zero);
                    if(meta.cbSize!=size || !buffer.SequenceEqual(original))throw new Exception("contents");
                }finally{Marshal.FinalReleaseComObject(file);}
            }finally{ReleaseStgMedium(ref payload);}
            active=false;
            if(obj.QueryGetData(ref title)==0 || obj.QueryGetData(ref contents)==0)throw new Exception("retired virtual file");
            try{obj.GetData(ref contents,out _);throw new Exception("invalid request");}
            catch(COMException){}
            if(reads!=1)throw new Exception("stale reference");
            Console.WriteLine("PASS Windows COM stream "+size+" bytes, revoked virtual item rejects later reads");
        }
    }
}
