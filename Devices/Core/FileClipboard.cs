using System.Text;
using System.Text.Json;

namespace Devices;

public sealed record PasteResult(string PasteRequest,bool Delivered);
public sealed record FileReference(string Token,string Name,long Length,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    int Entries=0);
public sealed record FileClipboardView(bool Copy,bool Paste,string Send,string Receive,
    FileReference? Outgoing,FileReference? Incoming,bool Native=false,bool Groups=false,
    bool GroupClipboard=false,bool CopyGroups=false,bool PasteGroups=false,
    string SendGroup="",string ReceiveGroup="",bool Scanning=false);

public sealed partial class Link
{
    const string SendFile="发送文件",ReceiveFile="接收文件";
    const int ReferenceLifetime=10*60*1000;
    // These nonces negotiate clipboard access separately from a one-off file
    // send and from the folder used for automatic receipt of direct offers.
    sealed record FileClipboardWire(string Send,string Receive,int Groups=0,int Batch=0,
        string SendGroup="",string ReceiveGroup="");
    sealed record CopySource(FileReference Info,string Path,long Stamp,long Created,FileGroup? Group=null);
    FileClipboardWire? remoteClipboard;
    string copyNonce="",pasteNonce="",copySession="",pasteSession="";
    CopySource? copiedFile;
    FileReference? availableFile;
    long copiedUntil,availableUntil;

    bool FileClipboardAvailable=>canFiles && clipboardSlices==true && remoteClipboard!=null;
    FileClipboardView? ClipboardFiles()=>!FileClipboardAvailable ? null :
        new(copyNonce!="",pasteNonce!="",copySession,pasteSession,copiedFile?.Info,availableFile,Current.SystemPaste && pasteNonce!="",
            CanGroups,CanGroupClipboard,groupSendNonce!="",groupReceiveNonce!="",
            groupCopySession,groupPasteSession,groupScan!=null);
    FileClipboardWire? LocalFileClipboard()=>canFiles && clipboardSlices==true ? new(copyNonce,pasteNonce,
        LocalEntry.Supported?1:0,LocalEntry.Supported?1:0,groupSendNonce,groupReceiveNonce) : null;
    string? ClipSession(string direction)=>direction switch {
        SendFile=>copySession, ReceiveFile=>pasteSession,
        SendGroup=>groupCopySession, ReceiveGroupRef=>groupPasteSession,_=>sharing.GetValueOrDefault(direction)
    };

    public bool CanPasteIntoApplication(string device,string token)
    {
        lock(gate)return device!="" && online==device && pasteSession!="" && Current.SystemPaste &&
            availableFile is {Entries:0} item && item.Token==token && Now<availableUntil;
    }

    public void ApplicationPasteUnavailable(string device,string token)
    {
        lock(gate)if(CanPasteIntoApplication(device,token)){
            fileMessage="系统粘贴暂不可用，请在设备页点「粘贴文件…」";
            Publish();
        }
    }

    // The native adapter supplies an isolated local destination. Signal success
    // only after F02 verifies and commits that exact copy. Cancelling an old
    // waiter cannot cancel a subsequent manual transfer.
    public async Task<bool> PasteIntoApplication(string device,string token,string destination,CancellationToken ct,string? owner=null)
    {
        TaskCompletionSource<bool> completion;
        lock(gate){
            if(ct.IsCancellationRequested || job!=null || !CanPasteIntoApplication(device,token))return false;
            FileCommand(new("pasteFile",token,device,Encoding.UTF8.GetBytes(destination)));
            if(job==null){Publish();return false;}
            job.PasteOwner=owner;
            completion=job.SystemPaste=new(TaskCreationOptions.RunContinuationsAsynchronously);
            Publish();
        }
        using var stop=ct.Register(()=>{
            lock(gate)if(job?.SystemPaste==completion){
                FinishFile("系统粘贴已取消，请重新粘贴");
                Publish();
            }
        });
        return await completion.Task.ConfigureAwait(false);
    }

    // A private request from the macOS UI. Each reply belongs to one owner
    // process and one request, even when the same file is pasted again.
    public async Task<PasteResult?> DeliverApplicationPaste(Command cmd)
    {
        if(cmd.Value is not {Length:64} || !Guid.TryParseExact(cmd.Value[..32],"N",out _) ||
            !Guid.TryParseExact(cmd.Value[32..],"N",out _))return null;
        bool ready=false;
        try{
            if(cmd.Data is {Length:>0 and <32768} data){
                string path=new System.Text.UTF8Encoding(false,true).GetString(data);
                using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
                ready=await PasteIntoApplication(cmd.Id,cmd.Value[..32],path,timeout.Token,cmd.Value);
            }
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or OperationCanceledException){}
        return new(cmd.Value[32..],ready);
    }

    void ConfigureFileClipboard(string mode)
    {
        if(online=="" || mode is not ("send" or "receive" or "both" or "off"))return;
        bool send=mode is "send" or "both", receive=mode is "receive" or "both";
        if(Current.CopyFiles==send && Current.PasteFiles==receive)return;
        var changes=Current with {CopyFiles=send,PasteFiles=receive,
            CopyGroups=send && Current.CopyGroups,PasteGroups=receive && Current.PasteGroups};
        if(mode=="off")Replace(changes);
        else Remember(changes,mode=="both" ? [SendFile,ReceiveFile] : [send?SendFile:ReceiveFile]);
        RefreshFileClipboard();
    }

