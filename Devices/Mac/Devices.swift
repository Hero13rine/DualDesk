import SwiftUI
import AppKit

struct Peer: Decodable {
    let Id, Name, Address, Alias: String
    let Grants: [String]
    var Placement = ""
    var title: String { Alias.isEmpty ? Name : Alias }
}
struct Candidate: Decodable { let Name, Address: String }
struct StateData: Decodable {
    let Name, Id: String
    let Addresses: [String]
    let Status, Online: String
    let Remaining: Int
    let Candidates: [Candidate]
    let Code, Pending, Ticket, Selected: String
    let Peers: [Peer]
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
    var clipboardStatus: String {
        if Wanted.isEmpty { return "两端开启后，同步新复制的内容。" }
        if Sharing.isEmpty { return "等待另一台电脑开启同步" }
        let active = ["文本","图片"].compactMap { kind -> String? in
            let send = Sharing["发送" + kind] != nil, receive = Sharing["接收" + kind] != nil
            return send && receive ? "双向同步" + kind : send ? "发送" + kind : receive ? "接收" + kind : nil
        }.joined(separator:"、")
        return active + (Sharing.count < Wanted.count ? " · 其余项目等待对方开启" : "")
    }
    var summary: String {
        guard let p = Peers.first(where: { $0.Id == Online }) else { return "未连接 · 暂无共享" }
        var items = Wanted.isEmpty ? [] : [clipboardStatus]
        if InputWanted { items.append(InputSession.isEmpty ? "等待键鼠" : Edge.isEmpty ? "键鼠控制区已就绪" : "边缘跨屏已开启") }
        return p.title + " · 已连接 · " + (items.isEmpty ? "暂无共享" : items.joined(separator:"、"))
    }
}

final class Store: ObservableObject {
    @Published var data: StateData?
    @Published var error = false
    @Published var edgeNotice = ""
    private let edgeControl = EdgeControl()
    private let bridge = PasteboardBridge()
    private let writes = DispatchQueue(label:"DualDesk.pipe")
    private var observers: [NSObjectProtocol] = []
    let helper = Process(), input = Pipe(), output = Pipe()
    init(trial: URL? = nil) {
        // The tap already releases input on cancellation. Never wait on the UI
        // or re-enter stop() from its own thread.
        edgeControl.send = { [weak self] in self?.write($0,$1,$2,nil) }
        edgeControl.report = { [weak self] message in
            DispatchQueue.main.async { self?.edgeNotice = message }
        }
        for event in [NSApplication.didChangeScreenParametersNotification, NSApplication.willTerminateNotification] {
            observers.append(NotificationCenter.default.addObserver(forName:event,object:nil,queue:.main) { [weak self] _ in
                guard let self, self.data?.Edge.isEmpty == false else { return }
                self.send("endInput")
            })
        }
        bridge.publish = { [weak self] direction, session, bytes in
            self?.send(bytes == nil ? "skip" : "copy", direction, session, bytes)
        }
        let stop: (Notification) -> Void = { [weak self] _ in self?.send("pauseAll") }
        for event in [NSWorkspace.willSleepNotification, NSWorkspace.sessionDidResignActiveNotification,
                      NSWorkspace.screensDidSleepNotification] {
            observers.append(NSWorkspace.shared.notificationCenter.addObserver(forName:event,object:nil,queue:.main,using:stop))
        }
        observers.append(DistributedNotificationCenter.default().addObserver(forName:.init("com.apple.screenIsLocked"),object:nil,queue:.main,using:stop))
        helper.executableURL = trial ?? Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/DeskLink")
        if trial != nil { helper.arguments = ["--trial"] }
        helper.standardInput = input
        helper.standardOutput = output
        do { try helper.run() } catch { self.error = true; return }
        DispatchQueue.global().async { [self] in
            var buffer = Data()
            while true {
                let chunk = output.fileHandleForReading.availableData
                if chunk.isEmpty { break }
                buffer.append(chunk)
                while let i = buffer.firstIndex(of: 10) {
                    if let state = try? JSONDecoder().decode(StateData.self, from: buffer[..<i]) {
                        DispatchQueue.main.async {
                            self.bridge.update(state.Sharing)
                            self.data = state
                            self.edgeControl.update(state)
                        }
                    } else if let item = try? JSONDecoder().decode(Incoming.self, from:buffer[..<i]) {
                        DispatchQueue.main.async { self.bridge.receive(item) }
                    }
                    buffer.removeSubrange(...i)
                }
            }
            DispatchQueue.main.async { self.edgeControl.stop(); self.bridge.update([:]); self.error = true; self.data = nil }
        }
    }
    func send(_ action: String, _ value: String = "", _ id: String = "", _ bytes: Data? = nil) {
        if ["endInput","pauseAll","stop","connect"].contains(action)
            || (action == "forget" || action == "deny" && value == "发送键鼠输入") && id == data?.Online {
            edgeControl.stop()
        }
        if ["pauseClipboard","pauseAll","stop","connect","forget"].contains(action) { bridge.update([:]) }
        if ["deny","pause"].contains(action), id == data?.Online {
            var sessions = data?.Sharing ?? [:]
            sessions.removeValue(forKey:value)
            bridge.update(sessions)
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
            } catch { DispatchQueue.main.async { self.edgeControl.stop(); self.bridge.update([:]); self.error = true } }
        }
    }
}

