import Foundation

struct DragArea: Codable, Equatable {
    let X,Y,W,H:Int
    var rect:CGRect { CGRect(x:X,y:Y,width:W,height:H) }
    static func card(_ screen:MonitorRect)->DragArea {
        let w=min(screen.W-24,390),h=min(screen.H-24,104)
        return DragArea(X:screen.X+(screen.W-w)/2,Y:screen.Y+screen.H-h-min((screen.H-h)/2,74),W:w,H:h)
    }
}
struct DragPoint: Codable, Equatable {
    let Screen:String
    let X,Y:Int
    var Path:String?
    var Paths:[String]?
    var point:CGPoint { CGPoint(x:X,y:Y) }
}
struct DragSeam: Decodable, Equatable {
    let From,To:MonitorRect
    let Edge:String
    let Gate:DragArea
    let First,Last:Int

    // Same rounding and half-open bounds as Core/DragSeam.cs. Both the
    // projected seam and its native target interval come from the core.
    private func map(_ n:Int,_ low:Int,_ high:Int,_ first:Int,_ last:Int)->Int {
        guard high>low else {return first}
        return first+Int((Double(n-low)*Double(last-first)/Double(high-low)).rounded(.toNearestOrEven))
    }
    func atEdge(_ p:CGPoint)->Bool {
        guard Gate.rect.contains(p) else {return false}
        switch Edge {
        case "right":return p.x>=From.rect.maxX-2
        case "left":return p.x<From.rect.minX+2
        case "bottom":return p.y>=From.rect.maxY-2
        case "top":return p.y<From.rect.minY+2
        default:return false
        }
    }
    func anchor(_ location:CGPoint)->CGPoint? {
        guard Gate.rect.contains(location) else {return nil}
        if Edge=="left" || Edge=="right" {
            let v=map(Int(floor(location.y)),Gate.Y,Gate.Y+Gate.H-1,First,Last)
            return CGPoint(x:Edge=="right" ? From.X+16 : From.X+From.W-17,
                           y:map(v,To.Y,To.Y+To.H-1,From.Y,From.Y+From.H-1))
        }
        let u=map(Int(floor(location.x)),Gate.X,Gate.X+Gate.W-1,First,Last)
        return CGPoint(x:map(u,To.X,To.X+To.W-1,From.X,From.X+From.W-1),
                       y:Edge=="bottom" ? From.Y+16 : From.Y+From.H-17)
    }
    func project(_ location:CGPoint)->DragPoint? {
        guard From.rect.contains(location) else {return nil}
        let x=Int(floor(location.x)),y=Int(floor(location.y))
        let depth:Int
        switch Edge {
        case "right":depth=x-From.X
        case "left":depth=From.X+From.W-1-x
        case "bottom":depth=y-From.Y
        case "top":depth=From.Y+From.H-1-y
        default:return nil
        }
        guard depth>=5 else {return nil}
        return DragPoint(Screen:To.Key,X:map(x,From.X,From.X+From.W-1,To.X,To.X+To.W-1),
                         Y:map(y,From.Y,From.Y+From.H-1,To.Y,To.Y+To.H-1))
    }
    func home(_ original:CGPoint)->CGPoint {
        switch Edge {
        case "right":return CGPoint(x:From.X+From.W-26,y:Int(floor(original.y)))
        case "left":return CGPoint(x:From.X+25,y:Int(floor(original.y)))
        case "bottom":return CGPoint(x:Int(floor(original.x)),y:From.Y+From.H-26)
        default:return CGPoint(x:Int(floor(original.x)),y:From.Y+25)
        }
    }
}

struct DragView:Decodable, Equatable {
    let File:FileReference
    let Point:DragPoint
    let Step:Int
    let Released,Ready,Confirmed:Bool
    var Detail:String?
    var Returning:Bool?
}
struct DragBatch:Decodable, Equatable {
    let Supported,Send,Receive,Ready,Receiving,Scanning:Bool
    let Status:String
}
struct FileDragState:Decodable, Equatable {
    let Supported,Send:Bool
    let Folder:String
    let CanStart,RemoteSend,RemoteReceive:Bool
    var Outgoing,Incoming:DragView?
    var Routes:[DragSeam]?
    let Status:String
    var Direct:Bool?
    var Batch:DragBatch?
    var AtPointer,RemotePointer,ReturnEnabled:Bool?
}
struct DragTarget:Codable,Equatable {
    static func card(_ view:DragView,_ screen:MonitorRect,_ folder:String)->DragTarget {
        let hit=view.Point.Screen==screen.Key && DragArea.card(screen).rect.contains(view.Point.point)
        return DragTarget(Step:view.Step,Released:view.Released,Path:hit ? folder:"")
    }
    let Step:Int
    let Released:Bool
    let Path:String
    var Direct=false
}
typealias DragCommand=(String,String,String,Data?)->Void

