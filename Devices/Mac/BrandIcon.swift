import AppKit
import SwiftUI

enum BrandIcon {
    /// Monochrome template icon (18x18 pt) for macOS menu bar, adapting automatically to light/dark menu bars.
    static let menuBar: NSImage = {
        let size = NSSize(width: 18, height: 18)
        let image = NSImage(size: size, flipped: true) { _ in
            NSColor.black.setStroke()
            NSColor.black.setFill()

            // Left equal screen (filled with cutout seam feel)
            let left = NSBezierPath(roundedRect: NSRect(x: 1.5, y: 3.0, width: 6.0, height: 12.0), xRadius: 1.8, yRadius: 1.8)
            left.lineWidth = 1.4
            left.stroke()

            // Right equal screen
            let right = NSBezierPath(roundedRect: NSRect(x: 10.5, y: 3.0, width: 6.0, height: 12.0), xRadius: 1.8, yRadius: 1.8)
            right.lineWidth = 1.4
            right.stroke()

            // Crossing seam capsule bridge
            let bridge = NSBezierPath(roundedRect: NSRect(x: 5.8, y: 7.4, width: 6.4, height: 3.2), xRadius: 1.6, yRadius: 1.6)
            bridge.fill()
            return true
        }
        image.isTemplate = true
        return image
    }()
}

/// Crisp vector sidebar badge matching the "Seamless Seam · Porcelain & Cobalt" app icon.
struct BrandBadge: View {
    var size: CGFloat = 22
    var body: some View {
        Canvas { ctx, sz in
            let s = min(sz.width, sz.height) / 64.0
            ctx.scaleBy(x: s, y: s)

            let tile = CGRect(x: 2, y: 2, width: 60, height: 60)
            let tilePath = RoundedRectangle(cornerRadius: 14, style: .continuous).path(in: tile)
            ctx.fill(tilePath, with: .linearGradient(
                Gradient(colors: [Color(red: 1.0, green: 1.0, blue: 1.0), Color(red: 0.90, green: 0.94, blue: 0.99)]),
                startPoint: CGPoint(x: 32, y: 2), endPoint: CGPoint(x: 32, y: 62)))
            ctx.stroke(tilePath, with: .color(Color(red: 0.76, green: 0.83, blue: 0.93)), lineWidth: 1.5)

            let left = RoundedRectangle(cornerRadius: 4.2, style: .continuous)
                .path(in: CGRect(x: 11, y: 15, width: 18, height: 34))
            ctx.fill(left, with: .linearGradient(
                Gradient(colors: [Color(red: 0.23, green: 0.51, blue: 0.96), Color(red: 0.11, green: 0.31, blue: 0.85)]),
                startPoint: CGPoint(x: 11, y: 15), endPoint: CGPoint(x: 29, y: 49)))

            let right = RoundedRectangle(cornerRadius: 4.2, style: .continuous)
                .path(in: CGRect(x: 35, y: 15.8, width: 17.2, height: 32.4))
            ctx.fill(right, with: .color(Color(red: 0.88, green: 0.93, blue: 0.99)))
            ctx.stroke(right, with: .color(Color(red: 0.31, green: 0.57, blue: 0.96)), lineWidth: 2.0)

            let pill = Capsule().path(in: CGRect(x: 24.5, y: 28, width: 15, height: 8))
            ctx.fill(pill, with: .color(Color(red: 0.06, green: 0.65, blue: 0.91)))

            var cursor = Path()
            cursor.move(to: CGPoint(x: 28.5, y: 25))
            cursor.addLine(to: CGPoint(x: 40, y: 30.2))
            cursor.addLine(to: CGPoint(x: 34.4, y: 32.6))
            cursor.addLine(to: CGPoint(x: 32.4, y: 38.2))
            cursor.closeSubpath()
            ctx.stroke(cursor, with: .color(.white), style: StrokeStyle(lineWidth: 2.6, lineJoin: .round))
            ctx.fill(cursor, with: .color(Color(red: 0.06, green: 0.09, blue: 0.16)))
        }
        .frame(width: size, height: size)
        .accessibilityHidden(true)
    }
}
