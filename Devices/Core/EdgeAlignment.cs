namespace Devices;

public sealed partial record Desk
{
    // Infer the orientation from the longest existing seam, even when a tall
    // screen is deliberately offset far above its neighbour.
    public string ContactSide(Offset at)
    {
        int best=0;
        string side="";
        foreach(var a in Source)
        foreach(var b in Target)
        {
            int x=b.X+at.X,y=b.Y+at.Y;
            int h=Math.Min(a.Bottom,y+b.H)-Math.Max(a.Y,y);
            int w=Math.Min(a.Right,x+b.W)-Math.Max(a.X,x);
            if(h>best && (a.Right==x || a.X==x+b.W)) { best=h; side=a.Right==x?"right":"left"; }
            if(w>best && (a.Bottom==y || a.Y==y+b.H)) { best=w; side=a.Bottom==y?"bottom":"top"; }
        }
        return side;
    }

    // Both adapters consume exactly these rectangles. The saved custom offset
    // and the actual desktop coordinates stay untouched when fitting the edge.
    public MonitorRect[]? Projected
    {
        get
        {
            if(FitSide=="") return null;
            bool horizontal=FitSide is "left" or "right";
            int Start(MonitorRect r)=>horizontal?r.Y:r.X;
            int End(MonitorRect r)=>horizontal?r.Bottom:r.Right;
            int a0=Source.Min(Start),b0=Target.Min(Start);
            double scale=(Source.Max(End)-a0)/(double)(Target.Max(End)-b0);
            int Map(int v)=>a0+(int)Math.Round((v-b0)*scale);
            var panels=Target.Select(b=>horizontal
                ? b with { Y=Map(b.Y), H=Map(b.Bottom)-Map(b.Y) }
                : b with { X=Map(b.X), W=Map(b.Right)-Map(b.X) }).ToArray();
            if(panels.Any(r=>r.W<16 || r.H<16)) return null;
            // Move the groups together until their first contact. Blank regions
            // between monitors must never turn into a crossing.
            var offsets=(from a in Source from b in panels
                where End(a)>Start(b) && End(b)>Start(a)
                select (Distance:FitSide switch {
                    "left"=>a.X-b.Right, "right"=>a.Right-b.X,
                    "top"=>a.Y-b.Bottom, _=>a.Bottom-b.Y },
                    Span:Math.Min(End(a),End(b))-Math.Max(Start(a),Start(b)))).ToArray();
            if(offsets.Length==0) return null;
            int shift=FitSide is "right" or "bottom" ? offsets.Max(t=>t.Distance):offsets.Min(t=>t.Distance);
            if(!offsets.Any(t=>t.Distance==shift && t.Span>8)) return null;
            return panels.Select(r=>horizontal ? r with { X=r.X+shift } : r with { Y=r.Y+shift }).ToArray();
        }
    }
    public MonitorRect[] DisplayTarget()=>Projected ?? Target.Select(r=>r with { X=r.X+Shift.X,Y=r.Y+Shift.Y }).ToArray();
}
