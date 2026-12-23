using System;
using System.Threading;

namespace Devices;

// A ticket never leaves this process. Position, window, tab and path must
// all agree at release. A late result cannot arm a different drag.
sealed class WindowDrop
{
    internal sealed record Place(int Process,nint Window,nint View,string Path);
    internal sealed record Ticket(string Session,string Token,int Step,DragPoint Point,string Root,bool Released)
    {
        internal readonly CancellationTokenSource Stop=new();
        internal DesktopFileDrag.Target Answer(string path)=>new(Step,Released,path,true);
    }
    Ticket? ticket;
    Place? location;
    long due,deadline;
    bool requested;
    public bool Waiting{get;private set;}
    public string? Path=>location?.Path;
    public bool OutsideCard=>ticket!=null;

    public void Clear()
    {
        ticket?.Stop.Cancel();
        ticket=null;
        location=null;
        requested=Waiting=false;
    }
    public DesktopFileDrag.Target? Update(string session,DragView view,string root,bool enabled,
        DesktopFileDrag.Target card,long now)
    {
        if(!enabled || card.Path!=""){Clear();return card;}
        var prior=ticket;
        bool same=prior!=null && prior.Session==session && prior.Token==view.File.Token && prior.Step==view.Step &&
            prior.Point==view.Point && prior.Root==root;
        if(same && prior!.Released==view.Released)return null;
        var hover=same && !prior!.Released ? location:null;
        Clear();
        ticket=new(session,view.File.Token,view.Step,view.Point,root,view.Released);
        if(view.Released && hover==null)return ticket.Answer("");
        location=hover;
        Waiting=true;
        // Let rapid pointer motion settle before calling UI Automation.
        // The final verification of an approved point is always immediate.
        due=now+(view.Released ? 0 : root=="" ? 45 : 140);
        deadline=due+800;
        return null;
    }
    public Ticket? Next(long now)
    {
        if(!Waiting || requested || now<due || now>=deadline)return null;
        requested=true;
        return ticket;
    }
    public DesktopFileDrag.Target? Expire(long now,bool ready)
    {
        if(ticket==null || now<deadline || !Waiting && (ready || location==null || ticket.Released))return null;
        ticket.Stop.Cancel();
        Waiting=false;
        location=null;
        return ticket.Answer("");
    }
    public DesktopFileDrag.Target? Resolve(Ticket id,Place? result,long now)
    {
        if(!ReferenceEquals(ticket,id) || !requested || !Waiting)return null;
        if(now>=deadline || result==null || id.Released && result!=location)result=null;
        location=result;
        Waiting=false;
        deadline=now+1800;
        return id.Answer(Path??"");
    }
}
