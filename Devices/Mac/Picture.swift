import SwiftUI
import AppKit

struct PictureState: Decodable {
    let Token:String
    let Screen:MonitorRect
    let Live:Bool
    var FromMac:Bool?
    var Sending:Bool?
}

struct PicturePacket: Decodable {
    let PictureToken:String
    let Bytes:Data
}

struct PictureDecoder {
    private var token=""
    private var decoder=FrameDecoder()
    mutating func decode(_ frame:PicturePacket) -> CGImage? {
        if frame.PictureToken != token {
            decoder=FrameDecoder()
            token=frame.PictureToken
        }
        guard frame.Bytes.starts(with:"DDH1".utf8) || frame.Bytes.starts(with:[0xff,0xd8,0xff]) else { return nil }
        return decoder.decode(frame.Bytes)
    }
}

struct PicturePicker:View {
    @ObservedObject var store:Store
    let d:StateData
    var body:some View {
        HStack {
            Label("画中画",systemImage:"pip").font(.headline)
            Spacer()
            let actions=(d.ScreenMenu ?? []).filter{["dual","wide","takeDisplay"].contains($0.Kind ?? "") && !$0.Key.isEmpty}
            if !actions.isEmpty && d.Hardware?.Token.isEmpty != false {
                Menu("显示器交接") {
                    ForEach(actions,id:\.Key) { item in
                        Button(item.Title){store.send("screenShortcut",item.Key,d.Online)}
                    }
                }.fixedSize()
            }
            if let p=d.Picture,p.Sending==true {
                let number=(d.Monitors.firstIndex(of:p.Screen) ?? -1)+1
                Text((p.Live ? "正在共享":"请求查看")+" · 屏幕 "+String(number))
                Toggle("只看",isOn:Binding(get:{d.ViewOnly==true},set:{store.send("viewOnly",$0 ? "on":"off")})).toggleStyle(.checkbox)
                if let notice=d.PictureWarning,!notice.isEmpty { Text(notice).font(.caption).foregroundStyle(.orange) }
                if !p.Live {Button("允许并记住") {store.send("showScreen",p.Token,d.Online)}}
                Button(p.Live ? "停止共享":"拒绝"){store.send("closePicture",p.Token,d.Online)}
            } else if let p=d.Picture {
                Text(p.Live ? "正在查看屏幕 \((d.Board?.Target.firstIndex(of:p.Screen) ?? -1)+1)" : "正在连接画面").foregroundStyle(.secondary)
                if p.Live { Button("显示浮窗") { store.viewer.show() } }
                Button(p.Live ? "停止":"取消") { store.send("closePicture",p.Token,d.Online) }
            } else if d.CanPicture==true, let screens=d.Board?.Target {
                Menu(d.SamePlatform==true ? "选择 Mac 屏幕":"选择 Windows 屏幕") {
                    ForEach(screens.indices,id:\.self) { i in
                        let m=screens[i]
                        Button("屏幕 \(i+1) · \(m.W) × \(m.H)") { store.send("watch",m.Key,d.Online) }
                            .disabled(m.W>4096 || m.H>4096 || d.SamePlatform != true && m.H%4 != 0)
                    }
                }.fixedSize()
            } else {
                Text("需要两端支持画中画且有可用屏幕").foregroundStyle(.secondary)
            }
        }.padding(12).background(.quaternary,in:RoundedRectangle(cornerRadius:10))
    }
}

// Decode arrivals only. Includes waiting for changes on a static screen.
struct FrameTiming {
    private(set) var count=0
    private var intervals=[Double]()
    private var first:Double?
    private var last:Double?
    mutating func record(_ time:Double) {
        guard count<300,time.isFinite else {return}
        if let last {
            guard time>=last else {return}
            intervals.append((time-last)*1000)
        } else {first=time}
        last=time
        count+=1
    }
    var p95:Double? {
        guard !intervals.isEmpty else {return nil}
        return intervals.sorted()[(95*intervals.count+99)/100-1]
    }
    var longest:Double? {intervals.max()}
    var fps:Double? {
        guard let first,let last,last>first else {return nil}
        return Double(count-1)/(last-first)
    }
    var summary:String {
        guard let fps,let p95,let longest else {return "有效帧间隔不足"}
        return String(format:"%.1f FPS · 帧间隔 P95 %.0f 毫秒 · 最长 %.0f 毫秒",fps,p95,longest)
    }
}

