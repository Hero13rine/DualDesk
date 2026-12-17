import AppKit
import CryptoKit
import Darwin

final class Stream: @unchecked Sendable {
  #if TESTING

    let bindHost = "127.0.0.1", peerHost = "127.0.0.1"
  #else

    let bindHost = DeskProfile.mac, peerHost = DeskProfile.windows
  #endif
  let wide: Bool
  let live: Bool
  let hd: Bool
  let benchmark: Bool
  init(wide: Bool = false, live: Bool? = nil, benchmark: Bool = false) {
    self.benchmark = benchmark
    self.hd = live != false && Hub.shared.details.hasPrefix("fast-hd-")
    self.wide = wide
    self.live = live ?? Hub.shared.details.hasPrefix("fast-")
  }
  private let writer = DispatchQueue(label: "dualdesk.remote-input", qos: .userInteractive)
  private var tx: (Int32, SymmetricKey)?
  private var seq: UInt64 = 0
  private final class Move: @unchecked Sendable {
    var data: Data
    init(_ data: Data) { self.data = data }
  }
  private var latest: Move?
  func event(_ op: UInt8, _ a: UInt16 = 0, _ b: UInt16 = 0) {
    guard live else { return }
    let packet = Data([op, UInt8(a >> 8), UInt8(a & 255), UInt8(b >> 8), UInt8(b & 255)])
    lock.withLock {
      guard !stop else { return }
      if op == 3 {
        if let latest {
          latest.data = packet
          return
        }
        let move = Move(packet)
        latest = move
        writer.async {
          let data = self.lock.withLock {
            if self.latest === move { self.latest = nil }
            return move.data
          }
          self.write(data)
        }
      } else {
        latest = nil
        writer.async { self.write(packet) }
      }
    }
  }
  private func write(_ packet: Data) {
    guard let (fd, key) = tx else { return }
    do {
      let sealed = try AES.GCM.seal(packet, using: key, nonce: nonce(seq))
      seq += 2
      let data = sealed.ciphertext + sealed.tag
      guard data.withUnsafeBytes({ Darwin.send(fd, $0.baseAddress, data.count, 0) }) == data.count
      else { throw Failure.network }
    } catch {
      tx = nil
      shutdown(fd, SHUT_RDWR)
    }
  }
  private let lock = NSLock()
  private var stop = false
  private var pending = [Data]()
  func close() {
    lock.withLock {
      if live && !stop {
        latest = nil
        writer.async {
          self.write(Data([13, 0, 0, 0, 0]))
          if let (fd, _) = self.tx { shutdown(fd, SHUT_RDWR) }
        }
      }
      stop = true
      pending.removeAll()
    }
  }
  func click(_ button: UInt8, _ x: Double, _ y: Double) {
    let a = UInt16(max(0, min(1, x)) * 65535)
    let b = UInt16(max(0, min(1, y)) * 65535)
    lock.withLock {
      if pending.count < 4 {
        pending.append(
          Data([button, UInt8(a >> 8), UInt8(a & 255), UInt8(b >> 8), UInt8(b & 255)]))
      }
    }
  }
  enum Failure: Error { case offline, network, invalid }
  private func nonce(_ n: UInt64) throws -> AES.GCM.Nonce {
    try AES.GCM.Nonce(
      data: Data(repeating: 0, count: 4) + withUnsafeBytes(of: n.bigEndian) { Data($0) })
  }
  private func receive(_ fd: Int32, _ count: Int) throws -> Data {
    var bytes = Data(count: count)
    let size = bytes.withUnsafeMutableBytes { recv(fd, $0.baseAddress, count, MSG_WAITALL) }
    guard size == count else { throw Failure.network }
    return bytes
  }
  func run(_ show: @escaping (Data) -> Void) throws {
    let listener = socket(AF_INET, SOCK_STREAM, 0)
    guard listener >= 0 else { throw Failure.network }
    defer { Darwin.close(listener) }
    var yes: Int32 = 1
    setsockopt(listener, SOL_SOCKET, SO_REUSEADDR, &yes, 4)
    var address = sockaddr_in()
    address.sin_family = sa_family_t(AF_INET)
    address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
    address.sin_port = DeskProfile.stream.bigEndian
    address.sin_addr.s_addr = inet_addr(bindHost)
    let bound = withUnsafePointer(to: &address) { p in
      p.withMemoryRebound(to: sockaddr.self, capacity: 1) { Darwin.bind(listener, $0, 16) }
    }
    guard bound == 0, listen(listener, 1) == 0 else { throw Failure.network }
    if lock.withLock({ stop }) { return }
    let mine = P256.KeyAgreement.PrivateKey()
    let action =
      hd
      ? (wide ? (benchmark ? "BenchHD:" : "SharpHD:") : "SharpPV:")
      : (live ? (wide ? "LivePip:" : "LiveAux:") : (wide ? "WidePip:" : "Preview:"))
    let reply = try Hub.shared.exchange(
      action
        + mine.publicKey.derRepresentation.base64EncodedString())
    guard Data(base64Encoded: reply)?.count == 91 else { throw Failure.invalid }
    var wait = pollfd(fd: listener, events: Int16(POLLIN), revents: 0)
    guard poll(&wait, 1, 6500) > 0 else { throw Failure.offline }
    var peer = sockaddr_in()
    var len: socklen_t = 16
    let fd = withUnsafeMutablePointer(to: &peer) { p in
      p.withMemoryRebound(to: sockaddr.self, capacity: 1) { accept(listener, $0, &len) }
    }
    guard fd >= 0 else { throw Failure.network }
    defer {
      writer.sync { tx = nil }
      Darwin.close(fd)
    }
    guard peer.sin_addr.s_addr == inet_addr(peerHost) else { throw Failure.invalid }
    var timeout = timeval(tv_sec: wide ? 25 : 4, tv_usec: 0)
    setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &timeout, socklen_t(MemoryLayout<timeval>.size))
    setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &yes, 4)
    guard let pub = Data(base64Encoded: reply) else { throw Failure.invalid }
    let shared = try mine.sharedSecretFromKeyAgreement(
      with: P256.KeyAgreement.PublicKey(derRepresentation: pub))
    let key = shared.withUnsafeBytes { SymmetricKey(data: SHA256.hash(data: Data($0))) }
    if live {
      var short = timeval(tv_sec: 1, tv_usec: 0)
      setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &short, socklen_t(MemoryLayout<timeval>.size))
      setsockopt(fd, IPPROTO_TCP, TCP_NODELAY, &yes, 4)
      writer.sync { tx = (fd, key) }
      event(0)
    }
    var n: UInt64 = 0
    while !lock.withLock({ stop }) {
      if !live {
        let action = lock.withLock {
          pending.isEmpty ? Data(repeating: 0, count: 5) : pending.removeFirst()
        }
        let sealed = try AES.GCM.seal(action, using: key, nonce: nonce(n))
        let msg = sealed.ciphertext + sealed.tag
        guard msg.withUnsafeBytes({ Darwin.send(fd, $0.baseAddress, msg.count, 0) }) == msg.count
        else { throw Failure.network }
      }
      let size = try receive(fd, 4).reduce(0) { ($0 << 8) + Int($1) }
      guard (17...(hd ? 16_000_000 : 2_000_000)).contains(size) else { throw Failure.invalid }
      let packet = try receive(fd, size)
      let box = try AES.GCM.SealedBox(
        nonce: nonce(n + 1), ciphertext: packet.dropLast(16), tag: packet.suffix(16))
      let plain = try AES.GCM.open(box, using: key)
      if live { event(10) }
      if !lock.withLock({ stop }) && !(hd && plain.count == 1 && plain.first == 0) { show(plain) }
      n += 2
    }
  }
}
