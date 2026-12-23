using System.Text;
using System.Text.Json;

namespace Devices;

// Only DragFlight and DragReply cross the authenticated link. Paths, collection
// roots and native identities stay in the UI and core of their own computer.
public sealed record DragFolder(string Path,uint Volume,ulong Number);
public sealed record DragPoint(string Screen,int X,int Y);
public sealed record DragView(FileReference File,DragPoint Point,int Step,bool Released,bool Ready,bool Confirmed=false,long? Payload=null,bool Returning=false)
{
    public string Detail {
        get {
            var name=File.Name.Length>24 ? File.Name[..12]+"…"+File.Name[^9..] : File.Name;
            string count=File.Entries>0 ? $" · 共 {File.Entries} 项" : "";
            return name+count+" · "+FileMeter.Size(Payload??File.Length);
        }
    }
}
public sealed record FileDragState(bool Supported,bool Send,string Folder,bool CanStart,bool RemoteSend,bool RemoteReceive,
    DragView? Outgoing,DragView? Incoming,DragSeam[]? Routes=null,bool Direct=false,DragBatch? Batch=null,bool AtPointer=false,bool RemotePointer=false,bool ReturnEnabled=false)
{
    bool Receiving=>AtPointer || Folder!="";
    public bool Both=>Send && AtPointer && Batch is {Send:true,Receive:true};
    public string Status=>!Supported?"需两端使用支持拖放的版本，并开启键鼠共享" :
        Batch?.Scanning==true ? "正在核对文件夹" :
        Outgoing!=null || Incoming!=null ? "正在跨屏拖动" :
        Send && !RemoteReceive ? "等待另一台电脑允许拖入" :
        Send && Routes is not {Length:>0} ? "请在屏幕排列中设置可穿越的接缝" :
        Receiving && !RemoteSend ? "等待另一台电脑允许拖出" :
        Send && Receiving ? "可双向拖放" : Send ? "可拖出" : Receiving ? "可接收" : "尚未开启";
}

public sealed partial class Link
{
    sealed record DragFlight(FileReference File,DragPoint Point,int Step,string Release,long? Payload=null,bool Returning=false);
    sealed record DragReply(string Token,int Step,string Key);
    sealed record DragFrame(int Version,bool Send,bool Receive,DragFlight? Flight,DragReply? Reply,string Refused,string Echo="",
        BatchOffer? Batch=null,bool Pointer=false,bool ReturnCapable=false);
    sealed record DragSelection(string Path,LocalEntry Id,long Stamp,long Created);
    sealed record LocalDragPoint(string Screen,int X,int Y,string? Path=null,string[]? Paths=null,bool Returning=false);
    sealed record LocalDrop(int Step,bool Released,string Path,bool Direct=false);

    DragFlight? dragFromHere,dragToHere;
    DragReply? localDrop,remoteDrop;
    DragSelection? dragSelection;
    DragFolder? pointedFolder;
    bool pointedDirect,dragPeer,remoteDragSend,remoteDragReceive,dropConfirmed;
    string refusedDrag="",lastLocalDrag="";
    long dragStarted,dragPulse,releaseAt;
    bool remotePointer,awaitingPoint;
    bool AtPointer=>online!="" && Current.DropAtPointer && Current.Grants?.Contains(ReceiveFile)==true;
    bool DragReceive=>AtPointer || DragDestination!=null;

