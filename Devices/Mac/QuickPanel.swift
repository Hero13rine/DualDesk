import SwiftUI
import Carbon

final class ScreenKeys {
    private var refs=[EventHotKeyRef]()
    private(set) var canReturn=false
    private var handler:EventHandlerRef?
    private weak var store:Store?
    func stop(){
        for ref in refs { UnregisterEventHotKey(ref) }
        refs.removeAll()
        canReturn=false
        if let handler { RemoveEventHandler(handler); self.handler=nil }
    }
    func start(_ store:Store){
        self.store=store
        var type=EventTypeSpec(eventClass:OSType(kEventClassKeyboard),eventKind:UInt32(kEventHotKeyPressed))
        let result=InstallEventHandler(GetApplicationEventTarget(),{ _,event,context in
            var id=EventHotKeyID()
            guard let context,GetEventParameter(event,EventParamName(kEventParamDirectObject),
                EventParamType(typeEventHotKeyID),nil,MemoryLayout<EventHotKeyID>.size,nil,&id)==noErr,
                id.signature==0x44445332 else {return OSStatus(eventNotHandledErr)}
            let keys=Unmanaged<ScreenKeys>.fromOpaque(context).takeUnretainedValue()
            let action=Int(id.id)
            Task { @MainActor in keys.store?.shortcut(action) }
            return noErr
        },1,&type,Unmanaged.passUnretained(self).toOpaque(),&handler)
        guard result==noErr else {store.shortcutNotice="快捷键不可用，请用菜单";return}
        for (i,key) in [kVK_ANSI_1,kVK_ANSI_2,kVK_ANSI_P,kVK_ANSI_0].enumerated(){
            var ref:EventHotKeyRef?
            let flags=cmdKey | optionKey | (i==2 ? 0:controlKey)
            if RegisterEventHotKey(UInt32(key),UInt32(flags),EventHotKeyID(signature:0x44445332,id:UInt32(i+1)),
                GetApplicationEventTarget(),0,&ref)==noErr,let ref {
                refs.append(ref)
                if i==0 {canReturn=true}
            }
            else {store.shortcutNotice="部分快捷键被占用，请使用菜单"}
        }
    }
}

extension Store {
    @MainActor func shortcut(_ n:Int){
        guard let d=data,!paused,!rebuilding,!IsSecureEventInputEnabled(),d.OnMac != true,d.Across != true,
              NSApp.modalWindow==nil else {return}
        let item:ScreenItem?
        switch n {
        case 4: hardware.showRecovery(self);return
        case 1:
            if d.item("home")==nil && d.item("stop")==nil && d.Hardware?.Token.isEmpty != false {
                hardware.localReturn(self)
                return
            }
            item=d.item("home") ?? d.item("stop")
        case 2: item=d.item("dual")
        default: item=d.item("stop") ?? d.item("wide") ?? d.item("watch")
        }
        if let item {send("screenShortcut",item.Key,d.Online)}
        else {displayNotice="当前模式不可用，请在设备中心检查屏幕和授权"}
    }
}

extension DisplayController {
    @MainActor func localReturn(_ store:Store){
        guard !store.paused,!store.rebuilding,store.data?.Hardware?.Token.isEmpty != false,
              store.data?.Switching != true,store.data?.Picture==nil,
              let id=MonitorSettings.target else {return}
        closeFeedback()
        store.displayNotice="正在核对 HDMI…"
        let report:@MainActor @Sendable (Bool)->Void={ ok in
            store.displayNotice=ok ? "本机已读回 HDMI，Windows 布局未调整":"未确认 HDMI，请用显示器按键回切"
        }
        queue.async {
            let ok=DDC.call(id,["max","input"])=="3" && DeskSwitch.select(id,DeskProfile.macInput)
            DispatchQueue.main.async {report(ok)}
        }
    }
}

