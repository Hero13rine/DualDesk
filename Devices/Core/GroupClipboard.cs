using System.Text.Json;

namespace Devices;

public sealed partial class Link
{
    // These directions use the existing file grants but distinct, opt-in
    // clipboard sessions. Direct folder transfer alone cannot enable scanning.
    const string SendGroup="发送多项",ReceiveGroupRef="接收多项";
    string groupSendNonce="",groupReceiveNonce="",groupCopySession="",groupPasteSession="";
    CancellationTokenSource? groupScan;
    bool CanGroupClipboard=>CanPullGroups;
    static string Nonce(bool on,string old)=>!on ? "" : old=="" ? Guid.NewGuid().ToString("N") : old;

    void ConfigureGroupClipboard(string value)
    {
        var p=Current;
        var next=value switch {
            "send" when copyNonce!=""=>p with {CopyGroups=true},
            "stopSend"=>p with {CopyGroups=false},
            "receive" when pasteNonce!=""=>p with {PasteGroups=true},
            "stopReceive"=>p with {PasteGroups=false},
            _=>p
        };
        if(next==p)return;
        Replace(next);
        RefreshFileClipboard();
    }

    void RefreshGroupClipboard(Peer p)
    {
        string send=Nonce(LocalEntry.Supported && copyNonce!="" && p.CopyGroups,groupSendNonce);
        string receive=Nonce(LocalEntry.Supported && pasteNonce!="" && p.PasteGroups,groupReceiveNonce);
        if(groupSendNonce!=send || groupReceiveNonce!=receive)dirty=true;
        groupSendNonce=send;
        groupReceiveNonce=receive;
        string copy=CanGroupClipboard && copySession!="" && send!="" && remoteClipboard!.ReceiveGroup!=""
            ? send+remoteClipboard.ReceiveGroup : "";
        string paste=CanGroupClipboard && pasteSession!="" && receive!="" && remoteClipboard!.SendGroup!=""
            ? remoteClipboard.SendGroup+receive : "";
        if(copy!=groupCopySession){
            if(queued?.Value.Direction==SendGroup)queued=null;
            CancelGroupScan();
            if(copiedFile?.Group!=null)InvalidateReference(true);
            groupCopySession=copy;
        }
        if(paste!=groupPasteSession){
            if(partialClip?.Value.Direction==ReceiveGroupRef)partialClip=null;
            if(availableFile is {Entries:>0})InvalidateReference(false);
            groupPasteSession=paste;
        }
    }

    bool CancelGroupScan()
    {
        if(groupScan==null)return false;
        groupScan.Cancel();
        groupScan=null;
        return true;
    }

    void CopyGroupReference(byte[]? selection,string key)
    {
        if(selection is not {Length:>0 and <=524288} || groupCopySession=="" || key!=groupCopySession)return;
        var pending=groupScan=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        long revision=clock,until=Now+ReferenceLifetime;
        fileMessage="";
        _=Task.Run(()=>{
            FileGroup? group=null;
            try{
                group=FileGroup.Scan(selection,pending.Token);
            }catch(Exception e)when(GroupError(e)){}
            lock(gate){
                using(pending){
                    if(groupScan!=pending)return;
                    groupScan=null;
                    if(groupCopySession!=key || clock!=revision){Publish();return;}
                    fileMessage="无法共享这批文件。请检查名称、链接、隐藏项、权限及数量或大小限制。";
                    if(group!=null && !pending.IsCancellationRequested && Now<until){
                        var item=new FileReference(Guid.NewGuid().ToString("N"),group.Name,group.Length,group.Count);
                        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(item);
                        if(bytes.Length<=Limit(SendGroup)){
                            copiedFile=new(item,"",0,0,group);
                            copiedUntil=until;
                            // The invalidation may have reached the peer before
                            // the scan finished. Announce with a fresh revision.
                            queued=new(new(SendGroup,key,bytes),++clock);
                            fileMessage="";
                        }
                    }
                    Publish();
                }
            }
        });
    }
}
