import AppKit
import Carbon.HIToolbox

// The system may synchronously request a file URL on the pasteboard owner's
// main thread. Only the small provider process waits for a verified file.
private struct PasteboardOffer:Codable {
    let expected:Int
    let board:String
}

final class PasteboardOwner:NSObject,NSPasteboardItemDataProvider {
    private var sequence=0
    private var requested=false
    private let board:NSPasteboard
    private let parent=getppid()

    private init(_ board:NSPasteboard){ self.board=board }

    private func report(_ value:String) {
        do { try FileHandle.standardOutput.write(contentsOf:Data((value+"\n").utf8)) }
        catch { exit(1) }
    }

    static func run()->Never {
        guard let line=readLine(),let offer=try? JSONDecoder().decode(PasteboardOffer.self,from:Data(line.utf8))
            else { exit(1) }
        #if TRIAL
        guard offer.board.hasPrefix("DualDeskTrial-") else { exit(1) }
        let board=NSPasteboard(name:.init(offer.board))
        #else
        guard offer.board==NSPasteboard.general.name.rawValue else { exit(1) }
        let board=NSPasteboard.general
        #endif
        let owner=PasteboardOwner(board)
        let item=NSPasteboardItem()
        guard item.setDataProvider(owner,forTypes:[.fileURL]),board.changeCount==offer.expected else { exit(1) }
        item.setString("",forType:.init("org.nspasteboard.TransientType"))
        board.prepareForNewContents(with:.currentHostOnly)
        guard board.writeObjects([item]) else { exit(1) }
        owner.sequence=board.changeCount
        owner.report("owned "+String(owner.sequence))
        let end=ProcessInfo.processInfo.systemUptime+615
        let timer=Timer.scheduledTimer(withTimeInterval:0.4,repeats:true){ _ in
            if getppid() != owner.parent || ProcessInfo.processInfo.systemUptime>end ||
                board.changeCount != owner.sequence { exit(0) }
        }
        withExtendedLifetime((owner,item,timer)) { RunLoop.current.run() }
        exit(0)
    }

    func pasteboard(_ pasteboard:NSPasteboard?,item:NSPasteboardItem,provideDataForType type:NSPasteboard.PasteboardType){
        guard type == .fileURL, !requested, board.changeCount==sequence else {return}
        requested=true
        report("request")
        guard let line=readLine(),let bytes=Data(base64Encoded:line),
              let path=String(data:bytes,encoding:.utf8),!path.isEmpty else { return }
        let url=URL(fileURLWithPath:path)
        guard url.deletingLastPathComponent().lastPathComponent.hasPrefix("DualDeskPaste-"),
              board.changeCount==sequence, item.setString(url.absoluteString,forType:.fileURL)
              else { report("failed"); return }
        report("ready")
    }
}

struct PasteCompletion:Decodable {
    let PasteRequest:String
    let Delivered:Bool
}

// Track the V key independently. Releasing Shift or Option while V is
// still held must never turn a different shortcut into a new paste.
struct PasteShortcut {
    var vDown:Bool
    var flags:CGEventFlags
    var conflicting:Bool { !flags.intersection([.maskShift,.maskControl,.maskAlternate,.maskSecondaryFn]).isEmpty }
    static func current()->Self {
        Self(vDown:CGEventSource.keyState(.combinedSessionState,key:CGKeyCode(kVK_ANSI_V)),
             flags:CGEventSource.flagsState(.combinedSessionState))
    }
}

// The owner process has no access to the device registry, source path or
// connection. The session process checks the gesture and the reference.
final class ApplicationPaste {
    typealias Start=(String,String,String,URL)->Void
    private let board:NSPasteboard
    private let keys:()->PasteShortcut
    private let trusted:()->Bool
    private var context:(device:String,item:FileReference)?
    private var process:Process?
    private var input:Pipe?
    private var timer:Timer?
    private var busy=false
    private var lastDown=false
    private var gestureUntil:TimeInterval=0
    private var refused=false
    private var retried=false
    private var retryAt:TimeInterval=0
    private var attempt=""
    private var ownerStarted:TimeInterval=0
    private var requestStarted:TimeInterval=0
    private var staged:URL?
    private var pendingFolders=[String:URL]()
    private(set) var installing=false
    private(set) var sequence:Int?
    var installed:((Int)->Void)?
    var start:Start?
    var cancel:((String,String,String)->Void)?
    var unavailable:((String,String)->Void)?
    private var now:TimeInterval { ProcessInfo.processInfo.systemUptime }

    init(_ board:NSPasteboard,keys:@escaping ()->PasteShortcut=PasteShortcut.current,
         trusted:@escaping ()->Bool={AXIsProcessTrusted()}) {
        self.board=board
        self.keys=keys
        self.trusted=trusted
    }

    func update(_ device:String,_ files:FileClipboardState?) {
        guard let files,files.Native==true,!files.Receive.isEmpty,let item=files.Incoming,!item.group else {
            stop()
            return
        }
        if device != context?.device || item.Token != context?.item.Token {
            stop()
            context=(device,item)
        }
    }

    func offer(_ expected:Int) {
        guard let context,process==nil,board.changeCount==expected else {return}
        guard trusted() else {unavailable?(context.device,context.item.Token);return}
        lastDown=keys().vDown
        launch(expected)
    }