@MainActor final class MonitorSettings:ObservableObject {
    static var target:UInt32? {
        let ids=panels().filter(\.target)
        return ids.count==1 ? ids[0].id:nil
    }
    @Published var sample=Sample()
    @Published var brightness=1.0
    @Published var busy=false
    @Published var message=""
    @Published var link=""
    @Published var expanded=false
    func refresh(_ store:Store,set:Int?=nil,completion:(()->Void)?=nil){
        guard !busy,!store.rebuilding,let id=Self.target,!store.paused else {return}
        busy=true
        store.hardware.queue.async {
            let path=transport()
            let value=DDC.read(id,set:path==DeskProfile.transportName ? set:nil)
            DispatchQueue.main.async {
                self.busy=false
                guard Self.target==id else {self.sample=Sample();return}
                self.link=path
                self.sample=value
                self.brightness=Double(value.level ?? 1)
                self.message=set != nil && set != value.level ? "亮度未确认，请刷新":""
                completion?()
            }
        }
    }
  func change(_ mode: CGDisplayMode,_ store:Store) {
    guard !busy, !store.rebuilding, !store.paused, store.data?.Hardware?.Token.isEmpty != false, let id = Self.target, let old = CGDisplayCopyDisplayMode(id),
      old.ioDisplayModeID != mode.ioDisplayModeID,
      panels().contains(where: { CGDisplayIsBuiltin($0.id) != 0 })
    else { return }
    guard choices(id).contains(where: { $0.ioDisplayModeID == old.ioDisplayModeID }) else { return }
    let child = Process()
    let pipe = Pipe()
    child.executableURL = Bundle.main.executableURL
    child.arguments = ["--guard", String(id), String(old.ioDisplayModeID)]
    let ready=Pipe()
    child.standardOutput=ready
    child.standardInput = pipe
    do { try child.run() } catch {
      message = "无法启动回退保护"
      return
    }
    var response=pollfd(fd:ready.fileHandleForReading.fileDescriptor,events:Int16(POLLIN),revents:0)
    var byte:UInt8=0
    guard poll(&response,1,5000)>0,read(response.fd,&byte,1)==1,byte==1,
          isHKC(id), CGDisplayCopyDisplayMode(id)?.ioDisplayModeID==old.ioDisplayModeID else {
        try? pipe.fileHandleForWriting.write(contentsOf:Data([1]))
        try? pipe.fileHandleForWriting.close()
        message="未建立回退保护。自定义 HiDPI 需要已运行的 BetterDisplay。"
        return
    }
    guard CGDisplaySetDisplayMode(id, mode, nil) == .success else {
      try? pipe.fileHandleForWriting.close()
      message = "系统拒绝切换"
      return
    }
    let alert = NSAlert()
    alert.messageText = "保留新分辨率？"
    alert.informativeText = mode.label + "\n15 秒后自动恢复。"
    alert.addButton(withTitle: "保留")
    alert.addButton(withTitle: "恢复")
    let timeout = Timer(timeInterval: 15, repeats: false) { _ in NSApp.abortModal() }
    RunLoop.main.add(timeout, forMode: .common)
    NSApp.activate(ignoringOtherApps: true)
    let keep = alert.runModal() == .alertFirstButtonReturn
    timeout.invalidate()
    if keep { try? pipe.fileHandleForWriting.write(contentsOf: Data([1])) }
    try? pipe.fileHandleForWriting.close()
    busy=true
    let finish:@MainActor @Sendable (Bool)->Void={ok in
        self.busy=false
        if !ok {store.displayNotice="未能恢复原分辨率，请在系统显示设置中核对"}
        self.refresh(store)
    }
    DispatchQueue.global().async {
        child.waitUntilExit()
        DispatchQueue.main.async {finish(child.terminationStatus==0)}
    }
  }
}

