import AppKit
import ImageIO

enum Validation {
  static let report = Bridge.local.appendingPathComponent("validation.txt")
  static let wideReport = Bridge.local.appendingPathComponent("wide-validation.txt")
  static func wide(_ id: UInt32) -> String {
    var lines = [String]()
    func record(_ line: String) {
      lines.append(ISO8601DateFormatter().string(from: Date()) + " " + line)
      try? lines.joined(separator: "\n").write(to: wideReport, atomically: true, encoding: .utf8)
    }
    guard isHKC(id), DDC.call(id, ["get", "input"]) == String(DeskProfile.macInput),
      (try? Hub.shared.exchange("Status")) == "Dell", Hub.shared.supportsWide
    else { return "请先恢复 Mac 主工作模式并连接新版 Windows" }
    record("Dell only, HKC HDMI " + Hub.shared.details)
    let stream = Stream(wide: true, benchmark: true)
    let decoder = FrameDecoder()
    let width = stream.hd ? 2560 : 1280
    let height = stream.hd ? 1440 : 720
    var frames = 0
    let goal = stream.live ? 300 : 12
    var firstFrame = 0.0
    var lastFrame = 0.0
    var gaps = [Double]()
    var payload = 0
    var activeHDMI = false
    var streaming = false
    let start = Date()
    do {
      try stream.run { data in
        if let frame = decoder.decode(data), frame.width == width && frame.height == height {
          frames += 1
          let now = ProcessInfo.processInfo.systemUptime
          if frames == 1 { firstFrame = now } else { gaps.append((now - lastFrame) * 1000) }
          lastFrame = now
          payload += data.count
        }
        if frames == 0 {
          stream.close()
          return
        }
        if frames == 1 {
          let value = DDC.call(id, ["get", "input"])
          activeHDMI = value == String(DeskProfile.macInput)
          record("Active input: " + (value ?? "unknown"))
          let active = try? Hub.shared.exchange("Status")
          streaming = active == "Wide" && DeskTopology(Hub.shared.details)?.wideReady == true
          record("During: " + (active ?? "unknown") + " " + Hub.shared.details)
        }
        if frames >= goal || Date().timeIntervalSince(start) > 25 { stream.close() }
      }
    } catch { record("Stream ended: \(error)") }
    record("Decoded \(frames)/\(goal) (\(width)x\(height))")
    if stream.live && frames > 1 {
      let duration = max(0.001, lastFrame - firstFrame)
      record(
        String(
          format: "%.1f fps, %.1f Mbps, p95 %.1f ms", Double(frames - 1) / duration,
          Double(payload) * 8.0 / duration / 1e6, gaps.sorted()[Int(Double(gaps.count - 1) * 0.95)])
      )
    }
    var after: String?
    for _ in 0..<40 {
      Thread.sleep(forTimeInterval: 0.5)
      after = try? Hub.shared.exchange("Status")
      if after == "Dell" { break }
    }
    record("After: " + (after ?? "unknown") + " " + Hub.shared.details)
    let ok = DeskSwitch.select(id, DeskProfile.macInput)
    if after == "Dual" { _ = Bridge.ask("Dell") }
    return frames == goal && activeHDMI && streaming && ok && after == "Dell"
      ? "横屏测试通过，已恢复仅 Dell" : "横屏测试未通过，请查看检查记录"
  }
  static func run() -> String {
    var lines: [String] = []
    func record(_ line: String) {
      lines.append("\(ISO8601DateFormatter().string(from: Date())) \(line)")
      try? lines.joined(separator: "\n").write(to: report, atomically: true, encoding: .utf8)
    }
    do {
      let state = try Hub.shared.exchange("Status")
      record("Status: " + state)
      guard ["Dell", "Dual"].contains(state) else { return "Windows 布局待检查" }
      var ok = true
      for op in ["Check", "TestRestore"] {
        let result = try Hub.shared.exchange(op)
        record(op + ": " + result)
        if result != "Validated" { ok = false }
      }
      let stream = Stream()
      let decoder = FrameDecoder()
      var frames = 0
      let started = Date()
      do {
        try stream.run { data in
          if let image = decoder.decode(data),
            image.width == (stream.hd ? 1080 : 540) && image.height == (stream.hd ? 1920 : 960)
          {
            frames += 1
          }
          if frames >= 12 || Date().timeIntervalSince(started) > 5 { stream.close() }
        }
      } catch { record("Preview unavailable: \(error)") }
      record(
        "Decoded \(frames)/12 (\(stream.hd ? "1080x1920":"540x960")), elapsed \(Date().timeIntervalSince(started)) s"
      )
      let after = try Hub.shared.exchange("Status")
      record("Status after: " + after)
      return ok && frames == 12 && after == state ? "两项配置校验通过，画中画正常" : "联调未全部通过，请查看诊断记录"
    } catch {
      record("Connection: \(error)")
      return "联调中断，请检查连接"
    }
  }
}
