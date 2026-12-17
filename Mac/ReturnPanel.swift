import SwiftUI

@MainActor final class ReturnPanel {
  private var panel: NSPanel?
  func update(model: Monitor, input: Int?) {
    if input == DeskProfile.macInput || (model.target == nil && model.parked == nil) {
      panel?.orderOut(nil)
      panel = nil
      return
    }
    guard input == DeskProfile.windowsInput, panel == nil,
      let screen = NSScreen.screens.first(where: {
        guard let id = $0.deviceDescription[.init("NSScreenNumber")] as? UInt32 else {
          return false
        }
        return CGDisplayIsBuiltin(id) != 0
      })
    else { return }
    let frame = screen.visibleFrame
    let window = NSPanel(
      contentRect: NSRect(x: frame.maxX - 222, y: frame.maxY - 66, width: 208, height: 52),
      styleMask: [.nonactivatingPanel, .borderless], backing: .buffered, defer: false)
    window.hidesOnDeactivate = false
    window.isMovableByWindowBackground = true
    window.level = .floating
    window.collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
    window.isOpaque = false
    window.backgroundColor = .clear
    window.contentView = NSHostingView(
      rootView: HStack {
        Button("切回 Mac  ⌃⌥⌘1") { [weak model] in model?.send("Dell", manual: true) }
        Button { [weak window] in
          window?.orderOut(nil)
        } label: {
          Image(systemName: "xmark.circle.fill")
        }.buttonStyle(.plain)
      }.padding(10).background(.regularMaterial, in: RoundedRectangle(cornerRadius: 14)))
    panel = window
    window.orderFrontRegardless()
  }
}
