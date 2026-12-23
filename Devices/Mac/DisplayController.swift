import SwiftUI
import AppKit
import Carbon

struct ScreenPlan:Decodable,Equatable {
    let Main,Shared:MonitorRect
    var summary:String {"\(Main.W) × \(Main.H)  ·  \(Shared.W) × \(Shared.H) "+(Shared.X<0 ? "左侧":"右侧")}
}
struct DisplaySession:Decodable,Equatable {
    var Plan:ScreenPlan?
    let Token,Mode,Phase,Note:String
}

struct HardwarePanel:View {
    @ObservedObject var store:Store
    let d:StateData
    let h:DisplaySession
    var body:some View {
        VStack(alignment:.leading,spacing:6) {
            if let plan=h.Plan { Text("Windows 布局 · "+plan.summary).font(.caption) }
            if let item=d.item("cancelSwitch") ?? (d.Picture != nil ? d.item("dual"):nil) {
                Button(item.Title){store.send("screenShortcut",item.Key,d.Online)}
            }
            if h.Phase=="idle" {
                if !h.Note.isEmpty { Text(h.Note).foregroundStyle(.secondary) }
                if d.Switching != true && d.Picture==nil && d.Handoff?.Phase=="" {
                    HStack {
                        Button("使用 Windows 双屏"){store.send("displayStart","dual",d.Online)}
                        Button("临时扩展画中画"){store.send("displayStart","wide",d.Online)}
                    }
                    Text("仅用于同一台 HKC，Mac 接 HDMI、Windows 接 DP。双屏会切源，临时扩展保留 HDMI 并在 Windows 主屏右侧增加桌面。").font(.caption).foregroundStyle(.secondary)
                }
            } else if h.Phase=="returning" {
                HStack {
                    Text("正在切回 Mac · 等待 HDMI")
                    Button("立即结束等待"){store.send("displayRelease",h.Token,d.Online)}
                }
            } else {
                HStack {
                    if h.Phase=="offer" {
                        Text("确认同一台 HKC 的 HDMI 接本机、DP 接 Windows，可用实体按键切回。")
                        Button("允许切换并记住"){store.send("displayAccept",h.Token,d.Online)}
                    } else if h.Phase=="active" {
                        Text(h.Mode=="wide" ? "临时扩展 · 保留 HDMI":"Windows 双屏 · 已读回 DP，Mac 外屏已收回")
                    } else {
                        Text(h.Phase=="ask" ? "正在连接 Windows 显示器":"正在核对显示器与布局")
                    }
                    Button(h.Phase=="active" ? "恢复 Mac 桌面":"取消布局调整"){store.send("displayStop",h.Token,d.Online)}
                }
            }
        }
    }
}

// Hardware calls are serialized away from AppKit and the input tap.
final class DisplayController: @unchecked Sendable {
    let queue=DispatchQueue(label:"DualDesk.display")
    private var available=false
    private var last:DisplaySession?
    private var output:UInt32?
    private var lid:UInt32?
    private var owns=false
    private var returnPanel:NSPanel?
    private let hintTimer=ReturnHintTimer()
    private weak var returnStore:Store?
    private var quick:NSPopover?
    private var rescue:NSPanel?
    private var ticket=""
    private var pending:(()->Void)?
    private var permit=DisplayPermit()
    private var repairPermit=DisplayPermit()
    private var checkPermit=DisplayPermit()
    private var original:ModeBackup?
    private var feedback:NSPanel?

    func closeFeedback(){
        checkPermit.cancel()
        feedback?.orderOut(nil)
        feedback=nil
    }

    @MainActor private func reportSignal(_ store:Store,_ result:SignalCheck,restored:Bool,_ permit:DisplayPermit){
        guard permit.active else {return}
        let warning=result.warning(restored:restored)
        store.displayNotice=warning ?? ""
        guard let warning,!store.paused,!store.rebuilding,store.data?.Picture==nil,
              store.data?.Hardware?.Token.isEmpty != false,store.data?.Switching != true,
              rescue==nil,let screen=builtIn else {return}
        let panel=NSPanel(contentRect:.zero,styleMask:[.nonactivatingPanel,.titled],backing:.buffered,defer:false)
        panel.title="DualDesk · 外屏检查"
        panel.level = .floating
        panel.hidesOnDeactivate=false
        panel.collectionBehavior=[.canJoinAllSpaces,.fullScreenAuxiliary]
        let finish:()->Void={ [weak self] in
            guard permit.active else {return}
            self?.closeFeedback()
        }
        let content=NSHostingView(rootView:ReturnCheckPanel(message:warning,problem:{[weak self,weak store] in
            if permit.active,let store {self?.showRecovery(store)}
        },dismiss:finish))
        panel.contentView=content
        panel.setContentSize(content.fittingSize)
        panel.setFrameTopLeftPoint(NSPoint(x:screen.visibleFrame.midX-panel.frame.width/2,y:screen.visibleFrame.maxY-24))
        feedback=panel
        panel.orderFrontRegardless()
        DispatchQueue.main.asyncAfter(deadline:.now()+12){finish()}
    }