    bool DragActive=>dragFromHere!=null || dragToHere!=null;
    bool DragAvailable=>sharedToken!="" && canFiles && LocalEntry.Supported && online!="" && Offering;
    bool DragSend=>online!="" && Current.DragSend && Current.Grants?.Contains(SendFile)==true;
    DragFolder? DragDestination=>online!="" && Current.Grants?.Contains(ReceiveFile)==true ? Current.DragFolder:null;
    bool DirectEnabled=>AtPointer || DragDestination!=null && Current.DragDirect;
    bool returnPeer;
    DragPoint? returnRelease;
    bool ReturnEnabled=>returnPeer && !samePlatform && DragAvailable && !sharedPicture && !receivingPicture &&
        (role=="S1" ? AtPointer && remoteDragSend : DragSend && remotePointer);
    bool ReturnSource=>ReturnEnabled && role=="R1" && owner=="S1" && sharedLeft && sink?.OnlyLeft==true;
    bool CanStartDrag=>DragAvailable && dragPeer && DragSend && remoteDragReceive &&
        !DragActive && job==null && (SharedIdle || ReturnSource) && pendingSwitch==null && display==null;
    FileDragState? DragState()
    {
        if(online=="")return null;
        static DragView? State(DragFlight? f,DragReply? reply,bool confirmed=false)=>f==null?null:
            new(f.File,f.Point,f.Step,f.Release!="",reply?.Token==f.File.Token && reply.Step==f.Step,confirmed,f.Payload,f.Returning);
        return new(DragAvailable && dragPeer,DragSend,DragDestination?.Path??"",CanStartDrag,remoteDragSend,remoteDragReceive,
            State(dragFromHere,remoteDrop),State(dragToHere,localDrop,dropConfirmed),
            DragAvailable && DragSend && remoteDragReceive && desk!=null ? DragSeam.Routes(desk,role=="S1") : null,DirectEnabled,BatchState(),AtPointer,remotePointer,ReturnEnabled);
    }

    static bool OnScreen(DragPoint? point,MonitorRect[] screens)=>point!=null && screens.Any(r=>
        point.Screen==r.Key && point.X>=r.X && point.X<r.Right && point.Y>=r.Y && point.Y<r.Bottom);
    static bool DragToken(string? value)=>Guid.TryParseExact(value,"N",out _);
    static DragFolder OpenFolder(string path)
    {
        path=LocalEntry.Canonical(path);
        if(!UsableFolder(path) || Path.GetDirectoryName(path)==null)throw new IOException();
        var id=LocalEntry.Inspect(path,true);
        return new(path,id.Volume,id.Number);
    }
    static DragFolder CheckDrop(DragFolder root,string path)
    {
        // Reject outside locations before inspecting any file system entry.
        string full=LocalEntry.Normalize(path);
        var comparison=OperatingSystem.IsWindows()?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        if(!full.Equals(root.Path,comparison) &&
           !full.StartsWith(root.Path+Path.DirectorySeparatorChar,comparison))throw new IOException();
        var folder=OpenFolder(full);
        if(folder.Volume!=root.Volume || OpenFolder(root.Path)!=root)throw new IOException();
        // Check the actual ancestor. A string prefix cannot distinguish
        // siblings, renamed roots, links or a volume mounted inside the root.
        for(string? cursor=folder.Path;cursor!=null;cursor=Path.GetDirectoryName(cursor)){
            var id=LocalEntry.Inspect(cursor,true);
            if(id.Volume!=root.Volume)throw new IOException();
            if(id.Number==root.Number)return folder;
        }
        throw new IOException();
    }
    static string DragTarget(DragFolder folder,string name)
    {
        for(int i=0;i<1000;i++){
            string candidate=i==0?name:Path.GetFileNameWithoutExtension(name)+$" ({i})"+Path.GetExtension(name);
            if(!PlainName(candidate))break;
            string target=Path.Combine(folder.Path,candidate);
            if(!File.Exists(target) && !Directory.Exists(target))return target;
        }
        throw new IOException();
    }

    void WakeDrag(){if(inputReady.CurrentCount==0)inputReady.Release();}
    void ClearGesture()
    {
        if(dragToHere!=null)refusedDrag=dragToHere.File.Token;
        dragFromHere=dragToHere=null;
        returnRelease=null;
        awaitingPoint=false;
        remoteDrop=localDrop=null;
        dropConfirmed=false;
        dragSelection=null;
        ClearDragBatch();
        pointedFolder=null;
        pointedDirect=false;
    }
    void CancelDrag(string message,bool cancelTransfer=false)
    {
        if(DragActive){ClearGesture();fileMessage=message;}
        if(cancelTransfer && job?.Drag==true)FinishFile(message);
    }
    void ResetDrag()
    {
        CancelDrag("键鼠共享已结束，跨屏拖放已取消",true);
        returnPeer=remotePointer=dragPeer=remoteDragSend=remoteDragReceive=false;
        otherBatch=null;
        refusedDrag=lastLocalDrag="";
    }
    void ExpireDrag()
    {
        if(!DragActive)return;
        if(Now-dragStarted>60000 || awaitingPoint && Now-releaseAt>1000 || dragFromHere is {} active &&
           (active.Release=="" ? Now-dragPulse>1200 : Now-releaseAt>3500)){
            CancelDrag(awaitingPoint ? "这里不能接收文件，未复制" : "拖放已超时，文件未发送");
            Publish();
        }
    }

