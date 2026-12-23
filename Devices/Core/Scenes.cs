using System.Text.Json;

namespace Devices;

// Values are relative to this device. Only preferences live in a preset.
public sealed record Scene(string Id,string Name,string Main,string Keys,string Text,string Images,
                           string Audio,string Files,string Windows);
public sealed record SceneReview(string Id,string Token,string Summary,bool KeysChanged,bool NeedsInput)
{
    // Do not expose live session identifiers in the scene summary or stored presets.
    internal string? PictureToken {get;init;}
}
public sealed partial class Link
{
    SceneReview? review;
    string sceneNotice="";
    sealed record Plan(string[] Sync,bool Forward,bool Reverse,string Summary,bool KeysChanged);
    static bool Mode(string? value) => value is "保持" or "推荐" or "发送" or "接收" or "双向" or "关闭";
    static bool ValidScene(Scene s) => s.Name is { Length:>0 and <=32 } && !s.Name.Any(char.IsControl)
        && s.Name.Trim()==s.Name && s.Main is "未指定" or "本机" or "另一台电脑" &&
        new[]{s.Keys,s.Text,s.Images,s.Audio,s.Files,s.Windows}.All(Mode);

    static string Resolve(Scene s,string mode,string feature)
    {
        if (mode!="推荐") return mode;
        if (feature is "文本" or "图片" or "文件") return "双向";
        if (s.Main=="未指定") return "待指定";
        return (feature=="键鼠")== (s.Main=="本机") ? "发送":"接收";
    }

    Plan Preview(Scene s)
    {
        var p=Current;
        var lines=new List<string>{$"{s.Name} → {(p.Alias=="" ? p.Name : p.Alias)} · 主力机 {(s.Main=="另一台电脑" ? View().DeviceTitle():s.Main)}"};
        var sync=new HashSet<string>(p.Sync ?? []);
        string[] grants=p.Grants ?? [];
        foreach(var (kind,mode) in new[]{("文本",s.Text),("图片",s.Images)})
        {
            var value=Resolve(s,mode,kind);
            if(value=="保持") continue;
            foreach(var direction in Directions.Where(d=>d.EndsWith(kind)))
            {
                bool enable=value=="双向" || direction.StartsWith(value);
                if(enable && (!clipboard || !grants.Contains(direction)))
                {
                    lines.Add(direction+" · 缺少能力或本机许可，跳过");
                    continue;
                }
                if(enable) sync.Add(direction); else sync.Remove(direction);
                lines.Add(direction+" · "+(enable==wanted.ContainsKey(direction) ? (enable?"保持开启":"保持关闭") :
                    enable?"申请开启，需另一台电脑允许":"停止"));
            }
        }
        bool forward=p.AutoInput,reverse=p.AutoReverse;
        var keys=Resolve(s,s.Keys,"键鼠");
        bool change=false;
        if(keys=="待指定") lines.Add("键鼠 · 请指定主力机，保持现状");
        else if(keys!="保持")
        {
            bool send=keys is "发送" or "双向", receive=keys is "接收" or "双向";
            bool f=role=="S1"?send:receive, r=role=="S1"?receive:send;
            if (samePlatform && f!=r) lines.Add("键鼠 · 同系统仅支持双向跨屏，跳过单向设置");
            else if (f==forward && r==reverse) lines.Add("键鼠 · 保持"+keys);
            else if ((f || r) && externalInput) lines.Add("键鼠 · Deskflow 正在运行，保留现有设置");
            else if ((f || r) && recovery!="") lines.Add("键鼠 · 正在恢复桌面，保留现有设置");
            else if (pictureControl || !Mutual && (intent!="" && edge=="" || reverseRequest!="" && !macEdge || request!=""))
                lines.Add("键鼠 · 有独立控制请求或会话，跳过");
            else if ((f || r) && (!canShare || desk==null || releasePending ||
                send && !grants.Contains(SendInput) || receive && !grants.Contains(ReceiveInput)))
                lines.Add("键鼠 · "+keys+" 缺少能力或本机许可，跳过");
            else
            {
                change=true;
                string before=forward && reverse ? "双向" : !forward && !reverse ? "关闭" :
                    (role=="S1" ? forward : reverse) ? "发送" : "接收";
                if(picture!=null){
                    if(sharedPicture || receivingPicture) lines.Add("画中画 · 保留画面，释放已按下的键和鼠标按钮");
                    else if(!picture.Live) lines.Add("画中画 · 保留待确认的请求");
                    else if(f && r && PictureAllowed) lines.Add("画中画 · 保留画面，双方键鼠就绪后可点击操作");
                    else lines.Add("画中画 · 保留画面，仅查看");
                }
                forward=f;
                reverse=r;
                lines.Add("跨屏键鼠 · "+before+" → "+keys+(keys=="关闭"?"":"，等待另一台电脑匹配"));
            }
        }
        foreach(var (kind,mode) in new[]{("音频",s.Audio),("文件",s.Files),("应用窗口",s.Windows)})
            if(mode!="保持") lines.Add(kind+" · "+Resolve(s,mode,kind)+"（仅保存偏好，未接入）");
        if(lines.Count==1) lines.Add("全部保持现状");
        return new(sync.Order().ToArray(),forward,reverse,string.Join("\n",lines),change);
    }