    func invalidate(){
        closeFeedback()
        permit.cancel()
        repairPermit.cancel()
        hideReturn()
        rescue?.orderOut(nil)
        rescue=nil
    }

    private var builtIn:NSScreen? {
        NSScreen.screens.first { screen in
            guard let id=screen.deviceDescription[.init("NSScreenNumber")] as? UInt32 else {return false}
            return CGDisplayIsBuiltin(id) != 0 && CGDisplayIsActive(id) != 0 && CGDisplayIsAsleep(id)==0
        }
    }

    @MainActor func showRecovery(_ store:Store,_ notice:String=""){
        closeFeedback()
        guard !store.paused,let screen=builtIn else {
            store.displayNotice="请打开 Mac 内屏后再操作"
            return
        }
        if let returnPanel {
            presentReturn(returnPanel,screen)
            return
        }
        returnStore=store
        let content=NSHostingView(rootView:RecoveryPanel(busy:store.rebuilding,notice:notice,
            quick:{[weak self] in
                if let anchor=self?.rescue?.contentView {self?.showQuick(anchor)}
            },
            rebuild:{[weak self,weak store] in
                if let store {self?.beginRecovery(store)}
            },dismiss:{[weak self] in self?.rescue?.orderOut(nil);self?.rescue=nil}))
        let panel=rescue ?? NSPanel(contentRect:.zero,styleMask:[.nonactivatingPanel,.titled],backing:.buffered,defer:false)
        panel.title="DualDesk · 内屏救援"
        panel.level = .floating
        panel.hidesOnDeactivate=false
        panel.collectionBehavior=[.canJoinAllSpaces,.fullScreenAuxiliary]
        panel.contentView=content
        panel.setContentSize(content.fittingSize)
        panel.setFrameTopLeftPoint(NSPoint(x:screen.visibleFrame.midX-panel.frame.width/2,y:screen.visibleFrame.maxY-24))
        panel.orderFrontRegardless()
        rescue=panel
    }

    @MainActor private func beginRecovery(_ store:Store){
        guard ticket.isEmpty,!store.paused,!store.rebuilding,!IsSecureEventInputEnabled() else {return}
        guard let d=store.data,d.Hardware?.Token.isEmpty != false,d.Switching != true,
              d.Picture==nil,(d.Handoff?.Phase ?? "").isEmpty,d.Across != true,d.OnMac != true,
              NSApp.modalWindow==nil,let id=MonitorSettings.target,
              let lid=builtIn?.deviceDescription[.init("NSScreenNumber")] as? UInt32,
              DisplayRecovery.independent(id,lid) else {
            showRecovery(store,DisplayRecovery.Result.blocked.rawValue)
            return
        }
        let token=UUID().uuidString.replacingOccurrences(of:"-",with:"")
        let approval=DisplayPermit()
        repairPermit=approval
        ticket=token
        store.rebuilding=true
        showRecovery(store,"正在核对内屏、HDMI 和共享状态…")
        pending={ [weak self,weak store] in
            guard let self,let store else {return}
            let report:@MainActor @Sendable (DisplayRecovery.Result)->Void={self.finishRecovery(store,token,$0)}
            self.queue.async {
                // A previous return can time out while the display wakes. Reconcile by read only.
                if approval.active,self.owns,self.output==id,OutputLease.shared.parked==nil,
                   DisplayRecovery.independent(id,lid),transport()==DeskProfile.transportName,
                   DDC.call(id,["get","input"])==String(DeskProfile.macInput){self.owns=false}
                let result:DisplayRecovery.Result = self.owns ? .blocked:DisplayRecovery.rebuild(id,lid,approval)
                DispatchQueue.main.async {report(result)}
            }
        }
        store.send("beginRecovery",token)
        DispatchQueue.main.asyncAfter(deadline:.now()+3) { [weak self,weak store] in
            guard let self,let store,self.ticket==token,self.pending != nil else {return}
            self.finishRecovery(store,token,.blocked)
        }
    }

