#if WINDOWS
using System.Buffers.Binary;
using System.Runtime.InteropServices;

sealed class DesktopInput(Rectangle screen) : IDisposable {
    [StructLayout(LayoutKind.Explicit,Size=40)]
    struct Input {
        [FieldOffset(0)] public uint type;
        [FieldOffset(8)] public ushort vk;
        [FieldOffset(10)] public ushort scan;
        [FieldOffset(12)] public uint flags;
        [FieldOffset(16)] public int wheel;
        [FieldOffset(20)] public uint mouse;
    }
    [DllImport("user32.dll")] static extern uint SendInput(uint count,Input[] inputs,int size);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window,uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point point,uint flags);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    readonly HashSet<uint> held=new();
    bool focused;
    static bool Send(params Input[] items) => SendInput((uint)items.Length,items,40)==items.Length;
    bool OverScreen() => GetCursorPos(out var p) && screen.Contains(p);
    public void Release() {
        focused=false;
        foreach(var down in held) Send(new Input{mouse=down*2});
        held.Clear();
    }
    public void Dispose()=>Release();
    public void Apply(byte[] command) {
        var op=command[0];
        ushort a=BinaryPrimitives.ReadUInt16BigEndian(command.AsSpan(1)), b=BinaryPrimitives.ReadUInt16BigEndian(command.AsSpan(3));
        if(op==13) { Release();return; }
        if(op is >=3 and <=7) {
            if(op==3 && !focused) return;
            var point=new Point(screen.X+(a*(screen.Width-1)+32767)/65535,screen.Y+(b*(screen.Height-1)+32767)/65535);
            if(!SetCursorPos(point.X,point.Y) || !OverScreen()) { Release();return; }
            if(op==3) return;
            uint down=op<=5 ? 2u:8u;
            if(op is 4 or 6) {
                if(!held.Contains(down) && Send(new Input{mouse=down})) { held.Add(down);focused=true; }
            } else if(held.Contains(down) && Send(new Input{mouse=down*2})) held.Remove(down);
            return;
        }
        if(!focused || !OverScreen()) { Release();return; }
        if(op==11) { Send(new Input{mouse=0x800,wheel=Math.Clamp((int)(short)a,-1200,1200)});return; }
        if(op is not (8 or 9 or 12)) return;
        IntPtr monitor=MonitorFromPoint(screen.Location,0), foreground=GetForegroundWindow();
        if(monitor==IntPtr.Zero || foreground==IntPtr.Zero || MonitorFromWindow(foreground,0)!=monitor) return;
        if(op==8) {
            if(a>=32 && a!=127) Send(new Input{type=1,scan=a,flags=4},new Input{type=1,scan=a,flags=6});
        } else if(op==9 && (a is 8 or 9 or 13 or 27 or 32 or >=33 and <=40 or 46 or >=48 and <=57 or >=65 and <=90 or >=112 and <=123)) {
            var keys=new List<Input>();
            if((b&1)!=0) keys.Add(new Input{type=1,vk=17});
            if((b&2)!=0) keys.Add(new Input{type=1,vk=16});
            uint extended=a is >=33 and <=40 or 46 ? 1u:0u;
            keys.Add(new Input{type=1,vk=a,flags=extended});keys.Add(new Input{type=1,vk=a,flags=extended|2});
            if((b&2)!=0) keys.Add(new Input{type=1,vk=16,flags=2});
            if((b&1)!=0) keys.Add(new Input{type=1,vk=17,flags=2});
            Send(keys.ToArray());
        } else if(op==12 && a is >=0xd800 and <=0xdbff && b is >=0xdc00 and <=0xdfff) {
            Send(new Input{type=1,scan=a,flags=4},new Input{type=1,scan=a,flags=6},new Input{type=1,scan=b,flags=4},new Input{type=1,scan=b,flags=6});
        }
    }
}
#endif
