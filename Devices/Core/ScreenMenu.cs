namespace Devices;

// Local UI model only. No menu commands, indices or captions go over the network.
public sealed record ScreenItem(string Title,string Key,string Kind="");
public sealed partial class Link
{
    sealed record Choice(string Title,string Action="",string Value="");
    Choice[] choices=[];
    string menuScope="";
    long menuRevision;

    IEnumerable<Choice> ScreenChoices()
    {
        if(recovery!="" || online=="" || suspended.Count!=0) yield break;
        bool viewer=!SendingPicture;
        if(pendingSwitch is {} pending){
            yield return new("正在收回画中画，等待两端确认");
            yield return new("取消切换","cancelSwitch",pending.Picture);
            yield break;
        }
        if(CanSwitch) yield return new("收回画中画并切到 Windows 双屏","switchDual",picture!.Token);
        if(display is {} d) {
            string mode=d.Mode=="wide" ? "临时扩展画中画" : "Windows 双屏";
            if(d.Phase=="returning"){
                yield return new("正在切回 Mac · 等待 HDMI");
                yield return new("立即结束等待","displayRelease",d.Token);
            } else if(d.Phase=="active"){
                yield return new(mode+" · 已启用");
                yield return new(d.Mode=="wide" ? "停止画中画并收回扩展屏" : "恢复 Mac 桌面","displayStop",d.Token);
            } else {
                yield return new(mode+(d.Phase=="offer" ? " · 请在设备中心核对接线" : d.Phase=="ask" ? " · 等待连接" : " · 正在调整布局"));
                yield return new(d.Phase=="offer" ? "拒绝布局调整" : "取消布局调整","displayStop",d.Token);
            }
        } else if(phase!="" && HandoffStatus() is {} h) {
            yield return new(h.Phase=="switch" ? "请用显示器按键切至 "+h.Local : "手动交接 · 请在设备中心核对");
            if(h.Phase=="switch") yield return new("已看到本机画面","seenDisplay",h.Token);
            yield return new("取消交接","cancelDisplay",h.Token);
        } else if(picture==null && desk!=null) {
            if(CanStartDisplay("dual")) yield return new("使用 Windows 双屏","displayStart","dual");
            if(role=="S1" && CanStartDisplay("wide")) yield return new("临时扩展画中画","displayStart","wide");
            if(CanWatch){
                var screens=otherScreens;
                for(int i=0;i<screens.Length;i++){
                    var m=screens[i];
                    var title=$"查看 {(PeerIsMac ? "Mac":"Windows")} 屏幕 {i+1} · {m.W} × {m.H}";
                    yield return FitsPicture(m,PeerIsMac)
                        ? new(title,"watch",m.Key) : new(title+"（尺寸不支持）");
                }
            }
            if(HandoffStatus() is {Local.Length:>0,Remote.Length:>0} ports)
                yield return new("手动交接到本机 · "+ports.Local,"takeDisplay",ports.RemoteId);
        }
        if(picture is {} p){
            var m=p.Screen;
            int number=Array.IndexOf(viewer ? otherScreens : monitors,m)+1;
            string label=number>0 ? $"屏幕 {number} · {m.W} × {m.H}" : "屏幕已变化";
            if(!p.Live && !viewer && number>0)
                yield return new("允许共享并记住 · "+label,"showScreen",p.Token);
            else if(display==null)
                yield return new((p.Live ? viewer ? "正在查看 · " : "正在共享 · " : "正在连接 · ")+label);
            if(display?.Mode!="wide")
                yield return new(p.Live ? "停止画中画" : viewer ? "取消查看" : "拒绝共享","closePicture",p.Token);
        }
        if(modern && desk!=null) yield return new("识别屏幕","identify");
    }

    // A menu may stay open across a reconnect or a change in monitor order.
    // Resolve a click against the current list under the same lock as Run.
    ScreenItem[] MenuItems()
    {
        var next=ScreenChoices().ToArray();
        var scope=online+"/"+desk?.Key+"/"+ActivePlan?.Scope("menu");
        if(scope!=menuScope || !next.SequenceEqual(choices)){
            menuRevision++;
            menuScope=scope;
            choices=next;
        }
        return choices.Select((item,i)=>new ScreenItem(item.Title,item.Action=="" ? "" : $"{menuRevision}/{i}",item.Action switch {
            "displayStart"=>item.Value,"switchDual"=>"dual",
            "displayStop" when display?.Phase=="active"=>display.Mode=="dual" ? "home":"stop",
            "watch"=>"watch","closePicture"=>"stop",_=>item.Action
        })).ToArray();
    }
    Command? ResolveScreenItem(Command cmd)
    {
        if(online=="" || cmd.Id!=online || string.IsNullOrEmpty(cmd.Value)) return null;
        int index=Array.FindIndex(MenuItems(),item=>item.Key==cmd.Value);
        if(index<0) return null;
        var item=choices[index];
        return new(item.Action,item.Value,online);
    }
}