struct DragChoice:Equatable {
    let paths:[String]
    let batch:Bool
}

// AppKit may read the drag pasteboard several events after reaching
// the edge. The tangential movement is already in the live cursor position.
// Keep only outward travel after the first contact, for this press and seam.
struct DragLead {
    private var seam:DragSeam?
    private var distance:CGFloat=0
    mutating func sample(_ p:CGPoint,_ delta:CGPoint,routes:[DragSeam]) {
        guard let route=routes.first(where:{$0.atEdge(p)}) else {self=DragLead();return}
        guard seam==route else {seam=route;distance=0;return}
        let horizontal=route.Edge=="right" || route.Edge=="left"
        let sign:CGFloat=route.Edge=="left" || route.Edge=="top" ? -1:1
        distance=min(CGFloat(horizontal ? route.To.W:route.To.H),
                     max(0,distance+sign*(horizontal ? delta.x:delta.y)))
    }
    func offset(for route:DragSeam)->CGPoint {
        guard seam==route else {return .zero}
        switch route.Edge {
        case "left":return CGPoint(x:-distance,y:0)
        case "right":return CGPoint(x:distance,y:0)
        case "top":return CGPoint(x:0,y:-distance)
        default:return CGPoint(x:0,y:distance)
        }
    }
}

// The native Finder drag stays at the seam for its entire lifetime.
// Only the virtual point moves. Clamp at the far edge, never wrap locally.
struct PinnedDrag {
    let pin:CGPoint
    let seam:DragSeam
    var position:CGPoint
    mutating func advance(_ delta:CGPoint) {
        let r=seam.From.rect
        position.x=min(r.maxX-1,max(r.minX,position.x+delta.x*r.width/CGFloat(seam.To.W)))
        position.y=min(r.maxY-1,max(r.minY,position.y+delta.y*r.height/CGFloat(seam.To.H)))
    }
}

// The original native application retains its own mouse-down through release.
// A late acknowledgment for an earlier step must never arm the new point.
final class FileDragGesture {
    let token=UUID().uuidString.replacingOccurrences(of:"-",with:"").lowercased()
    let session:String
    private let choice:DragChoice
    var finishAtPointer=false
    let seam:DragSeam
    let anchor,home:CGPoint
    private let send:DragCommand
    private(set) var point:DragPoint
    private(set) var step=1
    private(set) var ready=false
    private(set) var ended=false
    private(set) var began=false
    init?(seam:DragSeam,location:CGPoint,session:String,choice:DragChoice,send:@escaping DragCommand) {
        guard !session.isEmpty,!choice.paths.isEmpty,let origin=seam.anchor(location),let first=seam.project(origin) else {return nil}
        self.session=session
        self.choice=choice
        self.seam=seam
        self.send=send
        anchor=origin
        home=seam.home(location)
        point=first
    }
    func begin() {
        guard !began,!ended else {return}
        began=true
        var local=point
        if choice.batch {local.Paths=choice.paths}
        else {local.Path=choice.paths[0]}
        send("dragStart",token,session,try? JSONEncoder().encode(local))
    }
    func update(_ view:DragView?) {
        ready = began && !ended && view?.File.Token==token && view?.Ready==true && view?.Released==false &&
            view?.Step==step && view?.Point==point
    }
    func move(_ location:CGPoint)->Bool {
        guard began,!ended,let next=seam.project(location) else {return false}
        if next != point {
            point=next
            step+=1
            ready=false
            send("dragMove",token,session,try? JSONEncoder().encode(point))
        }
        return true
    }
    func pulse() { if began && !ended {send("dragPulse",token,session,nil)} }
    func cancel() {
        guard !ended else {return}
        ended=true
        ready=false
        if began {send("dragCancel",token,session,nil)}
    }
    func drop(_ location:CGPoint,choice:DragChoice?)->Bool {
        guard began,!ended,choice==self.choice,let final=seam.project(location),
              finishAtPointer || (ready && final==point) else {cancel();return false}
        point=final
        ended=true
        send("dragRelease",token,session,try? JSONEncoder().encode(point))
        return true
    }
}