    void DragPermission(Command cmd)
    {
        if(online=="" || cmd.Id!=online)return;
        try{
            var peer=Current;
            if(cmd.Action is "dragSendGroups" or "dragReceiveGroups"){
                BatchPermission(cmd);
                return;
            }
            if(cmd.Action=="dragBoth"){
                if(cmd.Value=="on" && BatchSupported){
                    Remember(peer with {DragSend=true,DropAtPointer=true,DragFolder=null,DragDirect=false,
                        DragSendGroups=true,DragReceiveGroups=true},SendFile,ReceiveFile);
                    RecoverDrops();
                }else if(cmd.Value=="off"){
                    Replace(peer with {DragSend=false,DropAtPointer=false,DragFolder=null,DragDirect=false,
                        DragSendGroups=false,DragReceiveGroups=false});
                }else return;
                CancelDrag("拖放许可已改变，本次拖放已取消",true);
                WakeDrag();
                return;
            }
            if(cmd.Action=="dragSend"){
                if(cmd.Value=="on" && DragAvailable && dragPeer)Remember(peer with {DragSend=true},SendFile);
                else if(cmd.Value=="off")Replace(peer with {DragSend=false,DragSendGroups=false});
                else return;
            }else if(cmd.Action=="dropAtPointer"){
                if(cmd.Value=="on" && DragAvailable && dragPeer && !AtPointer){
                    // A previous fixed directory never grants a broader scope.
                    Remember(peer with {DropAtPointer=true,DragFolder=null,DragDirect=false,DragReceiveGroups=false},ReceiveFile);
                    RecoverDrops();
                }else if(cmd.Value=="off" && peer.DropAtPointer)
                    Replace(peer with {DropAtPointer=false,DragReceiveGroups=false});
                else return;
            }else if(cmd.Action=="dragDirect"){
                if(cmd.Value is not ("on" or "off") || peer.DragDirect==(cmd.Value=="on"))return;
                if(cmd.Value=="on" && (!DragAvailable || !dragPeer || DragDestination is not {} current ||
                    OpenFolder(current.Path)!=current))return;
                Replace(peer with {DragDirect=cmd.Value=="on"});
                if(cmd.Value=="on")RecoverDrops();
                if(cmd.Value=="off" && (pointedDirect || job?.WindowDrop==true))
                    CancelDrag("已关闭窗口接收，本次拖放已取消",true);
                WakeDrag();
                return;
            }else if(cmd.Value=="off")Replace(peer with {DropAtPointer=false,DragFolder=null,DragDirect=false,DragReceiveGroups=false});
            else if(cmd.Value=="set" && DragAvailable && dragPeer && cmd.Data is {Length:>0 and <32768} data){
                var root=OpenFolder(new UTF8Encoding(false,true).GetString(data));
                Remember(peer with {DropAtPointer=false,DragFolder=root,DragDirect=false,DragReceiveGroups=false},ReceiveFile);
                RecoverDrops();
            }else return;
            bool sending=cmd.Action=="dragSend";
            if((sending ? dragFromHere:dragToHere)!=null ||
               job?.Drag==true && sending==(job.DropLocation==null))
                CancelDrag("拖放许可已改变，本次拖放已取消",true);
            WakeDrag();
        }catch(Exception e)when(GroupError(e)){
            fileMessage="无法保存拖放设置，请检查本机权限";
        }
    }

