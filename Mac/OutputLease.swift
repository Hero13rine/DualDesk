import AppKit
import Darwin

// Only the helper owns the temporary display change. EOF includes a parent crash.
final class OutputLease: @unchecked Sendable {
  static let shared = OutputLease()
  private let lock = NSLock()
  private var pipe: Pipe?
  private var child: Process?
  private var saved: UInt32?
  var parked: UInt32? { lock.withLock { child?.isRunning == true ? saved : nil } }

  func pause(_ id: UInt32, internalID: UInt32, rebuild: Bool = false) -> Bool {
    guard isHKC(id), CGDisplayIsBuiltin(internalID) != 0, CGDisplayIsActive(internalID) != 0 else {
      return false
    }
    let p = Process()
    let input = Pipe()
    p.standardInput = input
    p.executableURL = Bundle.main.executableURL
    p.arguments = [rebuild ? "--rebuild" : "--park", String(id), String(internalID)]
    do { try p.run() } catch { return false }
    lock.withLock {
      child = p
      pipe = input
      saved = id
    }
    for _ in 0..<32 {
      Thread.sleep(forTimeInterval: 0.15)
      if !p.isRunning { break }
      if CGDisplayIsActive(id) == 0 && CGDisplayIsActive(internalID) != 0 {
        Thread.sleep(forTimeInterval: 0.45)
        if p.isRunning && CGDisplayIsActive(id) == 0 && CGDisplayIsActive(internalID) != 0 {
          return true
        }
      }
    }
    _ = resume()
    return false
  }
  func resume() -> UInt32? {
    let (id, p) = lock.withLock { () -> (UInt32?, Process?) in
      try? pipe?.fileHandleForWriting.close()
      pipe = nil
      let pair = (saved, child)
      child = nil
      saved = nil
      return pair
    }
    guard let id else { return nil }
    for _ in 0..<55 {
      Thread.sleep(forTimeInterval: 0.15)
      if p?.isRunning != true && isHKC(id) { return id }
    }
    return isHKC(id) ? id : nil
  }

  // Keep the release condition independent from the caller and testable with a pipe.
  static func waitForRelease(_ fd:Int32, timeout:Double?, interval:Int32=1000, safe:()->Bool) {
    var watch = pollfd(fd:fd, events:Int16(POLLIN), revents:0)
    let deadline = ProcessInfo.processInfo.systemUptime + (timeout ?? .infinity)
    while poll(&watch,1,interval)==0 {
      if ProcessInfo.processInfo.systemUptime >= deadline || !safe() { return }
    }
  }

  #if DEVICES
  // CGDisplayIsActive can become true while the GPU is still changing timings.
  // Bound the extra delay so a lost parent or lid closure still gets the DDC fallback.
  static func settleOutput(read: () -> [Int]?, wait: () -> Void) {
    var previous: [Int]?
    var matches = 0
    for attempt in 0...10 {
      if attempt > 0 { wait() }
      let current = read()
      matches = current != nil && current == previous ? matches + 1 : 0
      if matches == 4 { return }
      previous = current
    }
  }
  #endif

  static func helper() -> Never {
    typealias SetEnabled = @convention(c) (CGDisplayConfigRef, CGDirectDisplayID, Bool) -> Int32
    let args = CommandLine.arguments
    guard args.count == 4, let id = UInt32(args[2]), let lid = UInt32(args[3]),
      CGDisplayIsBuiltin(lid) != 0, CGDisplayIsActive(lid) != 0, isHKC(id),
      let symbol = dlsym(UnsafeMutableRawPointer(bitPattern: -2), "CGSConfigureDisplayEnabled")
    else { exit(2) }
    let set = unsafeBitCast(symbol, to: SetEnabled.self)
    func change(_ enabled: Bool) -> Bool {
      var ref: CGDisplayConfigRef?
      guard CGBeginDisplayConfiguration(&ref) == .success, let ref else { return false }
      guard set(ref, id, enabled) == 0 else {
        CGCancelDisplayConfiguration(ref)
        return false
      }
      return CGCompleteDisplayConfiguration(ref, []) == .success
    }
    #if DEVICES
    let rebuild = args[1] == "--rebuild"
    if rebuild && !DisplayRecovery.independent(id,lid) { exit(2) }
    #else
    let rebuild = false
    #endif
    guard change(false) else { exit(3) }
    waitForRelease(STDIN_FILENO, timeout:rebuild ? 3:nil) {
      CGDisplayIsActive(lid) != 0 && CGDisplayIsActive(id) == 0
    }
    if CGDisplayIsActive(id) == 0 { _ = change(true) }
    #if DEVICES
    if rebuild {
      // This helper only cycles the local output. Never write a monitor input.
      for attempt in 0..<20 {
        if isHKC(id) { exit(0) }
        if attempt == 8 && CGDisplayIsActive(id) == 0 { _ = change(true) }
        Thread.sleep(forTimeInterval:0.15)
      }
      exit(4)
    }
    // Only the parked DP desktop goes through this path. Manual HDMI rebuild exits above.
    settleOutput(read: {
      guard isHKC(id), CGDisplayIsOnline(id) != 0, CGDisplayIsAsleep(id) == 0,
            let mode = CGDisplayCopyDisplayMode(id) else { return nil }
      return [mode.width, mode.height, mode.pixelWidth, mode.pixelHeight,
              Int(mode.ioDisplayModeID), Int((mode.refreshRate * 1000).rounded())]
    }, wait: { Thread.sleep(forTimeInterval: 0.2) })
    // Parent exit or lid closure must not leave the monitor on the other input.
    for _ in 0..<45 {
      if isHKC(id) { _ = DeskSwitch.select(id, DeskProfile.macInput); break }
      Thread.sleep(forTimeInterval:0.15)
    }
    #endif
    exit(0)
  }
}
