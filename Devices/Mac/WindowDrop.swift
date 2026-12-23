import Foundation

struct DropHint {
    let waiting:Bool
    let path:String?
}

// Window identity is local. Changing views, advancing a single step, losing
// the session or switching targets invalidates every outstanding query.
final class WindowDrop<Identity:Equatable> {
    struct Place:Equatable {
        let identity:Identity
        let path:String
    }
    final class Ticket:@unchecked Sendable {
        let session,token,root:String
        let step:Int
        let point:DragPoint
        let released:Bool
        private let lock=NSLock()
        private var stopped=false
        var canceled:Bool { lock.withLock {stopped} }
        func cancel(){lock.withLock{stopped=true}}
        init(_ session:String,_ view:DragView,_ root:String) {
            self.session=session
            self.root=root
            token=view.File.Token
            point=view.Point
            step=view.Step
            released=view.Released
        }
        func answer(_ path:String)->DragTarget {
            DragTarget(Step:step,Released:released,Path:path,Direct:true)
        }
    }
    private var ticket:Ticket?
    private var location:Place?
    private var due=0.0,deadline=0.0
    private var requested=false,waiting=false
    var hint:DropHint? { ticket==nil ? nil:DropHint(waiting:waiting,path:location?.path) }

    func clear() {
        ticket?.cancel()
        ticket=nil
        location=nil
        requested=false
        waiting=false
    }
    func update(_ session:String,_ view:DragView,_ root:String,_ enabled:Bool,_ card:DragTarget,_ now:Double)->DragTarget? {
        guard enabled,card.Path.isEmpty else {clear();return card}
        let same=ticket?.session==session && ticket?.token==view.File.Token && ticket?.step==view.Step &&
            ticket?.point==view.Point && ticket?.root==root
        if same && ticket?.released==view.Released {return nil}
        let hover=same && ticket?.released==false ? location:nil
        clear()
        let next=Ticket(session,view,root)
        ticket=next
        if view.Released && hover==nil {return next.answer("")}
        location=hover
        waiting=true
        due=now+(view.Released ? 0 : root.isEmpty ? 0.045:0.14)
        deadline=due+0.8
        return nil
    }
    func next(_ now:Double)->Ticket? {
        guard waiting,!requested,now>=due,now<deadline else {return nil}
        requested=true
        return ticket
    }
    func expire(_ now:Double,_ ready:Bool)->DragTarget? {
        guard let ticket,now>=deadline,waiting || (!ready && location != nil && !ticket.released) else {return nil}
        ticket.cancel()
        waiting=false
        location=nil
        return ticket.answer("")
    }
    func resolve(_ id:Ticket,_ result:Place?,_ now:Double)->DragTarget? {
        guard ticket===id,requested,waiting else {return nil}
        location=now<deadline && (!id.released || result==location) ? result:nil
        waiting=false
        deadline=now+1.8
        return id.answer(location?.path ?? "")
    }
}
