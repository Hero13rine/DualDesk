namespace Devices;

// Windows publishes the identities and rectangles it verified locally. The Mac
// can check this contract but cannot supply a layout to the Windows adapter.
public sealed record DisplayPlan(MonitorRect Main,MonitorRect Shared)
{
    public bool Valid() => Main is {X:0,Y:0} && Shared!=null && Desk.Valid([Main,Shared]) &&
        Main.W<=8192 && Main.H<=8192 && Shared.W>Shared.H && Shared.W<=4096 &&
        Shared.H%4==0 && (Shared.Right==0 || Shared.X==Main.W) && Shared.Y<Main.H && Shared.Bottom>0;
    public MonitorRect Panel(string mode)=>mode=="wide" ? Shared with {X=Main.W,Y=0}:Shared;
    public bool Single(MonitorRect[]? screens)=>screens is [var main] && main==Main;
    public bool Matches(MonitorRect[]? screens,string mode)=>Valid() && mode is "dual" or "wide" &&
        screens is [_,_] && screens.Contains(Main) && screens.Contains(Panel(mode));
    public string Scope(string mode)=>$"{mode}|{Main.Key}|{Main.W}x{Main.H}|{Shared.Key}|{Shared.W}x{Shared.H}@{Shared.X},{Shared.Y}";
    [System.Text.Json.Serialization.JsonIgnore]
    public string Description=>$"{Main.W} × {Main.H}  ·  {Shared.W} × {Shared.H} {(Shared.X<0?"左侧":"右侧")}";
}
