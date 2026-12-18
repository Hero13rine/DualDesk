import AppKit
import Carbon

// Quartz global coordinates, with y increasing downwards. Keep the entry display
// so a return lands on the same screen even when the desktop has negative origins.
enum ScreenEdge: String, CaseIterable {
    case left, right, top, bottom
    var title: String {
        switch self { case .left: "左"; case .right: "右"; case .top: "上"; case .bottom: "下" }
    }
    var horizontal: Bool { self == .left || self == .right }
    var sign: CGFloat { self == .right || self == .bottom ? 1 : -1 }
    func boundary(_ r: CGRect) -> CGFloat {
        switch self { case .left: -r.minX; case .right: r.maxX; case .top: -r.minY; case .bottom: r.maxY }
    }
    func entrance(_ p: CGPoint, _ d: CGPoint, displays: [CGRect], remote: CGSize) -> Crossing? {
        let offset = horizontal ? p.y : p.x
        guard sign * (horizontal ? d.x : d.y) > 0,
              let outer = displays.map(boundary).max(),
              sign * (horizontal ? p.x : p.y) >= outer - 1.5 else { return nil }
        for r in displays where boundary(r) == outer {
            let along = offset - (horizontal ? r.minY : r.minX)
            let length = horizontal ? r.height : r.width
            guard along >= 4 && along < length - 4 else { continue }
            return Crossing(edge:self, display:r, size:remote, depth:2, fraction:along/length)
        }
        return nil
    }
}

struct Crossing {
    let edge: ScreenEdge
    let display: CGRect
    let size: CGSize
    var depth: CGFloat
    var fraction: CGFloat
    let inset: CGFloat = 12
    var position: String {
        let progress = depth / ((edge.horizontal ? size.width : size.height)-1)
        let axis = edge.sign > 0 ? progress : 1-progress
        let (x,y) = edge.horizontal ? (axis,fraction) : (fraction,axis)
        return "move,\(Int((x*65535).rounded())),\(Int((y*65535).rounded()))"
    }
    var landing: CGPoint {
        let x = display.minX + 2 + fraction * (display.width-4)
        let y = display.minY + 2 + fraction * (display.height-4)
        switch edge {
        case .left: return CGPoint(x:display.minX+inset,y:y)
        case .right: return CGPoint(x:display.maxX-inset,y:y)
        case .top: return CGPoint(x:x,y:display.minY+inset)
        case .bottom: return CGPoint(x:x,y:display.maxY-inset)
        }
    }
    mutating func move(_ delta: CGPoint, dragging: Bool) -> Bool {
        let h = edge.horizontal
        let next = depth + edge.sign * (h ? delta.x : delta.y)
        depth = min((h ? size.width : size.height)-1,max(0,next))
        fraction = min(1,max(0,fraction + (h ? delta.y : delta.x)/((h ? size.height : size.width)-1)))
        return next < 0 && !dragging
    }
}

// A warp updates WindowServer, but moves already queued at the session tap
// still refer to the old origin. The first fresh delta can include the warp.
struct ReturnOrigin {
    let point: CGPoint
    let time: CGEventTimestamp

    func accept(_ event: CGEvent) -> Bool {
        guard event.timestamp > time else { return false }
        if event.timestamp - time < 50_000_000 {
            event.setIntegerValueField(.mouseEventDeltaX,value:Int64((event.location.x-point.x).rounded()))
            event.setIntegerValueField(.mouseEventDeltaY,value:Int64((event.location.y-point.y).rounded()))
        }
        return true
    }
}