    void DragCommand(Command cmd)
    {
        if(sharedToken=="" || cmd.Id!=sharedToken || !DragToken(cmd.Value))return;
        if(cmd.Action=="dragCancel"){
            if(cmd.Value==dragFromHere?.File.Token || cmd.Value==dragToHere?.File.Token){
                CancelDrag("已取消拖放");
                WakeDrag();
                Publish();
            }
            return;
        }
        if(!DragAvailable || ExpireShared(true) || job!=null)return;
        ExpireDrag();
        if(cmd.Action=="dragPulse"){
            if(cmd.Value==dragFromHere?.File.Token && dragFromHere.Release=="")dragPulse=Now;
            return;
        }
        if(cmd.Data is not {Length:>0 and <=557056} bytes ||
           bytes.Length>=32768 && cmd.Action!="dragStart")return;
        try{
            if(cmd.Action=="dragTarget"){
                if(cmd.Value!=dragToHere?.File.Token || !DragReceive)return;
                var drop=JsonSerializer.Deserialize<LocalDrop>(bytes) ?? throw new IOException();
                if(drop.Step!=dragToHere.Step || drop.Released!=(dragToHere.Release!=""))return;
                DropHere(dragToHere,DragDestination,drop);
            }else{
                var local=JsonSerializer.Deserialize<LocalDragPoint>(bytes) ?? throw new IOException();
                var point=new DragPoint(local.Screen,local.X,local.Y);
                if(!OnScreen(point,otherScreens))throw new IOException();
                if(cmd.Action=="dragStart"){
                    if(!CanStartDrag || cmd.Value==lastLocalDrag || local.Returning!=ReturnSource)return;
                    if(local.Paths!=null){
                        if(!CanDragBatch || local.Path!=null || local.Paths.Length is 0 or >FileGroup.MaxRoots)return;
                        BeginDragBatch(cmd.Value,point,local.Paths);
                    }else{
                        if(local.Path==null || bytes.Length>=32768)return;
                        string path=LocalEntry.Canonical(local.Path);
                        var info=new FileInfo(path);
                        if(!LocalPath(path) || !info.Exists || info.Length>MaxFile ||
                           RetryIdentity(info) is not {} id)throw new IOException();
                        dragSelection=new(path,id,info.LastWriteTimeUtc.Ticks,info.CreationTimeUtc.Ticks);
                        dragFromHere=new(new(cmd.Value,info.Name,info.Length),point,1,"");
                    }
                    if(local.Returning)dragFromHere=dragFromHere! with {Returning=true};
                    lastLocalDrag=cmd.Value;
                    dragStarted=dragPulse=Now;
                    remoteDrop=null;
                    fileMessage="";
                }else{
                    if(awaitingPoint || dragFromHere is not {Release:""} item || cmd.Value!=item.File.Token)return;
                    if(item.Returning){
                        // Windows must receive both the Mac's final point and
                        // the original OLE Drop with the same local selection.
                        if(cmd.Action!="dragRelease" || returnRelease!=item.Point || !ReturnEnabled)return;
                        point=item.Point;
                    }
                    dragPulse=Now;
                    if(cmd.Action=="dragMove"){
                        if(item.Point==point)return;
                        dragFromHere=item with {Point=point,Step=item.Step+1};
                        // The source adapter already owns this point. Wake the
                        // wire without echoing a dashboard snapshot for every pixel.
                        if(remoteDrop==null){WakeDrag();return;}
                        remoteDrop=null;
                    }else if(cmd.Action=="dragRelease"){
                        if(remotePointer && dragScan==null && (item.Point!=point || remoteDrop==null)){
                            // A native drop can arrive before the last throttled move or
                            // its proof. Freeze that pixel and require a fresh matching reply.
                            if(item.Point!=point){
                                dragFromHere=item with {Point=point,Step=item.Step+1};
                                remoteDrop=null;
                            }
                            awaitingPoint=true;
                            releaseAt=Now;
                        }else if(item.Point!=point || remoteDrop?.Step!=item.Step || remoteDrop.Token!=item.File.Token){
                            CancelDrag("落点还未确认，文件未发送");
                        }else{
                            dragFromHere=item with {Release=remoteDrop.Key};
                            releaseAt=Now;
                        }
                    }
                }
            }
        }catch(Exception e)when(GroupError(e)){
            if(cmd.Value==dragFromHere?.File.Token || cmd.Value==dragToHere?.File.Token)ClearGesture();
            fileMessage=cmd.Action=="dragStart" ? "请拖动一个不超过 64 MiB 的普通本地文件" : "拖放位置已变化，请重新拖动";
        }
        WakeDrag();
        Publish();
    }

