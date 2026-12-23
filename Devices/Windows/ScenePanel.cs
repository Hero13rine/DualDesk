using System;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Devices;

sealed partial class Dashboard
{
    // Keep the editor attached during unrelated dashboard updates. Drafts live
    // only in this UI and must never cross an identity or connection boundary.
    readonly StackPanel sceneSlot=new();
    string sceneKey="";
    TextBlock? sceneFeedback;

    void UpdateScene(Snapshot s)
    {
        bool show=s.Modern && s.Online!="" && s.Remaining==0 && settingsOpen && section=="场景" &&
            (selection=="" || selection==s.Online) && s.Peers.Any(p=>p.Id==s.Online);
        var key=show ? JsonSerializer.Serialize(new {s.Online,Title=s.DeviceTitle(),s.Scenes,s.Review}) : "";
        if(sceneKey!=key){
            sceneKey=key;
            sceneSlot.Children.Clear();
            sceneFeedback=null;
            if(show)sceneSlot.Children.Add(ScenePanel(s));
        }
        if(sceneFeedback!=null && sceneFeedback.Text!=s.SceneNotice){
            sceneFeedback.Text=s.SceneNotice;
            sceneFeedback.Visibility=s.SceneNotice=="" ? Visibility.Collapsed : Visibility.Visible;
            if(s.SceneNotice!="")((Expander)sceneSlot.Children[0]).IsExpanded=true;
        }
    }

    Expander ScenePanel(Snapshot s)
    {
        var stack=new StackPanel();
        string device=s.Online;
        void Send(string action,string value)=>link.Run(new(action,value,device));
        void Add(UIElement element)=>stack.Children.Add(element);
        Add(Label("方向以本机为准。保持表示不改该项。保存不会启动共享。"));
        sceneFeedback=Label("");
        sceneFeedback.Visibility=Visibility.Collapsed;
        Add(sceneFeedback);
        if (s.Review is {} plan)
        {
            Add(Label(plan.Summary));
            Add(Row(ActionButton("确认应用可用项",()=>Send("applyScene",plan.Token),true),
                ActionButton("取消",()=>Send("dismissScene",""))));
        }
        else
        {
            var name=new TextBox {MaxLength=32,MinWidth=180};
            var grid=new UniformGrid {Columns=3};
            string[] modes=["保持","推荐","发送","接收","双向","关闭"];
            ComboBox Choice(string label,string[] options)
            {
                var field=new ComboBox {ItemsSource=options,SelectedIndex=0,Margin=new Thickness(0,0,8,6)};
                var cell=new StackPanel();
                cell.Children.Add(Label(label));
                cell.Children.Add(field);
                grid.Children.Add(cell);
                return field;
            }
            var main=Choice("主力机",["未指定","本机",s.DeviceTitle()]);
            var keys=Choice("键鼠",modes);
            var text=Choice("文本",modes);
            var images=Choice("图片",modes);
            var audio=Choice("音频 · 仅偏好",modes);
            var files=Choice("文件 · 仅偏好",modes);
            var windows=Choice("应用窗口 · 仅偏好",modes);
            string id="";
            string Value(ComboBox box)=>(string)box.SelectedItem;
            var save=ActionButton("保存新场景",()=>Send("saveScene",JsonSerializer.Serialize(new Scene(id,name.Text,
                main.SelectedIndex==2?"另一台电脑":Value(main),Value(keys),Value(text),Value(images),Value(audio),Value(files),Value(windows)))));
            void Edit(Scene item)
            {
                id=item.Id;
                name.Text=item.Name;
                main.SelectedIndex=item.Main=="另一台电脑" ? 2 : item.Main=="本机" ? 1 : 0;
                keys.SelectedItem=item.Keys;
                text.SelectedItem=item.Text;
                images.SelectedItem=item.Images;
                audio.SelectedItem=item.Audio;
                files.SelectedItem=item.Files;
                windows.SelectedItem=item.Windows;
                save.Content=id==""?"保存新场景":"更新场景";
                name.Focus();
            }
            foreach(var item in s.Scenes ?? [])
            {
                Add(Label(item.Name,16));
                Add(Row(ActionButton("预览",()=>Send("previewScene",item.Id)),
                    ActionButton("编辑",()=>Edit(item)),
                    ActionButton("删除",()=>{
                        if(MessageBox.Show(this,"删除场景「"+item.Name+"」？","本机场景",MessageBoxButton.YesNo)==MessageBoxResult.Yes)
                            Send("deleteScene",item.Id);
                    })));
            }
            Add(Row(Label("场景名称 "),name));
            Add(grid);
            Add(Row(save,ActionButton("清空表单",()=>Edit(new("","","未指定","保持","保持","保持","保持","保持","保持")))));
        }
        return new Expander {Header="本机场景",Content=stack,IsExpanded=true};
    }
}
