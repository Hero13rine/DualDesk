namespace Devices;

// Pixel positions in the native desktop coordinates of the named monitor.
// Edges are half-open. The Mac adapter uses Quartz points with the same origin.
public sealed record DragArea(int X,int Y,int W,int H)
{
    public bool Contains(int x,int y)=>x>=X && x<X+W && y>=Y && y<Y+H;
    public static DragArea Card(MonitorRect screen,double scale)
    {
        int width=Math.Min(screen.W-24,(int)Math.Round(390*scale));
        int height=Math.Min(screen.H-24,(int)Math.Round(104*scale));
        int margin=Math.Min((screen.H-height)/2,(int)Math.Round(74*scale));
        return new(screen.X+(screen.W-width)/2,screen.Bottom-height-margin,width,height);
    }
}

// The ordinary input route intentionally ignores held buttons. A native file
// drag stays on its source. The same projection is used for either role.
public sealed record DragSeam(MonitorRect From,MonitorRect To,string Edge,DragArea Gate,int First,int Last)
{
    static int Map(int n,int low,int high,int first,int last)=>
        high<=low ? first : first+(int)Math.Round((n-low)*(double)(last-first)/(high-low));
    public static DragSeam[] Routes(Desk board,bool source)
    {
        var paths=new List<DragSeam>();
        var panels=board.DisplayTarget();
        foreach(var a in board.Source)
        for(int i=0;i<panels.Length;i++){
            var b=panels[i];
            var local=source?a:b;
            var far=source?b:a;
            var from=source?a:board.Target[i];
            var to=source?board.Target[i]:a;
            string edge=local.Right==far.X?"right":local.X==far.Right?"left":
                        local.Bottom==far.Y?"bottom":local.Y==far.Bottom?"top":"";
            if(edge=="")continue;
            bool horizontal=edge is "right" or "left";
            int Start(MonitorRect r)=>horizontal?r.Y:r.X;
            int End(MonitorRect r)=>horizontal?r.Bottom-1:r.Right-1;
            int Convert(int n,MonitorRect view,MonitorRect native)=>Map(n,Start(view),End(view),Start(native),End(native));
            int low=Math.Max(Start(local),Start(far))+4;
            int high=Math.Min(End(local),End(far))-4;
            if(low>high)continue;
            int p=Math.Max(Start(from)+4,Convert(low,local,from));
            int q=Math.Min(End(from)-4,Convert(high,local,from));
            if(q-p<4)continue;
            var gate=horizontal ? new DragArea(edge=="right"?from.Right-10:from.X,p,10,q-p+1) :
                new DragArea(p,edge=="bottom"?from.Bottom-10:from.Y,q-p+1,10);
            int Far(int n)=>Convert(Math.Clamp(Convert(n,from,local),low,high),far,to);
            paths.Add(new(from,to,edge,gate,Far(p),Far(q)));
        }
        return paths.ToArray();
    }

    // A physical pointer has no room to move beyond the outside edge. Once
    // the OS confirms a local copy drag, use the same drop window full-screen
    // and put the pointer just inside its opposite edge. No click is sent.
    public bool AtEdge(int x,int y)=>Gate.Contains(x,y) && (Edge switch {
        "right"=>x>=From.Right-2, "left"=>x<From.X+2,
        "bottom"=>y>=From.Bottom-2, "top"=>y<From.Y+2,_=>false
    });
    public Offset Anchor(int x,int y)
    {
        if(!Gate.Contains(x,y))throw new ArgumentOutOfRangeException();
        if(Edge is "left" or "right"){
            int v=Map(y,Gate.Y,Gate.Y+Gate.H-1,First,Last);
            return new(Edge=="right"?From.X+16:From.Right-17,Map(v,To.Y,To.Bottom-1,From.Y,From.Bottom-1));
        }
        int u=Map(x,Gate.X,Gate.X+Gate.W-1,First,Last);
        return new(Map(u,To.X,To.Right-1,From.X,From.Right-1),Edge=="bottom"?From.Y+16:From.Bottom-17);
    }
    public DragPoint? Project(int x,int y)
    {
        if(x<From.X || x>=From.Right || y<From.Y || y>=From.Bottom)return null;
        int depth=Edge switch {
            "right"=>x-From.X,"left"=>From.Right-1-x,"bottom"=>y-From.Y,_=>From.Bottom-1-y
        };
        if(depth<5)return null;
        return new(To.Key,Map(x,From.X,From.Right-1,To.X,To.Right-1),Map(y,From.Y,From.Bottom-1,To.Y,To.Bottom-1));
    }
}
