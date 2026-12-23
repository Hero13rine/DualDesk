namespace Devices;

// The board is always in native Mac coordinates. Only Windows is translated.
public sealed class SeamTravel(Desk board)
{
    readonly int left=board.Source.Min(r=>r.X), top=board.Source.Min(r=>r.Y);
    readonly int right=board.Source.Max(r=>r.Right), bottom=board.Source.Max(r=>r.Bottom);
    readonly MonitorRect[] windows=board.DisplayTarget();
    MonitorRect? current;
    int x,y;
    public Offset ReturnPoint { get; private set; }=new(0,0);
    public Stroke Position => new("move",(int)Math.Round((x-left)*65535.0/(right-left-1)),
        (int)Math.Round((y-top)*65535.0/(bottom-top-1)));
    static bool Inside(MonitorRect m,int x,int y)=>x>=m.X && x<m.Right && y>=m.Y && y<m.Bottom;
    static bool Safe(MonitorRect a,MonitorRect b,int along,bool horizontal) => horizontal
        ? along>=Math.Max(a.Y,b.Y)+4 && along<Math.Min(a.Bottom,b.Bottom)-4
        : along>=Math.Max(a.X,b.X)+4 && along<Math.Min(a.Right,b.Right)-4;
    static Offset Map(int x,int y,MonitorRect from,MonitorRect to)=>new(
        to.X+(int)Math.Round((x-from.X)*(to.W-1.0)/(from.W-1)),
        to.Y+(int)Math.Round((y-from.Y)*(to.H-1.0)/(from.H-1)));
    Offset Local(MonitorRect win,int px,int py)=>Map(px,py,win,board.Target[Array.IndexOf(windows,win)]);

    public bool Enter(int px,int py,int dx,int dy,bool held)
    {
        if (held || current!=null) return false;
        int index=Array.FindIndex(board.Target,r=>Inside(r,px,py));
        if(index<0) return false;
        var native=board.Target[index];
        var win=windows[index];
        (x,y)=Map(px,py,native,win);
        if(px<native.X+4 || px>=native.Right-4) {
            if(py<native.Y+4 || py>=native.Bottom-4) return false;
        }
        foreach(var mac in board.Source)
        {
            int sx=dx<0 && x==win.X && mac.Right==x ? -1 :
                dx>0 && x==win.Right-1 && mac.X==x+1 ? 1 : 0;
            int sy=dy<0 && y==win.Y && mac.Bottom==y ? -1 :
                dy>0 && y==win.Bottom-1 && mac.Y==y+1 ? 1 : 0;
            if(sx!=0 && Safe(win,mac,y,true)) sy=0;
            else if(sy!=0 && Safe(win,mac,x,false)) sx=0;
            else continue;
            ReturnPoint=new(px-8*sx,py-8*sy);
            current=mac; x+=3*sx; y+=3*sy;
            return true;
        }
        return false;
    }

    // Walk along each axis to prevent diagonal jumps over holes in multi-screen layouts.
    public bool Advance(int dx,int dy,bool held)
    {
        if(current==null) return false;
        dx=Math.Clamp(dx,-8192,8192); dy=Math.Clamp(dy,-8192,8192);
        int n=Math.Max(Math.Abs(dx),Math.Abs(dy)), ax=0,ay=0;
        for(int i=0;i<n;i++)
        {
            ax+=Math.Abs(dx); ay+=Math.Abs(dy);
            if(ax>=n) { ax-=n; if(Step(Math.Sign(dx),0,held,n-i-1,n,Math.Abs(dx))) return true; }
            if(ay>=n) { ay-=n; if(Step(0,Math.Sign(dy),held,n-i-1,n,Math.Abs(dy))) return true; }
        }
        return false;
    }
    bool Step(int dx,int dy,bool held,int remaining,int steps,int distance)
    {
        int nx=x+dx,ny=y+dy;
        if(!Inside(current!,nx,ny))
        {
            var hit=board.Source.FirstOrDefault(r=>Inside(r,nx,ny));
            if(hit==null)
            {
                if(held) return false;
                var win=windows.FirstOrDefault(r=>Inside(r,nx,ny));
                if(win==null || !Safe(current!,win,dx!=0?y:x,dx!=0)) return false;
                // Convert the seam to native coordinates first so the safety
                // margin stays local even with proportional screen alignment.
                var edge=Local(win,nx,ny);
                var native=board.Target[Array.IndexOf(windows,win)];
                int limit=(dx!=0 ? native.W : native.H)-1;
                double scale=(double)limit/Math.Max(1,(dx!=0 ? win.W : win.H)-1);
                int inset=Math.Min(limit,Math.Clamp((int)Math.Round(remaining*distance*scale/steps),2,32));
                ReturnPoint=new(edge.X+dx*inset,edge.Y+dy*inset);
                current=null;
                return true;
            }
            current=hit;
        }
        x=nx; y=ny;
        return false;
    }
}
