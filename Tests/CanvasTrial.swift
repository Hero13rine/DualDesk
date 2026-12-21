#if TESTING
  import AppKit
  @main struct CanvasTrial {
    @MainActor static func main() {
      if CommandLine.arguments.count == 2 {
        guard FileManager.default.changeCurrentDirectoryPath(CommandLine.arguments[1]) else {
          exit(12)
        }
      }
      let app = NSApplication.shared
      app.setActivationPolicy(.regular)
      let player = Player.shared
      Hub.shared.start()
      Task { @MainActor in
        for _ in 0..<100 {
          if (try? Hub.shared.exchange("Status")) == "Dell" { break }
          try? await Task.sleep(for: .milliseconds(100))
        }
        guard Hub.shared.details.hasPrefix("fast-") else { exit(2) }
        player.toggle(wide: false)
        @MainActor func find(_ root: NSView) -> RemoteSurface? {
          if let canvas = root as? RemoteSurface { return canvas }
          for child in root.subviews { if let v = find(child) { return v } }
          return nil
        }
        try? await Task.sleep(for: .seconds(2))
        let panel = player.panel
        if !panel.isKeyWindow {
          panel.makeKeyAndOrderFront(nil)
          app.activate()
          for _ in 0..<40 {
            if panel.isKeyWindow { break }
            try? await Task.sleep(for: .milliseconds(100))
          }
        }
        guard let surface = find(panel.contentView!), surface.bounds.width > 100 else {
          print("missing surface", player.note)
          exit(3)
        }
        print("fps", player.fps, "canvas", surface.bounds, "active", app.isActive, "key", panel.isKeyWindow)
        @MainActor func mouse(_ kind: NSEvent.EventType, _ x: CGFloat) -> NSEvent {
          let loc = surface.convert(NSPoint(x: x, y: surface.bounds.midY), to: nil)
          return NSEvent.mouseEvent(
            with: kind, location: loc, modifierFlags: [],
            timestamp: ProcessInfo.processInfo.systemUptime, windowNumber: panel.windowNumber,
            context: nil, eventNumber: 0, clickCount: 1, pressure: 1)!
        }
        guard panel.isKeyWindow, let image = player.image, let root = panel.contentView,
          surface.bounds.height > 100,
          abs(surface.bounds.width / surface.bounds.height - image.size.width / image.size.height)
            < 0.01
        else { exit(4) }
        for x in [3, surface.bounds.width - 3] {
          for y in [3, surface.bounds.height - 3] {
            let p = surface.convert(NSPoint(x: x, y: y), to: root.superview)
            guard root.hitTest(p) === surface else {
              print("miss", x, y)
              exit(10)
            }
          }
        }
        // The mock frame is the generated menu. Its aspect ratio changes with
        // menu content. Reserve enough height for the same 250-point hit target.
        let height=max(410,ceil(270 * image.size.height / image.size.width) + 140)
        panel.setContentSize(NSSize(width: 700, height: height))
        try? await Task.sleep(for: .milliseconds(350))
        guard surface.bounds.width > 250, surface.bounds.height > 200,
          abs(surface.bounds.width / surface.bounds.height - image.size.width / image.size.height)
            < 0.01
        else { print("resize failed",surface.bounds,image.size);exit(11) }
        print("resized", surface.bounds)
        player.toggleZoom()
        guard player.image?.size.width == image.size.width / 2,
          player.remotePoint(.zero) == CGPoint(x: 0.25, y: 0.25)
        else { exit(14) }
        player.pan(1, -1)
        guard player.remotePoint(CGPoint(x: 1, y: 1)) == CGPoint(x: 0.5, y: 1) else { exit(15) }
        player.toggleZoom()
        guard player.remotePoint(.zero) == .zero else { exit(16) }
        print("PASS 2x zoom, pan clamp and pointer remapping")
        panel.sendEvent(mouse(.leftMouseDown, 30))
        panel.sendEvent(mouse(.leftMouseDragged, 80))
        panel.sendEvent(mouse(.leftMouseUp, 80))
        guard player.captured else {
          print("capture failed")
          exit(5)
        }
        surface.insertText("中😀", replacementRange: NSRange(location: NSNotFound, length: 0))
        @MainActor func key(_ code: UInt16) -> NSEvent {
          NSEvent.keyEvent(
            with: .keyDown, location: .zero, modifierFlags: [], timestamp: 0,
            windowNumber: panel.windowNumber, context: nil, characters: "a",
            charactersIgnoringModifiers: "a", isARepeat: false, keyCode: code)!
        }
        surface.keyDown(with: key(0))
        surface.keyDown(with: key(36))
        surface.keyDown(with: key(53))
        guard !player.captured else { exit(6) }
        surface.keyDown(with: key(0))
        surface.mouseDown(with: mouse(.leftMouseDown, 40))
        surface.mouseDragged(with: mouse(.leftMouseDragged, -4))
        guard !player.captured else { exit(7) }
        surface.mouseDown(with: mouse(.leftMouseDown, 40))
        panel.resignKey()
        try? await Task.sleep(for: .milliseconds(250))
        guard !player.captured else { exit(8) }
        let monitor = Monitor()
        monitor.sleeping()
        monitor.send("Restore", manual: true)
        guard !player.presented && !monitor.sending && !monitor.switching else { exit(16) }
        monitor.lockSession()
        monitor.waking()
        monitor.send("Restore", manual: true)
        guard !monitor.sending && !monitor.switching else { exit(17) }
        monitor.unlockSession()
        try? await Task.sleep(for: .milliseconds(400))
        guard !monitor.switching && !player.presented else { exit(18) }
        print("PASS sleep closes preview, locked wake rejects switching, unlock has no replay")
        guard FileManager.default.fileExists(atPath: "build/test/canvas.ok") else { exit(9) }
        print(
          "PASS AppKit drag, Chinese, supplementary Unicode, key, return, Esc, boundary and focus releases"
        )
        exit(0)
      }
      app.run()
    }
  }
#endif
