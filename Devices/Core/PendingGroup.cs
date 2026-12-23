using System.Security.Cryptography;
using System.Text;

namespace Devices;

public sealed partial class Link
{
    // Persist only object identities, lengths and salted digests. A name,
    // file body, address or device identifier never goes into this journal.
    internal sealed class PendingGroup
    {
        const int Version=1,Digest=32,Header=4+3*12+Digest,Row=12+8+Digest;
        readonly string stage,record;
        readonly FileStream claim;
        readonly LocalEntry claimId,guardId;
        readonly byte[] salt=RandomNumberGenerator.GetBytes(Digest);
        static string Guard(string stage)=>Path.Combine(stage,".owner");
        static void Write(BinaryWriter writer,LocalEntry id){writer.Write(id.Volume);writer.Write(id.Number);}
        static LocalEntry Read(BinaryReader reader)=>new(reader.ReadUInt32(),reader.ReadUInt64());

        internal PendingGroup(string profile,LocalEntry parent,string stage,LocalEntry root,string token,DropGrant? grant=null)
        {
            this.stage=stage;
            if(grant?.Group==false)throw new IOException();
            record=grant?.Record(profile,token,Path.GetDirectoryName(stage)!,parent) ?? TransferRecords.PathFor(profile,token,true);
            claim=TransferRecords.Create(record);
            try{
                claimId=LocalEntry.OpenFile(claim.SafeFileHandle);
                using(var marker=TransferRecords.Create(Guard(stage))){
                    guardId=LocalEntry.OpenFile(marker.SafeFileHandle);
                    marker.Write(salt);
                }
                using var writer=new BinaryWriter(claim,Encoding.UTF8,true);
                writer.Write(Version);
                Write(writer,parent);
                Write(writer,root);
                Write(writer,guardId);
                writer.Write(salt);
            }catch{
                TransferRecords.Drop(Guard(stage),guardId);
                Close();
                throw;
            }
        }

        static IncrementalHash Start(string stage,string path,byte[] salt)
        {
            string name=Path.GetRelativePath(stage,path).Normalize(NormalizationForm.FormC);
            var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            hash.AppendData(salt);
            hash.AppendData(Encoding.UTF8.GetBytes(name+"\0"));
            return hash;
        }
        internal IncrementalHash Hash(string path)=>Start(stage,path,salt);

        internal void Folder(string path,LocalEntry id)
        {
            using var hash=Hash(path);
            Save(id,-1,hash);
        }

        // Each row becomes visible only after the corresponding entry is
        // complete. A missing or truncated row disqualifies the whole tree.
        internal void Save(LocalEntry id,long length,IncrementalHash hash)
        {
            using var writer=new BinaryWriter(claim,Encoding.UTF8,true);
            Write(writer,id);
            writer.Write(length);
            writer.Write(hash.GetHashAndReset());
        }
        internal void ClearMark()=>TransferRecords.Drop(Guard(stage),guardId);
        internal void Close()
        {
            claim.Dispose();
            TransferRecords.Drop(record,claimId);
        }

        static bool Marked(string path,LocalEntry guard,byte[] salt)
        {
            if(LocalEntry.Inspect(path,false)!=guard)return false;
            using var file=guard.Read(path);
            if(file.Length!=Digest)return false;
            Span<byte> bytes=stackalloc byte[Digest];
            file.ReadExactly(bytes);
            return bytes.SequenceEqual(salt);
        }

