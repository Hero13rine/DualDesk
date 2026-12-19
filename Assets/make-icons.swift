#!/usr/bin/env swift
import AppKit
import Foundation
import SwiftUI

// Renders the DualDesk "Seamless Seam · Porcelain & Cobalt" (Concept A) icon
// into macOS AppIcon.icns, Windows multi-resolution AppIcon.ico, and AppIcon.svg.

enum PlatformStyle {
    case macOS    // Apple HIG squircle grid: 824/1024 body with ambient drop shadow
    case windows  // Full-bleed compact squircle (936/1024) for crisp taskbar & 16px tray
}

func srgb(_ r: CGFloat, _ g: CGFloat, _ b: CGFloat, _ a: CGFloat = 1.0) -> NSColor {
    NSColor(srgbRed: r / 255.0, green: g / 255.0, blue: b / 255.0, alpha: a)
}

/// Exact Apple `.continuous` squircle path converted to `NSBezierPath`.
func squirclePath(in rect: CGRect, radius r: CGFloat) -> NSBezierPath {
    let swiftPath = RoundedRectangle(cornerRadius: r, style: .continuous).path(in: rect)
    let cgPath = swiftPath.cgPath
    let bezier = NSBezierPath()
    cgPath.applyWithBlock { ptr in
        let el = ptr.pointee
        switch el.type {
        case .moveToPoint:
            bezier.move(to: el.points[0])
        case .addLineToPoint:
            bezier.line(to: el.points[0])
        case .addQuadCurveToPoint:
            let current = bezier.currentPoint
            let qp = el.points[0], end = el.points[1]
            let cp1 = CGPoint(x: current.x + (2.0 / 3.0) * (qp.x - current.x),
                              y: current.y + (2.0 / 3.0) * (qp.y - current.y))
            let cp2 = CGPoint(x: end.x + (2.0 / 3.0) * (qp.x - end.x),
                              y: end.y + (2.0 / 3.0) * (qp.y - end.y))
            bezier.curve(to: end, controlPoint1: cp1, controlPoint2: cp2)
        case .addCurveToPoint:
            bezier.curve(to: el.points[2], controlPoint1: el.points[0], controlPoint2: el.points[1])
        case .closeSubpath:
            bezier.close()
        @unknown default:
            break
        }
    }
    return bezier
}

struct RenderedIcon {
    let size: Int
    let rep: NSBitmapImageRep
    var png: Data { rep.representation(using: .png, properties: [:])! }

    /// Standard Windows ICO 32-bit BGRA DIB payload (BITMAPINFOHEADER + bottom-up straight BGRA + 1bpp AND mask).
    var dib: Data {
        let w = size, h = size
        let andRowBytes = ((w + 31) / 32) * 4
        let xorSize = w * h * 4
        let andSize = andRowBytes * h
        var data = Data(capacity: 40 + xorSize + andSize)

        func putU16(_ v: UInt16) { var le = v.littleEndian; data.append(Data(bytes: &le, count: 2)) }
        func putU32(_ v: UInt32) { var le = v.littleEndian; data.append(Data(bytes: &le, count: 4)) }
        func putI32(_ v: Int32)  { var le = v.littleEndian; data.append(Data(bytes: &le, count: 4)) }

        // BITMAPINFOHEADER (40 bytes)
        putU32(40)
        putI32(Int32(w))
        putI32(Int32(h * 2)) // XOR + AND combined height
        putU16(1)
        putU16(32)
        putU32(0) // BI_RGB
        putU32(UInt32(xorSize + andSize))
        putI32(0); putI32(0); putU32(0); putU32(0)

        guard let src = rep.bitmapData else { return data }
        let bpr = rep.bytesPerRow

        // Bottom-up straight BGRA XOR mask
        for y in stride(from: h - 1, through: 0, by: -1) {
            let row = src.advanced(by: y * bpr)
            for x in 0..<w {
                let px = row.advanced(by: x * 4)
                let rPre = Int(px[0]), gPre = Int(px[1]), bPre = Int(px[2]), a = Int(px[3])
                let r: UInt8, g: UInt8, b: UInt8
                if a == 0 {
                    r = 0; g = 0; b = 0
                } else if a == 255 {
                    r = UInt8(rPre); g = UInt8(gPre); b = UInt8(bPre)
                } else {
                    r = UInt8(min(255, (rPre * 255 + a / 2) / a))
                    g = UInt8(min(255, (gPre * 255 + a / 2) / a))
                    b = UInt8(min(255, (bPre * 255 + a / 2) / a))
                }
                data.append(b)
                data.append(g)
                data.append(r)
                data.append(UInt8(a))
            }
        }

        // Bottom-up 1bpp AND mask (4-byte aligned rows; bit=1 when completely transparent)
        for y in stride(from: h - 1, through: 0, by: -1) {
            let row = src.advanced(by: y * bpr)
            var maskRow = [UInt8](repeating: 0, count: andRowBytes)
            for x in 0..<w {
                let a = row[x * 4 + 3]
                if a == 0 {
                    maskRow[x >> 3] |= UInt8(0x80 >> (x & 7))
                }
            }
            data.append(contentsOf: maskRow)
        }
        return data
    }
}

