import Carbon
import SwiftUI

@MainActor final class Player: NSObject, NSWindowDelegate, ObservableObject {
  static let shared = Player()
  @Published var image: NSImage?
  @Published var note = "正在连接 Dell…"
  @Published var interactive = false { didSet { if !interactive { releaseInput() } } }
  @Published private(set) var captured = false
  @Published private(set) var fps = 0
  private var original: CGImage?
  private var origin = CGPoint.zero
  @Published private(set) var zoomed = false
  @Published private(set) var sourceSize = ""
  private var lastFrame = 0.0
  private var rateTimer: Timer?
  func toggleZoom() {
    guard original != nil else { return }
    releaseInput()
    zoomed.toggle()
    origin = zoomed ? CGPoint(x: 0.25, y: 0.25) : .zero
    render()
  }
  func pan(_ dx: CGFloat, _ dy: CGFloat) {
    guard zoomed else { return }
    origin.x = min(0.5, max(0, origin.x - dx / 2))
    origin.y = min(0.5, max(0, origin.y - dy / 2))
    render()
  }
  func remotePoint(_ p: CGPoint) -> CGPoint {
    zoomed ? CGPoint(x: origin.x + p.x / 2, y: origin.y + p.y / 2) : p
  }
  private func render() {
    guard let frame = original else { return }
    var visible = frame
    if zoomed {
      let area = CGRect(
        x: (origin.x * CGFloat(frame.width)).rounded(),
        y: (origin.y * CGFloat(frame.height)).rounded(), width: CGFloat(frame.width) / 2,
        height: CGFloat(frame.height) / 2)
      visible = frame.cropping(to: area) ?? frame
    }
    image = NSImage(cgImage: visible, size: NSSize(width: visible.width, height: visible.height))
  }
  private var frames = 0
  private var epoch = 0.0
  var live: Bool { stream?.live == true }
  func captureInput() { if interactive && live && panel.isKeyWindow { captured = true } }
  func releaseInput() {
    if captured {
      stream?.event(13)
      captured = false
    }
  }
  func input(_ op: UInt8, _ a: UInt16, _ b: UInt16) {
    guard interactive, captured, panel.isKeyWindow else { return }
    stream?.event(op, a, b)
  }
  func windowDidResignKey(_ notification: Notification) { releaseInput() }

