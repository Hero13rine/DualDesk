import AppKit
import SwiftUI

// Exercise AppKit handlers without stealing keyboard focus from the user.
final class SyntheticWindow: NSWindow {
    override var isKeyWindow: Bool { true }
}

@main struct Trial {
    @MainActor static func recoveryTrial() throws {
        func waits(_ samples:[[Int]?])->Int {
            var index=0
            OutputLease.settleOutput(read:{samples[min(index,samples.count-1)]},wait:{index+=1})
            return index
        }
        precondition(waits([[75]])==4)
        precondition(waits([nil,[60],[60],nil,[75]])==8)
        precondition(waits([[60],[60],[75]])==6)
        precondition(waits([nil])==10)
        print("PASS HDMI return waits for stable output, resets on timing change or signal loss, bounded fallback")
        var reads:[SignalCheck.Reading]=[.hdmi,.unknown,.hdmi,.hdmi]
        let settled=SignalCheck.probe(valid:{true},wait:{},read:{reads.removeFirst()})
        precondition(settled?.stable==true && reads.isEmpty)
        reads=[.dp,.unknown,.unavailable,.hdmi]
        let unstable=SignalCheck.probe(valid:{true},wait:{},read:{reads.removeFirst()})
        precondition(unstable?.stable==false && reads.isEmpty)
        let canceled=DisplayPermit()
        precondition(SignalCheck.probe(valid:{canceled.active},wait:{canceled.cancel()},read:{.hdmi})==nil)
        var order=[String]()
        let returning=DisplayPermit()
        let checked=SignalCheck.beforeRelease(returning,restore:{order.append("restore");return true},
            verify:{order.append("read");return settled})
        precondition(checked?.stable==true && order==["restore","read"])
        precondition(SignalCheck.beforeRelease(returning,restore:{false},verify:{fatalError()})==nil)
        precondition(SignalCheck.beforeRelease(returning,restore:{true},verify:{unstable})?.stable==false)
        precondition(SignalCheck.beforeRelease(returning,restore:{returning.cancel();return true},verify:{fatalError()})==nil)
        precondition(SignalCheck.beforeRelease(returning,restore:{fatalError()},verify:{fatalError()})==nil)
        let duringRead=DisplayPermit()
        precondition(SignalCheck.beforeRelease(duringRead,restore:{true},verify:{duringRead.cancel();return settled})==nil)
        print("PASS HDMI release follows restore and readback, rejects failed restore, unstable input and stale callbacks")
        precondition(settled!.warning(restored:true)==nil)
        precondition(settled!.warning(restored:false) != nil)
        precondition(SignalCheck(samples:[.hdmi,.changed]).warning(restored:true)?.contains("变化")==true)
        let warning=unstable!.warning(restored:true)!
        let check=ImageRenderer(content:ReturnCheckPanel(message:warning,problem:{},dismiss:{}).background(Color(nsColor:.windowBackgroundColor)))
        check.scale=2
        let snapshot=NSBitmapImageRep(cgImage:check.cgImage!)
        try snapshot.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/return-check.png"))
        print("PASS normal HDMI is silent, warning on failed restore, changed mode or unstable signal")
        let timer=ReturnHintTimer()
        var hides=0
        precondition(ReturnHintTimer.duration==6)
        timer.start(after:0.04){hides+=100}
        timer.start(after:0.10){hides+=1}
        RunLoop.main.run(until:Date().addingTimeInterval(0.22))
        precondition(hides==1)
        timer.start(after:0.04){hides+=1}
        timer.cancel()
        RunLoop.main.run(until:Date().addingTimeInterval(0.10))
        precondition(hides==1)
        for hotkey in [true,false] {
            let view=ReturnHint(shortcut:hotkey,home:{},quick:{},dismiss:{})
            let preview=ImageRenderer(content:view.padding(6).background(Color(nsColor:.windowBackgroundColor)))
            preview.scale=2
            let bitmap=NSBitmapImageRep(cgImage:preview.cgImage!)
            precondition(bitmap.pixelsWide<600 && bitmap.pixelsHigh<150)
            try bitmap.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/return-hint-\(hotkey).png"))
        }
        print("PASS return hint timeout, reopen, cancellation and unavailable shortcut layout")
        for n in 0...7 {
            var steps=""
            let permit=DisplayPermit()
            if n==0 {permit.cancel()}
            let result=DisplayRecovery.run(permit:permit,
                ready:{steps+="A";if n==1 {permit.cancel()};return n != 2},
                pause:{steps+="B";if n==4 {permit.cancel()};return n != 3},
                resume:{steps+="C";return n != 4},
                readHDMI:{steps+="D";return n != 5},
                originalMode:{steps+="E";return n != 6})
            precondition(steps==["","A","A","AB","ABC","ABCD","ABCDE","ABCDE"][n])
            precondition(result==[DisplayRecovery.Result.blocked,.blocked,.blocked,.uncertain,.uncertain,.uncertain,.changed,.readBack][n])
        }
        print("PASS recovery cancellation during preflight, unconditional resume, uncertain DDC and mode mismatch")
        for i in 0...2 {
            let pipe=Pipe()
            if i==0 {try pipe.fileHandleForWriting.close()}
            var checks=0
            OutputLease.waitForRelease(pipe.fileHandleForReading.fileDescriptor,timeout:0.05,interval:5){
                checks+=1
                return i != 1
            }
            precondition(i==0 ? checks==0 : i==1 ? checks==1 : checks>1)
            if i != 0 {try pipe.fileHandleForWriting.close()}
        }
        print("PASS output helper pipe EOF, lid closure and stalled parent deadline without display changes")
        let panel=ImageRenderer(content:RecoveryPanel(busy:false,notice:"",quick:{},rebuild:{},dismiss:{}).background(Color(nsColor:.windowBackgroundColor)))
        panel.scale=2
        let image=NSBitmapImageRep(cgImage:panel.cgImage!)
        try image.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/recovery-panel.png"))
    }