func renderIcon(pixelSize: Int, style: PlatformStyle) -> RenderedIcon {
    let rep = NSBitmapImageRep(
        bitmapDataPlanes: nil,
        pixelsWide: pixelSize,
        pixelsHigh: pixelSize,
        bitsPerSample: 8,
        samplesPerPixel: 4,
        hasAlpha: true,
        isPlanar: false,
        colorSpaceName: .calibratedRGB,
        bytesPerRow: 0,
        bitsPerPixel: 0
    )!
    rep.size = NSSize(width: pixelSize, height: pixelSize)

    NSGraphicsContext.saveGraphicsState()
    let ctx = NSGraphicsContext(bitmapImageRep: rep)!
    ctx.imageInterpolation = .high
    ctx.shouldAntialias = true
    NSGraphicsContext.current = ctx
    let cg = ctx.cgContext

    // Flip to top-down 1024x1024 logical coordinate space for intuitive alignment with SVG
    let S = CGFloat(pixelSize)
    cg.translateBy(x: 0, y: S)
    cg.scaleBy(x: S / 1024.0, y: -S / 1024.0)

    let smallOptical = pixelSize <= 24
    let midOptical = pixelSize <= 48

    let tileInset: CGFloat = (style == .macOS) ? 100.0 : (smallOptical ? 28.0 : 44.0)
    let tileSize: CGFloat = 1024.0 - tileInset * 2.0
    let tileRect = CGRect(x: tileInset, y: tileInset, width: tileSize, height: tileSize)
    let tileRadius: CGFloat = tileSize * 0.2237
    let tilePath = squirclePath(in: tileRect, radius: tileRadius)

    // 1. Ambient drop shadow for macOS HIG canvas (Windows icons keep clean transparent bounds without clipped shadow)
    if style == .macOS && !smallOptical {
        NSGraphicsContext.saveGraphicsState()
        let shadow = NSShadow()
        shadow.shadowOffset = NSSize(width: 0, height: -12)
        shadow.shadowBlurRadius = 24
        shadow.shadowColor = srgb(15, 23, 42, 0.18)
        shadow.set()
        srgb(255, 255, 255).setFill()
        tilePath.fill()
        NSGraphicsContext.restoreGraphicsState()
    }

    // 2. Porcelain base gradient (top #FFFFFF -> mid #F4F8FE -> bottom #E7EFFB)
    NSGraphicsContext.saveGraphicsState()
    tilePath.addClip()
    let bgGrad = NSGradient(colorsAndLocations:
        (srgb(255, 255, 255), 0.0),
        (srgb(244, 248, 254), 0.58),
        (srgb(230, 238, 250), 1.0)
    )!
    bgGrad.draw(in: tileRect, angle: 90)

    // Subtle top specular inner highlight
    let innerHighlight = squirclePath(in: tileRect.insetBy(dx: 4, dy: 4), radius: tileRadius - 3)
    srgb(255, 255, 255, 0.85).setStroke()
    innerHighlight.lineWidth = 8
    innerHighlight.stroke()
    NSGraphicsContext.restoreGraphicsState()

    // Crisp outer porcelain rim
    srgb(198, 214, 236, smallOptical ? 0.95 : 0.88).setStroke()
    tilePath.lineWidth = smallOptical ? 22 : (midOptical ? 14 : 10)
    tilePath.stroke()

    // Coordinate transform inside tile so both macOS (824) and Windows (928/960) share balanced proportions
    let scale = tileSize / 864.0
    cg.saveGState()
    cg.translateBy(x: 512.0, y: 512.0)
    cg.scaleBy(x: scale, y: scale)
    cg.translateBy(x: -512.0, y: -512.0)

    // Geometry in 1024 space centered at (512, 512)
    let gapHalf: CGFloat = smallOptical ? 24.0 : 28.0
    let screenW: CGFloat = smallOptical ? 286.0 : 268.0
    let screenH: CGFloat = smallOptical ? 470.0 : 444.0
    let screenY: CGFloat = 512.0 - screenH * 0.5
    let screenR: CGFloat = smallOptical ? 64.0 : 56.0

    let leftRect = CGRect(x: 512.0 - gapHalf - screenW, y: screenY, width: screenW, height: screenH)
    let rightRect = CGRect(x: 512.0 + gapHalf, y: screenY, width: screenW, height: screenH)

    // 3. Left Equal Screen — Deep Cobalt Gradient (#3B82F6 -> #1D4ED8)
    let leftPath = squirclePath(in: leftRect, radius: screenR)
    if !smallOptical {
        NSGraphicsContext.saveGraphicsState()
        let lShadow = NSShadow()
        lShadow.shadowOffset = NSSize(width: 0, height: -8)
        lShadow.shadowBlurRadius = 16
        lShadow.shadowColor = srgb(29, 78, 216, 0.22)
        lShadow.set()
        srgb(37, 99, 235).setFill()
        leftPath.fill()
        NSGraphicsContext.restoreGraphicsState()
    }
    NSGraphicsContext.saveGraphicsState()
    leftPath.addClip()
    let leftGrad = NSGradient(colorsAndLocations:
        (srgb(59, 130, 246), 0.0),
        (srgb(37, 99, 235), 0.52),
        (srgb(29, 78, 216), 1.0)
    )!
    leftGrad.draw(in: leftRect, angle: 65)
    NSGraphicsContext.restoreGraphicsState()

    // 4. Right Equal Screen — Cool Ice Porcelain with Cobalt Border
    let strokeW: CGFloat = smallOptical ? 30.0 : (midOptical ? 20.0 : 16.0)
    let rightInset = rightRect.insetBy(dx: strokeW * 0.5, dy: strokeW * 0.5)
    let rightPath = squirclePath(in: rightInset, radius: max(12, screenR - strokeW * 0.5))
    NSGraphicsContext.saveGraphicsState()
    rightPath.addClip()
    let rightGrad = NSGradient(colorsAndLocations:
        (srgb(228, 239, 253), 0.0),
        (srgb(203, 222, 247), 1.0)
    )!
    rightGrad.draw(in: rightRect, angle: 65)
    NSGraphicsContext.restoreGraphicsState()
    srgb(78, 146, 244).setStroke()
    rightPath.lineWidth = strokeW
    rightPath.stroke()

    // 5. Center Luminous Seam — clean symmetrical upper & lower segments framing the bridge
    if !midOptical {
        let seam = NSBezierPath()
        let segments: [(CGFloat, CGFloat)] = [
            (screenY - 10, screenY + 46),
            (screenY + 84, screenY + 140),
            (screenY + screenH - 124, screenY + screenH - 68),
            (screenY + screenH - 30, screenY + screenH + 22),
        ]
        for (y0, y1) in segments {
            seam.move(to: CGPoint(x: 512, y: y0))
            seam.line(to: CGPoint(x: 512, y: y1))
        }
        seam.lineWidth = 15
        seam.lineCapStyle = .round
        srgb(56, 189, 248, 0.90).setStroke()
        seam.stroke()
    }

    // 6. Bridge Capsule across the seam
    let pillW: CGFloat = smallOptical ? 236.0 : 196.0
    let pillH: CGFloat = smallOptical ? 124.0 : 104.0
    let pillRect = CGRect(x: 512.0 - pillW * 0.5, y: 512.0 - pillH * 0.5 + 8.0, width: pillW, height: pillH)
    let pillPath = NSBezierPath(roundedRect: pillRect, xRadius: pillH * 0.5, yRadius: pillH * 0.5)
    if !smallOptical {
        NSGraphicsContext.saveGraphicsState()
        let pShadow = NSShadow()
        pShadow.shadowOffset = NSSize(width: 0, height: -6)
        pShadow.shadowBlurRadius = 14
        pShadow.shadowColor = srgb(14, 165, 233, 0.30)
        pShadow.set()
        srgb(14, 165, 233).setFill()
        pillPath.fill()
        NSGraphicsContext.restoreGraphicsState()
    }
    NSGraphicsContext.saveGraphicsState()
    pillPath.addClip()
    let pillGrad = NSGradient(colorsAndLocations:
        (srgb(14, 165, 233), 0.0),
        (srgb(37, 99, 235), 1.0)
    )!
    pillGrad.draw(in: pillRect, angle: 15)
    NSGraphicsContext.restoreGraphicsState()
    srgb(255, 255, 255, 0.9).setStroke()
    pillPath.lineWidth = smallOptical ? 14 : 8
    pillPath.stroke()

    // 7. Crisp Geometric Pointer crossing the seam (left -> right)
    let cursor = NSBezierPath()
    if smallOptical {
        cursor.move(to: CGPoint(x: 458, y: 416))
        cursor.line(to: CGPoint(x: 632, y: 492))
        cursor.line(to: CGPoint(x: 548, y: 528))
        cursor.line(to: CGPoint(x: 520, y: 612))
    } else {
        cursor.move(to: CGPoint(x: 468, y: 426))
        cursor.line(to: CGPoint(x: 614, y: 490))
        cursor.line(to: CGPoint(x: 542, y: 520))
        cursor.line(to: CGPoint(x: 518, y: 592))
    }
    cursor.close()
    cursor.lineJoinStyle = .round

    // White halo stroke first, then deep obsidian fill so inner geometry stays crisp
    srgb(255, 255, 255).setStroke()
    cursor.lineWidth = smallOptical ? 34 : 24
    cursor.stroke()
    srgb(15, 23, 42).setFill()
    cursor.fill()

    cg.restoreGState()
    NSGraphicsContext.restoreGraphicsState()

    return RenderedIcon(size: pixelSize, rep: rep)
}