        // No recursive delete. Inspect the entire tree before removing any
        // child. A changed, missing or extra entry preserves the whole batch.
        internal static bool Remove(FileStream claim,string token,Func<LocalEntry,string?> approved,Func<bool> allowed)
        {
            long bytes=claim.Length-Header;
            if(bytes<0 || bytes%Row!=0 || bytes>(FileGroup.MaxEntries+1)*Row)return false;
            using var reader=new BinaryReader(claim,Encoding.UTF8,true);
            if(reader.ReadInt32()!=Version)return false;
            var parent=Read(reader);
            var root=Read(reader);
            var guard=Read(reader);
            var salt=reader.ReadBytes(Digest);
            if(salt.Length!=Digest || parent.Volume!=root.Volume || guard.Volume!=root.Volume ||
               approved(parent) is not {} folder || !allowed())return false;
            string stage=TransferRecords.Temp(folder,token);
            string marker=Guard(stage);
            bool Owned()=>allowed() && UsableFolder(folder) && LocalEntry.Inspect(folder,true)==parent &&
                LocalEntry.Inspect(stage,true)==root;
            if(!Owned() || !Marked(marker,guard,salt))return false;

            var expected=new Dictionary<LocalEntry,(long Length,byte[] Digest)>();
            long total=0;
            for(int index=0;index<bytes/Row;index++){
                var id=Read(reader);
                long length=reader.ReadInt64();
                if(id.Volume!=root.Volume || length is < -1 or >FileGroup.MaxWire ||
                   (total+=Math.Max(length,0))>FileGroup.MaxWire || id==guard || id==root ||
                   !expected.TryAdd(id,(length,reader.ReadBytes(Digest))))return false;
            }

            var folders=new Dictionary<string,LocalEntry>(StringComparer.Ordinal){[stage]=root};
            bool ParentsMatch(string path){
                for(string? p=Path.GetDirectoryName(path);p!=null;p=Path.GetDirectoryName(p)){
                    if(!folders.TryGetValue(p,out var id) || LocalEntry.Inspect(p,true)!=id)return false;
                    if(p==stage)return Owned();
                }
                return false;
            }
            var verified=new List<(string Path,LocalEntry Id,bool Folder,long Stamp)>();
            var buffer=new byte[65536];
            bool Visit(string directory,int depth){
                if(depth>FileGroup.MaxDepth+1 || !allowed() ||
                   LocalEntry.Inspect(directory,true)!=folders[directory])return false;
                foreach(string path in Directory.EnumerateFileSystemEntries(directory)){
                    if(path==marker)continue;
                    if(!allowed() || expected.Count==0)return false;
                    bool isFolder=(File.GetAttributes(path)&FileAttributes.Directory)!=0;
                    var id=LocalEntry.Inspect(path,isFolder);
                    if(!expected.Remove(id,out var item) || isFolder!=(item.Length==-1))return false;
                    long stamp=File.GetLastWriteTimeUtc(path).Ticks;
                    using var hash=Start(stage,path,salt);
                    if(!isFolder){
                        using var input=id.Read(path);
                        if(input.Length!=item.Length)return false;
                        for(long left=item.Length;left>0;){
                            if(!allowed())return false;
                            int take=(int)Math.Min(left,buffer.Length);
                            input.ReadExactly(buffer.AsSpan(0,take));
                            hash.AppendData(buffer,0,take);
                            left-=take;
                        }
                    }
                    if(!hash.GetHashAndReset().AsSpan().SequenceEqual(item.Digest))return false;
                    verified.Add((path,id,isFolder,stamp));
                    if(isFolder){
                        if(!folders.TryAdd(path,id) || !Visit(path,depth+1))return false;
                    }
                }
                return true;
            }
            if(!Visit(stage,0) || expected.Count!=0 || !Owned() || !Marked(marker,guard,salt))return false;
            for(int i=verified.Count-1;i>=0;i--){
                var (path,id,isFolder,stamp)=verified[i];
                if(!allowed() || !ParentsMatch(path) || LocalEntry.Inspect(path,isFolder)!=id)return false;
                if(isFolder)Directory.Delete(path);
                else{
                    if(File.GetLastWriteTimeUtc(path).Ticks!=stamp)return false;
                    File.Delete(path);
                }
            }
            if(!Owned() || !Marked(marker,guard,salt))return false;
            File.Delete(marker);
            Directory.Delete(stage);
            return true;
        }
    }
}
