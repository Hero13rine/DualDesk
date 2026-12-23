namespace Devices;

public sealed partial class Link
{
    // Use exclusive renames within the chosen parent. Record what
    // this operation made, so cancellation never recursively erases other data.
    internal sealed class GroupReceive:IDisposable
    {
        readonly string parent,stage,name,profile,token=Guid.NewGuid().ToString("N");
        PendingGroup? receipt;
        readonly DropGrant? grant;
        readonly LocalEntry parentId;
        readonly Dictionary<string,LocalEntry> folders=new(StringComparer.Ordinal);
        readonly List<(string Path,LocalEntry Id,bool Folder)> created=new();
        string source="";
        bool moved,closed,separate;
        internal bool Partial {get;private set;}
        internal bool WrapperLeft {get;private set;}

        internal GroupReceive(string folder,string name,string profile,DropGrant? grant=null)
        {
            this.grant=grant;
            parent=LocalEntry.Canonical(folder);
            if(!UsableFolder(parent) || !PlainName(name))throw new IOException();
            this.name=name;
            parentId=LocalEntry.Inspect(parent,true);
            this.profile=profile;
            stage=TransferRecords.Temp(parent,token);
        }

        void CheckParent()
        {
            if(!UsableFolder(parent) || LocalEntry.Inspect(parent,true)!=parentId)throw new IOException();
        }
        void Track(string path,bool folder)
        {
            var id=LocalEntry.Inspect(path,folder);
            if(id.Volume!=parentId.Volume)throw new IOException();
            created.Add((path,id,folder));
            if(folder)folders.Add(path,id);
        }

        void CreateFolder(string path)
        {
            LocalEntry.CreateFolder(path);
            Track(path,true);
            receipt?.Folder(path,folders[path]);
        }

        internal void Expand(FileStream input,int count,CancellationToken ct)
        {
            ObjectDisposedException.ThrowIf(closed,this);
            ct.ThrowIfCancellationRequested();
            var entries=FileGroup.ReadIndex(input,count,out int roots);
            string expected=roots==1 ? entries[0].Name : $"收到的文件（{roots} 项）";
            if(expected!=name)throw new IOException();
            CheckParent();
            CreateFolder(stage);
            receipt=new PendingGroup(profile,parentId,stage,folders[stage],token,grant);
            string baseDir=stage;
            if(roots>1){
                separate=grant?.Pointer==true;
                baseDir=Path.Combine(stage,"items");
                CreateFolder(baseDir);
            }
            byte[] buffer=new byte[65536];
            foreach(var item in entries){
                ct.ThrowIfCancellationRequested();
                string path=Path.Combine(baseDir,item.Name.Replace('/',Path.DirectorySeparatorChar));
                string folder=Path.GetDirectoryName(path)!;
                if(!folders.TryGetValue(folder,out var id) || LocalEntry.Inspect(folder,true)!=id)
                    throw new IOException();
                if(item.Length==-1)CreateFolder(path);
                else{
                    using var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536);
                    Track(path,false);
                    var idWritten=LocalEntry.OpenFile(file.SafeFileHandle);
                    if(idWritten!=created[^1].Id)throw new IOException();
                    using var hash=receipt.Hash(path);
                    FileGroup.Copy(input,file,item.Length,buffer,ct,hash);
                    file.Flush();
                    receipt.Save(idWritten,item.Length,hash);
                }
            }
            if(input.Position!=input.Length)throw new IOException();
            source=roots==1 ? Path.Combine(stage,name) : baseDir;
        }

        // Only pointer drops deliver the individual selections. Keep all
        // roots staged until the entire manifest and content have verified.
        string DeliverItems()
        {
            var plan=new List<(string From,string To,LocalEntry Id,bool Folder)>();
            var reserved=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var (path,id,folder) in created){
                if(Path.GetDirectoryName(path)!=source)continue;
                string leaf=Path.GetFileName(path);
                string stem=folder?leaf:Path.GetFileNameWithoutExtension(leaf);
                string suffix=folder?"":Path.GetExtension(leaf);
                for(int i=0;;i++){
                    string candidate=i==0?leaf:stem+$" ({i})"+suffix;
                    if(i>=1000 || !PlainName(candidate))throw new IOException();
                    string target=Path.Combine(parent,candidate);
                    if(Path.Exists(target) || !reserved.Add(candidate.Normalize()))continue;
                    plan.Add((path,target,id,folder));
                    break;
                }
            }
            static void Move(string from,string to,LocalEntry id,bool folder){
                if(LocalEntry.Inspect(from,folder)!=id)throw new IOException();
                if(folder)LocalEntry.MoveFolder(from,to);
                else File.Move(from,to,false);
            }
            int count=0;
            try{
                foreach(var item in plan){
                    CheckParent();
                    if(LocalEntry.Inspect(source,true)!=folders[source])throw new IOException();
                    Move(item.From,item.To,item.Id,item.Folder);
                    count++;
                }
            }catch{
                // The OS cannot rename multiple roots atomically. Never
                // delete an ambiguous or replaced item in the destination.
                while(count>0){
                    var item=plan[--count];
                    try{
                        CheckParent();
                        if(LocalEntry.Inspect(source,true)!=folders[source])throw new IOException();
                        Move(item.To,item.From,item.Id,item.Folder);
                    }catch(Exception e)when(GroupError(e)){Partial=true;}
                }
                throw;
            }
            moved=true;
            Dispose();
            return $"{count} 项";
        }

        internal string Commit()
        {
            CheckParent();
            if(source=="" || closed || moved || LocalEntry.Inspect(source,true)!=folders[source])throw new IOException();
            if(separate)return DeliverItems();
            for(int i=0;i<1000;i++){
                string leaf=i==0 ? name : name+$" ({i})";
                if(!PlainName(leaf))break;
                string target=Path.Combine(parent,leaf);
                if(Directory.Exists(target) || File.Exists(target))continue;
                LocalEntry.MoveFolder(source,target);
                moved=true;
                // Observers can inspect the destination synchronously as soon
                // as completion is published. Retire the wrapper first.
                Dispose();
                return leaf;
            }
            throw new IOException();
        }

        public void Dispose()
        {
            if(closed)return;
            closed=true;
            WrapperLeft=moved;
            // After rename all the children belong to the final directory.
            // Only the original wrapper itself is still ours.
            for(int i=moved ? (separate?1:0) : created.Count-1;i>=0;i--){
                var (path,id,folder)=created[i];
                try{
                    CheckParent();
                    if(LocalEntry.Inspect(path,folder)!=id)continue;
                    if(path==stage)receipt?.ClearMark();
                    if(folder)Directory.Delete(path);
                    else File.Delete(path);
                    if(path==stage)WrapperLeft=false;
                }catch(Exception e)when(GroupError(e)){}
            }
            try{receipt?.Close();}
            catch(IOException)when(moved){WrapperLeft=true;}
        }
    }
}