final class EdgeControl {
    private var origin: ReturnOrigin?
    var send: ((String,String,String)->Void)?
    var report: ((String)->Void)?
    private var session = ""
    private var side: ScreenEdge = .right
    private var size = CGSize.zero
    private var displays: [CGRect] = []
    private var crossing: Crossing?
    private var motion, controls: CFMachPort?
    private var timer: Timer?
    private var modifiers = Set<Int>()
    private var buttons = Set<Int>()
    private let cursor = LocalCursor()
    private var lastToken = ""
    deinit { stop() }
    private var lastPulse = 0.0
    static var deskflow: Bool {
        NSWorkspace.shared.runningApplications.contains { $0.bundleURL?.lastPathComponent == "Deskflow.app" }
    }
    static func permissionProblem(prompt: Bool) -> String? {
        if deskflow { return "请先退出 Mac 上的 Deskflow，避免两个程序同时接管边缘。" }
        let options = ["AXTrustedCheckOptionPrompt":prompt] as CFDictionary
        if !AXIsProcessTrustedWithOptions(options) {
            return "请在系统设置 → 隐私与安全性 → 辅助功能中允许 DualDesk，再重新开始。"
        }
        return nil
    }
    private func tap(_ types: [CGEventType]) -> CFMachPort? {
        let mask = types.reduce(CGEventMask(0)) { $0 | (1 << $1.rawValue) }
        guard let port = CGEvent.tapCreate(tap:.cgSessionEventTap,place:.headInsertEventTap,
            options:.defaultTap,eventsOfInterest:mask,callback:{ _,type,event,ref in
                guard let ref else { return Unmanaged.passUnretained(event) }
                let owner = Unmanaged<EdgeControl>.fromOpaque(ref).takeUnretainedValue()
                return owner.handle(type,event) ? nil : Unmanaged.passUnretained(event)
            },userInfo:Unmanaged.passUnretained(self).toOpaque()) else { return nil }
        let source = CFMachPortCreateRunLoopSource(nil,port,0)
        CFRunLoopAddSource(CFRunLoopGetMain(),source,.commonModes)
        return port
    }
    func update(_ s: StateData) {
        guard !s.InputSession.isEmpty else { stop(); lastToken = ""; return }
        if lastToken == s.InputSession { return }
        lastToken = s.InputSession
        stop()
        guard let side = ScreenEdge(rawValue:s.Edge) else { return }
        session = s.InputSession
        self.side = side
        if let problem = Self.permissionProblem(prompt:false) { cancel(problem); return }
        size = CGSize(width:s.DesktopWidth,height:s.DesktopHeight)
        displays = NSScreen.screens.compactMap {
            guard let id = $0.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? UInt32 else { return nil }
            return CGDisplayBounds(id)
        }
        motion = tap([.mouseMoved])
        controls = tap([.leftMouseDown,.leftMouseUp,.rightMouseDown,.rightMouseUp,.leftMouseDragged,
                        .rightMouseDragged,.otherMouseDown,.otherMouseUp,.otherMouseDragged,
                        .scrollWheel,.keyDown,.keyUp,.flagsChanged])
        guard motion != nil, let controls, !displays.isEmpty, size.width >= 64, size.height >= 64 else {
            cancel("无法启用跨屏，请检查辅助功能权限和屏幕布局。"); return
        }
        CGEvent.tapEnable(tap:controls,enable:false)
        lastPulse = ProcessInfo.processInfo.systemUptime
        let heartbeat = Timer(timeInterval:0.2,repeats:true) { [weak self] _ in self?.pulse() }
        timer = heartbeat
        RunLoop.main.add(heartbeat,forMode:.common)
    }
    private func pulse() {
        let now = ProcessInfo.processInfo.systemUptime
        guard now-lastPulse < 1, let motion, CGEvent.tapIsEnabled(tap:motion),
              let controls, crossing == nil || CGEvent.tapIsEnabled(tap:controls),
              !IsSecureEventInputEnabled(), !Self.deskflow else { cancel("跨屏被中断或检测到 Deskflow，已交还本机。"); return }
        if crossing == nil { cursor.restore() }
        lastPulse = now
        emit("pulse")
    }
    private func emit(_ value:String) { send?("input",value,session) }
    private func restore(returnEvent: CGEvent? = nil) {
        if let controls { CGEvent.tapEnable(tap:controls,enable:false) }
        if let crossing {
            // Changing only the event does not update the hardware cursor origin.
            // Synchronize both before showing the pointer, including on cancellation.
            let landing = crossing.landing
            if motion != nil, CGWarpMouseCursorPosition(landing) == .success {
                origin = ReturnOrigin(point:landing,time:DispatchTime.now().uptimeNanoseconds)
            }
            if let returnEvent {
                returnEvent.location = landing
                returnEvent.setIntegerValueField(.mouseEventDeltaX,value:0)
                returnEvent.setIntegerValueField(.mouseEventDeltaY,value:0)
            }
        }
        cursor.restore()
        crossing = nil
        modifiers.removeAll()
        buttons.removeAll()
    }
    func stop() {
        timer?.invalidate()
        timer = nil
        restore()
        for port in [motion,controls].compactMap({$0}) { CFMachPortInvalidate(port) }
        origin = nil
        motion = nil
        controls = nil
        session = ""
    }
    private func cancel(_ message:String) {
        let token = session
        stop()
        report?(message)
        if !token.isEmpty { send?("endInput","",token) }
    }
    #if TRIAL
    // No system taps or pointer changes in an isolated replay.
    func replay(_ type:CGEventType, _ e:CGEvent, display:CGRect, remote:CGSize) -> Bool {
        if session.isEmpty { session = "synthetic"; displays = [display]; size = remote }
        return handle(type,e)
    }
    #endif
    private func handle(_ type:CGEventType,_ e:CGEvent) -> Bool {
        guard !session.isEmpty else { return false }
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            // macOS also reports our own tapEnable(false) after setup and return.
            // Ignore only the idle state with a live motion tap. A timeout or
            // loss of control during a crossing must always restore local input.
            if type == .tapDisabledByUserInput, crossing == nil,
               let motion, CGEvent.tapIsEnabled(tap:motion),
               let controls, !CGEvent.tapIsEnabled(tap:controls) { return false }
            cancel("系统暂停了输入监听，已停止跨屏。"); return false
        }
        if type == .mouseMoved, let origin {
            guard origin.accept(e) else { return true }
            self.origin = nil
        }
        let delta = CGPoint(x:Int(e.getIntegerValueField(.mouseEventDeltaX)),y:Int(e.getIntegerValueField(.mouseEventDeltaY)))
        guard var route = crossing else {
            guard type == .mouseMoved,
                  e.flags.intersection([.maskShift,.maskControl,.maskAlternate,.maskCommand]).isEmpty,
                  let entry = side.entrance(e.location,delta,displays:displays,remote:size) else { return false }
            if let controls {
                guard NSEvent.pressedMouseButtons == 0, !IsSecureEventInputEnabled() else { return false }
                CGEvent.tapEnable(tap:controls,enable:true)
                guard CGEvent.tapIsEnabled(tap:controls) else { cancel("无法接管，已停止跨屏。"); return false }
                cursor.hide()
            }
            crossing = entry
            emit("enter,0,0")
            emit(entry.position)
            return true
        }
        switch type {
        case .mouseMoved,.leftMouseDragged,.rightMouseDragged:
            let back = route.move(delta,dragging:!buttons.isEmpty)
            crossing = route
            if back {
                emit("leave,0,0")
                restore(returnEvent:e)
                return false // Deliver the redirected move to the local application.
            }
            emit(route.position)
        case .leftMouseDown,.rightMouseDown,.leftMouseUp,.rightMouseUp:
            let button = type == .leftMouseDown || type == .leftMouseUp ? 1 : 2
            let down = type == .leftMouseDown || type == .rightMouseDown
            if down { buttons.insert(button) } else { buttons.remove(button) }
            emit("button,\(button),\(down ? 1 : 0)")
        case .scrollWheel:
            let precise = e.getIntegerValueField(.scrollWheelEventIsContinuous) != 0
            let ticks = precise ? e.getIntegerValueField(.scrollWheelEventPointDeltaAxis1)*4 : e.getIntegerValueField(.scrollWheelEventDeltaAxis1)*120
            if ticks != 0 { emit("wheel,\(max(-1200,min(1200,ticks))),0") }
        case .flagsChanged:
            for (flag,key) in [(CGEventFlags.maskShift,16),([.maskControl,.maskCommand],17),(.maskAlternate,18)] {
                let down = !e.flags.intersection(flag).isEmpty
                if down == modifiers.contains(key) { continue }
                if down { modifiers.insert(key) } else { modifiers.remove(key) }
                emit("key,\(key),\(down ? 1 : 0)")
            }
        case .keyDown,.keyUp:
            let code = UInt16(truncatingIfNeeded:e.getIntegerValueField(.keyboardEventKeycode))
            if code == 53 { cancel("已退出跨屏。") }
            else if let key = ControlSurface.keys[code] { emit("key,\(key),\(type == .keyDown ? 1 : 0)") }
        default: break
        }
        return true
    }
}
