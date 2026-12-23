using System;
using System.Windows;
using System.Windows.Controls;

namespace Devices;

// Reflect the actual state after every toggle, including an AutomationPeer
// change without a Click and a rejected write that must re-check the box.
sealed class PictureChoice : StackPanel
{
    public PictureChoice(bool viewOnly,string message,Func<bool,(bool ViewOnly,string Warning)> apply)
    {
        var check=new CheckBox{Content="画中画只看 · 保留边缘跨屏",IsChecked=viewOnly,Margin=new Thickness(6,9,0,6)};
        var warning=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(6,0,6,4)};
        void ShowWarning(string text){
            warning.Text=text;
            warning.Visibility=text=="" ? Visibility.Collapsed:Visibility.Visible;
        }
        bool updating=false;
        void Change(object sender,RoutedEventArgs e){
            if(updating) return;
            var state=apply(check.IsChecked==true);
            updating=true;
            check.IsChecked=state.ViewOnly;
            updating=false;
            ShowWarning(state.Warning);
        }
        check.Checked+=Change;
        check.Unchecked+=Change;
        ShowWarning(message);
        Children.Add(check);
        Children.Add(warning);
    }
}
