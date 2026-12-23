using System.Security.Cryptography;
using System.Text.Json;

namespace Devices;

public sealed partial class Link
{
    // Drag destinations are independent of ordinary and clipboard transfers.
    // Keep paths and peer identities out of the journal. One salted tag binds
    // the operation to its grant and a second tag binds its original location.
    internal sealed record DropGrant(string Device,string Epoch,DragFolder Root,bool Direct,bool Group)
    {
        internal static DropGrant? For(Peer peer,bool direct,bool group)
        {
            if(peer.DropAtPointer && direct && !string.IsNullOrEmpty(peer.Id) && !string.IsNullOrEmpty(peer.Epoch) &&
               peer.Grants?.Contains(ReceiveFile)==true && (!group || peer.DragReceiveGroups))
                return new(peer.Id,peer.Epoch,new("",0,0),true,group);
            if(peer.DragFolder is not {} root || string.IsNullOrEmpty(root.Path) || root.Number==0 ||
               string.IsNullOrEmpty(peer.Id) || string.IsNullOrEmpty(peer.Epoch) ||
               peer.Grants?.Contains(ReceiveFile)!=true || direct && !peer.DragDirect ||
               group && !peer.DragReceiveGroups)return null;
            return new(peer.Id,peer.Epoch,root,direct,group);
        }
        internal bool Pointer=>Root.Path=="";
        string Prefix=>Pointer ? Group?"drop-gp-":"drop-fp-" : Group ? Direct?"drop-gw-":"drop-gc-" : Direct?"drop-fw-":"drop-fc-";
        static string Tag<T>(T value)=>Convert.ToHexString(SHA256.HashData(
            JsonSerializer.SerializeToUtf8Bytes(value)).AsSpan(0,16));
        string Owner(string token,LocalEntry parent)=>Tag(new{token,Device,Epoch,Root,Direct,Group,parent});
        internal string Record(string profile,string token,string folder,LocalEntry parent)=>Path.Combine(profile,
            Prefix+token+"-"+Owner(token,parent)+"-"+Tag(new{token,folder})+".pending");

        internal bool Recover(string profile,Func<bool> allowed,DragFolder? selected=null)
        {
            bool busy=false;
            try{
                foreach(string record in Directory.EnumerateFiles(profile,Prefix+"*.pending")){
                    if(!allowed())return false;
                    string leaf=Path.GetFileName(record);
                    if(leaf.Length!=Prefix.Length+32+1+32+1+32+".pending".Length ||
                       !Guid.TryParseExact(leaf.AsSpan(Prefix.Length,32),"N",out var operation))continue;
                    string token=operation.ToString("N");
                    bool Active()=>allowed() && (Pointer || OpenFolder(Root.Path)==Root);
                    string? Resolve(LocalEntry parent){
                        // Validate the recorded parent against the grant before
                        // asking the operating system for its current location.
                        if(!Pointer && parent.Volume!=Root.Volume ||
                           !leaf.StartsWith(Prefix+token+"-"+Owner(token,parent)+"-",StringComparison.Ordinal) ||
                           !Active())return null;
                        string path;
                        if(selected!=null)path=selected.Path;
                        else if(Pointer)path=parent.DirectoryPath(profile);
                        else if(parent.Number==Root.Number)path=Root.Path;
                        else if(Direct)path=parent.DirectoryPath(Root.Path);
                        else return null;
                        // A moved folder can still have the right file ID.
                        // Check the name tag before inspecting any candidate.
                        if(Record(profile,token,path,parent)!=record || !Direct && path!=Root.Path)return null;
                        var match=Pointer?OpenFolder(path):CheckDrop(Root,path);
                        return match.Volume==parent.Volume && match.Number==parent.Number &&
                            (selected==null || selected==match) ? match.Path:null;
                    }
                    busy|=TransferRecords.Reclaim(record,token,Group,Resolve,Active);
                }
            }catch(Exception e)when(GroupError(e)){}
            return busy;
        }
    }

    DropGrant? ReceivingGrant(Job item,string folder,bool group)
    {
        if(!item.Drag){
            RecoverFiles(folder,group);
            return null;
        }
        CheckDragTarget(item);
        if(item.DropLocation is not {} destination || destination.Path!=LocalEntry.Canonical(folder) ||
           DropGrant.For(Current,item.WindowDrop,group) is not {} permit)throw new IOException();
        // If directory lookup by ID is unavailable, the next confirmed drop
        // in that exact folder supplies a fresh candidate with no tree scan.
        RecoverDrops(permit,destination);
        return permit;
    }

    void RecoverDrops(DropGrant? current=null,DragFolder? selected=null)
    {
        if(!LocalEntry.Supported || suspended.Count!=0)return;
        var permits=new List<DropGrant>();
        if(current!=null)permits.Add(current);
        else foreach(var peer in registry.Peers)
            foreach(bool direct in new[]{false,true})
                foreach(bool group in new[]{false,true})
                    if(DropGrant.For(peer,direct,group) is {} permit)permits.Add(permit);
        if(permits.Count==0)return;
        var profile=Path.GetDirectoryName(file)!;
        _=Task.Run(async ()=>{
            foreach(var permit in permits){
                bool Allowed(){
                    lock(gate)return !lifetime.IsCancellationRequested && suspended.Count==0 &&
                        registry.Peers.Any(p=>p.Id==permit.Device && DropGrant.For(p,permit.Direct,permit.Group)==permit);
                }
                for(int n=0;n<3 && Allowed();n++){
                    if(n!=0)await Task.Delay(n==1?100:500);
                    if(!Allowed() || !permit.Recover(profile,Allowed,selected) || selected!=null)break;
                }
            }
        });
    }
}
