import AppKit

enum DeskSwitch {
  struct Result {
    let state: String
    let note: String
    init(_ state: String, _ note: String = "") {
      self.state = state
      self.note = note
    }
  }
  static func select(_ id: UInt32, _ desired: Int) -> Bool {
    guard isHKC(id), transport() == DeskProfile.transportName,
      [DeskProfile.macInput, DeskProfile.windowsInput].contains(desired)
    else { return false }
    let current = DDC.call(id, ["get", "input"])
    if current == String(desired) { return true }
    guard current == String(DeskProfile.macInput) || current == String(DeskProfile.windowsInput),
      DDC.call(id, ["max", "input"]) == String(DeskProfile.windowsInput)
    else {
      return false
    }
    _ = DDC.call(id, ["set", "input", String(desired)])
    for _ in 0..<4 {
      Thread.sleep(forTimeInterval: 0.5)
      if DDC.call(id, ["get", "input"]) == String(desired) { return true }
    }
    return false
  }
  static func perform(_ action: String, id: UInt32?, internalID: UInt32?) -> Result {
    if action == "Status" { return Result(Bridge.ask(action)) }
    if action == "Dell" {
      let restored = OutputLease.shared.resume()
      guard let id = restored ?? id, isHKC(id) else {
        return Result(Bridge.ask("Status"), "未识别到活动的 HKC")
      }
      let selected = select(id, DeskProfile.macInput)
      let status = Bridge.ask("Dell")
      if !selected && !select(id, DeskProfile.macInput) {
        return Result(status, "请用 HKC 按键选择 HDMI")
      }
      return Result(status)
    }
    guard action == "Restore" else { return Result("操作不可用") }
    if OutputLease.shared.parked != nil { return Result(Bridge.ask("Status")) }
    guard let id else { return Result(Bridge.ask("Restore")) }
    guard let internalID, CGDisplayIsBuiltin(internalID) != 0, CGDisplayIsActive(internalID) != 0,
      isHKC(id), transport() == DeskProfile.transportName,
      DDC.call(id, ["max", "input"]) == String(DeskProfile.windowsInput)
    else { return Result(Bridge.ask("Status"), "请先打开 Mac 内屏并检查 HKC 连接") }
    do {
      let before = try Hub.shared.exchange("Status")
      guard before == "Dell" || before == "Dual" else { return Result(Bridge.describe(before)) }
      let result = try Hub.shared.exchange("Restore")
      guard result == "Dual" else { return Result(Bridge.describe(result), "未确认双屏，保留 Mac 输入源") }
      if CGDisplayIsActive(internalID) != 0 && select(id, DeskProfile.windowsInput) {
        let parked = OutputLease.shared.pause(id, internalID: internalID)
        if parked { return Result(Bridge.describe(result)) }
        let hdmi = select(id, DeskProfile.macInput)
        let state = Bridge.ask("Dell")
        return Result(state, hdmi ? "Mac 外屏无法停用，已退回 HDMI，避免鼠标进入隐藏桌面" : "停用外屏失败，请在 HKC 上选择 HDMI")
      }
      _ = select(id, DeskProfile.macInput)
      let state = Bridge.ask(before == "Dell" ? "Dell" : "Status")
      return Result(state, "未确认 DP 输入，已尝试恢复 HDMI 和原布局")
    } catch { return Result("连接中断，请核实 Windows 布局", "未发送切源指令") }
  }
}
