using Devices;
using System.IO;
using System.Net;
using System.Windows;
using System.Windows.Controls;

static class SceneDraft
{
    public static void Run()
    {
        var dir=Directory.CreateTempSubdirectory("DualDeskScene-");
        try{
            using var link=new Link(dir.FullName,IPAddress.Loopback,"Test",0,0,receiver:new InputSink(_=>false));
            var window=new Dashboard(link);
            void Render(Snapshot state)=>window.Render(state);
            var page=(StackPanel)((ScrollViewer)((DockPanel)window.Content).Children[1]).Content;
            PeerView Device(char id)=>new(new string(id,64),"Twin","","",[],"",false,[],null);
            var a=Device('a');
            var b=Device('b');
            var snapshot=link.View() with {Online=a.Id,Selected=a.Id,Peers=[a,b],Modern=true,Scenes=[]};
            Expander Form()=>Items<Expander>(page).Single(e=>e.Header as string=="本机场景");
            IEnumerable<T> Items<T>(object parent) where T:class{
                if(parent is T t)yield return t;
                if(parent is Border {Child:{} childItem})foreach(var child in Items<T>(childItem))yield return child;
                if(parent is Panel panel)foreach(var item in panel.Children)foreach(var child in Items<T>(item))yield return child;
            }
            TextBox Name()=>Items<TextBox>(Form().Content).Single();
            ComboBox Keys()=>Items<ComboBox>(Form().Content).ElementAt(1);
            Render(snapshot);
            if(Items<Expander>(page).Any(e=>e.Header as string=="本机场景"))throw new Exception("scene in home");
            window.SettingsPage("场景",snapshot);
            Form().IsExpanded=true;
            Name().Text="我的场景";
            Keys().SelectedIndex=5;
            Render(snapshot with {PeerViewOnly=true,CanPicture=true,CanFiles=true,FileMessage="测试"});
            if(!Form().IsExpanded || Name().Text!="我的场景" || Keys().SelectedIndex!=5)
                throw new Exception("scene text or mode lost on unrelated screen update");
            Render(snapshot with {SceneNotice="名称已使用"});
            if(Name().Text!="我的场景" || Keys().SelectedIndex!=5)throw new Exception("lost invalid draft");
            Console.WriteLine("PASS scene draft survives picture and file status changes and validation errors");
            Render(snapshot with {Online=b.Id,Selected=b.Id});
            window.SettingsPage("场景",snapshot with {Online=b.Id,Selected=b.Id});
            if(Name().Text!="" || Keys().SelectedIndex!=0)throw new Exception("draft leaked to another device");
            Name().Text="草稿";
            Render(snapshot with { Online="",Modern=false });
            Render(snapshot with {Online=b.Id,Selected=b.Id});
            window.SettingsPage("场景",snapshot with {Online=b.Id,Selected=b.Id});
            if(Name().Text!="")throw new Exception("draft leaked through reconnect");
            Console.WriteLine("PASS switching devices and reconnecting discard unsaved draft");
            window.Desktop(snapshot);
            Render(snapshot with {CanFiles=true,RetryFile=new RetryView("token","sample.bin",4124)});
            bool Has(string label)=>Items<Button>(page).Any(button=>button.Content as string==label);
            if(!Has("重新发送") || !Has("忽略"))throw new Exception("missing retry choice");
            Render(snapshot with {CanFiles=true,TransferFile=new FileView("new","sample.bin",4124,0,"send")});
            if(Has("重新发送") || Has("忽略"))throw new Exception("stale retry for active task");
            var files=snapshot with {CanFiles=true,AutoReceive=new ReceiveFolders("scope","example",null),
                FileClipboard=new FileClipboardView(false,false,"","",null,null,Groups:true)};
            Render(files);
            if(Has("选择目录…") || Has("更换…") || !Has("选择文件发送…"))throw new Exception("wrong desktop actions");
            window.SettingsPage("通用",files);
            if(!Has("信任全部功能"))throw new Exception("missing trust action");
            window.SettingsPage("屏幕",files);
            if(!Items<PictureChoice>(page).Any())throw new Exception("missing view preference");
            window.SettingsPage("文件",files);
            if(Has("选择文件发送…"))throw new Exception("send action in settings");
            Console.WriteLine("PASS desktop and four settings pages separate actions from preferences");
            if(!Has("选择目录…") || !Has("更换…") || !Has("停用"))throw new Exception("missing folder controls");
            Render(files with {FileClipboard=null});
            if(Has("选择目录…") || !Has("更换…"))throw new Exception("unsupported group controls");
            Render(files with {TransferFile=new FileView("busy","sample.bin",300,0,"wait")});
            if(Has("更换…") || Has("选择目录…"))throw new Exception("folder change during transfer");
            Console.WriteLine("PASS Windows independent auto receive controls follow group support and active transfer");
            Console.WriteLine("PASS Windows manual retry and dismissal only for interrupted selection");
        }finally{dir.Delete(true);}
    }
}
