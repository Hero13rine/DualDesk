#if DEVICES
using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Drawing;
namespace Devices.FixedDisplay;
#endif
#if WINDOWS
using System.Runtime.InteropServices;

// Temporary desktop on the existing DP output. Never save the temporary positions.
sealed class Wide : IDisposable {
    const uint Active=2, Supplied=0x20, Validate=0x40, Apply=0x80;
    const int PathBytes=72, ModeBytes=64;
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint count,[Out]byte[] paths,ref uint num,[Out]byte[] modes,IntPtr topology);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(uint count,byte[] paths,uint num,byte[] modes,uint flags);

    uint count,num;
    byte[] paths=[],modes=[];
    bool moved,owns;
    #if DEVICES
    internal static readonly string Marker=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DualDeskDevices","wide.pending");
    #else
    static readonly string Marker=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DualDesk","wide.pending");
    #endif
    public static bool Pending=>File.Exists(Marker);
    public static volatile bool Running=false;
    public static volatile string Stage="idle";
    Screens.Display? original;
    static string Describe(Rectangle r) => $"{r.Width}x{r.Height}@{r.X},{r.Y}";
    public static string Status(string state) {
        string bounds="-";
        if(Screens.Read(out var dell,out var hkc)==state && dell!=null)
            bounds=Describe(dell.Bounds)+(hkc==null?"":"/"+Describe(hkc.Bounds));
        return (state=="Dell"?"DellWide2":state)+"~fast-hd-v100-"+Stage+"~"+bounds;
    }
    public static void Recover() {
        if(!File.Exists(Marker)) return;
        var state=Screens.State();
        if(state=="Dell" || state=="Dual" && Agent.Execute("Dell")=="Dell") File.Delete(Marker);
    }
    public Rectangle Start() {
        Stage="precheck";
        if(Screens.State()!="Dell") throw new InvalidOperationException();
        File.WriteAllText(Marker,"Dell");
        owns=true;
        Stage="restore";
        var result=Agent.Execute("Restore");
        if(result!="Dual") { Stage="restore-"+result;throw new InvalidOperationException(); }
        Stage="enumerate";
        for(int attempt=0;attempt<20;attempt++) {
            Thread.Sleep(150);
            if(Screens.Read(out var dell,out var hkc)!="Dual" || dell==null || hkc==null ||
               dell.Bounds.Location!=Point.Empty || hkc.Bounds.Width>4096 || hkc.Bounds.Height>4096) continue;
            original=hkc;
            int right=dell.Bounds.Width;
            if(hkc.Bounds.X==right && hkc.Bounds.Y==0) return hkc.Bounds;
            Stage="move";
            int code=hkc.Move(right,0);
            if(code==0 && WaitForRight(right) is Rectangle placed) return placed;
            Stage="move-"+code+"-config";
            if(Screens.State()!="Dual") break;
            Reorder(right);
            if(WaitForRight(right) is Rectangle fallback) return fallback;
            Stage="position";
            break;
        }
        throw new InvalidOperationException();
    }
    static Rectangle? WaitForRight(int x) {
        for(int i=0;i<16;i++) {
            Thread.Sleep(125);
            if(Screens.Read(out var dell,out var hkc)=="Dual" && dell?.Bounds.Location==Point.Empty &&
                dell.Bounds.Right==x && hkc?.Bounds.X==x && hkc.Bounds.Y==0) return hkc.Bounds;
        }
        return null;
    }
    void Reorder(int primaryWidth) {
        if(GetDisplayConfigBufferSizes(Active,out count,out num)!=0 || count>32 || num>128) throw new InvalidOperationException();
        paths=new byte[count*PathBytes];modes=new byte[num*ModeBytes];
        if(QueryDisplayConfig(Active,ref count,paths,ref num,modes,IntPtr.Zero)!=0 || count!=2) throw new InvalidOperationException();
        int width=0,second=-1;
        for(int i=0;i<num;i++){
            int offset=i*ModeBytes;
            if(BitConverter.ToInt32(modes,offset)!=1) continue;
            int w=BitConverter.ToInt32(modes,offset+16),h=BitConverter.ToInt32(modes,offset+20);
            #if DEVICES
            if(BitConverter.ToInt32(modes,offset+28)==0 && BitConverter.ToInt32(modes,offset+32)==0) width=primaryWidth;
            else if(w>h) second=offset;
            #else
            if(w<h) width=w;
            if(w>h) second=offset;
            #endif
        }
        if(width<=0 || second<0) throw new InvalidOperationException();
        var temp=(byte[])modes.Clone();
        BitConverter.GetBytes(width).CopyTo(temp,second+28);
        BitConverter.GetBytes(0).CopyTo(temp,second+32);
        if(SetDisplayConfig(count,paths,num,temp,Supplied|Validate)!=0 ||
            SetDisplayConfig(count,paths,num,temp,Supplied|Apply)!=0) throw new InvalidOperationException();
        moved=true;
    }
    public void Dispose(){
        if(!owns) return;
        #if DEVICES
        if(Screens.State()=="Dual" && !Layout.MatchesSavedPair(true)) return;
        #endif
        if(moved && Screens.State()=="Dual") SetDisplayConfig(count,paths,num,modes,Supplied|Apply);
        if(original!=null && Screens.Read(out _,out var second)=="Dual" && second?.Name==original.Name &&
           second.Bounds.Location!=original.Bounds.Location) original.Move(original.Bounds.X,original.Bounds.Y);
        Recover();
    }
}
#endif
