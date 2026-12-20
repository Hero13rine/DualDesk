import SwiftUI
import AppKit

// Both capture paths use the same mapping, fixed for the entire input session.
struct ShortcutMapping {
    var windowsKey = false
    func states(_ flags:CGEventFlags) -> [(Int,Bool)] {
        [(16,flags.contains(.maskShift)),(17,flags.contains(.maskControl)),
         (18,flags.contains(.maskAlternate)),(91,windowsKey && flags.contains(.maskCommand))]
    }
}

struct InputPad: NSViewRepresentable {
    let store: Store
    let session: String
    let extended: Bool
    let windowsKey: Bool
    var pictureArea:CGRect? = nil
    func makeNSView(context: Context) -> ControlSurface { ControlSurface() }
    func updateNSView(_ view: ControlSurface, context: Context) {
        view.pictureArea = pictureArea
        view.extended = extended
        view.mapping = ShortcutMapping(windowsKey:windowsKey)
        view.bind(session) { store.send($0, $1, session) }
    }
    static func dismantleNSView(_ view: ControlSurface, coordinator: ()) { view.stop() }
}

final class ControlSurface: NSView {
    var pictureArea:CGRect?
    private var token = ""
    private var output: ((String,String)->Void)?
    private var timer: Timer?
    private var armed = false
    private var modifiers = Set<Int>()
    // A modifier can change before key-up. Release only keys forwarded by this session.
    private var forwarded: [UInt16:Int] = [:]
    private var tracking: NSTrackingArea?
    var extended = false
    var mapping = ShortcutMapping()
    private var wheel = 0.0, horizontal = 0.0
    override var acceptsFirstResponder: Bool { true }
    override var isFlipped: Bool { true }
    override func draw(_ dirtyRect: NSRect) {
        if pictureArea != nil { return }
        NSColor.controlAccentColor.withAlphaComponent(armed ? 0.24 : 0.09).setFill()
        NSBezierPath(roundedRect:bounds,xRadius:10,yRadius:10).fill()
        let text = (armed ? "正在控制 · 移出或按 Esc 停止" : "点击此处接管 · 首次点击仅定位") as NSString
        let style: [NSAttributedString.Key:Any] = [.foregroundColor:NSColor.labelColor,.font:NSFont.systemFont(ofSize:14)]
        text.draw(at:NSPoint(x:bounds.midX-text.size(withAttributes:style).width/2,y:bounds.midY-9),withAttributes:style)
    }
    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect:.zero,options:[.inVisibleRect,.activeInKeyWindow,.mouseMoved,.mouseEnteredAndExited],owner:self)
        addTrackingArea(area)
        tracking = area
    }
    func bind(_ id: String, output: @escaping (String,String)->Void) {
        guard token != id else { return }
        stop()
        token = id
        self.output = output
        timer = Timer.scheduledTimer(withTimeInterval:0.2,repeats:true) { [weak self] _ in
            MainActor.assumeIsolated { self?.pulse() }
        }
        needsDisplay = true
    }
    private func pulse() {
        if armed {
            guard let w = window, w.isKeyWindow, w.firstResponder === self,
                  visibleRect.contains(convert(w.mouseLocationOutsideOfEventStream,from:nil)) else { stop(); return }
        }
        emit("pulse")
    }
    func stop() {
        timer?.invalidate()
        timer = nil
        armed = false
        modifiers.removeAll()
        forwarded.removeAll()
        wheel = 0
        horizontal = 0
        output?("endInput","")
        output = nil
        needsDisplay = true
    }
    override func viewDidMoveToWindow() {
        super.viewDidMoveToWindow()
        NotificationCenter.default.removeObserver(self,name:NSWindow.didResignKeyNotification,object:nil)
        if let window {
            NotificationCenter.default.addObserver(self,selector:#selector(lostFocus),name:NSWindow.didResignKeyNotification,object:window)
        } else { stop() }
    }
    @objc private func lostFocus() { if armed { stop() } }
    override func resignFirstResponder() -> Bool {
        if armed { stop() }
        return true
    }
    override func mouseExited(with event: NSEvent) { if armed { stop() } }
    private func emit(_ value:String) { output?("input",value) }
    private func position(_ e:NSEvent) -> Bool {
        guard armed else { return false }
        let p = convert(e.locationInWindow,from:nil)
        guard window?.isKeyWindow == true, visibleRect.contains(p) else { stop(); return false }
        let a = pictureArea ?? CGRect(x:0,y:0,width:1,height:1)
        let x = min(65535,max(0,Int(65535*(a.minX+a.width*p.x/bounds.width))))
        let y = min(65535,max(0,Int(65535*(a.minY+a.height*p.y/bounds.height))))
        emit("move,\(x),\(y)")
        return true
    }
    override func mouseDown(with e:NSEvent) {
        if !armed {
            guard output != nil, window?.makeFirstResponder(self) == true else { return }
            armed = true
            needsDisplay = true
            _ = position(e)
        } else if position(e) { emit("button,1,1") }
    }
    override func mouseUp(with e:NSEvent) { if position(e) { emit("button,1,0") } }
    override func rightMouseDown(with e:NSEvent) { if position(e) { emit("button,2,1") } }
    override func rightMouseUp(with e:NSEvent) { if position(e) { emit("button,2,0") } }
    override func mouseMoved(with e:NSEvent) { _ = position(e) }
    override func mouseDragged(with e:NSEvent) { _ = position(e) }
    override func rightMouseDragged(with e:NSEvent) { _ = position(e) }
    private func extra(_ e:NSEvent,_ down:Bool) {
        if extended, (2...4).contains(e.buttonNumber), position(e) { emit("button,\(e.buttonNumber+1),\(down ? 1 : 0)") }
    }
    override func otherMouseDown(with e:NSEvent) { extra(e,true) }
    override func otherMouseUp(with e:NSEvent) { extra(e,false) }
    override func otherMouseDragged(with e:NSEvent) { if extended { _ = position(e) } }
    override func scrollWheel(with e:NSEvent) {
        guard armed else { super.scrollWheel(with:e); return }
        guard position(e) else { return }
        if extended {
            horizontal -= e.scrollingDeltaX * (e.hasPreciseScrollingDeltas ? 4 : 120)
            let dx = max(-1200,min(1200,Int(horizontal)))
            if dx != 0 { emit("horizontal,\(dx),0"); horizontal -= Double(Int(horizontal)) }
        }
        wheel += e.scrollingDeltaY * (e.hasPreciseScrollingDeltas ? 4 : 120)
        let delta = max(-1200,min(1200,Int(wheel)))
        if delta != 0 { emit("wheel,\(delta),0"); wheel -= Double(Int(wheel)) }
    }
    static let keys: [UInt16:Int] = [
        0:65,1:83,2:68,3:70,4:72,5:71,6:90,7:88,8:67,9:86,11:66,
        12:81,13:87,14:69,15:82,16:89,17:84,18:49,19:50,20:51,21:52,
        22:54,23:53,24:187,25:57,26:55,27:189,28:56,29:48,30:221,31:79,
        32:85,33:219,34:73,35:80,36:13,37:76,38:74,39:222,40:75,41:186,
        42:220,43:188,44:191,45:78,46:77,47:190,48:9,49:32,50:192,51:8,
        117:46,123:37,124:39,125:40,126:38]
    static let extraKeys: [UInt16:Int] = [
        10:226, 52:13, 53:27, 71:144, 114:45, 115:36, 116:33, 119:35, 121:34,
        122:112,120:113,99:114,118:115,96:116,97:117,98:118,100:119,101:120,109:121,
        103:122,111:123,105:124,107:125,113:126,
        82:96,83:97,84:98,85:99,86:100,87:101,88:102,89:103,91:104,92:105,
        67:106,69:107,78:109,65:110,75:111,76:13,81:187]
    static func key(_ code:UInt16, extended:Bool) -> Int? {
        keys[code] ?? (extended ? extraKeys[code] : nil)
    }
    override func flagsChanged(with e:NSEvent) {
        guard armed else { return }
        for (key,down) in mapping.states(CGEventFlags(rawValue:UInt64(e.modifierFlags.rawValue))) {
            if down == modifiers.contains(key) { continue }
            if down { modifiers.insert(key) } else { modifiers.remove(key) }
            emit("key,\(key),\(down ? 1 : 0)")
        }
    }
    override func performKeyEquivalent(with e:NSEvent) -> Bool {
        guard armed, window?.firstResponder === self, e.modifierFlags.contains(.command),
              let key = Self.key(e.keyCode,extended:extended) else { return super.performKeyEquivalent(with:e) }
        guard mapping.windowsKey, forwarded[e.keyCode] == nil else { return true }
        flagsChanged(with:e)
        emit("key,\(key),1")
        emit("key,\(key),0")
        return true
    }
    override func keyDown(with e:NSEvent) {
        if e.keyCode == 53 { stop(); return }
        guard armed, mapping.windowsKey || !e.modifierFlags.contains(.command),
              let key = Self.key(e.keyCode,extended:extended) else { return }
        forwarded[e.keyCode] = key
        emit("key,\(key),1")
    }
    override func keyUp(with e:NSEvent) {
        guard armed, let key = forwarded.removeValue(forKey:e.keyCode) else { return }
        emit("key,\(key),0")
    }
}
