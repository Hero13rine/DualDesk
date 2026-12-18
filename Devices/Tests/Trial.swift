import AppKit
import SwiftUI

// Exercise AppKit handlers without stealing keyboard focus from the user.
final class SyntheticWindow: NSWindow {
    override var isKeyWindow: Bool { true }
}

@main struct Trial {
    @MainActor static func inputTrial() {
        let bounds = NSRect(x:0,y:0,width:400,height:200)
        let w = SyntheticWindow(contentRect:bounds,styleMask:.titled,backing:.buffered,defer:false)
        w.isReleasedWhenClosed = false
        let pad = ControlSurface(frame:bounds)
        w.contentView = pad
        var commands = [String]()
        func click(_ x:CGFloat) -> NSEvent {
            NSEvent.mouseEvent(with:.leftMouseDown,location:.init(x:x,y:100),modifierFlags:[],timestamp:0,
                               windowNumber:w.windowNumber,context:nil,eventNumber:0,clickCount:1,pressure:1)!
        }
        func key(_ code:UInt16) -> NSEvent {
            NSEvent.keyEvent(with:.keyDown,location:.zero,modifierFlags:[],timestamp:0,windowNumber:w.windowNumber,
                             context:nil,characters:"",charactersIgnoringModifiers:"",isARepeat:false,keyCode:code)!
        }
        for reason in 0...2 {
            commands = []
            pad.bind(String(reason)) { commands.append($0 + $1) }
            pad.keyDown(with:key(0))
            pad.mouseDown(with:click(200))
            precondition(commands == ["inputmove,32767,32767"])
            pad.mouseDown(with:click(200))
            pad.keyDown(with:key(0))
            precondition(commands.suffix(2) == ["inputbutton,1,1","inputkey,65,1"])
            if reason == 0 { pad.keyDown(with:key(53)) }
            if reason == 1 { pad.mouseDragged(with:click(-1)) }
            if reason == 2 { NotificationCenter.default.post(name:NSWindow.didResignKeyNotification,object:w) }
            pad.keyDown(with:key(0))
            precondition(commands.last == "endInput" && commands.count == 5)
        }
        func commandEvent(_ type:NSEvent.EventType, _ code:UInt16) -> NSEvent {
            NSEvent.keyEvent(with:type,location:.zero,modifierFlags:.command,timestamp:0,windowNumber:w.windowNumber,
                             context:nil,characters:"",charactersIgnoringModifiers:"",isARepeat:false,keyCode:code)!
        }
        pad.bind("legacy") { commands.append($0 + $1) }
        pad.mouseDown(with:click(200))
        commands = []
        pad.keyDown(with:key(0))
        pad.keyUp(with:commandEvent(.keyUp,0))
        pad.keyDown(with:commandEvent(.keyDown,9))
        pad.keyUp(with:key(9))
        precondition(commands == ["inputkey,65,1","inputkey,65,0"], "legacy key release mismatch")
        pad.stop()
        pad.bind("modern") { commands.append($0 + $1) }
        pad.mapping = ShortcutMapping(windowsKey:true)
        pad.mouseDown(with:click(200))
        commands = []
        precondition(pad.performKeyEquivalent(with:commandEvent(.keyDown,9)))
        pad.keyUp(with:commandEvent(.keyUp,9))
        pad.flagsChanged(with:key(55))
        precondition(commands == ["inputkey,91,1","inputkey,86,1","inputkey,86,0","inputkey,91,0"])
        pad.stop()
        print("PASS legacy release across Command changes and exactly one control-pad Win+V")
        w.close()
        print("PASS AppKit control pad gating, coordinates, Esc, drag outside and focus loss")
    }

