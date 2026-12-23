using System.Buffers.Binary;
using System.Text;
using System.Text.Json;

namespace Devices;

public sealed partial class Link
{
    // A directory is encoded with length -1. The index is bounded and fully
    // validated before any file is created. It never carries an absolute path.
    internal sealed record GroupEntry(string Name,long Length);
    internal sealed class FileGroup
    {
        internal const int MaxRoots=128,MaxIndex=2*1024*1024;
        internal const int MaxDepth=24,MaxEntries=4096;
        internal const long MaxPayload=256L*1024*1024;
        internal const long MaxWire=MaxPayload+MaxIndex+4;
        sealed record Source(string Path,LocalEntry Id,long Stamp,GroupEntry Item);
        readonly List<Source> sources=new();
        byte[] index=[];
        internal string Name {get;private set;}="";
        internal long Length {get;private set;}
        internal long PayloadLength=>Length-index.Length-4;
        internal int Count=>sources.Count;

        static bool Component(string? name)=>name!=null && PlainName(name) && Encoding.UTF8.GetByteCount(name)<=240 &&
            !name.EndsWith(".app",StringComparison.OrdinalIgnoreCase) &&
            !name.EndsWith(".lnk",StringComparison.OrdinalIgnoreCase) &&
            !name.EndsWith(".url",StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("Startup",StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("LaunchAgents",StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("LaunchDaemons",StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase) &&
            !name.Equals("Thumbs.db",StringComparison.OrdinalIgnoreCase);

        internal static int Validate(GroupEntry[] items,long bytes)
        {
            if(items.Length is 0 or >MaxEntries || bytes is <0 or >MaxPayload)throw new IOException();
            var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var folders=new HashSet<string>(StringComparer.Ordinal);
            int roots=0;
            foreach(var item in items){
                if(item?.Name is not {Length:>0 and <=640} name || item.Length< -1 ||
                    !names.Add(name.Normalize(NormalizationForm.FormC)))throw new IOException();
                var parts=name.Split('/');
                if(parts.Length>MaxDepth || !parts.All(Component))throw new IOException();
                if(parts.Length==1)roots++;
                else if(!folders.Contains(name[..name.LastIndexOf('/')]))throw new IOException();
                if(item.Length<0)folders.Add(name);
                else if((bytes-=item.Length)<0)throw new IOException();
            }
            if(roots is 0 or >MaxRoots || bytes!=0 || roots==1 && items[0].Length!=-1)throw new IOException();
            return roots;
        }

        internal static FileGroup Scan(byte[] selection,CancellationToken ct)
        {
            if(selection.Length is 0 or >524288)throw new IOException();
            var paths=JsonSerializer.Deserialize<string[]>(selection);
            if(paths==null || paths.Length is 0 or >MaxRoots)throw new IOException();
            var group=new FileGroup();
            var visited=new HashSet<LocalEntry>();
            void Add(string path,string relative,int depth,uint? device){
                ct.ThrowIfCancellationRequested();
                if(depth>MaxDepth || relative.Length>640 || group.Count>=MaxEntries ||
                    !Component(Path.GetFileName(path)))throw new IOException();
                var attr=File.GetAttributes(path);
                if((attr&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System|FileAttributes.Hidden))!=0)
                    throw new IOException();
                bool directory=attr.HasFlag(FileAttributes.Directory);
                var id=LocalEntry.Inspect(path,directory);
                if(device!=null && id.Volume!=device || !visited.Add(id))throw new IOException();
                long stamp=File.GetLastWriteTimeUtc(path).Ticks;
                long size=directory ? -1 : new FileInfo(path).Length;
                if(!directory && (size<0 || size>MaxPayload-group.Length))throw new IOException();
                if(!directory)group.Length+=size;
                group.sources.Add(new(path,id,stamp,new(relative,size)));
                if(!directory)return;
                foreach(string file in Directory.EnumerateFileSystemEntries(path)){
                    string leaf=Path.GetFileName(file);
                    // Finder and Explorer may generate these local display caches.
                    if(leaf==".DS_Store" || leaf.Equals("Thumbs.db",StringComparison.OrdinalIgnoreCase) ||
                        leaf.Equals("desktop.ini",StringComparison.OrdinalIgnoreCase)){
                        if((File.GetAttributes(file)&(FileAttributes.ReparsePoint|FileAttributes.Directory))!=0)throw new IOException();
                        continue;
                    }
                    Add(file,relative+"/"+leaf,depth+1,id.Volume);
                }
            }
            foreach(var candidate in paths){
                if(string.IsNullOrWhiteSpace(candidate))throw new IOException();
                string path=LocalEntry.Canonical(candidate);
                if(Path.GetDirectoryName(path) is not {} folder || !UsableFolder(folder))throw new IOException();
                Add(path,Path.GetFileName(path),1,null);
            }
            var entries=group.sources.Select(s=>s.Item).ToArray();
            int roots=Validate(entries,group.Length);
            group.index=JsonSerializer.SerializeToUtf8Bytes(entries);
            if(group.index.Length>MaxIndex)throw new IOException();
            group.Length+=group.index.Length+4;
            group.Name=roots==1 ? entries[0].Name : $"收到的文件（{roots} 项）";
            return group;
        }

        internal static FileStream Scratch()
        {
            var opts=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.ReadWrite,Share=FileShare.None,
                Options=FileOptions.SequentialScan|(OperatingSystem.IsMacOS()?FileOptions.None:FileOptions.DeleteOnClose),BufferSize=65536};
            if(!OperatingSystem.IsWindows())opts.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            string file=Path.Combine(Path.GetTempPath(),"DualDeskGroup-"+Guid.NewGuid().ToString("N")+".part");
            var stream=new FileStream(file,opts);
            // macOS can keep an unlinked descriptor alive for this process.
            // A killed process runs no managed Dispose or finalizer.
            if(OperatingSystem.IsMacOS()){
                try{
                    if(LocalEntry.OpenFile(stream.SafeFileHandle)!=LocalEntry.Inspect(file,false))throw new IOException();
                    File.Delete(file);
                }catch{stream.Dispose();throw;}
            }
            return stream;
        }

        internal static void Copy(Stream src,Stream dest,long remaining,byte[] buffer,CancellationToken ct,
            System.Security.Cryptography.IncrementalHash? hash=null)
        {
            while(remaining>0){
                ct.ThrowIfCancellationRequested();
                int length=(int)Math.Min(remaining,buffer.Length);
                src.ReadExactly(buffer.AsSpan(0,length));
                dest.Write(buffer,0,length);
                hash?.AppendData(buffer,0,length);
                remaining-=length;
            }
        }

        static void Verify(Source source)
        {
            if(LocalEntry.Inspect(source.Path,source.Item.Length<0)!=source.Id ||
                File.GetLastWriteTimeUtc(source.Path).Ticks!=source.Stamp ||
                (File.GetAttributes(source.Path)&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.Hidden|FileAttributes.System))!=0)
                throw new IOException();
        }

