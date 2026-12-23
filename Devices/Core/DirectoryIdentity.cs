using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Devices;

internal readonly partial record struct LocalEntry
{
    // Resolve a known directory ID on the previously selected volume. This
    // yields a candidate path only. No permission follows from an ID.
    internal string DirectoryPath(string selected)
    {
        if(Number==0 || !Supported || Inspect(selected,true).Volume!=Volume)throw new IOException();
        if(OperatingSystem.IsWindows()){
            using var hint=WindowsHandle(selected,false);
            if(WindowsIdentity(hint,true).Volume!=Volume)throw new IOException();
            var id=new FileId{Size=(uint)Marshal.SizeOf<FileId>(),Number=Number};
            using var handle=OpenFileById(hint,ref id,0x80,FileShare.ReadWrite|FileShare.Delete,
                IntPtr.Zero,0x02200000); // directory, attributes only, do not follow a link
            if(handle.IsInvalid || WindowsIdentity(handle,true)!=this)throw new IOException("folder ID unavailable");
            var chars=new char[32768];
            uint read=GetFinalPathNameByHandleW(handle,chars,(uint)chars.Length,0);
            if(read<7 || read>=chars.Length)throw new IOException("name unavailable");
            string name=new(chars,0,(int)read);
            if(!name.StartsWith(@"\\?\",StringComparison.Ordinal) || !char.IsAsciiLetter(name[4]) ||
               name[5]!=':' || name[6]!='\\')throw new IOException();
            return Normalize(name[4..]);
        }
        var volume=new FileSystemId{Device=Volume};
        byte[] bytes=new byte[4096];
        nint size=fsgetpath(bytes,(nuint)bytes.Length,ref volume,Number);
        int end=Array.IndexOf(bytes,(byte)0);
        if(end<1 || size!=end && size!=end+1)throw new IOException("directory ID unavailable");
        return Normalize(new UTF8Encoding(false,true).GetString(bytes,0,end));
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileId { public uint Size,Kind; public ulong Number,Reserved; }
    [StructLayout(LayoutKind.Sequential)]
    struct FileSystemId { public uint Device,Reserved; }
    [DllImport("libSystem.dylib",ExactSpelling=true)]
    static extern nint fsgetpath([Out] byte[] name,nuint size,ref FileSystemId fsid,ulong number);
    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern SafeFileHandle OpenFileById(SafeFileHandle hint,ref FileId id,uint access,FileShare share,
        IntPtr security,uint flags);
    [DllImport("kernel32.dll",ExactSpelling=true,CharSet=CharSet.Unicode)]
    static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle,[Out] char[] name,uint size,uint flags);
}
