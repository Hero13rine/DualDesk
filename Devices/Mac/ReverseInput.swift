import AppKit
import Carbon

struct ReverseStroke: Decodable {
    let Kind:String
    let X,Y:Int
}
struct ReverseBatch: Decodable {
    let Token:String
    let Events:[ReverseStroke]
    var IdleOnly:Bool?
}

// Only a locally approved request can arm the receiver.
final class MacReceiver {
    private var approved="", token=""
    private var keys:[UInt16]=[], buttons:[Int]=[]
    private var point=CGPoint.zero
    private var bounds=CGRect.zero
    private var panels:[CGRect]?
    private var samePlatform=false
    private var entered=false
    var sharedPicture:PictureState?
    private var scoped:PictureState?
    private var positioned=false
    #if TRIAL
    var trialScreen: MonitorRect?
    var trialFocus: Bool?
    #endif
    private func present(_ screen: MonitorRect) -> Bool {
        #if TRIAL
        if let trialScreen { return screen==trialScreen }
        #endif
        return MonitorRect.current().contains(screen)
    }
    private func focused(_ screen: MonitorRect) -> Bool {
        #if TRIAL
        if let trialFocus { return trialFocus }
        #endif
        guard let pid=NSWorkspace.shared.frontmostApplication?.processIdentifier else {return false}
        let app=AXUIElementCreateApplication(pid)
        var win:CFTypeRef?, position:CFTypeRef?, size:CFTypeRef?
        guard AXUIElementCopyAttributeValue(app,kAXFocusedWindowAttribute as CFString,&win) == .success,
              let win,CFGetTypeID(win)==AXUIElementGetTypeID() else {return false}
        let element=win as! AXUIElement
        var origin=CGPoint.zero,extent=CGSize.zero
        guard AXUIElementCopyAttributeValue(element,kAXPositionAttribute as CFString,&position) == .success,
              AXUIElementCopyAttributeValue(element,kAXSizeAttribute as CFString,&size) == .success,
              let position,let size,CFGetTypeID(position)==AXValueGetTypeID(),CFGetTypeID(size)==AXValueGetTypeID(),
              AXValueGetValue(position as! AXValue,.cgPoint,&origin),AXValueGetValue(size as! AXValue,.cgSize,&extent)
        else {return false}
        let rect=CGRect(origin:origin,size:extent)
        return !rect.isEmpty && screen.rect.contains(CGPoint(x:rect.midX,y:rect.midY))
    }
    private var last=0.0
    private var timer:Timer?
    private let post:(CGEvent)->Void
    private let cursor:ReturnedCursor
    // Local helper diagnostics only. No event, device or key data is sent.
    enum Failure: UInt8 { case receiveTimeout=3, queuedInput=4, invalidSession=5 }
    var cancel:(String,Failure)->Void = { _,_ in }
    init(cursor:ReturnedCursor=ReturnedCursor(),post:@escaping (CGEvent)->Void = { $0.post(tap:.cghidEventTap) }) {
        self.cursor=cursor
        self.post=post
    }