/// Packs <256px frames as 32-bit BGRA DIBs and >=256px as PNG into a standard Windows `.ico` container.
func buildICO(frames: [RenderedIcon]) -> Data {
    let payloads: [(size: Int, bytes: Data)] = frames.map { f in
        (f.size, f.size >= 256 ? f.png : f.dib)
    }
    var out = Data()
    func appendU16(_ v: UInt16) {
        var le = v.littleEndian
        out.append(Data(bytes: &le, count: 2))
    }
    func appendU32(_ v: UInt32) {
        var le = v.littleEndian
        out.append(Data(bytes: &le, count: 4))
    }

    // ICONDIR header
    appendU16(0) // reserved
    appendU16(1) // type = 1 (ICO)
    appendU16(UInt16(payloads.count))

    var offset = UInt32(6 + payloads.count * 16)
    for item in payloads {
        let dimByte: UInt8 = item.size >= 256 ? 0 : UInt8(item.size)
        out.append(dimByte)         // width
        out.append(dimByte)         // height
        out.append(0)               // palette count
        out.append(0)               // reserved
        appendU16(1)                // color planes
        appendU16(32)               // bits per pixel
        let len = UInt32(item.bytes.count)
        appendU32(len)              // bytes in resource
        appendU32(offset)           // offset
        offset += len
    }
    for item in payloads {
        out.append(item.bytes)
    }
    return out
}

