#nullable enable
using Devices;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;

static class FileDragTests
{
    static void Check(bool value,string reason){if(!value)throw new InvalidDataException(reason);}
    static void Capture(DragSeam seam,FileDragGesture.DragChoice choice){
        var sent=new List<string>();
        DragCapture Open(bool accepted=true){
            sent.Clear();
            var g=new FileDragGesture(seam,-1,260,"shared",choice,c=>sent.Add(c.Action));
            var source=new DragCapture(g,10000);
            g.Begin();
            if(accepted)source.Observe(new(new(g.Token,"file",5),g.Point,1,false,true),true,new(10060,true,true));
            return source;
        }
        void Canceled()=>Check(sent.SequenceEqual(new[]{"dragStart","dragCancel"}),"cancel once");
        var repeated=Open();
        repeated.Gesture.Begin();
        repeated.Cancel(new(10100,false,true));
        repeated.Gesture.Begin();
        Canceled();
        var pending=new FileDragGesture(seam,-1,260,"shared",choice,c=>sent.Add(c.Action));
        pending.Cancel();
        pending.Begin();
        Canceled();
        Console.WriteLine("PASS WPF repeated start ignored and cancel before native capture sends no command");
        var pendingMotion=Open();
        Check(pendingMotion.Move(-721,321,new(10100,true,true)),"first motion");
        var g=pendingMotion.Gesture;
        var approved=new DragView(new(g.Token,"file",5),g.Point,g.Step,false,true,true);
        pendingMotion.Observe(approved,true,new(10105,true,true));
        Check(pendingMotion.Ready && pendingMotion.Move(-720,321,new(10108,true,true)),"queue motion");
        pendingMotion.Observe(approved,true,new(10109,true,true));
        Check(!pendingMotion.Ready && !pendingMotion.Drop(-721,321,choice,new(10110,false,true)) &&
            sent.SequenceEqual(new[]{"dragStart","dragMove","dragCancel"}),"stale release");
        Console.WriteLine("PASS WPF queued point immediately disarms an earlier hint even on a repeated acknowledgment");
        var immediate=Open(false);
        immediate.Gesture.FinishAtPointer=true;
        Check(immediate.Move(-720,321,new(10010,true,true)) && immediate.Drop(-720,321,choice,new(10012,false,true)) &&
            immediate.Gesture.Point==seam.Project(-720,321) && sent.SequenceEqual(new[]{"dragStart","dragRelease"}),"release pixel");
        Console.WriteLine("PASS WPF pointer release before final motion tick uses exact point");
        var rapid=Open();
        for(int x=-800;x<=-644;x++)Check(rapid.Move(x,261,new(10206,true,true)),"motion");
        Check(rapid.Move(-643,261,new(10208,true,true)),"final position");
        rapid.Tick(new(10240,true,true));
        Check(rapid.Gesture.Point==seam.Project(-643,261) && rapid.Gesture.Step==3,"last native position lost");
        Check(!rapid.Move(-1279,260,new(10243,true,true)) && rapid.Shielding &&
            sent.SequenceEqual(new[]{"dragStart","dragMove","dragMove","dragPulse","dragCancel"}),"rapid return");
        Console.WriteLine("PASS WPF burst of 158 events preserves the last position, coalesces moves and cancels immediate return");
        var back=Open();
        Check(!back.Move(-1279,260,new(10100,true,true)) && !back.Tracking && back.Shielding && back.ReturnHome,
            "return removed protection before physical release");
        back.Tick(new(10600,true,true));
        Check(back.Shielding && !back.Drop(-1,260,choice,new(10700,false,true)),"late native drop");
        back.Tick(new(10700,false,true));
        Check(!back.Shielding,"physical release");
        Canceled();
        Console.WriteLine("PASS WPF backtrack requests pointer return, shields until button-up and rejects a late native drop");
        for(int reason=0;reason<=5;reason++){
            var source=Open(reason!=0);
            DragContact at=new(11200,true,true);
            switch(reason){
                case 0:source.Tick(at);break;
                case 1:source.Tick(new(10200,true,false));break;
                case 2:source.Observe(null,true,at);break;
                case 3:source.Observe(null,false,at);break;
                case 4:source.Tick(new(70000,true,true));break;
                case 5:source.Cancel(at);break;
            }
            Check(source.Shielding && !source.Tracking && !source.ReturnHome,"shield after interruption");
            source.Cancel(new(71000,true,true));
            source.Tick(new(reason==4?75100:16300,true,true));
            Check(!source.Shielding,"shield deadline");
            Canceled();
        }
        var locked=Open();
        locked.Tick(new(10300,true,true,false));
        Check(!locked.Shielding && !locked.Tracking,"immediate lock");
        var secured=Open();
        secured.Cancel(new(10100,true,true));
        secured.Tick(new(10200,true,true,false));
        Check(!secured.Shielding,"clear when locked");
        Console.WriteLine("PASS WPF source timeout, focus loss, revocation, disconnect, deadline, leave, lock and shield timeout");
        var ok=Open();
        var p=ok.Gesture.Anchor;
        ok.Tick(new(10200,true,true));
        ok.Tick(new(10300,false,true));
        Check(ok.Drop(p.X,p.Y,choice,new(10430,false,true)) && !ok.Drop(p.X,p.Y,choice,new(10440,false,true)) &&
            ok.ReturnHome && !ok.Shielding && sent.SequenceEqual(new[]{"dragStart","dragPulse","dragRelease"}),"grace");
        foreach(var sample in new DragContact[]{new(10560,false,true),new(10340,true,true),new(10350,false,false)}){
            var expired=Open();
            expired.Tick(new(10300,false,true));
            Check(!expired.Drop(p.X,p.Y,choice,sample),"release no longer valid");
            Canceled();
        }
        var early=Open(false);
        Check(!early.Drop(p.X,p.Y,choice,new(10020,false,true)),"premature drop");
        Canceled();
        Console.WriteLine("PASS WPF one native release within grace, late release, new press, lost focus and premature drop rejected");
    }
    public static void Run(){
        ExplorerDropTests.Run();
        var root=Directory.CreateTempSubdirectory("DualDeskFileDrag-");
        try{
            string file=Path.Combine(root.FullName,"测试 01.txt");
            File.WriteAllText(file,"test");
            DataObject Offer(params string[] paths){
                var item=new DataObject();
                item.SetData(DataFormats.FileDrop,paths,false);
                return item;
            }
            FileDragGesture.DragChoice? Read(IDataObject item,bool batch=false)=>
                FileDragGesture.Read(item,DragDropEffects.Copy|DragDropEffects.Move,batch);
            string? Copy(IDataObject item)=>Read(item)?.Paths.Single();
            Check(Copy(Offer(file))==file && FileDragGesture.Read(Offer(file),DragDropEffects.Move,true)==null,"copy only");
            Check(Copy(Offer(file,file))==null && Copy(Offer(root.FullName))==null &&
                Copy(Offer("relative.txt"))==null,"plain file");
            foreach(string privateFormat in new[]{"FileGroupDescriptorW","ExcludeClipboardContentFromMonitorProcessing"}){
                var blocked=Offer(file);
                blocked.SetData(privateFormat,new MemoryStream(),false);
                Check(Copy(blocked)==null,"private data");
            }
            Console.WriteLine("PASS WPF file drag accepts one ordinary local copy, rejects move-only, virtual and private files");

            var shell=Offer(file);
            foreach(string f in new[]{"Shell IDList Array","FileContents","FileGroupDescriptorW"})
                shell.SetData(f,new MemoryStream(),false);
            Check(Copy(shell)==file && !ClipboardFormats.PlainFiles(shell.GetFormats(false)),"Explorer vs clipboard");
            shell.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(),false);
            Check(Copy(shell)==null && !ClipboardFormats.DragFiles(["Shell IDList Array","FileContents","FileGroupDescriptorW"]),
                "private or promised only");
            Console.WriteLine("PASS Explorer mixed formats use only native file paths and respect privacy exclusions");

            var folder=root.CreateSubdirectory("相册").FullName;
            var choice=Read(Offer(folder,file),true);
            Check(choice is {Batch:true} && choice.Paths.SequenceEqual(new[]{folder,file}) &&
                Read(Offer(folder),true) is {Batch:true} && Read(Offer(file),true) is {Batch:false} &&
                Read(Offer(file,folder))==null && Read(Offer(file,file),true)==null &&
                Read(Offer(Enumerable.Repeat(file,129).ToArray()),true)==null,"batch scope");
            var seam=new DragSeam(new("local",-1280,-100,1280,720),new("other",200,-400,1920,1080),
                "right",new(-10,-96,10,712),-394,673);
            Capture(seam,Read(Offer(file))!);
            var sent=new List<Command>();
            FileDragGesture Open(){
                var g=new FileDragGesture(seam,-5,260,"shared",Read(Offer(file))!,sent.Add);
                g.Begin();
                return g;
            }
            var first=Open();
            Check(first.Anchor.X==-1264 && first.Point is {Screen:"other",X:224},"projection");
            var view=new DragView(new(first.Token,Path.GetFileName(file),4),first.Point,1,false,true);
            first.Update(view);
            Check(first.Ready && first.Move(-640,260) && first.Move(-640,260),"move");
            first.Update(view);
            Check(!first.Ready && first.Step==2 && first.Point is {X:1160,Y:140},"stale point");
            first.Update(view with{Point=first.Point,Step=2});
            first.Pulse();
            Check(first.Drop(-640,260,Read(Offer(file))) && !first.Drop(-640,260,Read(Offer(file))),"one drop");
            first.Cancel();
            Check(sent.All(x=>x.Value==first.Token && x.Id=="shared") &&
                sent.Select(x=>x.Action).SequenceEqual(new[]{"dragStart","dragMove","dragPulse","dragRelease"}),"commands");
            Check(JsonDocument.Parse(sent[0].Data!).RootElement.GetProperty("Path").GetString()==file &&
                !JsonDocument.Parse(sent[1].Data!).RootElement.TryGetProperty("Path",out _),"local selection");
            var again=Open();
            again.Update(view);
            Check(!again.Drop(-640,260,Read(Offer(file))) && sent[^1].Action=="dragCancel","late hover");
            var back=Open();
            Check(!back.Move(-1279,80),"return");
            back.Cancel();
            Check(sent[^1].Action=="dragCancel","return cancellation");
            Console.WriteLine("PASS WPF virtual seam, stale hover, redundant motion, one release, cancel and return without pointer injection");

            var batchDrag=new FileDragGesture(seam,-5,260,"shared",choice!,sent.Add);
            batchDrag.Begin();
            var start=JsonDocument.Parse(sent[^1].Data!).RootElement;
            Check(start.GetProperty("Paths").GetArrayLength()==2 && start.GetProperty("Path").ValueKind==JsonValueKind.Null,
                "selection");
            batchDrag.Update(new(new(batchDrag.Token,"set",60,2),batchDrag.Point,1,false,true));
            Check(batchDrag.Ready && !batchDrag.Drop(batchDrag.Anchor.X,batchDrag.Anchor.Y,Read(Offer(file,folder),true)) &&
                sent[^1].Action=="dragCancel","selection changed");
            Console.WriteLine("PASS WPF batch opt-in, folder, maximum roots, duplicates and changed selection at release");
            Check(!DesktopFileDrag.PrepareGates(new(-450,120),new(-450,120),[seam]) &&
                !DesktopFileDrag.PrepareGates(new(-450,120),new(-447,122),[seam]) &&
                DesktopFileDrag.PrepareGates(new(-450,120),new(-444,120),[seam]) &&
                DesktopFileDrag.PrepareGates(new(-1,120),new(-1,120),[seam]),"click, jitter and fast crossing");
            static byte[] DrawStrip(DragDrawing band,int width,int height,double scale){
                var size=new Size(width/scale,height/scale);
                band.Measure(size);
                band.Arrange(new Rect(size));
                band.UpdateLayout();
                var result=new RenderTargetBitmap(width,height,96*scale,96*scale,System.Windows.Media.PixelFormats.Pbgra32);
                result.Render(band);
                var pixels=new byte[width*height*4];
                result.CopyPixels(pixels,width*4,0);
                return pixels;
            }
            foreach(double dpi in new[]{1.0,1.25,1.5}){
                foreach(var (width,height) in new[]{(10,300),(300,10)}){
                    var band=new DragDrawing();
                    var idle=DrawStrip(band,width,height,dpi);
                    Check(idle.All(b=>b==0),"premature band");
                    int middle=((height/2)*width+width/2)*4;
                    band.ReturnBand(false);
                    var blue=DrawStrip(band,width,height,dpi);
                    Check(blue[middle]>blue[middle+1] && blue[middle+3]>220,"waiting band");
                    band.ReturnBand(true);
                    var green=DrawStrip(band,width,height,dpi);
                    Check(green[middle+1]>green[middle] && green[middle+3]>220,"ready band");
                    band.ReturnBand(null);
                    Check(DrawStrip(band,width,height,dpi).All(b=>b==0),"band after cancel");
                }
            }
            Console.WriteLine("PASS WPF click and jitter, quiet seam until native file validation, waiting, ready and cancel at three scales");
            var content=new DragDrawing();
            var screen=new MonitorRect("Panel",-640,-300,640,300);
            foreach(double scale in new[]{1.0,1.25,1.5}){
                var card=DragArea.Card(screen,scale);
                int x=card.X+card.W-30,y=card.Y+25;
                Check(card.Contains(x,y) && !card.Contains(card.X-1,y),"scaled card");
                content.Receiver(view with {Point=new(screen.Key,x,y),Confirmed=true},screen,scale,root.FullName);
                var size=new Size(screen.W/scale,screen.H/scale);
                content.Measure(size);
                content.Arrange(new Rect(size));
                content.UpdateLayout();
                var result=new RenderTargetBitmap(640,300,96*scale,96*scale,System.Windows.Media.PixelFormats.Pbgra32);
                result.Render(content);
                var pixels=new byte[640*300*4];
                result.CopyPixels(pixels,640*4,0);
                int centre=((y-screen.Y)*640+x-screen.X)*4;
                Check(pixels[centre+1]>pixels[centre+2] && pixels[centre+3]>210,"visible aim");
            }
            Console.WriteLine("PASS offscreen WPF drag card at 100%, 125%, 150% DPI with negative origins");
        }finally{root.Delete(true);}
    }
}
