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
using System.Text;

// Same CCD layout as HKCDisplaySwitch. Never save the temporary right-hand PiP layout.
sealed record Layout(byte[] Paths, byte[] Modes) {
    const int PathSize=72, ModeSize=64;
    const uint Active=2, Supplied=0x20, Validate=0x40, Apply=0x80, Save=0x200;
    static readonly string Root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    #if DEVICES
    static readonly string FileName=Path.Combine(Root,"DualDeskDevices","dual.bin");
    #else
    static readonly string FileName=Path.Combine(Root,"DualDesk","dual.bin");
    #endif
    static string Legacy(string ext)=>Path.Combine(Root,"HKCDisplaySwitch","dual."+ext);
    [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags,out uint paths,out uint modes);
    [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint flags,ref uint count,[Out]byte[] paths,ref uint num,[Out]byte[] modes,IntPtr topology);
    [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo([In,Out]byte[] info);
    [DllImport("user32.dll")] static extern int SetDisplayConfig(uint count,byte[] paths,uint num,byte[] modes,uint flags);
    static void Require(bool ok){if(!ok) throw new InvalidDataException();}
    static Layout Current() {
        Require(GetDisplayConfigBufferSizes(Active,out uint n,out uint m)==0 && n<=32 && m<=128);
        byte[] paths=new byte[n*PathSize],modes=new byte[m*ModeSize];
        Require(QueryDisplayConfig(Active,ref n,paths,ref m,modes,IntPtr.Zero)==0);
        return new(paths[..((int)n*PathSize)],modes[..((int)m*ModeSize)]);
    }
    string PathName(int offset) {
        byte[] name=new byte[420];
        name[0]=2;name[4]=164;name[5]=1;
        Array.Copy(Paths,offset+20,name,8,12);
        Require(DisplayConfigGetDeviceInfo(name)==0);
        return Encoding.Unicode.GetString(name,164,256).TrimEnd('\0');
    }
    string Model(int offset)=>PathName(offset).Split('#').ElementAtOrDefault(1)?.ToUpperInvariant()??"";
    #if DEVICES
    string Key(int offset){
        var path=PathName(offset);
        Require(path.Length>0 && Model(offset)!="");
        return ScreenService.KeyForPath(path);
    }
    DisplayPlan PlanFor(MonitorRect main){
        int d=VerifyPair(true),h=PathSize-d;
        int src=Source(d),ext=Source(h);
        int Read(int off)=>BitConverter.ToInt32(Modes,off);
        int w=Read(src+16),height=Read(src+20);
        Require(Key(d)==main.Key && ((w==main.W && height==main.H) || (w==main.H && height==main.W)));
        var plan=new DisplayPlan(main,new MonitorRect(Key(h),Read(ext+28),Read(ext+32),Read(ext+16),Read(ext+20)));
        Require(plan.Valid());
        return plan;
    }
    // Pending markers authorize cleanup only for the original local displays.
    public static bool MatchesSavedPair(bool allowTemporary){
        try {
            var current=ScreenService.Current(true);
            if(current.Length!=2) return false;
            var plan=Saved().PlanFor(current.Single(m=>m.X==0 && m.Y==0));
            return plan.Matches(current,"dual") || allowTemporary && plan.Matches(current,"wide");
        } catch {return false;}
    }
    public static DisplayPlan? ReadPlan(){
        try {
            var screens=ScreenService.Current(true);
            Require(screens.Length==1);
            var saved=Saved();
            var plan=saved.PlanFor(screens.Single());
            saved.Set(Validate);
            return plan;
        } catch {return null;}
    }
    #endif
    int Source(int offset) {
        int index=BitConverter.ToInt32(Paths,offset+12);
        Require(index>=0 && index<Modes.Length/ModeSize && BitConverter.ToInt32(Modes,index*ModeSize)==1);
        return index*ModeSize;
    }
    int VerifyPair(bool physical) {
        Require(Paths.Length==2*PathSize && Modes.Length is >0 and <=8192 && Modes.Length%ModeSize==0);
        #if DEVICES
        int dell=Model(0)==Device.Shared?PathSize:0;
        int hkc=PathSize-dell;
        Require(Model(dell)!="" && Model(dell)!=Device.Shared && Model(hkc)==Device.Shared);
        int d=Source(dell),h=Source(hkc);
        int Read(int i)=>BitConverter.ToInt32(Modes,i);
        Require(d!=h && Read(d+28)==0 && Read(d+32)==0);
        Require(Read(d+16) is >=64 and <=8192 && Read(d+20) is >=64 and <=8192);
        Require(Read(h+16)>Read(h+20) && Read(h+16)<=4096 && Read(h+20)>=64 && Read(h+20)%4==0);
        if(physical) Require(Read(h+28)==-Read(h+16) || Read(h+28)==Read(d+16) || Read(h+28)==Read(d+20));
        #else
        int dell=Model(0)==Device.Primary?0:PathSize;
        int hkc=PathSize-dell;
        Require(Model(dell)==Device.Primary && Model(hkc)==Device.Shared);
        int d=Source(dell),h=Source(hkc);
        int Read(int i)=>BitConverter.ToInt32(Modes,i);
        // CCD may report native landscape pixels for a rotated Dell.
        // Screens.Read separately checks the active desktop orientation.
        Require((Read(d+16),Read(d+20)) is (1920,1080) or (1080,1920));
        Require(Read(d+28)==0 && Read(d+32)==0);
        Require(Read(h+16)==2560 && Read(h+20)==1440);
        if(physical) Require(Read(h+28)==-2560 && Read(h+32)==0);
        #endif
        return dell;
    }
    Layout Single(int dell) {
        byte[] p=Paths[dell..(dell+PathSize)],s=new byte[2*ModeSize];
        for(int i=0;i<2;i++) {
            int off=12+i*20,index=BitConverter.ToInt32(p,off);
            Require(index>=0 && index<Modes.Length/ModeSize);
            Array.Copy(Modes,index*ModeSize,s,i*ModeSize,ModeSize);
            BitConverter.GetBytes(i).CopyTo(p,off);
        }
        return new(p,s);
    }
    void Set(uint flags) => Require(SetDisplayConfig((uint)Paths.Length/PathSize,Paths,(uint)Modes.Length/ModeSize,Modes,Supplied|flags)==0);
    void Store() {
        string tmp=FileName+".tmp";
        File.WriteAllBytes(tmp,[..Paths,..Modes]);
        #if DEVICES
        if(File.Exists(FileName) && !File.ReadAllBytes(FileName).SequenceEqual(File.ReadAllBytes(tmp)))
            File.Copy(FileName,FileName+"."+Guid.NewGuid().ToString("N")+".bak");
        #endif
        File.Move(tmp,FileName,true);
    }
    static Layout Saved() {
        byte[] Read(string file){
            Require(new FileInfo(file).Length<=16384);
            return File.ReadAllBytes(file);
        }
        var source=FileName;
        #if DEVICES
        if(!File.Exists(source)) source=Path.Combine(Root,"DualDesk","dual.bin");
        #endif
        if(!File.Exists(source)) return new(Read(Legacy("paths")),Read(Legacy("modes")));
        var data=Read(source);
        Require(data.Length>2*PathSize);
        return new(data[..(2*PathSize)],data[(2*PathSize)..]);
    }
    public static string Execute(string action,string before) {
        bool single=action is "Check" or "Dell";
        bool test=action is "Check" or "TestRestore";
        string goal=single?"Dell":"Dual";
        if(before==goal) return test?"Validated":goal;
        #if DEVICES
        if(Screens.Read(out var primary,out _)!=before || primary?.Bounds.Location!=Point.Empty) return "Blocked";
        #else
        if(Screens.Read(out var primary,out _)!=before || primary?.Bounds!=new Rectangle(0,0,1080,1920))
            return "Blocked";
        #endif
        try {
            var current=Current();
            Layout target;
            if(single) {
                target=current.Single(current.VerifyPair(false));
            } else {
                #if DEVICES
                Require(current.Paths.Length==PathSize);
                target=Saved();
                var main=ScreenService.Current(true).Single();
                Require(current.Key(0)==main.Key);
                target.PlanFor(main);
                #else
                Require(current.Paths.Length==PathSize && current.Model(0)==Device.Primary);
                target=Saved();
                target.VerifyPair(true);
                #endif
            }
            target.Set(Validate);
            if(test) return "Validated";
            Require(Screens.State()==before);
            #if DEVICES
            if(single && (Wide.Pending || Controller.DualPending) && !MatchesSavedPair(Wide.Pending)) return "Blocked";
            if(single && !Wide.Running && !Wide.Pending && !Controller.DualPending) {
            #else
            if(single && !Wide.Running && !Wide.Pending) {
            #endif
                current.VerifyPair(true);
                #if DEVICES
                var pair=ScreenService.Current(true);
                var main=pair.Single(m=>m.X==0 && m.Y==0);
                Require(current.PlanFor(main).Matches(pair,"dual"));
                #endif
                current.Store();
            }
            if(!single) target.Store();
            target.Set(Apply|Save);
            for(int i=0;i<24;i++){
                Thread.Sleep(150);
                if(Screens.State()==goal) return goal;
            }
            return "Unknown";
        } catch(FileNotFoundException){return "Missing";}
          catch(DirectoryNotFoundException){return "Missing";}
          catch(Exception){return "Failed";}
    }
}
#endif
