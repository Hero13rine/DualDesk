using System.Text.Json;

namespace Devices;

public sealed record DragBatch(bool Supported,bool Send,bool Receive,bool Ready,bool Receiving,bool Scanning)
{
    public string Status=>Scanning ? "正在核对文件夹，越过接缝后请稍候" :
        !Supported ? "需两端使用支持批量拖放的版本" :
        Send && !Ready ? "等待另一台电脑允许接收多项" :
        Receive && !Receiving ? "等待另一台电脑允许拖出多项" :
        Send || Receive ? "多项和文件夹已就绪":"";
}

public sealed partial class Link
{
    // F02 supports batch pulls even when F03 clipboard sharing is off.
    // The drag itself additionally needs explicit consent in both directions.
    sealed record BatchOffer(int Version,bool Send,bool Receive);
    BatchOffer? otherBatch;
    FileGroup? dragBatch;
    CancellationTokenSource? dragScan;
    bool DragSendsBatch=>DragSend && Current.DragSendGroups;
    bool DragReceivesBatch=>DragReceive && Current.DragReceiveGroups;
    bool BatchSupported=>DragAvailable && dragPeer && CanPullGroups && otherBatch?.Version==1;
    bool CanDragBatch=>BatchSupported && DragSendsBatch && otherBatch!.Receive && remoteDragReceive;
    bool CanDropBatch=>BatchSupported && DragReceivesBatch && otherBatch!.Send && remoteDragSend;

    BatchOffer? BatchFrame()=>CanPullGroups ? new(1,DragSendsBatch,DragReceivesBatch):null;
    DragBatch BatchState()=>new(BatchSupported,DragSendsBatch,DragReceivesBatch,CanDragBatch,CanDropBatch,dragScan!=null);

    void BatchPermission(Command cmd)
    {
        bool sending=cmd.Action=="dragSendGroups";
        if(cmd.Value is not ("on" or "off"))return;
        bool allow=cmd.Value=="on";
        if(allow && (!BatchSupported || (sending ? !DragSend :
            !AtPointer && (DragDestination is not {} folder || OpenFolder(folder.Path)!=folder))))return;
        Replace(sending ? Current with {DragSendGroups=allow}:Current with {DragReceiveGroups=allow});
        if(!allow && ((sending ? dragFromHere:dragToHere) is {File.Entries:not 0} ||
            job is {Drag:true,View.Entries:>0} && sending==(job.DropLocation==null)))
            CancelDrag("已关闭批量拖放，整批已取消",true);
        if(allow && !sending)RecoverDrops();
        WakeDrag();
    }

    void ClearDragBatch()
    {
        dragScan?.Cancel();
        dragScan=null;
        dragBatch=null;
    }

    // The placeholder is local. Keep the latest point and pulse during the
    // scan. Only publish metadata to the peer after the entire selection fits.
    void BeginDragBatch(string token,DragPoint point,string[] paths)
    {
        dragFromHere=new(new(token,"正在核对所选项目",0,-1),point,1,"");
        var pending=dragScan=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        _=Task.Run(()=>{
            FileGroup? group=null;
            try{group=FileGroup.Scan(JsonSerializer.SerializeToUtf8Bytes(paths),pending.Token);}
            catch(Exception e)when(GroupError(e)){}
            lock(gate){
                using(pending){
                    if(dragScan!=pending)return;
                    dragScan=null;
                    if(group==null || pending.IsCancellationRequested || lifetime.IsCancellationRequested || !CanDragBatch ||
                        dragFromHere is not {} local || local.File.Token!=token ||
                        job!=null || Now-dragPulse>1200 || Now-dragStarted>60000){
                        CancelDrag("整批未发送，请检查名称、链接、隐藏项、访问权限和大小限制");
                    }else{
                        dragBatch=group;
                        dragFromHere=local with {
                            File=new(token,group.Name,group.Length,group.Count),Payload=group.PayloadLength
                        };
                    }
                    WakeDrag();
                    Publish();
                }
            }
        });
    }

    static bool DragInfoValid(DragFlight flight)
    {
        if(flight.File is not {} file || !DragToken(file.Token) || !PlainName(file.Name))return false;
        if(file.Entries==0)return file.Length is >=0 and <=MaxFile && flight.Payload==null;
        return file.Entries is >0 and <=FileGroup.MaxEntries && file.Length is >=5 and <=FileGroup.MaxWire &&
            flight.Payload is >=0 and <=FileGroup.MaxPayload &&
            file.Length-flight.Payload.Value is >=5 and <=FileGroup.MaxIndex+4;
    }
}
