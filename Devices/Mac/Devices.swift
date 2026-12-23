import SwiftUI
import AppKit

struct Peer: Decodable {
    let Id, Name, Address, Alias: String
    let Grants: [String]
    var Placement = ""
    var AutoInput = false
    var AutoReverse:Bool?, PadTrusted:Bool?, FullyTrusted:Bool?, SendFilesTrusted:Bool?, SendGroupsTrusted:Bool?
    var Sync:[String] = []
    var LastDesk:DesktopMap?
    var title: String { Alias.isEmpty ? Name : Alias }
}
struct Candidate: Decodable { let Name, Address: String }
struct ScreenItem: Decodable { let Title, Key:String; var Kind:String? }
struct StateData: Decodable {
    var PictureWarning:String?
    var PeerVersion:String?, PictureAllowed:Bool?, ViewOnly:Bool?, PeerViewOnly:Bool?, Switching:Bool?
    func item(_ kind:String)->ScreenItem? { ScreenMenu?.first{$0.Kind==kind && !$0.Key.isEmpty} }
    var ScreenMenu:[ScreenItem]?
    let Name, Id: String
    let Addresses: [String]
    let Status, Online: String
    let Remaining: Int
    let Candidates: [Candidate]
    let Code, Pending, Ticket, Selected: String
    var Peers: [Peer]
    let Features: [String]
    var Clipboard = false
    var Wanted: [String] = []
    var Sharing: [String:String] = [:]
    var PairPlacement = ""
    var Confirmed = false
    var InputRequests = false
    var InputAvailable = false
    var ExtendedInput = false
    var WindowsKey = false
    var InputWanted = false
    var InputSession = ""
    var Edge = ""
    var DesktopWidth = 0
    var DesktopHeight = 0
    var Modern = false
    var CanFiles:Bool?, TransferFile:FileStatus?, FileMessage:String?, RetryFile:RetryView?
    var AutoReceive:ReceiveFolders?
    var FileClipboard:FileClipboardState?
    var FileDrag:FileDragState?
    var clipboardSessions:[String:String] {
        var sessions=Sharing
        if let files=FileClipboard {
            if !files.Send.isEmpty { sessions["发送文件"]=files.Send }
            if !files.Receive.isEmpty { sessions["接收文件"]=files.Receive }
            if let key=files.SendGroup,!key.isEmpty { sessions["发送多项"]=key }
            if let key=files.ReceiveGroup,!key.isEmpty { sessions["接收多项"]=key }
        }
        return sessions
    }
    var Scenes:[LocalScene]?, Review:ScenePlan?, SceneNotice:String?
    var Handoff:HandoffData?
    var Hardware:DisplaySession?
    var Recovery:String?
    var ExternalInput:Bool?
    var CanPicture:Bool?, Picture:PictureState?, PictureControl:Bool?
    var Board:DesktopMap?
    var Monitors:[MonitorRect] = []
    var Flash = 0
    var ReverseRequest:String?, ReverseToken:String?
    var PadBlocked:Bool?
    var CanFit:Bool?, LastStop:String?
    var SamePlatform:Bool?
    var CanShare:Bool?, Shared:Bool?, Across:Bool?
    var MacEdge:Bool?, OnMac:Bool?, CanCrossMac:Bool?
    var receiverFailure:String { Shared==true ? "captureLost":"stopMac" }
    var macRequest:String { ReverseRequest ?? "" }
    var macToken:String { ReverseToken ?? "" }
    var deviceTitle:String {
        guard let peer=Peers.first(where:{$0.Id==(Online.isEmpty ? Selected:Online)}) else { return "另一台电脑" }
        let duplicate=peer.title==Name || Peers.contains(where:{$0.Id != peer.Id && $0.title==peer.title})
        return duplicate ? peer.title+" · "+peer.Id.prefix(6) : peer.title
    }
    var clipboardStatus: String {
        if Wanted.isEmpty { return "两端开启后，同步新复制的内容。" }
        if Sharing.isEmpty { return "等待另一台电脑开启同步" }
        let active = ["文本","图片"].compactMap { kind -> String? in
            let send = Sharing["发送" + kind] != nil, receive = Sharing["接收" + kind] != nil
            return send && receive ? "双向同步" + kind : send ? "发送" + kind : receive ? "接收" + kind : nil
        }.joined(separator:"、")
        return active + (Sharing.count < Wanted.count ? " · 其余项目等待另一台电脑开启" : "")
    }
    var summary: String {
        guard Peers.contains(where: { $0.Id == Online }) else { return "未连接 · 暂无共享" }
        var items = Wanted.isEmpty ? [] : [clipboardStatus]
        if TransferFile != nil { items.append("文件传输") }
        if let files=FileClipboard, files.Copy || files.Paste { items.append(files.title) }
        if let Picture { items.append(Picture.Sending==true ? (Picture.Live ? "正在共享屏幕":"画中画待确认") : (Picture.Live ? "正在查看屏幕":"等待共享屏幕")) }
        if Shared==true { items.append(OnMac==true ? "正在使用 \(deviceTitle) 的键鼠" : Across==true ? "正在使用本机键鼠" : "键鼠共享就绪") }
        else if !macRequest.isEmpty { items.append(macToken.isEmpty ? "控制请求待确认" : MacEdge==true && OnMac != true ? "Windows 跨屏已就绪" : "Windows 正在控制 Mac") }
        if Shared != true && InputWanted { items.append(InputSession.isEmpty ? "等待键鼠" : Edge.isEmpty ? "键鼠控制区已就绪" : "边缘跨屏已开启") }
        return deviceTitle + " · 已连接 · " + (items.isEmpty ? "暂无共享" : items.joined(separator:"、"))
    }
}

