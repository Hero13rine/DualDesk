import AppKit
import Combine

// Physical integration test. Requires Mac mode, idle Dell and an unlocked session.
@main struct WindowTrial {
  @MainActor static func main() {
    if CommandLine.arguments.contains("--park") { OutputLease.helper() }
    guard CommandLine.arguments.contains("--live"), isHKC(CGMainDisplayID()) else { exit(2) }
    let app = NSApplication.shared
    app.setActivationPolicy(.accessory)
    let model = Monitor()
    let player = Player.shared
    player.registerShortcut(model)
    Hub.shared.start()
    Task { @MainActor in
      func waitFor(_ condition: () -> Bool) async -> Bool {
        for _ in 0..<300 {
          if condition() { return true }
          try? await Task.sleep(for: .milliseconds(100))
        }
        return false
      }
      guard await waitFor({ model.wideReady && !model.sending }), let id = model.target else {
        exit(3)
      }
      var frames = 0
      let sub = player.$image.sink { image in
        if let rep = image?.representations.first, rep.pixelsWide == 1280 && rep.pixelsHigh == 720 {
          frames += 1
        }
      }
      player.toggle()
      guard await waitFor({ frames >= 24 && player.panel.isVisible }) else {
        print("No frames", player.note)
        player.panel.close()
        exit(4)
      }
      sub.cancel()
      print("visible frames", frames, player.panel.frame, player.panel.level == .floating)
      player.panel.setContentSize(NSSize(width: 640, height: 460))
      player.opacity = 0.8
      player.pinned = false
      try? await Task.sleep(for: .milliseconds(500))
      print("resized", player.panel.frame, player.panel.alphaValue, player.panel.level == .normal)
      fflush(stdout)
      model.send("Restore", manual: true)
      let dual = await waitFor({
        !player.panel.isVisible && model.parked == id && !model.sending
          && model.windows == Bridge.describe("Dual")
      })
      model.send("Status")
      _ = await waitFor({ !model.sending })
      print("dual", dual, CGDisplayIsActive(id), Hub.shared.details, model.message)
      model.send("Dell", manual: true)
      let home = await waitFor({
        !model.sending && model.target == id && model.windows == Bridge.describe("Dell")
          && model.parked == nil
      })
      print("home", home, CGDisplayBounds(id), DDC.call(id, ["get", "input"]) ?? "-")
      exit(dual && home ? 0 : 5)
    }
    app.run()
  }
}