    void SceneCommand(Command cmd)
    {
        if (online=="" || cmd.Id!=online || !modern) return;
        var scenes=Current.Scenes ?? [];
        var selected=scenes.FirstOrDefault(s=>s.Id==cmd.Value);
        var previous=review;
        review=null;
        sceneNotice="";
        if (cmd.Action=="saveScene")
        {
            Scene? item;
            try { item=JsonSerializer.Deserialize<Scene>(cmd.Value); }
            catch (JsonException) { item=null; }
            if(item==null || !ValidScene(item) || scenes.Any(s=>s.Id!=item.Id && s.Name==item.Name))
            { sceneNotice="请使用 1–32 字的独立名称，不含首尾空格。"; return; }
            if(item.Id=="")
            {
                if(scenes.Length>=32) { sceneNotice="每台设备最多保存 32 个场景。"; return; }
                item=item with {Id=Guid.NewGuid().ToString("N")};
                scenes=[..scenes,item];
            }
            else if(scenes.Any(s=>s.Id==item.Id)) scenes=scenes.Select(s=>s.Id==item.Id?item:s).ToArray();
            else return;
            Replace(Current with {Scenes=scenes});
            sceneNotice="已保存到本机，未改变共享";
        }
        if(cmd.Action=="deleteScene" && selected!=null)
        {
            Replace(Current with {Scenes=scenes.Except([selected]).ToArray()});
            sceneNotice="场景已删除，当前共享不变";
        }
        if(cmd.Action=="previewScene" && selected!=null)
        {
            var plan=Preview(selected);
            review=new(selected.Id,Guid.NewGuid().ToString("N"),plan.Summary,plan.KeysChanged,plan.KeysChanged && (plan.Forward || plan.Reverse))
                {PictureToken=plan.KeysChanged ? picture?.Token : null};
        }
        if(cmd.Action=="applyScene" && previous!=null && previous.Token==cmd.Value &&
            scenes.FirstOrDefault(s=>s.Id==previous.Id) is {} pick)
        {
            var plan=Preview(pick);
            if(plan.Summary!=previous.Summary || plan.KeysChanged!=previous.KeysChanged ||
               plan.KeysChanged && previous.PictureToken!=picture?.Token)
            { sceneNotice="共享状态已变，请重新预览。"; return; }
            Replace(Current with {Sync=plan.Sync,AutoInput=plan.Forward,AutoReverse=plan.Reverse});
            if(plan.KeysChanged)
            {
                ResetShared();
                EndInput();
                StopReverse();
                restore=restoreReverse=dirty=true;
            }
            foreach(var d in Directions)
            {
                if((d.EndsWith("文本") ? pick.Text : pick.Images)=="保持") continue;
                if(plan.Sync.Contains(d) && Current.Grants?.Contains(d)==true) wanted.TryAdd(d,Guid.NewGuid().ToString("N"));
                else Pause(d);
            }
            sceneNotice="已应用可用项，实际共享状态见上方";
        }
    }
}
