import SwiftUI
import AppKit

struct PictureState: Decodable {
    let Token:String
    let Screen:MonitorRect
    let Live:Bool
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
        guard frame.Bytes.starts(with:"DDH1".utf8) else { return nil }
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
            if let p=d.Picture {
                Text(p.Live ? "正在查看 Windows" : "等待 Windows 确认").foregroundStyle(.secondary)
                if p.Live { Button("显示浮窗") { store.viewer.show() } }
                Button(p.Live ? "停止":"取消") { store.send("closePicture",p.Token,d.Online) }
            } else if d.CanPicture==true, let screens=d.Board?.Target {
                Menu("选择 Windows 屏幕") {
                    ForEach(screens.indices,id:\.self) { i in
                        let m=screens[i]
                        Button("屏幕 \(i+1) · \(m.W) × \(m.H)") { store.send("watch",m.Key,d.Online) }
                            .disabled(m.W>4096 || m.H>4096 || m.H%4 != 0)
                    }
                }.fixedSize()
            } else {
                Text("需要支持画中画的 Windows 端及可用屏幕").foregroundStyle(.secondary)
            }
        }.padding(12).background(.quaternary,in:RoundedRectangle(cornerRadius:10))
    }
}

final class PictureViewer:NSObject,ObservableObject,NSWindowDelegate {
    @Published var image:CGImage?
    @Published var pinned=true
    @Published var zoom:CGFloat=1
    private var window:NSWindow?
    private var token=""
    private weak var store:Store?
    func show() { window?.makeKeyAndOrderFront(nil) }
    func pin(_ on:Bool) { window?.level=on ? .floating : .normal }
    func close() {
        window?.delegate=nil
        window?.close()
        window=nil
        image=nil
        token=""
    }
    func windowWillClose(_ notification:Notification) {
        if let store, let d=store.data, d.Picture?.Token==token {
            store.send("closePicture",token,d.Online)
        }
        window=nil
        image=nil
        token=""
    }
    func update(_ d:StateData,_ store:Store) {
        guard let p=d.Picture,p.Live else { close(); return }
        if token==p.Token { return }
        close()
        self.store=store
        token=p.Token
        let w=NSWindow(contentRect:NSRect(x:0,y:0,width:720,height:470),
            styleMask:[.titled,.closable,.resizable,.miniaturizable],backing:.buffered,defer:false)
        w.isReleasedWhenClosed=false
        w.title="DualDesk · Windows · \(p.Screen.W) × \(p.Screen.H)"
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
            store.send("closePicture",id,d.Online)
            return
        }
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
                    if d.PictureControl==true {
                        Text(d.InputSession.isEmpty ? "等待授权" : "点击接管 · Esc 停止")
                        Button("停止控制") { store.send("endInput","",d.InputSession) }
                    } else {
                        Text("只读").foregroundStyle(.secondary)
                        Button("请求控制") { store.send("controlPicture",p.Token,d.Online) }
                            .disabled(viewer.image==nil || d.InputWanted || !d.macRequest.isEmpty || d.PadBlocked==true)
                            .help("使用 Windows 桌面键鼠权限。请先停止其他键鼠共享。")
                    }
                    Spacer()
                    Picker("缩放",selection:$viewer.zoom) {
                        Text("适应").tag(CGFloat(1))
                        Text("2×").tag(CGFloat(2))
                        Text("4×").tag(CGFloat(4))
                    }.labelsHidden().fixedSize()
                    Toggle("置顶",isOn:$viewer.pinned).onChange(of:viewer.pinned) { _,on in viewer.pin(on) }
                }.padding(10)
                GeometryReader { geo in
                    if let image=viewer.image {
                        let scale=min(geo.size.width/CGFloat(image.width),geo.size.height/CGFloat(image.height))*viewer.zoom
                        ScrollView([.horizontal,.vertical]) {
                            Image(decorative:image,scale:1).resizable()
                                .frame(width:CGFloat(image.width)*scale,height:CGFloat(image.height)*scale)
                                .overlay {
                                    if d.PictureControl==true,!d.InputSession.isEmpty {
                                        InputPad(store:store,session:d.InputSession,extended:d.ExtendedInput,
                                            windowsKey:d.WindowsKey,pictureArea:Self.area(p.Screen,board.nativeBounds))
                                    }
                                }
                                .frame(minWidth:geo.size.width,minHeight:geo.size.height)
                        }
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
