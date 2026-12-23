using System;
using System.Text;
using System.Linq;
using System.Text.Json;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;

namespace Devices;

sealed partial class Dashboard
{
    static string ClipboardFilesStatus(FileClipboardView f)=> (f.Send!="",f.Receive!="") switch {
        (true,true)=>"文件剪贴板 · 双向就绪",
        (true,_)=>"文件剪贴板 · 可发送",
        (_,true)=>"文件剪贴板 · 可接收",
        _=>f.Copy || f.Paste ? "文件剪贴板 · 等待另一台电脑开启":"文件剪贴板"
    };

    void GroupClipboardControls(StackPanel box,FileClipboardView files,string device)
    {
        if(!files.GroupClipboard || !files.Copy && !files.Paste)return;
        var row=new WrapPanel();
        void Allow(bool enabled,string title,string on,string off){
            var choice=new CheckBox{Content=title,IsChecked=enabled,Margin=new Thickness(0,0,18,8)};
            choice.Click+=(_,_)=>link.Run(new("groupClipboard",choice.IsChecked==true?on:off,device));
            row.Children.Add(choice);
        }
        if(files.Copy)Allow(files.CopyGroups,"发送多项和文件夹","send","stopSend");
        if(files.Paste)Allow(files.PasteGroups,"接收多项和文件夹","receive","stopReceive");
        box.Children.Add(row);
        if(files.CopyGroups || files.PasteGroups){
            var note=(files.CopyGroups && files.SendGroup=="",files.PasteGroups && files.ReceiveGroup=="") switch {
                (true,true)=>"等待另一台电脑开启多项收发",
                (true,_)=>"等待另一台电脑开启多项接收",
                (_,true)=>"等待另一台电脑开启多项发送",
                _=>"多项已就绪"
            };
            box.Children.Add(Label(note+"。仅在设备页粘贴，最多 256 MiB、4096 项。",12));
        }
        if(files.Scanning)box.Children.Add(Row(Label("正在核对所选项目…"),ActionButton("取消",()=>
            link.Run(new("cancelGroupScan","",files.SendGroup)))));
    }

    StackPanel ClipboardFilesPanel(Snapshot state,FileClipboardView files)
    {
        var box=new StackPanel { Margin=new Thickness(4,6,4,6) };
        var direction=new ComboBox {
            ItemsSource=new[]{"关闭","仅发送","仅接收","双向"},
            SelectedIndex=(files.Copy?1:0)+(files.Paste?2:0), MinWidth=105,
            Margin=new Thickness(12,0,0,0), VerticalAlignment=VerticalAlignment.Center
        };
        System.Windows.Automation.AutomationProperties.SetName(direction,"文件剪贴板方向");
        string device=state.Online;
        direction.SelectionChanged+=(_,_)=>{
            if(direction.SelectedIndex is >=0 and <=3)
                link.Run(new("fileClipboard",new[]{"off","send","receive","both"}[direction.SelectedIndex],device));
        };
        box.Children.Add(Row(Label(ClipboardFilesStatus(files),16),direction));
        box.Children.Add(Label("粘贴前仅共享名称、项数和大小。",12));
        GroupClipboardControls(box,files,device);
        if(files.Paste){
            var system=new CheckBox { IsChecked=files.Native,Margin=new Thickness(0,0,0,8),
                Content="允许 Ctrl+V 粘贴单文件到其他应用（实验）· 会替换本机剪贴板" };
            system.Click+=(_,_)=>link.Run(new("systemPaste",system.IsChecked==true?"on":"off",device));
            box.Children.Add(system);
            if(files.Native)box.Children.Add(Label("开启后请重新复制文件。仅在文件可粘贴时检测 Ctrl+V。应用不支持时回桌面粘贴。",12));
        }
        return box;
    }