    void CheckDragTarget(Job item)
    {
        if(!item.Drag)return;
        if(item.DropLocation is not {} target || item.View.Entries>0 && !CanDropBatch)throw new IOException();
        if(AtPointer){
            if(!item.WindowDrop || OpenFolder(target.Path)!=target)throw new IOException();
        }else if(DragDestination is not {} root || (item.WindowDrop ? !DirectEnabled : target!=root) ||
                 CheckDrop(root,target.Path)!=target)throw new IOException();
    }

    void DropHere(DragFlight flight,DragFolder? scope,LocalDrop drop)
    {
        DragFolder? location=null;
        if(!string.IsNullOrEmpty(drop.Path)){
            try{
                if(AtPointer && drop.Direct)location=OpenFolder(drop.Path);
                else if(scope!=null && (drop.Direct ? DirectEnabled : LocalEntry.Normalize(drop.Path)==scope.Path))
                    location=CheckDrop(scope,drop.Path);
            }
            catch(Exception e)when(GroupError(e)){}
        }
        if(!drop.Released){
            bool direct=location!=null && drop.Direct;
            if(location==pointedFolder && pointedDirect==direct)return;
            pointedFolder=location;
            pointedDirect=direct;
            dropConfirmed=false;
            localDrop=location==null?null:new(flight.File.Token,flight.Step,Guid.NewGuid().ToString("N"));
            return;
        }
        if(location==null || pointedFolder!=location || pointedDirect!=drop.Direct || localDrop?.Key!=flight.Release ||
           localDrop.Step!=flight.Step || !remoteDragSend)throw new IOException();
        var file=flight.File;
        if(file.Entries>0 && !CanDropBatch)throw new IOException();
        var target=file.Entries>0 ? location.Path:DragTarget(location,file.Name);
        interruptedSend=null;
        job=new(new(Guid.NewGuid().ToString("N"),file.Name,file.Length,0,"pull",file.Entries)){
            Reference=file.Token,Drag=true,DropLocation=location,WindowDrop=drop.Direct
        };
        try{
            StartReceiving(Encoding.UTF8.GetBytes(target),true);
            if(job?.Stream==null)throw new IOException();
            CheckDragTarget(job);
            ClearGesture();
            // The upcoming F02 pull consumes this gesture. Do not reject
            // the sender while its matching request is still in flight.
            refusedDrag="";
        }catch{
            FinishFile("落点不可用，请重新拖动");
            throw;
        }
    }

    bool ServeDrag(FileHeader request)
    {
        if(dragFromHere is not {} offer || request.Reference!=offer.File.Token)return false;
        var selection=dragSelection;
        var batch=dragBatch;
        ClearGesture();
        if(offer.Release=="" || !DragAvailable || !DragSend || !remoteDragReceive ||
            request.Length!=offer.File.Length || request.Entries!=offer.File.Entries)return true;
        if(request.Entries>0){
            if(batch==null || !CanDragBatch || batch.Count!=request.Entries || batch.Length!=request.Length)return true;
            job=new(new(request.Token,batch.Name,batch.Length,0,"offer",batch.Count)){
                Reference=request.Reference,Drag=true,Group=batch
            };
            interruptedSend=null;
            fileMessage="";
            return true;
        }
        if(selection==null)return true;
        var item=new Job(new(request.Token,offer.File.Name,offer.File.Length,0,"offer")){
            Path=selection.Path,Identity=selection.Id,Stamp=selection.Stamp,Created=selection.Created,
            Reference=request.Reference,Drag=true
        };
        job=item;
        interruptedSend=null;
        try{VerifySource(item);fileMessage="";}
        catch(Exception e)when(GroupError(e)){FinishFile("源文件已改变，请重新拖动");}
        return true;
    }

    DragFrame? LocalDragFrame()=>DragAvailable ?
        new(1,DragSend,DragReceive,dragScan==null?dragFromHere:null,localDrop,refusedDrag,
            remoteDrop?.Key??"",BatchFrame(),AtPointer,!samePlatform):null;