    @MainActor static func inputTrial() {
        let bounds = NSRect(x:0,y:0,width:400,height:200)
        let w = SyntheticWindow(contentRect:bounds,styleMask:.titled,backing:.buffered,defer:false)
        w.isReleasedWhenClosed = false
        let pad = ControlSurface(frame:bounds)
        w.contentView = pad
        pad.syntheticSecureInput=false
        var commands = [String]()
        func click(_ x:CGFloat) -> NSEvent {
            NSEvent.mouseEvent(with:.leftMouseDown,location:.init(x:x,y:100),modifierFlags:[],timestamp:0,
                               windowNumber:w.windowNumber,context:nil,eventNumber:0,clickCount:1,pressure:1)!
        }
        func key(_ code:UInt16) -> NSEvent {
            NSEvent.keyEvent(with:.keyDown,location:.zero,modifierFlags:[],timestamp:0,windowNumber:w.windowNumber,
                             context:nil,characters:"",charactersIgnoringModifiers:"",isARepeat:false,keyCode:code)!
        }
        pad.pictureArea=CGRect(x:0,y:0,width:1,height:1)
        for _ in 0..<2 {
            pad.updateTrackingAreas()
            precondition(pad.trackingAreas.filter{$0.owner === pad &&
                $0.options.contains([.cursorUpdate,.inVisibleRect,.mouseEnteredAndExited])}.count==1)
        }
        NSCursor.iBeam.push()
        pad.cursorUpdate(with:click(200))
        precondition(NSCursor.current == NSCursor.arrow)
        NSCursor.pop()
        precondition(commands.isEmpty)
        pad.pictureArea=nil
        print("PASS picture cursor update replaces I-beam with arrow without control or duplicate tracking")
        for reason in 0...2 {
            commands = []
            pad.bind(String(reason)) { commands.append($0 + $1) }
            pad.keyDown(with:key(0))
            pad.mouseDown(with:click(200))
            precondition(commands == ["inputmove,32767,32767"])
            pad.mouseDown(with:click(200))
            pad.keyDown(with:key(0))
            precondition(commands.suffix(2) == ["inputbutton,1,1","inputkey,65,1"])
            if reason == 0 { pad.keyDown(with:key(53)) }
            if reason == 1 { pad.mouseDragged(with:click(-1)) }
            if reason == 2 { NotificationCenter.default.post(name:NSWindow.didResignKeyNotification,object:w) }
            pad.keyDown(with:key(0))
            precondition(commands.last == "endInput" && commands.count == 5)
        }
        func commandEvent(_ type:NSEvent.EventType, _ code:UInt16) -> NSEvent {
            NSEvent.keyEvent(with:type,location:.zero,modifierFlags:.command,timestamp:0,windowNumber:w.windowNumber,
                             context:nil,characters:"",charactersIgnoringModifiers:"",isARepeat:false,keyCode:code)!
        }
        pad.bind("legacy") { commands.append($0 + $1) }
        pad.mouseDown(with:click(200))
        commands = []
        pad.keyDown(with:key(0))
        pad.keyUp(with:commandEvent(.keyUp,0))
        pad.keyDown(with:commandEvent(.keyDown,9))
        pad.keyUp(with:key(9))
        precondition(commands == ["inputkey,65,1","inputkey,65,0"], "legacy key release mismatch")
        pad.stop()
        pad.bind("modern") { commands.append($0 + $1) }
        pad.mapping = ShortcutMapping(windowsKey:true)
        pad.mouseDown(with:click(200))
        commands = []
        precondition(pad.performKeyEquivalent(with:commandEvent(.keyDown,9)))
        pad.keyUp(with:commandEvent(.keyUp,9))
        pad.flagsChanged(with:key(55))
        precondition(commands == ["inputkey,91,1","inputkey,86,1","inputkey,86,0","inputkey,91,0"])
        pad.stop()
        print("PASS legacy release across Command changes and exactly one control-pad Win+V")
        pad.pictureArea=PictureCanvas.area(MonitorRect(Key:"left",X:-800,Y:0,W:800,H:600),
            CGRect(x:-800,y:0,width:1600,height:600))
        commands=[]
        pad.bind("picture") { commands.append($0+$1) }
        pad.mouseDown(with:click(200))
        precondition(commands==["inputmove,16383,32767"])
        pad.stop()
        print("PASS selected negative-origin screen in scaled picture")
        var releases=0
        var permit=false
        commands=[]
        pad.bind("shared",claim:{permit},release:{ releases+=1 }) { commands.append($0+$1) }
        pad.mouseDown(with:click(200))
        precondition(commands.isEmpty)
        permit=true
        for reason in 0...3 {
            commands=[]
            pad.mouseDown(with:click(200))
            pad.mouseUp(with:click(200))
            precondition(commands==["inputenter,0,0","inputmove,16383,32767","inputbutton,1,1","inputmove,16383,32767","inputbutton,1,0"])
            if reason==0 { pad.keyDown(with:key(53)) }
            if reason==1 { pad.mouseExited(with:click(-1)) }
            if reason==2 { pad.mouseDragged(with:click(-1)) }
            if reason==3 { NotificationCenter.default.post(name:NSWindow.didResignKeyNotification,object:w) }
            pad.keyDown(with:key(0))
            pad.mouseExited(with:click(-1))
            precondition(commands.count==6 && commands.last=="inputleave,0,0" && releases==reason+1)
        }
        pad.stop()
        precondition(releases==4 && !commands.contains("endInput"))
        pad.bind("text",claim:{true},release:{}){commands.append($0+$1)}
        pad.mouseDown(with:click(200))
        commands=[]
        pad.insertText("中🙂",replacementRange:NSRange(location:NSNotFound,length:0))
        precondition(commands==["inputunicode,20013,0","inputunicode,128578,0"])
        commands=[]
        precondition(pad.performKeyEquivalent(with:commandEvent(.keyDown,9)))
        precondition(commands==["inputkey,17,1","inputkey,86,1","inputkey,86,0","inputkey,17,0"])
        for (code,key) in [(8,67),(9,86),(0,65),(7,88),(6,90),(16,89),(3,70),(1,83)] {
            commands=[]
            precondition(pad.performKeyEquivalent(with:commandEvent(.keyDown,UInt16(code))))
            precondition(commands==["inputkey,17,1","inputkey,\(key),1","inputkey,\(key),0","inputkey,17,0"])
        }
        let none=NSRange(location:NSNotFound,length:0)
        func compose(){
            pad.setMarkedText("zhong",selectedRange:NSRange(location:5,length:0),replacementRange:none)
            precondition(pad.hasMarkedText() && !commands.contains("inputunicode,122,0"))
        }
        commands=[]
        compose()
        precondition(pad.performKeyEquivalent(with:commandEvent(.keyDown,9)))
        pad.keyDown(with:key(53))
        precondition(!pad.hasMarkedText() && commands.isEmpty && pad.string.isEmpty)
        compose()
        pad.insertText(NSAttributedString(string:"中"),replacementRange:none)
        precondition(commands==["inputunicode,20013,0"] && !pad.hasMarkedText())
        compose()
        NotificationCenter.default.post(name:NSWindow.didResignKeyNotification,object:w)
        pad.insertText("迟",replacementRange:none)
        precondition(commands==["inputunicode,20013,0","inputleave,0,0"] && !pad.hasMarkedText())
        commands=[]
        pad.syntheticSecureInput=true
        pad.mouseDown(with:click(200))
        precondition(commands.isEmpty)
        pad.syntheticSecureInput=false
        pad.mouseDown(with:click(200))
        pad.syntheticSecureInput=true
        pad.keyDown(with:key(0))
        precondition(commands.last=="inputleave,0,0" && !commands.contains("inputkey,65,1"))
        pad.stop()
        pad.syntheticSecureInput=false
        pad.macPicture=true
        pad.pictureArea=CGRect(x:0,y:0,width:1,height:1)
        pad.bind("twin",claim:{true},release:{}){commands.append($0+$1)}
        commands=[]
        pad.mouseDown(with:click(200))
        precondition(commands.contains("inputmove,32767,32767"))
        commands=[]
        precondition(pad.performKeyEquivalent(with:commandEvent(.keyDown,9)))
        precondition(commands==["inputkey,91,1","inputkey,86,1","inputkey,86,0","inputkey,91,0"])
        pad.stop()
        print("PASS Mac twin viewer relative position and Command+V")
        print("PASS all eight picture chords, IME commit, Esc, focus loss, late text and protected input")
        print("PASS picture Unicode and Ctrl+V without changing ordinary Win+V")
        print("PASS shared picture first click, Esc, exit, drag, focus loss and re-entry")
        w.close()
        print("PASS AppKit control pad gating, coordinates, Esc, drag outside and focus loss")
    }

