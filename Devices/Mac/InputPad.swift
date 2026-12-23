import SwiftUI
import AppKit
import Carbon

// Control pads and edges use physical modifiers. Picture text uses the input method.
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
    var sharedPicture:String? = nil
    var panEnabled=false
    func makeNSView(context: Context) -> ControlSurface { makeSurface() }
    func makeSurface() -> ControlSurface {
        let v=ControlSurface(frame:.zero)
        v.isVerticallyResizable=false
        v.isHorizontallyResizable=false
        v.minSize = .zero
        v.maxSize=NSSize(width:32768,height:32768)
        v.isRichText=false
        v.drawsBackground=false
        v.insertionPointColor = .clear
        v.isAutomaticQuoteSubstitutionEnabled=false
        v.isAutomaticDashSubstitutionEnabled=false
        v.isAutomaticTextReplacementEnabled=false
        v.isContinuousSpellCheckingEnabled=false
        v.allowsUndo=false
        return v
    }
    func sizeThatFits(_ proposal:ProposedViewSize,nsView:ControlSurface,context:Context)->CGSize? {
        guard let w=proposal.width,let h=proposal.height,w.isFinite,h.isFinite else {return nil}
        return CGSize(width:w,height:h)
    }
    func updateNSView(_ view: ControlSurface, context: Context) { configure(view) }
    func configure(_ view:ControlSurface){
        view.panEnabled=panEnabled
        view.macPicture=store.data?.Picture?.FromMac==true
        view.pictureArea = pictureArea
        if session.isEmpty {view.stop();return}
        view.extended = extended
        view.mapping = ShortcutMapping(windowsKey:windowsKey)
        if let picture=sharedPicture {
            let id=session+picture
            view.bind(id, claim:{ [weak store] in store?.claimPicture(id)==true },
                      release:{ [weak store] in store?.releasePicture(id) }) { [weak store] _,value in
                store?.send("pictureInput",value,id)
            }
        } else {
            view.bind(session) { store.send($0, $1, session) }
        }
    }
    static func dismantleNSView(_ view: ControlSurface, coordinator: ()) { view.stop() }
}

