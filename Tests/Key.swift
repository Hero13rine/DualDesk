import Foundation

@main struct Keys {
  static func main() throws {
    #if TESTING
      try Bridge.pairing("127.0.0.1").write(to: URL(fileURLWithPath: "build/test/mock.pair"))
      try Bridge.request("Status").write(
        toFile: "build/request.txt", atomically: true, encoding: .utf8)
    #else
      guard let host = DeskProfile.read()?.mac else { exit(1) }
      try Bridge.pairing(host).write(
        to: URL(fileURLWithPath: "build/release/DualDesk.pair"), options: .atomic)
    #endif
  }
}