    @MainActor private func finishRecovery(_ store:Store,_ token:String,_ result:DisplayRecovery.Result){
        guard ticket==token else {return}
        pending=nil
        ticket=""
        store.rebuilding=false
        store.updateScreens()
        detect(store)
        store.send("endRecovery",token)
        store.displayNotice=result.rawValue
        _=ScreenReport.record("手动重建 · "+result.rawValue)
        if !store.paused && rescue != nil {showRecovery(store,result.rawValue)}
    }

    @MainActor @objc private func showQuick(_ sender:NSView){
        guard let store=returnStore else {return}
        if let quick,quick.isShown {quick.performClose(sender);return}
        let popup=NSPopover()
        popup.behavior = .transient
        popup.contentViewController=NSHostingController(rootView:QuickPanel(store:store))
        popup.show(relativeTo:sender.bounds,of:sender,preferredEdge:.minY)
        quick=popup
    }
    private var screenRevision=0
    private func verifyLease(_ store:Store){
        screenRevision+=1
        guard let h=last,h.Phase=="active" else {return}
        let revision=screenRevision
        DispatchQueue.main.asyncAfter(deadline:.now()+1.5){ [weak self,weak store] in
            guard let self,let store,!store.paused,self.last==h,self.screenRevision==revision,
                  store.data?.Hardware==h,let peer=store.data?.Online else {return}
            let ids=NSScreen.screens.compactMap{$0.deviceDescription[.init("NSScreenNumber")] as? UInt32}
            let valid = h.Mode=="dual" ?
                ids.count==1 && CGDisplayIsBuiltin(ids[0]) != 0 && OutputLease.shared.parked != nil :
                ids.count==2 && ids.contains(where:isHKC) && self.builtIn != nil
            if !valid {store.send("displayError",h.Token,peer)}
        }
    }
    func detect(_ store:Store, force:Bool=false) {
        verifyLease(store)
        let ids=NSScreen.screens.compactMap{$0.deviceDescription[.init("NSScreenNumber")] as? UInt32}
        guard !store.paused,!store.rebuilding,last?.Token.isEmpty != false else {return}
        let supported=ids.count==2 && ids.contains(where:isHKC) && ids.contains(where:{CGDisplayIsBuiltin($0) != 0}) &&
            ids.allSatisfy{CGDisplayIsActive($0) != 0 && CGDisplayIsInMirrorSet($0)==0 && CGDisplayIsAsleep($0)==0}
        if force || supported != available {
            available=supported
            store.send("displayAdapter",supported ? "available":"blocked")
        }
    }
    private func restore()->Bool {
        guard owns,let id=output else {return true}
        if OutputLease.shared.resume()==nil && !isHKC(id) {return false}
        let ok=DeskSwitch.select(id,DeskProfile.macInput)
        owns = !ok
        return ok
    }
    func shutdown(){ invalidate(); queue.sync { _=restore() } }
    private func hideReturn(){
        hintTimer.cancel()
        quick?.close()
        quick=nil
        returnPanel?.orderOut(nil)
    }

    private func scheduleHide(){
        hintTimer.start { [weak self] in
            guard let self else {return}
            // Leave the user's explicitly opened menu alone.
            if self.quick?.isShown==true {self.scheduleHide()}
            else {self.hideReturn()}
        }
    }

    private func presentReturn(_ panel:NSPanel,_ screen:NSScreen){
        let bounds=screen.visibleFrame
        panel.setFrameTopLeftPoint(NSPoint(x:bounds.maxX-panel.frame.width-14,y:bounds.maxY-14))
        panel.orderFrontRegardless()
        scheduleHide()
    }

    private func showReturn(_ store:Store,_ peer:String,_ token:String) {
        guard returnPanel==nil,let screen=builtIn,!store.paused else {return}
        returnStore=store
        let panel=NSPanel(contentRect:.zero,styleMask:[.nonactivatingPanel,.borderless],backing:.buffered,defer:false)
        panel.title="DualDesk · Windows 双屏"
        panel.level = .floating
        panel.hidesOnDeactivate=false
        panel.collectionBehavior=[.canJoinAllSpaces,.fullScreenAuxiliary]
        panel.isOpaque=false
        panel.backgroundColor = .clear
        panel.isMovableByWindowBackground=true
        let content=NSHostingView(rootView:ReturnHint(shortcut:store.shortcuts.canReturn,home:{ [weak store] in
            guard let store,store.data?.Online==peer,store.data?.Hardware?.Token==token else {return}
            store.send("displayStop",token,peer)
        },quick:{ [weak self,weak panel] in
            if let anchor=panel?.contentView {self?.showQuick(anchor)}
        },dismiss:{[weak self] in self?.hideReturn()}))
        panel.contentView=content
        panel.setContentSize(content.fittingSize)
        returnPanel=panel
        presentReturn(panel,screen)
    }
    // The core holds the Windows desktop until this lease reports a result or expires.
    // The ordinary end-of-session check still runs after releasing the lease.
    private func returnToMac(_ store:Store,_ h:DisplaySession,_ peer:String,_ current:DisplayPermit) {
        hideReturn()
        returnPanel=nil
        returnStore=nil
        queue.async {
            let signal=SignalCheck.beforeRelease(current,restore:{self.owns && self.restore()},verify:{
                self.output.flatMap{SignalCheck.verify($0,before:self.original,permit:current)}
            })
            let ready=signal?.stable==true
            let summary=signal?.summary ?? "未能确认外屏恢复"
            DispatchQueue.main.async {
                guard current.active,store.data?.Hardware==h,store.data?.Online==peer else {return}
                _=ScreenReport.record("双屏返回 · 结束等待前 · "+summary+(ready ? " · 已读回 HDMI":" · 未确认"))
                store.send(ready ? "displayReturned":"displayError",h.Token,peer)
            }
        }
    }