    private func launch(_ expected:Int) {
        guard let url=Bundle.main.executableURL,board.changeCount==expected else {return}
        retire()
        let owner=Process(),commands=Pipe(),events=Pipe()
        owner.executableURL=url
        owner.arguments=["--provide-file"]
        owner.standardInput=commands
        owner.standardOutput=events
        owner.standardError=FileHandle.nullDevice
        guard fcntl(commands.fileHandleForWriting.fileDescriptor,F_SETNOSIGPIPE,1)==0 else { fail();return }
        process=owner
        input=commands
        installing=true
        ownerStarted=now
        do {
            let config=PasteboardOffer(expected:expected,board:board.name.rawValue)
            var data=try JSONEncoder().encode(config)
            data.append(10)
            try owner.run()
            try commands.fileHandleForWriting.write(contentsOf:data)
        }catch { fail();return }
        if timer==nil {
            let timer=Timer(timeInterval:0.025,repeats:true){ [weak self] _ in self?.tick() }
            self.timer=timer
            RunLoop.main.add(timer,forMode:.common)
        }
        DispatchQueue.global(qos:.userInitiated).async { [weak self] in
            var bytes=Data()
            while true {
                let chunk=events.fileHandleForReading.availableData
                if chunk.isEmpty {break}
                bytes.append(chunk)
                while let end=bytes.firstIndex(of:10){
                    let event=String(decoding:bytes[..<end],as:UTF8.self)
                    bytes.removeSubrange(...end)
                    DispatchQueue.main.async { [weak self] in
                        guard let self,self.process===owner else {return}
                        self.handle(event)
                    }
                }
                if bytes.count>128 {break}
            }
            owner.waitUntilExit()
            DispatchQueue.main.async { [weak self] in
                guard let self,self.process===owner else {return}
                if self.installing { self.fail() } else { self.stop() }
            }
        }
    }

    private func write(_ value:String) {
        do { try input?.fileHandleForWriting.write(contentsOf:Data((value+"\n").utf8)) }
        catch { fail() }
    }
    private func sample()->Bool {
        let key=keys()
        defer{lastDown=key.vDown}
        if key.conflicting {gestureUntil=0;return false}
        guard key.vDown && !lastDown else {return false}
        guard key.flags.contains(.maskCommand) else {gestureUntil=0;return false}
        gestureUntil=now+1.2
        return true
    }
    private func tick() {
        if installing {
            if now-ownerStarted>5 {fail()}
            return
        }
        guard let sequence else {return}
        if board.changeCount != sequence {stop();return}
        if busy {
            if now-requestStarted>185 {fail()}
            return
        }
        guard staged==nil else {return}
        let pressed=sample()
        if refused && (pressed || !retried && now>=retryAt) {
            retried=true
            refused=false
            launch(sequence)
        }
    }

    private func handle(_ event:String) {
        if event.hasPrefix("owned "),let n=Int(event.dropFirst(6)) {
            sequence=n
            installed?(n)
            installing=false
            return
        }
        if event=="failed" {fail();return}
        guard event=="request" else {return}
        guard let context,!busy,staged==nil,let sequence,sequence==board.changeCount else {stop();return}
        _=sample()
        guard now<=gestureUntil, trusted(),let start else {
            // A refused AppKit promise is consumed. Re-advertise it once, then
            // only on a fresh shortcut. Never replace a newer local copy.
            refused=true
            retryAt=now+0.25
            write("-")
            return
        }
        gestureUntil=0
        let folder=FileManager.default.temporaryDirectory.appendingPathComponent("DualDeskPaste-"+UUID().uuidString,isDirectory:true)
        let file=folder.appendingPathComponent(context.item.Name,isDirectory:false)
        guard file.deletingLastPathComponent().standardizedFileURL==folder.standardizedFileURL else {fail();return}
        do {try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:false,attributes:[.posixPermissions:0o700])}
        catch {fail();return}
        staged=file
        busy=true
        requestStarted=now
        attempt=UUID().uuidString.replacingOccurrences(of:"-",with:"")
        start(context.device,context.item.Token,attempt,file)
    }

    func complete(_ result:PasteCompletion) {
        // Cancellation is asynchronous. The core may have held a .part file
        // when we retired the owner. Only retry removing an empty folder.
        if let folder=pendingFolders.removeValue(forKey:result.PasteRequest) {
            _=rmdir(folder.path)
            return
        }
        guard busy,result.PasteRequest==attempt,let staged else {return}
        busy=false
        guard result.Delivered,sequence==board.changeCount else {
            write("-")
            stop()
            return
        }
        write(Data(staged.path.utf8).base64EncodedString())
    }
    private func fail(){
        if let context {unavailable?(context.device,context.item.Token)}
        stop()
    }
    private func retire(){
        try? input?.fileHandleForWriting.close()
        if let process,process.isRunning { process.terminate() }
        process=nil
        input=nil
    }
    func stop() {
        let cancelled=busy ? attempt:nil
        if busy,let context {
            busy=false
            cancel?(context.device,context.item.Token,attempt)
        }
        retire()
        if let sequence,board.changeCount==sequence {
            // The advertised URL is no longer usable. Clear only our offer.
            board.clearContents()
            installed?(board.changeCount)
        }
        timer?.invalidate()
        timer=nil
        sequence=nil
        context=nil
        busy=false
        attempt=""
        installing=false
        gestureUntil=0
        retried=false
        refused=false
        if let staged {
            // Only unlink our own file. Do not recursively remove a directory
            // another application may have written to.
            _=unlink(staged.path)
            let folder=staged.deletingLastPathComponent()
            if rmdir(folder.path) != 0,errno==ENOTEMPTY,let cancelled {
                pendingFolders[cancelled]=folder
            }
        }
        staged=nil
    }
    deinit {stop()}
}