// A termination notification may carry an application without a bundle URL.
// Reconcile with the current process list, including missed or delayed events.
final class KeyboardAvailability {
    private let probe:()->Bool
    private let changed:(Bool)->Void
    private var timer:Timer?
    private var observers=[NSObjectProtocol]()
    private let center:NotificationCenter
    private(set) var occupied:Bool

    init(center:NotificationCenter=NSWorkspace.shared.notificationCenter,
         interval:TimeInterval=1,probe:@escaping ()->Bool={EdgeControl.deskflow},
         changed:@escaping (Bool)->Void){
        self.center=center
        self.probe=probe
        self.changed=changed
        occupied=probe()
        for event in [NSWorkspace.didLaunchApplicationNotification,NSWorkspace.didTerminateApplicationNotification] {
            observers.append(center.addObserver(forName:event,object:nil,queue:.main){[weak self] _ in
                self?.refresh()
            })
        }
        let timer=Timer(timeInterval:interval,repeats:true){[weak self] _ in self?.refresh()}
        timer.tolerance=interval*0.15
        self.timer=timer
        RunLoop.main.add(timer,forMode:.common)
    }
    func refresh(){
        let active=probe()
        guard active != occupied else { return }
        occupied=active
        changed(active)
    }
    deinit {
        timer?.invalidate()
        for observer in observers {center.removeObserver(observer)}
    }
}

