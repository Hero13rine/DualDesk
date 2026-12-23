#nullable enable
using System.Windows.Automation;
using System.IO;
using System.Runtime.InteropServices;
using Devices;

static class ExplorerDropTests
{
    static void Check(bool ok,string reason){if(!ok)throw new InvalidDataException(reason);}
    [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        [PreserveSig]int BindToHandler(nint context,ref Guid handler,ref Guid iid,out ExplorerDrop.IPersistFolder2 folder);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string path,nint context,ref Guid iid,out IShellItem item);

    // Exercise the real Shell PIDL conversion in an isolated MTA. There is
    // no desktop hit test or enumeration of open Explorer windows here.
    static void ShellFolder()
    {
        var root=Directory.CreateTempSubdirectory("DualDeskProbe-");
        try{
            string path=root.CreateSubdirectory("资料 01 #").FullName;
            Guid itemId=typeof(IShellItem).GUID,folderId=typeof(ExplorerDrop.IPersistFolder2).GUID;
            Guid handler=new("3981E224-F559-11D3-8E3A-00C04F6837D5");
            Check(Thread.CurrentThread.GetApartmentState()==ApartmentState.MTA,"worker");
            Check(SHCreateItemFromParsingName(path,0,ref itemId,out var item)==0,"shell item");
            Check(item.BindToHandler(0,ref handler,ref folderId,out var folder)==0,"folder handler");
            var area=new ExplorerDrop.Area(1,2,3,true);
            ExplorerDrop.Folder view=new(2,3,root.FullName);
            Check(ExplorerDrop.Match(area,"",[view])?.Path==root.FullName,"desktop background");
            var icon=area with {Item=Path.GetFileName(path)};
            Check(ExplorerDrop.Match(icon,"",[view])?.Path==path,"folder icon");
            File.WriteAllText(path+".txt","same display name");
            Check(ExplorerDrop.Match(icon,"",[view])==null,"ambiguous item");
            foreach(string invalid in new[]{"..","Startup",@"..\folder","doc.txt","."})
                Check(ExplorerDrop.Match(area with {Item=invalid},"",[view])==null,"fallback");
            Console.WriteLine("PASS Windows desktop, real folder and ambiguous item without fallback");
            Check(ExplorerDrop.ShellQuery(()=>Thread.CurrentThread.GetApartmentState())==ApartmentState.STA,
                "Explorer browser queries require a dedicated STA");
            string found=ExplorerDrop.AbsolutePath(folder);
            Check(found.Equals(path,StringComparison.OrdinalIgnoreCase),"shell path");
            Console.WriteLine("PASS Windows Shell folder object and PIDL round trip on an isolated Unicode folder");
        }finally{root.Delete(true);}
    }
    public static void Run()
    {
        Task.Run(ShellFolder).GetAwaiter().GetResult();
        var area=new ExplorerDrop.Area(8,50,100);
        string root=@"C:\Demo\收件";
        var folder=new ExplorerDrop.Folder(50,100,root+@"\测试 01");
        var right=ExplorerDrop.Match(area,root,[folder]);
        Check(right?.Path==folder.Path && ExplorerDrop.Match(area,root,[folder,folder])==null,"duplicate view");
        var other=folder with{View=200,Path=root+@"\other"};
        Check(ExplorerDrop.Match(area,root,[other,folder])==right &&
            ExplorerDrop.Match(area,root,[other])==null &&
            ExplorerDrop.Match(area,root,[folder with {Window=21}])==null,"top and child HWND");
        foreach(string path in new[]{@"C:\Demo\收件箱",@"C:\Demo\收件\..\收件",root+@"\Startup",root+@"\.hidden",
            @"\\srv\share",@"\\?\C:\Demo\收件",@"C:relative",@"shell:Home",root+@"\file:stream",root+@"\clip. "})
            Check(ExplorerDrop.Match(area,root,[folder with {Path=path}])==null,"scope");
        Check(ExplorerDrop.Background(area,8,ControlType.List,true) &&
            !ExplorerDrop.Background(area,8,ControlType.ListItem,true) &&
            !ExplorerDrop.Background(area,8,ControlType.Tree,true) &&
            !ExplorerDrop.Background(area,7,ControlType.DataGrid,true) &&
            !ExplorerDrop.Background(area,8,ControlType.List,false),"visible background");
        Console.WriteLine("PASS synthetic Explorer view, active tab, visible background and scoped folder");

        var screen=new MonitorRect("Panel",-640,-300,640,300);
        var start=new DragView(new("a","note.txt",12),new(screen.Key,-639,-299),1,false,false);
        var probe=new WindowDrop();
        DesktopFileDrag.Target? At(DragView view,long now,bool enabled=true)=>
            probe.Update("session",view,root,enabled,DesktopFileDrag.CardTarget(view,screen,1,root),now);
        Check(At(start,0,false) is {Path:"",Direct:false} && probe.Next(1000)==null,"disabled");
        var pointer=new WindowDrop();
        for(int step=1;step<=10;step++){
            var v=start with {Step=step,Point=new(screen.Key,-639+step,-299)};
            pointer.Update("s",v,"",true,DesktopFileDrag.CardTarget(v,screen,1,""),step*15);
            Check(pointer.Next(step*15+14)==null,"no query during rapid motion");
        }
        var final=pointer.Next(195)!;
        Check(final.Step==10 && pointer.Resolve(final,right,205)?.Path==right!.Path,"last point");
        var released=start with{Step=10,Point=final.Point,Released=true};
        pointer.Update("s",released,"",true,DesktopFileDrag.CardTarget(released,screen,1,""),210);
        Check(pointer.Next(210)?.Released==true,"no delay on recheck");
        Console.WriteLine("PASS Explorer skips transient pixels and rechecks the final target immediately");
        var card=DragArea.Card(screen,1);
        Check(At(start with{Point=new(screen.Key,card.X,card.Y)},0)?.Path==root && probe.Next(1000)==null,"card first");
        foreach(double scale in new[]{1.0,1.25,1.5,2.0}){
            var above=DragDrawing.Follow(screen,scale,new(screen.Key,-320,-151));
            var below=DragDrawing.Follow(screen,scale,new(screen.Key,-320,-150));
            Check(below.Y==above.Y+1,"badge jumps at the midline");
            foreach(int x in new[]{-640,-320,-1})foreach(int y in new[]{-300,-150,-1}){
                var box=DragDrawing.ArrowBounds(screen,scale,new(screen.Key,x,y));
                var badge=DragDrawing.Follow(screen,scale,new(screen.Key,x,y));
                Check(!badge.Contains(x,y) && badge.X>=screen.X && badge.Y>=screen.Y &&
                    badge.X+badge.W<=screen.X+screen.W && badge.Y+badge.H<=screen.Y+screen.H,"pointer badge");
                Check(!box.Contains(x,y) && box.X>=screen.X && box.Y>=screen.Y &&
                    box.X+box.W<=screen.X+screen.W && box.Y+box.H<=screen.Y+screen.H,"marker covers pixel");
            }
        }
        Check(At(start,0)==null && probe.Next(139)==null,"no early query");
        var old=probe.Next(140)!;
        Check(old!=null && probe.Next(190)==null,"second outstanding query");
        var now=start with{Step=2,Point=new(screen.Key,-500,-280)};
        At(now,250);
        Check(old!.Stop.IsCancellationRequested && probe.Resolve(old,right,260)==null,"superseded query");
        var active=probe.Next(390)!;
        Check(probe.Resolve(active,right,450) is {Direct:true,Released:false} hover &&
            hover.Path==folder.Path && probe.Resolve(active,null,451)==null,"hover");
        Check(At(now with{Ready=true,Confirmed=true},475)==null && probe.Next(499)==null,"no repeated query");
        At(now with{Released=true},500);
        Check(probe.Resolve(probe.Next(500)!,right! with{View=700},525) is {Path:"",Released:true,Direct:true},"changed tab");
        probe.Clear();
        Check(At(now with{Released=true},700) is {Path:"",Released:true},"late release");
        foreach(var answer in new WindowDrop.Place?[]{right,right! with{Process=9},right! with{Window=51},
            right! with{Path=root},null}){
            probe.Clear();
            At(start,0);
            probe.Resolve(probe.Next(140)!,right,145);
            At(start with{Released=true},170);
            var end=probe.Resolve(probe.Next(170)!,answer,195);
            Check(end is {Released:true,Direct:true} && end.Path==(answer==right?folder.Path:""),"release match");
        }
        Console.WriteLine("PASS WPF card priority, marker at four scales, debounce, stale query and release recheck");
        probe.Clear();
        At(start,0);
        var slow=probe.Next(140)!;
        Check(probe.Expire(939,false)==null && probe.Expire(940,false)?.Path=="" && slow.Stop.IsCancellationRequested &&
            probe.Resolve(slow,right,941)==null,"late answer");
        At(now,1200);
        Check(probe.Resolve(probe.Next(1340)!,right,2200)?.Path=="","late before timer");
        At(start,2500);
        probe.Resolve(probe.Next(2640)!,right,2700);
        Check(probe.Expire(4500,false)?.Path=="" && probe.Path==null,"unconfirmed location");
        Console.WriteLine("PASS WPF delayed replies expire without enabling a release");
    }
}
