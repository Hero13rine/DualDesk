import AppKit
import SwiftUI

// Scope input to this view. No event taps, global key listeners or clipboard access.
struct RemoteCanvas: NSViewRepresentable {
  let player: Player
  func makeNSView(context: Context) -> RemoteSurface {
    let view = RemoteSurface(frame: .zero)
    view.player = player
    view.isVerticallyResizable = false
    view.isHorizontallyResizable = false
    view.minSize = .zero
    view.maxSize = NSSize(width: 10000, height: 10000)
    view.isRichText = false
    view.drawsBackground = false
    view.insertionPointColor = .clear
    view.isAutomaticQuoteSubstitutionEnabled = false
    view.isAutomaticDashSubstitutionEnabled = false
    view.isAutomaticTextReplacementEnabled = false
    view.isContinuousSpellCheckingEnabled = false
    return view
  }
  func sizeThatFits(_ proposal: ProposedViewSize, nsView: RemoteSurface, context: Context)
    -> CGSize?
  {
    guard let w = proposal.width, let h = proposal.height, w.isFinite, h.isFinite else {
      return nil
    }
    return CGSize(width: w, height: h)
  }
  func updateNSView(_ nsView: RemoteSurface, context: Context) {}
  static func dismantleNSView(_ nsView: RemoteSurface, coordinator: ()) { nsView.releaseControl() }
}
final class RemoteSurface: NSTextView {
  weak var player: Player?
  private var area: NSTrackingArea?
  private var wheel = 0.0
  private var panPoint: CGPoint?
  override var acceptsFirstResponder: Bool { true }
  override func acceptsFirstMouse(for event: NSEvent?) -> Bool { false }
  override func updateTrackingAreas() {
    super.updateTrackingAreas()
    if let area { removeTrackingArea(area) }
    let tracker = NSTrackingArea(
      rect: .zero,
      options: [.inVisibleRect, .mouseEnteredAndExited, .mouseMoved, .activeInKeyWindow],
      owner: self)
    area = tracker
    addTrackingArea(tracker)
  }
  override func resetCursorRects() { addCursorRect(bounds, cursor: .arrow) }
  func releaseControl() {
    wheel = 0
    player?.releaseInput()
    if hasMarkedText() {
      inputContext?.discardMarkedText()
      string = ""
    }
  }
  override func resignFirstResponder() -> Bool {
    releaseControl()
    return super.resignFirstResponder()
  }
  override func mouseExited(with event: NSEvent) { releaseControl() }
  private var active: Bool {
    window?.isKeyWindow == true && window?.firstResponder === self && player?.captured == true
  }
  private func pointer(_ op: UInt8, _ event: NSEvent) {
    let p = convert(event.locationInWindow, from: nil)
    guard bounds.contains(p), bounds.width > 0, bounds.height > 0,
      let window, window.isKeyWindow, let player, player.interactive
    else {
      releaseControl()
      return
    }
    if op == 4 || op == 6 {
      guard window.makeFirstResponder(self) else { return }
      player.captureInput()
    }
    guard active else { return }
    func axis(_ x: CGFloat) -> UInt16 { UInt16(max(0, min(1, x)) * 65535) }
    let point = player.remotePoint(
      CGPoint(x: (p.x - bounds.minX) / bounds.width, y: (p.y - bounds.minY) / bounds.height))
    player.input(op, axis(point.x), axis(point.y))
  }
  override func mouseMoved(with e: NSEvent) { pointer(3, e) }
  override func mouseDragged(with e: NSEvent) {
    if let old = panPoint, bounds.width > 0, bounds.height > 0 {
      let next = convert(e.locationInWindow, from: nil)
      player?.pan((next.x - old.x) / bounds.width, (next.y - old.y) / bounds.height)
      panPoint = next
    } else {
      pointer(3, e)
    }
  }
  override func rightMouseDragged(with e: NSEvent) { pointer(3, e) }
  override func mouseDown(with e: NSEvent) {
    panPoint = nil
    if e.modifierFlags.contains(.option), player?.zoomed == true {
      releaseControl()
      panPoint = convert(e.locationInWindow, from: nil)
    } else {
      pointer(4, e)
    }
  }
  override func mouseUp(with e: NSEvent) {
    if panPoint != nil {
      panPoint = nil
      return
    }
    pointer(5, e)
  }
  override func rightMouseDown(with e: NSEvent) { pointer(6, e) }
  override func rightMouseUp(with e: NSEvent) { pointer(7, e) }
  override func scrollWheel(with e: NSEvent) {
    guard active else { return }
    pointer(3, e)
    wheel += e.scrollingDeltaY * (e.hasPreciseScrollingDeltas ? 3 : 120)
    let amount = Int16(max(-1200, min(1200, wheel)))
    if amount != 0 {
      player?.input(11, UInt16(bitPattern: amount), 0)
      wheel -= Double(amount)
    }
  }
  override func insertText(_ text: Any, replacementRange: NSRange) {
    guard active else { return }
    let value = (text as? NSAttributedString)?.string ?? (text as? String ?? "")
    for scalar in value.unicodeScalars.prefix(256) {
      let units = Array(scalar.utf16)
      if units.count == 2 {
        player?.input(12, units[0], units[1])
      } else if units[0] >= 32 {
        player?.input(8, units[0], 0)
      }
    }
    if hasMarkedText() { super.unmarkText() }
    string = ""
  }
  private func special(_ event: NSEvent) -> Bool {
    guard active else { return false }
    if event.keyCode == 53 {
      releaseControl()
      return true
    }
    let flags = event.modifierFlags
    let ctrl = flags.contains(.control) || flags.contains(.command)
    let mods: UInt16 = (ctrl ? 1 : 0) | (flags.contains(.shift) ? 2 : 0)
    let map: [UInt16: UInt16] = [
      51: 8, 48: 9, 36: 13, 76: 13, 115: 36, 119: 35, 116: 33, 121: 34, 123: 37, 124: 39, 125: 40,
      126: 38, 117: 46,
    ]
    if let vk = map[event.keyCode] {
      player?.input(9, vk, mods)
      return true
    }
    if ctrl, let c = event.charactersIgnoringModifiers?.uppercased().utf8.first,
      (65...90).contains(c) || (48...57).contains(c)
    {
      if flags.contains(.command) && ![65, 67, 86, 88, 89, 90, 70, 83].contains(c) { return false }
      player?.input(9, UInt16(c), mods)
      return true
    }
    return false
  }
  override func performKeyEquivalent(with event: NSEvent) -> Bool {
    guard active, event.modifierFlags.contains(.command), !event.modifierFlags.contains(.option)
    else { return false }
    return special(event)
  }
  override func keyDown(with event: NSEvent) {
    guard active else { return }
    if !hasMarkedText(), special(event) { return }
    if !event.modifierFlags.contains(.command) { interpretKeyEvents([event]) }
  }
  override func keyUp(with event: NSEvent) {}
}
