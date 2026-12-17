import SwiftUI

struct Status: View {
  @ObservedObject var model: Monitor
  @ObservedObject private var player = Player.shared
  var body: some View {
    VStack(alignment: .leading, spacing: 12) {
      HStack {
        Label("DualDesk", systemImage: "rectangle.on.rectangle").font(.headline)
        Spacer()
        Button {
          model.expanded.toggle()
        } label: {
          Image(systemName: "ellipsis.circle")
        }.buttonStyle(.plain).help("诊断")
        Button {
          model.refresh()
          model.send("Status")
        } label: {
          Image(systemName: "arrow.clockwise")
        }
        .buttonStyle(.plain).help("刷新两台电脑")
      }
      if model.expanded {
        Text("DualDesk 1.0.0 · 指纹 " + Setup.fingerprint).font(.caption).textSelection(.enabled)
        Text("Windows 代理 · " + model.peerVersion).font(.caption)
        Button("导出 Windows 配对文件…") { Setup.export(model) }
        HStack {
          Button("测试横屏并恢复") { model.checkWide() }.disabled(
            model.sending || !model.wideReady || model.target == nil)
          Button("横屏记录") { NSWorkspace.shared.open(Validation.wideReport) }.disabled(
            !FileManager.default.fileExists(atPath: Validation.wideReport.path))
        }
        HStack {
          Button("检查 Windows 配置和画中画") { model.validate() }.disabled(model.sending)
          Button("检查记录") { NSWorkspace.shared.open(Validation.report) }.disabled(
            !FileManager.default.fileExists(atPath: Validation.report.path))
        }
      }
      HStack {
        Button {
          model.send("Dell", manual: true)
        } label: {
          Label("Mac 主工作", systemImage: "laptopcomputer").frame(maxWidth: .infinity)
        }.disabled(model.target == nil && model.parked == nil)
        Button {
          model.send("Restore", manual: true)
        } label: {
          Label("Windows 双屏", systemImage: "display.2").frame(maxWidth: .infinity)
        }
      }.controlSize(.large).disabled(model.sending)
      Text(model.windows).foregroundStyle(.secondary)
      HStack {
        Text("⌃⌥⌘1  回到 Mac")
        Spacer()
        Text("⌃⌥⌘2  切到 Windows")
      }.font(.caption).foregroundStyle(.secondary)
      Divider()
      if let id = model.target {
        HStack {
          Text("HKC T2752Q").fontWeight(.medium)
          Spacer()
          Text(model.link).foregroundStyle(.secondary)
        }
        if let mode = CGDisplayCopyDisplayMode(id) {
          Menu(mode.label) {
            if let preferred = choices(id).first(where: {
              $0.width == 2048 && $0.height == 1152 && $0.pixelWidth == 4096 && $0.refreshRate > 74
            }) {
              Button("常用 · 2048 × 1152 HiDPI 75 Hz") { model.change(preferred) }
              Divider()
            }
            ForEach(choices(id), id: \.ioDisplayModeID) { item in
              Button((mode.ioDisplayModeID == item.ioDisplayModeID ? "✓  " : "") + item.label) {
                model.change(item)
              }
            }
          }.disabled(
            !model.displays.contains(where: { CGDisplayIsBuiltin($0.id) != 0 })
              || !choices(id).contains(where: { $0.ioDisplayModeID == mode.ioDisplayModeID }))
        }
        HStack {
          Image(systemName: "sun.min")
          Brightness(model: model)
            .disabled(
              model.switching || model.busy || model.reading.level == nil
                || model.reading.maximum == nil)
          Image(systemName: "sun.max")
          Text(model.reading.level == nil ? "—" : "\(Int(model.level.rounded()))").monospacedDigit()
        }
        Text(
          model.busy
            ? "读取硬件中…"
            : [DeskProfile.macInput: "HDMI · Mac", DeskProfile.windowsInput: "DP · Windows"][
              model.reading.input ?? 0] ?? "当前输入源未知"
        )
        .font(.caption).foregroundStyle(.secondary)
      } else {
        Text(model.parked == nil ? "未识别到唯一活动的 HKC" : "HKC 正由 Windows 使用 · Mac 仅内屏")
      }
      Divider()
      HStack {
        if player.presented {
          Button {
            player.panel.close()
          } label: {
            Label("关闭画中画", systemImage: "pip.exit")
          }
        } else if player.closing {
          ProgressView().controlSize(.small)
          Text("正在恢复 Dell 单屏…").font(.caption)
        } else {
          Button {
            Player.shared.toggle(wide: true)
          } label: {
            Label("横屏画中画", systemImage: "pip")
          }
          .disabled(!model.wideReady || model.parked != nil || model.target == nil)
          Button {
            Player.shared.toggle(wide: false)
          } label: {
            Label("查看 Dell", systemImage: "rectangle.portrait")
          }
        }
        Spacer()
        Text("⌥⌘P").foregroundStyle(.secondary)
      }.disabled(model.sending || model.finishingWide)
      if !player.presented && !player.closing && !model.wideReady && model.parked == nil
        && model.windows != Bridge.describe("Wide")
      {
        Text("横屏需要 Windows 0.4.1 和 Mac 主工作模式").font(.caption).foregroundStyle(.secondary)
      }
      Toggle("自动切换（试验）", isOn: $model.auto).toggleStyle(.checkbox)
      Text("接入时让 Windows 释放 HKC，断开后尝试恢复双屏。手动切换会关闭自动化。").font(.caption).foregroundStyle(.secondary)
        .fixedSize(horizontal: false, vertical: true)
      if !model.message.isEmpty { Text(model.message).foregroundStyle(.orange) }
      HStack {
        Toggle("登录时启动", isOn: Binding(get: { model.startup }, set: model.login))
        Spacer()
        Button("退出") { NSApp.terminate(nil) }.keyboardShortcut("q")
      }
    }.padding(16).frame(width: 350)
      .onAppear {
        guard !CommandLine.arguments.contains("--inspect") else { return }
        model.refresh()
        model.send("Status")
      }
  }
}
@main struct DualDesk: App {
  @ObservedObject private var monitor = Monitor()
  init() {
    if CommandLine.arguments.contains("--park") { OutputLease.helper() }
    if CommandLine.arguments.contains("--guard") { runGuard() }
    if CommandLine.arguments.contains("--inspect") {
      print(Bridge.latest())
      let screens = panels()
      for s in screens { print(s.name, s.detail) }
      let targets = screens.filter(\.target)
      print(DeskProfile.shared, targets.count)
      if targets.count == 1 {
        print(transport())
        if CommandLine.arguments.contains("--ddc") {
          print(DDC.read(targets[0].id).description)
          print(choices(targets[0].id).map(\.label))
        }
      }
      if let index = CommandLine.arguments.firstIndex(of: "--preview"),
        index + 1 < CommandLine.arguments.count
      {
        let snapshot = Monitor()
        snapshot.windows = Bridge.latest()
        snapshot.wideReady =
          (try? String(
            contentsOf: Bridge.local.appendingPathComponent("capability.txt"), encoding: .utf8))?
          .hasPrefix("WidePip ") == true
        if CommandLine.arguments.contains("--ddc"), let target = snapshot.target {
          snapshot.reading = DDC.read(target)
          snapshot.level = Double(snapshot.reading.level ?? 0)
        }
        let renderer = ImageRenderer(
          content: Status(model: snapshot).background(Color(nsColor: .windowBackgroundColor)))
        renderer.scale = 2
        guard let image = renderer.cgImage,
          let png = NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
        else { exit(1) }
        do {
          try png.write(
            to: URL(fileURLWithPath: CommandLine.arguments[index + 1]), options: .withoutOverwriting
          )
        } catch { exit(1) }
      }
      exit(0)
    }
    if DeskProfile.read() == nil {
      guard Setup.configure() else { exit(0) }
    }
    Hub.shared.start()
    Player.shared.registerShortcut(monitor)
    monitor.refresh()
  }
  var body: some Scene {
    MenuBarExtra("DualDesk", systemImage: "rectangle.on.rectangle") {
      Status(model: monitor)
    }.menuBarExtraStyle(.window)
  }
}

