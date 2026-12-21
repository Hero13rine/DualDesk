using System;
using System.Text;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;

namespace Devices;

sealed partial class Dashboard
{
    StackPanel FilesPanel(Snapshot state,PeerView peer)
    {
        var panel=new StackPanel();
        string name=state.DeviceTitle();
        if(state.TransferFile is {} f)
        {
            var note=f.Phase switch {"offer"=>"等待 "+name+" 接收","wait"=>"收到文件请求","send"=>"发送中",_=>"接收中"};
            panel.Children.Add(Label($"{note} · {f.Name} · {f.Length} 字节"));
            if(f.Phase is "send" or "receive")
                panel.Children.Add(new ProgressBar {Maximum=Math.Max(1,f.Length),Value=f.Offset,Height=6});
            var cancel=ActionButton(f.Phase=="wait" ? "拒绝":"取消传输",()=>link.Run(new("cancelFile",f.Token,peer.Id)));
            if(f.Phase=="wait")
                panel.Children.Add(Row(ActionButton("选择位置并记住",()=>{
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
            void Confirm(string file)
            {
                if (peer.SendFilesTrusted || MessageBox.Show(this,"向 "+name+" 发送副本并记住许可？\n"+file,"发送文件",MessageBoxButton.YesNo,
                    MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes)
                    link.Run(new("offerFile",file,peer.Id));
            }
            panel.Children.Add(ActionButton("选择文件发送…",()=>{
                var dialog=new Microsoft.Win32.OpenFileDialog {
                    Title="向 "+name+" 发送一个文件 · 最多 64 MiB",Multiselect=false,DereferenceLinks=false
                };
                if(dialog.ShowDialog(this)==true) Confirm(dialog.FileName);
            }));
            var note=Label("拖入一个文件发送副本 · 最多 64 MiB");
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
                if(!e.AllowedEffects.HasFlag(DragDropEffects.Copy) ||
                    e.Data.GetData(DataFormats.FileDrop,false) is not string[] {Length:1} paths ||
                    !Path.IsPathFullyQualified(paths[0]) || paths[0].StartsWith(@"\\") || !File.Exists(paths[0]))
                { note.Text="请只拖入一个本地普通文件"; return; }
                e.Effects=DragDropEffects.Copy;
                Confirm(paths[0]);
            };
            panel.Children.Add(drop);
        }
        if(state.FileMessage!="") panel.Children.Add(Label(state.FileMessage));
        return panel;
    }
}