    func approve(_ request:String) {
        stop()
        approved=request
    }
    func update(_ request:String, _ next:String, panels:[CGRect]?=nil, samePlatform:Bool=false) {
        if request.isEmpty || request != approved { stop(); return }
        if next.isEmpty { return }
        if token==next { return }
        guard token.isEmpty else { fail(); return }
        token=next
        self.samePlatform=samePlatform
        self.panels=panels
        bounds=panels?.reduce(CGRect.null){ $0.union($1) } ?? CGDisplayBounds(CGMainDisplayID())
        guard !bounds.isEmpty else { fail(); return }
        point=CGPoint(x:bounds.midX,y:bounds.midY)
        last=ProcessInfo.processInfo.systemUptime
        timer=Timer(timeInterval:0.2,repeats:true) { [weak self] _ in
            guard let self else { return }
            self.cursor.pulse()
            if let p=self.scoped,!self.keys.isEmpty,!self.focused(p.Screen) {self.fail();return}
            if ProcessInfo.processInfo.systemUptime-self.last>=1.2 { self.fail(.receiveTimeout) }
        }
        RunLoop.main.add(timer!,forMode:.common)
    }
    private func fail(_ reason:Failure = .invalidSession) {
        let request=approved
        stop()
        cancel(request,reason)
    }
    func stop() {
        timer?.invalidate()
        timer=nil
        approved=""; token=""
        cursor.restore()
        panels=nil
        scoped=nil
        entered=false
        releaseHeld()
    }
    private func releaseHeld() {
        for b in buttons.reversed() { button(b,false) }
        for k in keys.reversed() { key(k,false) }
        buttons=[]; keys=[]
    }
    func receive(_ batch:ReverseBatch, arrived:Double) {
        guard !token.isEmpty, token==batch.Token else { return }
        let now=ProcessInfo.processInfo.systemUptime
        guard now-last<1.2, now-arrived<1.2 else { fail(.receiveTimeout); return }
        guard panels != nil || bounds==CGDisplayBounds(CGMainDisplayID()) else { fail(); return }
        if batch.IdleOnly==true {
            // A helper progress notice is only valid for a neutral receiver.
            guard panels != nil, batch.Events.isEmpty, !entered, scoped==nil,
                  keys.isEmpty,buttons.isEmpty else {fail();return}
        }
        if now-arrived >= 0.5 {
            // An idle heartbeat can wait behind AppKit (e.g. NSOpenPanel).
            // Drop it without extending liveness. Never replay stale operations
            // or leave an active crossing, key or button owned by a late batch.
            if batch.Events.isEmpty && !entered && keys.isEmpty && buttons.isEmpty { return }
            fail(.queuedInput)
            return
        }
        last=max(last,arrived)
        if (entered || !batch.Events.isEmpty) && IsSecureEventInputEnabled() { fail(); return }
        if !batch.Events.isEmpty && !AXIsProcessTrusted() { fail(); return }
        for s in batch.Events {
            guard token==batch.Token else { return }
            handle(s)
        }
    }
    private func handle(_ s:ReverseStroke) {
        if let panels {
            if s.Kind.hasPrefix("pip:") {
                guard !entered,let p=sharedPicture,p.Sending==true,p.Live,s.Kind=="pip:"+p.Token,
                      panels.contains(p.Screen.rect),present(p.Screen) else {fail();return}
                cursor.restore()
                releaseHeld()
                entered=true
                scoped=p
                positioned=false
                return
            }
            if s.Kind=="enter" {
                // An older peer can deliver its first move in a later batch.
                releaseHeld()
                entered=true
                return
            }
            guard entered else { fail(); return }
            if s.Kind=="leave" {
                releaseHeld()
                entered=false
                if scoped != nil {scoped=nil;return}
                if let display=panels.first(where:{$0.contains(point)}) {
                    cursor.park(at:point,on:display)
                }
                return
            }
        }
        if let p=scoped {
            guard sharedPicture?.Token==p.Token, present(p.Screen),
                  s.Kind=="move" || positioned, !(s.Kind=="key" || s.Kind=="unicode") || focused(p.Screen) else {fail();return}
            if s.Kind=="move" {positioned=true}
        }
        apply(s)
    }