    func update(_ state:StateData,_ store:Store){
        if !ticket.isEmpty,state.Recovery==ticket,let work=pending {
            pending=nil
            work()
        }
        let next=state.Hardware
        guard next != last else {return}
        permit.cancel()
        let current=DisplayPermit()
        permit=current
        let previous=last
        last=next
        if let old=previous,!old.Token.isEmpty,old.Token != next?.Token {
            hideReturn()
            returnPanel=nil;returnStore=nil
            closeFeedback()
            let audit=DisplayPermit()
            checkPermit=audit
            let verify = !store.paused && !store.rebuilding && state.Switching != true &&
                (old.Phase=="active" || old.Phase=="switch" || old.Phase=="returning")
            queue.async {
                let ok=self.restore()
                let before=self.original
                self.original=nil
                DispatchQueue.main.async {
                    if audit.active {
                        store.displayNotice=ok ? "" : "未能确认 HDMI，请用显示器按键回切"
                    }
                    store.updateScreens();self.detect(store,force:true)
                }
                guard verify,let id=self.output,let result=SignalCheck.verify(id,before:before,permit:audit) else {return}
                DispatchQueue.main.async {
                    guard audit.active else {return}
                    _=ScreenReport.record((old.Mode=="dual" ? "双屏返回":"临时扩展结束")+" · "+result.summary+" · 仅记录信号")
                    self.reportSignal(store,result,restored:ok,audit)
                }
            }
        }
        guard let h=next,!h.Token.isEmpty else {return}
        closeFeedback()
        if rescue != nil {quick?.close();quick=nil;rescue?.orderOut(nil);rescue=nil}
        if h.Phase=="returning" && h.Mode=="dual" {
            returnToMac(store,h,state.Online,current)
            return
        }
        if h.Phase=="active" {verifyLease(store)}
        if h.Phase=="active" && h.Mode=="dual" {showReturn(store,state.Online,h.Token)}
        guard h.Phase=="check" || h.Phase=="switch" else {return}
        let ids=NSScreen.screens.compactMap{$0.deviceDescription[.init("NSScreenNumber")] as? UInt32}
        let peer=state.Online
        queue.async {
            guard current.active else {return}
            let ok:Bool
            if h.Phase=="check" {
                if self.owns && !self.restore() {
                    DispatchQueue.main.async { if current.active {store.send("displayError",h.Token,peer)} }
                    return
                }
                self.output=ids.first(where:isHKC)
                self.original=self.output.flatMap{id in CGDisplayCopyDisplayMode(id).map{ModeBackup(id:id,mode:$0)}}
                self.lid=ids.first(where:{CGDisplayIsBuiltin($0) != 0})
                ok = ids.count==2 && self.lid != nil && self.original != nil && self.output.map{
                    transport()==DeskProfile.transportName && DDC.call($0,["get","input"])=="1" &&
                    DDC.call($0,["max","input"])=="3"
                }==true
            } else if let id=self.output,let lid=self.lid,DisplayRecovery.independent(id,lid),
                      DDC.call(id,["get","input"])==String(DeskProfile.macInput),current.active {
                self.owns=true
                ok=DeskSwitch.select(id,DeskProfile.windowsInput,allowed:{current.active}) &&
                    current.active && DisplayRecovery.independent(id,lid) &&
                    OutputLease.shared.pause(id,internalID:lid) && current.active
                if !ok { _=self.restore() }
            } else { ok=false }
            DispatchQueue.main.async {
                guard current.active,store.data?.Hardware==h,store.data?.Online==peer else {return}
                store.send(ok ? (h.Phase=="check" ? "displayChecked":"displayActive"):"displayError",h.Token,peer)
            }
        }
    }
}