// A non-native HiDPI timing may disappear from CoreGraphics immediately
// after switching. Only use the running display manager for that exact timing.
struct ModeBackup {
    let id:UInt32
    let mode:CGDisplayMode
    var custom:Bool {mode.pixelWidth>2560}
    private var resolution:String {"\(mode.width)x\(mode.height)"}
    private var rate:String {"\(Int(mode.refreshRate.rounded()))Hz"}
    private func manager(_ args:[String])->String? {
        let path="/Applications/BetterDisplay.app/Contents/MacOS/BetterDisplay"
        guard isHKC(id), NSRunningApplication.runningApplications(withBundleIdentifier:"pro.betterdisplay.BetterDisplay")
                .contains(where:{$0.executableURL?.path==path && !$0.isTerminated}) else {return nil}
        let child=Process(),pipe=Pipe(),done=DispatchSemaphore(value:0)
        child.executableURL=URL(fileURLWithPath:path)
        child.arguments=args+["-displayID=\(id)"]
        child.standardOutput=pipe
        child.standardError=FileHandle.nullDevice
        child.standardInput=FileHandle.nullDevice
        child.terminationHandler={_ in done.signal()}
        do {try child.run()} catch {return nil}
        guard done.wait(timeout:.now()+3) == .success else {
            if child.isRunning {child.terminate()}
            return nil
        }
        guard child.terminationStatus==0,let bytes=try? pipe.fileHandleForReading.readToEnd() else {return nil}
        return String(decoding:bytes,as:UTF8.self).trimmingCharacters(in:.whitespacesAndNewlines)
    }
    var ready:Bool {
        guard custom else {return true}
        guard let reply=manager(["get","-resolution","-hiDPI","-refreshRate"]) else {return false}
        return Set(reply.components(separatedBy:","))==Set([resolution,"on",rate])
    }
    func matches(_ other:CGDisplayMode)->Bool {
        other.width==mode.width && other.height==mode.height && other.pixelWidth==mode.pixelWidth &&
        other.pixelHeight==mode.pixelHeight && abs(other.refreshRate-mode.refreshRate)<0.1
    }
    func restore()->Bool {
        func restored()->Bool {isHKC(id) && CGDisplayCopyDisplayMode(id).map(matches)==true}
        guard !restored() else {return true}
        if isHKC(id),let m=choices(id).first(where:matches) {
            _=CGDisplaySetDisplayMode(id,m,nil)
            if restored(){return true}
        }
        if custom {_=manager(["set","-resolution="+resolution,"-hiDPI=on","-refreshRate="+rate])}
        for _ in 0..<20 {if restored(){return true};Thread.sleep(forTimeInterval:0.1)}
        return false
    }
}

func runModeGuard() -> Never {
    let args=CommandLine.arguments
    guard args.count==4,let id=UInt32(args[2]),isHKC(id),let old=Int32(args[3]),
          let mode=CGDisplayCopyDisplayMode(id),mode.ioDisplayModeID==old else {exit(2)}
    let backup=ModeBackup(id:id,mode:mode)
    guard backup.ready else {exit(3)}
    FileHandle.standardOutput.write(Data([1]))
    var descriptor=pollfd(fd:STDIN_FILENO,events:Int16(POLLIN),revents:0)
    var byte:UInt8=0
    if poll(&descriptor,1,17000)>0 && read(STDIN_FILENO,&byte,1)==1 && byte==1 {exit(0)}
    exit(backup.restore() ? 0:1)
}

enum ScreenReport {
    static var file:URL { FileManager.default.urls(for:.applicationSupportDirectory,in:.userDomainMask)[0].appendingPathComponent("DualDeskDevices/screen-check.txt") }
    static func record(_ result:String)->Bool {
        do {
            let previous=(try? String(contentsOf:file,encoding:.utf8)) ?? ""
            try (String(previous.suffix(8000))+"\n\(Date())  "+result+"\n").write(to:file,atomically:true,encoding:.utf8)
            return true
        } catch {return false}
    }
    @MainActor static func inspect()->Never {
        for panel in panels(){print(panel.detail)}
        if let id=MonitorSettings.target {
            print(transport(),DDC.read(id).description)
            print(choices(id).map(\.label))
        }
        exit(0)
    }
}

struct QuickPanel:View {
    @ObservedObject var store:Store
    @StateObject private var monitor=MonitorSettings()

