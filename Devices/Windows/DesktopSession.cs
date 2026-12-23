using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace Devices;

// Do not wait for a future lock event to protect an already locked startup.
// Keep the Link paused until the observers are installed and WTS agrees.
sealed class DesktopSession : IDisposable
{
    public const string Desktop="desktop";
    readonly Link link;
    readonly object gate=new();
    readonly Timer retry;
    bool blocked=true,disposed;

    public DesktopSession(Link link)
    {
        this.link=link;
        SystemEvents.SessionSwitch+=Session;
        SystemEvents.PowerModeChanged+=Power;
        retry=new Timer(_=>Refresh(),null,2000,2000);
        Refresh();
    }

    // Only read Level and the leading session metadata, not user or domain strings.
    // WTSSessionInfoEx has an 8-byte-aligned union on our Windows x64 target.
    [DllImport("wtsapi32.dll",ExactSpelling=true)]
    static extern bool WTSQuerySessionInformationW(IntPtr server,int session,int info,out IntPtr data,out uint length);
    [DllImport("wtsapi32.dll",ExactSpelling=true)]
    static extern void WTSFreeMemory(IntPtr data);

    internal static bool Active(IntPtr data,uint length,int current)
        => current>0 && data!=IntPtr.Zero && length>=20 && Marshal.ReadInt32(data)==1 &&
            Marshal.ReadInt32(data,8)==current && Marshal.ReadInt32(data,12)==0 && Marshal.ReadInt32(data,16)==1;

    [DllImport("kernel32.dll",ExactSpelling=true)]
    static extern bool ProcessIdToSessionId(int process,out int session);

    internal static bool Available()
    {
        const int currentSession=-1,sessionInfoEx=25;
        if(!Environment.Is64BitProcess ||
            !WTSQuerySessionInformationW(IntPtr.Zero,currentSession,sessionInfoEx,out var data,out var size))return false;
        try {
            // Process.SessionId can enumerate all processes. This check runs
            // on the UI thread during dragging and must stay local to our PID.
            return ProcessIdToSessionId(Environment.ProcessId,out int session) && Active(data,size,session);
        } finally { WTSFreeMemory(data); }
    }

    void Refresh()
    {
        lock(gate){
            if(disposed) return;
            bool next=!Available();
            if(blocked==next)return;
            blocked=next;
            link.Run(new(blocked ? "suspend":"resume",Desktop));
        }
    }

    void Notify(string reason,bool pause)
    {
        lock(gate){
            if(disposed)return;
            // Re-check while the corresponding lock / sleep / disconnect is
            // still held. A resume event alone cannot reopen a locked desktop.
            if(!pause) Refresh();
            link.Run(new(pause ? "suspend":"resume",reason));
        }
    }
    void Session(object sender,SessionSwitchEventArgs e)
    {
        switch(e.Reason){
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.SessionLogoff: Notify("lock",true);break;
            case SessionSwitchReason.SessionUnlock: Notify("lock",false);break;
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect: Notify("session",true);break;
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect: Notify("session",false);break;
        }
    }
    void Power(object sender,PowerModeChangedEventArgs e)
    {
        if(e.Mode==PowerModes.Suspend) Notify("sleep",true);
        if(e.Mode==PowerModes.Resume) Notify("sleep",false);
    }
    public void Dispose()
    {
        lock(gate) disposed=true;
        retry.Dispose();
        SystemEvents.SessionSwitch-=Session;
        SystemEvents.PowerModeChanged-=Power;
    }
}