#if !TRIAL
@main struct DevicesApp: App {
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
            }.frame(minWidth: 780, minHeight: 550)
        }.defaultSize(width: 880, height: 630).windowToolbarStyle(.unified)
        MenuBarExtra("DualDesk", systemImage: "rectangle.connected.to.line.below") {
            Text(store.data?.summary ?? "设备服务未就绪")
            Button("打开设备中心") { openWindow(id:"home"); NSApp.activate(ignoringOtherApps:true) }
            Button("停止键鼠") { store.send("endInput") }
            Button("停止剪贴板") { store.send("pauseClipboard") }
            Button("停止并断开") { store.send("stop") }
            Divider()
            Button("退出 DualDesk") { NSApp.terminate(nil) }.keyboardShortcut("q")
        }
    }
}

#endif

final class Fields: ObservableObject {
    @Published var selection: String? = ""
    @Published var address = ""
    @Published var alias = ""
    @Published var remove = false
}

struct Home: View {
    @ObservedObject var store: Store
    let d: StateData
    @Environment(\.colorScheme) var scheme
    @StateObject var fields = Fields()
    var railColor: Color { scheme == .dark ? .white : .black }
    var peer: Peer? { d.Peers.first { $0.Id == fields.selection } }

    var body: some View {
        NavigationSplitView {
            VStack(alignment:.leading,spacing:14) {
                Label("DualDesk", systemImage:"rectangle.connected.to.line.below")
                    .font(.title3.bold()).padding(.bottom,6)
                navItem("", "本机与设置", "desktopcomputer", "")
                Text("可信设备").font(.caption.bold()).foregroundStyle(.secondary)
                ScrollView {
                    VStack(alignment:.leading, spacing:6) {
                        if d.Peers.isEmpty {
                            Text("配对后，设备会显示在这里。").foregroundStyle(.secondary)
                                .fixedSize(horizontal:false,vertical:true)
                        }
                        ForEach(d.Peers, id: \.Id) { p in
                            navItem(p.Id,p.title,"laptopcomputer",
                                (d.Online == p.Id ? "已连接" : "离线") + " · " + p.Id.prefix(8))
                        }
                    }.frame(maxWidth:.infinity,alignment:.leading)
                }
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
                VStack(alignment:.leading, spacing:18) {
                    HStack {
                        Label(d.summary, systemImage: d.Online.isEmpty ? "link.badge.plus" : "link")
                            .font(.headline)
                        Spacer()
                        if !d.Online.isEmpty || !d.Selected.isEmpty && d.Remaining == 0 {
                            Button("停止并断开") { store.send("stop") }
                        }
                    }
                    Text(d.Status).foregroundStyle(.secondary).textSelection(.enabled)
                    if d.Remaining > 0 { adding }
                    else if let p = peer { settings(p) }
                    else { local }
                }.frame(maxWidth:660, alignment:.leading).padding(28)
            }.navigationTitle(d.Remaining > 0 ? "添加设备" : peer?.title ?? "设备中心")
        }
        .onAppear { if !d.Online.isEmpty { fields.selection = d.Online } }
        .onChange(of: d.Online) { _, id in if !id.isEmpty { fields.selection = id } }
        .onChange(of: fields.selection) { _,_ in fields.address = ""; fields.alias = peer?.Alias ?? ""; store.edgeNotice = "" }
        .onChange(of: d.Remaining > 0) { _,_ in fields.address = "" }
        .onDisappear { if d.Remaining > 0 { store.send("stop") } }
    }

    func navItem(_ id:String, _ title:String, _ symbol:String, _ subtitle:String) -> some View {
        Button { fields.selection = id } label: {
            HStack {
                Image(systemName:symbol).foregroundStyle(.blue)
                VStack(alignment:.leading,spacing:3) {
                    Text(title).lineLimit(1)
                    if !subtitle.isEmpty { Text(subtitle).font(.caption).foregroundStyle(.secondary) }
                }
                Spacer()
            }.padding(10).background(Color.blue.opacity(fields.selection == id ? 0.16 : 0),
                                      in:RoundedRectangle(cornerRadius:10)).contentShape(Rectangle())
        }.buttonStyle(.plain)
    }

