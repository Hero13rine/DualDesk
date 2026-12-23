namespace Devices;

public sealed record RetryView(string Token,string Name,long Length,int Entries=0)
{
    public string Detail=>Name+(Entries>0 ? $" · {Entries} 项" : "")+" · "+FileMeter.Size(Length);
}

// Keep only the original selection in memory. A retry requires a new local
// click, a new task ID and a fresh acceptance on the authenticated link.
public sealed partial class Link
{
    sealed record RetrySelection(string Device,string Epoch,long Until,RetryView Info,
        string Path,LocalEntry? Identity,long Stamp,long Created,FileGroup? Group);
    RetrySelection? interruptedSend;

    static LocalEntry? RetryIdentity(FileInfo info)
    {
        try{
            if(!LocalEntry.Supported || !UsableFolder(info.DirectoryName!) ||
               (info.Attributes&(FileAttributes.ReparsePoint|FileAttributes.Offline|FileAttributes.System))!=0)
                return null;
            return LocalEntry.Inspect(LocalEntry.Canonical(info.FullName),false);
        }catch(Exception e)when(GroupError(e)){return null;}
    }

    void RememberInterruptedSend()
    {
        if(job is not { Reference:null, View.Phase:"send" or "pack" } item ||
            item.Group==null && item.Identity==null || online=="" || suspended.Count>0)return;
        var view=item.View;
        var info=new RetryView(Guid.NewGuid().ToString("N"),view.Name,view.Length,view.Entries);
        interruptedSend=new(online,Current.Epoch,Now+ReferenceLifetime,info,
            item.Path,item.Identity,item.Stamp,item.Created,item.Group);
    }

    RetryView? RetryOption()
    {
        if(interruptedSend is not {} prior || Now>=prior.Until || !canFiles || job!=null ||
           online!=prior.Device || Current.Epoch!=prior.Epoch || Current.Grants?.Contains(SendFile)!=true ||
           (prior.Group==null ? !Current.SendFilesTrusted : !Current.SendGroupsTrusted || !CanGroups))return null;
        return prior.Info;
    }

    void RetryCommand(Command cmd)
    {
        if(interruptedSend is not {} prior || RetryOption() is not {} info || info.Token!=cmd.Value)return;
        interruptedSend=null;
        fileMessage="";
        if(cmd.Action=="dismissRetry")return;
        var fresh=new Job(new(Guid.NewGuid().ToString("N"),info.Name,info.Length,0,"offer",info.Entries)){
            Path=prior.Path,Stamp=prior.Stamp,Created=prior.Created,Group=prior.Group,Identity=prior.Identity
        };
        // Pack revalidates the exact stored list and every opened file off
        // the connection lock. Never enumerate the folder again on retry.
        if(prior.Group==null){
            try{VerifySource(fresh);}
            catch(Exception e)when(GroupError(e)){
                fresh.Hash.Dispose();
                fileMessage="原文件已更改或不可用，请重新选择";
                return;
            }
        }
        job=fresh;
    }
}
