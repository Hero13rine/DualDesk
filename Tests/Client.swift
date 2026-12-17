import AppKit

@main struct Client {
  static func main() throws {
    let right = DeskTopology("stream 1080x1920@0,0/2560x1440@1080,0")!
    let left = DeskTopology("stream 1080x1920@0,0/2560x1440@-2560,0")!
    precondition(right.wideReady && !right.physicalReady && left.physicalReady && !left.wideReady)
    precondition(DeskTopology("stream 1080x1920@0,0/2560x1440@-2560,1920")?.physicalReady == false)
    precondition(DeskTopology("stream malformed") == nil)
    print("PASS actual Dell and HKC coordinates, gaps and malformed layouts")
    for i in 0..<4 {
      let ctx = CGContext(
        data: nil, width: 2560, height: 360, bitsPerComponent: 8, bytesPerRow: 10240,
        space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue)!
      ctx.setFillColor(gray: CGFloat(i) / 3, alpha: 1)
      ctx.fill(CGRect(x: 0, y: 0, width: 2560, height: 360))
      let jpeg = NSBitmapImageRep(cgImage: ctx.makeImage()!).representation(
        using: .jpeg, properties: [.compressionFactor: 0.9])!
      try jpeg.write(to: URL(fileURLWithPath: "build/test/tile\(i).jpg"))
    }
    Hub.shared.start()
    Thread.sleep(forTimeInterval: 1)
    let actual = try Hub.shared.exchange("Status")
    precondition(Hub.shared.takeMode() == nil)
    _ = try Hub.shared.exchange("Status")
    precondition(Hub.shared.takeMode()?.action == "Dell" && Hub.shared.takeMode() == nil)
    _ = try Hub.shared.exchange("Status")
    precondition(Hub.shared.takeMode() == nil)
    _ = try Hub.shared.exchange("Status")
    let request = Hub.shared.takeMode()
    precondition(request?.action == "Restore" && request?.receipt != nil)
    let ack = try Hub.shared.exchange("OK1:" + request!.receipt!)
    precondition(ack == "Received")
    _ = try Hub.shared.exchange("Status")
    precondition(Hub.shared.takeMode() == nil)
    precondition(
      !DeskProfile.Network.local("127.0.0.1") && !DeskProfile.Network.local("0.0.0.0")
        && !DeskProfile.Network.local("172.32.1.1") && DeskProfile.Network.local("10.0.0.1"))
    print("PASS mode requests: first contact ignored, Dell and Restore only, consume once")
    let dual = try Hub.shared.exchange("Restore")
    let single = try Hub.shared.exchange("Dell")
    precondition(actual == "Dell" && dual == "Dual" && single == "Dell")
    print("PASS persistent connection and signed replies")
    let s = Stream(live: false)
    var frames = 0
    try s.run { data in
      precondition(NSImage(data: data) != nil)
      frames += 1
      if frames == 1 { s.click(1, 0.25, 0.5) }
      if frames == 2 { s.close() }
    }
    precondition(frames == 2)
    print("PASS encrypted preview and click roundtrip")
    Thread.sleep(forTimeInterval: 0.4)
    precondition(Hub.shared.supportsWide && Hub.shared.details == "fast-idle 1080x1920@0,0")
    let wide = Stream(wide: true, live: false)
    var count = 0
    try wide.run { data in
      precondition(NSImage(data: data) != nil)
      count += 1
      if count == 1 { wide.click(1, 0.25, 0.5) }
      if count == 2 { wide.close() }
    }
    precondition(count == 2)
    print("PASS WidePip capability and encrypted transport (mock image)")
    Thread.sleep(forTimeInterval: 0.3)
    let fast = Stream(wide: true)
    precondition(fast.live)
    var decoded = 0
    let start = Date()
    try fast.run { bytes in
      precondition(NSImage(data: bytes) != nil)
      decoded += 1
      if decoded == 2 {
        for op: UInt8 in [3, 4, 3, 5, 8, 9, 11, 12, 13] { fast.event(op, 400, 800) }
      }
      if decoded == 120 { fast.close() }
    }
    Thread.sleep(forTimeInterval: 0.15)
    precondition(decoded == 120 && FileManager.default.fileExists(atPath: "build/test/live.ok"))
    print("PASS live 120 frames, ordered events and release", Date().timeIntervalSince(start))
    let status = try Hub.shared.exchange("Status")
    let sharp = Stream(wide: true)
    precondition(status == "Dell" && sharp.hd)
    let decoder = FrameDecoder()
    var full = 0
    try sharp.run { bytes in
      guard let image = decoder.decode(bytes) else { fatalError("HD decode") }
      precondition(image.width == 2560 && image.height == 1440)
      if full == 0 {
        precondition(FrameDecoder().decode(Data(bytes.dropLast())) == nil)
        let bits = image.dataProvider!.data!
        let ptr = CFDataGetBytePtr(bits)!
        precondition(ptr[0] < 6 && ptr[image.bytesPerRow * 1400] > 248)
      } else {
        precondition(FrameDecoder().decode(bytes) == nil)
      }
      full += 1
      if full == 60 { sharp.close() }
    }
    precondition(full == 60)
    print(
      "PASS 2560x1440 full frame, unchanged heartbeat, 59 incremental frames, vertical order, invalid packet"
    )
  }
}
