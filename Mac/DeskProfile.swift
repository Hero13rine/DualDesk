import Foundation

// Device-specific values verified on the current desk. No pairing material here.
enum DeskProfile {
  #if !DEVICES
  struct Network: Codable {
    let mac, windows: String
    static func local(_ ip: String) -> Bool {
      let parts = ip.split(separator: ".", omittingEmptySubsequences: false)
      guard parts.count == 4, parts.allSatisfy({ UInt8($0).map { String($0) } == String($0) })
      else { return false }
      let octets = parts.compactMap { Int($0) }
      return octets[0] == 10 || (octets[0] == 172 && (16...31).contains(octets[1]))
        || (octets[0] == 192 && octets[1] == 168)
    }
    var valid: Bool { mac != windows && Self.local(mac) && Self.local(windows) }
  }
  static var file: URL { Bridge.local.appendingPathComponent("network.json") }
  static func read() -> Network? {
    guard let data = try? Data(contentsOf: file),
      let info = try? JSONDecoder().decode(Network.self, from: data), info.valid
    else { return nil }
    return info
  }
  static let mac = read()?.mac ?? "127.0.0.1", windows = read()?.windows ?? "127.0.0.1"
  static let control: UInt16 = 43680, stream: UInt16 = 43681
  #endif
  static let vendor: UInt32 = 0x2163, model: UInt32 = 0x2773
  static let manufacturer = "HKC", primary = "DEL40F4", shared = "HKC2773"
  static let macInput = 1, windowsInput = 3
  static let transportName = "DP → HDMI"
}

// Signed Windows rectangles. Detect incorrect ordering independently of the UI and input provider.
struct DeskTopology {
  struct Rect {
    let w, h, x, y: Int
    init?(_ raw: Substring) {
      let values = raw.split(whereSeparator: { "x@,".contains($0) }).map { Int32($0) }
      guard values.count == 4, let a = values[0], let b = values[1], let c = values[2],
        let d = values[3],
        a > 0, b > 0, raw == "\(a)x\(b)@\(c),\(d)"
      else { return nil }
      (w, h, x, y) = (Int(a), Int(b), Int(c), Int(d))
    }
  }
  let primary: Rect
  let secondary: Rect?
  init?(_ details: String) {
    let parts = details.split(separator: " ")
    guard parts.count == 2 else { return nil }
    let rects = parts[1].split(separator: "/", omittingEmptySubsequences: false)
    guard (1...2).contains(rects.count), let first = Rect(rects[0]), first.x == 0, first.y == 0,
      first.w < first.h
    else { return nil }
    primary = first
    if rects.count == 2 {
      guard let second = Rect(rects[1]), second.w > second.h else { return nil }
      secondary = second
    } else {
      secondary = nil
    }
  }
  var wideReady: Bool { secondary?.x == primary.w && secondary?.y == 0 }
  var physicalReady: Bool {
    guard let s = secondary else { return false }
    return s.x + s.w == 0 && s.y < primary.h && s.y + s.h > 0
  }
}