        // No user file is opened for content until there is an accepted request.
        internal FileStream Pack(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var temp=Scratch();
            try{
                Span<byte> n=stackalloc byte[4];
                BinaryPrimitives.WriteInt32LittleEndian(n,index.Length);
                temp.Write(n);
                temp.Write(index);
                var buffer=new byte[65536];
                foreach(var source in sources){
                    ct.ThrowIfCancellationRequested();
                    Verify(source);
                    if(source.Item.Length<0)continue;
                    using var file=source.Id.Read(source.Path);
                    if(!file.CanSeek || file.Length!=source.Item.Length)throw new IOException();
                    Copy(file,temp,source.Item.Length,buffer,ct);
                    if(file.Length!=source.Item.Length)throw new IOException();
                    Verify(source);
                }
                if(temp.Length!=Length)throw new IOException();
                temp.Position=0;
                return temp;
            }catch{temp.Dispose();throw;}
        }

        internal static GroupEntry[] ReadIndex(Stream input,int count,out int roots)
        {
            input.Position=0;
            Span<byte> prefix=stackalloc byte[4];
            input.ReadExactly(prefix);
            int length=BinaryPrimitives.ReadInt32LittleEndian(prefix);
            if(length is <1 or >MaxIndex || length>input.Length-4)throw new IOException();
            byte[] bytes=new byte[length];
            input.ReadExactly(bytes);
            var entries=JsonSerializer.Deserialize<GroupEntry[]>(bytes);
            if(entries==null || entries.Length!=count)throw new IOException();
            roots=Validate(entries,input.Length-input.Position);
            return entries;
        }
    }
}