    @Environment(\.openWindow) private var openWindow
    private func home(){
        if let show=store.showHome {show()}
        else {openWindow(id:"home");NSApp.activate(ignoringOtherApps:true)}
    }
    var d:StateData? {store.data}
    func run(_ item:ScreenItem?){
        if let item,let d {store.send("screenShortcut",item.Key,d.Online)}
    }
    var body:some View {
        VStack(alignment:.leading,spacing:12){
            HStack {
                Label("DualDesk",systemImage:"rectangle.on.rectangle").font(.headline)
                Spacer()
                Button {home()} label:{Image(systemName:"gearshape")}.help("打开设备中心").accessibilityLabel("打开设备中心")
                Button {monitor.expanded.toggle()} label:{Image(systemName:"ellipsis.circle")}.help("诊断与记录").accessibilityLabel("诊断与记录")
                Button {store.updateScreens();monitor.refresh(store)} label:{Image(systemName:"arrow.clockwise")}.help("刷新").accessibilityLabel("刷新")
            }.buttonStyle(.plain)
            if monitor.expanded { diagnostics }
            if d?.ExternalInput==true {Text("Deskflow 正在运行 · 键鼠已暂停，画中画只看").font(.caption)}
            if let d {
                if d.SamePlatform != true && (d.Hardware != nil || MonitorSettings.target != nil) {
                    HStack {
                        Button {
                            if let home=d.item("home") ?? d.item("stop") {run(home)}
                            else {store.hardware.localReturn(store)}
                        } label:{Label("Mac 主工作",systemImage:"laptopcomputer").frame(maxWidth:.infinity)}
                        .disabled(d.item("home")==nil && d.item("stop")==nil && (MonitorSettings.target==nil || d.Hardware?.Token.isEmpty==false || d.Switching==true))
                        .help(d.item("home")?.Title ?? d.item("stop")?.Title ?? "仅尝试恢复本机 HDMI，不调整 Windows 输出")
                        Button {run(d.item("dual"))} label:{Label("Windows 双屏",systemImage:"display.2").frame(maxWidth:.infinity)}
                        .disabled(d.item("dual")==nil).help(d.item("dual")?.Title ?? "需要两端适配的接线和布局")
                    }.controlSize(.large)
                }
                Text(d.Online.isEmpty ? "未连接":d.deviceTitle+" · 已连接 · "+(d.Board?.Target.map{"\($0.W) × \($0.H)"}.joined(separator:"、") ?? "等待布局"))
                    .foregroundStyle(.secondary).lineLimit(2)
                ForEach((d.ScreenMenu ?? []).filter{$0.Key.isEmpty},id:\.Title){item in Text(item.Title).font(.callout)}
                if d.SamePlatform != true && (d.Hardware != nil || MonitorSettings.target != nil) {
                    HStack {Text("⌃⌥⌘1  回到 Mac");Spacer();Text("⌃⌥⌘2  切到 Windows")}.font(.caption).foregroundStyle(.secondary)
                }
                if let id=MonitorSettings.target, let mode=CGDisplayCopyDisplayMode(id) {
                    Divider()
                    display(id,mode)
                } else if d.Hardware?.Mode=="dual" && d.Hardware?.Phase=="active" {
                    Label("已读回 DP · Mac 仅内屏",systemImage:"display").foregroundStyle(.secondary)
                }
                Divider()
                picture(d)
                let rest=(d.ScreenMenu ?? []).filter{!$0.Key.isEmpty && !["home","dual","stop","wide","watch","identify"].contains($0.Kind ?? "")}
                ForEach(rest,id:\.Key){item in Button(item.Title){run(item)}}
                let notice=[store.shortcutNotice,store.displayNotice,monitor.message,d.Hardware?.Note ?? ""].filter{!$0.isEmpty}
                if !notice.isEmpty {Text(notice.joined(separator:"\n")).font(.caption).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)}
            } else {Text("设备服务未就绪")}
            Divider()
            HStack {
                Spacer()
                Menu("管理共享"){
                    if let d {
                        if let item=d.item("identify"){Button(item.Title){run(item)}}
                        if let f=d.TransferFile {Button("取消文件传输"){store.send("cancelFile",f.Token,d.Online)}}
                        Button("停止键鼠"){store.send("endInput")}
                        Button("停止剪贴板"){store.send("pauseClipboard")}
                        Button("停止并断开"){store.send("stop")}
                    }
                }.fixedSize()
                Button("退出"){NSApp.terminate(nil)}.keyboardShortcut("q")
            }
        }.padding(16).frame(width:372).onAppear{monitor.refresh(store)}
        .onChange(of:d?.Monitors){_,_ in monitor.refresh(store)}
    }
    @ViewBuilder func picture(_ d:StateData)->some View {
        if let notice=d.PictureWarning,!notice.isEmpty { Text(notice).font(.caption).foregroundStyle(.orange) }
        HStack {
            if let stop=d.item("stop"){
                Button {run(stop)} label:{Label(d.Picture?.Sending==true ? (d.Picture?.Live==true ? "停止共享":"拒绝共享"):"关闭画中画",systemImage:"pip.exit")}.help(stop.Title)
                if d.Picture?.Sending==true {
                    Toggle("只看",isOn:Binding(get:{d.ViewOnly==true},set:{store.send("viewOnly",$0 ? "on":"off")})).toggleStyle(.checkbox)
                }
                if d.Picture?.Live==true && d.Picture?.Sending != true {Button("显示浮窗"){store.viewer.show()}}
            } else {
                if let wide=d.item("wide"){Button {run(wide)} label:{Label("横屏画中画",systemImage:"pip")}}
                let screens=(d.ScreenMenu ?? []).filter{$0.Kind=="watch"}
                if screens.count==1 {
                    Button {run(screens[0])} label:{Label(screens[0].Title,systemImage:"rectangle.portrait")}.help(screens[0].Title)
                } else if !screens.isEmpty {
                    Menu("选择屏幕"){ForEach(screens,id:\.Key){i in Button(i.Title){run(i)}}}.fixedSize()
                } else if d.item("wide")==nil {Text(d.Shared==true ? "键鼠共享就绪":"设备中心").foregroundStyle(.secondary);Button("打开"){home()}}
            }
            Spacer()
            if d.item("stop") != nil || d.item("wide") != nil || d.item("watch") != nil {Text("⌥⌘P").foregroundStyle(.secondary)}
        }
    }
    @ViewBuilder func display(_ id:UInt32,_ mode:CGDisplayMode)->some View {
        let modes=choices(id)
        HStack {
            Text(panels().first{$0.id==id}?.name ?? "外接显示器").fontWeight(.medium)
            Spacer()
            Text(monitor.link).foregroundStyle(.secondary)
        }
        Menu(mode.label){
            if let preferred=modes.first(where:{$0.width==2048 && $0.height==1152 && $0.pixelWidth==4096 && $0.refreshRate>74}){
                Button("常用 · "+preferred.label){monitor.change(preferred,store)}
                Divider()
            }
            ForEach(modes,id:\.ioDisplayModeID){m in Button((m.ioDisplayModeID==mode.ioDisplayModeID ? "✓  ":"")+m.label){monitor.change(m,store)}}
        }.fixedSize().disabled(monitor.busy || d?.Hardware?.Token.isEmpty==false || !panels().contains{CGDisplayIsBuiltin($0.id) != 0} || !modes.contains{$0.ioDisplayModeID==mode.ioDisplayModeID})
        if mode.pixelWidth>2560 {
            Text("自定义 HiDPI 回退需保持 BetterDisplay 运行").font(.caption).foregroundStyle(.secondary)
        }
        HStack {
            Image(systemName:"sun.min")
            Slider(value:$monitor.brightness,in:1...Double(max(2,monitor.sample.maximum ?? 100))){Text("亮度")} onEditingChanged:{editing in
                if !editing {monitor.refresh(store,set:Int(monitor.brightness.rounded()))}
            }.labelsHidden().disabled(monitor.busy || monitor.sample.level==nil || monitor.sample.maximum==nil || d?.Hardware?.Token.isEmpty==false)
            Image(systemName:"sun.max")
            Text(monitor.sample.level==nil ? "—":String(Int(monitor.brightness))).monospacedDigit()
        }
        Text(monitor.busy ? "读取硬件中…":[1:"HDMI · Mac",3:"DP · Windows"][monitor.sample.input ?? 0] ?? "当前输入源未知").font(.caption).foregroundStyle(.secondary)
    }
    @ViewBuilder var diagnostics:some View {
        Text("本机 \(Bundle.main.object(forInfoDictionaryKey:"DualDeskDisplayVersion") as? String ?? "—")  ·  已连接 \(d?.PeerVersion?.isEmpty==false ? d!.PeerVersion!:"—")").font(.caption)
        if let d {
            Text(d.summary).font(.caption)
            HStack {
                Button("检查布局和画面"){
                    store.updateScreens()
                    let report={
                        let local=MonitorRect.current().map{"\($0.W)×\($0.H)"}
                        let remote=store.data?.Board?.Target.map{"\($0.W)×\($0.H)@(\($0.X),\($0.Y))"} ?? []
                        let result="本机 "+local.joined(separator:"、")+" · 远端 "+(remote.isEmpty ? "未连接":remote.joined(separator:"、"))+" · "+(store.viewer.image==nil ? "未收到画面":"已解码画面")+" · "+monitor.sample.description
                        store.displayNotice=result+(ScreenReport.record(result) ? "":" · 无法写入记录")
                    }
                    if MonitorSettings.target==nil {report()} else {monitor.refresh(store,completion:report)}
                }.disabled(monitor.busy)
                Button("测 300 帧"){store.viewer.measure()}.disabled(d.Picture?.Live != true || d.Picture?.Sending==true)
                Button("查看记录"){NSWorkspace.shared.open(ScreenReport.file)}.disabled(!FileManager.default.fileExists(atPath:ScreenReport.file.path))
            }.controlSize(.small)
            Button("内屏救援面板  ⌃⌥⌘0"){store.hardware.showRecovery(store)}
                .disabled(store.rebuilding || store.paused)
            if let stop=d.LastStop,!stop.isEmpty {Text(stop).font(.caption)}
        }
        Divider()
    }
}