    void ResetFileClipboard()
    {
        CancelGroupScan();
        groupCopySession=groupPasteSession=groupSendNonce=groupReceiveNonce="";
        remoteClipboard=null;
        copyNonce=pasteNonce=copySession=pasteSession="";
        copiedFile=null;
        availableFile=null;
    }

    void ReadFileClipboard(FileClipboardWire? wire)
    {
        static bool Invalid(string nonce)=>nonce!="" && !Guid.TryParseExact(nonce,"N",out _);
        if(wire!=null && (Invalid(wire.Send) || Invalid(wire.Receive) || Invalid(wire.SendGroup) || Invalid(wire.ReceiveGroup) ||
            wire.SendGroup!="" && (wire.Batch!=1 || wire.Send=="") ||
            wire.ReceiveGroup!="" && (wire.Batch!=1 || wire.Receive=="")))throw new InvalidDataException();
        if(remoteClipboard!=null && (remoteClipboard.Groups!=wire?.Groups || remoteClipboard.Batch!=wire?.Batch))
            throw new InvalidDataException();
        remoteClipboard=wire;
        RefreshFileClipboard();
    }

    void RefreshFileClipboard()
    {
        var p=Current;
        var send=Nonce(canFiles && p.CopyFiles && p.Grants?.Contains(SendFile)==true,copyNonce);
        var receive=Nonce(canFiles && p.PasteFiles && p.Grants?.Contains(ReceiveFile)==true,pasteNonce);
        if(copyNonce!=send || pasteNonce!=receive)dirty=true;
        copyNonce=send;
        pasteNonce=receive;
        string nextCopy=FileClipboardAvailable && send!="" && remoteClipboard!.Receive!="" ? send+remoteClipboard.Receive : "";
        string nextPaste=FileClipboardAvailable && receive!="" && remoteClipboard!.Send!="" ? remoteClipboard.Send+receive : "";
        if(copySession!=nextCopy){
            if(queued?.Value.Direction==SendFile)queued=null;
            InvalidateReference(true);
            copySession=nextCopy;
        }
        if(pasteSession!=nextPaste){
            if(partialClip?.Value.Direction==ReceiveFile)partialClip=null;
            InvalidateReference(false);
            pasteSession=nextPaste;
        }
        RefreshGroupClipboard(p);
    }

    bool InvalidateReference(bool source)
    {
        bool stopped=source && CancelGroupScan();
        var item=source ? copiedFile?.Info : availableFile;
        if(item==null)return stopped;
        if(job?.Reference==item.Token && !job.Drag)FinishFile("文件剪贴板已更新，本次传输已停止");
        if(source)copiedFile=null;
        else availableFile=null;
        return true;
    }

    bool ClearReferences()=>InvalidateReference(true) | InvalidateReference(false);

    void ExpireReferences()
    {
        if(copiedFile!=null && Now>=copiedUntil){
            InvalidateReference(true);
            if(queued?.Value.Direction is SendFile or SendGroup)queued=null;
            clock++;
            Publish();
        }
        if(availableFile!=null && Now>=availableUntil){
            InvalidateReference(false);
            fileMessage="文件已过期，请重新复制";
            Publish();
        }
    }

    // Only a local clipboard adapter can supply a path. Send metadata, never a
    // source path or file bytes, through the negotiated clipboard session.
    void CopyReference(byte[]? data,string key)
    {
        fileMessage="请选择一个不超过 64 MiB 的普通本地文件";
        if(data is not {Length:>0 and <32768})return;
        try{
            string path=new UTF8Encoding(false,true).GetString(data);
            if(!LocalPath(path) || !UsableFolder(Path.GetDirectoryName(path)!))return;
            var file=new FileInfo(path);
            if(!file.Exists || file.LinkTarget!=null || file.Length>MaxFile ||
               (file.Attributes & (FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0)return;
            var item=new FileReference(Guid.NewGuid().ToString("N"),file.Name,file.Length);
            var bytes=JsonSerializer.SerializeToUtf8Bytes(item);
            if(bytes.Length>Limit(SendFile))return;
            copiedFile=new(item,file.FullName,file.LastWriteTimeUtc.Ticks,file.CreationTimeUtc.Ticks);
            copiedUntil=Now+ReferenceLifetime;
            queued=new(new(SendFile,key,bytes),clock);
            fileMessage="";
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException){}
    }

    void ReadReference(Transfer value)
    {
        var item=JsonSerializer.Deserialize<FileReference>(value.Data);
        if(item==null || !Guid.TryParseExact(item.Token,"N",out _) || !PlainName(item.Name) ||
           value.Direction==ReceiveFile && (item.Entries!=0 || item.Length is <0 or >MaxFile) ||
           value.Direction==ReceiveGroupRef && (item.Entries is <1 or >FileGroup.MaxEntries ||
               item.Length is <5 or >FileGroup.MaxWire))throw new InvalidDataException();
        availableFile=item;
        availableUntil=Now+ReferenceLifetime;
        fileMessage="";
        Publish();
    }
}
