import AppKit

// macOS can acknowledge CGDisplayHideCursor without hiding a background
// application's pointer. Deskflow's OSXComputer uses SetsCursorInBackground.
// Resolve this optional WindowServer API only for our own process connection.
private enum BackgroundCursor {
    typealias Connection = @convention(c) () -> Int32
    typealias Property = @convention(c) (Int32,Int32,CFString,CFTypeRef) -> Int32
    static func set(_ value: Bool) -> Bool {
        let symbols = UnsafeMutableRawPointer(bitPattern:-2) // RTLD_DEFAULT
        guard let current = dlsym(symbols,"_CGSDefaultConnection"),
              let setter = dlsym(symbols,"CGSSetConnectionProperty") else { return false }
        let connection = unsafeBitCast(current,to:Connection.self)()
        guard connection != 0 else { return false }
        return unsafeBitCast(setter,to:Property.self)(connection,connection,
            "SetsCursorInBackground" as CFString, value ? kCFBooleanTrue : kCFBooleanFalse) == 0
    }
}

final class LocalCursor {
    private var display: CGDirectDisplayID?
    private var background = false
    private var detached = false
    private let associate: (Bool) -> CGError
    private let source = CGEventSource(stateID:.combinedSessionState)
    private let change: (CGDirectDisplayID,Bool) -> CGError
    private let configure: (Bool) -> Bool

    init(change: @escaping (CGDirectDisplayID,Bool) -> CGError = { id,hide in
        hide ? CGDisplayHideCursor(id) : CGDisplayShowCursor(id)
    }, configure: ((Bool) -> Bool)? = nil,
       associate: @escaping (Bool) -> CGError = { CGAssociateMouseAndMouseCursorPosition($0 ? 1 : 0) }) {
        self.associate = associate
        source?.localEventsSuppressionInterval = 0
        self.change = change
        self.configure = configure ?? BackgroundCursor.set
    }

    func hide() {
        guard display == nil else { return }
        background = configure(true)
        let id = CGMainDisplayID()
        if change(id,true) == .success {
            display = id
            // As in Deskflow OSXComputer::leave, freeze after hiding. Deltas
            // still arrive while the system pointer no longer follows them.
            if !detached { detached = associate(false) == .success }
        }
        else { restore() }
    }

    func restore() {
        // Reconnect even if showing the cursor fails. Retry on the idle pulse.
        if detached { detached = associate(true) != .success }
        if let display {
            guard change(display,false) == .success else { return }
            self.display = nil
        }
        if background { background = !configure(false) }
    }
    deinit { restore() }
}