struct Brightness: View {
  @ObservedObject var model: Monitor
  private var limit: Double { Double(max(2, model.reading.maximum ?? 100)) }
  var body: some View {
    GeometryReader { geo in
      let width = max(1, geo.size.width - 16)
      let progress = min(1, max(0, (model.level - 1) / (limit - 1)))
      ZStack(alignment: .leading) {
        Capsule().fill(Color.secondary.opacity(0.2)).frame(height: 6)
        Capsule().fill(Color.accentColor).frame(width: 8 + width * progress, height: 6)
        Circle().fill(.white).overlay(Circle().stroke(.black.opacity(0.12))).frame(
          width: 16, height: 16
        ).shadow(radius: 1, y: 1).offset(x: width * progress)
      }.frame(height: 26).contentShape(Rectangle())
        .gesture(
          DragGesture(minimumDistance: 0).onChanged { v in
            model.level = (1 + (limit - 1) * max(0, min(1, (v.location.x - 8) / width))).rounded()
          }.onEnded { _ in model.probe(Int(model.level)) })
    }.frame(height: 26).accessibilityElement().accessibilityLabel("HKC 亮度")
      .accessibilityValue(String(Int(model.level)))
      .accessibilityAdjustableAction { direction in
        model.probe(Int(min(limit, max(1, model.level + (direction == .increment ? 1 : -1)))))
      }
  }
}