final class Store: ObservableObject {
    @Published var data: StateData?
    @Published var error = false
    @Published var edgeNotice = ""
    private let edgeControl = EdgeControl()
    private var fileDrag:DesktopFileDrag?
    func claimPicture(_ id:String)->Bool {
        guard let d=data,d.Shared==true,d.OnMac != true,let p=d.Picture,p.Live,p.Sending != true,d.PictureAllowed==true,
              d.InputSession+p.Token==id else { return false }
        return edgeControl.claimPicture(id)
    }
    func releasePicture(_ id:String) { edgeControl.releasePicture(id) }
    private let receiver = MacReceiver()
    let viewer = PictureViewer()
    private let source = MacPictureSource()
    let hardware = DisplayController()
    let shortcuts = ScreenKeys()
    var showHome:(()->Void)?
    @Published var shortcutNotice=""
    private var pauses=Set<String>()
    private var keyboardAvailability:KeyboardAvailability?
    private var otherKeyboard:Bool { keyboardAvailability?.occupied == true }
    private func keyboardChanged(_ occupied:Bool){
        if occupied {receiver.stop();edgeControl.stop();stopFileDrag()}
        else if edgeNotice.contains("Deskflow") {edgeNotice=""}
        send("externalInput",occupied ? "on":"off")
    }
    var paused:Bool { !pauses.isEmpty }
    @Published var displayNotice=""
    @Published var rebuilding=false
    private let bridge = PasteboardBridge()
    private let writes = DispatchQueue(label:"DualDesk.pipe")
    private var observers: [NSObjectProtocol] = []
    let helper = Process(), input = Pipe(), output = Pipe()
    init(trial: URL? = nil) {
        // The tap already releases input on cancellation. Never wait on the UI
        // or re-enter stop() from its own thread.
        receiver.cancel = { [weak self] request,reason in
            guard let self, let d=self.data, request==d.macRequest else { return }
            self.send(d.receiverFailure,request,d.Online,d.Shared==true ? Data([reason.rawValue]) : nil)
        }
        observers.append(NotificationCenter.default.addObserver(forName:NSApplication.willTerminateNotification,object:nil,queue:.main) { [weak self] _ in
            self?.bridge.update([:])
            self?.shortcuts.stop()
            MainActor.assumeIsolated { self?.fileDrag?.stop() }
            self?.hardware.shutdown()
            self?.receiver.stop()
        })
        edgeControl.send = { [weak self] in self?.write($0,$1,$2,nil) }
        edgeControl.report = { [weak self] message in
            DispatchQueue.main.async {
                guard let self else {return}
                if message.contains("Deskflow") {
                    self.keyboardAvailability?.refresh()
                    if self.otherKeyboard {return}
                }
                self.edgeNotice=message
            }
        }
        observers.append(NotificationCenter.default.addObserver(forName:NSApplication.didChangeScreenParametersNotification,object:nil,queue:.main) { [weak self] _ in
            self?.updateScreens()
            if let self { self.hardware.detect(self) }
        })
        bridge.application.start = { [weak self] device,token,attempt,file in
            self?.write("pasteApplication",token+attempt,device,Data(file.path.utf8))
        }
        bridge.application.cancel = { [weak self] device,token,attempt in
            self?.write("cancelApplication",token+attempt,device,nil)
        }
        bridge.application.unavailable = { [weak self] device,token in
            self?.write("pasteUnavailable",token,device,nil)
        }
        bridge.discard = { [weak self] session in
            guard self?.data?.FileClipboard?.Incoming != nil else { return }
            self?.send("discardFileReference","",session)
        }
        bridge.publish = { [weak self] direction, session, bytes in
            self?.send(bytes == nil ? "skip" : "copy", direction, session, bytes)
        }
        func observe(_ center:NotificationCenter,_ name:Notification.Name,_ reason:String,_ pause:Bool) {
            observers.append(center.addObserver(forName:name,object:nil,queue:.main) { [weak self] _ in
                if !pause {self?.keyboardAvailability?.refresh()}
                self?.send(pause ? "suspend":"resume",reason)
                if !pause,let self,!self.paused {
                    self.updateScreens()
                    self.hardware.detect(self,force:true)
                    // The first wake notification can precede the final desktop layout.
                    DispatchQueue.main.asyncAfter(deadline:.now()+1.5) { [weak self] in
                        guard let self,!self.paused else {return}
                        self.updateScreens()
                        self.hardware.detect(self,force:true)
                    }
                }
            })
        }
        let workspace=NSWorkspace.shared.notificationCenter
        for (off,on,reason) in [(NSWorkspace.willSleepNotification,NSWorkspace.didWakeNotification,"sleep"),
                                (NSWorkspace.sessionDidResignActiveNotification,NSWorkspace.sessionDidBecomeActiveNotification,"session"),
                                (NSWorkspace.screensDidSleepNotification,NSWorkspace.screensDidWakeNotification,"screens")] {
            observe(workspace,off,reason,true)
            observe(workspace,on,reason,false)
        }
        observe(DistributedNotificationCenter.default(),.init("com.apple.screenIsLocked"),"lock",true)
        observe(DistributedNotificationCenter.default(),.init("com.apple.screenIsUnlocked"),"lock",false)
        helper.executableURL = trial ?? Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/DeskLink")
        if trial != nil { helper.arguments = ["--trial"] }
        else {
            let session=CGSessionCopyCurrentDictionary() as? [String:Any]
            if session?["CGSSessionScreenIsLocked"] as? Bool == true {pauses.insert("lock")}
            if session?["kCGSSessionOnConsoleKey"] as? Bool == false {pauses.insert("session")}
            if CGDisplayIsAsleep(CGMainDisplayID()) != 0 {pauses.insert("screens")}
            keyboardAvailability=KeyboardAvailability { [weak self] active in self?.keyboardChanged(active) }
            helper.arguments=pauses.sorted()+(otherKeyboard ? ["deskflow"]:[])
        }
        helper.standardInput = input
        helper.standardOutput = output
        do { try helper.run() } catch { self.error = true; return }
        if trial==nil {
            updateScreens()
            hardware.detect(self)
            shortcuts.start(self)
            DispatchQueue.main.async { [weak self] in
                guard let self else {return}
                self.fileDrag=DesktopFileDrag(edge:self.edgeControl) { [weak self] in self?.write($0,$1,$2,$3) }
            }
        }
        DispatchQueue.global().async { [self] in
            var buffer = Data()
            var video = PictureDecoder()
            while true {
                let chunk = output.fileHandleForReading.availableData
                if chunk.isEmpty { break }
                var scan=buffer.endIndex
                buffer.append(chunk)
                while let i = buffer[scan...].firstIndex(of: 10) {
                    if let credit = try? JSONDecoder().decode(MacFrameRequest.self,from:buffer[..<i]) {
                        DispatchQueue.main.async { self.source.request(credit,self) }
                    } else if let frame = try? JSONDecoder().decode(PicturePacket.self,from:buffer[..<i]) {
                        let image=video.decode(frame)
                        let token=frame.PictureToken
                        DispatchQueue.main.async { self.viewer.receive(image,token,self) }
                    } else if let state = try? JSONDecoder().decode(StateData.self, from: buffer[..<i]) {
                        DispatchQueue.main.async {
                            self.bridge.update(state.clipboardSessions,device:state.Online,files:state.FileClipboard)
                            if state.Flash != (self.data?.Flash ?? 0) { identifyMac(state.Monitors) }
                            if !self.otherKeyboard,!state.macToken.isEmpty, state.macToken != self.data?.macToken,
                               let peer=state.Peers.first(where:{$0.Id==state.Online}),
                               peer.Grants.contains("接收键鼠输入"),
                               (state.MacEdge==true ? peer.AutoReverse : peer.PadTrusted)==true {
                                if let warning=EdgeControl.permissionProblem(prompt:false) {
                                    self.edgeNotice=warning
                                    self.send(state.receiverFailure,state.macRequest,state.Online)
                                } else {
                                    self.edgeNotice=""
                                    self.receiver.approve(state.macRequest)
                                }
                            }
                            let consent = state.Picture?.Sending==true && state.Picture?.Live==false && state.Picture?.Token != self.data?.Picture?.Token
                            self.data = state
                            self.source.update(state.Picture)
                            if consent { self.showHome?() }
                            self.hardware.update(state,self)
                            self.viewer.update(state,self)
                            guard !self.otherKeyboard else {return}
                            self.receiver.sharedPicture = state.Shared==true && state.PictureAllowed==true &&
                                state.Picture?.Sending==true && state.Picture?.Live==true ? state.Picture:nil
                            self.receiver.update(state.macRequest,state.macToken,panels:state.MacEdge==true ? state.Board?.local : nil, samePlatform:state.SamePlatform==true)
                            self.edgeControl.update(state)
                            if !self.paused { self.fileDrag?.update(state) }
                        }
                    } else if let batch = try? JSONDecoder().decode(ReverseBatch.self,from:buffer[..<i]) {
                        let arrived=ProcessInfo.processInfo.systemUptime
                        DispatchQueue.main.async { self.receiver.receive(batch,arrived:arrived) }
                    } else if let paste = try? JSONDecoder().decode(PasteCompletion.self,from:buffer[..<i]) {
                        DispatchQueue.main.async { self.bridge.application.complete(paste) }
                    } else if let item = try? JSONDecoder().decode(Incoming.self, from:buffer[..<i]) {
                        DispatchQueue.main.async { self.bridge.receive(item) }
                    }
                    buffer.removeSubrange(...i)
                    scan=buffer.startIndex
                }
            }
            DispatchQueue.main.async { self.receiver.stop(); self.edgeControl.stop(); self.fileDrag?.stop(protect:!self.paused); self.bridge.update([:]); self.hardware.shutdown(); self.error = true; self.data = nil; self.source.update(nil); self.viewer.close() }
        }
    }
    func updateScreens() {
        if let json=try? JSONEncoder().encode(MonitorRect.current()) {
            send("screens",String(decoding:json,as:UTF8.self))
        }
    }
    private func stopFileDrag(protect:Bool=true) {
        DispatchQueue.main.async { [weak self] in self?.fileDrag?.stop(protect:protect) }
    }
    func send(_ action: String, _ value: String = "", _ id: String = "", _ bytes: Data? = nil) {
        if action=="showScreen" || (action=="screenShortcut" && data?.item("showScreen")?.Key==value) {
            guard CGPreflightScreenCaptureAccess() || CGRequestScreenCaptureAccess() else {
                edgeNotice="请在系统设置中为 DualDesk 允许屏幕录制，再重新发起查看。"
                if let d=data,let p=d.Picture,p.Sending==true {write("closePicture",p.Token,d.Online,nil)}
                return
            }
        }
        if action=="suspend" { pauses.insert(value);hardware.invalidate() }
        if action=="resume" { pauses.remove(value) }
        if action=="allowMac" || action=="trustMac" {
            guard !value.isEmpty, value==data?.macRequest, id==data?.Online else { return }
            if let warning=EdgeControl.permissionProblem(prompt:true) { edgeNotice=warning; return }
            edgeNotice=""
            receiver.approve(value)
        }
        if ["stopKeys","suspend","endInput","pauseAll","stop","connect","stopMac","disableMac"].contains(action)
            || (action=="forget" || action=="deny" && value=="接收键鼠输入") && id==data?.Online { receiver.stop() }
        if ["stopKeys","suspend","endInput","pauseAll","stop","connect"].contains(action)
            || (action == "forget" || action == "deny" && value == "发送键鼠输入") && id == data?.Online {
            edgeControl.stop()
            stopFileDrag(protect:action != "suspend")
        }
        if ["suspend","pauseClipboard","pauseAll","stop","connect","forget"].contains(action) { bridge.update([:]) }
        if ["deny","pause"].contains(action), id == data?.Online {
            var sessions = data?.clipboardSessions ?? [:]
            sessions.removeValue(forKey:value)
            if value=="发送文件" { sessions.removeValue(forKey:"发送多项") }
            if value=="接收文件" { sessions.removeValue(forKey:"接收多项") }
            bridge.update(sessions,device:id,files:value=="接收文件" ? nil:data?.FileClipboard)
        }
        write(action,value,id,bytes)
    }
    private func write(_ action:String, _ value:String, _ id:String, _ bytes:Data?) {
        writes.async { [self] in
            guard helper.isRunning else { return }
            do {
                var message = ["Action":action, "Value":value, "Id":id]
                if let bytes { message["Data"] = bytes.base64EncodedString() }
                var line = try JSONEncoder().encode(message)
                line.append(10)
                try input.fileHandleForWriting.write(contentsOf: line)
            } catch { DispatchQueue.main.async { self.receiver.stop(); self.edgeControl.stop(); self.fileDrag?.stop(protect:!self.paused); self.bridge.update([:]); self.error = true } }
        }
    }
}

