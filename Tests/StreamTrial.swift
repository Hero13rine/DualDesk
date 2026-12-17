import AppKit

// Explicit hardware trial. Exit without the normal close handshake to exercise crash recovery.
@main struct StreamTrial {
  static func main() throws {
    guard CommandLine.arguments == [CommandLine.arguments[0], "--live-interrupt"] else {exit(2)}
    let hub = Hub.shared
    hub.start()
    for _ in 0..<60 {
      if (try? hub.exchange("Status")) == "Dell" {break}
      Thread.sleep(forTimeInterval:0.25)
    }
    guard (try? hub.exchange("Status")) == "Dell", hub.details.hasPrefix("fast-hd-v100-"),
      isHKC(CGMainDisplayID()), DDC.call(CGMainDisplayID(), ["get","input"]) == "1" else {exit(3)}
    let stream = Stream(wide:true, benchmark:true)
    let decoder = FrameDecoder()
    var frames = 0
    var start = Date()
    var last = start
    try stream.run { data in
      guard let image = decoder.decode(data), image.width == 2560, image.height == 1440 else {exit(4)}
      frames += 1
      if frames == 1 {start = Date(); last = start}
      if Date().timeIntervalSince(last) >= 5 {
        guard (try? hub.exchange("Status")) == "Wide", DeskTopology(hub.details)?.wideReady == true
        else {exit(5)}
        last = Date()
        print(frames, last.timeIntervalSince(start), hub.details)
        fflush(stdout)
        if last.timeIntervalSince(start) >= 60 { _exit(0) }
      }
    }
    exit(6)
  }
}
