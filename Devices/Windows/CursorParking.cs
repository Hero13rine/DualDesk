using System;
using System.Drawing;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace Devices;

// ShowCursor only affects the caller's input queue. As in Deskflow's
// MSWindowsDesks, use a one-pixel window under the inactive pointer.
// Do not move the pointer, capture input, or replace any system cursors.
sealed class CursorParking : Forms.NativeWindow, IDisposable
{
    readonly Forms.Timer watch = new() { Interval = 25 };
    Point parked;
    string previous = "";

    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr shape);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr handle, uint color, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);

    public CursorParking()
    {
        watch.Tick += (_,_) => {
            if (Forms.Cursor.Position != parked || WindowFromPoint(parked) != Handle) Restore();
        };
    }

    public void Update(Snapshot state)
    {
        if (state.Across || state.InputSession == "" || state.Edge == "") Restore();
        else if (RemoteInput.Returned(previous,state)) Park();
        previous = state.Across ? state.InputSession : "";
    }

    internal void Park()
    {
        if (watch.Enabled || Forms.Control.MouseButtons != Forms.MouseButtons.None) return;
        parked = Forms.Cursor.Position;
        if (Handle == IntPtr.Zero)
        {
            CreateHandle(new Forms.CreateParams {
                Style = unchecked((int)0x80000000), // WS_POPUP
                ExStyle = 0x08000000 | 0x80000 | 0x80, // NOACTIVATE, LAYERED, TOOLWINDOW
                Width = 1, Height = 1
            });
            if (!SetLayeredWindowAttributes(Handle,0,1,2)) { DestroyHandle(); return; }
        }
        // HWND_TOPMOST, SWP_NOACTIVATE | SWP_SHOWWINDOW
        if (!SetWindowPos(Handle,new IntPtr(-1),parked.X,parked.Y,1,1,0x50)) return;
        // A stationary pointer may never generate WM_SETCURSOR. Set its
        // shape now, only while our window owns the pixel under it.
        if (Forms.Cursor.Position == parked && WindowFromPoint(parked) == Handle)
            SetCursor(IntPtr.Zero);
        watch.Start();
    }

    internal void Restore()
    {
        if (!watch.Enabled) return;
        watch.Stop();
        SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x97); // HIDEWINDOW, no activate/move/size/z-order
    }

    protected override void WndProc(ref Forms.Message m)
    {
        if (m.Msg == 0x20) // WM_SETCURSOR
        {
            SetCursor(IntPtr.Zero);
            m.Result = new IntPtr(1);
            return;
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        Restore();
        watch.Dispose();
        if (Handle != IntPtr.Zero) DestroyHandle();
    }
}
