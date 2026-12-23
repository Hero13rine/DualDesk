namespace Devices;

// Each TLS connection learns its own payload size. File and picture exchange
// separate headers, so both sides can agree on a size without a new handshake.
internal sealed class TransferBudget
{
    const int MinKiB=8, MaxKiB=64;
    int next=16,fast,used,headroom;
    bool wasCombined,slow;
    internal enum Slot { Both, Picture, File }
    Slot nextSlot=Slot.Picture;
    internal Slot Proposal => slow && next==MinKiB ? nextSlot : Slot.Both;
    internal Slot Selected {get;private set;}

    // A missing field is an older peer. Never skip an exchange unless
    // both input frames explicitly choose the same slot for this round.
    internal void Select(Slot local,Slot remote)
    {
        if(remote is not (Slot.Both or Slot.Picture or Slot.File))throw new InvalidDataException();
        Selected=local==remote ? local : Slot.Both;
        if(Selected!=Slot.Both)nextSlot=Selected==Slot.Picture ? Slot.File : Slot.Picture;
    }
    internal int Limit {get;private set;}
    internal bool FileAdvanced {get;private set;}

    // Reuse an unused picture slot. A sustained fast link may carry a full
    // file block alongside a 32 KiB picture, never two 64 KiB payloads.
    internal int FileLimit => Selected!=Slot.Both || !wasCombined || Limit==128 ? Limit :
        used==0 || headroom>=3 && Limit==32 ? Limit*2 : Limit;

    internal void Begin(bool interactive,bool combined,bool fileStarting=false)
    {
        used=0;
        FileAdvanced=false;
        // A second large stream can double the time before the next input frame.
        // Start conservatively, even if the previous picture arrived quickly.
        if(interactive && fileStarting){
            // Picture-only rounds while waiting for a destination cannot
            // establish the speed of two simultaneous payloads.
            next=MinKiB;
            fast=headroom=0;
        }
        else if(combined && !wasCombined){next=Math.Min(next,16);fast=headroom=0;}
        wasCombined=combined;
        Limit=Selected!=Slot.Both ? MinKiB : !interactive ? 128 : combined ? next/2 : next;
    }

    internal static int Count(int proposed,int local,int remote)
    {
        if(proposed<0 || !Valid(local) || !Valid(remote))throw new InvalidDataException();
        // A missing field is an older peer. It still expects the full block.
        return local==0 || remote==0 ? proposed : Math.Min(proposed,Math.Min(local,remote)*1024);
    }
    static bool Valid(int n)=>n is 0 or 4 or 8 or 16 or 32 or 64 or 128;

    internal void Charge(int count)=>used+=count;
    internal void ChargeFile(int count){
        Charge(count);
        FileAdvanced=count>0;
    }
    internal void Finish(double milliseconds)
    {
        Selected=Slot.Both;
        // Hysteresis keeps the two endpoints from switching modes on
        // each short final fragment. A fast round restores parallel progress.
        slow=wasCombined && used>0 && (milliseconds>115 || slow && milliseconds>=70);
        if(used==0)return;
        headroom=milliseconds<30 && used>=32*1024 ? Math.Min(headroom+1,3) : 0;
        if(milliseconds>115){
            fast=0;
            int goal=Math.Max(MinKiB,(int)(used/1024.0*95/milliseconds));
            while(next>goal)next/=2;
        }
        else if(milliseconds<48 && used>=next*512){
            if(++fast>=2){next=Math.Min(MaxKiB,next*2);fast=0;}
        }
        else fast=0;
    }
}