    var local: some View {
        VStack(alignment:.leading, spacing:20) {
            HStack(spacing:20) {
                Image(systemName:"macbook").font(.system(size:52)).foregroundStyle(.tint)
                VStack(alignment:.leading,spacing:6) {
                    Text(d.Name).font(.title.bold())
                    Text("本机  ·  " + d.Id.prefix(12)).monospaced().textSelection(.enabled)
                }
            }.frame(maxWidth:.infinity,alignment:.leading).padding(24)
                .background(LinearGradient(colors:[.blue.opacity(0.15),.teal.opacity(0.075)],startPoint:.topLeading,endPoint:.bottomTrailing), in:RoundedRectangle(cornerRadius:18))
            Text("连接与隐私").font(.title3.bold())
            Label("仅在添加设备时公开本机名称，限时 90 秒。",systemImage:"antenna.radiowaves.left.and.right")
            Label("配对后默认关闭所有权限。断开后可添加另一台设备。",systemImage:"lock.shield")
            Label("选择已连接的设备，两端分别开始共享新复制的文本或图片。",systemImage:"info.circle")
            if d.Online.isEmpty {
                Button { store.send("add") } label: {
                    Label("添加设备",systemImage:"plus").padding(.horizontal,12)
                }.buttonStyle(.borderedProminent).controlSize(.large).keyboardShortcut("n")
            }
            Divider()
            Text("可配置的功能").font(.headline)
            LazyVGrid(columns:[GridItem(.adaptive(minimum:105))],spacing:10) {
                ForEach(d.Features,id:\.self) { item in
                    Text(item).frame(maxWidth:.infinity).padding(.vertical,10)
                        .background(.quaternary.opacity(0.5),in:RoundedRectangle(cornerRadius:10))
                }
            }
        }
    }

    @ViewBuilder var adding: some View {
        Text("剩余 \(d.Remaining) 秒").monospacedDigit()
        if !d.Code.isEmpty {
            PairConfirmation(d:d) { store.send("yes",$0,d.Ticket) }.id(d.Ticket)
        } else {
            Text("本机地址  " + d.Addresses.joined(separator:"  ")).textSelection(.enabled)
            Text("附近的电脑").font(.title3.bold())
            if d.Candidates.isEmpty { Text("还没发现设备。请在对方电脑上也打开添加页。").foregroundStyle(.secondary) }
            if !d.Candidates.isEmpty {
                Text("拖动附近的电脑到本机四周，或点击方位开始配对。只用剪贴板可选「仅配对」。")
                DeviceLayout(local:d.Name,remote:"",placement:"",nearby:d.Candidates,
                    pairOnly:{ store.send("pair",$0.Address) }) { side,item in
                        if let item { store.send("pair",item.Address,side.rawValue) }
                    }.id(d.Candidates.map(\.Address))
            }
            DisclosureGroup("手动连接") {
                HStack { TextField("对端 IPv4 地址",text:$fields.address)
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
                Text("拖动设备或点击方位，位置自动保存。共享前请退出 Deskflow。").foregroundStyle(.secondary)
            } else if waiting {
                Text(d.InputRequests ? "请在 Windows 上同意本次键鼠请求。" : "请在旧版 Windows 上开启键鼠共享。")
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
                Text("请看对方屏幕操作，控制区对应整个 Windows 桌面。移出或按 Esc 停止。")
                InputPad(store:store,session:d.InputSession,extended:d.ExtendedInput,windowsKey:d.WindowsKey).frame(height:200)
            }
            if d.InputWanted {
                Text(d.WindowsKey ? "控制 Windows 时，⌘ 对应 Win，Control 对应 Ctrl，Option 对应 Alt。松开按键再跨屏。" :
                    "接收端需更新才能使用 Win 键。Control 对应 Ctrl，⌘ 组合键暂停转发。").foregroundStyle(.secondary)
            }
        }.padding(16).background(.blue.opacity(0.06),in:RoundedRectangle(cornerRadius:14))
    }

    @ViewBuilder func settings(_ p: Peer) -> some View {
        GroupBox {
            VStack(alignment:.leading,spacing:10) {
                HStack {
                    Text(p.Name).font(.headline)
                    Text(p.Id.prefix(12)).monospaced().textSelection(.enabled)
                    Spacer()
                    if d.Online != p.Id { Button("连接") { store.send("connect","",p.Id) }.buttonStyle(.borderedProminent) }
                }
                DisclosureGroup("备注与地址 · " + p.Address) {
                    HStack { TextField("仅本机可见的备注",text:$fields.alias); Button("保存备注") { store.send("alias",fields.alias,p.Id) } }
                    HStack { TextField("新的 IPv4 地址",text:$fields.address); Button("验证并连接") { store.send("connect",fields.address,p.Id) }.disabled(fields.address.isEmpty) }
                }
            }.padding(10)
        }
        if d.Online == p.Id && d.InputAvailable {
            keyboard(p).id(p.Id)
        }
        if d.Online == p.Id && d.Clipboard {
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
        DisclosureGroup("高级 · 单向授权与核对") {
            Text("发送至 \(p.title) 或接收该设备的数据。勾选后还需开始共享。取消勾选即撤权。其他功能暂时只保存许可。").foregroundStyle(.secondary)
            Grid(alignment:.leading,horizontalSpacing:30,verticalSpacing:12) {
                ForEach(d.Features,id:\.self) { feature in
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
                Menu("核对双方权限（仅检查）") {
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
