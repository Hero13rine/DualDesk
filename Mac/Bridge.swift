import CryptoKit
import Foundation

enum Bridge {
  #if TESTING
    static let local = URL(fileURLWithPath: "build/test")
  #else
    static let local = FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent(
      "Library/Application Support/DualDesk")
  #endif
  static func pairing(_ host: String) throws -> Data {
    let pub = try key().publicKey.derRepresentation.base64EncodedString()
    return Data(("DualDesk/1\n" + host + "\n" + pub + "\n").utf8)
  }
  static func key() throws -> P256.Signing.PrivateKey {
    let file = local.appendingPathComponent("controller.key")
    let fm = FileManager.default
    try fm.createDirectory(
      at: local, withIntermediateDirectories: true, attributes: [.posixPermissions: 0o700])
    if !fm.fileExists(atPath: file.path) {
      try P256.Signing.PrivateKey().rawRepresentation.write(to: file, options: .withoutOverwriting)
      try fm.setAttributes([.posixPermissions: 0o600], ofItemAtPath: file.path)
    }
    return try P256.Signing.PrivateKey(rawRepresentation: Data(contentsOf: file))
  }

  static func request(_ action: String) throws -> String {
    let body = "\(Int(Date().timeIntervalSince1970))|\(UUID().uuidString)|\(action)"
    let signature = try key().signature(for: Data(body.utf8)).rawRepresentation
      .base64EncodedString()
    return body + "|" + signature
  }

  static let statusFile = local.appendingPathComponent("last-status.txt")
  static func latest() -> String {
    guard let text = try? String(contentsOf: statusFile, encoding: .utf8),
      let stamp = try? statusFile.resourceValues(forKeys: [.contentModificationDateKey])
        .contentModificationDate,
      abs(stamp.timeIntervalSinceNow) < 12
    else { return "暂无近期 Windows 状态" }
    return text
  }
  static func describe(_ result: String) -> String {
    switch result {
    case "Wide": return "Windows 已连接 · Dell + 画中画横屏"
    case "Dell": return "Windows 已连接 · 仅 Dell 竖屏"
    case "Dual": return "Windows 已连接 · Dell 主屏 + HKC"
    case "Missing": return "请先在 Windows 设置中启用双屏，HKC 放在 Dell 左侧"
    case "Blocked": return "Windows 已连接 · 布局异常，已暂停切换"
    case "Failed": return "布局校验或切换失败，请检查 Windows 屏幕设置"
    default: return "未能确认 Windows 布局"
    }
  }
  static func ask(_ action: String) -> String {
    do {
      let result = try Hub.shared.exchange(action)
      return describe(result)
    } catch Hub.Failure.offline { return "等待 Windows 连接 · \(DeskProfile.windows)" } catch Hub
      .Failure.identity
    { return "Windows 身份校验失败" } catch { return "连接中断，请刷新核实布局" }
  }
}

final class Hub: @unchecked Sendable {
  static let shared = Hub()
  enum Failure: Error { case offline, network, identity }
  private let lock = NSLock()
  struct Mode {
    let action: String
    let receipt: String?
    func confirm(_ success: Bool) {
      guard let receipt else { return }
      _ = try? Hub.shared.exchange((success ? "OK1:" : "NO1:") + receipt)
    }
  }
  private var requested: Mode?
  func takeMode() -> Mode? {
    lock.withLock {
      defer { requested = nil }
      return requested
    }
  }
  private var diagnostics = ""
  var details: String { lock.withLock { diagnostics } }
  private var wideCapable = false
  var supportsWide: Bool { lock.withLock { wideCapable && client >= 0 } }
  private var client: Int32 = -1
  #if TESTING
    private let host = "127.0.0.1", peer = "127.0.0.1"
    private let pin = URL(fileURLWithPath: "build/test/peer.der")
  #else
    private let host = DeskProfile.mac, peer = DeskProfile.windows
    private let pin = Bridge.local.appendingPathComponent("peer.der")
  #endif