    @MainActor static func main() throws {
        if try ApplicationPasteTrial.handleArguments() {return}
        let app = NSApplication.shared
        app.setActivationPolicy(.accessory)
        do {
            final class Candidate {
                var match:Bool?
                init(_ match:Bool?) { self.match=match }
            }
            var scan=DeskflowScan<Candidate>(),reads=0
            let other=Candidate(false),pending=Candidate(nil),launched=Candidate(true)
            func detect(_ apps:[Candidate],_ time:Double)->Bool {
                scan.occupied(apps,now:time){reads+=1;return $0.match}
            }
            precondition(!detect([other,pending],0) && reads==2)
            precondition(!detect([other,pending],0.2) && reads==3)
            pending.match=true
            precondition(detect([other,pending],0.4))
            precondition(!detect([other],0.6) && detect([launched],0.7))
            precondition(!detect([other],0.8))
            other.match=true
            precondition(detect([other],1.9))
            print("PASS Mac input pulse rechecks unresolved apps, replacement, termination and periodic refresh")
            let center=NotificationCenter()
            var running=true,changes=[Bool]()
            var monitor:KeyboardAvailability?=KeyboardAvailability(center:center,interval:0.04,
                probe:{running},changed:{changes.append($0)})
            precondition(monitor?.occupied==true && changes.isEmpty)
            center.post(name:NSWorkspace.didTerminateApplicationNotification,object:nil)
            precondition(changes.isEmpty)
            running=false
            RunLoop.main.run(until:Date().addingTimeInterval(0.22))
            precondition(changes==[false])
            running=true
            center.post(name:NSWorkspace.didLaunchApplicationNotification,object:nil)
            running=false
            center.post(name:NSWorkspace.didTerminateApplicationNotification,object:nil)
            center.post(name:NSWorkspace.didTerminateApplicationNotification,object:nil)
            precondition(changes==[false,true,false])
            monitor=nil
            running=true
            center.post(name:NSWorkspace.didLaunchApplicationNotification,object:nil)
            precondition(changes==[false,true,false])
            print("PASS external keyboard startup, delayed exit, missing bundle metadata and observer teardown")
        }
        var timing=FrameTiming()
        precondition(timing.fps==nil && timing.p95==nil)
        timing.record(0)
        timing.record(-1)
        for i in 1...19 {timing.record(Double(i)*0.04)}
        timing.record(1.0)
        precondition(timing.count==21 && timing.fps==20 && abs(timing.p95!-40)<0.001 && abs(timing.longest!-240)<0.001)
        for i in 1...300 {timing.record(1+Double(i)*0.05)}
        precondition(timing.count==300)
        print("PASS bounded decode interval samples, percentile rank, stalls and FPS")
        let synthetic=CGContext(data:nil,width:360,height:220,bitsPerComponent:8,bytesPerRow:0,
            space:CGColorSpaceCreateDeviceRGB(),bitmapInfo:CGImageAlphaInfo.premultipliedLast.rawValue)!
        synthetic.setFillColor(CGColor(red:0.12,green:0.43,blue:0.96,alpha:1))
        synthetic.fill(CGRect(x:0,y:0,width:360,height:220))
        let jpeg=MacPictureSource.encode(synthetic.makeImage()!)!
        let jpegDecoded=CGImageSourceCreateImageAtIndex(CGImageSourceCreateWithData(jpeg as CFData,nil)!,0,nil)!
        precondition(jpegDecoded.width==360 && jpegDecoded.height==220)
        var macDecoder=PictureDecoder()
        precondition(macDecoder.decode(.init(PictureToken:"mac",Bytes:jpeg))?.width==360)
        precondition(macDecoder.decode(.init(PictureToken:"mac",Bytes:Data([0,1,2])))==nil)
        print("PASS Mac picture synthetic JPEG encoding and viewer decoding")
        try DragTrial.run()
        try recoveryTrial()
        inputTrial()
        let tmp=FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        try FileManager.default.createDirectory(at:tmp,withIntermediateDirectories:true)
        let example=tmp.appendingPathComponent("sample.dat")
        try Data([7,9]).write(to:example)
        let alias=tmp.appendingPathComponent("link.dat")
        try FileManager.default.createSymbolicLink(at:alias,withDestinationURL:example)
        precondition(FilePanel.localFile([example])==example && FilePanel.localFile([tmp])==nil &&
            FilePanel.localFile([alias])==nil && FilePanel.localFile([example,example])==nil &&
            FilePanel.localFile([URL(string:"https://example.invalid/sample")!])==nil)
        try FileManager.default.removeItem(at:tmp)
        print("PASS Mac drop accepts one regular file and rejects folder, symlink, URL and multiple")
        var simulated:[CGEvent]=[]
        let receiver=MacReceiver { simulated.append($0) }
        receiver.approve("test")
        receiver.update("test","valid")
        receiver.receive(.init(Token:"expired",Events:[.init(Kind:"key",X:65,Y:1)]),arrived:ProcessInfo.processInfo.systemUptime)
        precondition(simulated.isEmpty)
        receiver.simulate(.init(Kind:"move",X:65535,Y:0))
        receiver.simulate(.init(Kind:"key",X:17,Y:1))
        receiver.simulate(.init(Kind:"key",X:67,Y:1))
        receiver.simulate(.init(Kind:"button",X:1,Y:1))
        receiver.simulate(.init(Kind:"move",X:30000,Y:40000))
        receiver.stop()
        precondition(simulated.map{$0.type} == [.mouseMoved,.flagsChanged,.keyDown,.leftMouseDown,.leftMouseDragged,.leftMouseUp,.keyUp,.flagsChanged])
        precondition(simulated[2].flags.contains(.maskCommand) && !simulated.last!.flags.contains(.maskCommand))
        precondition(simulated[2].getIntegerValueField(.keyboardEventKeycode)==8)
        receiver.stop()
        precondition(simulated.count==8)
        print("PASS Mac synthetic reverse pointer, drag, Ctrl+C and release without posting")
        var scopedEvents:[CGEvent]=[]
        let scopedReceiver=MacReceiver { scopedEvents.append($0) }
        let remotePanel=MonitorRect(Key:"syntheticMac",X:-1470,Y:100,W:1470,H:956)
        scopedReceiver.trialScreen=remotePanel
        scopedReceiver.trialFocus=true
        scopedReceiver.approve("reverse")
        scopedReceiver.update("reverse","shared",panels:[CGRect(x:0,y:0,width:1280,height:720),remotePanel.rect])
        scopedReceiver.sharedPicture=PictureState(Token:"view",Screen:remotePanel,Live:true,FromMac:true,Sending:true)
        scopedReceiver.simulate(.init(Kind:"pip:view",X:0,Y:0))
        scopedReceiver.simulate(.init(Kind:"move",X:65535,Y:0))
        scopedReceiver.simulate(.init(Kind:"button",X:1,Y:1))
        scopedReceiver.simulate(.init(Kind:"key",X:65,Y:1))
        scopedReceiver.trialFocus=false
        scopedReceiver.simulate(.init(Kind:"key",X:66,Y:1))
        precondition(scopedEvents.map{$0.type} == [.mouseMoved,.leftMouseDown,.keyDown,.leftMouseUp,.keyUp])
        precondition(scopedEvents.first?.location==CGPoint(x:-1,y:100))
        scopedReceiver.stop()
        precondition(scopedEvents.count==5)
        print("PASS reverse picture selected screen, foreground loss and release without posting")
        scopedEvents=[]
        scopedReceiver.trialFocus=true
        scopedReceiver.approve("mm")
        scopedReceiver.update("mm","shared2",panels:[remotePanel.rect],samePlatform:true)
        scopedReceiver.simulate(.init(Kind:"pip:view",X:0,Y:0))
        scopedReceiver.simulate(.init(Kind:"move",X:0,Y:65535))
        scopedReceiver.simulate(.init(Kind:"unicode",X:0x4e2d,Y:0))
        scopedReceiver.simulate(.init(Kind:"key",X:91,Y:1))
        scopedReceiver.trialFocus=false
        scopedReceiver.simulate(.init(Kind:"unicode",X:65,Y:0))
        precondition(scopedEvents.map{$0.type} == [.mouseMoved,.keyDown,.keyUp,.flagsChanged,.flagsChanged])
        precondition(scopedEvents[0].location==CGPoint(x:-1470,y:1055) && scopedEvents[3].flags.contains(.maskCommand))
        print("PASS Mac twin picture scoped coordinates, committed text, Command and focus release")
        var twinEvents:[CGEvent]=[]
        let twin=MacReceiver { twinEvents.append($0) }
        twin.approve("twin")
        twin.update("twin","session",samePlatform:true)
        twin.simulate(.init(Kind:"key",X:17,Y:1))
        precondition(twinEvents.last!.flags.contains(.maskControl) && !twinEvents.last!.flags.contains(.maskCommand))
        twin.simulate(.init(Kind:"key",X:91,Y:1))
        precondition(twinEvents.last!.flags.contains([.maskCommand,.maskControl]))
        twin.simulate(.init(Kind:"button",X:4,Y:1))
        precondition(twinEvents.last!.getIntegerValueField(.mouseEventButtonNumber)==3)
        twin.simulate(.init(Kind:"horizontal",X:40,Y:0))
        precondition(twinEvents.last!.type == .scrollWheel)
        twin.stop()
        precondition(twinEvents.last!.flags.intersection([.maskControl,.maskCommand]).isEmpty)
        print("PASS Mac to Mac keeps Control and Command separate and releases both")
        receiver.approve("edge")
        receiver.update("edge","session",panels:[CGRect(x:-800,y:-500,width:800,height:600),CGRect(x:0,y:0,width:900,height:600)])
        receiver.simulate(.init(Kind:"enter",X:0,Y:0))
        receiver.simulate(.init(Kind:"move",X:0,Y:0))
        precondition(simulated.last?.location==CGPoint(x:-800,y:-500))
        receiver.simulate(.init(Kind:"move",X:65535,Y:65535))
        precondition(simulated.last?.location==CGPoint(x:899,y:599))
        var invalidated=false
        receiver.cancel={ request,_ in invalidated=request=="edge" }
        receiver.simulate(.init(Kind:"move",X:65535,Y:0))
        precondition(invalidated && simulated.count==10)
        print("PASS negative Mac origin, last pixel and no injection into screen gaps")
        var failedRequest=""
        var failure:MacReceiver.Failure?
        receiver.cancel={ failedRequest=$0; failure=$1 }
        let bounds=CGRect(x:0,y:0,width:400,height:200)
        receiver.approve("idle")
        receiver.update("idle","idle",panels:[bounds])
        let late=ProcessInfo.processInfo.systemUptime-0.81
        receiver.receive(.init(Token:"idle",Events:[]),arrived:late)
        precondition(failure==nil)
        receiver.receive(.init(Token:"idle",Events:[]),arrived:ProcessInfo.processInfo.systemUptime)
        let beforeLate=simulated.count
        receiver.receive(.init(Token:"idle",Events:[.init(Kind:"enter",X:0,Y:0)]),arrived:late)
        precondition(failedRequest=="idle" && failure == .queuedInput && simulated.count==beforeLate)
        receiver.approve("cross")
        receiver.update("cross","cross",panels:[bounds])
        receiver.simulate(.init(Kind:"enter",X:0,Y:0))
        receiver.receive(.init(Token:"cross",Events:[]),arrived:late)
        precondition(failedRequest=="cross" && failure == .queuedInput)
        receiver.approve("drag")
        receiver.update("drag","drag")
        receiver.simulate(.init(Kind:"button",X:1,Y:1))
        receiver.receive(.init(Token:"drag",Events:[]),arrived:late)
        precondition(failedRequest=="drag" && failure == .queuedInput && simulated.last?.type == .leftMouseUp)
        receiver.approve("expired")
        receiver.update("expired","expired")
        receiver.receive(.init(Token:"expired",Events:[]),arrived:ProcessInfo.processInfo.systemUptime-1.3)
        precondition(failedRequest=="expired" && failure == .receiveTimeout)
        print("PASS idle heartbeat backlog, stale operation, active crossing, drag release and expiry")
        receiver.approve("keep")
        receiver.update("keep","keep",panels:[bounds])
        let notice=try JSONDecoder().decode(ReverseBatch.self,from:Data(#"{"Token":"keep","Events":[],"IdleOnly":true}"#.utf8))
        let lastCount=simulated.count
        for _ in 0..<5 {
            RunLoop.current.run(until:Date().addingTimeInterval(0.32))
            receiver.receive(notice,arrived:ProcessInfo.processInfo.systemUptime)
        }
        precondition(failedRequest != "keep" && simulated.count==lastCount)
        receiver.simulate(.init(Kind:"enter",X:0,Y:0))
        receiver.simulate(.init(Kind:"button",X:1,Y:1))
        receiver.receive(notice,arrived:ProcessInfo.processInfo.systemUptime)
        precondition(failedRequest=="keep" && failure == .invalidSession && simulated.last?.type == .leftMouseUp)
        receiver.approve("invalid")
        receiver.update("invalid","invalid",panels:[bounds])
        receiver.receive(.init(Token:"invalid",Events:[.init(Kind:"enter",X:0,Y:0)],IdleOnly:true),arrived:ProcessInfo.processInfo.systemUptime)
        precondition(failedRequest=="invalid" && simulated.count==lastCount+2)
        print("PASS Mac idle progress maintains readiness, never extends a held drag or carries input")
        receiver.approve("shared")
        receiver.update("shared","shared")
        receiver.simulate(.init(Kind:"key",X:65,Y:1))
        receiver.receive(.init(Token:"shared",Events:[]),arrived:ProcessInfo.processInfo.systemUptime-0.7)
        precondition(failedRequest=="shared" && simulated.last?.type == .keyUp)
        print("PASS stale Mac batch releases held key and reports the interrupted request")
        receiver.approve("timeout")
        receiver.update("timeout","timeout")
        receiver.simulate(.init(Kind:"key",X:65,Y:1))
        let deadline=Date().addingTimeInterval(3)
        while failedRequest != "timeout" && Date()<deadline {
            RunLoop.current.run(until:Date().addingTimeInterval(0.05))
        }
        precondition(failedRequest=="timeout" && simulated.last?.type == .keyUp)
        print("PASS Mac receive watchdog releases held key after heartbeat timeout")
        var visibility:[Bool]=[]
        var landings:[CGPoint]=[]
        let parked=ReturnedCursor(cursor:LocalCursor(change:{ _,hide in
            visibility.append(hide); return .success
        },configure:{ _ in true },associate:{ _ in fatalError("receiver must keep trackpad linked") }),observe:false,warp:{ point in
            precondition(visibility.last==true)
            landings.append(point)
            return .success
        })
        let mac=MacReceiver(cursor:parked) { e in
            precondition(e.getIntegerValueField(.eventSourceUserData)==ReturnedCursor.marker)
        }
        mac.approve("seam")
        mac.update("seam","active",panels:[CGRect(x:0,y:0,width:1280,height:800)])
        func arrive() {
            mac.simulate(.init(Kind:"enter",X:0,Y:0))
            mac.simulate(.init(Kind:"move",X:3200,Y:24000))
        }
        func depart() { mac.simulate(.init(Kind:"leave",X:0,Y:0)) }
        arrive(); depart()
        parked.activity(ReturnedCursor.marker)
        precondition(visibility == [true])
        parked.activity(nil)
        parked.activity(nil)
        precondition(visibility == [true,false])
        arrive(); depart()
        mac.simulate(.init(Kind:"enter",X:0,Y:0))
        precondition(visibility == [true,false,true])
        mac.simulate(.init(Kind:"move",X:62000,Y:9000))
        precondition(visibility == [true,false,true,false])
        precondition(landings == [CGPoint(x:(62000.0*1279/65535).rounded(),y:(9000.0*799/65535).rounded())])
        print("PASS receiving Mac positions the hidden cursor at the new landing before revealing it")
        depart()
        mac.update("","")
        mac.stop()
        precondition(visibility == [true,false,true,false,true,false])
        print("PASS receiving Mac hides only after return, restores for local input, re-entry and disconnect")
        let desk=DesktopMap(Source:[
            MonitorRect(Key:"a",X:0,Y:-800,W:1280,H:800),
            MonitorRect(Key:"b",X:0,Y:0,W:1280,H:800)],
            Target:[MonitorRect(Key:"c",X:-1080,Y:0,W:1080,H:1400),
                    MonitorRect(Key:"d",X:0,Y:0,W:1800,H:900)],
            Shift:Offset(X:2360,Y:-700),Key:"sample")
        precondition(desk.seams.count==2)
        func right(_ y:CGFloat)->Crossing? { desk.entrance(CGPoint(x:1279,y:y),CGPoint(x:10,y:0),livePosition:{nil}) }
        precondition(right(-750)==nil && right(-699)==nil && right(0)==nil)
        var walk=right(-300)!
        precondition(!walk.move(CGPoint(x:1100,y:0),dragging:false))
        precondition(walk.panel==desk.remote[1])
        precondition(!walk.move(CGPoint(x:0,y:1200),dragging:false) && walk.point.y<200)
        precondition(!walk.move(CGPoint(x:-2000,y:0),dragging:true))
        precondition(walk.panel==desk.remote[0])
        precondition(walk.move(CGPoint(x:-10,y:0),dragging:false))
        precondition(walk.display==desk.local[1] && walk.landing.y>190)
        print("PASS two return seams, negative origin, held button, L-shaped desktop and gaps")
        for edge in ScreenEdge.allCases {
            let x=Int(edge.horizontal ? edge.sign*800:0)
            let y=Int(edge.horizontal ? 0:edge.sign*800)
            let square=MonitorRect(Key:"test",X:0,Y:0,W:800,H:800)
            let m=DesktopMap(Source:[square],Target:[square],Shift:Offset(X:x,Y:y),Key:"test")
            let p=CGPoint(x:400+x/2,y:400+y/2)
            var crossing=m.entrance(p,CGPoint(x:x,y:y),livePosition:{p})!
            precondition(crossing.move(CGPoint(x:-x,y:-y),dragging:false))
            precondition(square.rect.contains(crossing.landing))
        }
        print("PASS all four V5 screen entry and return directions")
        do {
            let a=MonitorRect(Key:"a",X:0,Y:0,W:800,H:800)
            for side in ScreenEdge.allCases {
                let v=CGPoint(x:side.horizontal ? side.sign:0,y:side.horizontal ? 0:side.sign)
                let edge=CGPoint(x:400+400*v.x,y:400+400*v.y)
                let map=DesktopMap(Source:[a],Target:[a],Shift:Offset(X:Int(v.x)*800,Y:Int(v.y)*800),Key:"t")
                func offset(_ n:CGFloat)->CGPoint {CGPoint(x:edge.x+v.x*n,y:edge.y+v.y*n)}
                for (distance,expected) in [(5,2),(14,10),(70,32)] {
                    var route=map.entrance(edge,CGPoint(x:v.x*CGFloat(distance),y:v.y*CGFloat(distance)),
                        previous:offset(-4),livePosition:{offset(-4)})!
                    precondition(route.point==offset(CGFloat(expected)))
                    let back=CGFloat(expected)+7
                    precondition(route.move(CGPoint(x:-v.x*back,y:-v.y*back),dragging:false))
                    precondition(abs(route.landing.x-offset(-7).x)<=1 && abs(route.landing.y-offset(-7).y)<=1)
                    precondition(map.entrance(route.landing,v,livePosition:{route.landing})==nil)
                }
                if side == .left {
                    precondition(map.entrance(edge,v,previous:offset(-5),livePosition:{offset(-5)})==nil)
                }
            }
        }
        print("PASS mapped seams preserve excess, limit jumps, reject early left contact and prevent bounce")
        for side in ScreenEdge.allCases {
            let square=MonitorRect(Key:"a",X:0,Y:0,W:800,H:800)
            let raw=MonitorRect(Key:"b",X:-100,Y:200,W:side.horizontal ? 800:1600,H:side.horizontal ? 1600:800)
            let dest=MonitorRect(Key:"b",X:side.horizontal ? Int(side.sign*800):0,Y:side.horizontal ? 0:Int(side.sign*800),W:800,H:800)
            let map=DesktopMap(Source:[square],Target:[raw],Shift:Offset(X:0,Y:0),Key:"t",FitSide:side.rawValue,Projected:[dest])
            let p=CGPoint(x:side.horizontal ? 400+side.sign*400:640,y:side.horizontal ? 640:400+side.sign*400)
            let step=CGPoint(x:side.horizontal ? side.sign*10:0,y:side.horizontal ? 0:side.sign*10)
            var route=map.entrance(p,step,previous:CGPoint(x:p.x-step.x,y:p.y-step.y),livePosition:{p})!
            let values=route.position.split(separator:",")
            precondition(abs(Double(values[side.horizontal ? 2:1])!/65535-0.8)<0.002)
            precondition(route.move(CGPoint(x:-step.x,y:-step.y),dragging:false))
            precondition(abs(route.fraction-0.8)<0.002)
        }
        print("PASS fitted Mac edges map both ways at 80 percent across unequal displays")

        let nearby = [Candidate(Name:"Desktop",Address:"192.0.2.21"),Candidate(Name:"Desktop",Address:"192.0.2.22")]
        var drops = [String]()
        func drop(_ items:[String],_ candidates:[Candidate],_ side:ScreenEdge) -> Bool {
            DeviceLayout.drop(items,token:"local",nearby:candidates,side:side) { side,peer in
                drops.append(side.rawValue + (peer?.Address ?? ""))
            }
        }
        precondition(drop(["local1"],nearby,.right))
        precondition(!drop(["local"],nearby,.top) && !drop(["other0"],nearby,.left))
        precondition(!drop(["local0","local1"],nearby,.bottom) && !drop(["local0"],[],.left))
        precondition(drop(["local"],[],.bottom) && drops == ["right192.0.2.22","bottom"])
        print("PASS layout drop routing, same names, invalid tokens and repositioning")
        var hides = [Bool](), settings = [Bool]()
        var firstShow = true
        var associations = [Bool]()
        let cursor = LocalCursor(change:{ _, hide in
            hides.append(hide)
            if !hide && firstShow { firstShow = false; return .failure }
            return .success
        },configure:{ settings.append($0); return true },associate:{
            associations.append($0)
            return associations.count == 2 ? .failure : .success
        })
        precondition(cursor.hide() && cursor.hide())
        cursor.restore()
        cursor.restore()
        cursor.restore()
        precondition(hides == [true,false,false] && settings == [true,false])
        precondition(associations == [false,true,true])
        let fallback = LocalCursor(change:{ _,hide in hides.append(hide); return .failure },configure:{ _ in false })
        precondition(!fallback.hide())
        fallback.restore()
        precondition(hides == [true,false,false,true])
        var steps = [String]()
        let failedFreeze = LocalCursor(change:{ _, hide in
            steps.append(hide ? "hide":"show"); return .success
        },configure:{ _ in true },associate:{ linked in
            steps.append(linked ? "link":"freeze"); return linked ? .success : .failure
        })
        precondition(!failedFreeze.hide())
        precondition(steps == ["hide","freeze","show"])
        print("PASS failed cursor capture restores visibility before refusing entry")
        print("PASS background cursor visibility balance, retry and unavailable API fallback")
        let local = CGRect(x:-800,y:-100,width:800,height:600)
        let remote = CGSize(width:1080,height:1920)
        precondition(CursorRedraw.schedule(on:CGRect(origin:.zero,size:local.size)) == nil)
        let redraw = CursorRedraw.schedule(on:local)!
        redraw.cancel()
        let panel = CursorRedraw.panel
        precondition(panel.ignoresMouseEvents && panel.styleMask.contains(.nonactivatingPanel))
        precondition(!panel.canBecomeKey && !panel.canBecomeMain && !panel.isVisible)
        print("PASS secondary display redraw only, no focus or mouse capture")
        for edge in ScreenEdge.allCases {
            let horizontal = edge.horizontal
            let axis = edge.sign * edge.boundary(local)
            let p = horizontal ? CGPoint(x:axis,y:local.midY) : CGPoint(x:local.midX,y:axis)
            let outward = horizontal ? CGPoint(x:edge.sign,y:0) : CGPoint(x:0,y:edge.sign)
            let inward = CGPoint(x:-4*outward.x,y:-4*outward.y)
            precondition(edge.entrance(p,inward,displays:[local],remote:remote) == nil)
            var route = edge.entrance(p,outward,displays:[local],remote:remote)!
            precondition(route.fraction == 0.5 && route.position.contains("32768"))
            precondition(!route.move(inward,dragging:true))
            precondition(route.move(inward,dragging:false) && local.contains(route.landing))
            precondition(edge.entrance(route.landing,outward,displays:[local],remote:remote) == nil)
            precondition(route.move(CGPoint(x:inward.x*10,y:inward.y*10),dragging:false))
            precondition(route.inset == 12 && local.contains(route.landing))
        }
        precondition(ScreenEdge.right.entrance(CGPoint(x:0,y:200),CGPoint(x:1,y:0),
            displays:[local,local.offsetBy(dx:800,dy:0)],remote:remote) == nil)
        print("PASS four edges, negative origins, internal seam, drag guard and return inset")
        let touching = CGPoint(x:local.minX,y:200)
        for gap:CGFloat in [13,2,1,0.5,0] {
            let route = ScreenEdge.left.entrance(touching,CGPoint(x:-14,y:0),displays:[local],remote:remote,
                                                 livePosition:{ CGPoint(x:local.minX+gap,y:200) })
            precondition((route != nil) == (gap == 0))
        }
        precondition(ScreenEdge.right.entrance(CGPoint(x:-1,y:200),CGPoint(x:1,y:0),
            displays:[local],remote:remote,livePosition:{ fatalError("unexpected right edge lookup") }) != nil)
        precondition(ScreenEdge.left.entrance(CGPoint(x:-400,y:200),CGPoint(x:-1,y:0),
            displays:[local],remote:remote,livePosition:{ fatalError("unexpected interior lookup") }) == nil)
        print("PASS left contact before capture, unchanged right entry and no interior lookups")
        let hover = CGEvent(source:nil)!
        hover.type = .mouseMoved
        let insets = NSEdgeInsets(top:28,left:0,bottom:67,right:0)
        hover.location = CGPoint(x:-400,y:499)
        hover.setIntegerValueField(.mouseEventDeltaY,value:5)
        let bottom = ScreenEdge.bottom.entrance(hover.location,CGPoint(x:0,y:5),displays:[local],remote:remote)!
        precondition(bottom.finishSystemHover(hover,from:CGPoint(x:-400,y:495),reserved:insets))
        precondition(hover.location == CGPoint(x:-400,y:421) && hover.getIntegerValueField(.mouseEventDeltaY) == 0)
        precondition(bottom.landing.y == 488 && bottom.fraction == 0.5)
        hover.location = CGPoint(x:-800,y:200)
        let left = ScreenEdge.left.entrance(hover.location,CGPoint(x:-1,y:0),displays:[local],remote:remote)!
        hover.setIntegerValueField(.mouseEventDeltaX,value:-3)
        precondition(!left.finishSystemHover(hover,from:CGPoint(x:-797,y:200),reserved:insets))
        precondition(hover.getIntegerValueField(.mouseEventDeltaX) == -3)
        precondition(left.finishSystemHover(hover,from:CGPoint(x:-400,y:490),reserved:insets))
        precondition(hover.getIntegerValueField(.mouseEventDeltaX) == 0)
        print("PASS ordinary edge consumed, Dock departure delivered once")
        precondition(hover.location == CGPoint(x:-800,y:200))
        let rightEdge = ScreenEdge.right.entrance(CGPoint(x:local.maxX,y:200),CGPoint(x:9,y:0),displays:[local],remote:remote)!
        hover.location = CGPoint(x:local.maxX,y:200)
        precondition(!rightEdge.finishSystemHover(hover,from:CGPoint(x:local.maxX-9,y:200),reserved:insets))
        precondition(hover.location.x == local.maxX)
        hover.location = touching
        print("PASS exclusive display boundary cannot pull the pointer back into the work area")
        precondition(left.finishSystemHover(hover,from:CGPoint(x:-770,y:200),reserved:NSEdgeInsets(top:0,left:60,bottom:0,right:0)))
        precondition(hover.location == CGPoint(x:-728,y:200) && left.landing.x == -788)
        for x:CGFloat in [-800,-799,-1] {
            hover.location = CGPoint(x:x,y:-90)
            precondition(left.finishSystemHover(hover,from:touching,reserved:insets))
            precondition(hover.location == CGPoint(x:x,y:-60))
            hover.location = CGPoint(x:x,y:495)
            precondition(left.finishSystemHover(hover,from:touching,reserved:insets))
            precondition(hover.location == CGPoint(x:x,y:421))
        }
        print("PASS menu bar and Dock retirement preserve horizontal contact")
        print("PASS final local hover avoids Dock without shifting entry or return")
        let origin = ReturnOrigin(point:CGPoint(x:2036,y:500),time:10_000_000)
        let sample = CGEvent(source:nil)!
        sample.type = .mouseMoved
        for (i, x) in [1279,1277].enumerated() {
            sample.location = CGPoint(x:x,y:331-i)
            sample.timestamp = 9_000_000 + UInt64(i)*1_000_000
            precondition(!origin.accept(sample))
        }
        sample.location = CGPoint(x:2030,y:497)
        sample.timestamp = 11_000_000
        sample.setIntegerValueField(.mouseEventDeltaX,value:752)
        sample.setIntegerValueField(.mouseEventDeltaY,value:166)
        precondition(origin.accept(sample))
        precondition(sample.getIntegerValueField(.mouseEventDeltaX) == -6)
        precondition(sample.getIntegerValueField(.mouseEventDeltaY) == -3)
        sample.timestamp = 100_000_000
        sample.setIntegerValueField(.mouseEventDeltaX,value:-45)
        precondition(origin.accept(sample) && sample.getIntegerValueField(.mouseEventDeltaX) == -45)
        print("PASS stale pre-warp moves, first fresh delta and delayed motion")
        let edgeControl = EdgeControl()
        var transcript: [String] = []
        edgeControl.send = { action,value,_ in transcript.append(action == "input" ? value : action) }
        let event = CGEvent(source:nil)!
        event.flags = []
        event.location = CGPoint(x:-1,y:200)
        func replay(_ type:CGEventType, _ dx:Int64 = 0) -> Bool {
            event.type = type
            event.setIntegerValueField(.mouseEventDeltaX,value:dx)
            event.setIntegerValueField(.mouseEventDeltaY,value:0)
            return edgeControl.replay(type,event,display:local,remote:remote)
        }
        event.flags = .maskCommand
        precondition(!replay(.flagsChanged) && !replay(.mouseMoved,1) && !replay(.keyDown))
        event.flags = []
        precondition(!replay(.flagsChanged) && !replay(.keyDown) && transcript.isEmpty)
        // Quartz can retain user data when the same event is reused with a zero marker.
        let incomingMove=CGEvent(mouseEventSource:nil,mouseType:.mouseMoved,mouseCursorPosition:event.location,mouseButton:.left)!
        incomingMove.flags=[]
        incomingMove.setIntegerValueField(.mouseEventDeltaX,value:1)
        incomingMove.setIntegerValueField(.eventSourceUserData,value:ReturnedCursor.marker)
        precondition(incomingMove.getIntegerValueField(.eventSourceUserData)==ReturnedCursor.marker)
        precondition(!edgeControl.replay(.mouseMoved,incomingMove,display:local,remote:remote) && transcript.isEmpty)
        print("PASS remote cursor motion cannot start a second crossing")
        precondition(replay(.mouseMoved,1) && transcript.first == "enter,0,0")
        event.type = .keyDown
        event.setIntegerValueField(.keyboardEventKeycode,value:0)
        precondition(replay(.keyDown) && transcript.last == "key,65,1")
        precondition(replay(.keyUp) && transcript.last == "key,65,0")
        precondition(ControlSurface.key(122,extended:false) == nil)
        for (code,vk) in [(49,32),(24,187),(30,221),(115,36),(116,33),(119,35),(121,34),(122,112),(111,123),(82,96),(76,13)] {
            event.setIntegerValueField(.keyboardEventKeycode,value:Int64(code))
            precondition(replay(.keyDown) && transcript.last == "key,\(vk),1")
            precondition(replay(.keyUp) && transcript.last == "key,\(vk),0")
        }
        for flag in [CGEventFlags.maskCommand,.maskControl] {
            event.flags = flag
            precondition(replay(.flagsChanged))
            event.setIntegerValueField(.keyboardEventKeycode,value:8)
            precondition(replay(.keyDown) && replay(.keyUp))
            event.flags = []
            precondition(replay(.flagsChanged))
            let vk = flag == .maskCommand ? 91 : 17
            precondition(transcript.suffix(4) == ["key,\(vk),1","key,67,1","key,67,0","key,\(vk),0"])
        }
        // Original 32 presses from the Windows window trial plus Win+V.
        let start = transcript.count
        func tapKey(_ code:Int64) {
            event.setIntegerValueField(.keyboardEventKeycode,value:code)
            precondition(replay(.keyDown) && replay(.keyUp))
        }
        for code:Int64 in [0,49,24,27,33,30,42,41,39,43,47,44,50,123,124,126,125,115,119,116,121,117,120,53] {
            tapKey(code)
        }
        let shortcuts:[(CGEventFlags,Int64)] = [(.maskShift,18),(.maskAlternate,0),(.maskControl,9),
                                                (.maskControl,8),(.maskCommand,9)]
        for (flag,code) in shortcuts {
            event.flags = flag
            precondition(replay(.flagsChanged))
            tapKey(code)
            event.flags = []
            precondition(replay(.flagsChanged))
        }
        var expected = [String]()
        for key in [65,32,187,189,219,221,220,186,222,188,190,191,192,37,39,38,40,36,35,33,34,46,113,27] {
            expected += ["key,\(key),1","key,\(key),0"]
        }
        for (modifier,key) in [(16,49),(18,65),(17,86),(17,67),(91,86)] {
            expected += ["key,\(modifier),1","key,\(key),1","key,\(key),0","key,\(modifier),0"]
        }
        precondition(transcript.dropFirst(start).elementsEqual(expected))
        print("PASS edge replay including Win+V, 34 downs and 34 ups in exact order")
        func pressed(_ mode:ShortcutMapping,_ flags:CGEventFlags) -> [Int] {
            mode.states(flags).filter { $0.1 }.map { $0.0 }
        }
        precondition(pressed(ShortcutMapping(),.maskCommand).isEmpty)
        precondition(pressed(ShortcutMapping(windowsKey:true),[.maskControl,.maskCommand]) == [17,91])
        event.type = .scrollWheel
        event.setIntegerValueField(.scrollWheelEventDeltaAxis1,value:-1)
        event.setIntegerValueField(.scrollWheelEventDeltaAxis2,value:-1)
        precondition(edgeControl.replay(.scrollWheel,event,display:local,remote:remote))
        precondition(transcript.suffix(2) == ["wheel,-120,0","horizontal,120,0"])
        print("PASS extended keys, legacy gating, Command/Ctrl+C and two-axis wheel")
        event.flags = .maskCommand
        precondition(replay(.flagsChanged) && transcript.last == "key,91,1")
        event.setIntegerValueField(.keyboardEventKeycode,value:9)
        precondition(replay(.keyDown) && replay(.mouseMoved,-10))
        event.flags = []
        precondition(replay(.flagsChanged) && replay(.mouseMoved,-10))
        precondition(replay(.keyUp) && transcript.last == "key,86,0")
        precondition(!transcript.contains("leave,0,0"))
        print("PASS native Mac shortcut untouched and held Windows shortcut cannot cross back")
        precondition(replay(.leftMouseDown) && replay(.leftMouseDragged,-10) && transcript.last!.hasPrefix("move,"))
        precondition(replay(.leftMouseUp) && !replay(.mouseMoved,-1) && transcript.last == "leave,0,0")
        precondition(event.location == CGPoint(x:-12,y:200))
        precondition(event.getIntegerValueField(.mouseEventDeltaX) == 0)
        print("PASS original return event delivered at fixed inset without remote delta")
        event.location = CGPoint(x:-1,y:200)
        precondition(!replay(.keyDown) && replay(.mouseMoved,1) && transcript.suffix(2).first == "enter,0,0")
        event.type = .keyDown
        event.setIntegerValueField(.keyboardEventKeycode,value:53)
        precondition(replay(.keyDown) && transcript.last == "key,27,1")
        precondition(replay(.keyUp) && transcript.last == "key,27,0")
        event.flags = [.maskControl,.maskAlternate]
        precondition(replay(.keyDown) && transcript.last == "endInput")
        event.flags = []
        for reason in [CGEventType.tapDisabledByTimeout,.tapDisabledByUserInput] {
            precondition(replay(.mouseMoved,1) && transcript.suffix(2).first == "enter,0,0")
            let oldCount = transcript.count
            precondition(!edgeControl.replay(reason,event,display:local,remote:remote))
            precondition(transcript.count == oldCount + 1 && transcript.last == "endInput")
        }
        print("PASS active tap interruption releases control")
        func sharedReplay(_ type:CGEventType) -> Bool {
            event.type=type
            event.setIntegerValueField(.mouseEventDeltaX,value:1)
            return edgeControl.replay(type,event,display:local,remote:remote,shared:true)
        }
        let count=transcript.count
        precondition(edgeControl.checkSecureInput(true) && transcript.count==count)
        precondition(sharedReplay(.mouseMoved) && transcript.count==count+1 && transcript.last!.hasPrefix("enterAt,"))
        print("PASS shared Mac edge sends one local command with the landing position")
        precondition(!edgeControl.checkSecureInput(true) && transcript.last=="captureLost")
        precondition(sharedReplay(.mouseMoved) && !sharedReplay(.tapDisabledByTimeout) && transcript.last=="captureLost")
        precondition(sharedReplay(.mouseMoved))
        event.flags=[.maskControl,.maskAlternate]
        precondition(sharedReplay(.keyDown) && transcript.last=="endInput")
        event.flags=[]
        print("PASS shared secure input idle vs active, tap loss and explicit emergency stop")
        print("PASS isolated Quartz replay, key gating, drag, leave, re-entry and Escape")
        let rect = NSRect(x: 80, y: 100, width: 880, height: 630)
        let window = NSWindow(contentRect: rect, styleMask: [.titled, .resizable], backing: .buffered, defer: false)
        window.isReleasedWhenClosed = false
        let editor = NSTextView(frame: rect)
        window.contentView = editor
        editor.string = "未保存 · Synthetic"
        window.orderFrontRegardless()
        let original = window.frame
        var held = Set<String>()
        var releases = 0
        func release() { releases += held.count; held.removeAll() }
        for ready in [false, true] {
            held = ["mouse1","shift"]
            if ready { window.orderOut(nil) }
            precondition(window.isVisible != ready)
            release()
            release()
            window.setFrame(original, display: true)
            window.orderFrontRegardless()
            precondition(window.isVisible && window.frame == original && editor.string == "未保存 · Synthetic")
        }
        precondition(releases == 4 && held.isEmpty)
        print("PASS synthetic AppKit cancel / hide / restore, simulated release once")
        try ApplicationPasteTrial.exercise()
        if CommandLine.arguments.count==3{try ApplicationPasteTrial.integration(CommandLine.arguments[2])}
        let board = NSPasteboard.withUniqueName()
        defer { board.releaseGlobally() }
        func place(_ value:String) {
            board.clearContents()
            board.setString(value,forType:.string)
        }
        let bridge = PasteboardBridge(board)
        var outgoing: [Data] = []
        var skipped = 0
        bridge.publish = { _,_,data in
            if let data { outgoing.append(data) } else { skipped += 1 }
        }
        place("before")
        bridge.update(["发送文本":"one","接收文本":"two","发送图片":"three","接收图片":"four"])
        bridge.poll()
        precondition(outgoing.isEmpty)
        for _ in 1...2 { place("合成 🐈"); bridge.poll() }
        precondition(outgoing == Array(repeating:Data("合成 🐈".utf8),count:2))
        bridge.receive(Incoming(Direction:"接收文本",Session:"two",Data:Data()))
        bridge.receive(Incoming(Direction:"接收文本",Session:"two",Data:Data("remote".utf8)))
        bridge.poll()
        precondition(board.string(forType:.string) == "remote" && outgoing.count == 2)
        place("newer")
        bridge.receive(Incoming(Direction:"接收文本",Session:"two",Data:Data()))
        bridge.receive(Incoming(Direction:"接收文本",Session:"two",Data:Data("late".utf8)))
        precondition(board.string(forType:.string) == "newer" && outgoing.count == 3)
        let secret = NSPasteboardItem()
        secret.setString("synthetic",forType:.string)
        secret.setString("",forType:.init("org.nspasteboard.ConcealedType"))
        board.clearContents()
        board.writeObjects([secret])
        bridge.poll()
        precondition(skipped == 1 && outgoing.count == 3)
        let pixel = NSBitmapImageRep(bitmapDataPlanes:nil,pixelsWide:3,pixelsHigh:2,bitsPerSample:8,
            samplesPerPixel:4,hasAlpha:true,isPlanar:false,colorSpaceName:.deviceRGB,bytesPerRow:0,bitsPerPixel:0)!
        for x in 0..<3 { for y in 0..<2 { pixel.setColor(NSColor(deviceRed:0,green:0,blue:1,alpha:1),atX:x,y:y) } }
        let testImage = pixel.representation(using:.png,properties:[:])!
        board.clearContents()
        board.setData(testImage,forType:.png)
        bridge.poll()
        precondition(outgoing.count == 4)
        bridge.receive(Incoming(Direction:"接收图片",Session:"four",Data:Data()))
        bridge.receive(Incoming(Direction:"接收图片",Session:"four",Data:outgoing.last!))
        bridge.poll()
        precondition(outgoing.count == 4 && NSBitmapImageRep(data:board.data(forType:.png)!)?.pixelsWide == 3)
        bridge.update(["接收图片":"four"])
        bridge.receive(Incoming(Direction:"接收图片",Session:"four",Data:Data()))
        place("local-during-receive")
        bridge.receive(Incoming(Direction:"接收图片",Session:"four",Data:testImage))
        precondition(board.string(forType:.string) == "local-during-receive")
        bridge.update(["发送文本":"test"])
        let browser = NSPasteboardItem()
        browser.setString("browser",forType:.string)
        for name in ["dev.example.unknown-editor-data","public.html","org.chromium.internal.source-rfh-token","org.chromium.source-url"] {
            browser.setString("ignored",forType:.init(name))
        }
        board.clearContents()
        board.writeObjects([browser])
        bridge.poll()
        precondition(outgoing.removeLast() == Data("browser".utf8))
        let mixed = NSPasteboardItem()
        mixed.setData(testImage,forType:.png)
        mixed.setString("portable",forType:.string)
        mixed.setString("private",forType:.init("com.example.editor"))
        board.clearContents()
        board.writeObjects([mixed])
        bridge.poll()
        precondition(outgoing.removeLast() == Data("portable".utf8))
        bridge.update(["发送图片":"image"])
        let dual = NSPasteboardItem()
        dual.setData(Data([0]),forType:.png)
        dual.setData(pixel.tiffRepresentation!,forType:.tiff)
        dual.setString("private",forType:.init("dev.app.extension"))
        board.clearContents()
        board.writeObjects([dual])
        bridge.poll()
        precondition(NSBitmapImageRep(data:outgoing.removeLast())?.pixelsWide == 3)
        bridge.update(["发送文本":"text"])
        for type in ["public.file-url","org.nspasteboard.TransientType","com.example.password"] {
            let entry = NSPasteboardItem()
            entry.setString("never send",forType:.string)
            entry.setString("file:///synthetic",forType:.init(type))
            board.clearContents()
            board.writeObjects([entry])
            bridge.poll()
        }
        precondition(skipped == 4 && outgoing.count == 4)
        print("PASS editor metadata, mixed text, invalid PNG to TIFF fallback, file and private markers")
        bridge.update([:])
        place("after")
        bridge.poll()
        precondition(outgoing.count == 4)
        print("PASS isolated pasteboard text, PNG, repeat, concealment, late arrival, echo and stop")
        do {
            let source=FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString+" 合成.txt")
            try Data("文件".utf8).write(to:source,options:.withoutOverwriting)
            defer { try? FileManager.default.removeItem(at:source) }
            board.clearContents()
            precondition(board.writeObjects([source as NSURL]))
            var references=[String](), discarded=0
            bridge.publish = { kind,key,bytes in
                if let bytes {
                    precondition(kind=="发送文件" && key=="file")
                    references.append(String(decoding:bytes,as:UTF8.self))
                }
            }
            bridge.discard = { key in precondition(key=="download");discarded+=1 }
            bridge.update(["发送文件":"file","接收文件":"download","发送文本":"text"])
            bridge.poll()
            precondition(references.isEmpty)
            board.clearContents()
            precondition(board.writeObjects([source as NSURL]))
            bridge.poll()
            precondition(references==[source.path])
            for marker in ["com.example.password","org.nspasteboard.ConcealedType","com.apple.pasteboard.promised-file-url"] {
                let privateFile=NSPasteboardItem()
                privateFile.setString(source.absoluteString,forType:.fileURL)
                privateFile.setString("skip",forType:.string)
                privateFile.setString("",forType:.init(marker))
                board.clearContents()
                board.writeObjects([privateFile])
                bridge.poll()
            }
            precondition(references.count==1)
            let folder=FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString,isDirectory:true)
            try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:false)
            defer { try? FileManager.default.removeItem(at:folder) }
            board.clearContents()
            precondition(board.writeObjects([source as NSURL,folder as NSURL]))
            bridge.poll()
            precondition(references.count==1)
            var batches=[[String]]()
            bridge.publish={kind,key,bytes in
                if let bytes {
                    precondition(kind=="发送多项" && key=="group")
                    batches.append(try! JSONDecoder().decode([String].self,from:bytes))
                }
            }
            bridge.update(["发送文件":"file","接收文件":"download","发送多项":"group"])
            bridge.poll()
            precondition(batches.isEmpty)
            board.clearContents()
            precondition(board.writeObjects([source as NSURL,folder as NSURL]))
            bridge.poll()
            board.clearContents()
            precondition(board.writeObjects([folder as NSURL]))
            bridge.poll()
            let normal=NSPasteboardItem(), hidden=NSPasteboardItem()
            normal.setString(source.absoluteString,forType:.fileURL)
            hidden.setString(folder.absoluteString,forType:.fileURL)
            hidden.setString("",forType:.init("org.nspasteboard.ConcealedType"))
            board.clearContents()
            precondition(board.writeObjects([normal,hidden]))
            bridge.poll()
            precondition(batches==[[source.path,folder.path],[folder.path]])
            print("PASS Mac named pasteboard groups require fresh copies and reject a concealed second item")
            bridge.update(["接收文件":"download"])
            place("local")
            bridge.poll()
            precondition(discarded==1 && references.count==1)
            bridge.update([:])
            print("PASS Mac file copy after opt-in, URL, concealed, promise and receive-only invalidation")
        }
        let store = Store(trial: URL(fileURLWithPath: CommandLine.arguments[1]))
        func waitFor(line: Int = #line, _ check: () -> Bool) {
            let deadline = Date().addingTimeInterval(15)
            while !check() && !store.error && Date() < deadline {
                RunLoop.current.run(until: Date().addingTimeInterval(0.05))
            }
            precondition(check(), "Missing helper response at line \(line)")
        }
        waitFor { store.data?.Name == "Trial" }
        store.send("viewOnly","on")
        waitFor { store.data?.ViewOnly == true && store.data?.PictureWarning == "" }
        store.send("viewOnly","off")
        waitFor { store.data?.ViewOnly == false }
        print("PASS Swift view-only on/off via isolated helper")
        store.send("add")
        waitFor { (store.data?.Remaining ?? 0) > 0 }
        store.send("cancel")
        waitFor { store.data?.Remaining == 0 }
        try store.input.fileHandleForWriting.close()
        store.helper.waitUntilExit()
        precondition(store.helper.terminationStatus == 0)
        print("PASS Swift UI to .NET helper startup, add, cancel and clean exit")
        for page in 0...16 {
            let dark = page == 1 || page == 5 || page == 8 || page == 14
            let connected = (2...4).contains(page) || page >= 6
            var peer = Peer(Id:"FEDCBA987654",Name:"Desktop",Address:"192.0.2.22",Alias:"",Grants:["接收文本","发送文本","发送键鼠输入"])
            if page == 6 { peer.Placement = "left" }
            var data = StateData(Name:"Notebook", Id:"0123456789ABCDEF", Addresses:["192.0.2.15"],
                Status: connected ? "剪贴板已启用，仅同步新复制的内容" : page == 5 ? "正在寻找附近设备，也可手动输入 IPv4 地址" : dark ? "请在两端核对全部字符，一致后分别确认" : "选择添加设备，在两台电脑上打开添加页",
                Online:connected ? peer.Id : "", Remaining:dark && page<7 ? 75 : 0, Candidates:page == 5 ? [Candidate(Name:"Desktop",Address:"192.0.2.22")] : [], Code: page == 1 ? "A0BCDE1234" : "",
                Pending:"Desktop · 1234567890", Ticket:"", Selected:"", Peers:connected ? [peer] : [], Features:["文本","图片","文件","音频","窗口画面","屏幕画面","键鼠输入","显示交接"],
                Clipboard:connected,Wanted:connected ? ["接收文本"] : [],Sharing:connected ? ["接收文本":"test"] : [:], PairPlacement:page == 1 ? "left" : "", InputRequests:true, InputAvailable:connected, ExtendedInput:connected, WindowsKey:connected, InputWanted:connected && page < 4, InputSession:connected && page < 4 ? "sample" : "",Edge:page == 3 ? "right" : "")
            data.Monitors=desk.Source
            if page>=7 {
                data.Modern=true
                data.CanCrossMac=true
                data.Board=desk
                data.InputWanted=true
                data.Edge="right"
                data.InputSession="sample"
            }
            if page>=9 && page<=12 {
                data.ReverseRequest="trial"
                data.ReverseToken=page.isMultiple(of:2) ? "session":""
                data.MacEdge=page>=11
                data.OnMac=false
                data.InputWanted=false
                data.InputSession=""
                data.Edge=""
            }
            if page==7 || page==8 || page>=13 {
                data.CanShare=true
                data.Shared=true
                data.Peers[0].AutoReverse=true
                data.Peers[0].AutoInput=true
                data.Across=page==8
            }
            if page>=13 {
                data.Handoff=HandoffData(Local:"HDMI 1",Remote:"DP 2",Phase:"switch",Token:"demo",Note:"请使用显示器按键切换输入。",RemoteId:"remote")
                data.CanPicture=true
                data.CanFit=true
                data.LastStop="12-20 00:59:11  本机停止了键鼠共享"
                if page != 13 {
                    data.Board?.FitSide="right"
                    data.Board?.Projected=[MonitorRect(Key:"c",X:1280,Y:-800,W:1080,H:1600),
                        MonitorRect(Key:"d",X:2360,Y:-800,W:1800,H:1029)]
                }
            }
            precondition(data.receiverFailure == (data.Shared==true ? "captureLost":"stopMac"))
            if page==16 {
                data.FileClipboard=FileClipboardState(Copy:false,Paste:false,Send:"",Receive:"",Outgoing:nil,Incoming:nil,Groups:true)
                data.SamePlatform=true
                data.CanPicture=true
                data.CanFiles=true
                data.OnMac=true
                data.Handoff=nil
                data.Edge="shared"
                data.InputAvailable=false
                precondition(data.summary.contains(data.deviceTitle+" 的键鼠"))
            }
            if page==15 { store.data=data }
            let view = NSHostingView(rootView: Home(store:store, d:data, showPreferencesInitially:page==13 || page==14).background(Color(nsColor:.windowBackgroundColor)).environment(\.colorScheme,dark ? .dark : .light))
            window.appearance = NSAppearance(named: dark ? .darkAqua : .aqua)
            window.contentView = view
            window.setContentSize(rect.size)
            RunLoop.current.run(until: Date().addingTimeInterval(0.6))
            let bitmap = view.bitmapImageRepForCachingDisplay(in:view.bounds)!
            view.cacheDisplay(in:view.bounds, to:bitmap)
            try bitmap.representation(using:.png, properties:[:])!.write(to:URL(fileURLWithPath:page >= 4 ? "build/layout-\(page).png" : page == 3 ? "build/devices-edge.png" : connected ? "build/devices-clipboard.png" : "build/devices-\(dark).png"))
        }
        let mock=store.data!
        do {
            let h=DisplaySession(Token:"trial",Mode:"dual",Phase:"returning",Note:"")
            let pending=ImageRenderer(content:HardwarePanel(store:store,d:mock,h:h)
                .padding(10).background(Color(nsColor:.windowBackgroundColor)))
            pending.scale=2
            let image=NSBitmapImageRep(cgImage:pending.cgImage!)
            try image.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/return-progress.png"))
        }
        do {
            func panel(_ d:StateData)->FilePanel { FilePanel(store:store,d:d,peer:d.Peers[0]) }
            var state=mock
            state.Across = mock.Across != true
            state.OnMac = mock.OnMac != true
            precondition(panel(state)==panel(mock))
            state.FileClipboard=FileClipboardState(Copy:false,Paste:true,Send:"",Receive:"r",Outgoing:nil,Incoming:nil)
            precondition(panel(state) != panel(mock))
            let base=panel(state)
            precondition(base != FilePanel(store:store,d:state,peer:state.Peers[0],settings:true))
            state.FileClipboard?.Native=true
            precondition(panel(state) != base)
            state=mock
            state.Peers[0].SendFilesTrusted = mock.Peers[0].SendFilesTrusted != true
            precondition(panel(state) != panel(mock))
            state=mock
            state.AutoReceive=ReceiveFolders(Token:"scope",Single:nil,Group:nil,Notice:"")
            let ask=panel(state)
            state.AutoReceive=ReceiveFolders(Token:"scope2",Single:"/example",Group:nil,Notice:"")
            precondition(panel(state) != ask)
            state=mock
            state.TransferFile=FileStatus(Token:"file",Name:"Test",Phase:"wait",Offset:0,Length:0)
            precondition(panel(state) != panel(mock))
            print("PASS file panel skips pointer updates, refreshes approval, native paste and transfer controls")
        }
        let transfer=NSHostingView(rootView:VStack {
            PicturePicker(store:store,d:mock)
            FilePanel(store:store,d:mock,peer:mock.Peers[0])
            HandoffPanel(store:store,d:mock,h:mock.Handoff!)
            ScenePanel(store:store,d:mock)
        }.padding(16).background(Color(nsColor:.windowBackgroundColor)))
        window.contentView=transfer
        window.setContentSize(.init(width:620,height:480))
        RunLoop.current.run(until:Date().addingTimeInterval(0.3))
        let snapshot=transfer.bitmapImageRepForCachingDisplay(in:transfer.bounds)!
        transfer.cacheDisplay(in:transfer.bounds,to:snapshot)
        try snapshot.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/collaboration.png"))
        var bandPacket=Data("DDH1".utf8)+Data([0,128,0,80])
        for color in [NSColor.systemBlue,.systemTeal,.systemOrange,.systemPurple] {
            let image=NSImage(size:.init(width:128,height:20),flipped:false) { r in color.setFill(); r.fill(); return true }
            let band=NSBitmapImageRep(data:image.tiffRepresentation!)!
            let jpg=band.representation(using:.jpeg,properties:[:])!
            if band.pixelsWide != 128 {
                bandPacket[4]=UInt8(band.pixelsWide/256)
                bandPacket[5]=UInt8(band.pixelsWide%256)
                bandPacket[7]=UInt8(band.pixelsHigh*4)
            }
            bandPacket.append(contentsOf:withUnsafeBytes(of:UInt32(jpg.count).bigEndian,Array.init))
            bandPacket.append(jpg)
        }
        var video=PictureDecoder()
        let decoded=video.decode(.init(PictureToken:"one",Bytes:bandPacket))!
        let delta=bandPacket.prefix(8)+Data(repeating:0,count:16)
        precondition(video.decode(.init(PictureToken:"one",Bytes:delta)) != nil)
        precondition(video.decode(.init(PictureToken:"two",Bytes:delta)) == nil)
        store.data?.InputWanted=false; store.data?.PadBlocked=false; store.data?.Board=desk
        store.data?.Picture=PictureState(Token:"one",Screen:desk.Target[0],Live:true)
        store.viewer.image=decoded
        let canvas=NSHostingView(rootView:PictureCanvas(store:store,viewer:store.viewer))
        window.contentView=canvas
        window.setContentSize(.init(width:560,height:320))
        RunLoop.current.run(until:Date().addingTimeInterval(0.3))
        let preview=canvas.bitmapImageRepForCachingDisplay(in:canvas.bounds)!
        canvas.cacheDisplay(in:canvas.bounds,to:preview)
        try preview.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/picture-test.png"))
        print("PASS synthetic picture canvas and per-session decoder isolation")
        store.data?.Picture=nil
        store.data?.ScreenMenu=[ScreenItem(Title:"使用 Windows 双屏",Key:"1",Kind:"dual"),ScreenItem(Title:"横屏画中画",Key:"2",Kind:"wide"),ScreenItem(Title:"查看屏幕 1",Key:"3",Kind:"watch")]
        store.data?.Hardware=DisplaySession(Token:"",Mode:"",Phase:"idle",Note:"")
        let render=ImageRenderer(content:QuickPanel(store:store).background(Color(nsColor:.windowBackgroundColor)))
        render.scale=2
        let png=NSBitmapImageRep(cgImage:render.cgImage!)
        try png.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/quick-panel.png"))
        print("PASS synthetic Mac quick panel")
        if var state=store.data,let peer=state.Peers.first {
            state.CanFiles=true
            state.FileClipboard=FileClipboardState(Copy:true,Paste:true,Send:"a",Receive:"b",Outgoing:nil,
                Incoming:FileReference(Token:"sample",Name:"资料与图片",Length:1048589,Entries:8),Native:true,Groups:true,
                GroupClipboard:true,CopyGroups:true,PasteGroups:true,SendGroup:"c",ReceiveGroup:"d")
            try DragTrial.render(window,store,state,peer)
            state.AutoReceive=ReceiveFolders(Token:"folders",Single:"/Users/Example/Downloads/项目交付与归档/收到的资料",Group:nil,Notice:"")
            let view=FilePanel(store:store,d:state,peer:peer,settings:true).frame(width:520).padding().background(Color(nsColor:.windowBackgroundColor))
            // ImageRenderer cannot draw the AppKit drop target. Use the synthetic window.
            let panel=NSHostingView(rootView:view)
            window.contentView=panel
            window.setContentSize(panel.fittingSize)
            RunLoop.current.run(until:Date().addingTimeInterval(0.2))
            let result=panel.bitmapImageRepForCachingDisplay(in:panel.bounds)!
            panel.cacheDisplay(in:panel.bounds,to:result)
            try result.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/file-clipboard.png"))
            print("PASS synthetic Mac file clipboard controls")
            state.TransferFile=FileStatus(Token:"trial",Name:"演示项目 #2",Phase:"receive",Offset:1048576,
                Length:4194304,Entries:8,ProgressText:"25% · 1 MiB / 4 MiB · 256 KiB/s · 约 12 秒")
            let transfer=NSHostingView(rootView:FilePanel(store:store,d:state,peer:peer)
                .frame(width:480).padding().background(Color(nsColor:.windowBackgroundColor)))
            window.contentView=transfer
            window.setContentSize(transfer.fittingSize)
            RunLoop.current.run(until:Date().addingTimeInterval(0.2))
            let active=transfer.bitmapImageRepForCachingDisplay(in:transfer.bounds)!
            transfer.cacheDisplay(in:transfer.bounds,to:active)
            try active.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/file-progress.png"))
            print("PASS synthetic Mac file progress and remaining time")
            state.TransferFile=nil
            state.RetryFile=RetryView(Token:"manual",Detail:"演示项目 #2 · 8 项 · 4 MiB")
            let retry=NSHostingView(rootView:FilePanel(store:store,d:state,peer:peer)
                .frame(width:440).padding().background(Color(nsColor:.windowBackgroundColor)))
            window.contentView=retry
            window.setContentSize(retry.fittingSize)
            RunLoop.current.run(until:Date().addingTimeInterval(0.2))
            let again=retry.bitmapImageRepForCachingDisplay(in:retry.bounds)!
            retry.cacheDisplay(in:retry.bounds,to:again)
            try again.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/file-retry.png"))
            print("PASS synthetic Mac interrupted file reminder and manual retry controls")
        }
        store.data?.SamePlatform=true
        store.data?.Hardware=nil
        store.data?.Picture=PictureState(Token:"twin",Screen:desk.Source[0],Live:false,FromMac:true,Sending:true)
        store.data?.ScreenMenu=[ScreenItem(Title:"允许共享并记住 · 屏幕 1",Key:"4",Kind:"showScreen"),
                                 ScreenItem(Title:"拒绝共享",Key:"5",Kind:"stop")]
        let twinPanel=ImageRenderer(content:VStack {
            QuickPanel(store:store)
            PicturePicker(store:store,d:store.data!)
        }.padding(16).background(Color(nsColor:.windowBackgroundColor)))
        twinPanel.scale=2
        let approval=NSBitmapImageRep(cgImage:twinPanel.cgImage!)
        try approval.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/twin-panel.png"))
        print("PASS synthetic Mac twin screen approval and view-only controls")
        window.close()
    }
}