    bool ReadDragFrame(DragFrame? frame)
    {
        bool capable=frame?.Version==1 && DragAvailable;
        bool send=capable && frame!.Send,receive=capable && frame!.Receive;
        bool changed=dragPeer!=capable || remoteDragSend!=send || remoteDragReceive!=receive;
        bool canReturn=capable && frame!.ReturnCapable && !samePlatform;
        if(returnPeer!=canReturn){returnPeer=canReturn;changed=true;}
        bool pointer=receive && frame!.Pointer;
        if(pointer!=remotePointer){
            if(dragFromHere!=null)CancelDrag("拖放方式已更改，请重新拖动");
            remotePointer=pointer;
            changed=true;
        }
        dragPeer=capable;
        remoteDragSend=send;
        remoteDragReceive=receive;
        var batch=capable && frame!.Batch?.Version==1 ? frame.Batch:null;
        if(otherBatch!=batch){otherBatch=batch;changed=true;}
        if(dragFromHere is {File.Entries:not 0} && !CanDragBatch ||
           dragToHere is {File.Entries:>0} && !CanDropBatch){
            CancelDrag("批量拖放已关闭，本次拖放已取消");
            changed=true;
        }
        if(job?.Drag==true && (job.DropLocation==null ?
            !receive || job.View.Entries>0 && !CanDragBatch :
            !send || job.View.Entries>0 && !CanDropBatch)){
            FinishFile("拖放许可已撤销");
            changed=true;
        }
        var other=send ? frame!.Flight:null;
        if(other!=null && (!DragInfoValid(other) || !OnScreen(other.Point,monitors) ||
            other.Step is <1 or >100000 || other.Release==null || other.Release!="" && !DragToken(other.Release)))
            throw new InvalidDataException();
        if(dragFromHere is {} mine){
            if(mine.Returning && !ReturnEnabled || !receive || frame!.Refused==mine.File.Token || other!=null || job!=null){
                CancelDrag("拖放已取消，文件未发送");
                changed=true;
            }else if(mine.Release==""){
                var reply=frame.Reply;
                if(reply?.Token!=mine.File.Token || reply.Step!=mine.Step || !DragToken(reply.Key))reply=null;
                if(remoteDrop!=reply){remoteDrop=reply;changed=true;}
                if(awaitingPoint && reply!=null){
                    if(Now-releaseAt>1000)CancelDrag("落点已过期，未复制");
                    else{
                        awaitingPoint=false;
                        dragFromHere=mine with {Release=reply.Key};
                        releaseAt=Now;
                    }
                    changed=true;
                }
            }
            if(other!=null)refusedDrag=other.File.Token;
        }else if(other==null){
            if(dragToHere!=null){ClearGesture();changed=true;}
            refusedDrag="";
        }else if(job?.Drag==true && job.Reference==other.File.Token){
            // A one-round overlap after local release is normal.
        }else if(other!=dragToHere){
            var file=other.File;
            bool back=other.Returning && ReturnEnabled && role=="S1" &&
                (owner=="S1" && sharedLeft || owner=="" && dragToHere?.Returning==true);
            bool free=(other.Returning ? back : owner=="" && outgoing.Count==0) && !sharedPicture && !receivingPicture &&
                !releasePending && sink?.HoldingInput!=true && pendingSwitch==null && display==null;
            var before=dragToHere;
            bool valid=free && job==null && DragReceive && refusedDrag!=file.Token &&
                (file.Entries==0 || CanDropBatch) &&
                (before==null ? other.Release=="" :
                    before.File==file && (!other.Returning || other.Release=="" || returnRelease==other.Point) &&
                    before.Returning==other.Returning && before.Payload==other.Payload && before.Release=="" &&
                    (other.Release=="" ? other.Step>before.Step :
                        other.Step==before.Step && other.Point==before.Point && other.Release==localDrop?.Key));
            if(!valid){
                if(before!=null)fileMessage="拖放状态已变化，请重新拖动";
                ClearGesture();
                refusedDrag=file.Token;
            }else{
                if(before==null)dragStarted=Now;
                if(other.Release==""){localDrop=null;pointedFolder=null;pointedDirect=false;}
                dragToHere=other;
                changed=true;
            }
            if(before!=dragToHere)changed=true;
        }
        // The receiving desktop may turn green only after its exact approval
        // was observed by the source. A local hover result alone is too early.
        bool confirmed=dragToHere!=null && localDrop!=null && localDrop.Key==frame?.Echo;
        if(confirmed!=dropConfirmed){dropConfirmed=confirmed;changed=true;}
        return changed;
    }
}
