import Foundation

// Keep the local drag surface through the OS release callback. A canceled
// gesture retains only local protection, never authority to send a drop.
struct DragContact {
    let now:Double
    let down,safe,desktop:Bool
    init(_ now:Double,_ down:Bool,_ safe:Bool=true,desktop:Bool=true) {
        self.now=now
        self.down=down
        self.safe=safe
        self.desktop=desktop
    }
}

final class DragCapture {
    let gesture:FileDragGesture
    private(set) var tracking=true
    private(set) var shielding=false
    private(set) var returnHome=false
    private var pending:CGPoint?
    var ready:Bool {tracking && pending==nil && gesture.ready}
    private var received=false
    private let start:Double
    private var nextPulse,lastMove:Double
    private var released:Double?
    private var until=0.0

    init(_ gesture:FileDragGesture,_ start:Double) {
        self.gesture=gesture
        self.start=start
        nextPulse=start+0.18
        lastMove=start
    }
    func cancel(_ sample:DragContact) {
        guard tracking else {return}
        tracking=false
        gesture.cancel()
        shielding=sample.down && sample.desktop
        until=sample.now+5
    }
    private func current(_ sample:DragContact)->Bool {
        guard tracking else {return false}
        guard sample.safe,sample.desktop,sample.now-start<60,
              received || sample.now-start<1,
              released.map({!sample.down && sample.now-$0<0.25}) ?? true else {
            cancel(sample)
            return false
        }
        return true
    }
    func observe(_ view:DragView?,permitted:Bool,_ sample:DragContact) {
        guard current(sample) else {return}
        guard permitted,!received || view?.File.Token==gesture.token else {cancel(sample);return}
        guard view?.File.Token==gesture.token else {return}
        received=true
        gesture.update(view)
    }
    func tick(_ sample:DragContact,location:CGPoint?=nil) {
        if shielding {
            if !sample.down || !sample.desktop || sample.now>=until {shielding=false}
            return
        }
        guard current(sample) else {return}
        // A common-mode timer may run between mouse-up and performDragOperation.
        if !sample.down {if released==nil {released=sample.now};return}
        // AppKit can space draggingUpdated calls far apart. Sample
        // only a held native gesture. A timer can never initiate a drop.
        if let point=location ?? pending,!move(point,sample) {return}
        if sample.now>=nextPulse {gesture.pulse();nextPulse=sample.now+0.18}
    }
    func move(_ point:CGPoint,_ sample:DragContact)->Bool {
        guard current(sample) else {return false}
        guard gesture.began else {return true}
        // Keep the final point of a burst even if the OS never repeats it.
        // A move back across the seam always cancels immediately.
        if sample.now-lastMove<0.011,let next=gesture.seam.project(point) {
            pending=next==gesture.point ? nil:point
            return true
        }
        pending=nil
        lastMove=sample.now
        if gesture.move(point) {return true}
        returnHome=sample.down
        cancel(sample)
        return false
    }
    func prepare(_ point:CGPoint,_ sample:DragContact)->Bool {
        guard current(sample),let final=gesture.seam.project(point),
              gesture.finishAtPointer || (ready && final==gesture.point) else {
            cancel(sample)
            return false
        }
        return true
    }
    func drop(_ point:CGPoint,choice:DragChoice?,_ sample:DragContact)->Bool {
        guard prepare(point,sample) else {return false}
        let result=gesture.drop(point,choice:choice)
        tracking=false
        returnHome = !sample.down
        return result
    }
}