#if !TRIAL
@main struct DevicesEntry {
    @MainActor static func main() {
        if Array(CommandLine.arguments.dropFirst())==["--provide-file"] { PasteboardOwner.run() }
        DevicesApp.main()
    }
}

struct DevicesApp: App {
    init(){
        if CommandLine.arguments.contains("--guard") { runModeGuard() }
        if CommandLine.arguments.contains("--inspect") { ScreenReport.inspect() }
        if ["--park","--rebuild"].contains(CommandLine.arguments.dropFirst().first ?? "") { OutputLease.helper() } }
    @StateObject var store = Store()
    @Environment(\.openWindow) var openWindow
    var body: some Scene {
        Window("DualDesk", id: "home") {
            Group {
                if let data = store.data {
                    Home(store: store, d: data)
                } else if store.error {
                    ContentUnavailableView("无法启动设备服务", systemImage: "exclamationmark.triangle",
                        description: Text("请检查是否重复启动、端口被占用或无法读取本机配置。"))
                } else { ProgressView("正在启动设备服务") }
            }.frame(minWidth: 850, minHeight: 610)
            .onAppear { [openWindow] in store.showHome={openWindow(id:"home");NSApp.activate(ignoringOtherApps:true)} }
        }.defaultSize(width: 1030, height: 740).windowToolbarStyle(.unified)
        MenuBarExtra {
            QuickPanel(store:store)
        } label: {
            Label("DualDesk",systemImage:"rectangle.on.rectangle")
        }.menuBarExtraStyle(.window)
    }
}

#endif

final class Fields: ObservableObject {
    @Published var selection: String? = ""
    @Published var address = ""
    @Published var alias = ""
    @Published var remove = false
    @Published var settingsOpen=false
    @Published var section="通用"
}

struct Home: View {
    @ObservedObject var store: Store
    let d: StateData
    @Environment(\.colorScheme) var scheme
    @StateObject var fields = Fields()
    var showPreferencesInitially=false
    var railColor: Color { scheme == .dark ? .white : .black }
    var peer: Peer? { d.Peers.first { $0.Id == (fields.selection?.isEmpty != false ? d.Online : fields.selection) } }

