using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Devices;

// Never start the desktop client or attach its system adapters. The component
// run also works in Windows sessions without permission to import a test PFX.
static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        if(args.Length!=3) CheckSession();
        if(args is [] or ["--file-drag"])FileDragTests.Run();
        if(args is ["--file-drag"])return;
        if(args is [] or ["--file-paste"]){
            FileClipboardTests.Run();
            VirtualFileTests.Run();
            ApplicationPasteTests.Run();
        }
        if(args is ["--file-paste"])return;
        if(args is [] or ["--scene"])SceneDraft.Run();
        if(args is ["--scene"])return;
        if(args is ["--inactive"]){
            // Run from an isolated, noninteractive Windows session only.
            using var process=Process.GetCurrentProcess();
            if(process.SessionId!=0)throw new InvalidOperationException("requires a noninteractive test session");
            var root=Directory.CreateTempSubdirectory("DualDeskInactive-");
            try {
                using var link=new Link(root.FullName,IPAddress.Loopback,"Test",0,0,receiver:new InputSink(_=>false),
                    initialSuspension:[DesktopSession.Desktop]);
                using var desktop=new DesktopSession(link);
                if(DesktopSession.Available())throw new Exception("inactive session considered active");
                link.Run(new("add"));
                if(link.View().Remaining!=0){
                    Console.WriteLine("FAIL a Windows service started without an active desktop accepted pairing mode");
                    Environment.ExitCode=1;
                    return;
                }
                Console.WriteLine("PASS inactive Windows startup blocks discovery before any session notifications");
            } finally { root.Delete(true); }
            return;
        }
        if(args is [var mode,var path,var operation]){
            if(!Path.GetFullPath(path).StartsWith(Path.Combine(Path.GetTempPath(),"DualDeskChoice-"),StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("test directory");
            if(mode=="component"){
                var pref=new PicturePreference(path,operation=="init");
                Choice(path,operation,()=> (pref.ViewOnly,pref.Warning),on=>pref.Set(on));
            } else if(mode=="core"){
                using var link=new Link(path,IPAddress.Loopback,"Test",0,0,receiver:new InputSink(_=>false));
                Choice(path,operation,()=> (link.View().ViewOnly,link.View().PictureWarning),
                    on=>link.Run(new("viewOnly",on ? "on":"off")));
            } else throw new ArgumentException();
            return;
        }
        if(args is not ([] or ["--component"]))throw new ArgumentException();
        foreach(string kind in args.Length==0 ? new[]{"component","core"} : new[]{"component"}){
            var dir=Directory.CreateTempSubdirectory("DualDeskChoice-");
            try {
                foreach(string step in new[]{"init","on","on","cancel","off","off","block","retry"}){
                    var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,ArgumentList={kind,dir.FullName,step}};
                    using var child=Process.Start(start)!;
                    if(!child.WaitForExit(15000)){child.Kill(); child.WaitForExit(); throw new TimeoutException();}
                    if(child.ExitCode!=0) throw new Exception($"{kind} {step} exit {child.ExitCode}");
                    Console.WriteLine($"PASS {kind} WPF {step}");
                }
            } finally {dir.Delete(true);}
        }
    }

    static void CheckSession()
    {
        var data=Marshal.AllocHGlobal(20);
        try {
            bool Allowed(int level,int id,int state,int flags,uint length=20){
                Marshal.WriteInt32(data,0,level);
                Marshal.WriteInt32(data,8,id);
                Marshal.WriteInt32(data,12,state);
                Marshal.WriteInt32(data,16,flags);
                return DesktopSession.Active(data,length,3);
            }
            if(!Allowed(1,3,0,1) || Allowed(1,3,0,0) || Allowed(1,3,0,-1) || Allowed(1,3,4,1) ||
                Allowed(1,2,0,1) || Allowed(0,3,0,1) || Allowed(1,3,0,1,19) || DesktopSession.Active(IntPtr.Zero,20,3))
                throw new Exception("invalid session accepted");
        } finally { Marshal.FreeHGlobal(data); }
        Console.WriteLine("PASS session state: active, locked, unknown, disconnected, mismatched and missing");
    }

    static void Choice(string directory,string operation,Func<(bool On,string Note)> read,Action<bool> write){
        var state=read();
        int calls=0;
        var view=new PictureChoice(state.On,state.Note,on=>{calls++;write(on);return read();});
        var check=(CheckBox)view.Children[0];
        var warning=(TextBlock)view.Children[1];
        bool expected=operation is "on" or "cancel" or "retry";
        if(check.IsChecked!=expected || state.Note!="" || calls!=0)throw new Exception("initial state");
        var toggle=(IToggleProvider)new CheckBoxAutomationPeer(check).GetPattern(PatternInterface.Toggle);
        if(operation is "init" or "cancel" or "retry"){
            toggle.Toggle();
            if(check.IsChecked==expected || read().On==expected || calls!=1)throw new Exception("toggle");
        }
        if(operation=="block"){
            toggle.Toggle();
            var path=Path.Combine(directory,"picture-input");
            Directory.CreateDirectory(path);
            toggle.Toggle();
            if(calls!=2 || check.IsChecked!=true || !read().On || warning.Visibility!=Visibility.Visible ||
               warning.Text.Length==0)throw new Exception("write failure feedback");
            Directory.Delete(path);
        }
    }
}