let svgSource = """
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1024 1024" width="1024" height="1024">
  <defs>
    <linearGradient id="porcelain-bg" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0%" stop-color="#FFFFFF"/>
      <stop offset="58%" stop-color="#F4F8FE"/>
      <stop offset="100%" stop-color="#E6EEFA"/>
    </linearGradient>
    <linearGradient id="cobalt-left" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#3B82F6"/>
      <stop offset="52%" stop-color="#2563EB"/>
      <stop offset="100%" stop-color="#1D4ED8"/>
    </linearGradient>
    <linearGradient id="ice-right" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#E4EFFD"/>
      <stop offset="100%" stop-color="#CBDEF7"/>
    </linearGradient>
    <linearGradient id="bridge-pill" x1="0" y1="0" x2="1" y2="0.4">
      <stop offset="0%" stop-color="#0EA5E9"/>
      <stop offset="100%" stop-color="#2563EB"/>
    </linearGradient>
    <filter id="tile-shadow" x="-12%" y="-10%" width="124%" height="128%">
      <feDropShadow dx="0" dy="14" stdDeviation="16" flood-color="#0F172A" flood-opacity="0.16"/>
    </filter>
  </defs>
  <!-- Porcelain Squircle Tile -->
  <rect x="100" y="100" width="824" height="824" rx="185" fill="url(#porcelain-bg)" stroke="#C6D6EC" stroke-width="10" filter="url(#tile-shadow)"/>
  <g transform="translate(512 512) scale(0.9537) translate(-512 -512)">
    <!-- Left Equal Screen -->
    <rect x="216" y="290" width="268" height="444" rx="56" fill="url(#cobalt-left)"/>
    <!-- Right Equal Screen -->
    <rect x="548" y="298" width="252" height="428" rx="48" fill="url(#ice-right)" stroke="#4E92F4" stroke-width="16"/>
    <!-- Center Luminous Seam -->
    <g stroke="#38BDF8" stroke-width="15" stroke-linecap="round" opacity="0.9">
      <line x1="512" y1="280" x2="512" y2="336"/>
      <line x1="512" y1="374" x2="512" y2="430"/>
      <line x1="512" y1="610" x2="512" y2="666"/>
      <line x1="512" y1="704" x2="512" y2="756"/>
    </g>
    <!-- Crossing Bridge Capsule -->
    <rect x="414" y="468" width="196" height="104" rx="52" fill="url(#bridge-pill)" stroke="#FFFFFF" stroke-width="8"/>
    <!-- Geometric Crossing Pointer -->
    <path d="M468 426 L614 490 L542 520 L518 592 Z" fill="#0F172A" stroke="#FFFFFF" stroke-width="24" stroke-linejoin="round" paint-order="stroke fill"/>
  </g>
</svg>
"""

