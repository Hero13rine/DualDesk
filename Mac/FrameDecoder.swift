import AppKit
import ImageIO

// One decoder per authenticated stream. The four horizontal bands are always in top-to-bottom order.
final class FrameDecoder {
  private final class Band: @unchecked Sendable {
    var frame: CGImage?
  }
  private let bands = (0..<4).map { _ in Band() }
  private static func image(_ data: Data, _ width: Int = 0, _ height: Int = 0) -> CGImage? {
    guard let source = CGImageSourceCreateWithData(data as CFData, nil),
      let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
      let w = properties[kCGImagePropertyPixelWidth] as? Int,
      let h = properties[kCGImagePropertyPixelHeight] as? Int,
      (1...4096).contains(w), (1...4096).contains(h),
      width == 0 || (w == width && h == height)
    else { return nil }
    return CGImageSourceCreateImageAtIndex(
      source, 0, [kCGImageSourceShouldCacheImmediately: true] as CFDictionary)
  }
  func decode(_ data: Data) -> CGImage? {
    guard data.starts(with: "DDH1".utf8) else { return Self.image(data) }
    guard data.count >= 24 else { return nil }
    let w = Int(data[4]) * 256 + Int(data[5])
    let h = Int(data[6]) * 256 + Int(data[7])
    guard (1...4096).contains(w), (4...4096).contains(h), h % 4 == 0 else { return nil }
    var offset = 8
    var pieces = [Data]()
    for i in 0..<4 {
      guard offset + 4 <= data.count else { return nil }
      let size = data[offset..<offset + 4].reduce(0) { $0 * 256 + Int($1) }
      offset += 4
      guard offset + size <= data.count,
        size > 0 || (bands[i].frame?.width == w && bands[i].frame?.height == h / 4)
      else { return nil }
      pieces.append(data.subdata(in: offset..<offset + size))
      offset += size
    }
    guard offset == data.count else { return nil }
    let packets = pieces
    let slots = bands
    DispatchQueue.concurrentPerform(iterations: 4) { i in
      if !packets[i].isEmpty { slots[i].frame = Self.image(packets[i], w, h / 4) }
    }
    guard
      let context = CGContext(
        data: nil, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
        space: CGColorSpace(name: CGColorSpace.sRGB)!,
        bitmapInfo: CGBitmapInfo.byteOrder32Little.rawValue
          | CGImageAlphaInfo.noneSkipFirst.rawValue)
    else { return nil }
    context.interpolationQuality = .none
    context.setBlendMode(.copy)
    for i in 0..<4 {
      guard let band = bands[i].frame else { return nil }
      context.draw(band, in: CGRect(x: 0, y: (3 - i) * h / 4, width: w, height: h / 4))
    }
    return context.makeImage()
  }
}
