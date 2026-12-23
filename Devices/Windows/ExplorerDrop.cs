using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Threading;
using System.Threading.Tasks;
using Pixel=System.Drawing.Point;

namespace Devices;

// Read only the visible file list under the virtual pointer. No selection,
// window title, address bar, simulated click or keyboard shortcut is used.
static class ExplorerDrop
{
    // UI Automation stays on the MTA worker. Explorer's IShellView.GetWindow
    // can return RPC_E_CANTCALLOUT_ININPUTSYNCCALL there. Keep the browser,
    // view and folder on one pumping STA, away from both desktop UI threads.
    static readonly Lazy<Task<Dispatcher>> shellThread=new(()=>{
        var started=new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>{
            started.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        }){IsBackground=true,Name="DualDesk Explorer folders"};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return started.Task;
    });

    internal static T ShellQuery<T>(Func<T> read)=>
        shellThread.Value.GetAwaiter().GetResult().Invoke(read);

    internal sealed record Area(int Process,nint Window,nint View,bool Desktop=false,string? Item=null);
    internal sealed record Folder(nint Window,nint View,string Path);

    internal static bool Background(Area area,int process,ControlType type,bool visible)=>
        area.Process==process && visible && (type==ControlType.List || type==ControlType.DataGrid);

    internal static WindowDrop.Place? Match(Area area,string root,IEnumerable<Folder> views)
    {
        WindowDrop.Place? match=null;
        foreach(var entry in views){
            if(entry.Window!=area.Window || entry.View!=area.View)continue;
            string path=entry.Path;
            if(match!=null || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\") || path.StartsWith("//") ||
                path.Length<3 || !char.IsAsciiLetter(path[0]) || path[1]!=':' || path[2]!='\\' ||
                path.AsSpan(2).Contains(':') || path.Contains('/'))return null;
            string full=Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            const StringComparison comparison=StringComparison.OrdinalIgnoreCase;
            if(!full.Equals(Path.TrimEndingDirectorySeparator(path),comparison) ||
                root!="" && !full.Equals(root,comparison) && !full.StartsWith(root+"\\",comparison))return null;
            foreach(string name in full[3..].Split('\\')){
                if(name.Length==0 || name.StartsWith('.') || name.EndsWith('.') || name.EndsWith(' ') ||
                   name.Equals("Startup",comparison))return null;
            }
            if(area.Item is {} leaf){
                if(root!="" || !ChildName(leaf))return null;
                var child=Path.Combine(full,leaf);
                // Explorer may hide extensions. Never mistake a similarly
                // named document or shortcut for the folder under the cursor.
                if(!Directory.Exists(child) || Directory.EnumerateFiles(full,leaf+".*").Any())return null;
                full=child;
            }
            match=new(area.Process,area.Window,area.View,full);
        }
        return match;
    }

    internal static bool ChildName(string name)=>name.Length>0 && !name.StartsWith('.') &&
        !name.EndsWith(' ') && !name.EndsWith('.') && name.IndexOfAny(Path.GetInvalidFileNameChars())<0 &&
        !name.Equals("Startup",StringComparison.OrdinalIgnoreCase);

    public static WindowDrop.Place? Locate(WindowDrop.Ticket ticket)
    {
        var stop=ticket.Stop.Token;
        try{
            if(!DesktopSession.Available() || Thread.CurrentThread.GetApartmentState()!=ApartmentState.MTA)return null;
            var point=new Pixel(ticket.Point.X,ticket.Point.Y);
            if(Under(point,stop) is not {} area)return null;
            if(area.Desktop && ticket.Root!="")return null;
            var match=Match(area,ticket.Root,area.Desktop ?
                [new Folder(area.Window,area.View,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory))] :
                ShellQuery(()=>Folders(area,stop).ToArray()));
            return match!=null && Under(point,stop)==area && DesktopSession.Available() ? match:null;
        }catch(Exception e)when(e is not OutOfMemoryException){
            // Automation providers can disappear between any two calls.
            return null;
        }
    }

    static Area? Under(Pixel p,CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        nint child=WindowFromPoint(p),window=GetAncestor(child,2);
        bool desktop=Name(window) is "Progman" or "WorkerW";
        if(window==0 || !desktop && Name(window) is not ("CabinetWClass" or "ExploreWClass") ||
           GetWindowThreadProcessId(window,out int pid)==0 || pid<=0)return null;
        using var process=Process.GetProcessById(pid);
        string shell=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),"explorer.exe");
        if(!shell.Equals(process.MainModule?.FileName,StringComparison.OrdinalIgnoreCase))return null;
        nint view=child;
        for(int i=0;i<20 && view!=0 && view!=window && Name(view)!="SHELLDLL_DefView";i++)
            view=GetAncestor(view,1);
        if(view==0 || Name(view)!="SHELLDLL_DefView" || !IsWindowVisible(view) ||
            GetWindowThreadProcessId(view,out int owner)==0 || owner!=pid)return null;
        stop.ThrowIfCancellationRequested();
        var position=new System.Windows.Point(p.X,p.Y);
        var element=AutomationElement.FromPoint(position);
        var area=new Area(pid,window,view,desktop);
        for(int i=0;i<4 && element!=null;i++,element=TreeWalker.ControlViewWalker.GetParent(element)){
            var hit=element.Current;
            if(hit.ProcessId!=pid || hit.IsOffscreen || !hit.BoundingRectangle.Contains(position))return null;
            if(i==0 && Background(area,hit.ProcessId,hit.ControlType,true))return area;
            if(hit.ControlType==ControlType.ListItem || hit.ControlType==ControlType.DataItem)
                return ChildName(hit.Name) ? area with {Item=hit.Name}:null;
            // Explorer exposes a normal name label as Edit. An active
            // rename field is not a destination.
            if(hit.ControlType==ControlType.Edit && !hit.HasKeyboardFocus)continue;
            if(hit.ControlType!=ControlType.Text && hit.ControlType!=ControlType.Image)return null;
        }
        return null;
    }

    // Match a Shell browser to its active view HWND, not just its top level
    // handle. Several Explorer tabs can share that top level handle.
    static IEnumerable<Folder> Folders(Area area,CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        var type=Type.GetTypeFromCLSID(new("9BA05972-F6A8-11CF-A442-00A0C90A8F39"),true)!;
        dynamic windows=Activator.CreateInstance(type)!;
        int count=windows.Count;
        if(count>128)yield break;
        for(int i=0;i<count;i++){
            stop.ThrowIfCancellationRequested();
            object? tab=windows.Item(i);
            if(tab==null || (nint)(long)((dynamic)tab).HWND!=area.Window)continue;
            Guid top=new("4C96BE40-915C-11CF-99D3-00AA004AE837"),browser=typeof(IShellBrowser).GUID;
            var services=(IServiceProvider)tab;
            if(services.QueryService(ref top,ref browser,out var frame)!=0 ||
                frame.QueryActiveShellView(out var view)!=0 || view.GetWindow(out nint hwnd)!=0)throw new InvalidOperationException();
            if(hwnd!=area.View)continue;
            stop.ThrowIfCancellationRequested();
            var iid=typeof(IPersistFolder2).GUID;
            if(((IFolderView)view).GetFolder(ref iid,out var current)!=0)throw new InvalidOperationException();
            yield return new(area.Window,hwnd,AbsolutePath(current));
        }
    }
    internal static string AbsolutePath(IPersistFolder2 current)
    {
        if(current.GetCurFolder(out var id)!=0 || id==0)throw new InvalidOperationException();
        try{
            var buffer=new StringBuilder(32768);
            if(!SHGetPathFromIDListEx(id,buffer,(uint)buffer.Capacity,0))throw new InvalidOperationException();
            return buffer.ToString();
        }finally{Marshal.FreeCoTaskMem(id);}
    }
    static string Name(nint hwnd)
    {
        var name=new StringBuilder(128);
        return GetClassNameW(hwnd,name,name.Capacity)>0 ? name.ToString():"";
    }
    [DllImport("user32.dll")] static extern nint WindowFromPoint(Pixel point);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint hwnd,uint which);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(nint hwnd,out int process);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int GetClassNameW(nint hwnd,StringBuilder name,int size);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern bool SHGetPathFromIDListEx(nint id,StringBuilder path,uint length,uint flags);

    // IUnknown vtable prefixes in Windows SDK shobjidl_core.h. Only methods
    // with PreserveSig are called. The other declarations reserve their slots.
    [ComImport,Guid("6D5140C1-7436-11CE-8034-00AA006009FA"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider
    {
        [PreserveSig]int QueryService(ref Guid service,ref Guid iid,out IShellBrowser browser);
    }
    [ComImport,Guid("000214E2-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        void GetWindow(); void ContextSensitiveHelp(); void InsertMenusSB(); void SetMenuSB();
        void RemoveMenusSB(); void SetStatusTextSB(); void EnableModelessSB(); void TranslateAcceleratorSB();
        void BrowseObject(); void GetViewStateStream(); void GetControlWindow(); void SendControlMsgSB();
        [PreserveSig]int QueryActiveShellView(out IShellView view);
    }
    [ComImport,Guid("000214E3-0000-0000-C000-000000000046"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellView
    {
        [PreserveSig]int GetWindow(out nint hwnd);
    }
    [ComImport,Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFolderView
    {
        void GetCurrentViewMode(); void SetCurrentViewMode();
        [PreserveSig]int GetFolder(ref Guid iid,out IPersistFolder2 folder);
    }
    [ComImport,Guid("1AC3D9F0-175C-11D1-95BE-00609797EA4F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IPersistFolder2
    {
        void GetClassID(); void Initialize();
        [PreserveSig]int GetCurFolder(out nint id);
    }
}
