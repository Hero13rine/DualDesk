using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;

namespace Devices;

// A displacement is local only if no peer move separates the two samples.
// Read the revision before GetCursorPos and validate it after checking ownership.
readonly record struct PointerSample(Point Position, int Revision)
{
    public bool EnterFrom(PointerSample previous, int latest, SeamTravel travel) =>
        previous.Revision == Revision && Revision == latest &&
        travel.Enter(Position.X,Position.Y,Position.X-previous.Position.X,Position.Y-previous.Position.Y,false);
}

static class RemoteInput
{
    static int moveRevision;
    public static int MoveRevision => Volatile.Read(ref moveRevision);

    public static bool Returned(string previous, Snapshot state) =>
        !state.Across && state.Edge != "" && previous != "" && previous == state.InputSession;

    public static Command Toggle(Snapshot state) => state.InputWanted
        ? new("endInput","",state.InputSession)
        : state.InputRequests ? new("acceptInput",state.InputRequest,state.Online)
        : new("enableInput","",state.Online);

    // Native INPUT union on the win-x64 target.
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input
    {
        [FieldOffset(0)] public uint Type;
        [FieldOffset(8)] public int X;
        [FieldOffset(12)] public int Y;
        [FieldOffset(16)] public int Data;
        [FieldOffset(20)] public uint MouseFlags;
        [FieldOffset(8)] public ushort VirtualKey;
        [FieldOffset(10)] public ushort ScanCode;
        [FieldOffset(12)] public uint KeyFlags;
    }

    [DllImport("user32.dll")]
    static extern uint MapVirtualKeyW(uint code, uint mode);
    [DllImport("user32.dll")]
    static extern uint SendInput(uint count, ref Input input, int size);
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);
    public static (int Width,int Height) Desktop() => (GetSystemMetrics(78),GetSystemMetrics(79));

    public static bool Escape => GetAsyncKeyState(27) < 0;

    [DllImport("user32.dll")] static extern System.IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern System.IntPtr MonitorFromWindow(System.IntPtr window,uint flags);
    [DllImport("user32.dll")] static extern System.IntPtr MonitorFromPoint(System.Drawing.Point point,uint flags);
    public static bool Focused(MonitorRect screen)
    {
        var monitor=MonitorFromPoint(new(screen.X+screen.W/2,screen.Y+screen.H/2),0);
        var window=GetForegroundWindow();
        return monitor!=System.IntPtr.Zero && window!=System.IntPtr.Zero && MonitorFromWindow(window,0)==monitor;
    }
    [DllImport("user32.dll",EntryPoint="SendInput")]
    static extern uint SendText(uint count,Input[] items,int size);
    public static bool Send(Stroke s)
    {
        Input item = default;
        switch (s.Kind)
        {
            case "move":
                item.MouseFlags = 0x8000 | 0x4000 | 1; // absolute, virtual desktop
                item.X = s.X;
                item.Y = s.Y;
                break;
            case "wheel": case "horizontal":
                item.MouseFlags = s.Kind == "wheel" ? 0x800u : 0x1000u;
                item.Data = s.X;
                break;
            case "button":
                item.MouseFlags = (s.X,s.Y) switch { (1,1) => 2, (1,0) => 4, (2,1) => 8, (2,0) => 16,
                    (3,1) => 32, (3,0) => 64, (_,1) => 128, _ => 256 };
                if (s.X >= 4) item.Data = s.X - 3;
                break;
            case "unicode":
                var units=char.ConvertFromUtf32(s.X);
                var items=new Input[units.Length*2];
                for(int i=0;i<items.Length;i++)
                    items[i]=new Input{Type=1,ScanCode=units[i/2],KeyFlags=i%2==0 ? 4u:6u};
                return SendText((uint)items.Length,items,Marshal.SizeOf<Input>())==items.Length;
            case "key":
                item.Type = 1;
                item.VirtualKey = (ushort)s.X;
                item.ScanCode = (ushort)(MapVirtualKeyW(item.VirtualKey,0) & 255);
                item.KeyFlags = (s.Y == 0 ? 2u : 0u) | (s.X is >= 33 and <= 40 or 45 or 46 or 91 or 111 or 144 ? 1u : 0u);
                break;
            default: return false;
        }
        if (SendInput(1,ref item,Marshal.SizeOf<Input>()) != 1) return false;
        if (s.Kind == "move") Interlocked.Increment(ref moveRevision);
        return true;
    }
}
