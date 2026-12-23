using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Devices;

// Local UI only. Never include these paths in the peer protocol.
public sealed record ReceiveFolders(string Token,string? Single,string? Group,string Notice="");
public sealed record FileView(string Token,string Name,long Length,long Offset,string Phase,int Entries=0,
    long BytesPerSecond=0,bool Waiting=false)
{
    public long SecondsLeft=>BytesPerSecond>0 && !Waiting && Offset<Length
        ? (Length-Offset+BytesPerSecond-1)/BytesPerSecond : 0;
    public string ProgressText=>FileMeter.Progress(this);
}
public sealed partial class Link
{
    const long MaxFile=64L*1024*1024;
    const int BlockSize=65536;
    sealed record FileHeader(string Token,string Phase,string Name="",long Length=0,long Offset=0,string Digest="",
        [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        string? Reference=null,int KiB=0,int Entries=0);
    sealed class Job(FileView view)
    {
        public FileView View=view;
        public readonly FileMeter Meter=new();
        public string Path="", Temp="";
        public PendingFile? Pending;
        public bool Drag,WindowDrop;
        public DragFolder? DropLocation;
        public long Stamp;
        public LocalEntry? Identity;
        public string? Reference;
        public long Created;
        public TaskCompletionSource<bool>? SystemPaste;
        public string? PasteOwner;
        // A cancelled operation can still be draining the announced block.
        // Keep storage owned by this job until that asynchronous I/O ends.
        public byte[]? Buffer;
        public FileStream? Stream;
        public FileGroup? Group;
        public GroupReceive? GroupTarget;
        public CancellationTokenSource? Worker;
        public readonly IncrementalHash Hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public string Digest="";
        public long Contact=Now;
    }
    Job? job;
    bool canFiles;
    string interruptedFilePeer="", fileMessage="", lastFile="", lastResult="";
    int FileOffer => inputVersion<10 || role=="" ? 0 : job==null || job.View.Phase=="scan" ? 1 : 2;
    static bool PlainName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length>160 || name.Trim()!=name ||
            name.StartsWith('.') || name.EndsWith('.') || name.IndexOfAny(['/', '\\', ':','*','?','"','<','>','|'])>=0 ||
            name.Any(c=>char.IsControl(c) || char.IsSurrogate(c) || char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)) return false;
        var stem=name.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is not ("AUX" or "CON" or "PRN" or "NUL") &&
            !(stem.Length==4 && stem[..3] is "COM" or "LPT" && (char.IsDigit(stem[3]) || stem[3] is '¹' or '²' or '³'));
    }
    static bool LocalPath(string path) => Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\") && PlainName(Path.GetFileName(path));

    void FinishFile(string message,string result="cancel")
    {
        if (job==null) return;
        var item=job;
        job=null;
        lastFile=item.View.Token;
        lastResult=result;
        fileMessage=message;
        item.Worker?.Cancel();
        item.Worker?.Dispose();
        item.Hash.Dispose();
        try { if(item.Pending==null)item.Stream?.Dispose(); }
        catch(IOException) { fileMessage="无法关闭文件，请检查本机存储。"; }
        if(item.Pending is {} pending && !pending.Finish())
            fileMessage="未能安全清理临时文件，请核对接收目录";
        if (item.Temp!="")
        {
            try { File.Delete(item.Temp); }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { fileMessage="请清理接收目录中的 .dualdesk-*.part 临时文件"; }
        }
        item.SystemPaste?.TrySetResult(result=="done");
    }
    static bool UsableFolder(string folder)
    {
        if(!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\") || !Directory.Exists(folder)) return false;
        for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)
        {
            // Standard macOS aliases are system managed and precede the per-user temp folder.
            if(OperatingSystem.IsMacOS() && (d.FullName=="/var" && d.LinkTarget=="private/var" ||
                d.FullName=="/tmp" && d.LinkTarget=="private/tmp")) continue;
            if((d.Attributes & FileAttributes.ReparsePoint)!=0 || d.Name.StartsWith('.') ||
                d.Name.Equals("Startup",StringComparison.OrdinalIgnoreCase) ||
                d.Name.Equals("LaunchAgents",StringComparison.OrdinalIgnoreCase) ||
                d.Name.Equals("LaunchDaemons",StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    string folderToken="",folderNotice="";
    void ResetFolderSettings()
    {
        folderToken=canFiles ? Guid.NewGuid().ToString("N") : "";
        folderNotice="";
    }
    ReceiveFolders? FolderSettings()
    {
        if(!canFiles || online=="" || !LocalEntry.Supported)return null;
        var peer=Current;
        bool allowed=peer.Grants?.Contains(ReceiveFile)==true;
        return new(folderToken,allowed ? peer.ReceiveFolder:null,allowed ? peer.GroupFolder:null,folderNotice);
    }

    void ConfigureFolder(Command cmd)
    {
        if(online=="" || cmd.Id!=online || FolderSettings() is not {} settings)return;
        if(job!=null || cmd.Value!=settings.Token){
            folderNotice="传输或设置已变化，请在空闲时重新选择";
            return;
        }
        bool group=cmd.Action is "setGroupFolder" or "clearGroupFolder";
        bool clear=cmd.Action is "clearSingleFolder" or "clearGroupFolder";
        try{
            var peer=Current;
            if(clear){
                if(cmd.Data!=null || (group ? settings.Group:settings.Single)==null)return;
                Replace(group ? peer with {GroupFolder=null} : peer with {ReceiveFolder=null});
            }else{
                if(group && !CanGroups || cmd.Data is not {Length:>0 and <32768} data)return;
                var path=OpenFolder(new UTF8Encoding(false,true).GetString(data)).Path;
                Remember(group ? peer with {GroupFolder=path} : peer with {ReceiveFolder=path},ReceiveFile);
            }
            ResetFolderSettings();
        }catch(Exception e)when(GroupError(e)){
            folderNotice="设置未保存，请检查本机目录和权限，避开链接和启动目录";
        }
    }

    void ReceiveKnownFile(FileHeader offer)
    {
        if(Current.Grants?.Contains(ReceiveFile)!=true)return;
        if(offer.Entries>0){
            if(Current.GroupFolder is {} parent)
                FileCommand(new("acceptFile",offer.Token,online,Encoding.UTF8.GetBytes(parent)));
            return;
        }
        if(Current.ReceiveFolder is not {} folder)return;
        try
        {
            if(!UsableFolder(folder)) { fileMessage="接收目录不可用，请重新选择"; return; }
            for(int i=0;i<1000;i++)
            {
                string name=i==0 ? offer.Name : Path.GetFileNameWithoutExtension(offer.Name)+$" ({i})"+Path.GetExtension(offer.Name);
                if(!PlainName(name)) break;
                string path=Path.Combine(folder,name);
                if(File.Exists(path) || Directory.Exists(path)) continue;
                FileCommand(new("acceptFile",offer.Token,online,Encoding.UTF8.GetBytes(path)));
                return;
            }
            fileMessage="请另选文件名";
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { fileMessage="接收目录不可用，请重新选择"; }
    }
    void FileCommand(Command cmd)
    {
        if(!canFiles || online=="" || cmd.Id!=online) return;
        try
        {
            if(cmd.Action is "retryFile" or "dismissRetry"){RetryCommand(cmd);return;}
            if(cmd.Action=="offerGroup"){OfferGroup(cmd);return;}
            if(cmd.Action=="offerFile" && job==null)
            {
                if(!LocalPath(cmd.Value)) { fileMessage="请选择名称兼容的普通文件"; return; }
                var info=new FileInfo(cmd.Value);
                if(!info.Exists || info.LinkTarget!=null || info.Length>MaxFile)
                { fileMessage="仅支持不超过 64 MiB 的普通文件"; return; }
                if(!Current.SendFilesTrusted) Remember(Current with {SendFilesTrusted=true},"发送文件");
                job=new(new(Guid.NewGuid().ToString("N"),info.Name,info.Length,0,"offer"))
                    { Path=info.FullName,Stamp=info.LastWriteTimeUtc.Ticks,
                      Created=info.CreationTimeUtc.Ticks,Identity=RetryIdentity(info) };
                interruptedSend=null;
                fileMessage="";
            }
            if(cmd.Action=="pasteFile")
            {
                if(job!=null){fileMessage="已有文件传输，请稍后再粘贴";return;}
                if(pasteSession=="" || availableFile is not {} item || item.Token!=cmd.Value ||
                    item.Entries>0 && groupPasteSession=="" ||
                    Now>=availableUntil || cmd.Data is not {Length:>0 and <32768})
                {fileMessage="来源已失效，请重新复制文件";return;}
                interruptedSend=null;
                job=new(new(Guid.NewGuid().ToString("N"),item.Name,item.Length,0,"pull",item.Entries)) {Reference=item.Token};
                try { StartReceiving(cmd.Data,true); }
                finally {
                    if(job?.Stream==null)FinishFile(fileMessage);
                }
                return;
            }
            if(job==null || cmd.Value!=job.View.Token) return;
            if(cmd.Action=="cancelFile") FinishFile("本次文件传输已取消");
            else if(cmd.Action=="acceptFile" && job.View.Phase=="wait" && cmd.Data is {Length:>0 and <32768})
                StartReceiving(cmd.Data,false);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { fileMessage="无法打开本机文件，请检查路径和权限"; }
    }

    void StartReceiving(byte[] data,bool pull)
    {
        if(job==null)return;
        if(job.View.Entries>0){ReceiveGroup(data,pull);return;}
        var path=new UTF8Encoding(false,true).GetString(data);
        if(!LocalPath(path) || File.Exists(path) || Directory.Exists(path))
        { fileMessage="文件名不可用或已存在，请另选名称"; return; }
        var full=Path.GetFullPath(path);
        var folder=Path.GetDirectoryName(full)!;
        if(!UsableFolder(folder)) { fileMessage="请使用普通本地文件夹，避开链接和启动目录"; return; }
        if(LocalEntry.Supported){
            var grant=ReceivingGrant(job,folder,false);
            job.Pending=new(Path.GetDirectoryName(file)!,folder,job.View.Length,grant);
            job.Stream=job.Pending.Stream;
        }else{
            var temp=Path.Combine(folder,".dualdesk-"+Guid.NewGuid().ToString("N")+".part");
            job.Stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
            job.Temp=temp;
        }
        try {
            if(!pull && (Current.ReceiveFolder!=folder || Current.Grants?.Contains("接收文件")!=true))
            {
                Remember(Current with {ReceiveFolder=folder},ReceiveFile);
                ResetFolderSettings();
            }
        } catch {
            FinishFile("无法保存接收目录");
            throw;
        }
        job.Path=full;
        if(!pull)job.View=job.View with {Phase="receive"};
        job.Contact=Now;
        fileMessage="";
    }

    void ServePaste(FileHeader request)
    {
        lastFile=request.Token;
        lastResult="cancel";
        if(ServeDrag(request))return;
        if(copySession=="" || copiedFile is not {} source || source.Info.Token!=request.Reference ||
            Now>=copiedUntil || source.Info.Length!=request.Length || source.Info.Entries!=request.Entries ||
            request.Entries>0 && (groupCopySession=="" || source.Group==null))return;
        var item=new Job(new(request.Token,source.Info.Name,source.Info.Length,0,"offer",source.Info.Entries)){
            Path=source.Path,Stamp=source.Stamp,Created=source.Created,Reference=source.Info.Token,Group=source.Group
        };
        interruptedSend=null;
        job=item;
        try{
            if(item.Group==null)VerifySource(item);
            fileMessage="";
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            FinishFile("来源已改变，请重新复制文件");
            InvalidateReference(true);
            clock++;
        }
    }

    static void VerifySource(Job item)
    {
        var info=new FileInfo(item.Path);
        if(!info.Exists || info.LinkTarget!=null || info.Length!=item.View.Length || info.LastWriteTimeUtc.Ticks!=item.Stamp ||
            item.Identity is {} expected && RetryIdentity(info)!=expected ||
            (item.Reference!=null || item.Identity!=null) && (info.CreationTimeUtc.Ticks!=item.Created || !UsableFolder(info.DirectoryName!) ||
                (info.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0))
            throw new IOException();
    }

    // Exchange a bounded header each round. File names are display hints only.
    // All paths originate in a local picker. No path is sent to the peer.
    FileHeader FileState(int limit)
    {
        if(job==null || job.View.Phase=="scan") return new(lastFile,lastResult,KiB:limit);
        var v=job.View;
        return new(v.Token,v.Phase,v.Phase=="offer"?v.Name:"",v.Length,v.Offset,job.Digest,job.Reference,limit,v.Entries);
    }

    async Task FileRound(TcpClient client,Wire wire,TransferBudget budget,CancellationToken ct)
    {
        FileHeader local;
        lock(gate)
        {
            if(active!=client) return;
            local=FileState(budget.FileLimit);
        }
        var other=JsonSerializer.Deserialize<FileHeader>(await wire.Exchange(JsonSerializer.Serialize(local),ct,2048))
            ?? throw new InvalidDataException();
        if(other.Phase is not ("" or "pull" or "wait" or "offer" or "receive" or "send" or "pack" or "save" or "cancel" or "done") ||
            other.Phase!="" && !Guid.TryParseExact(other.Token,"N",out _) || other.Length<0 ||
            other.Entries is <0 or >FileGroup.MaxEntries ||
            other.Entries==0 && (other.Length>MaxFile || other.Phase is "pack" or "save") ||
            other.Entries>0 && (!CanGroups || other.Length is <5 or >FileGroup.MaxWire || other.Reference!=null && !CanPullGroups) ||
            other.Offset<0 || other.Offset>other.Length || other.Phase=="offer" && !PlainName(other.Name) ||
            other.Reference!=null && !Guid.TryParseExact(other.Reference,"N",out _) ||
            other.Phase=="pull" && (other.Reference==null || other.Offset!=0))
            throw new InvalidDataException();
        if (local.Phase is "" or "done" or "cancel")
        {
            lock(gate) if(active==client && job==null && other.Token!=lastFile)
            {
                if(other.Phase=="pull")ServePaste(other);
                else if(other.Phase=="offer" && other.Reference==null)
                {
                    interruptedSend=null;
                    job=new(new(other.Token,other.Name,other.Length,0,"wait",other.Entries));
                    fileMessage="";
                    ReceiveKnownFile(other);
                }
                else if(other.Phase=="offer")
                {
                    // A late pull response must never fall through to automatic receipt.
                    lastFile=other.Token;
                    lastResult="cancel";
                }
                else return;
                Publish();
            }
            return;
        }
        bool sending=local.Phase=="send";
        bool exchange=(local.Phase,other.Phase) is ("send","receive") or ("receive","send");
        Memory<byte> block=default;
        lock(gate)
        {
            if(active!=client) return;
            if(job?.View.Token==local.Token)
            {
                if(local.Token!=other.Token)
                {
                    if(other.Phase is "pull" or "offer" or "wait" or "send" or "receive" or "pack" or "save")
                    { FinishFile("双方同时发起，请稍后重试"); Publish(); }
                    return;
                }
                if(other.Phase=="cancel" || other.Phase=="done")
                {
                    bool ok=other.Phase=="done" && sending && local.Offset==local.Length && job.Digest!="";
                    FinishFile(ok ? job.Reference==null || job.Drag ? "另一台电脑已校验并保存文件" : "另一台电脑已校验副本，请核对粘贴位置" :
                        job.Drag ? "跨屏拖放未完成，请检查原文件和接收位置" : job.View.Phase=="pull" ?
                        "来源已改变或不可用，请重新复制文件":"另一台电脑已取消或无法完成传输");
                    Publish();
                    return;
                }
                if(local.Length!=other.Length || local.Offset!=other.Offset || local.Reference!=other.Reference || local.Entries!=other.Entries)
                    throw new InvalidDataException();
                try
                {
                    if(local.Phase=="pull" && other.Phase=="offer")
                    {
                        if(job.View.Name!=other.Name || (job.Drag ?
                            !DragAvailable || !remoteDragSend || !DragReceive :
                            availableFile?.Token!=job.Reference || pasteSession=="" || local.Entries>0 && groupPasteSession==""))
                            throw new InvalidDataException();
                        job.View=job.View with {Phase="receive"};
                        job.Contact=Now;
                        Publish();
                    }
                    if(local.Phase=="offer" && other.Phase=="receive")
                    {
                        if(local.Entries>0){StartPacking(job);return;}
                        VerifySource(job);
                        job.Stream=job.Identity is {} identity ? identity.Read(LocalEntry.Canonical(job.Path)) :
                            new FileStream(job.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
                        if(!job.Stream.CanSeek || job.Stream.Length!=local.Length) throw new IOException();
                        job.View=job.View with {Phase="send"};
                        job.Contact=Now;
                        if (local.Length==0) job.Digest=Convert.ToHexString(job.Hash.GetHashAndReset());
                        Publish();
                    }
                    if(exchange && local.Offset==local.Length && !sending)
                    {
                        string digest=Convert.ToHexString(job.Hash.GetHashAndReset());
                        if(digest!=other.Digest)throw new IOException();
                        CheckDragTarget(job);
                        if(job.Pending is {} part)part.Commit(job.Path);
                        else{
                            if(job.Stream!.Length!=local.Length)throw new IOException();
                            if(local.Entries>0){StartExpanding(job);return;}
                            job.Stream.Flush(true);
                            job.Stream.Dispose();
                            if(!UsableFolder(Path.GetDirectoryName(job.Path)!)) throw new IOException();
                            File.Move(job.Temp,job.Path,false);
                            job.Temp="";
                        }
                        FinishFile(job.SystemPaste==null ? "文件已校验并保存 · "+Path.GetFileName(job.Path) :
                            "副本已校验，正在交给应用。请核对粘贴位置。","done");
                        Publish();
                    }
                    if(exchange && local.Offset<local.Length)
                    {
                        job.Meter.Begin(Now);
                        int count=TransferBudget.Count(BlockSize,local.KiB,other.KiB);
                        job.Buffer??=new byte[(int)Math.Min(BlockSize,local.Length)];
                        block=job.Buffer.AsMemory(0,(int)Math.Min(count,local.Length-local.Offset));
                        if(sending)
                        {
                            job.Stream!.ReadExactly(block.Span);
                            if(local.Entries==0 && local.Offset+block.Length==local.Length) VerifySource(job);
                        }
                    }
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                { block=default; FinishFile("文件已改变、校验失败或无法保存，请重新发送"); Publish(); }
            }
        }
        if(!exchange || local.Offset>=local.Length) return;
        if(await wire.Exchange(block.IsEmpty?"skip":"block",ct)!="block" || block.IsEmpty) return;
        await wire.Duplex(sending?block:default,sending?default:block,ct);
        budget.ChargeFile(block.Length);
        lock(gate)
        {
            if(active!=client || job?.View.Token!=local.Token) return;
            try
            {
                if(!sending){
                    if(job.Pending is {} part)part.Append(block.Span);
                    else job.Stream!.Write(block.Span);
                }
                job.Hash.AppendData(block.Span);
                long offset=local.Offset+block.Length;
                job.Contact=Now;
                bool report=job.Meter.Advance(job.Contact,offset,offset==local.Length);
                job.View=job.View with {Offset=offset,BytesPerSecond=job.Meter.Rate,Waiting=false};
                if(sending && offset==local.Length) job.Digest=Convert.ToHexString(job.Hash.GetHashAndReset());
                if(report)Publish();
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { FinishFile("写入失败，请检查剩余空间和权限"); Publish(); }
        }
    }
}
