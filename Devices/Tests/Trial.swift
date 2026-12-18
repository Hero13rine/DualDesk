import AppKit
import SwiftUI

@main struct Trial {
    @MainActor static func main() throws {
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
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
        for page in 0...2 {
            let dark = page == 1
            let connected = page == 2
            let peer = Peer(Id:"FEDCBA987654",Name:"Desktop",Address:"192.0.2.22",Alias:"",Grants:["接收文本","发送文本"])
            let data = StateData(Name:"Notebook", Id:"0123456789ABCDEF", Addresses:["192.0.2.15"],
                Status: connected ? "剪贴板已启用，仅同步新复制的内容" : dark ? "请在两端核对全部字符，一致后分别确认" : "选择添加设备，在两台电脑上打开添加页",
                Online:connected ? peer.Id : "", Remaining:dark ? 75 : 0, Candidates:[], Code: dark ? "A0BCDE1234" : "",
                Pending:"Desktop · 1234567890", Ticket:"", Selected:"", Peers:connected ? [peer] : [], Features:["文本","图片","文件","音频","窗口画面","屏幕画面","键鼠输入","显示交接"],
                Clipboard:connected,Wanted:connected ? ["接收文本"] : [],Sharing:connected ? ["接收文本":"test"] : [:])
            let view = NSHostingView(rootView: Home(store:store, d:data).background(Color(nsColor:.windowBackgroundColor)).environment(\.colorScheme,dark ? .dark : .light))
            window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            window.contentView = view
            window.setContentSize(rect.size)
            RunLoop.current.run(until: Date().addingTimeInterval(0.6))
            let bitmap = view.bitmapImageRepForCachingDisplay(in:view.bounds)!
            view.cacheDisplay(in:view.bounds, to:bitmap)
            try bitmap.representation(using:.png, properties:[:])!.write(to:URL(fileURLWithPath:connected ? "build/devices-clipboard.png" : "build/devices-\(dark).png"))
        }
        window.close()
    }
}