  func start() {
    DispatchQueue.global(qos: .utility).async {
      while true {
        self.listenForAgent()
        Thread.sleep(forTimeInterval: 3)
      }
    }
  }
  private func listenForAgent() {
    let listener = socket(AF_INET, SOCK_STREAM, 0)
    guard listener >= 0 else { return }
    defer { Darwin.close(listener) }
    var yes: Int32 = 1
    setsockopt(listener, SOL_SOCKET, SO_REUSEADDR, &yes, 4)
    var address = sockaddr_in()
    address.sin_family = sa_family_t(AF_INET)
    address.sin_len = 16
    address.sin_port = DeskProfile.control.bigEndian
    address.sin_addr.s_addr = inet_addr(host)
    let bound = withUnsafePointer(to: &address) { p in
      p.withMemoryRebound(to: sockaddr.self, capacity: 1) { Darwin.bind(listener, $0, 16) }
    }
    guard bound == 0, listen(listener, 2) == 0 else { return }
    while true {
      var addr = sockaddr_in()
      var len: socklen_t = 16
      let fd = withUnsafeMutablePointer(to: &addr) { p in
        p.withMemoryRebound(to: sockaddr.self, capacity: 1) { accept(listener, $0, &len) }
      }
      guard fd >= 0 else { return }
      guard addr.sin_addr.s_addr == inet_addr(peer) else {
        Darwin.close(fd)
        continue
      }
      setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &yes, 4)
      lock.withLock {
        if client >= 0 { Darwin.close(client) }
        requested = nil
        diagnostics = ""
        wideCapable = false
        client = fd
      }
      NotificationCenter.default.post(name: .init("DualDeskConnected"), object: nil)
    }
  }

  func exchange(_ action: String) throws -> String {
    lock.lock()
    defer { lock.unlock() }
    requested = nil
    guard client >= 0 else { throw Failure.offline }
    do {
      let line = try Bridge.request(action)
      let id = line.split(separator: "|")[1]
      let bytes = Data((line + "\n").utf8)
      var timeout = timeval(tv_sec: action == "Status" ? 4 : 26, tv_usec: 0)
      setsockopt(client, SOL_SOCKET, SO_SNDTIMEO, &timeout, socklen_t(MemoryLayout<timeval>.size))
      guard
        bytes.withUnsafeBytes({ Darwin.send(client, $0.baseAddress, bytes.count, 0) })
          == bytes.count
      else { throw Failure.network }
      var data = Data()
      var byte: UInt8 = 0
      let end = ProcessInfo.processInfo.systemUptime + Double(timeout.tv_sec)
      while true {
        let remain = end - ProcessInfo.processInfo.systemUptime
        var p = pollfd(fd: client, events: Int16(POLLIN), revents: 0)
        guard remain > 0, data.count < 1024, poll(&p, 1, Int32(remain * 1000)) > 0,
          recv(client, &byte, 1, 0) == 1
        else { throw Failure.network }
        if byte == 10 { break }
        data.append(byte)
      }
      let parts = String(decoding: data, as: UTF8.self).split(separator: "|").map(String.init)
      guard parts.count == 4, parts[0] == id, let pub = Data(base64Encoded: parts[2]),
        let raw = Data(base64Encoded: parts[3]),
        let key = try? P256.Signing.PublicKey(derRepresentation: pub),
        let sig = try? P256.Signing.ECDSASignature(rawRepresentation: raw),
        key.isValidSignature(sig, for: Data((parts[0] + "|" + parts[1]).utf8))
      else { throw Failure.identity }
      let paired = FileManager.default.fileExists(atPath: pin.path)
      if paired {
        guard try Data(contentsOf: pin) == pub else { throw Failure.identity }
      } else {
        guard action == "Status" else { throw Failure.identity }
        try pub.write(to: pin, options: .withoutOverwriting)
      }
      guard action == "Status" else { return parts[1] }
      let fields = parts[1].components(separatedBy: "~")
      if paired && fields.count == 4 && ["DellWide2", "Dual"].contains(fields[0])
        && ["Dell", "Restore"].contains(fields[3])
      {
        requested = Mode(action: fields[3], receipt: fields[1].hasPrefix("fast-hd-v100-") ? String(id) : nil)
      }
      diagnostics = (3...4).contains(fields.count) ? fields[1] + " " + fields[2] : ""
      let single = ["DellWide", "DellWide2"].contains(fields[0])
      wideCapable = single || fields[0] == "Wide" || (wideCapable && fields[0] == "Dual")
      return single ? "Dell" : fields[0]
    } catch {
      Darwin.close(client)
      client = -1
      throw error
    }
  }
}