    var body: some View {
        NavigationSplitView {
            VStack(alignment:.leading,spacing:14) {
                HStack(spacing:8) {
                    BrandBadge()
                    Text("DualDesk")
                }.font(.system(size:19,weight:.bold,design:.rounded)).padding(.bottom,6)
                navItem("", "我的桌面", "square.grid.2x2", d.Name)
                Text("我的设备").font(.caption.bold()).foregroundStyle(.secondary)
                ScrollView {
                    VStack(alignment:.leading, spacing:6) {
                        if d.Peers.isEmpty {
                            Text("配对后，设备会显示在这里。").foregroundStyle(.secondary)
                                .fixedSize(horizontal:false,vertical:true)
                        }
                        ForEach(d.Peers, id: \.Id) { p in
                            navItem(p.Id,p.title,"desktopcomputer",
                                d.Online == p.Id ? "已连接" : "离线")
                        }
                    }.frame(maxWidth:.infinity,alignment:.leading)
                }
                Divider()
                Button { fields.settingsOpen=true } label: {
                    Label("设置",systemImage:"gearshape").frame(maxWidth:.infinity,alignment:.leading)
                        .padding(10).background(Color.accentColor.opacity(fields.settingsOpen ? 0.15:0),in:RoundedRectangle(cornerRadius:10))
                        .contentShape(Rectangle())
                }.buttonStyle(.plain).keyboardShortcut(",")
                if peer != nil && d.Online.isEmpty && d.Remaining == 0 {
                    Button { fields.address = ""; store.send("add") } label: {
                        Label("添加设备",systemImage:"plus").frame(maxWidth:.infinity)
                    }.controlSize(.large).keyboardShortcut("n")
                }
            }.padding(16).foregroundStyle(railColor, railColor.opacity(0.72))
                .background(scheme == .dark ? Color(white:0.13) : Color(white:0.965))
                .disabled(d.Remaining > 0)
                .navigationSplitViewColumnWidth(min: 185, ideal: 208)
        } detail: {
            ScrollView {
                VStack(alignment:.leading, spacing:14) {
                    HStack {
                        Circle().fill(d.Online.isEmpty ? Color.secondary : .green).frame(width:9,height:9)
                        Text(d.Peers.first(where:{$0.Id==d.Online})?.title ?? "未连接").font(.system(size:20,weight:.semibold,design:.rounded)).lineLimit(1)
                        if !d.Online.isEmpty {
                            Label("已加密连接",systemImage:"lock.fill").font(.caption).foregroundStyle(.secondary)
                        }
                        Spacer()
                        if !d.Online.isEmpty || !d.Selected.isEmpty && d.Remaining == 0 {
                            Button("断开连接") { store.send("stop") }.buttonStyle(.borderless).foregroundStyle(.secondary)
                        }
                    }
                    if let h=d.Hardware,h.Phase != "idle" || d.Switching==true {
                        HardwarePanel(store:store,d:d,h:h)
                    }
                    if let h=d.Hardware,h.Phase=="idle",!h.Note.isEmpty,!fields.settingsOpen {
                        Text(h.Note).font(.callout).foregroundStyle(.secondary)
                    }
                    if !store.displayNotice.isEmpty { Text(store.displayNotice).font(.callout) }
                    if !d.macRequest.isEmpty && d.macToken.isEmpty {
                        VStack(alignment:.leading,spacing:8) {
                            Text(d.MacEdge==true ? "允许这台电脑跨屏控制 Mac？" : "允许这台电脑通过控制区操作 Mac？").font(.headline)
                            Text("仅对当前配对设备生效。以后无需重复确认，可在本机关闭。")
                            if !store.edgeNotice.isEmpty { Text(store.edgeNotice).foregroundStyle(.orange) }
                            HStack {
                                Button("允许并记住") { store.send("trustMac",d.macRequest,d.Online) }.buttonStyle(.borderedProminent)
                                Button("拒绝") { store.send("stopMac",d.macRequest,d.Online) }
                            }
                        }.padding(12).background(.blue.opacity(0.08),in:RoundedRectangle(cornerRadius:10))
                    } else if !d.macToken.isEmpty && d.MacEdge != true {
                        Button("停止 Windows 窗口控制") { store.send("stopMac",d.macRequest,d.Online) }
                    }
                    if let h=d.Handoff,!h.Phase.isEmpty { HandoffPanel(store:store,d:d,h:h) }
                    if fields.settingsOpen && d.Remaining==0 {
                        if let current=d.Peers.first(where:{$0.Id==d.Online}) {
                            if d.Picture != nil { PicturePicker(store:store,d:d) }
                            if d.TransferFile != nil { FilePanel(store:store,d:d,peer:current).equatable() }
                        }
                        preferences
                    } else if d.Remaining==0 {
                        DeskView(store:store,d:d,offline:d.Online.isEmpty ? peer?.LastDesk:nil)
                    }
                    if d.Online.isEmpty || !d.Modern || ["失败","异常","超时","拒绝","无法","不兼容"].contains(where:{d.Status.contains($0)}) {
                        Text(d.Status).font(.callout).foregroundStyle(.secondary).textSelection(.enabled)
                    }
                    if d.Remaining > 0 { adding }
                    else if !fields.settingsOpen {
                        if let p=peer { primary(p) } else { local }
                    }
                }.frame(maxWidth:.infinity, alignment:.leading).padding(24)
            }.id(fields.settingsOpen).navigationTitle(d.Remaining > 0 ? "添加设备" : fields.settingsOpen ? "设置":"我的桌面")
        }
        .onAppear { fields.selection = d.Online.isEmpty ? d.Selected : d.Online; fields.settingsOpen=showPreferencesInitially }
        .onChange(of: d.Online) { _, id in if !id.isEmpty { fields.selection = id } }
        .onChange(of: fields.selection) { _,_ in fields.section="通用"; fields.address = ""; fields.alias = peer?.Alias ?? ""; store.edgeNotice = "" }
        .onChange(of: d.Remaining > 0) { _,_ in fields.address = "" }
        .onDisappear { if d.Remaining > 0 { store.send("stop") } }
    }