  @Published var pinned = true
  @Published var opacity = 1.0
  private var stream: Stream?
  private var session: DispatchGroup?
  @Published private(set) var presented = false
  @Published private(set) var closing = false
  @Published private(set) var connecting = false
  private var savedFrames = [Bool: NSRect]()
  private var hotKeys: [EventHotKeyRef] = []
  weak var monitor: Monitor?
  lazy var panel: NSPanel = {
    let p = NSPanel(
      contentRect: NSRect(x: 0, y: 0, width: 345, height: 645),
      styleMask: [.titled, .closable, .resizable, .fullSizeContentView], backing: .buffered,
      defer: false)
    p.title = "Dell · DualDesk"
    p.titleVisibility = .hidden
    p.acceptsMouseMovedEvents = true
    p.hidesOnDeactivate = false
    p.level = .floating
    p.collectionBehavior = [.fullScreenPrimary]
    p.isReleasedWhenClosed = false
    p.minSize = NSSize(width: 280, height: 340)
    p.contentView = NSHostingView(rootView: Picture(player: self))
    p.delegate = self
    p.center()
    return p
  }()
  func registerShortcut(_ model: Monitor) {
    monitor = model
    var type = EventTypeSpec(
      eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
    InstallEventHandler(
      GetApplicationEventTarget(),
      { _, event, _ in
        var info = EventHotKeyID()
        guard
          GetEventParameter(
            event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID), nil,
            MemoryLayout<EventHotKeyID>.size, nil, &info) == noErr, info.signature == 0x4444_534B
        else { return OSStatus(eventNotHandledErr) }
        let action = info.id
        Task { @MainActor in
          if action == 9 {
            Player.shared.toggle()
          } else {
            Player.shared.monitor?.send(action == 1 ? "Dell" : "Restore", manual: true)
          }
        }
        return noErr
      }, 1, &type, nil, nil)
    for (key, id) in [(kVK_ANSI_P, 9), (kVK_ANSI_1, 1), (kVK_ANSI_2, 2)] {
      var handle: EventHotKeyRef?
      let flags = UInt32(cmdKey | optionKey | (id == 9 ? 0 : controlKey))
      if RegisterEventHotKey(
        UInt32(key), flags, EventHotKeyID(signature: 0x4444_534B, id: UInt32(id)),
        GetApplicationEventTarget(), 0, &handle) == noErr, let handle
      {
        hotKeys.append(handle)
      } else {
        model.message = "部分快捷键已被占用，请使用菜单"
      }
    }
  }
  private var wide = false
  var inWideSession: Bool { wide && stream != nil }
  func toggle(wide desired: Bool? = nil) {
    if panel.isVisible {
      panel.close()
      return
    }
    guard !closing, monitor?.sending != true else { return }
    wide = desired ?? (monitor?.wideReady == true && monitor?.target != nil)
    let area = NSScreen.main?.visibleFrame.size ?? NSSize(width: 1440, height: 900)
    let w = min(1280, area.width * 0.92, (area.height - 130) * 16 / 9)
    let h = min(960, area.height - 130)
    panel.setContentSize(
      wide ? NSSize(width: w, height: w * 9 / 16 + 100) : NSSize(width: h * 9 / 16, height: h + 100)
    )
    panel.title = wide ? "Windows 横屏 · DualDesk" : "Dell · DualDesk"
    if let rect = savedFrames[wide],
      NSScreen.screens.contains(where: { $0.visibleFrame.contains(rect) })
    {
      panel.setFrame(rect, display: true)
    } else {
      panel.center()
    }
    presented = true
    panel.makeKeyAndOrderFront(nil)
    NSApp.activate(ignoringOtherApps: true)
    connect()
  }
  func windowWillClose(_ notification: Notification) {
    presented = false
    if !panel.styleMask.contains(.fullScreen) { savedFrames[wide] = panel.frame }
    disconnect()
  }
  func disconnect() {
    releaseInput()
    stream?.close()
    connecting = false
    note = "会话已断开"
    if let session, wide {
      closing = true
      session.notify(queue: .global(qos: .userInitiated)) {
        var result = ""
        for _ in 0..<50 {
          result = (try? Hub.shared.exchange("Status")) ?? "offline"
          if result != "Wide" { break }
          Thread.sleep(forTimeInterval: 0.35)
        }
        let final = result
        DispatchQueue.main.async {
          self.closing = false
          self.monitor?.finishedWide(final)
        }
      }
    }
    session = nil
    stream = nil
    rateTimer?.invalidate()
    rateTimer = nil
    original = nil
    origin = .zero
    zoomed = false
    sourceSize = ""
    image = nil
    interactive = false
  }
  func connect() {
    guard stream == nil, !closing else { return }
    disconnect()
    note = wide ? "正在创建横向扩展桌面…" : "正在连接 Dell…"
    connecting = true
    let group = DispatchGroup()
    group.enter()
    session = group
    let client = Stream(wide: wide)
    let id = monitor?.target
    let landscape = wide
    stream = client
    frames = 0
    epoch = 0
    fps = 0
    interactive = client.live
    if client.hd {
      rateTimer = Timer.scheduledTimer(withTimeInterval: 0.5, repeats: true) { [weak self] _ in
        Task { @MainActor in
          guard let self, self.stream === client, self.image != nil,
            ProcessInfo.processInfo.systemUptime - self.lastFrame > 1.2
          else { return }
          if self.fps != -1 { self.fps = -1 }
          self.epoch = 0
          self.frames = 0
        }
      }
    }
    DispatchQueue.global(qos: .userInitiated).async {
      defer { group.leave() }
      do {
        if landscape {
          guard let id, isHKC(id), DDC.call(id, ["get", "input"]) == String(DeskProfile.macInput),
            try Hub.shared.exchange("Status") == "Dell", Hub.shared.supportsWide
          else { throw Stream.Failure.offline }
        }
        let decoder = FrameDecoder()
        var first = true
        try client.run { bytes in
          if first, landscape, let id {
            first = false
            if !DeskSwitch.select(id, DeskProfile.macInput) {
              client.close()
              return
            }
          }
          guard let frame = decoder.decode(bytes) else {
            client.close()
            return
          }
          DispatchQueue.main.sync {
            guard self.stream === client else { return }
            if self.connecting { self.connecting = false }
            let now = ProcessInfo.processInfo.systemUptime
            self.lastFrame = now
            if self.epoch == 0 { self.epoch = now } else { self.frames += 1 }
            if now - self.epoch >= 1 {
              self.fps = Int((Double(self.frames) / (now - self.epoch)).rounded())
              self.frames = 0
              self.epoch = now
            }
            if self.original == nil { self.sourceSize = "\(frame.width)×\(frame.height)" }
            self.original = frame
            self.render()
          }
        }
        DispatchQueue.main.async {
          guard self.stream === client else { return }
          self.disconnect()
          self.note = "会话已结束，请检查 HKC 输入源"
        }
      } catch {
        DispatchQueue.main.async {
          guard self.stream === client else { return }
          self.disconnect()
          self.note = landscape ? "横屏连接失败，请检查 Mac 模式与 Windows 0.4.1" : "连接中断，请检查 Windows 代理及网络"
        }
      }
    }
  }
  func click(_ point: CGPoint, _ size: CGSize) {
    if interactive {
      stream?.click(
        NSEvent.modifierFlags.contains(.control) ? 2 : 1, point.x / size.width,
        point.y / size.height)
    }
  }
}

