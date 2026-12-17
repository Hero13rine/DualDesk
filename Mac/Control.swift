import ServiceManagement
import SwiftUI

@MainActor final class Monitor: ObservableObject {
  @Published var displays = panels()
  @Published var link = transport()
  @Published var reading = Sample()
  @Published var level = 0.0
  @Published var busy = false
  @Published var sending = false
  @Published var windows = "正在检查 Windows…"
  @Published var peerVersion = "待连接"
  @Published var message = ""
  @Published var auto = UserDefaults.standard.bool(forKey: "automatic") {
    didSet {
      UserDefaults.standard.set(auto, forKey: "automatic")
      pending?.cancel()
    }
  }
  @Published var startup = SMAppService.mainApp.status == .enabled
  @Published var expanded = false
  @Published var parked: UInt32?
  @Published var wideReady = false
  @Published var switching = false
  private var queued: String?
  private var pending: Task<Void, Never>?
  private var suspended = false
  private var locked = false
  private var stableAfter = Date()
  private var generation = 0
  var target: UInt32? {
    let matches = displays.filter(\.target)
    return matches.count == 1 ? matches.first?.id : nil
  }

  private var verifyFast = CommandLine.arguments.contains("--verify-hd")
  private var verifyNew = CommandLine.arguments.contains("--verify-upgrade")
  private var verifyWide = CommandLine.arguments.contains("--verify-wide")
  func checkWide() {
    guard !sending, let id = target, !Player.shared.panel.isVisible, !locked, !suspended else {
      return
    }
    verifyWide = false
    verifyNew = false
    verifyFast = false
    sending = true
    message = "正在测试横屏和关闭后恢复…"
    Task {
      message = await Task.detached { Validation.wide(id) }.value
      sending = false
      if let next = queued {
        queued = nil
        send(next, manual: true)
      }
    }
  }
  private var verifyOnce = CommandLine.arguments.contains("--validate-on-connect")
  private let recovery = ReturnPanel()
  private var timer: Timer?
  func validate() {
    guard !sending, !Player.shared.panel.isVisible else { return }
    sending = true
    message = "正在校验 Windows 配置和画中画…"
    Task {
      message = await Task.detached { Validation.run() }.value
      sending = false
      if let next = queued {
        queued = nil
        send(next, manual: true)
      }
    }
  }
  @objc nonisolated func connected() { Task { @MainActor in self.send("Status") } }
  init() {
    NotificationCenter.default.addObserver(
      self, selector: #selector(connected), name: .init("DualDeskConnected"), object: nil)
    timer = Timer.scheduledTimer(withTimeInterval: 2, repeats: true) { [weak self] _ in
      Task { @MainActor in
        guard let self, !self.suspended else { return }
        self.send("Status")
      }
    }
    NotificationCenter.default.addObserver(
      self, selector: #selector(changed), name: NSApplication.didChangeScreenParametersNotification,
      object: nil)
    let center = NSWorkspace.shared.notificationCenter
    for event in [
      NSWorkspace.willSleepNotification, NSWorkspace.screensDidSleepNotification,
      NSWorkspace.sessionDidResignActiveNotification,
    ] {
      center.addObserver(self, selector: #selector(sleeping), name: event, object: nil)
    }
    for event in [
      NSWorkspace.didWakeNotification, NSWorkspace.screensDidWakeNotification,
      NSWorkspace.sessionDidBecomeActiveNotification,
    ] {
      center.addObserver(self, selector: #selector(waking), name: event, object: nil)
    }
    let dc = DistributedNotificationCenter.default()
    dc.addObserver(
      self, selector: #selector(lockSession), name: .init("com.apple.screenIsLocked"), object: nil)
    dc.addObserver(
      self, selector: #selector(unlockSession), name: .init("com.apple.screenIsUnlocked"),
      object: nil)
  }
  @objc func lockSession() {
    locked = true
    sleeping()
  }
  @objc func unlockSession() {
    locked = false
    waking()
  }
  @objc func sleeping() {
    suspended = true
    queued = nil
    afterWide = nil
    finishingWide = false
    if Player.shared.presented { Player.shared.panel.close() }
    else { Player.shared.disconnect() }
    pending?.cancel()
  }
  @objc func waking() {
    stableAfter = Date().addingTimeInterval(15)
    suspended = false
    pending?.cancel()
    refresh()
  }
  @objc func changed() {
    let before = target != nil
    refresh()
    let attached = target != nil
    guard !switching, parked == nil, before != attached else { return }
    pending?.cancel()
    guard auto, !locked, !suspended, Date() > stableAfter else { return }
    pending = Task {
      try? await Task.sleep(for: .seconds(attached ? 4 : 12))
      guard !Task.isCancelled, auto, !locked, !suspended, !sending, Date() > stableAfter,
        (target != nil) == attached, displays.filter(\.target).count <= 1,
        let session = CGSessionCopyCurrentDictionary() as? [String: Any],
        session["CGSSessionScreenIsLocked"] as? Bool != true,
        session["kCGSSessionOnConsoleKey"] as? Bool == true
      else { return }
      if !attached
        && (transport() != "未知" || !displays.contains(where: { CGDisplayIsBuiltin($0.id) != 0 }))
      {
        return
      }
      send(attached ? "Dell" : "Restore")
    }
  }
  func refresh() {
    generation += 1
    parked = OutputLease.shared.parked
    displays = panels()
    link = transport()
    if target == nil {
      recovery.update(model: self, input: parked == nil ? nil : DeskProfile.windowsInput)
    }
    reading = Sample()
    probe()
  }
  @Published var finishingWide = false
  private var afterWide: String?
  func finishedWide(_ state: String) {
    let next = afterWide
    afterWide = nil
    finishingWide = false
    if state == "Dell" {
      message = ""
      send(next ?? "Status", manual: next != nil)
    } else if next == "Dell" || state == "Dual" && next != nil {
      send(next ?? "Dell", manual: true)
    } else {
      message = "未确认画中画收尾，请检查 Windows 是否已恢复仅 Dell"
      send("Status")
    }
  }
  func send(_ action: String, manual: Bool = false, request: Hub.Mode? = nil) {
    guard !suspended, !locked || action == "Status" else { return }
    guard action != "Dell" || target != nil || parked != nil else { return }
    if action != "Status" && (Player.shared.inWideSession || Player.shared.closing) {
      guard manual, !locked else { return }
      auto = false
      afterWide = action
      finishingWide = true
      message = "正在关闭横屏并等待 Dell 恢复…"
      if Player.shared.inWideSession { Player.shared.panel.close() }
      return
    }
    if sending {
      if manual && (!switching || action == "Dell") { queued = action }
      return
    }
    switching = action != "Status"
    let id = target ?? parked
    let internalID = displays.first(where: { CGDisplayIsBuiltin($0.id) != 0 })?.id
    if manual { auto = false }
    if action != "Status" {
      stableAfter = Date().addingTimeInterval(35)
      pending?.cancel()
    }
    sending = true
    if action != "Status" { windows = "正在切换并核实布局…" }
    Task {
      let outcome = await Task.detached {
        let outcome = DeskSwitch.perform(action, id: id, internalID: internalID)
        if let request {
          let expected = action == "Dell" ? "Dell" : "Dual"
          let state = try? Hub.shared.exchange("Status")
          let layout = DeskTopology(Hub.shared.details)
          let matched = action == "Dell" ? (layout != nil && layout?.secondary == nil && OutputLease.shared.parked == nil)
            : (layout?.physicalReady == true && OutputLease.shared.parked != nil)
          request.confirm(outcome.note.isEmpty && state == expected && matched && outcome.state == Bridge.describe(expected))
        }
        return outcome
      }.value
      let result = outcome.state
      if action == "Status" {
        peerVersion = !result.hasPrefix("Windows 已连接") ? "待连接" :
          (Hub.shared.details.hasPrefix("fast-hd-v100-") ? "1.0.0" : "旧版或未知")
      }
      var accepted: Hub.Mode?
      wideReady =
        Hub.shared.supportsWide && !Hub.shared.details.isEmpty && result == Bridge.describe("Dell")
      let capability = Bridge.local.appendingPathComponent("capability.txt")
      let label =
        (wideReady ? "WidePip " : (Hub.shared.supportsWide ? "Agent " : "basic or offline "))
        + Hub.shared.details
      if (try? String(contentsOf: capability, encoding: .utf8)) != label {
        try? label.write(to: capability, atomically: true, encoding: .utf8)
      }
      if parked != nil && OutputLease.shared.parked == nil { refresh() }
      if action == "Status" {
        let remote = Hub.shared.takeMode()
        if parked != nil && result == Bridge.describe("Dell") && remote == nil {
          queued = "Dell"
        } else if let remote, queued == nil, !locked, !suspended, !Player.shared.presented,
          !Player.shared.closing, !finishingWide, target != nil || parked != nil,
          let session = CGSessionCopyCurrentDictionary() as? [String: Any],
          session["CGSSessionScreenIsLocked"] as? Bool != true,
          session["kCGSSessionOnConsoleKey"] as? Bool == true
        {
          queued = remote.action
          accepted = remote
        } else if let remote {
          Task.detached { remote.confirm(false) }
        }
      }
      if switching {
        message = outcome.note
        switching = false
        refresh()
      }
      if action == "Status", result == Bridge.describe("Dual"), parked != nil,
        let layout = DeskTopology(Hub.shared.details), !layout.physicalReady
      {
        message = "Windows 屏幕排列有变化，请确认 HKC 在 Dell 左侧"
      }
      if windows != result || Bridge.latest() != result {
        try? result.write(to: Bridge.statusFile, atomically: true, encoding: .utf8)
      }
      windows = result
      sending = false
      if let next = queued {
        queued = nil
        send(next, manual: true, request: accepted)
        return
      }
      if ((verifyFast && Hub.shared.details.hasPrefix("fast-hd-")) || verifyWide
        || (verifyNew && !Hub.shared.details.isEmpty)) && wideReady
        && action == "Status" && result == Bridge.describe("Dell")
      {
        checkWide()
        return
      }
      if verifyOnce && result.contains("Windows 已连接") {
        verifyOnce = false
        validate()
      }
    }
  }
  func probe(_ value: Int? = nil) {
    guard !switching, !busy, let id = target else { return }
    busy = true
    let current = generation
    Task {
      let result = await Task.detached { DDC.read(id, set: value) }.value
      busy = false
      guard current == generation else {
        probe()
        return
      }
      reading = result
      recovery.update(model: self, input: result.input)
      level = Double(result.level ?? 0)
      if let value { message = value == result.level ? "" : "亮度未确认，已显示实际读数" }
    }
  }
  func login(_ enabled: Bool) {
    do {
      if enabled {
        try SMAppService.mainApp.register()
      } else {
        try SMAppService.mainApp.unregister()
      }
    } catch { message = "登录项设置失败，请检查系统设置" }
    startup = SMAppService.mainApp.status == .enabled
    if SMAppService.mainApp.status == .requiresApproval { message = "请在系统设置允许登录项" }
  }
  func change(_ mode: CGDisplayMode) {
    guard let id = target, let old = CGDisplayCopyDisplayMode(id),
      old.ioDisplayModeID != mode.ioDisplayModeID,
      displays.contains(where: { CGDisplayIsBuiltin($0.id) != 0 })
    else { return }
    pending?.cancel()
    stableAfter = Date().addingTimeInterval(35)
    guard choices(id).contains(where: { $0.ioDisplayModeID == old.ioDisplayModeID }) else { return }
    let child = Process()
    let pipe = Pipe()
    child.executableURL = Bundle.main.executableURL
    child.arguments = ["--guard", String(id), String(old.ioDisplayModeID)]
    child.standardInput = pipe
    do { try child.run() } catch {
      message = "无法启动回退保护"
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
    refresh()
  }
}

func runGuard() -> Never {
  let args = CommandLine.arguments
  guard args.count == 4, let id = UInt32(args[2]), let old = Int32(args[3]) else { exit(2) }
  var descriptor = pollfd(fd: STDIN_FILENO, events: Int16(POLLIN), revents: 0)
  var byte: UInt8 = 0
  if poll(&descriptor, 1, 17000) > 0 && read(STDIN_FILENO, &byte, 1) == 1 && byte == 1 { exit(0) }
  if isHKC(id), let mode = choices(id).first(where: { $0.ioDisplayModeID == old }),
    CGDisplayCopyDisplayMode(id)?.ioDisplayModeID != old
  {
    exit(CGDisplaySetDisplayMode(id, mode, nil) == .success ? 0 : 1)
  }
  exit(0)
}
