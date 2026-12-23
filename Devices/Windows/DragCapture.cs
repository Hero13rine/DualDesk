using System;

namespace Devices;

// One local OS copy drag owns the source surface until the OS drop callback,
// a cancel followed by button-up, or a bounded fail-safe. No button is injected.
internal readonly record struct DragContact(long Now,bool Down,bool Safe,bool Desktop=true);

internal sealed class DragCapture(FileDragGesture gesture,long start)
{
    public FileDragGesture Gesture=>gesture;
    public bool Tracking {get;private set;}=true;
    public bool Shielding {get;private set;}
    public bool ReturnHome {get;private set;}
    (int X,int Y)? pending;
    public bool Ready=>Tracking && pending==null && gesture.Ready;
    bool received;
    readonly long started=start;
    long nextPulse=start+180,lastMove=start,until;
    long? released;

    public void Cancel(DragContact sample)
    {
        if(!Tracking)return;
        Tracking=false;
        gesture.Cancel();
        Shielding=sample.Down && sample.Desktop;
        until=sample.Now+5000;
    }
    bool Current(DragContact sample)
    {
        if(!Tracking)return false;
        if(!sample.Safe || !sample.Desktop || sample.Now-started>=60000 ||
            !received && sample.Now-started>=1000 ||
            released is {} up && (sample.Down || sample.Now-up>=250)){
            Cancel(sample);
            return false;
        }
        return true;
    }
    public void Observe(DragView? view,bool permitted,DragContact sample)
    {
        if(!Current(sample))return;
        if(!permitted || received && view?.File.Token!=gesture.Token){Cancel(sample);return;}
        if(view?.File.Token!=gesture.Token)return;
        received=true;
        gesture.Update(view);
    }
    public void Tick(DragContact sample)
    {
        if(Shielding){
            if(!sample.Down || !sample.Desktop || sample.Now>=until)Shielding=false;
            return;
        }
        if(!Current(sample))return;
        // The desktop can report button-up just before the native drop event.
        if(!sample.Down){released??=sample.Now;return;}
        if(pending is {} move && sample.Now-lastMove>=12 && !Move(move.X,move.Y,sample))return;
        if(sample.Now>=nextPulse){gesture.Pulse();nextPulse=sample.Now+180;}
    }
    public bool Move(int x,int y,DragContact sample)
    {
        if(!Current(sample))return false;
        if(!gesture.Began)return true;
        // A burst may end before another DragOver arrives. Keep only the last
        // valid position, but handle a return through the seam at once.
        if(sample.Now-lastMove<12 && gesture.Project(x,y) is {} next){
            pending=next==gesture.Point ? null:(x,y);
            return true;
        }
        pending=null;
        lastMove=sample.Now;
        if(gesture.Move(x,y))return true;
        ReturnHome=sample.Down;
        Cancel(sample);
        return false;
    }
    public bool Drop(int x,int y,FileDragGesture.DragChoice? choice,DragContact sample)
    {
        if(!Current(sample))return false;
        if(!Ready && !gesture.FinishAtPointer){Cancel(sample);return false;}
        bool result=gesture.Drop(x,y,choice);
        Tracking=false;
        ReturnHome=!sample.Down;
        return result;
    }
}