final class PictureViewer:NSObject,ObservableObject,NSWindowDelegate {
    @Published var rate="等待首帧"
    private var ticks:Timer?
    private var frames=0
    private var measurement=FrameTiming()
    private var measured:Int {measurement.count}
    private var started=0.0,last=0.0,interval=0.0
    private var now:Double {ProcessInfo.processInfo.systemUptime}
    func measure(){
        guard !token.isEmpty else {return}
        measurement=FrameTiming()
        started=now
        store?.displayNotice="正在测量 300 帧，请在所选屏幕移动窗口"
    }
    private func finishMeasure(){
        guard started>0 else {return}
        let elapsed=max(0.001,now-started)
        let result=String(format:"%@ · %d/300 帧 · %.1f 秒 · ",measured==300 ? "完成":"中断",measured,elapsed)+measurement.summary
        store?.displayNotice=result+(ScreenReport.record(result) ? "":" · 写入失败")
        started=0
    }
    private func resetStats(){
        finishMeasure()
        ticks?.invalidate()
        ticks=nil
        frames=0
        rate="等待首帧"
    }
    private func tick(){
        let time=now
        rate=time-last>2 ? (image==nil ? "未收到画面":"静止或等待更新") :
            String(format:"%.1f FPS",Double(frames)/max(0.001,time-interval))
        if started>0 {
            rate+=" · \(measured)/300"
            if time-started>=90 {finishMeasure()}
        }
        frames=0
        interval=time
    }
    @Published var image:CGImage?
    @Published var pinned=true
    @Published var zoom:CGFloat=1
    private var window:NSWindow?
    private var token=""
    private weak var store:Store?
    func show() { window?.makeKeyAndOrderFront(nil) }
    func pin(_ on:Bool) { window?.level=on ? .floating : .normal }
    func close() {
        guard window != nil || !token.isEmpty else {return}
        resetStats()
        window?.delegate=nil
        window?.close()
        window=nil
        image=nil
        token=""
    }
    func windowWillClose(_ notification:Notification) {
        resetStats()
        if let store, let d=store.data, d.Picture?.Token==token {
            store.send("closePicture",token,d.Online)
        }
        window=nil
        image=nil
        token=""
    }
    func update(_ d:StateData,_ store:Store) {
        guard let p=d.Picture,p.Live,p.Sending != true else { close(); return }
        if token==p.Token { return }
        close()
        self.store=store
        token=p.Token
        interval=now
        last=interval
        ticks=Timer.scheduledTimer(withTimeInterval:1,repeats:true){[weak self] _ in self?.tick()}
        let w=NSWindow(contentRect:NSRect(x:0,y:0,width:720,height:470),
            styleMask:[.titled,.closable,.resizable,.miniaturizable],backing:.buffered,defer:false)
        w.isReleasedWhenClosed=false
        w.title="\(d.deviceTitle) · 屏幕 \((d.Board?.Target.firstIndex(of:p.Screen) ?? -1)+1) · \(p.Screen.W) × \(p.Screen.H)"
        w.delegate=self
        w.contentView=NSHostingView(rootView:PictureCanvas(store:store,viewer:self))
        w.contentMinSize=NSSize(width:440,height:220)
        w.setContentSize(NSSize(width:720,height:470))
        w.acceptsMouseMovedEvents=true
        w.center()
        window=w
        pinned=true
        zoom=1
        pin(true)
        show()
    }
    func receive(_ frame:CGImage?,_ id:String,_ store:Store) {
        guard id==token, let d=store.data, let p=d.Picture,p.Token==id else { return }
        guard let frame,frame.width==p.Screen.W,frame.height==p.Screen.H else {
            store.displayNotice="画面解码异常，请重新选择屏幕"
            store.send("closePicture",id,d.Online)
            return
        }
        last=now
        frames+=1
        if started>0 {measurement.record(last);if measured==300 {finishMeasure()}}
        image=frame
        store.send("displayed",id,d.Online)
    }
}

