#if DEVICES
using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Drawing;
namespace Devices.FixedDisplay;
#endif
using System.Runtime.InteropServices;

static class Screens {
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct DeviceInfo {
        public int Size;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=32)] public string Name;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Description;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Id;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Key;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string? name,int index,ref DeviceInfo data,int flags);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern bool EnumDisplaySettings(string name,int mode,[In,Out] byte[] data);
    static DeviceInfo Blank() => new(){Size=Marshal.SizeOf<DeviceInfo>()};
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int ChangeDisplaySettingsEx(string name,byte[] mode,IntPtr window,uint flags,IntPtr param);
    public sealed record Display(string Name,System.Drawing.Rectangle Bounds,byte[] Mode) {
        public int Move(int x,int y) {
            var temp=(byte[])Mode.Clone();
            BitConverter.GetBytes(0x20).CopyTo(temp,72); // DM_POSITION only
            BitConverter.GetBytes(x).CopyTo(temp,76);
            BitConverter.GetBytes(y).CopyTo(temp,80);
            int test=ChangeDisplaySettingsEx(Name,temp,IntPtr.Zero,2,IntPtr.Zero);
            return test!=0 ? test : ChangeDisplaySettingsEx(Name,temp,IntPtr.Zero,0,IntPtr.Zero);
        }
    }
    public static string State() => Read(out _,out _);
    public static string Read(out Display? primary,out Display? secondary) {
        primary=secondary=null;
        int dell=0,hkc=0,active=0;
        for(int i=0;;i++) {
            var adapter=Blank();
            if(!EnumDisplayDevices(null,i,ref adapter,0)) break;
            if((adapter.Flags&1)==0) continue;
            active++;
            byte[] mode=new byte[220]; // DEVMODEW
            mode[68]=220;
            if(!EnumDisplaySettings(adapter.Name,-1,mode)) return "Blocked";
            int w=BitConverter.ToInt32(mode,172),h=BitConverter.ToInt32(mode,176);
            for(int j=0;;j++) {
                var monitor=Blank();
                if(!EnumDisplayDevices(adapter.Name,j,ref monitor,0)) break;
                if((monitor.Flags&1)==0) continue;
                string model=monitor.Id.Split('\\').ElementAtOrDefault(1)?.ToUpperInvariant() ?? "";
                var display=new Display(adapter.Name,new System.Drawing.Rectangle(BitConverter.ToInt32(mode,76),
                    BitConverter.ToInt32(mode,80),w,h),mode);
                #if DEVICES
                if(model!="" && model!=Device.Shared && (adapter.Flags&4)!=0 && display.Bounds.Location==Point.Empty) { dell++; primary=display; }
                #else
                if(model==Device.Primary && (adapter.Flags&4)!=0 && w<h) { dell++; primary=display; }
                #endif
                else if(model==Device.Shared && (adapter.Flags&4)==0 && w>h) { hkc++; secondary=display; }
                else return "Blocked";
            }
        }
        if(dell!=1 || hkc>1 || active!=dell+hkc) return "Blocked";
        return hkc==0 ? "Dell" : "Dual";
    }
}
