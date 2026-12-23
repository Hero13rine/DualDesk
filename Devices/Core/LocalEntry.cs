using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Devices;

// File paths are hints, not identities. Check each selected entry without
// following the final link, then check the opened handle before reading bytes.
internal readonly partial record struct LocalEntry(uint Volume,ulong Number)
{
    internal static bool Supported=>OperatingSystem.IsWindows() ||
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture==Architecture.Arm64;

    internal static string Canonical(string path)
    {
        var full=Normalize(path);
        if(OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(full)!).DriveType==DriveType.Network)
            throw new IOException();
        return full;
    }

    // Lexical only. Check the chosen boundary before querying a volume.
    internal static string Normalize(string path)
    {
        if(!Supported || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//"))
            throw new IOException();
        string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        if(OperatingSystem.IsWindows()){
            if(full.AsSpan(2).Contains(':'))
                throw new IOException();
        }else if(full.StartsWith("/var/",StringComparison.Ordinal) || full.StartsWith("/tmp/",StringComparison.Ordinal)){
            full="/private"+full;
        }
        return full;
    }

    internal static LocalEntry Inspect(string path,bool folder)
    {
        if(OperatingSystem.IsWindows()){
            using var h=WindowsHandle(path,false);
            return WindowsIdentity(h,folder);
        }
        if(!Supported || lstat(path,out var entry)!=0)throw new IOException();
        return entry.Identity(folder);
    }

    internal static LocalEntry OpenFile(SafeFileHandle handle)=>OperatingSystem.IsWindows()
        ? WindowsIdentity(handle,false)
        : Supported && fstat(handle,out var info)==0 ? info.Identity(false) : throw new IOException();

    internal FileStream Read(string path)
    {
        SafeFileHandle handle;
        if(OperatingSystem.IsWindows())handle=WindowsHandle(path,true);
        else{
            // Darwin: O_NOFOLLOW_ANY | O_CLOEXEC | O_NONBLOCK. Even a
            // concurrently substituted pipe must not block this worker.
            int fd=open(path,0x20000000|0x01000000|4);
            if(fd<0)throw new IOException();
            handle=new SafeFileHandle((IntPtr)fd,true);
        }
        try{
            var found=OpenFile(handle);
            if(found!=this)throw new IOException();
            return new FileStream(handle,FileAccess.Read,65536,false);
        }catch{handle.Dispose();throw;}
    }

    // An existing directory is never ours, even after a successful precheck.
    internal static void CreateFolder(string path)
    {
        bool created=OperatingSystem.IsWindows() ? CreateDirectoryW(path,IntPtr.Zero)
            : Supported && mkdir(path,448)==0; // 0700
        if(!created)throw new IOException();
    }

    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool CreateDirectoryW(string path,IntPtr attributes);
    [DllImport("libSystem.dylib")] static extern int mkdir(string path,ushort mode);

    internal static void MoveFolder(string source,string dest)
    {
        if(OperatingSystem.IsWindows())Directory.Move(source,dest);
        else if(renamex_np(source,dest,4)!=0)throw new IOException(); // RENAME_EXCL
    }

    // Layout from the macOS arm64 SDK. Other platforms do not advertise this path.
    [StructLayout(LayoutKind.Sequential,Size=144)]
    struct DarwinStat
    {
        public uint Device;
        public ushort Mode,Links;
        public ulong Inode;
        internal LocalEntry Identity(bool folder)
        {
            if((Mode&0xf000)!=(folder ? 0x4000:0x8000) || !folder && Links!=1)throw new IOException();
            return new(Device,Inode);
        }
    }
    [DllImport("libSystem.dylib")] static extern int lstat(string name,out DarwinStat entry);
    [DllImport("libSystem.dylib")] static extern int fstat(SafeFileHandle fd,out DarwinStat entry);
    [DllImport("libSystem.dylib")] static extern int open(string name,int flags);
    [DllImport("libSystem.dylib")] static extern int renamex_np(string from,string to,uint flags);

    [StructLayout(LayoutKind.Sequential)]
    struct HandleInfo
    {
        public uint Attributes,CreatedLow,CreatedHigh,AccessLow,AccessHigh,WriteLow,WriteHigh;
        public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern SafeFileHandle CreateFileW(string filename,uint access,FileShare share,
        IntPtr security,uint disposition,uint flags,IntPtr template);
    [DllImport("kernel32.dll")]
    static extern bool GetFileInformationByHandle(SafeFileHandle file,out HandleInfo info);

    static SafeFileHandle WindowsHandle(string path,bool content)
    {
        // OPEN_EXISTING, FILE_FLAG_OPEN_REPARSE_POINT. Open directories for
        // attributes only. No content is loaded while assembling the index.
        var handle=CreateFileW(path,content?0x80000000u:0x80u,content?FileShare.Read:FileShare.ReadWrite|FileShare.Delete,
            IntPtr.Zero,3,0x00200000u|(content?0u:0x02000000u),IntPtr.Zero);
        if(handle.IsInvalid){handle.Dispose();throw new IOException();}
        return handle;
    }
    static LocalEntry WindowsIdentity(SafeFileHandle handle,bool folder)
    {
        if(!GetFileInformationByHandle(handle,out var info))throw new IOException();
        var flags=(FileAttributes)info.Attributes;
        if((flags&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0 ||
            flags.HasFlag(FileAttributes.Directory)!=folder || !folder && info.Links!=1)throw new IOException();
        return new(info.Volume,((ulong)info.IndexHigh<<32)|info.IndexLow);
    }
}
