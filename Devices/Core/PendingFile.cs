using System.Security.Cryptography;
using System.Text.Json;

namespace Devices;

public sealed partial class Link
{
    // The receipt never contains a user path, file name, file bytes or peer ID.
    // A process must own both this receipt and the exact partial object.
    internal sealed class PendingFile
    {
        const int Header=32;
        sealed record Receipt(int Version,LocalEntry Parent,LocalEntry Entry,long Length,byte[] Mark);
        readonly string folder,temp,record;
        readonly byte[] first=new byte[Header];
        readonly Receipt proof;
        readonly FileStream claim;
        readonly LocalEntry claimId;
        bool moving,moved;
        long received;
        internal FileStream Stream {get;}
        internal PendingFile(string profile,string directory,long length,DropGrant? grant=null)
        {
            if(length is <0 or >MaxFile)throw new IOException();
            folder=LocalEntry.Canonical(directory);
            if(!UsableFolder(folder))throw new IOException();
            var parent=LocalEntry.Inspect(folder,true);
            var token=Guid.NewGuid().ToString("N");
            if(grant?.Group==true)throw new IOException();
            record=grant?.Record(profile,token,folder,parent) ?? TransferRecords.PathFor(profile,token,false);
            temp=TransferRecords.Temp(folder,token);
            claim=TransferRecords.Create(record);
            try{
                claimId=LocalEntry.OpenFile(claim.SafeFileHandle);
                Stream=TransferRecords.Create(temp);
                var id=LocalEntry.OpenFile(Stream.SafeFileHandle);
                if(id.Volume!=parent.Volume)throw new IOException();
                proof=new(1,parent,id,length,RandomNumberGenerator.GetBytes(Header));
                Stream.Write(proof.Mark);
                Stream.Flush();
                JsonSerializer.Serialize(claim,proof);
                claim.Flush(true);
            }catch{
                Stream?.Dispose();
                if(proof!=null)TryRemove(folder,temp,proof,proof.Mark);
                claim.Dispose();
                TransferRecords.Drop(record,claimId);
                throw;
            }
        }

        // Withhold at most 32 original bytes. A partial starts with a random
        // marker until the digest and byte count for the whole file agree.
        internal void Append(ReadOnlySpan<byte> block)
        {
            if(moving || block.Length>proof.Length-received)throw new IOException();
            int take=received<Header ? Math.Min(Header-(int)received,block.Length):0;
            if(take>0)block[..take].CopyTo(first.AsSpan((int)received));
            Stream.Write(block[take..]);
            received+=block.Length;
        }

        static bool Same(string parent,string path,Receipt owner)=>
            UsableFolder(parent) && LocalEntry.Inspect(parent,true)==owner.Parent &&
            LocalEntry.Inspect(path,false)==owner.Entry;

        internal void Commit(string target)
        {
            if(moving || received!=proof.Length || Stream.Length!=Math.Max(Header,received) ||
               LocalEntry.Canonical(Path.GetDirectoryName(target)!)!=folder)throw new IOException();
            Stream.Position=0;
            Span<byte> bytes=stackalloc byte[Header];
            Stream.ReadExactly(bytes);
            if(!bytes.SequenceEqual(proof.Mark))throw new IOException();
            moving=true;
            Stream.Position=0;
            Stream.Write(first.AsSpan(0,(int)Math.Min(received,Header)));
            if(received<Header)Stream.SetLength(received);
            Stream.Flush(true);
            Stream.Dispose();
            if(!Same(folder,temp,proof))throw new IOException();
            File.Move(temp,target,false);
            moved=true;
        }

        static bool TryRemove(string folder,string path,Receipt owner,ReadOnlySpan<byte> prefix,Func<bool>? allowed=null)
        {
            try{
                if(!Same(folder,path,owner))return false;
                using(var file=owner.Entry.Read(path)){
                    if(file.Length<prefix.Length || file.Length>Math.Max(owner.Length,Header))return false;
                    Span<byte> bytes=stackalloc byte[prefix.Length];
                    file.ReadExactly(bytes);
                    if(!bytes.SequenceEqual(prefix))return false;
                }
                if(!Same(folder,path,owner) || allowed?.Invoke()==false)return false;
                File.Delete(path);
                return true;
            }catch(Exception e)when(GroupError(e)){return false;}
        }

        internal bool Finish()
        {
            bool done=false;
            try{
                Stream.Dispose();
                done=moved || TryRemove(folder,temp,proof,moving ? first.AsSpan(0,(int)Math.Min(received,Header)):proof.Mark);
                return done;
            }catch(Exception e)when(GroupError(e)){return false;}
            finally{
                claim.Dispose();
                if(done)TransferRecords.Drop(record,claimId);
            }
        }

        internal static bool Remove(FileStream claim,string token,Func<LocalEntry,string?> approved,Func<bool> allowed)
        {
            if(claim.Length is 0 or >512)return false;
            var owner=JsonSerializer.Deserialize<Receipt>(claim);
            if(owner is not {Version:1,Mark.Length:Header,Length:>=0 and <=MaxFile} ||
               owner.Entry.Volume!=owner.Parent.Volume || approved(owner.Parent) is not {} folder ||
               !allowed())return false;
            string path=TransferRecords.Temp(folder,token);
            if(TryRemove(folder,path,owner,owner.Mark,allowed))return true;
            if(File.Exists(path))throw new IOException();
            return false;
        }
    }
}