final class ControlSurface: NSTextView {
    var panEnabled=false
    var macPicture=false
    private var panOrigin:CGPoint?
    // NSTextView is an input-method client here, not a text selection surface.
    // AppKit can request the cursor independently of the window's cursor rects.
    override func resetCursorRects(){addCursorRect(visibleRect,cursor:.arrow)}
    override func cursorUpdate(with event:NSEvent) { NSCursor.arrow.set() }
    override func mouseEntered(with event:NSEvent) { NSCursor.arrow.set() }
    var pictureArea:CGRect?
    private var token = ""
    private var output: ((String,String)->Void)?
    private var timer: Timer?
    #if TRIAL
    var syntheticSecureInput:Bool?
    private var secureInput:Bool {syntheticSecureInput ?? IsSecureEventInputEnabled()}
    #else
    private var secureInput:Bool {IsSecureEventInputEnabled()}
    #endif
    private var armed = false
    private var claim:(()->Bool)?
    private var release:(()->Void)?
    override func acceptsFirstMouse(for event:NSEvent?)->Bool { claim != nil }
    override var needsPanelToBecomeKey:Bool { true }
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
        if pictureArea != nil { if hasMarkedText(){super.draw(dirtyRect)};return }
        NSColor.controlAccentColor.withAlphaComponent(armed ? 0.24 : 0.09).setFill()
        NSBezierPath(roundedRect:bounds,xRadius:10,yRadius:10).fill()
        let text = (armed ? "正在控制 · 移出或按 Esc 停止" : "点击此处接管 · 首次点击仅定位") as NSString
        let style: [NSAttributedString.Key:Any] = [.foregroundColor:NSColor.labelColor,.font:NSFont.systemFont(ofSize:14)]
        text.draw(at:NSPoint(x:bounds.midX-text.size(withAttributes:style).width/2,y:bounds.midY-9),withAttributes:style)
    }
    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking); self.tracking=nil }
        // NSTextView already installs this tracking area on some macOS versions.
        let options:NSTrackingArea.Options = [.inVisibleRect,.activeInKeyWindow,.mouseMoved,.mouseEnteredAndExited,.cursorUpdate]
        if trackingAreas.contains(where: { $0.owner === self && $0.options.contains(options) }) { return }
        let area = NSTrackingArea(rect:.zero,options:options,owner:self)
        addTrackingArea(area)
        tracking = area
    }
    func bind(_ id: String, claim:(()->Bool)?=nil, release:(()->Void)?=nil, output: @escaping (String,String)->Void) {
        guard token != id else { return }
        stop()
        token = id
        self.claim=claim
        self.release=release
        self.output = output
        timer = Timer.scheduledTimer(withTimeInterval:0.2,repeats:true) { [weak self] _ in
            MainActor.assumeIsolated { self?.pulse() }
        }
        needsDisplay = true
    }
    private func pulse() {
        if claim != nil && !armed { return }
        if armed {
            guard !secureInput else { relinquish(); return }
            guard let w = window, w.isKeyWindow, w.firstResponder === self,
                  visibleRect.contains(convert(w.mouseLocationOutsideOfEventStream,from:nil)) else { relinquish(); return }
        }
        emit("pulse")
    }
    private func relinquish() {
        if claim==nil { stop(); return }
        guard armed else { return }
        emit("leave,0,0")
        release?()
        clearHeld()
    }
    private func clearHeld() {
        armed = false
        discardComposition()
        string=""
        modifiers.removeAll()
        forwarded.removeAll()
        wheel = 0
        horizontal = 0
        needsDisplay = true
    }
    func stop() {
        timer?.invalidate()
        timer = nil
        if claim != nil { relinquish() } else { output?("endInput","") }
        clearHeld()
        token=""
        claim=nil
        release=nil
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
    @objc private func lostFocus() { if armed { relinquish() } }
    override func resignFirstResponder() -> Bool {
        if armed { relinquish() }
        return true
    }
    override func mouseExited(with event: NSEvent) { if armed { relinquish() } }
    private func emit(_ value:String) { output?("input",value) }
    private func position(_ e:NSEvent) -> Bool {
        guard armed else { return false }
        let p = convert(e.locationInWindow,from:nil)
        guard window?.isKeyWindow == true, window?.firstResponder === self,
              !secureInput, visibleRect.contains(p) else { relinquish(); return false }
        let a = pictureArea ?? CGRect(x:0,y:0,width:1,height:1)
        let x = min(65535,max(0,Int(65535*(a.minX+a.width*p.x/bounds.width))))
        let y = min(65535,max(0,Int(65535*(a.minY+a.height*p.y/bounds.height))))
        emit("move,\(x),\(y)")
        return true
    }
    private func press(_ e:NSEvent,button:Int) {
        if !armed {
            guard !secureInput, output != nil, window?.isKeyWindow==true,
                  visibleRect.contains(convert(e.locationInWindow,from:nil)),
                  window?.makeFirstResponder(self) == true else { return }
            if let claim {
                guard claim() else { return }
                emit("enter,0,0")
            } else if button != 1 { return }
            armed = true
            needsDisplay = true
            if claim==nil { _ = position(e); return }
        }
        if position(e) { emit("button,\(button),1") }
    }
    override func mouseDown(with e:NSEvent) {
        if panEnabled && e.modifierFlags.contains(.option) {
            if armed {relinquish()}
            panOrigin=e.locationInWindow
            return
        }
        panOrigin=nil
        press(e,button:1)
    }
    override func mouseUp(with e:NSEvent) { if panOrigin != nil {panOrigin=nil;return}; if position(e) { emit("button,1,0") } }
    override func rightMouseDown(with e:NSEvent) { press(e,button:2) }
    override func rightMouseUp(with e:NSEvent) { if position(e) { emit("button,2,0") } }
    override func mouseMoved(with e:NSEvent) { _ = position(e) }
    override func mouseDragged(with e:NSEvent) {
        guard let start=panOrigin else {_ = position(e);return}
        let end=e.locationInWindow
        panOrigin=end
        guard let scroll=enclosingScrollView else {return}
        let clip=scroll.contentView
        var rect=clip.bounds
        rect.origin.x-=end.x-start.x
        rect.origin.y+=(clip.isFlipped ? 1:-1)*(end.y-start.y)
        clip.scroll(to:clip.constrainBoundsRect(rect).origin)
        scroll.reflectScrolledClipView(clip)
    }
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
    private var ownsKeyboard:Bool {
        guard armed else { return false }
        guard window?.isKeyWindow==true,window?.firstResponder===self,!secureInput else { relinquish();return false }
        return true
    }
    override func flagsChanged(with e:NSEvent) {
        guard ownsKeyboard else { return }
        if pictureArea != nil {return}
        for (key,down) in mapping.states(CGEventFlags(rawValue:UInt64(e.modifierFlags.rawValue))) {
            if down == modifiers.contains(key) { continue }
            if down { modifiers.insert(key) } else { modifiers.remove(key) }
            emit("key,\(key),\(down ? 1 : 0)")
        }
    }
    override func performKeyEquivalent(with e:NSEvent) -> Bool {
        guard ownsKeyboard, e.modifierFlags.contains(.command),
              let key = Self.key(e.keyCode,extended:extended) else { return super.performKeyEquivalent(with:e) }
        if pictureArea != nil {
            guard !e.modifierFlags.contains(.option),[65,67,86,88,89,90,70,83].contains(key) else {return false}
            // A composition belongs to the local IME. Never forward editing chords mid-candidate.
            if !hasMarkedText(){chord(key,e.modifierFlags)}
            return true
        }
        guard mapping.windowsKey, forwarded[e.keyCode] == nil else { return true }
        flagsChanged(with:e)
        emit("key,\(key),1")
        emit("key,\(key),0")
        return true
    }
    private func chord(_ key:Int,_ flags:NSEvent.ModifierFlags){
        var mods=[Int]()
        if macPicture && flags.contains(.command) {mods.append(91)}
        else if !flags.intersection([.command,.control]).isEmpty {mods.append(17)}
        if flags.contains(.shift) {mods.append(16)}
        for m in mods {emit("key,\(m),1")}
        emit("key,\(key),1");emit("key,\(key),0")
        for m in mods.reversed(){emit("key,\(m),0")}
    }
    // NSTextView can call insertText while installing or discarding marked text.
    // Only a top-level commit may leave the Mac.
    private var editingCandidate=false
    override func setMarkedText(_ value:Any,selectedRange:NSRange,replacementRange:NSRange){
        guard pictureArea != nil,ownsKeyboard else {return}
        let previous=editingCandidate
        editingCandidate=true
        defer {editingCandidate=previous}
        super.setMarkedText(value,selectedRange:selectedRange,replacementRange:replacementRange)
    }
    private func discardComposition(){
        guard hasMarkedText() else {return}
        let previous=editingCandidate
        editingCandidate=true
        defer {editingCandidate=previous}
        inputContext?.discardMarkedText()
        unmarkText()
        string=""
    }
    override func insertText(_ value:Any,replacementRange:NSRange){
        if editingCandidate {super.insertText(value,replacementRange:replacementRange);return}
        guard pictureArea != nil,ownsKeyboard else {return}
        let text=(value as? NSAttributedString)?.string ?? (value as? String ?? "")
        editingCandidate=true
        if hasMarkedText(){unmarkText()}
        string=""
        editingCandidate=false
        for scalar in text.unicodeScalars where scalar.value>=32 && scalar.value != 127 {
            emit("unicode,\(scalar.value),0")
        }
    }
    override func keyDown(with e:NSEvent) {
        if pictureArea != nil && ownsKeyboard {
            if e.keyCode==53 {
                if hasMarkedText(){discardComposition()}
                else {relinquish()}
                return
            }
            if e.modifierFlags.contains(.command){_ = performKeyEquivalent(with:e);return}
            if !hasMarkedText(),let key=Self.key(e.keyCode,extended:extended),
               e.modifierFlags.contains(.control) || [8,9,13,33,34,35,36,37,38,39,40,46].contains(key) || (112...123).contains(key) {
                chord(key,e.modifierFlags)
            } else {interpretKeyEvents([e])}
            return
        }
        if e.keyCode == 53 { relinquish(); return }
        guard ownsKeyboard, mapping.windowsKey || !e.modifierFlags.contains(.command),
              let key = Self.key(e.keyCode,extended:extended) else { return }
        forwarded[e.keyCode] = key
        emit("key,\(key),1")
    }
    override func keyUp(with e:NSEvent) {
        guard ownsKeyboard, let key = forwarded.removeValue(forKey:e.keyCode) else { return }
        emit("key,\(key),0")
    }
}