struct Picture: View {
  @ObservedObject var player: Player
  var body: some View {
    VStack(spacing: 8) {
      if let image = player.image {
        Image(nsImage: image).resizable().interpolation(.high).aspectRatio(contentMode: .fit)
          .overlay {
            if player.live && (player.interactive || player.zoomed) {
              RemoteCanvas(player: player)
            } else if !player.live {
              GeometryReader { geo in
                Color.clear.contentShape(Rectangle()).onTapGesture { p in player.click(p, geo.size)
                }
              }
            }
          }
      } else {
        Spacer()
        Text(player.note).font(.callout)
        if player.connecting || player.closing {
          ProgressView().controlSize(.small)
        } else {
          Button("重新连接") { player.connect() }
        }
        Spacer()
      }
      if player.live {
        HStack(spacing: 10) {
          Text(player.sourceSize).monospacedDigit()
          Text(
            player.zoomed
              ? "按住 ⌥ 拖动画面"
              : (player.captured ? "正在控制 · Esc 释放" : (player.interactive ? "点击接管 · 移出释放" : "只看模式")))
          Button(player.zoomed ? "显示全部" : "放大 2×") { player.toggleZoom() }.controlSize(.small)
            .disabled(player.image == nil)
        }.font(.caption).foregroundStyle(player.captured ? Color.accentColor : Color.secondary)
      } else if player.inWideSession {
        Text("在 Windows 选中窗口，按 Win ⇧ → 移到这里，按 Win ⇧ ← 移回 Dell")
          .font(.caption).foregroundStyle(.secondary).multilineTextAlignment(.center)
      }
      HStack {
        if player.fps == -1 {
          Text("静止").font(.caption)
        } else if player.fps > 0 {
          Text("\(player.fps) FPS").font(.caption).monospacedDigit()
        }
        Toggle(player.live ? "键鼠" : "点击", isOn: $player.interactive).disabled(player.image == nil)
          .help(
            player.live ? "仅控制当前画面，Esc 退出" : "按住 Control 点击可发送右键")
        Toggle("置顶", isOn: $player.pinned).onChange(of: player.pinned) { _, val in
          player.panel.level = val ? .floating : .normal
        }
        Slider(value: $player.opacity, in: 0.35...1).onChange(of: player.opacity) { _, val in
          player.panel.alphaValue = val
        }
        Button {
          player.panel.toggleFullScreen(nil)
        } label: {
          Image(systemName: "arrow.up.left.and.arrow.down.right")
        }
      }.padding(8)
    }.padding(.top, 28).frame(maxWidth: .infinity, maxHeight: .infinity)
  }
}