    func navItem(_ id:String, _ title:String, _ symbol:String, _ subtitle:String) -> some View {
        Button { fields.settingsOpen=false; fields.selection = id } label: {
            HStack {
                Image(systemName:symbol).foregroundStyle(Color.accentColor)
                VStack(alignment:.leading,spacing:3) {
                    Text(title).lineLimit(1)
                    if !subtitle.isEmpty { Text(subtitle).font(.caption).foregroundStyle(.secondary) }
                }
                Spacer()
            }.padding(10).background(Color.blue.opacity(!fields.settingsOpen && fields.selection == id ? 0.16 : 0),
                                      in:RoundedRectangle(cornerRadius:10)).contentShape(Rectangle())
        }.buttonStyle(.plain)
    }

    var local: some View {
        VStack(alignment:.leading, spacing:20) {
            Text(d.Online.isEmpty ? "把另一台电脑连到这张桌面" : "选择侧栏里的电脑管理共享").font(.title3.bold())
            Text("核对一次配对码，按需开启共享。").foregroundStyle(.secondary)
            if d.Online.isEmpty {
                Button { store.send("add") } label: {
                    Label("添加设备",systemImage:"plus").padding(.horizontal,12)
                }.buttonStyle(.borderedProminent).controlSize(.large).keyboardShortcut("n")
            }
        }
    }

    @ViewBuilder var adding: some View {
        Text("剩余 \(d.Remaining) 秒").monospacedDigit()
        if !d.Code.isEmpty {
            PairConfirmation(d:d) { side in
                store.send("pairAll",side,d.Ticket)
            }.id(d.Ticket)
        } else {
            Text("本机地址  " + d.Addresses.joined(separator:"  ")).textSelection(.enabled)
            Text("附近的电脑").font(.title3.bold())
            if d.Candidates.isEmpty { Text("还没发现设备。请在另一台电脑上也打开添加页。").foregroundStyle(.secondary) }
            if !d.Candidates.isEmpty {
                ForEach(d.Candidates,id:\.Address) { candidate in
                    HStack {
                        Image(systemName:"desktopcomputer").font(.title2).foregroundStyle(.blue)
                        VStack(alignment:.leading,spacing:3) {
                            Text(candidate.Name).font(.headline)
                            Text(candidate.Address).font(.caption.monospacedDigit()).foregroundStyle(.secondary)
                        }
                        Spacer()
                        Button("配对") { store.send("pair",candidate.Address) }.buttonStyle(.borderedProminent)
                    }.padding(14).background(.primary.opacity(0.05),in:RoundedRectangle(cornerRadius:12))
                }
            }
            DisclosureGroup("手动连接") {
                HStack { TextField("另一台电脑 IPv4 地址",text:$fields.address)
                    Button("发起配对") { store.send("pair",fields.address) }
                }.padding(.top,8)
            }
        }
        Button("拒绝并取消") { store.send("cancel","",d.Ticket) }.keyboardShortcut(.cancelAction)
    }

    func keyboard(_ p: Peer) -> some View {
        let placement = d.InputWanted ? d.Edge : p.Placement
        let side = ScreenEdge(rawValue:placement)
        let waiting = d.InputWanted && d.InputSession.isEmpty
        return VStack(alignment:.leading, spacing:10) {
            HStack {
                Label(d.InputWanted && side == nil ? "窗口控制区" : "设备布局与键鼠",systemImage:"rectangle.connected.to.line.below").font(.title3.bold())
                Spacer()
                if d.InputWanted {
                    Button(waiting ? "取消等待" : "停止键鼠共享") { store.send("endInput") }
                } else {
                    Button(d.InputRequests ? "请求跨屏" : "开启跨屏") {
                        store.edgeNotice = ""
                        if let problem = EdgeControl.permissionProblem(prompt:true) { store.edgeNotice = problem }
                        else { store.send("enableInput",placement,p.Id) }
                    }.buttonStyle(.borderedProminent).disabled(side == nil)
                }
            }
            if !d.InputWanted {
                Text("拖动设备或点击方位，位置自动保存。使用 Deskflow 时，DualDesk 暂停键鼠共享。").foregroundStyle(.secondary)
            } else if waiting {
                Text(d.InputRequests ? "首次使用请在 Windows 上允许键鼠控制。" : "请在旧版 Windows 上开启键鼠共享。")
            }
            if !d.InputWanted || side != nil {
                DeviceLayout(local:d.Name,remote:p.title,placement:placement,locked:d.InputWanted) { side,_ in
                    store.edgeNotice = ""
                    store.send("place",side.rawValue,p.Id)
                }
            }
            if let side {
                Text("从 Mac 最" + side.title + "侧进入 Windows，沿原路返回。键盘随指针切换，按 \(d.ExtendedInput ? "Control + Option + Esc" : "Esc") 停止。关闭面板仍可跨屏。")
            }
            if !store.edgeNotice.isEmpty { Text(store.edgeNotice).foregroundStyle(.orange) }
            if !d.InputWanted {
                Button(d.InputRequests ? "请求窗口控制区" : "开启窗口控制区") {
                    store.edgeNotice = ""
                    store.send("enableInput","",p.Id)
                }.help("在本窗口内操作整个 Windows 桌面，无需摆放设备。")
                Text("两种方式都能控制整个 Windows 桌面。窗口控制区无需配置布局。").font(.caption).foregroundStyle(.secondary)
            }
            if !d.InputSession.isEmpty && d.Edge.isEmpty {
                Text("请看 Windows 屏幕操作，控制区对应整个 Windows 桌面。移出或按 Esc 停止。")
                InputPad(store:store,session:d.InputSession,extended:d.ExtendedInput,windowsKey:d.WindowsKey).frame(height:200)
            }
            if d.InputWanted {
                Text(d.WindowsKey ? "控制 Windows 时，⌘ 对应 Win，Control 对应 Ctrl，Option 对应 Alt。松开按键再跨屏。" :
                    "接收端需更新才能使用 Win 键。Control 对应 Ctrl，⌘ 组合键暂停转发。").foregroundStyle(.secondary)
            }
        }.padding(16).background(.blue.opacity(0.06),in:RoundedRectangle(cornerRadius:14))
    }