struct PictureCanvas:View {
    @ObservedObject var store:Store
    @ObservedObject var viewer:PictureViewer
    var body:some View {
        if let d=store.data,let p=d.Picture,let board=d.Board {
            VStack(spacing:0) {
                HStack {
                    if d.PictureAllowed != true {
                        Text(d.ExternalInput==true ? "Deskflow 正在运行 · 画中画只看" : d.PeerViewOnly==true ? "另一台电脑当前限制为只看":d.ViewOnly==true ? "只看 · 边缘跨屏不变":"只看 · 操作需更新两端")
                    } else if d.Shared==true {
                        if d.OnMac==true {
                            Text("另一台电脑正在控制本机，返回后可点击画面")
                        } else if d.Across==true {
                            Text("正在操作画面 · 移出或按 Esc 返回")
                        } else {
                            Text("点击画面直接操作 · 移出或按 Esc 恢复跨屏")
                        }
                    } else if d.PictureControl==true {
                        Text(d.InputSession.isEmpty ? "等待授权" : "点击接管 · Esc 停止")
                        Button("停止控制") { store.send("endInput","",d.InputSession) }
                    } else {
                        if d.SamePlatform==true || d.PadBlocked==true {
                            Text("只读 · 两端键鼠共享就绪后可直接点击")
                        } else if d.InputWanted || !d.macRequest.isEmpty {
                            Text("只读 · 请先结束其他控制会话")
                        } else {
                            Text("只读").foregroundStyle(.secondary)
                            Button("请求控制") { store.send("controlPicture",p.Token,d.Online) }
                                .disabled(viewer.image==nil)
                                .help("请求 Windows 桌面键鼠权限")
                        }
                    }
                    Spacer()
                    Picker("缩放",selection:$viewer.zoom) {
                        Text("适应").tag(CGFloat(1))
                        Text("2×").tag(CGFloat(2))
                        Text("4×").tag(CGFloat(4))
                    }.labelsHidden().fixedSize()
                    Toggle("置顶",isOn:$viewer.pinned).onChange(of:viewer.pinned) { _,on in viewer.pin(on) }
                }.padding(10)
                HStack {
                    Toggle("只看",isOn:Binding(get:{d.ViewOnly==true},set:{store.send("viewOnly",$0 ? "on":"off")})).toggleStyle(.checkbox)
                    if let notice=d.PictureWarning,!notice.isEmpty { Text(notice).foregroundStyle(.orange) }
                    else { Text(viewer.rate).monospacedDigit() }
                    Spacer()
                    Text(viewer.zoom>1 ? "⌥ 拖动平移":"请将窗口移到所选屏幕").foregroundStyle(.secondary)
                    Button("重试"){store.send("retryPicture",p.Token,d.Online)}.disabled(d.PeerVersion?.isEmpty != false)
                }.font(.caption).padding(.horizontal,10).padding(.bottom,7)
                GeometryReader { geo in
                    if let image=viewer.image {
                        let scale=min(geo.size.width/CGFloat(image.width),geo.size.height/CGFloat(image.height))*viewer.zoom
                        let size=CGSize(width:CGFloat(image.width)*scale,height:CGFloat(image.height)*scale)
                        let canControl=d.PictureAllowed==true && (d.PictureControl==true || d.Shared==true && d.OnMac != true)
                        let session=canControl ? d.InputSession:""
                        PictureScroll(image:image,size:size,viewport:geo.size,pad:InputPad(store:store,session:session,
                            extended:d.ExtendedInput,windowsKey:d.WindowsKey,pictureArea:Self.area(p.Screen,p.FromMac==true ? p.Screen.rect:board.nativeBounds),
                            sharedPicture:d.Shared==true ? p.Token:nil,panEnabled:viewer.zoom>1))
                    } else { ProgressView().frame(maxWidth:.infinity,maxHeight:.infinity) }
                }.background(.black)
            }
        }
    }
    static func area(_ screen:MonitorRect,_ desktop:CGRect)->CGRect {
        let s=screen.rect
        return CGRect(x:(s.minX-desktop.minX)/desktop.width,y:(s.minY-desktop.minY)/desktop.height,
                      width:s.width/desktop.width,height:s.height/desktop.height)
    }
}

// Use an explicit clip view so Option-drag and scrollbar motion share the same
// viewport. Keep the input view alive when a frame or zoom level changes.
struct PictureScroll:NSViewRepresentable {
    let image:CGImage
    let size,viewport:CGSize
    let pad:InputPad
    final class Scroll:NSScrollView {
        let surface:ControlSurface
        let canvas=NSImageView()
        init(surface:ControlSurface){
            self.surface=surface
            super.init(frame:.zero)
            drawsBackground=false
            hasHorizontalScroller=true
            hasVerticalScroller=true
            autohidesScrollers=true
            scrollerStyle = .overlay
            canvas.imageScaling = .scaleAxesIndependently
            documentView=NSView(frame:.zero)
            documentView?.addSubview(canvas)
            documentView?.addSubview(surface)
        }
        required init?(coder:NSCoder){nil}
    }
    func makeNSView(context:Context)->Scroll { Scroll(surface:pad.makeSurface()) }
    func updateNSView(_ scroll:Scroll,context:Context){
        let doc=CGSize(width:max(size.width,viewport.width),height:max(size.height,viewport.height))
        let rect=CGRect(x:(doc.width-size.width)/2,y:(doc.height-size.height)/2,width:size.width,height:size.height)
        scroll.documentView?.frame.size=doc
        scroll.canvas.frame=rect
        scroll.surface.frame=rect
        scroll.canvas.image=NSImage(cgImage:image,size:size)
        pad.configure(scroll.surface)
    }
    static func dismantleNSView(_ scroll:Scroll,coordinator:()){scroll.surface.stop()}
}