    @MainActor static func main() throws {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        inputTrial()
        var hides = [Bool](), settings = [Bool]()
        var firstShow = true
        var associations = [Bool]()
        let cursor = LocalCursor(change:{ _, hide in
            hides.append(hide)
            if !hide && firstShow { firstShow = false; return .failure }
            return .success
        },configure:{ settings.append($0); return true },associate:{
            associations.append($0)
            return associations.count == 2 ? .failure : .success
        })
        cursor.hide()
        cursor.hide()
        cursor.restore()
        cursor.restore()
        cursor.restore()
        precondition(hides == [true,false,false] && settings == [true,false])
        precondition(associations == [false,true,true])
        let fallback = LocalCursor(change:{ _,hide in hides.append(hide); return .failure },configure:{ _ in false })
        fallback.hide()
        fallback.restore()
        precondition(hides == [true,false,false,true])
        print("PASS background cursor visibility balance, retry and unavailable API fallback")
        let local = CGRect(x:-800,y:-100,width:800,height:600)
        let remote = CGSize(width:1080,height:1920)
        for edge in ScreenEdge.allCases {
            let horizontal = edge.horizontal
            let axis = edge.sign * edge.boundary(local)
            let p = horizontal ? CGPoint(x:axis,y:local.midY) : CGPoint(x:local.midX,y:axis)
            let outward = horizontal ? CGPoint(x:edge.sign,y:0) : CGPoint(x:0,y:edge.sign)
            let inward = CGPoint(x:-4*outward.x,y:-4*outward.y)
            precondition(edge.entrance(p,inward,displays:[local],remote:remote) == nil)
            var route = edge.entrance(p,outward,displays:[local],remote:remote)!
            precondition(route.fraction == 0.5 && route.position.contains("32768"))
            precondition(!route.move(inward,dragging:true))
            precondition(route.move(inward,dragging:false) && local.contains(route.landing))
            precondition(edge.entrance(route.landing,outward,displays:[local],remote:remote) == nil)
            precondition(route.move(CGPoint(x:inward.x*10,y:inward.y*10),dragging:false))
            precondition(route.inset == 12 && local.contains(route.landing))
        }
        precondition(ScreenEdge.right.entrance(CGPoint(x:0,y:200),CGPoint(x:1,y:0),
            displays:[local,local.offsetBy(dx:800,dy:0)],remote:remote) == nil)
        print("PASS four edges, negative origins, internal seam, drag guard and return inset")
        let origin = ReturnOrigin(point:CGPoint(x:2036,y:500),time:10_000_000)
        let sample = CGEvent(source:nil)!
        sample.type = .mouseMoved
        for (i, x) in [1279,1277].enumerated() {
            sample.location = CGPoint(x:x,y:331-i)
            sample.timestamp = 9_000_000 + UInt64(i)*1_000_000
            precondition(!origin.accept(sample))
        }
        sample.location = CGPoint(x:2030,y:497)
        sample.timestamp = 11_000_000
        sample.setIntegerValueField(.mouseEventDeltaX,value:752)
        sample.setIntegerValueField(.mouseEventDeltaY,value:166)
        precondition(origin.accept(sample))
        precondition(sample.getIntegerValueField(.mouseEventDeltaX) == -6)
        precondition(sample.getIntegerValueField(.mouseEventDeltaY) == -3)
        sample.timestamp = 100_000_000
        sample.setIntegerValueField(.mouseEventDeltaX,value:-45)
        precondition(origin.accept(sample) && sample.getIntegerValueField(.mouseEventDeltaX) == -45)
        print("PASS stale pre-warp moves, first fresh delta and delayed motion")
        let edgeControl = EdgeControl()
        var transcript: [String] = []
        edgeControl.send = { action,value,_ in transcript.append(action == "input" ? value : action) }
        let event = CGEvent(source:nil)!
        event.flags = []
        event.location = CGPoint(x:-1,y:200)
        func replay(_ type:CGEventType, _ dx:Int64 = 0) -> Bool {
            event.type = type
            event.setIntegerValueField(.mouseEventDeltaX,value:dx)
            event.setIntegerValueField(.mouseEventDeltaY,value:0)
            return edgeControl.replay(type,event,display:local,remote:remote)
        }
        event.flags = .maskCommand
        precondition(!replay(.flagsChanged) && !replay(.mouseMoved,1) && !replay(.keyDown))
        event.flags = []
        precondition(!replay(.flagsChanged) && !replay(.keyDown) && transcript.isEmpty)
        precondition(replay(.mouseMoved,1) && transcript.first == "enter,0,0")
        event.type = .keyDown
        event.setIntegerValueField(.keyboardEventKeycode,value:0)
        precondition(replay(.keyDown) && transcript.last == "key,65,1")
        precondition(replay(.keyUp) && transcript.last == "key,65,0")
        precondition(ControlSurface.key(122,extended:false) == nil)
        for (code,vk) in [(49,32),(24,187),(30,221),(115,36),(116,33),(119,35),(121,34),(122,112),(111,123),(82,96),(76,13)] {
            event.setIntegerValueField(.keyboardEventKeycode,value:Int64(code))
            precondition(replay(.keyDown) && transcript.last == "key,\(vk),1")
            precondition(replay(.keyUp) && transcript.last == "key,\(vk),0")
        }
        for flag in [CGEventFlags.maskCommand,.maskControl] {
            event.flags = flag
            precondition(replay(.flagsChanged))
            event.setIntegerValueField(.keyboardEventKeycode,value:8)
            precondition(replay(.keyDown) && replay(.keyUp))
            event.flags = []
            precondition(replay(.flagsChanged))
            let vk = flag == .maskCommand ? 91 : 17
            precondition(transcript.suffix(4) == ["key,\(vk),1","key,67,1","key,67,0","key,\(vk),0"])
        }
        // Original 32 presses from the Windows window trial plus Win+V.
        let start = transcript.count
        func tapKey(_ code:Int64) {
            event.setIntegerValueField(.keyboardEventKeycode,value:code)
            precondition(replay(.keyDown) && replay(.keyUp))
        }
        for code:Int64 in [0,49,24,27,33,30,42,41,39,43,47,44,50,123,124,126,125,115,119,116,121,117,120,53] {
            tapKey(code)
        }
        let shortcuts:[(CGEventFlags,Int64)] = [(.maskShift,18),(.maskAlternate,0),(.maskControl,9),
                                                (.maskControl,8),(.maskCommand,9)]
        for (flag,code) in shortcuts {
            event.flags = flag
            precondition(replay(.flagsChanged))
            tapKey(code)
            event.flags = []
            precondition(replay(.flagsChanged))
        }
        var expected = [String]()
        for key in [65,32,187,189,219,221,220,186,222,188,190,191,192,37,39,38,40,36,35,33,34,46,113,27] {
            expected += ["key,\(key),1","key,\(key),0"]
        }
        for (modifier,key) in [(16,49),(18,65),(17,86),(17,67),(91,86)] {
            expected += ["key,\(modifier),1","key,\(key),1","key,\(key),0","key,\(modifier),0"]
        }
        precondition(transcript.dropFirst(start).elementsEqual(expected))
        print("PASS edge replay including Win+V, 34 downs and 34 ups in exact order")
        func pressed(_ mode:ShortcutMapping,_ flags:CGEventFlags) -> [Int] {
            mode.states(flags).filter { $0.1 }.map { $0.0 }
        }
        precondition(pressed(ShortcutMapping(),.maskCommand).isEmpty)
        precondition(pressed(ShortcutMapping(windowsKey:true),[.maskControl,.maskCommand]) == [17,91])
        event.type = .scrollWheel
        event.setIntegerValueField(.scrollWheelEventDeltaAxis1,value:-1)
        event.setIntegerValueField(.scrollWheelEventDeltaAxis2,value:-1)
        precondition(edgeControl.replay(.scrollWheel,event,display:local,remote:remote))
        precondition(transcript.suffix(2) == ["wheel,-120,0","horizontal,120,0"])
        print("PASS extended keys, legacy gating, Command/Ctrl+C and two-axis wheel")
        event.flags = .maskCommand
        precondition(replay(.flagsChanged) && transcript.last == "key,91,1")
        event.setIntegerValueField(.keyboardEventKeycode,value:9)
        precondition(replay(.keyDown) && replay(.mouseMoved,-10))
        event.flags = []
        precondition(replay(.flagsChanged) && replay(.mouseMoved,-10))
        precondition(replay(.keyUp) && transcript.last == "key,86,0")
        precondition(!transcript.contains("leave,0,0"))
        print("PASS native Mac shortcut untouched and held Windows shortcut cannot cross back")
        precondition(replay(.leftMouseDown) && replay(.leftMouseDragged,-10) && transcript.last!.hasPrefix("move,"))
        precondition(replay(.leftMouseUp) && !replay(.mouseMoved,-1) && transcript.last == "leave,0,0")
        precondition(event.location == CGPoint(x:-12,y:200))
        precondition(event.getIntegerValueField(.mouseEventDeltaX) == 0)
        print("PASS original return event delivered at fixed inset without remote delta")
        event.location = CGPoint(x:-1,y:200)
        precondition(!replay(.keyDown) && replay(.mouseMoved,1))
        event.type = .keyDown
        event.setIntegerValueField(.keyboardEventKeycode,value:53)
        precondition(replay(.keyDown) && transcript.last == "key,27,1")
        precondition(replay(.keyUp) && transcript.last == "key,27,0")
        event.flags = [.maskControl,.maskAlternate]
        precondition(replay(.keyDown) && transcript.last == "endInput")
        event.flags = []
        for reason in [CGEventType.tapDisabledByTimeout,.tapDisabledByUserInput] {
            precondition(replay(.mouseMoved,1))
            let oldCount = transcript.count
            precondition(!edgeControl.replay(reason,event,display:local,remote:remote))
            precondition(transcript.count == oldCount + 1 && transcript.last == "endInput")
        }
        print("PASS active tap interruption releases control")
        print("PASS isolated Quartz replay, key gating, drag, leave, re-entry and Escape")
        let rect = NSRect(x: 80, y: 100, width: 880, height: 630)
        let window = NSWindow(contentRect: rect, styleMask: [.titled, .resizable], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        let editor = NSTextView(frame: rect)
        window.contentView = editor
        editor.string = "未保存 · Synthetic"
        window.orderFrontRegardless()
        let original = window.frame
        var held = Set<String>()
        var releases = 0
        func release() { releases += held.count; held.removeAll() }
        for ready in [false, true] {
            held = ["mouse1","shift"]
            if ready { window.orderOut(nil) }
            precondition(window.isVisible != ready)
            release()
            release()
            window.setFrame(original, display: true)
            window.orderFrontRegardless()
            precondition(window.isVisible && window.frame == original && editor.string == "未保存 · Synthetic")
        }
        precondition(releases == 4 && held.isEmpty)
        print("PASS synthetic AppKit cancel / hide / restore, simulated release once")
        let board = NSPasteboard.withUniqueName()
        defer { board.releaseGlobally() }
        func place(_ value:String) {
            board.clearContents()
            board.setString(value,forType:.string)
        }
        let bridge = PasteboardBridge(board)
        var outgoing: [Data] = []
        var skipped = 0
        bridge.publish = { _,_,data in
            if let data { outgoing.append(data) } else { skipped += 1 }
        }
        place("before")
        bridge.update(["发送文本":"one","接收文本":"two","发送图片":"three","接收图片":"four"])
        bridge.poll()
        precondition(outgoing.isEmpty)
        for _ in 1...2 { place("合成 🐈"); bridge.poll() }
        precondition(outgoing == Array(repeating:Data("合成 🐈".utf8),count:2))
        bridge.receive(Incoming(Direction:"接收文本",Session:"two",Data:Data()))
        bridge.receive(Incoming(Direction:"接收文本",Session:"two",Data:Data("remote".utf8)))
        bridge.poll()
        precondition(board.string(forType:.string) == "remote" && outgoing.count == 2)
        place("newer")
        bridge.receive(Incoming(Direction:"接收文本",Session:"two",Data:Data()))
        bridge.receive(Incoming(Direction:"接收文本",Session:"two",Data:Data("late".utf8)))
        precondition(board.string(forType:.string) == "newer" && outgoing.count == 3)
        let secret = NSPasteboardItem()
        secret.setString("synthetic",forType:.string)
        secret.setString("",forType:.init("org.nspasteboard.ConcealedType"))
        board.clearContents()
        board.writeObjects([secret])
        bridge.poll()
        precondition(skipped == 1 && outgoing.count == 3)
        let pixel = NSBitmapImageRep(bitmapDataPlanes:nil,pixelsWide:3,pixelsHigh:2,bitsPerSample:8,
            samplesPerPixel:4,hasAlpha:true,isPlanar:false,colorSpaceName:.deviceRGB,bytesPerRow:0,bitsPerPixel:0)!
        for x in 0..<3 { for y in 0..<2 { pixel.setColor(NSColor(deviceRed:0,green:0,blue:1,alpha:1),atX:x,y:y) } }
        let testImage = pixel.representation(using:.png,properties:[:])!
        board.clearContents()
        board.setData(testImage,forType:.png)
        bridge.poll()
        precondition(outgoing.count == 4)
        bridge.receive(Incoming(Direction:"接收图片",Session:"four",Data:Data()))
        bridge.receive(Incoming(Direction:"接收图片",Session:"four",Data:outgoing.last!))
        bridge.poll()
        precondition(outgoing.count == 4 && NSBitmapImageRep(data:board.data(forType:.png)!)?.pixelsWide == 3)
        bridge.update(["接收图片":"four"])
        bridge.receive(Incoming(Direction:"接收图片",Session:"four",Data:Data()))
        place("local-during-receive")
        bridge.receive(Incoming(Direction:"接收图片",Session:"four",Data:testImage))
        precondition(board.string(forType:.string) == "local-during-receive")
        bridge.update(["发送文本":"test"])
        let browser = NSPasteboardItem()
        browser.setString("browser",forType:.string)
        for name in ["dev.example.unknown-editor-data","public.html","org.chromium.internal.source-rfh-token","org.chromium.source-url"] {
            browser.setString("ignored",forType:.init(name))
        }
        board.clearContents()
        board.writeObjects([browser])
        bridge.poll()
        precondition(outgoing.removeLast() == Data("browser".utf8))
        let mixed = NSPasteboardItem()
        mixed.setData(testImage,forType:.png)
        mixed.setString("portable",forType:.string)
        mixed.setString("private",forType:.init("com.example.editor"))
        board.clearContents()
        board.writeObjects([mixed])
        bridge.poll()
        precondition(outgoing.removeLast() == Data("portable".utf8))
        bridge.update(["发送图片":"image"])
        let dual = NSPasteboardItem()
        dual.setData(Data([0]),forType:.png)
        dual.setData(pixel.tiffRepresentation!,forType:.tiff)
        dual.setString("private",forType:.init("dev.app.extension"))
        board.clearContents()
        board.writeObjects([dual])
        bridge.poll()
        precondition(NSBitmapImageRep(data:outgoing.removeLast())?.pixelsWide == 3)
        bridge.update(["发送文本":"text"])
        for type in ["public.file-url","org.nspasteboard.TransientType","com.example.password"] {
            let entry = NSPasteboardItem()
            entry.setString("never send",forType:.string)
            entry.setString("file:///synthetic",forType:.init(type))
            board.clearContents()
            board.writeObjects([entry])
            bridge.poll()
        }
        precondition(skipped == 4 && outgoing.count == 4)
        print("PASS editor metadata, mixed text, invalid PNG to TIFF fallback, file and private markers")
        bridge.update([:])
        place("after")
        bridge.poll()
        precondition(outgoing.count == 4)
        print("PASS isolated pasteboard text, PNG, repeat, concealment, late arrival, echo and stop")
        let store = Store(trial: URL(fileURLWithPath: CommandLine.arguments[1]))
        func waitFor(line: Int = #line, _ check: () -> Bool) {
            let deadline = Date().addingTimeInterval(15)
            while !check() && !store.error && Date() < deadline {
                RunLoop.current.run(until: Date().addingTimeInterval(0.05))
            }
            precondition(check(), "Missing helper response at line \(line)")
        }
        waitFor { store.data?.Name == "Trial" }
        store.send("add")
        waitFor { (store.data?.Remaining ?? 0) > 0 }
        store.send("cancel")
        waitFor { store.data?.Remaining == 0 }
        try store.input.fileHandleForWriting.close()
        store.helper.waitUntilExit()
        precondition(store.helper.terminationStatus == 0)
        print("PASS Swift UI to .NET helper startup, add, cancel and clean exit")
        for page in 0...3 {
            let dark = page == 1
            let connected = page >= 2
            let peer = Peer(Id:"FEDCBA987654",Name:"Desktop",Address:"192.0.2.22",Alias:"",Grants:["接收文本","发送文本","发送键鼠输入"])
            let data = StateData(Name:"Notebook", Id:"0123456789ABCDEF", Addresses:["192.0.2.15"],
                Status: connected ? "剪贴板已启用，仅同步新复制的内容" : dark ? "请在两端核对全部字符，一致后分别确认" : "选择添加设备，在两台电脑上打开添加页",
                Online:connected ? peer.Id : "", Remaining:dark ? 75 : 0, Candidates:[], Code: dark ? "A0BCDE1234" : "",
                Pending:"Desktop · 1234567890", Ticket:"", Selected:"", Peers:connected ? [peer] : [], Features:["文本","图片","文件","音频","窗口画面","屏幕画面","键鼠输入","显示交接"],
                Clipboard:connected,Wanted:connected ? ["接收文本"] : [],Sharing:connected ? ["接收文本":"test"] : [:], InputAvailable:connected, ExtendedInput:connected, WindowsKey:connected, InputWanted:connected, InputSession:connected ? "sample" : "",Edge:page == 3 ? "right" : "")
            let view = NSHostingView(rootView: Home(store:store, d:data).background(Color(nsColor:.windowBackgroundColor)).environment(\.colorScheme,dark ? .dark : .light))
            window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            window.contentView = view
            window.setContentSize(rect.size)
            RunLoop.current.run(until: Date().addingTimeInterval(0.6))
            let bitmap = view.bitmapImageRepForCachingDisplay(in:view.bounds)!
            view.cacheDisplay(in:view.bounds, to:bitmap)
            try bitmap.representation(using:.png, properties:[:])!.write(to:URL(fileURLWithPath:page == 3 ? "build/devices-edge.png" : connected ? "build/devices-clipboard.png" : "build/devices-\(dark).png"))
        }
        window.close()
    }
}
