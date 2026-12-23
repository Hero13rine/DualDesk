import AppKit
import CryptoKit

struct MonitorRect: Codable, Equatable {
    let Key:String
    let X,Y,W,H:Int
    var rect:CGRect { CGRect(x:X,y:Y,width:W,height:H) }

    static func current() -> [MonitorRect] {
        NSScreen.screens.compactMap { screen in
            guard let id = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? UInt32 else { return nil }
            return current(id)
        }.sorted { $0.Key < $1.Key }
    }
    static func current(_ id:CGDirectDisplayID) -> MonitorRect? {
        guard let reference = CGDisplayCreateUUIDFromDisplayID(id)?.takeRetainedValue() else { return nil }
        let uuid = CFUUIDCreateString(nil,reference) as String
        let key = SHA256.hash(data:Data(uuid.utf8)).prefix(12).map { String(format:"%02x",$0) }.joined()
        let r = CGDisplayBounds(id)
        return MonitorRect(Key:key,X:Int(r.minX),Y:Int(r.minY),W:Int(r.width),H:Int(r.height))
    }
}
struct Offset: Codable, Equatable { let X,Y:Int }

struct DesktopMap: Codable, Equatable {
    let Source,Target:[MonitorRect]
    let Shift:Offset
    let Key:String
    var FitSide:String?
    var Projected:[MonitorRect]?
    var fitted:Bool { Projected != nil }
    var nativeBounds:CGRect { Target.reduce(.null) { $0.union($1.rect) } }
    var local:[CGRect] { Source.map(\.rect) }
    var remote:[CGRect] { Projected?.map(\.rect) ?? Target.map { $0.rect.offsetBy(dx:CGFloat(Shift.X),dy:CGFloat(Shift.Y)) } }
    var bounds:CGRect { remote.reduce(.null) { $0.union($1) } }
    struct Seam {
        let from,to:CGRect
        let edge:ScreenEdge
        let start,end:CGFloat
        var line:(CGPoint,CGPoint) {
            let n = edge.sign * edge.boundary(from)
            return edge.horizontal ? (.init(x:n,y:start),.init(x:n,y:end)) : (.init(x:start,y:n),.init(x:end,y:n))
        }
    }
    var seams:[Seam] {
        var result=[Seam]()
        for a in local {
            for b in remote {
                for e in ScreenEdge.allCases where e.boundary(a) == -e.opposite.boundary(b) {
                    let low = max(e.start(a),e.start(b)), high = min(e.end(a),e.end(b))
                    if high-low > 8 { result.append(Seam(from:a,to:b,edge:e,start:low,end:high)) }
                }
            }
        }
        return result
    }
    func entrance(_ p:CGPoint,_ d:CGPoint,using routes:[Seam]?=nil,previous:CGPoint?=nil,livePosition:()->CGPoint?) -> Crossing? {
        for s in routes ?? seams {
            let e = s.edge, along = e.horizontal ? p.y : p.x
            guard e.sign * (e.horizontal ? d.x : d.y) > 0,
                  abs(e.sign * (e.horizontal ? p.x : p.y)-e.boundary(s.from)) <= 1.5,
                  along >= s.start+4, along < s.end-4 else { continue }
            // The event is clipped at the display edge. Carry only the part
            // of this movement that was not spent reaching the seam.
            let step = e.sign * (e.horizontal ? d.x : d.y)
            let axis = e.horizontal ? p.x : p.y
            let previousAxis = previous.map { e.horizontal ? $0.x : $0.y }
            var remaining = step - max(0, e.sign * (axis - (previousAxis ?? axis)))
            if e == .left, let live = livePosition(), live.x > s.from.minX {
                // Never enter on a predicted touch alone. A clipped event with
                // enough travel to pass the live pointer's gap is unambiguous.
                let gap = live.x - s.from.minX
                guard p.x <= s.from.minX, step > gap, s.from.contains(live) else { continue }
                remaining = min(remaining, step-gap)
            }
            let scale = fitted ? (e.horizontal ? bounds.width/nativeBounds.width : bounds.height/nativeBounds.height) : 1
            let depth = min(32, max(2,remaining*scale), (e.horizontal ? s.to.width : s.to.height)-1)
            let n = e.sign * e.boundary(s.from) + depth*e.sign
            let point = e.horizontal ? CGPoint(x:n,y:along) : CGPoint(x:along,y:n)
            return Crossing(edge:e,display:s.from,size:bounds.size,depth:depth,
                fraction:(along-e.start(s.from))/(e.end(s.from)-e.start(s.from)),
                map:self,point:point,panel:s.to)
        }
        return nil
    }
}
extension ScreenEdge {
    var opposite:ScreenEdge {
        switch self { case .left:.right; case .right:.left; case .top:.bottom; case .bottom:.top }
    }
    func start(_ r:CGRect)->CGFloat { horizontal ? r.minY : r.minX }
    func end(_ r:CGRect)->CGFloat { horizontal ? r.maxY : r.maxX }
}
extension Crossing {
    // Walk the path one native pixel at a time near borders. Never jump across
    // gaps in an L-shaped desktop, even on a fast diagonal movement.
    mutating func advance(_ delta:CGPoint, held:Bool, map:DesktopMap)->Bool {
        var delta=delta
        if map.fitted {
            delta.x *= map.bounds.width / map.nativeBounds.width
            delta.y *= map.bounds.height / map.nativeBounds.height
        }
        let destination=CGPoint(x:point.x+delta.x,y:point.y+delta.y)
        if panel.contains(destination) { point=destination; return false }
        let screens = map.remote
        let steps = min(8192,max(1,Int(ceil(max(abs(delta.x),abs(delta.y))))))
        let dx = max(-1,min(1,delta.x/CGFloat(steps))), dy = max(-1,min(1,delta.y/CGFloat(steps)))
        for i in 0..<steps {
            let next = CGPoint(x:point.x+dx,y:point.y+dy)
            if panel.contains(next) { point=next; continue }
            for horizontal in [true,false] {
                var test=point
                if horizontal { test.x += dx } else { test.y += dy }
                if let hit=screens.first(where:{$0.contains(test)}) {
                    point=test
                    panel=hit
                } else if !held, let hit=map.local.first(where:{$0.contains(test)}) {
                    let side:ScreenEdge = horizontal ? (dx<0 ? .right:.left) : (dy<0 ? .bottom:.top)
                    let along=horizontal ? point.y : point.x
                    guard along>=max(side.start(hit),side.start(panel))+4,
                          along<min(side.end(hit),side.end(panel))-4 else { continue }
                    edge=side
                    display=hit
                    fraction=(along-side.start(hit))/(side.end(hit)-side.start(hit))
                    // Resume the remaining physical movement in local units.
                    // Limit unusually large deltas and never cross a second seam.
                    let scale = map.fitted ? (horizontal ? map.nativeBounds.width/map.bounds.width : map.nativeBounds.height/map.bounds.height) : 1
                    let rest = CGFloat(steps-i-1) * abs(horizontal ? dx : dy) * scale
                    let inset = min(32, max(2,rest), (horizontal ? hit.width : hit.height)-1)
                    let normal = side.sign * (side.boundary(hit)-inset)
                    returnPoint = horizontal ? CGPoint(x:normal,y:along) : CGPoint(x:along,y:normal)
                    return true
                }
            }
        }
        return false
    }
}