    @ViewBuilder var preferences:some View {
        HStack {
            Text("设置").font(.largeTitle.bold())
            Spacer()
            Button("返回桌面") { fields.settingsOpen=false }.keyboardShortcut(.cancelAction)
        }
        let connected = peer?.Id==d.Online && d.Modern
        if connected {
            Picker("设置分类",selection:$fields.section) {
                ForEach(["通用","文件","屏幕","场景"],id:\.self) { Text($0).tag($0) }
            }.pickerStyle(.segmented).labelsHidden()
        }
        if connected,let p=peer,fields.section != "通用" {
            switch fields.section {
            case "文件":
                if d.CanFiles==true { FilePanel(store:store,d:d,peer:p,settings:true).equatable() }
                else { Text("当前连接不支持文件传输。") }
            case "场景":
                ScenePanel(store:store,d:d).id(p.Id)
            default:
                screenOptions(p)
            }
        } else { generalOptions }
    }

    @ViewBuilder func screenOptions(_ p:Peer)->some View {
        if d.Online==p.Id, let map=d.Board {
            if d.CanFit==true {
                Picker("跨屏方式",selection:Binding(get:{map.fitted},set:{
                    store.send("alignment",$0 ? "fit":"custom",p.Id)
                })) {
                    Text("两端对齐").tag(true)
                    Text("自定义").tag(false)
                }.pickerStyle(.segmented)
                Text(map.fitted ? "沿相邻边按比例跨屏。切回自定义可恢复原来的错位排列。" :
                    "按画板上的位置跨屏，只有绿色接缝可以通过。拖动屏幕组调整位置。")
                    .foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            } else { Text("两台电脑都升级后可选择跨屏方式。").foregroundStyle(.secondary) }
            Divider()
        }
        Toggle("画中画只看",isOn:Binding(get:{d.ViewOnly==true},set:{store.send("viewOnly",$0 ? "on":"off")}))
        if let notice=d.PictureWarning,!notice.isEmpty { Text(notice).foregroundStyle(.orange) }
        if !CGPreflightScreenCaptureAccess() {
            Button("设置 Mac 屏幕录制权限…") { _=CGRequestScreenCaptureAccess() }
        }
        if let h=d.Hardware,h.Phase=="idle",d.Switching != true {
            HardwarePanel(store:store,d:d,h:h)
        }
        if let h=d.Handoff,h.Phase.isEmpty,(d.Hardware?.Token ?? "").isEmpty { HandoffPanel(store:store,d:d,h:h) }
    }

    @ViewBuilder var generalOptions:some View {
        VStack(alignment:.leading,spacing:14) {
            Label("通用",systemImage:"gearshape").font(.headline)
            LoginSetting()
            if let note=d.LastStop,!note.isEmpty {
                Divider()
                Text("最近一次中断").font(.headline)
                Text(note).foregroundStyle(.secondary).textSelection(.enabled)
            }
        }.frame(maxWidth:.infinity,alignment:.leading).padding(16)
            .background(.background,in:RoundedRectangle(cornerRadius:14))
        if let p=peer {
            VStack(alignment:.leading,spacing:16) {
                Label(p.title,systemImage:"desktopcomputer").font(.title3.bold())
                if d.Online==p.Id && d.Modern {
                    if p.FullyTrusted==true {
                        Label("已信任全部功能",systemImage:"checkmark.shield").foregroundStyle(.secondary)
                    } else {
                        Text("仅用于自己的电脑。信任后可直接查看所有屏幕、控制键鼠、共享剪贴板、传文件和交接显示器，保留现有开关。")
                            .foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                        Button("信任全部功能") { store.send("trustDevice","",p.Id) }
                    }
                }
                deviceOptions(p)
            }.padding(16).background(.background,in:RoundedRectangle(cornerRadius:14))
        } else { Text("从侧栏选择一台设备，再打开设置管理它的权限和地址。").foregroundStyle(.secondary) }
    }

