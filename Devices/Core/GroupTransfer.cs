using System.Text;
using System.Text.Json;

namespace Devices;

public sealed partial class Link
{
    bool CanGroups=>LocalEntry.Supported && FileClipboardAvailable && remoteClipboard?.Groups==1;
    bool CanPullGroups=>CanGroups && remoteClipboard?.Batch==1;
    static bool GroupError(Exception e)=>e is IOException or UnauthorizedAccessException or
        ArgumentException or NotSupportedException or JsonException or OperationCanceledException;

    void OfferGroup(Command cmd)
    {
        if(job!=null || !CanGroups || cmd.Data is not {Length:>0 and <=524288} paths)return;
        interruptedSend=null;
        var item=job=new Job(new(Guid.NewGuid().ToString("N"),"所选项目",0,0,"scan")){Worker=new()};
        var ct=item.Worker.Token;
        fileMessage="";
        _=Task.Run(()=>{
            try{
                var group=FileGroup.Scan(paths,ct);
                lock(gate){
                    if(job!=item || ct.IsCancellationRequested)return;
                    if(!CanGroups || online!=cmd.Id)throw new IOException();
                    if(!Current.SendGroupsTrusted || Current.Grants?.Contains(SendFile)!=true)
                        Remember(Current with {SendGroupsTrusted=true},SendFile);
                    item.Group=group;
                    item.View=new(item.View.Token,group.Name,group.Length,0,"offer",group.Count);
                    item.Contact=Now;
                    Publish();
                }
            }catch(Exception e)when(GroupError(e)){
                GroupFailed(item,"整批未发送。请检查名称、隐藏项、链接、访问权限和数量或大小限制。");
            }
        });
    }

    void GroupFailed(Job item,string message)
    {
        lock(gate)if(job==item){
            FinishFile(message);
            if(!item.Drag && item.Group!=null && item.Reference!=null && copiedFile?.Info.Token==item.Reference){
                InvalidateReference(true);
                clock++;
            }
            Publish();
        }
    }

    void ReceiveGroup(byte[] data,bool pull)
    {
        if(job==null || !CanGroups || job.Stream!=null)return;
        string parent=LocalEntry.Canonical(new UTF8Encoding(false,true).GetString(data));
        var grant=ReceivingGrant(job,parent,true);
        var save=new GroupReceive(parent,job.View.Name,Path.GetDirectoryName(file)!,grant);
        var spool=FileGroup.Scratch();
        try{
            if(!pull && (Current.GroupFolder!=parent || Current.Grants?.Contains(ReceiveFile)!=true))
            {
                Remember(Current with {GroupFolder=parent},ReceiveFile);
                ResetFolderSettings();
            }
        }catch{
            spool.Dispose();
            FinishFile("无法保存批量接收目录");
            throw;
        }
        job.Stream=spool;
        job.GroupTarget=save;
        if(!pull)job.View=job.View with {Phase="receive"};
        job.Contact=Now;
        fileMessage="";
    }

    // Packing and expansion run outside the connection lock. A late worker
    // can only commit its own still-active job.
    void StartPacking(Job item)
    {
        if(item.Group==null)throw new IOException();
        item.View=item.View with {Phase="pack"};
        item.Contact=Now;
        var ct=(item.Worker??=new()).Token;
        _=Task.Run(()=>{
            FileStream? stream=null;
            try{
                stream=item.Group.Pack(ct);
                lock(gate){
                    if(job!=item || ct.IsCancellationRequested)return;
                    item.Stream=stream;
                    stream=null;
                    item.View=item.View with {Phase="send"};
                    item.Contact=Now;
                    Publish();
                }
            }catch(Exception e)when(GroupError(e)){
                GroupFailed(item,"整批未发送。来源已更改或暂存空间不足，请重新选择。");
            }finally{stream?.Dispose();}
        });
        Publish();
    }

    void StartExpanding(Job item)
    {
        var output=item.GroupTarget ?? throw new IOException();
        var input=item.Stream ?? throw new IOException();
        var ct=(item.Worker??=new()).Token;
        item.View=item.View with {Phase="save"};
        item.Contact=Now;
        item.Stream=null;
        _=Task.Run(()=>{
            try{
                using(output){
                    using(input)output.Expand(input,item.View.Entries,ct);
                    lock(gate){
                        if(job!=item || ct.IsCancellationRequested)return;
                        CheckDragTarget(item);
                        string saved=output.Commit();
                        FinishFile("整批已校验并保存 · "+saved+
                            (output.WrapperLeft?" · 临时目录未完全清理，请核对接收目录":""),"done");
                        Publish();
                    }
                }
            }catch(Exception e)when(GroupError(e)){
                GroupFailed(item,output.Partial ? "部分文件可能已保存，请先核对落点。" : "整批未保存。请核对目录、清单和可用空间后重试。");
            }
        });
        Publish();
    }
}
