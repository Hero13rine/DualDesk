using System.Runtime.InteropServices;

namespace Devices;

static class RemoteInput
{
    public static bool Returned(string previous, Snapshot state) =>
        !state.Across && state.Edge != "" && previous != "" && previous == state.InputSession;

    public static Command Toggle(Snapshot state) => state.InputWanted
        ? new("endInput","",state.InputSession)
        : new("startInput","",state.Online);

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
        [FieldOffset(12)] public uint KeyFlags;
    }

    [DllImport("user32.dll")]
    static extern uint SendInput(uint count, ref Input input, int size);
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    static extern int GetSystemMetrics(int index);
    public static (int Width,int Height) Desktop() => (GetSystemMetrics(78),GetSystemMetrics(79));

    public static bool Escape => GetAsyncKeyState(27) < 0;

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
            case "wheel":
                item.MouseFlags = 0x800;
                item.Data = s.X;
                break;
            case "button":
                item.MouseFlags = (s.X,s.Y) switch { (1,1) => 2, (1,0) => 4, (2,1) => 8, _ => 16 };
                break;
            case "key":
                item.Type = 1;
                item.VirtualKey = (ushort)s.X;
                item.KeyFlags = (s.Y == 0 ? 2u : 0u) | (s.X is >= 37 and <= 40 or 46 ? 1u : 0u);
                break;
            default: return false;
        }
        return SendInput(1,ref item,Marshal.SizeOf<Input>()) == 1;
    }
}