    @ViewBuilder func primary(_ p: Peer) -> some View {
        if d.Online==p.Id && d.Modern {
            SharingControls(store:store,d:d,p:p)
            if d.CanPicture==true || d.Picture != nil || d.Hardware != nil || d.item("takeDisplay") != nil { PicturePicker(store:store,d:d) }
            if d.CanFiles==true { FilePanel(store:store,d:d,peer:p).equatable() }
        }
        if d.Online != p.Id {
            HStack { Text(p.title).font(.headline); Spacer(); Button("连接") { store.send("connect","",p.Id) }.buttonStyle(.borderedProminent) }
        }
        if d.Online == p.Id && d.InputAvailable && d.PictureControl != true && (!d.Modern || d.InputWanted && d.Edge.isEmpty) {
            keyboard(p).id(p.Id)
        }
        if !d.Modern && d.Online==p.Id { legacyClipboard(p) }
    }
    @ViewBuilder func deviceOptions(_ p:Peer) -> some View {
        DisclosureGroup("设备详情与地址") {
            VStack(alignment:.leading,spacing:10) {
                HStack {
                    Text(p.Name).font(.headline)
                    Text(p.Id.prefix(12)).monospaced().textSelection(.enabled)
                    Spacer()

                }
                VStack(alignment:.leading) {
                    Text(p.Address).monospaced().textSelection(.enabled)
                    HStack { TextField("仅本机可见的备注",text:$fields.alias); Button("保存备注") { store.send("alias",fields.alias,p.Id) } }
                    HStack { TextField("新的 IPv4 地址",text:$fields.address); Button("验证并连接") { store.send("connect",fields.address,p.Id) }.disabled(fields.address.isEmpty) }
                }
            }.padding(10)
        }
        permissions(p)
    }
    @ViewBuilder func legacyClipboard(_ p:Peer) -> some View {
        if d.Clipboard {
            VStack(alignment:.leading,spacing:10) {
                HStack {
                    Label("剪贴板",systemImage:"doc.on.clipboard").font(.title3.bold())
                    Spacer()
                    if !d.Wanted.isEmpty { Button("停止剪贴板") { store.send("pauseClipboard") } }
                }
                Text(d.clipboardStatus).foregroundStyle(.secondary)
                if d.Wanted.count < 4 {
                    HStack {
                        Button("双向同步文本和图片") { store.send("sync","全部",p.Id) }.buttonStyle(.borderedProminent)
                        if !d.Wanted.contains("发送文本") || !d.Wanted.contains("接收文本") {
                            Button("双向同步文本") { store.send("sync","文本",p.Id) }
                        }
                    }
                }
                DisclosureGroup("单向共享") {
                    ForEach(["文本","图片"],id:\.self) { kind in
                        HStack {
                            ForEach(["发送","接收"],id:\.self) { direction in
                                let grant = direction + kind
                                let on = d.Wanted.contains(grant)
                                let label = d.Sharing[grant] != nil ? "停止" : (on ? "取消等待 · " : "开始")
                                Button(label + grant) { store.send(on ? "pause":"share",grant,p.Id) }
                                    .disabled(!p.Grants.contains(grant)).frame(maxWidth:.infinity)
                            }
                        }
                    }
                }
            }.padding(16).background(.blue.opacity(0.08),in:RoundedRectangle(cornerRadius:14))
        }
    }
    @ViewBuilder func permissions(_ p:Peer) -> some View {
        DisclosureGroup("共享权限与控制区") {
            if d.Modern && d.Online==p.Id {
                if d.SamePlatform==true {
                    Text("两台 Mac 之间可使用双向跨屏，暂不支持窗口控制区。").foregroundStyle(.secondary)
                } else if d.PadBlocked==true {
                    Text("窗口控制区暂不可用，请先在两端关闭键鼠共享。").foregroundStyle(.secondary)
                } else if !d.InputWanted && d.InputAvailable && d.macRequest.isEmpty {
                    Button("打开 Windows 控制区") { fields.settingsOpen=false; store.send("enableInput","",p.Id) }
                }
                ForEach(p.Grants.filter{ $0.hasSuffix("文本") || $0.hasSuffix("图片") },id:\.self) { grant in
                    let on=d.Wanted.contains(grant)
                    Button((on ? "停止":"开启")+grant) { store.send(on ? "pause":"rememberDirection",grant,p.Id) }
                }
            }
            Text("取消勾选会停止对应方向并清除相关许可。关闭接收文件还会清除接收目录设置。").foregroundStyle(.secondary)
            Grid(alignment:.leading,horizontalSpacing:30,verticalSpacing:12) {
                ForEach(d.Features.filter{["文本","图片","键鼠输入","屏幕画面","文件","显示交接"].contains($0)},id:\.self) { feature in
                    GridRow {
                        Text(feature).frame(minWidth:120,alignment:.leading)
                        ForEach(["发送","接收"],id:\.self) { direction in
                            Toggle(direction,isOn:Binding(get:{ p.Grants.contains(direction + feature) },
                                set:{ store.send($0 ? "allow":"deny",direction + feature,p.Id) }))
                        }
                    }
                }
            }
            if d.Online == p.Id && !p.Grants.isEmpty {
                Menu("核对两台电脑的权限（仅检查）") {
                    ForEach(p.Grants,id:\.self) { grant in
                        Button(grant) { store.send("check",grant,p.Id) }
                    }
                }.fixedSize()
            }
        }
        Button("解除配对",role:.destructive) { fields.remove = true }
            .confirmationDialog("解除配对并清除本机授权？",isPresented:$fields.remove) {
                Button("解除配对",role:.destructive) { store.send("forget","",p.Id); fields.selection = "" }
            }
    }
}
