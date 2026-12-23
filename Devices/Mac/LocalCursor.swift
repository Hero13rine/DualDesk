import AppKit

// On a secondary display the last arrow can remain on the panel even after
// WindowServer reports it hidden. Invalidate just its footprint, once per
// handoff. A fully transparent window can be skipped by the compositor.
@MainActor enum CursorRedraw {
    static let panel: NSPanel = {
        let p = NSPanel(contentRect:NSRect(x:0,y:0,width:48,height:48),
                        styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
        p.level = .popUpMenu
        p.backgroundColor = .gray
        p.alphaValue = 0.01
        p.hasShadow = false
        p.hidesOnDeactivate = false
        p.ignoresMouseEvents = true
        p.collectionBehavior = [.canJoinAllSpaces,.fullScreenAuxiliary,.ignoresCycle]
        return p
    }()

    nonisolated static func schedule(on display:CGRect) -> Task<Void,Never>? {
        // Quartz puts the main display at (0, 0), regardless of placement.
        guard display.origin != .zero else { return nil }
        return Task { @MainActor in await refresh() }
    }

    private static func refresh() async {
        // Leave the first frame to the input handoff. Returning cancels both
        // the pending redraw and the time the panel would otherwise stay up.
        do { try await Task.sleep(for:.milliseconds(16)) } catch { return }
        let p = NSEvent.mouseLocation
        panel.setFrameOrigin(NSPoint(x:p.x-8,y:p.y-40))
        panel.orderFrontRegardless()
        try? await Task.sleep(for:.milliseconds(42))
        panel.orderOut(nil)
    }
}

// macOS can acknowledge CGDisplayHideCursor without hiding a background
// application's pointer. Deskflow's OSXComputer uses SetsCursorInBackground.
// Resolve this optional WindowServer API only for our own process connection.
private enum BackgroundCursor {
    typealias Connection = @convention(c) () -> Int32
    typealias Property = @convention(c) (Int32,Int32,CFString,CFTypeRef) -> Int32
    static func set(_ value: Bool) -> Bool {
        let symbols = UnsafeMutableRawPointer(bitPattern:-2) // RTLD_DEFAULT
        guard let current = dlsym(symbols,"_CGSDefaultConnection"),
              let setter = dlsym(symbols,"CGSSetConnectionProperty") else { return false }
        let connection = unsafeBitCast(current,to:Connection.self)()
        guard connection != 0 else { return false }
        return unsafeBitCast(setter,to:Property.self)(connection,connection,
            "SetsCursorInBackground" as CFString, value ? kCFBooleanTrue : kCFBooleanFalse) == 0
    }
}

final class LocalCursor {
    private var display: CGDirectDisplayID?
    private var background = false
    private var detached = false
    private let associate: (Bool) -> CGError
    private let source = CGEventSource(stateID:.combinedSessionState)
    private let change: (CGDirectDisplayID,Bool) -> CGError
    private let configure: (Bool) -> Bool

    init(change: @escaping (CGDirectDisplayID,Bool) -> CGError = { id,hide in
        hide ? CGDisplayHideCursor(id) : CGDisplayShowCursor(id)
    }, configure: ((Bool) -> Bool)? = nil,
       associate: @escaping (Bool) -> CGError = { CGAssociateMouseAndMouseCursorPosition($0 ? 1 : 0) }) {
        self.associate = associate
        source?.localEventsSuppressionInterval = 0
        self.change = change
        self.configure = configure ?? BackgroundCursor.set
    }

    func hide(freeze: Bool = true) -> Bool {
        guard display == nil else { return detached == freeze }
        background = configure(true)
        let id = CGMainDisplayID()
        guard change(id,true) == .success else { restore(); return false }
        display = id
        if !freeze { return true }
        // Freeze in the same callback as the hide. Re-link only on return.
        detached = associate(false) == .success
        if !detached { restore() }
        return detached
    }

    func restore() {
        // Always release motion, even if the show needs another idle pulse.
        if let display, change(display,false) == .success { self.display = nil }
        if detached { detached = associate(true) != .success }
        guard display == nil else { return }
        if background { background = !configure(false) }
    }
    deinit { restore() }
}

// A receiving Mac must still respond to its own trackpad after Windows takes
// the pointer back. Never detach the local hardware in this direction.
final class ReturnedCursor {
    private let cursor:LocalCursor
    private var monitors:[Any]=[]
    private var redraw:Task<Void,Never>?
    private var parked:CGPoint?
    private let observe:Bool
    private let warp:(CGPoint)->CGError
    static let marker:Int64=0x444443555253
    init(cursor:LocalCursor=LocalCursor(),observe:Bool=true,
         warp:@escaping (CGPoint)->CGError=CGWarpMouseCursorPosition) {
        self.warp=warp
        self.cursor=cursor
        self.observe=observe
    }

    func park(at point:CGPoint, on display:CGRect) {
        guard parked==nil else { return }
        if observe {
            let mask:NSEvent.EventTypeMask=[.mouseMoved,.leftMouseDown,.rightMouseDown,.otherMouseDown,
                                            .leftMouseDragged,.rightMouseDragged,.otherMouseDragged,.scrollWheel]
            if let global=NSEvent.addGlobalMonitorForEvents(matching:mask,handler:{ [weak self] e in
                self?.activity(e.cgEvent?.getIntegerValueField(.eventSourceUserData))
            }) { monitors.append(global) }
            if let local=NSEvent.addLocalMonitorForEvents(matching:mask,handler:{ [weak self] e in
                self?.activity(e.cgEvent?.getIntegerValueField(.eventSourceUserData))
                return e
            }) { monitors.append(local) }
            guard monitors.count==2 else { restore(); return }
        }
        guard cursor.hide(freeze:false) else { restore(); return }
        parked=point
        if observe { redraw=CursorRedraw.schedule(on:display) }
    }

    // The previous parked point must never become the first visible point.
    func land(at point:CGPoint) -> Bool {
        guard parked != nil else { return true }
        guard warp(point) == .success else { return false }
        restore()
        return true
    }

    func activity(_ marker:Int64?) {
        if marker != Self.marker { restore() }
    }

    func pulse() {
        guard let parked else { cursor.restore(); return }
        // Fallback if AppKit missed motion, e.g. during a Space transition.
        if let p=CGEvent(source:nil)?.location, abs(p.x-parked.x)>1 || abs(p.y-parked.y)>1 {
            restore()
        }
    }

    func restore() {
        parked=nil
        redraw?.cancel()
        redraw=nil
        for monitor in monitors { NSEvent.removeMonitor(monitor) }
        monitors.removeAll()
        cursor.restore()
    }
    deinit { restore() }
}