let fm = FileManager.default
let root = URL(fileURLWithPath: fm.currentDirectoryPath)
let assetsDir = root.appendingPathComponent("Assets", isDirectory: true)
try fm.createDirectory(at: assetsDir, withIntermediateDirectories: true)

// 1. Write SVG source
try svgSource.data(using: .utf8)!.write(to: assetsDir.appendingPathComponent("AppIcon.svg"))

// 2. Build macOS AppIcon.icns via iconutil
let iconsetDir = URL(fileURLWithPath: NSTemporaryDirectory())
    .appendingPathComponent("DualDesk-\(UUID().uuidString).iconset", isDirectory: true)
try fm.createDirectory(at: iconsetDir, withIntermediateDirectories: true)
defer { try? fm.removeItem(at: iconsetDir) }

let macSpecs: [(String, Int)] = [
    ("icon_16x16.png", 16),
    ("icon_16x16@2x.png", 32),
    ("icon_32x32.png", 32),
    ("icon_32x32@2x.png", 64),
    ("icon_128x128.png", 128),
    ("icon_128x128@2x.png", 256),
    ("icon_256x256.png", 256),
    ("icon_256x256@2x.png", 512),
    ("icon_512x512.png", 512),
    ("icon_512x512@2x.png", 1024),
]
for (name, px) in macSpecs {
    let png = renderIcon(pixelSize: px, style: .macOS).png
    try png.write(to: iconsetDir.appendingPathComponent(name))
}

