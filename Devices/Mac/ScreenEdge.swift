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
    func entrance(_ p: CGPoint, _ d: CGPoint, displays: [CGRect], remote: CGSize,
                  livePosition: () -> CGPoint? = { nil }) -> Crossing? {
        let offset = horizontal ? p.y : p.x
        guard sign * (horizontal ? d.x : d.y) > 0,
              let outer = displays.map(boundary).max(),
              sign * (horizontal ? p.x : p.y) >= outer - 1.5 else { return nil }
        for r in displays where boundary(r) == outer {
            let along = offset - (horizontal ? r.minY : r.minX)
            let length = horizontal ? r.height : r.width
            guard along >= 4 && along < length - 4 else { continue }
            // The event can reach the left edge while the visible pointer is
            // still a full mouse step inside. Let that move land locally first.
            if self == .left, let live = livePosition(), live.x > r.minX { return nil }
            return Crossing(edge:self, display:r, size:remote, depth:2, fraction:along/length)
        }
        return nil
    }
}

struct Crossing {
    var edge: ScreenEdge
    var display: CGRect
    let size: CGSize
    var depth: CGFloat
    var fraction: CGFloat
    var map:DesktopMap?
    var point = CGPoint.zero
    var panel = CGRect.zero
    // The legacy route and Dock/menu hover cleanup keep their old inset.
    let inset: CGFloat = 12
    var returnPoint: CGPoint?
    // Suppress ordinary edge moves. Only retire a system hover when we
    // entered from outside this work area or hit its Dock/menu bar.
    func finishSystemHover(_ event:CGEvent, from:CGPoint, reserved:NSEdgeInsets) -> Bool {
        let visible = CGRect(x:display.minX+reserved.left,y:display.minY+reserved.top,
                             width:display.width-reserved.left-reserved.right,
                             height:display.height-reserved.top-reserved.bottom)
        // Quartz can report the exclusive max edge. Only the Dock or menu
        // bar requires a hover exit, never an ordinary display boundary.
        func clipped(_ p:CGPoint) -> CGPoint {
            CGPoint(x:min(display.maxX-1,max(display.minX,p.x)),
                    y:min(display.maxY-1,max(display.minY,p.y)))
        }
        let p = clipped(event.location)
        if visible.contains(clipped(from)) && visible.contains(p) { return false }
        // Retiring a menu-bar hover must not pull the cursor off a side edge.
        func adjust(_ value:CGFloat, _ low:CGFloat, _ high:CGFloat) -> CGFloat {
            if value < low { return low + inset }
            if value >= high { return high - inset }
            return value
        }
        event.location = CGPoint(x:adjust(p.x,visible.minX,visible.maxX),
                                 y:adjust(p.y,visible.minY,visible.maxY))
        event.setIntegerValueField(.mouseEventDeltaX,value:0)
        event.setIntegerValueField(.mouseEventDeltaY,value:0)
        return true
    }
    var position: String { command("move") }
    func command(_ kind:String) -> String {
        if let map {
            var bounds=map.bounds
            var point=self.point
            if map.fitted, let index=map.remote.firstIndex(of:panel) {
                let native=map.Target[index].rect
                point.x=native.minX+(point.x-panel.minX)*native.width/panel.width
                point.y=native.minY+(point.y-panel.minY)*native.height/panel.height
                bounds=map.nativeBounds
            }
            func normalize(_ v:CGFloat,_ length:CGFloat)->Int {
                min(65535,max(0,Int(((floor(v)+0.5)*65536/length).rounded(.down))))
            }
            return "\(kind),\(normalize(point.x-bounds.minX,bounds.width)),\(normalize(point.y-bounds.minY,bounds.height))"
        }
        let progress = depth / ((edge.horizontal ? size.width : size.height)-1)
        let axis = edge.sign > 0 ? progress : 1-progress
        let (x,y) = edge.horizontal ? (axis,fraction) : (fraction,axis)
        return "\(kind),\(Int((x*65535).rounded())),\(Int((y*65535).rounded()))"
    }
    var landing: CGPoint {
        if let returnPoint { return returnPoint }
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
        if let map { return advance(delta,held:dragging,map:map) }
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

// The UI hands the taps to one run loop for the lifetime of a sharing session.
// Stop joins it before touching the cursor or invalidating the taps on the UI thread.
private final class InputLoop {
    private let finished = DispatchSemaphore(value:0)
    private var loop: CFRunLoop!

    init(_ ports:[CFMachPort], pulse:@escaping () -> Void) {
        let ready = DispatchSemaphore(value:0)
        let thread = Thread { [self] in
            loop = CFRunLoopGetCurrent()
            for port in ports {
                CFRunLoopAddSource(loop,CFMachPortCreateRunLoopSource(nil,port,0),.defaultMode)
            }
            let heartbeat = Timer(timeInterval:0.2,repeats:true) { _ in pulse() }
            RunLoop.current.add(heartbeat,forMode:.default)
            ready.signal()
            CFRunLoopRun()
            heartbeat.invalidate()
            finished.signal()
        }
        thread.name = "DualDesk.Input"
        thread.qualityOfService = .userInteractive
        thread.start()
        ready.wait()
    }
    func stop() {
        CFRunLoopPerformBlock(loop,CFRunLoopMode.defaultMode.rawValue) { CFRunLoopStop(CFRunLoopGetCurrent()) }
        CFRunLoopWakeUp(loop)
        finished.wait()
    }
}

// Used only by the input loop. Startup and workspace notifications still
// check every bundle immediately. Object identity avoids PID reuse.
struct DeskflowScan<App:AnyObject> {
    private var previous=[App]()
    private var unresolved=[App]()
    private var refreshAt=0.0

    mutating func occupied(_ apps:[App],now:Double,match:(App)->Bool?)->Bool {
        if now<refreshAt && apps.elementsEqual(previous,by:{ $0 === $1 }) {
            return unresolved.contains {match($0)==true}
        }
        previous=[]
        unresolved.removeAll(keepingCapacity:true)
        for app in apps {
            guard let found=match(app) else {unresolved.append(app);continue}
            if found {return true}
        }
        previous=apps
        refreshAt=now+1
        return false
    }
}

final class EdgeControl {
    private var origin: ReturnOrigin?
    var send: ((String,String,String)->Void)?
    var report: ((String)->Void)?
    private var session = ""
    private var side: ScreenEdge = .right
    private var size = CGSize.zero
    private var routes=[DesktopMap.Seam]()
    private var board:DesktopMap?
    private var displays: [CGRect] = []
    private var reserved = NSEdgeInsets()
    private var lastLocal = CGPoint.zero
    // The AppKit surface and the tap run on different threads. Reserve the
    // pointer before enabling the keyboard tap, including a deferred Dock entry.
    private let ownership = NSLock()
    private var pictureOwner = ""
    private var fileOwner = ""
    private var afterFile:Double=0
    private var pinned:PinnedDrag?
    private var lead=DragLead()
    private var fileRoutes=[DragSeam]()
    // Arm once per local movement, before AppKit reads the drag pasteboard.
    private var dragOrigin:CGPoint?
    var onFileDrag:(()->Void)?
    private var returnOffer:DragView?
    private var canReturn=false
    // Only the input loop mutates the accumulated return position.
    private var returnCandidate:CGPoint?
    private var returnDisplay:CGRect?
    private var returnEdge:ScreenEdge?
    private var returnCancelled=false
    func filePosition(_ id:String)->CGPoint? {
        ownership.withLock {fileOwner==id ? pinned?.position:nil}
    }
    func claimFile(_ id:String,_ track:PinnedDrag)->Bool {
        guard !IsSecureEventInputEnabled() else {return false}
        return ownership.withLock {
            guard !edgeReserved,pictureOwner.isEmpty,fileOwner.isEmpty else {return false}
            fileOwner=id
            pinned=track
            pinned?.advance(lead.offset(for:track.seam))
            lead=DragLead()
            return true
        }
    }
    func releaseFile(_ id:String) {
        ownership.withLock {
            if fileOwner==id {
                fileOwner=""
                pinned=nil
                afterFile=ProcessInfo.processInfo.systemUptime+0.25
            }
        }
    }
    private var edgeReserved = false
    func claimPicture(_ id:String)->Bool {
        guard !IsSecureEventInputEnabled() else { return false }
        return ownership.withLock {
            guard !edgeReserved, fileOwner.isEmpty, pictureOwner.isEmpty else { return false }
            pictureOwner=id
            return true
        }
    }
    func releasePicture(_ id:String) {
        ownership.withLock { if pictureOwner==id { pictureOwner="" } }
    }
    private func reserveEdge()->Bool {
        ownership.withLock {
            guard pictureOwner.isEmpty, fileOwner.isEmpty, ProcessInfo.processInfo.systemUptime>=afterFile, !edgeReserved else { return false }
            edgeReserved=true
            return true
        }
    }
    private var crossing: Crossing?
    private var motion, controls, keyboard: CFMachPort?
    private var inputLoop: InputLoop?
    private var modifiers = Set<Int>()
    private var pressed = Set<UInt16>()
    private var extended = false
    private var mapping = ShortcutMapping()
    private var buttons = Set<Int>()
    private let cursor = LocalCursor()
    private var redraw: Task<Void,Never>?
    private var lastToken = ""
    private var sharedPeer = ""
    deinit { stop() }
    private var lastPulse = 0.0
    private var deskflowScan=DeskflowScan<NSRunningApplication>()
    private static func isDeskflow(_ app:NSRunningApplication)->Bool? {
        guard let url=app.bundleURL else {return nil}
        return url.lastPathComponent=="Deskflow.app" && !app.isTerminated
    }
    static var deskflow: Bool {
        NSWorkspace.shared.runningApplications.contains { isDeskflow($0)==true }
    }
    static func permissionProblem(prompt: Bool) -> String? {
        if deskflow { return "请先退出 Mac 上的 Deskflow，避免两个程序同时接管边缘。" }
        let options = ["AXTrustedCheckOptionPrompt":prompt] as CFDictionary
        if !AXIsProcessTrustedWithOptions(options) {
            return "请在系统设置 → 隐私与安全性 → 辅助功能中允许 DualDesk，再重新开始。"
        }
        return nil
    }
    private func tap(_ types: [CGEventType], at location:CGEventTapLocation = .cgSessionEventTap) -> CFMachPort? {
        let mask = types.reduce(CGEventMask(0)) { $0 | (1 << $1.rawValue) }
        return CGEvent.tapCreate(tap:location,place:.headInsertEventTap,
            options:.defaultTap,eventsOfInterest:mask,callback:{ _,type,event,ref in
                guard let ref else { return Unmanaged.passUnretained(event) }
                let owner = Unmanaged<EdgeControl>.fromOpaque(ref).takeUnretainedValue()
                let consumed = autoreleasepool { owner.handle(type,event) }
                return consumed ? nil : Unmanaged.passUnretained(event)
            },userInfo:Unmanaged.passUnretained(self).toOpaque())
    }
    func update(_ s: StateData) {
        ownership.withLock {
            fileRoutes=s.FileDrag?.CanStart==true ? (s.FileDrag?.Routes ?? []):[]
            if fileRoutes.isEmpty {lead=DragLead();dragOrigin=nil}
            canReturn=s.Shared==true && s.FileDrag?.ReturnEnabled==true
            returnOffer=canReturn && s.Across==true && s.FileDrag?.Incoming?.Returning==true ? s.FileDrag?.Incoming:nil
        }
        guard !s.InputSession.isEmpty else { stop(); lastToken = ""; return }
        if lastToken == s.InputSession { return }
        lastToken = s.InputSession
        stop()
        guard let side = s.Shared==true ? s.Board?.seams.first?.edge : ScreenEdge(rawValue:s.Edge) else { return }
        extended = s.ExtendedInput
        mapping = ShortcutMapping(windowsKey:s.WindowsKey)
        session = s.InputSession
        sharedPeer = s.Shared==true ? s.Online : ""
        self.side = side
        if let problem = Self.permissionProblem(prompt:false) { cancel(problem); return }
        size = CGSize(width:s.DesktopWidth,height:s.DesktopHeight)
        // The Dock can appear on another display while the same session runs.
        reserved = NSEdgeInsets()
        displays = NSScreen.screens.compactMap { screen in
            guard let id = screen.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? UInt32 else { return nil }
            let f = screen.frame, v = screen.visibleFrame
            reserved.top = max(reserved.top,f.maxY-v.maxY)
            reserved.bottom = max(reserved.bottom,v.minY-f.minY)
            reserved.left = max(reserved.left,v.minX-f.minX)
            reserved.right = max(reserved.right,f.maxX-v.maxX)
            return CGDisplayBounds(id)
        }
        board=s.Modern ? s.Board : nil
        routes=board?.seams ?? []
        if s.Modern {
            guard let board, board.Source == MonitorRect.current(), board.nativeBounds.size==size, !routes.isEmpty else {
                cancel("屏幕布局已变化，请等待重新识别。"); return
            }
        }
        lastLocal = CGEvent(source:nil)?.location ?? .zero
        motion = tap([.mouseMoved,.leftMouseDown,.leftMouseDragged,.leftMouseUp])
        controls = tap([.leftMouseDown,.leftMouseUp,.rightMouseDown,.rightMouseUp,.leftMouseDragged,
                        .rightMouseDragged,.otherMouseDown,.otherMouseUp,.otherMouseDragged,
                        .scrollWheel])
        // Suppress physical key events before macOS resolves local shortcuts.
        // Leave mouse handling at session level to retain accelerated coordinates.
        keyboard = tap([.keyDown,.keyUp,.flagsChanged],at:.cghidEventTap)
        guard let motion, let controls, let keyboard, !displays.isEmpty, size.width >= 64, size.height >= 64 else {
            cancel("无法启用跨屏，请检查辅助功能权限和屏幕布局。"); return
        }
        CGEvent.tapEnable(tap:controls,enable:false)
        CGEvent.tapEnable(tap:keyboard,enable:false)
        lastPulse = ProcessInfo.processInfo.systemUptime
        inputLoop = InputLoop([motion,controls,keyboard]) { [weak self] in
            autoreleasepool { self?.pulse() }
        }
    }
    func checkSecureInput(_ secure:Bool) -> Bool {
        guard secure, crossing != nil else { return true }
        cancel("安全输入已接管，已交还本机。")
        return false
    }
    private func pulse() {
        guard !session.isEmpty else { return }
        let now = ProcessInfo.processInfo.systemUptime
        guard now-lastPulse < 1, let motion, CGEvent.tapIsEnabled(tap:motion),
              let controls, let keyboard, crossing == nil || (CGEvent.tapIsEnabled(tap:controls) && CGEvent.tapIsEnabled(tap:keyboard)),
              !deskflowScan.occupied(NSWorkspace.shared.runningApplications,now:now,match:Self.isDeskflow)
        else { cancel("跨屏被中断或检测到 Deskflow，已交还本机。"); return }
        guard checkSecureInput(IsSecureEventInputEnabled()) else { return }
        if crossing == nil { cursor.restore() }
        lastPulse = now
        emit("pulse")
    }
    private func emit(_ value:String) { send?("input",value,session) }
    private func enter(_ entry:Crossing) {
        if motion != nil && IsSecureEventInputEnabled() { restore(); return }
        if motion != nil && !cursor.hide() {
            cancel("无法隐藏或固定本机指针，已停止跨屏。")
            return
        }
        crossing = entry
        if sharedPeer.isEmpty {
            emit("enter,0,0")
            emit(entry.position)
        } else {
            emit(entry.command("enterAt"))
        }
        if motion != nil { redraw = CursorRedraw.schedule(on:entry.display) }
    }
    private func restore(returnEvent: CGEvent? = nil) {
        redraw?.cancel()
        redraw = nil
        if let keyboard { CGEvent.tapEnable(tap:keyboard,enable:false) }
        if let controls { CGEvent.tapEnable(tap:controls,enable:false) }
        if let crossing {
            // Changing only the event does not update the hardware cursor origin.
            // Synchronize both before showing the pointer, including on cancellation.
            let landing = crossing.landing
            lastLocal = landing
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
        returnCandidate=nil
        returnDisplay=nil
        returnEdge=nil
        returnCancelled=false
        ownership.withLock { edgeReserved=false }
        pressed.removeAll()
        modifiers.removeAll()
        buttons.removeAll()
    }
    func stop() {
        inputLoop?.stop()
        inputLoop = nil
        releaseInput()
    }
    private func releaseInput() {
        deskflowScan=DeskflowScan()
        ownership.withLock {dragOrigin=nil;lead=DragLead()}
        restore()
        for port in [motion,controls,keyboard].compactMap({$0}) { CFMachPortInvalidate(port) }
        origin = nil
        motion = nil
        controls = nil
        keyboard = nil
        session = ""
    }
    private func cancel(_ message:String, emergency:Bool=false) {
        let token = session
        releaseInput()
        report?(message)
        guard !token.isEmpty else { return }
        if !sharedPeer.isEmpty && !emergency { send?("captureLost",token,sharedPeer) }
        else { send?("endInput","",token) }
    }
    #if TRIAL
    func replayFileRoutes(_ routes:[DragSeam]) {fileRoutes=routes}
    // No system taps or pointer changes in an isolated replay.
    func replay(_ type:CGEventType, _ e:CGEvent, display:CGRect, remote:CGSize, shared:Bool=false) -> Bool {
        sharedPeer = shared ? "peer" : ""
        if session.isEmpty { session = "synthetic"; extended = true; mapping = ShortcutMapping(windowsKey:true); displays = [display]; size = remote }
        return handle(type,e)
    }
    #endif
    private func entrance(_ p:CGPoint,_ d:CGPoint,_ previous:CGPoint)->Crossing? {
        let live = { CGEvent(source:nil)?.location ?? previous }
        if let board { return board.entrance(p,d,using:routes,previous:previous,livePosition:live) }
        return side.entrance(p,d,displays:displays,remote:size,livePosition:live)
    }
    private func returnPosition(_ delta:CGPoint,_ route:Crossing)->(String,CGPoint)? {
        let (enabled,offer)=ownership.withLock {(canReturn,returnOffer)}
        guard !returnCancelled,enabled,buttons==[1],modifiers.isEmpty,pressed.isEmpty,let board else {
            returnCandidate=nil
            return nil
        }
        // Keep the excess movement while Explorer is recognizing its drag.
        // This alone never authorizes a return or posts input to the Mac.
        if returnCandidate==nil {
            var probe=route
            if probe.move(delta,dragging:false) {
                returnEdge=probe.edge
                returnDisplay=probe.display
                returnCandidate=probe.landing
            } else if let offer,let display=board.Source.first(where:{$0.Key==offer.Point.Screen}) {
                returnEdge=route.edge
                returnDisplay=display.rect
                returnCandidate=offer.Point.point
            }
        } else if let r=returnDisplay,let p=returnCandidate {
            let next=CGPoint(x:p.x+delta.x,y:p.y+delta.y)
            if let side=returnEdge,side.sign*(side.horizontal ? next.x:next.y)>=side.boundary(r) {
                returnCandidate=nil
                if let offer {
                    returnCancelled=true
                    send?("dragCancel",offer.File.Token,session)
                }
                return nil
            }
            returnCandidate=CGPoint(x:min(r.maxX-1,max(r.minX,next.x)),y:min(r.maxY-1,max(r.minY,next.y)))
        }
        guard let offer,let p=returnCandidate,
              board.Source.contains(where:{$0.Key==offer.Point.Screen && $0.rect.contains(p)}) else {return nil}
        return (offer.File.Token,p)
    }
    private func handle(_ type:CGEventType,_ e:CGEvent) -> Bool {
        guard !session.isEmpty else { return false }
        if type == .tapDisabledByTimeout || type == .tapDisabledByUserInput {
            // macOS also reports our own tapEnable(false) after setup and return.
            // Ignore only the idle state with a live motion tap. A timeout or
            // loss of control during a crossing must always restore local input.
            if type == .tapDisabledByUserInput, crossing == nil,
               let motion, CGEvent.tapIsEnabled(tap:motion),
               let controls, let keyboard, !CGEvent.tapIsEnabled(tap:controls),
               !CGEvent.tapIsEnabled(tap:keyboard) { return false }
            cancel("系统暂停了输入监听，已停止跨屏。"); return false
        }
        if crossing != nil && motion != nil && !checkSecureInput(IsSecureEventInputEnabled()) { return false }
        // A remote move at a seam must never trigger a crossing back.
        if e.getIntegerValueField(.eventSourceUserData)==ReturnedCursor.marker { return false }
        if type == .mouseMoved, let origin {
            guard origin.accept(e) else { return true }
            self.origin = nil
        }
        let delta = CGPoint(x:Int(e.getIntegerValueField(.mouseEventDeltaX)),y:Int(e.getIntegerValueField(.mouseEventDeltaY)))
        if crossing==nil && (type == .leftMouseDown || type == .leftMouseDragged || type == .leftMouseUp) {
            // Keep the OS pasteboard, drop callbacks and cancel semantics.
            // Never send a local drag image across the source screen.
            ownership.withLock {
                if type != .leftMouseDragged {
                    lead=DragLead()
                    dragOrigin=type == .leftMouseDown && !fileRoutes.isEmpty ? e.location:nil
                    if type == .leftMouseDown {return}
                }
                guard let pin=pinned?.pin else {
                    if type == .leftMouseDragged && !fileRoutes.isEmpty {
                        let p=e.location
                        lead.sample(p,delta,routes:fileRoutes)
                        if let start=dragOrigin,
                           abs(p.x-start.x)+abs(p.y-start.y)>5 || fileRoutes.contains(where:{$0.atEdge(p)}) {
                            dragOrigin=nil
                            onFileDrag?()
                        }
                    }
                    return
                }
                if type == .leftMouseDragged { pinned?.advance(delta) }
                e.location=pin
                e.setIntegerValueField(.mouseEventDeltaX,value:0)
                e.setIntegerValueField(.mouseEventDeltaY,value:0)
            }
            return false
        }
        guard var route = crossing else {
            let previous = lastLocal
            if type == .mouseMoved { lastLocal = e.location }
            guard type == .mouseMoved,
                  e.flags.intersection([.maskShift,.maskControl,.maskAlternate,.maskCommand]).isEmpty,
                  let entry = entrance(e.location,delta,previous) else { return false }
            if let controls {
                // A key-down handled on Mac must also finish on Mac. Only
                // sample held state at a candidate entry, never log local keys.
                guard let keyboard, NSEvent.pressedMouseButtons == 0, !IsSecureEventInputEnabled(),
                      !(0...127).contains(where: { $0 != 57 && CGEventSource.keyState(.combinedSessionState,key:CGKeyCode($0)) })
                      else { return false }
                guard reserveEdge() else { return false }
                CGEvent.tapEnable(tap:keyboard,enable:true)
                CGEvent.tapEnable(tap:controls,enable:true)
                guard CGEvent.tapIsEnabled(tap:controls), CGEvent.tapIsEnabled(tap:keyboard) else { cancel("无法接管，已停止跨屏。"); return false }
            }
            let retireHover = controls != nil && entry.finishSystemHover(e,from:previous,reserved:reserved)
            enter(entry)
            return !retireHover
        }
        switch type {
        case .mouseMoved,.leftMouseDragged,.rightMouseDragged,.otherMouseDragged:
            // Finish shortcuts and auto-repeat on the desktop that received
            // the initial press. Emergency stop and disconnect remain immediate.
            let held = !buttons.isEmpty || !modifiers.isEmpty || !pressed.isEmpty ||
                !e.flags.intersection([.maskShift,.maskControl,.maskAlternate,.maskCommand]).isEmpty
            if let (token,p)=returnPosition(delta,route) {
                emit("carry:\(token),\(Int(floor(p.x))),\(Int(floor(p.y)))")
                return true
            }
            if returnCancelled {return true}
            let back = route.move(delta,dragging:held)
            crossing = route
            if back {
                emit("leave,0,0")
                restore(returnEvent:e)
                return false // Deliver the redirected move to the local application.
            }
            emit(route.position)
        case .leftMouseDown,.rightMouseDown,.leftMouseUp,.rightMouseUp,.otherMouseDown,.otherMouseUp:
            let other = type == .otherMouseDown || type == .otherMouseUp
            let button = other ? Int(e.getIntegerValueField(.mouseEventButtonNumber))+1 :
                (type == .leftMouseDown || type == .leftMouseUp ? 1 : 2)
            guard !other || extended && (3...5).contains(button) else { return true }
            let down = type == .leftMouseDown || type == .rightMouseDown || type == .otherMouseDown
            if type == .leftMouseUp,let (token,p)=returnPosition(.zero,route) {
                emit("drop:\(token),\(Int(floor(p.x))),\(Int(floor(p.y)))")
                route.returnPoint=p
                crossing=route
                restore()
                return true
            }
            returnCandidate=nil
            returnCancelled=false
            if down { buttons.insert(button) } else { buttons.remove(button) }
            emit("button,\(button),\(down ? 1 : 0)")
        case .scrollWheel:
            let precise = e.getIntegerValueField(.scrollWheelEventIsContinuous) != 0
            let ticks = precise ? e.getIntegerValueField(.scrollWheelEventPointDeltaAxis1)*4 : e.getIntegerValueField(.scrollWheelEventDeltaAxis1)*120
            if ticks != 0 { emit("wheel,\(max(-1200,min(1200,ticks))),0") }
            if extended {
                let dx = precise ? e.getIntegerValueField(.scrollWheelEventPointDeltaAxis2)*4 : e.getIntegerValueField(.scrollWheelEventDeltaAxis2)*120
                if dx != 0 { emit("horizontal,\(max(-1200,min(1200,-dx))),0") }
            }
        case .flagsChanged:
            if extended && e.getIntegerValueField(.keyboardEventKeycode) == 57 {
                emit("key,20,1"); emit("key,20,0")
            }
            for (key,down) in mapping.states(e.flags) {
                if down == modifiers.contains(key) { continue }
                if down { modifiers.insert(key) } else { modifiers.remove(key) }
                emit("key,\(key),\(down ? 1 : 0)")
            }
        case .keyDown,.keyUp:
            let code = UInt16(truncatingIfNeeded:e.getIntegerValueField(.keyboardEventKeycode))
            if type == .keyDown { pressed.insert(code) } else { pressed.remove(code) }
            if code == 53 && (!extended || e.flags.contains([.maskControl,.maskAlternate])) { cancel("已退出跨屏。",emergency:true) }
            else if let key = ControlSurface.key(code,extended:extended) {
                if type == .keyUp || mapping.windowsKey || !e.flags.contains(.maskCommand) {
                    emit("key,\(key),\(type == .keyDown ? 1 : 0)")
                }
            }
        default: break
        }
        return true
    }
}