    void ClipboardActivity(StackPanel box,Snapshot state,FileClipboardView files)
    {
        string device=state.Online;
        if(files.Scanning)box.Children.Add(Row(Label("正在核对所选项目…"),
            ActionButton("取消",()=>link.Run(new("cancelGroupScan","",files.SendGroup)))));
        if(files.Incoming is {} item && state.TransferFile==null){
            var row=new DockPanel();
            var paste=ActionButton(item.Entries>0 ? "粘贴到文件夹…":"粘贴文件…",()=>{
                if(item.Entries>0){
                    var folder=new Microsoft.Win32.OpenFolderDialog{
                        Title="粘贴来自 "+state.DeviceTitle()+" 的多项或文件夹 · 同名另存，自动接收目录不变"
                    };
                    if(folder.ShowDialog(this)==true)
                        link.Run(new("pasteFile",item.Token,device,Encoding.UTF8.GetBytes(folder.FolderName)));
                    return;
                }
                var dialog=new Microsoft.Win32.SaveFileDialog {
                    Title="粘贴来自 "+state.DeviceTitle()+" 的文件 · 不覆盖原文件", FileName=item.Name,
                    OverwritePrompt=true,AddExtension=false,DereferenceLinks=false
                };
                if(dialog.ShowDialog(this)==true)
                    link.Run(new("pasteFile",item.Token,device,Encoding.UTF8.GetBytes(dialog.FileName)));
            },true);
            DockPanel.SetDock(paste,Dock.Right);
            row.Children.Add(paste);
            string count=item.Entries>0 ? $" · {item.Entries} 项":"";
            row.Children.Add(Label(item.Name+count+" · "+item.Length+" 字节"));
            box.Children.Add(row);
        }
        else if(files.Outgoing is {} sent && state.TransferFile==null)
            box.Children.Add(Label(sent.Name+" · 等待 "+state.DeviceTitle()+" 粘贴",13));
    }

