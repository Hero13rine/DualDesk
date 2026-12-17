import AppKit
import IOKit

struct Panel: Identifiable {
  let id: UInt32
  let name: String
  let detail: String
  let target: Bool
}

func transport() -> String {
  var iterator: io_iterator_t = 0
  guard
    IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching("AppleCLCD2"), &iterator)
      == KERN_SUCCESS
  else { return "未知" }
  defer { IOObjectRelease(iterator) }
  while true {
    let item = IOIteratorNext(iterator)
    if item == 0 { return "未知" }
    defer { IOObjectRelease(item) }
    func property(_ key: String) -> [String: Any]? {
      IORegistryEntryCreateCFProperty(item, key as CFString, kCFAllocatorDefault, 0)?
        .takeRetainedValue() as? [String: Any]
    }
    if let product = property("DisplayAttributes")?["ProductAttributes"] as? [String: Any],
      product["ManufacturerID"] as? String == DeskProfile.manufacturer,
      product["ProductID"] as? Int == Int(DeskProfile.model),
      let link = property("Transport"), let up = link["Upstream"] as? String,
      let down = link["Downstream"] as? String
    {
      return "\(up) → \(down)"
    }
  }
}

@MainActor func panels() -> [Panel] {
  NSScreen.screens.compactMap { screen in
    guard let id = screen.deviceDescription[.init("NSScreenNumber")] as? UInt32 else { return nil }
    let target =
      CGDisplayVendorNumber(id) == DeskProfile.vendor
      && CGDisplayModelNumber(id) == DeskProfile.model
    let main = CGDisplayIsMain(id) != 0 ? " · 主屏" : ""
    let name =
      target
      ? "HKC \(screen.localizedName)"
      : (CGDisplayIsBuiltin(id) != 0 ? "内建显示器" : screen.localizedName)
    let hz = CGDisplayCopyDisplayMode(id)?.refreshRate ?? 0
    let rate = hz > 0 ? " · \(hz.formatted()) Hz" : ""
    let size = screen.frame.size
    return Panel(
      id: id, name: name + main, detail: "逻辑 \(Int(size.width)) × \(Int(size.height))" + rate,
      target: target)
  }
}

func isHKC(_ id: UInt32) -> Bool {
  CGDisplayIsActive(id) != 0 && CGDisplayVendorNumber(id) == DeskProfile.vendor
    && CGDisplayModelNumber(id) == DeskProfile.model
}

struct Sample {
  var level: Int?
  var maximum: Int?
  var input: Int?
  var description: String {
    "亮度 \(level.map(String.init) ?? "未知") / \(maximum.map(String.init) ?? "未知") · 输入源 \(input.map(String.init) ?? "未知")"
  }
}

enum DDC {
  private static let bus = NSLock()
  static func call(_ id: UInt32, _ args: [String]) -> String? {
    bus.lock()
    defer { bus.unlock() }
    guard isHKC(id) else { return nil }
    let p = Process()
    let pipe = Pipe()
    p.executableURL = Bundle.main.bundleURL.appendingPathComponent("Contents/Helpers/m1ddc")
    p.arguments = ["display", "id=\(id)"] + args
    p.standardOutput = pipe
    p.standardError = FileHandle.nullDevice
    let done = DispatchSemaphore(value: 0)
    p.terminationHandler = { _ in done.signal() }
    do { try p.run() } catch { return nil }
    guard done.wait(timeout: .now() + 3) == .success else {
      if p.isRunning { p.terminate() }
      return nil
    }
    guard p.terminationStatus == 0, let data = try? pipe.fileHandleForReading.readToEnd() else {
      return nil
    }
    return String(decoding: data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines)
  }

  static func read(_ id: UInt32, set: Int? = nil) -> Sample {
    func value(_ action: String, _ key: String) -> Int? {
      call(id, [action, key]).flatMap(Int.init)
    }
    let max = value("max", "luminance")
    if let set, let max, (1...1000).contains(max), (1...max).contains(set) {
      _ = call(id, ["set", "luminance", String(set)])
      Thread.sleep(forTimeInterval: 0.18)
    }
    return Sample(level: value("get", "luminance"), maximum: max, input: value("get", "input"))
  }
}

func choices(_ id: UInt32) -> [CGDisplayMode] {
  let options = [kCGDisplayShowDuplicateLowResolutionModes: true] as CFDictionary
  let modes = CGDisplayCopyAllDisplayModes(id, options) as? [CGDisplayMode] ?? []
  return modes.filter {
    $0.isUsableForDesktopGUI() && $0.width >= 1280 && $0.width * 9 == $0.height * 16
      && $0.refreshRate >= 59
  }
  .sorted { ($0.pixelWidth, $0.refreshRate) > ($1.pixelWidth, $1.refreshRate) }
}

extension CGDisplayMode {
  var label: String {
    "\(width) × \(height) · \(refreshRate.formatted()) Hz" + (pixelWidth > width ? " · HiDPI" : "")
  }
}
