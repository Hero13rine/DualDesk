import AppKit

// Physical integration only. Requires the production app stopped and both desktops idle.
@main struct SwitchTrial {
  static func main() {
    if CommandLine.arguments.contains("--park") { OutputLease.helper() }
    guard CommandLine.arguments.count == 3, CommandLine.arguments[1] == "--live",
      let rounds = Int(CommandLine.arguments[2]), (1...20).contains(rounds) else { exit(2) }
    let id = CGMainDisplayID()
    var displays = [UInt32](repeating: 0, count: 8)
    var count: UInt32 = 0
    guard isHKC(id), CGGetActiveDisplayList(8, &displays, &count) == .success,
      count == 2, let lid = displays.prefix(Int(count)).first(where: { CGDisplayIsBuiltin($0) != 0 }),
      let initial = CGDisplayCopyDisplayMode(id), DDC.call(id, ["get", "input"]) == "1" else { exit(3) }
    let hub = Hub.shared
    hub.start()
    func home() -> Bool {
      (try? hub.exchange("Status")) == "Dell" && hub.details.hasPrefix("fast-hd-v100-") &&
        DeskTopology(hub.details)?.primary.w == 1080 && DeskTopology(hub.details)?.secondary == nil &&
        CGDisplayIsActive(lid) != 0 && isHKC(id) &&
        CGDisplayCopyDisplayMode(id)?.ioDisplayModeID == initial.ioDisplayModeID &&
        DDC.call(id, ["get", "input"]) == "1"
    }
    for _ in 0..<30 {
      if home() {break}
      Thread.sleep(forTimeInterval: 0.4)
    }
    for i in 1...rounds {
      guard home(), let session = CGSessionCopyCurrentDictionary() as? [String:Any],
        session["CGSSessionScreenIsLocked"] as? Bool != true,
        session["kCGSSessionOnConsoleKey"] as? Bool == true,
        [CGEventType.keyDown, .leftMouseDown, .rightMouseDown, .scrollWheel, .mouseMoved].allSatisfy({ CGEventSource.secondsSinceLastEventType(.combinedSessionState, eventType:$0) > (i == 1 ? 12 : 4) })
      else {exit(4)}
      let start = Date()
      let toWin = DeskSwitch.perform("Restore", id:id, internalID:lid)
      Thread.sleep(forTimeInterval:1)
      let dual = (try? hub.exchange("Status")) == "Dual" &&
        DeskTopology(hub.details)?.physicalReady == true &&
        CGDisplayIsActive(id) == 0 && CGDisplayIsActive(lid) != 0 &&
        OutputLease.shared.parked == id && toWin.note.isEmpty
      print(i,"dual",dual,hub.details,toWin.note);fflush(stdout)
      let toMac = DeskSwitch.perform("Dell",id:id,internalID:lid)
      Thread.sleep(forTimeInterval:1.5)
      let restored = home() && toMac.note.isEmpty && OutputLease.shared.parked == nil
      print(i,"home",restored,hub.details,toMac.note,Date().timeIntervalSince(start));fflush(stdout)
      if !dual || !restored {exit(5)}
    }
  }
}