    StackPanel FileDragPanel(Snapshot state,FileDragState drag)
    {
        var box=new StackPanel {Margin=new Thickness(0,6,0,8)};
        var heading=Row(Label("跨屏拖文件 · 实验",16),Label("    "+drag.Status,13));
        if((drag.Outgoing ?? drag.Incoming) is {} gesture){
            heading.Children.Add(ActionButton("取消拖放",()=>link.Run(new("dragCancel",gesture.File.Token,state.InputSession))));
        }
        else if(drag.Batch?.Supported==true || drag.Both)
            heading.Children.Add(ActionButton(drag.Both?"停止双向拖放":"双向拖放文件和文件夹",
                ()=>link.Run(new("dragBoth",drag.Both?"off":"on",state.Online))));
        box.Children.Add(heading);
        if(!drag.Supported && !drag.Send && !drag.AtPointer && drag.Folder=="")return box;
        var device=state.Online;
        var sender=new CheckBox {Content="允许拖出",IsChecked=drag.Send,IsEnabled=drag.Supported || drag.Send,
            VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,18,0)};
        sender.Click+=(_,_)=>link.Run(new("dragSend",sender.IsChecked==true?"on":"off",device));
        var receiver=new CheckBox {Content="在松手处接收",IsChecked=drag.AtPointer,
            IsEnabled=drag.Supported || drag.AtPointer,VerticalAlignment=VerticalAlignment.Center};
        receiver.Click+=(_,_)=>link.Run(new("dropAtPointer",receiver.IsChecked==true?"on":"off",device));
        box.Children.Add(Row(sender,receiver));
        if(drag.Folder!="")
            box.Children.Add(Row(Label("旧版接收仍开启。勾选「在松手处接收」即可切换。",13),
                ActionButton("停用旧版接收",()=>link.Run(new("dragFolder","off",device)))));
        if(drag.Batch is {} batch && (batch.Supported || batch.Send || batch.Receive) && (drag.Send || drag.AtPointer)){
            var consent=Row();
            void Allow(bool on,string text,string command){
                var toggle=new CheckBox {Content=text,IsChecked=on,IsEnabled=batch.Supported || on,
                    Margin=new Thickness(0,4,18,2)};
                toggle.Click+=(_,_)=>link.Run(new(command,toggle.IsChecked==true?"on":"off",device));
                consent.Children.Add(toggle);
            }
            if(drag.Send)Allow(batch.Send,"拖出多项和文件夹","dragSendGroups");
            if(drag.AtPointer)Allow(batch.Receive,"接收拖来的多项和文件夹","dragReceiveGroups");
            box.Children.Add(consent);
            if(batch.Send || batch.Receive){
                box.Children.Add(Label(batch.Status+"。含文件夹内全部项目，最多选 128 项，展开后 4096 项、256 MiB。",13));
            }
        }
        box.Children.Add(Label("拖到另一台电脑的桌面或文件夹，松手复制。Esc 取消。单文件最多 64 MiB。",13));
        return box;
    }

    StackPanel ReceiveFolderControls(Snapshot state,ReceiveFolders settings,bool groups)
    {
        var box=new StackPanel {Margin=new Thickness(0,8,0,4)};
        box.Children.Add(Label("自动接收",16));
        void FolderRow(bool group){
            string? path=group ? settings.Group:settings.Single;
            string kind=group ? "多项和文件夹":"单文件";
            var row=new DockPanel();
            var title=Label(kind);
            title.Width=104;
            row.Children.Add(title);
            var actions=new StackPanel {Orientation=Orientation.Horizontal};
            DockPanel.SetDock(actions,Dock.Right);
            row.Children.Add(actions);
            var choose=ActionButton(path==null ? "选择目录…":"更换…",()=>{
                var dialog=new Microsoft.Win32.OpenFolderDialog {
                    Title="允许并记住自动接收来自 "+state.DeviceTitle()+" 的"+kind+" · 同名另存，不自动打开"
                };
                if(dialog.ShowDialog(this)==true)
                    link.Run(new(group ? "setGroupFolder":"setSingleFolder",settings.Token,state.Online,
                        Encoding.UTF8.GetBytes(dialog.FolderName)));
            });
            System.Windows.Automation.AutomationProperties.SetName(choose,"选择"+kind+"自动接收目录");
            actions.Children.Add(choose);
            if(path!=null){
                var clear=ActionButton("停用",()=>link.Run(new(group ? "clearGroupFolder":"clearSingleFolder",
                    settings.Token,state.Online)));
                clear.ToolTip="下次接收时重新询问，已保存的文件保留";
                System.Windows.Automation.AutomationProperties.SetName(clear,"停用"+kind+"自动接收");
                actions.Children.Add(clear);
            }
            var location=Label(path ?? "收到时询问",13);
            location.TextWrapping=TextWrapping.NoWrap;
            location.TextTrimming=TextTrimming.CharacterEllipsis;
            location.ToolTip=path;
            row.Children.Add(location);
            box.Children.Add(row);
        }
        FolderRow(false);
        if(groups)FolderRow(true);
        box.Children.Add(Label("仅用于这台设备直接发送的文件。停用后，收到时重新询问。",12));
        if(settings.Notice!="")box.Children.Add(Label(settings.Notice));
        return box;
    }

    StackPanel FileSettings(Snapshot state)
    {
        var panel=new StackPanel();
        if(state.FileClipboard is {} files)panel.Children.Add(Section(ClipboardFilesPanel(state,files)));
        if(state.FileDrag is {} drag)panel.Children.Add(Section(FileDragPanel(state,drag)));
        if(state.AutoReceive is {} settings && state.TransferFile==null)
            panel.Children.Add(Section(ReceiveFolderControls(state,settings,state.FileClipboard?.Groups==true)));
        return panel;
    }

    StackPanel FilesPanel(Snapshot state,PeerView peer)
    {
        var panel=new StackPanel();
        string name=state.DeviceTitle();
        bool groups=state.FileClipboard?.Groups==true;
        if(state.FileDrag is {} drag && (drag.Outgoing ?? drag.Incoming) is {} gesture)
            panel.Children.Add(ActionButton("取消拖放",()=>link.Run(new("dragCancel",gesture.File.Token,state.InputSession))));
        if(state.FileClipboard is {} files)ClipboardActivity(panel,state,files);
        if(state.TransferFile is {} f)
        {
            var note=f.Phase switch {"scan"=>"正在核对","pack"=>"正在准备副本","save"=>"正在还原目录","pull"=>"正在请求文件","offer"=>"等待 "+name+" 接收","wait"=>"收到文件请求","send"=>"发送中",_=>"接收中"};
            string detail=f.Entries>0 ? $" · {f.Entries} 项":"";
            panel.Children.Add(Label($"{note} · {f.Name}{detail}"));
            if(f.Phase!="scan")panel.Children.Add(Label(f.ProgressText,13));
            if(f.Phase is "send" or "receive"){
                var bar=new ProgressBar {Maximum=Math.Max(1,f.Length),Value=f.Length==0?1:f.Offset,Height=6};
                System.Windows.Automation.AutomationProperties.SetName(bar,"文件传输进度");
                panel.Children.Add(bar);
            }
            var cancel=ActionButton(f.Phase=="wait" ? "拒绝":"取消传输",()=>link.Run(new("cancelFile",f.Token,peer.Id)));
            if(f.Phase=="wait")
                panel.Children.Add(Row(ActionButton("保存到…",()=>{
                    if(f.Entries>0){
                        var folder=new Microsoft.Win32.OpenFolderDialog{
                            Title="选择批量接收目录 · 以后来自 "+name+" 的批量发送自动保存到此处，同名另存"
                        };
                        if(folder.ShowDialog(this)==true)
                            link.Run(new("acceptFile",f.Token,peer.Id,Encoding.UTF8.GetBytes(folder.FolderName)));
                        return;
                    }
                    var dialog=new Microsoft.Win32.SaveFileDialog {
                        Title="接收来自 "+name+" 的文件 · 记住此目录并自动接收，同名另存",
                        FileName=f.Name,OverwritePrompt=true,AddExtension=false
                    };
                    if(dialog.ShowDialog(this)==true)
                        link.Run(new("acceptFile",f.Token,peer.Id,Encoding.UTF8.GetBytes(dialog.FileName)));
                },true),cancel));
            else panel.Children.Add(cancel);
        }
        else
        {
            var note=Label(groups ? "拖到这里发送文件或文件夹":"拖入一个文件发送副本 · 最多 64 MiB");
            bool Confirm(string[] paths)
            {
                if(paths.Length is 0 or >128 || paths.Any(path=>!Path.IsPathFullyQualified(path) ||
                    path.StartsWith(@"\\") || path.StartsWith("//")))return false;
                if(paths.Length==1 && File.Exists(paths[0])){
                    if(!peer.SendFilesTrusted && MessageBox.Show(this,"向 "+name+" 发送副本并记住许可？\n"+paths[0],"发送文件",
                        MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
                    link.Run(new("offerFile",paths[0],peer.Id));
                    return true;
                }
                if(!groups){
                    note.Text="请只拖入一个本地普通文件";
                    return false;
                }
                if(!peer.SendGroupsTrusted && MessageBox.Show(this,$"向 {name} 发送所选的 {paths.Length} 项及文件夹内的子项目？\n批量发送许可只需确认一次，可在设备权限中撤销。","批量发送",
                    MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
                link.Run(new("offerGroup","",peer.Id,JsonSerializer.SerializeToUtf8Bytes(paths)));
                return true;
            }
            var choose=ActionButton("选择文件发送…",()=>{
                var dialog=new Microsoft.Win32.OpenFileDialog{
                    Title="发送副本给 "+name+(groups ? " · 单文件 64 MiB，多选 256 MiB":" · 最多 64 MiB"),
                    Multiselect=groups,DereferenceLinks=false
                };
                if(dialog.ShowDialog(this)==true)Confirm(dialog.FileNames);
            });
            if(groups)panel.Children.Add(Row(choose,ActionButton("选择文件夹…",()=>{
                var dialog=new Microsoft.Win32.OpenFolderDialog{
                    Title="发送文件夹给 "+name+" · 合计 256 MiB、4096 项，避开隐藏项和链接",Multiselect=true
                };
                if(dialog.ShowDialog(this)==true)Confirm(dialog.FolderNames);
            })));
            else panel.Children.Add(choose);
            var drop=new Border { Child=note,AllowDrop=true,Padding=new Thickness(12,6,12,6),
                BorderBrush=Brushes.SteelBlue,BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(8),
                Background=Brushes.Transparent };
            drop.DragOver+=(_,e)=>{
                bool ok=e.Data.GetDataPresent(DataFormats.FileDrop,false) && e.AllowedEffects.HasFlag(DragDropEffects.Copy);
                e.Effects=ok ? DragDropEffects.Copy : DragDropEffects.None;
                drop.Background=ok ? new SolidColorBrush(Color.FromArgb(36,60,120,210)) : Brushes.Transparent;
                e.Handled=true;
            };
            drop.DragLeave+=(_,_)=>drop.Background=Brushes.Transparent;
            drop.Drop+=(_,e)=>{
                drop.Background=Brushes.Transparent;
                e.Handled=true;
                e.Effects=DragDropEffects.None;
                if(e.AllowedEffects.HasFlag(DragDropEffects.Copy) &&
                    e.Data.GetData(DataFormats.FileDrop,false) is string[] paths && Confirm(paths))
                    e.Effects=DragDropEffects.Copy;
            };
            panel.Children.Add(drop);
        }
        if(state.RetryFile is {} retry && state.TransferFile==null){
            panel.Children.Add(Label("发送中断 · "+retry.Detail));
            panel.Children.Add(Label("先核对 "+name+" 是否已保存。中断后 10 分钟内可从头重发，同名会另存。",13));
            panel.Children.Add(Row(ActionButton("重新发送",()=>link.Run(new("retryFile",retry.Token,peer.Id))),
                ActionButton("忽略",()=>link.Run(new("dismissRetry",retry.Token,peer.Id)))));
        }else if(state.FileMessage!="")panel.Children.Add(Label(state.FileMessage));
        return panel;
    }
}