let icnsPath = assetsDir.appendingPathComponent("AppIcon.icns")
let proc = Process()
proc.executableURL = URL(fileURLWithPath: "/usr/bin/iconutil")
proc.arguments = ["-c", "icns", iconsetDir.path, "-o", icnsPath.path]
try proc.run()
proc.waitUntilExit()
guard proc.terminationStatus == 0 else {
    fputs("iconutil failed with status \(proc.terminationStatus)\n", stderr)
    exit(1)
}

// 3. Build Windows multi-resolution AppIcon.ico
let winSizes = [16, 20, 24, 32, 48, 64, 128, 256]
let winFrames = winSizes.map { sz in renderIcon(pixelSize: sz, style: .windows) }
let icoData = buildICO(frames: winFrames)
try icoData.write(to: assetsDir.appendingPathComponent("AppIcon.ico"))

// Optional preview sheet output when DUALDESK_ICON_PREVIEW is set
if let previewPath = ProcessInfo.processInfo.environment["DUALDESK_ICON_PREVIEW"] {
    let sheetW = 920, sheetH = 420
    let rep = NSBitmapImageRep(
        bitmapDataPlanes: nil, pixelsWide: sheetW, pixelsHigh: sheetH,
        bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
        colorSpaceName: .calibratedRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    srgb(241, 245, 249).setFill()
    NSBezierPath(rect: NSRect(x: 0, y: 0, width: sheetW, height: sheetH)).fill()
    // Dark half on right for contrast check
    srgb(24, 28, 36).setFill()
    NSBezierPath(rect: NSRect(x: sheetW / 2, y: 0, width: sheetW / 2, height: sheetH)).fill()

    let mac512 = NSImage(data: renderIcon(pixelSize: 512, style: .macOS).png)!
    mac512.draw(in: NSRect(x: 40, y: 60, width: 300, height: 300))
    mac512.draw(in: NSRect(x: 500, y: 140, width: 220, height: 220))

    let win64 = NSImage(data: renderIcon(pixelSize: 64, style: .windows).png)!
    let win32 = NSImage(data: renderIcon(pixelSize: 32, style: .windows).png)!
    let win24 = NSImage(data: renderIcon(pixelSize: 24, style: .windows).png)!
    let win16 = NSImage(data: renderIcon(pixelSize: 16, style: .windows).png)!
    win64.draw(in: NSRect(x: 365, y: 260, width: 64, height: 64))
    win32.draw(in: NSRect(x: 365, y: 205, width: 32, height: 32))
    win24.draw(in: NSRect(x: 365, y: 160, width: 24, height: 24))
    win16.draw(in: NSRect(x: 365, y: 124, width: 16, height: 16))

    win64.draw(in: NSRect(x: 755, y: 260, width: 64, height: 64))
    win32.draw(in: NSRect(x: 755, y: 205, width: 32, height: 32))
    win24.draw(in: NSRect(x: 755, y: 160, width: 24, height: 24))
    win16.draw(in: NSRect(x: 755, y: 124, width: 16, height: 16))
    NSGraphicsContext.restoreGraphicsState()
    try rep.representation(using: .png, properties: [:])!.write(to: URL(fileURLWithPath: previewPath))
}

print("Generated Assets/AppIcon.svg, Assets/AppIcon.icns, Assets/AppIcon.ico")
