#if WINDOWS
using System.Runtime.InteropServices;
using System.Text;

// Same CCD layout as HKCDisplaySwitch. Never save the temporary right-hand PiP layout.
sealed record Layout(byte[] Paths, byte[] Modes) {
    const int PathSize=72, ModeSize=64;
    const uint Active=2, Supplied=0x20, Validate=0x40, Apply=0x80, Save=0x200;
    static readonly string Root=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    static readonly string FileName=Path.Combine(Root,"DualDesk","dual.bin");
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
    string Model(int offset) {
        byte[] name=new byte[420];
        name[0]=2;name[4]=164;name[5]=1;
        Array.Copy(Paths,offset+20,name,8,12);
        Require(DisplayConfigGetDeviceInfo(name)==0);
        return Encoding.Unicode.GetString(name,164,256).Split('#').ElementAtOrDefault(1)?.ToUpperInvariant()??"";
    }
    int Source(int offset) {
        int index=BitConverter.ToInt32(Paths,offset+12);
        Require(index>=0 && index<Modes.Length/ModeSize && BitConverter.ToInt32(Modes,index*ModeSize)==1);
        return index*ModeSize;
    }
    int VerifyPair(bool physical) {
        Require(Paths.Length==2*PathSize && Modes.Length is >0 and <=8192 && Modes.Length%ModeSize==0);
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
        File.Move(tmp,FileName,true);
    }
    static Layout Saved() {
        byte[] Read(string file){
            Require(new FileInfo(file).Length<=16384);
            return File.ReadAllBytes(file);
        }
        if(!File.Exists(FileName)) return new(Read(Legacy("paths")),Read(Legacy("modes")));
        var data=Read(FileName);
        Require(data.Length>2*PathSize);
        return new(data[..(2*PathSize)],data[(2*PathSize)..]);
    }
    public static string Execute(string action,string before) {
        bool single=action is "Check" or "Dell";
        bool test=action is "Check" or "TestRestore";
        string goal=single?"Dell":"Dual";
        if(before==goal) return test?"Validated":goal;
        if(Screens.Read(out var primary,out _)!=before || primary?.Bounds!=new Rectangle(0,0,1080,1920))
            return "Blocked";
        try {
            var current=Current();
            Layout target;
            if(single) {
                target=current.Single(current.VerifyPair(false));
            } else {
                Require(current.Paths.Length==PathSize && current.Model(0)==Device.Primary);
                target=Saved();
                target.VerifyPair(true);
            }
            target.Set(Validate);
            if(test) return "Validated";
            Require(Screens.State()==before);
            if(single && !Wide.Running && !Wide.Pending) {
                current.VerifyPair(true);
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
