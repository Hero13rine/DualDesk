namespace Devices;

public sealed partial class Link
{
    // Inspect only exact names from private records. Directories approved for
    // group deliveries are independent of those approved for individual files.
    internal static class TransferRecords
    {
        internal static string Temp(string folder,string token)=>Path.Combine(folder,".dualdesk-"+token+".part");
        static string Prefix(bool group)=>group?"group-":"transfer-";
        internal static string PathFor(string dir,string token,bool group)=>Path.Combine(dir,Prefix(group)+token+".pending");

        internal static FileStream Create(string path){
            var options=new FileStreamOptions{Mode=FileMode.CreateNew,Access=FileAccess.ReadWrite,Share=FileShare.None};
            if(!OperatingSystem.IsWindows())options.UnixCreateMode=UnixFileMode.UserRead|UnixFileMode.UserWrite;
            return new(path,options);
        }

        internal static void Drop(string path,LocalEntry owner)
        {
            try{if(owner!=default && LocalEntry.Inspect(path,false)==owner)File.Delete(path);}
            catch(Exception e)when(GroupError(e)){}
        }

        // True requests another attempt after an I/O conflict. Missing or
        // insufficient evidence is retained without treating it as success.
        internal static bool Reclaim(string record,string token,bool group,Func<LocalEntry,string?> approved,Func<bool> allowed)
        {
            try{
                var id=LocalEntry.Inspect(record,false);
                using(var claim=new FileStream(record,FileMode.Open,FileAccess.Read,FileShare.None)){
                    if(LocalEntry.OpenFile(claim.SafeFileHandle)!=id)return false;
                    bool done=group ? PendingGroup.Remove(claim,token,approved,allowed)
                        : PendingFile.Remove(claim,token,approved,allowed);
                    if(!done)return false;
                }
                Drop(record,id);
            }catch(IOException){return true;}
            catch(Exception e)when(GroupError(e)){}
            return false;
        }

        internal static bool Recover(string profile,string[] choices,Func<bool> allowed,bool group=false)
        {
            bool busy=false;
            var folders=new Dictionary<LocalEntry,string>();
            bool prepared=false;
            string? Approved(LocalEntry id){
                if(!prepared){
                    foreach(var option in choices){
                        try{
                            var parent=LocalEntry.Canonical(option);
                            if(UsableFolder(parent))folders[LocalEntry.Inspect(parent,true)]=parent;
                        }catch(Exception e)when(GroupError(e)){}
                    }
                    prepared=true;
                }
                return folders.GetValueOrDefault(id);
            }
            string prefix=Prefix(group);
            try{
                foreach(string record in Directory.EnumerateFiles(profile,prefix+"*.pending")){
                    if(!allowed())return false;
                    string leaf=Path.GetFileName(record);
                    if(leaf.Length!=prefix.Length+32+".pending".Length ||
                       !Guid.TryParseExact(leaf.AsSpan(prefix.Length,32),"N",out var token) ||
                       PathFor(profile,token.ToString("N"),group)!=record)continue;
                    busy|=Reclaim(record,token.ToString("N"),group,Approved,allowed);
                }
            }catch(Exception e)when(GroupError(e)){}
            return busy;
        }
    }

    void RecoverFiles()
    {
        RecoverFiles(null,false);
        RecoverFiles(null,true);
        RecoverDrops();
    }

    void RecoverFiles(string? selected,bool group=false)
    {
        if(!LocalEntry.Supported || suspended.Count!=0)return;
        string peer=online;
        string? Destination(Peer p)=>p.Grants?.Contains(ReceiveFile)==true ? (group?p.GroupFolder:p.ReceiveFolder) : null;
        string[] folders=selected!=null ? [selected] : registry.Peers.Select(Destination).OfType<string>().Distinct().ToArray();
        if(folders.Length==0)return;
        var profile=Path.GetDirectoryName(file)!;
        bool Allowed(){
            lock(gate)return !lifetime.IsCancellationRequested && suspended.Count==0 &&
                (selected!=null
                    ? registry.Peers.Any(p=>p.Id==peer && p.Grants?.Contains(ReceiveFile)==true)
                    : folders.All(dir=>registry.Peers.Any(p=>Destination(p)==dir)));
        }
        _=Task.Run(async ()=>{
            // Handles can outlive the exit notification briefly on Windows.
            // Only retry startup cleanup. Recheck consent and evidence each time.
            for(int attempt=0;attempt<3 && Allowed();attempt++){
                if(attempt>0)await Task.Delay(attempt==1?100:500);
                if(!Allowed())return;
                if(!TransferRecords.Recover(profile,folders,Allowed,group) || selected!=null)return;
            }
        });
    }
}
