import AppKit
import Carbon

@MainActor
final class DesktopFileDrag {
    let edge:EdgeControl
    let send:DragCommand
    private var state:FileDragState?
    private var session="",peer=""
    private var timer:Timer?
    private var gates=[FileDragPanel]()
    private var hint:FileDragPanel?
    private var guide:FileDragPanel?
    private var marker:FileDragPanel?
    private let window=FinderDrop.Probe()
    private var busy=false
    private var active:FileDragGate?
    private var capture:DragCapture?
    private let localCursor=LocalCursor()
    private var sourcePoint:CGPoint? {
        guard let capture else {return nil}
        return edge.filePosition(capture.gesture.token)
    }
    private var sequence=0
    private var owner:pid_t?
    private var blocked=false
    private var wasDown=false
    private var approval:DragTarget?
    private var incoming=""
    private var now:Double { ProcessInfo.processInfo.systemUptime }
    private var location:CGPoint? { CGEvent(source:nil)?.location }
    private var leftOnly:Bool { NSEvent.pressedMouseButtons==1 }
    private var escape:Bool { CGEventSource.keyState(.combinedSessionState,key:53) }
    private var modifiers:Bool {
        !NSEvent.modifierFlags.intersection([.shift,.control,.option,.command]).isEmpty
    }
    private var validOwner:Bool { owner != nil && owner==NSWorkspace.shared.frontmostApplication?.processIdentifier }
    private func contact()->DragContact {
        let desktop = !IsSecureEventInputEnabled()
        let buttons=NSEvent.pressedMouseButtons
        let safe=desktop && (buttons & ~1)==0 && !modifiers && !escape && validOwner
        return DragContact(now,(buttons & 1) != 0,safe,desktop:desktop)
    }
    init(edge:EdgeControl,send:@escaping DragCommand) {
        self.edge=edge
        self.send=send
        edge.onFileDrag={ [weak self] in
            DispatchQueue.main.async {
                guard let self,self.leftOnly,self.state?.CanStart==true else {return}
                self.startPolling()
                self.tick() // Do not lose the first frame of a fast crossing.
            }
        }
    }
    private func startPolling() {
        guard timer==nil,state != nil else {return}
        let t=Timer(timeInterval:1.0/80,repeats:true){ [weak self] _ in
            MainActor.assumeIsolated { self?.tick() }
        }
        RunLoop.main.add(t,forMode:.common)
        timer=t
    }
    private func stopPolling() {
        timer?.invalidate()
        timer=nil
    }
    #if TRIAL
    var polling:Bool {timer != nil}
    #endif
    func stop(protect:Bool=false) {
        // Never expose an unrelated local application underneath a held
        // native drag just because the network session ended.
        abort()
        if !protect || capture?.shielding != true || IsSecureEventInputEnabled() {
            stopPolling()
            clearGates()
        }
        clearGuide()
        state=nil
        session=""
        wasDown=false
        blocked=true
    }
    func update(_ data:StateData) {
        guard data.Shared==true,!data.InputSession.isEmpty,let next=data.FileDrag,next.Supported else {stop(protect:true);return}
        if session != data.InputSession {stop(protect:true);session=data.InputSession}
        peer=data.deviceTitle
        state=next
        if capture==nil && NSEvent.pressedMouseButtons==0 {blocked=false}
        if let capture,capture.tracking {
            capture.gesture.finishAtPointer=next.RemotePointer==true && next.Batch?.Scanning != true
            capture.observe(next.Outgoing,permitted:next.Send && next.RemoteReceive && data.TransferFile==nil,contact())
            reconcile()
        } else if !next.CanStart && capture==nil {clearGates()}
        receive(next,data.Monitors)
        if capture != nil || next.Incoming != nil || !gates.isEmpty || (timer != nil && leftOnly) {
            startPolling()
        } else {stopPolling()}
    }
    private func receive(_ next:FileDragState,_ monitors:[MonitorRect]) {
        guard let view=next.Incoming,next.AtPointer==true || !next.Folder.isEmpty else {clearGuide();return}
        guard let screen=monitors.first(where:{$0.Key==view.Point.Screen && $0.rect.contains(view.Point.point)}),
              screen.W>=260,screen.H>=160,!IsSecureEventInputEnabled() else {
            send("dragCancel",view.File.Token,session,nil)
            clearGuide()
            return
        }
        let direct=next.Direct==true
        let current=guide?.contentView as? FileDragGuide
        if incoming != view.File.Token || current?.screen != screen || current?.compact != direct {
            clearGuide()
            incoming=view.File.Token
            let content=FileDragGuide(screen,view,next.Folder,compact:direct)
            let area=next.AtPointer==true ? DragArea.follow(screen,view.Point) :
                direct ? DragArea.card(screen).rect:screen.rect
            guide=FileDragPanel(area,view:content,receiver:true)
            guide?.orderFrontRegardless()
        }
        guard let content=guide?.contentView as? FileDragGuide,guide?.isVisible==true else {
            send("dragCancel",view.File.Token,session,nil)
            clearGuide()
            return
        }
        content.view=view
        if next.AtPointer==true {
            let box=DragArea.follow(screen,view.Point)
            guide?.setFrame(FileDragPanel.frame(box),display:false)
        }
        let card=DragTarget.card(view,screen,next.Folder)
        let answer=window.update(session,view,next.Folder,direct,card,now)
        if window.hint != nil {
            // Leave the probed pixel clear of both overlay windows.
            let rect=FileDragArrow.area(screen,view.Point)
            if marker==nil {marker=FileDragPanel(rect,view:FileDragArrow(frame:CGRect(origin:.zero,size:rect.size)),receiver:true)}
            marker?.setFrame(FileDragPanel.frame(rect),display:true)
            if marker?.isVisible != true {marker?.orderFrontRegardless()}
            guard marker?.isVisible==true,marker?.frame==FileDragPanel.frame(rect) else {
                send("dragCancel",incoming,session,nil)
                clearGuide()
                return
            }
        } else {marker?.orderOut(nil)}
        redraw()
        respond(answer)
        probe()
    }
    private func redraw() {
        guard let content=guide?.contentView as? FileDragGuide else {return}
        content.hint=window.hint
        content.needsDisplay=true
        if let arrow=marker?.contentView as? FileDragArrow {
            arrow.update(content.screen,content.view,window.hint?.path != nil)
        }
    }
    private func respond(_ target:DragTarget?) {
        guard let target,target != approval,!incoming.isEmpty else {return}
        if IsSecureEventInputEnabled() {
            send("dragCancel",incoming,session,nil)
            clearGuide()
            return
        }
        approval=target
        send("dragTarget",incoming,session,try? JSONEncoder().encode(target))
    }
    private func probe() {
        guard window.hint != nil,let view=state?.Incoming else {return}
        if let expired=window.expire(now,view.Ready) {
            redraw()
            respond(expired)
            return
        }
        guard !busy,let ticket=window.next(now) else {return}
        busy=true
        DispatchQueue.global(qos:.userInitiated).async { [weak self] in
            let found=FinderDrop.locate(ticket)
            DispatchQueue.main.async { [weak self] in
                guard let self else {return}
                self.busy=false
                guard let answer=self.window.resolve(ticket,found,self.now) else {return}
                self.redraw()
                self.respond(answer)
            }
        }
    }
    private func clearGuide() {
        window.clear()
        marker?.orderOut(nil)
        marker=nil
        guide?.orderOut(nil)
        guide=nil
        incoming=""
        approval=nil
    }
    private func tick() {
        if let capture {
            capture.tick(contact(),location:sourcePoint)
            reconcile()
        }
        if !incoming.isEmpty && (escape || IsSecureEventInputEnabled()) {
            send("dragCancel",incoming,session,nil)
            clearGuide()
            return
        }
        if !incoming.isEmpty {probe();return}
        if capture != nil {return}
        guard leftOnly else {
            if wasDown || !gates.isEmpty {clearGates()}
            blocked=false
            wasDown=false
            stopPolling()
            return
        }
        guard !blocked,let state,state.CanStart,let routes=state.Routes,!routes.isEmpty else {return}
        guard !modifiers,!escape,!IsSecureEventInputEnabled() else {
            clearGates()
            blocked=true
            return
        }
        wasDown=true
        guard gates.isEmpty else {return}
        for seam in routes where seam.From.W>=260 && seam.From.H>=160 {
            let gate=FileDragGate(seam,owner:self)
            let overlay=FileDragPanel(seam.Gate.rect,view:gate,receiver:false)
            gates.append(overlay)
            overlay.orderFrontRegardless()
        }
    }
    static func read(_ pasteboard:NSPasteboard,_ operations:NSDragOperation,groups:Bool)->DragChoice? {
        let change=pasteboard.changeCount
        guard operations.contains(.copy),let types=pasteboard.types,types.contains(.fileURL),
              !types.contains(where:PasteboardBridge.excluded),
              let items=pasteboard.pasteboardItems,(1...(groups ? 128:1)).contains(items.count) else {return nil}
        var urls=[URL]()
        for item in items {
            guard !item.types.contains(where:PasteboardBridge.excluded),
                  let raw=item.string(forType:.fileURL),let url=URL(string:raw),url.isFileURL,
                  (url.host ?? "").isEmpty || url.host=="localhost",
                  (try? url.resourceValues(forKeys:[.volumeIsLocalKey]))?.volumeIsLocal==true else {return nil}
            urls.append(url)
        }
        guard change==pasteboard.changeCount else {return nil}
        if let url=FilePanel.localFile(urls){return DragChoice(paths:[url.path],batch:false)}
        guard groups,FilePanel.groupPaths(urls) != nil else {return nil}
        let paths=urls.map(\.path)
        guard Set(paths).count==paths.count else {return nil}
        return DragChoice(paths:paths,batch:true)
    }
    func enter(_ gate:FileDragGate,_ info:NSDraggingInfo)->Bool {
        if active===gate {return over(gate,info)}
        let key=session,number=info.draggingSequenceNumber
        func canEnter()->Bool {
            !blocked && capture==nil && session==key && number==info.draggingSequenceNumber &&
                leftOnly && !modifiers && !IsSecureEventInputEnabled() &&
                state?.CanStart==true && state?.Routes?.contains(gate.seam)==true &&
                gates.contains(where:{$0===gate.window}) &&
                !(0...127).contains(where:{$0 != 57 && CGEventSource.keyState(.combinedSessionState,key:CGKeyCode($0))})
        }
        // A pasteboard provider can yield control before returning a URL.
        guard let start=location,gate.seam.atEdge(start),canEnter(),
              let pid=NSWorkspace.shared.frontmostApplication?.processIdentifier,
              let choice=Self.read(info.draggingPasteboard,info.draggingSourceOperationMask,groups:state?.Batch?.Ready==true),
              canEnter(),!choice.batch || state?.Batch?.Ready==true,
              NSWorkspace.shared.frontmostApplication?.processIdentifier==pid,
              let p=location,gate.seam.atEdge(p),
              let gesture=FileDragGesture(seam:gate.seam,location:p,session:key,choice:choice,send:send),
              edge.claimFile(gesture.token,PinnedDrag(pin:p,seam:gate.seam,position:gesture.anchor)) else {return false}
        gesture.finishAtPointer=state?.RemotePointer==true
        owner=pid
        sequence=number
        capture=DragCapture(gesture,now)
        active=gate
        for item in gates where item !== gate.window {item.orderOut(nil)}
        updateTitle()
        guard gate.window?.isVisible==true,contact().safe,leftOnly else {abort();return false}
        _=localCursor.hide(freeze:false)
        guard active===gate,capture?.gesture===gesture,capture?.tracking==true else {return false}
        gesture.begin()
        return true
    }
    private func sourceHint(_ title:String?,_ seam:DragSeam) {
        guard let title else {hint?.orderOut(nil);hint=nil;return}
        if hint==nil {
            let screen=seam.From.rect,w=min(440,screen.width-32)
            let box=CGRect(x:screen.midX-w/2,y:screen.minY+max(16,screen.height*0.11),width:w,height:56)
            let view=DragSourceHint(frame:CGRect(origin:.zero,size:box.size))
            hint=FileDragPanel(box,view:view,receiver:true)
            hint?.orderFrontRegardless()
        }
        (hint?.contentView as? DragSourceHint)?.title=title
    }
    private func updateTitle() {
        guard let capture,let active else {return}
        active.armed=capture.ready
        // Direct drops already have a moving hint at the destination.
        let title:String?=state?.Batch?.Scanning==true ? "正在核对所选项目，请继续按住鼠标   ·   Esc 取消" :
            state?.RemotePointer==true ? nil : capture.ready ? "松开鼠标复制到 "+peer+"   ·   Esc 取消" :
            "移到 "+peer+" 的接收位置   ·   Esc 取消"
        sourceHint(title,active.seam)
    }
    func over(_ gate:FileDragGate,_ info:NSDraggingInfo)->Bool {
        if active==nil {return enter(gate,info)}
        guard active===gate,let capture else {return false}
        guard sequence==info.draggingSequenceNumber,info.draggingSourceOperationMask.contains(.copy),
              let p=sourcePoint else {abort();return false}
        let accept=capture.move(p,contact())
        reconcile()
        return accept
    }
    func prepare(_ gate:FileDragGate,_ info:NSDraggingInfo)->Bool {
        guard active===gate,let capture else {return false}
        guard sequence==info.draggingSequenceNumber,info.draggingSourceOperationMask.contains(.copy),
              let p=sourcePoint else {abort();return false}
        let accept=capture.prepare(p,contact())
        reconcile()
        return accept
    }
    func drop(_ gate:FileDragGate,_ info:NSDraggingInfo)->Bool {
        guard prepare(gate,info),let capture else {return false}
        let choice=Self.read(info.draggingPasteboard,info.draggingSourceOperationMask,groups:state?.Batch?.Ready==true)
        // Native data can be provided lazily. Recheck the guard after the read.
        guard self.capture===capture else {return false}
        guard let p=sourcePoint,sequence==info.draggingSequenceNumber else {abort();return false}
        let copied=capture.drop(p,choice:choice,contact())
        reconcile()
        return copied
    }
    func leave(_ gate:FileDragGate) { if active===gate {abort()} }
    private func abort() {
        guard let capture,capture.tracking else {return}
        capture.cancel(contact())
        reconcile()
    }
    private func reconcile() {
        guard let capture else {return}
        if capture.tracking {updateTitle();return}
        blocked=NSEvent.pressedMouseButtons != 0
        localCursor.restore()
        if let gate=active {
            active=nil
            if capture.shielding {
                gate.armed=nil
                sourceHint("拖放已取消，松开鼠标返回本机",gate.seam)
            }
            if capture.returnHome && validOwner && !IsSecureEventInputEnabled() {
                _=CGWarpMouseCursorPosition(capture.gesture.home)
            }
            owner=nil
        }
        if !capture.shielding {clearGates()}
    }
    private func clearGates() {
        hint?.orderOut(nil)
        hint=nil
        localCursor.restore()
        if let capture {edge.releaseFile(capture.gesture.token)}
        active=nil
        owner=nil
        capture=nil
        for item in gates {item.orderOut(nil)}
        gates.removeAll()
    }
}