    private var flags:CGEventFlags {
        var f:CGEventFlags=[]
        if keys.contains(59) { f.insert(.maskControl) }
        if keys.contains(55) { f.insert(.maskCommand) }
        if keys.contains(56) { f.insert(.maskShift) }
        if keys.contains(58) { f.insert(.maskAlternate) }
        return f
    }
    private func emit(_ e:CGEvent?) {
        guard let e else { return }
        e.setIntegerValueField(.eventSourceUserData,value:ReturnedCursor.marker)
        e.flags=flags
        post(e)
    }
    private func key(_ k:UInt16,_ down:Bool) {
        let repeatKey=keys.contains(k)
        if !down && !repeatKey { return }
        if down && !repeatKey { keys.append(k) }
        if !down { keys.removeAll { $0==k } }
        let event=CGEvent(keyboardEventSource:nil,virtualKey:k,keyDown:down)
        if [55,56,58,59].contains(k) { event?.type = .flagsChanged }
        else if down && repeatKey { event?.setIntegerValueField(.keyboardEventAutorepeat,value:1) }
        emit(event)
    }
    private func mouse(_ b:Int,_ type:CGEventType) {
        let button=CGMouseButton(rawValue:UInt32(max(0,b-1))) ?? .center
        let event=CGEvent(mouseEventSource:nil,mouseType:type,mouseCursorPosition:point,mouseButton:button)
        if b>3 { event?.setIntegerValueField(.mouseEventButtonNumber,value:Int64(b-1)) }
        if type != .mouseMoved { event?.setIntegerValueField(.mouseEventClickState,value:1) }
        emit(event)
    }
    private func button(_ b:Int,_ down:Bool) {
        guard buttons.contains(b) != down else { return }
        if down { buttons.append(b) } else { buttons.removeAll { $0==b } }
        switch b {
        case 1: mouse(b,down ? .leftMouseDown:.leftMouseUp)
        case 2: mouse(b,down ? .rightMouseDown:.rightMouseUp)
        default: mouse(b,down ? .otherMouseDown:.otherMouseUp)
        }
    }
    private static let codes:[Int:UInt16] = {
        var result:[Int:UInt16]=[16:56,17:55,18:58]
        for (code,vk) in ControlSurface.extraKeys { result[vk]=code }
        for (code,vk) in ControlSurface.keys { result[vk]=code }
        return result
    }()
    private func apply(_ s:ReverseStroke) {
        switch s.Kind {
        case "move":
            let bounds=scoped?.Screen.rect ?? self.bounds
            point=CGPoint(x:bounds.minX+CGFloat(s.X)*(bounds.width-1)/65535,
                          y:bounds.minY+CGFloat(s.Y)*(bounds.height-1)/65535)
            if let panels {
                point.x=point.x.rounded()
                point.y=point.y.rounded()
                guard panels.contains(where:{$0.contains(point)}), cursor.land(at:point) else { fail(); return }
            }
            let b=buttons.last ?? 0
            mouse(b,b==1 ? .leftMouseDragged : b==2 ? .rightMouseDragged : b>=3 ? .otherMouseDragged : .mouseMoved)
        case "key":
            // Windows Ctrl maps to Command. Between Macs keep both modifiers distinct.
            if samePlatform && s.X==17 { key(59,s.Y==1) }
            else if samePlatform && s.X==91 { key(55,s.Y==1) }
            else if let k=Self.codes[s.X] { key(k,s.Y==1) }
        case "unicode" where samePlatform && scoped != nil:
            guard let scalar=Unicode.Scalar(s.X) else {fail();return}
            let units=Array(String(scalar).utf16)
            for down in [true,false] {
                guard let event=CGEvent(keyboardEventSource:nil,virtualKey:0,keyDown:down) else {fail();return}
                event.keyboardSetUnicodeString(stringLength:units.count,unicodeString:units)
                emit(event)
            }
        case "horizontal" where samePlatform:
            emit(CGEvent(scrollWheelEvent2Source:nil,units:.pixel,wheelCount:2,wheel1:0,wheel2:Int32(-s.X),wheel3:0))
        case "button": button(s.X,s.Y==1)
        case "wheel":
            emit(CGEvent(scrollWheelEvent2Source:nil,units:.pixel,wheelCount:1,wheel1:Int32(s.X),wheel2:0,wheel3:0))
        default: break
        }
    }
    #if TRIAL
    func simulate(_ s:ReverseStroke) { handle(s) }
    #endif
}
