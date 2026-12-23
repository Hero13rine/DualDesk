using Devices;

static class DragRouteTests
{
    static void Check(bool ok){if(!ok)throw new InvalidDataException("file drag geometry");}
    internal static void Run(){
        MonitorRect a=new("A",-1280,-100,1280,720);
        MonitorRect b=new("B",200,-400,1920,1080);
        foreach(string edge in new[]{"left","right","top","bottom"})
        foreach(bool fitted in new[]{true,false}){
            var board=new Desk([a],[b],new(0,0),"");
            board=board with {Shift=board.Beside(edge),FitSide=fitted?edge:""};
            var path=DragSeam.Routes(board,true).Single();
            var reverse=DragSeam.Routes(board,false).Single();
            Check(path.Edge==edge && reverse.Edge!=edge && reverse.To==a && reverse.From==b);
            foreach(var route in new[]{path,reverse}){
                var from=route.From;
                var to=route.To;
                var gate=route.Gate;
                Check(gate.X>=from.X && gate.Y>=from.Y && gate.X+gate.W<=from.X+from.W && gate.Y+gate.H<=from.Y+from.H);
                int x=gate.X+gate.W/2,y=gate.Y+gate.H/2;
                Check(!route.AtEdge(x,y));
                Check(route.AtEdge(route.Edge=="right"?from.X+from.W-1:route.Edge=="left"?from.X:x,
                    route.Edge=="bottom"?from.Y+from.H-1:route.Edge=="top"?from.Y:y));
                var warp=route.Anchor(x,y);
                var position=route.Project(warp.X,warp.Y);
                Check(position?.Screen==to.Key && Math.Abs(position.X-(to.X+to.W/2))<(route.Edge is "left" or "right"?to.W/2:4));
                Check(Math.Abs(position.Y-(to.Y+to.H/2))<(route.Edge is "left" or "right"?4:to.H/2));
                var centre=route.Project(from.X+from.W/2,from.Y+from.H/2);
                Check(Math.Abs(centre.X-to.X-to.W/2)<=2 && Math.Abs(centre.Y-to.Y-to.H/2)<=2);
                Check(route.Project(from.X-1,from.Y)==null && route.Project(from.X+from.W,from.Y)==null);
                int rx=route.Edge=="right"?from.X:route.Edge=="left"?from.X+from.W-1:warp.X;
                int ry=route.Edge=="bottom"?from.Y:route.Edge=="top"?from.Y+from.H-1:warp.Y;
                Check(route.Project(rx,ry)==null && route.Project(x,y)!=null);
                var card=DragArea.Card(to,1);
                Check(card.Contains(card.X,card.Y) && !card.Contains(card.X+card.W,card.Y) &&
                      !card.Contains(card.X,card.Y+card.H) && card.Y+card.H<=to.Y+to.H);
            }
        }
        var gap=new Desk([a,a with {Key="A2",Y=800}],[b],new(-200,400),"");
        var routes=DragSeam.Routes(gap,false);
        Check(routes.Length==2 && routes.All(q=>!q.Gate.Contains(b.X,300)));
        var tiny=new Desk([a],[b],new(-200,1014),"");
        Check(DragSeam.Routes(tiny,true).Length==0);
        Console.WriteLine("PASS drag seams in both directions, four edges, offsets, fit, gaps, corners and return");
    }
}
