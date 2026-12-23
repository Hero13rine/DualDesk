import AppKit
import SwiftUI

// A local operation can be invalidated on the main thread while DDC is blocked.
final class DisplayPermit: @unchecked Sendable {
    private let lock=NSLock()
    private var valid=true
    var active:Bool { lock.withLock {valid} }
    func cancel(){ lock.withLock {valid=false} }
}

struct DisplayRecovery {
    enum Result:String {
        case blocked="未重建。请保留独立内屏，确认外屏已选 HDMI，结束画中画和交接后重试。"
        case uncertain="未能确认外屏恢复。请保留内屏，检查显示设置和 HDMI 接线。"
        case changed="已读回 HDMI，显示模式有变化。请在系统设置中核对分辨率和刷新率。"
        case readBack="已读回 HDMI 和原显示模式。请看外屏确认，仍黑屏时请重新接好视频线。"
    }

    static func run(permit:DisplayPermit, ready:()->Bool, pause:()->Bool, resume:()->Bool,
                    readHDMI:()->Bool, originalMode:()->Bool)->Result {
        guard permit.active,ready(),permit.active else {return .blocked}
        // pause closes its own pipe on failure. A cancellation must never skip resume.
        guard pause() else {return .uncertain}
        guard resume(),readHDMI() else {return .uncertain}
        return originalMode() ? .readBack:.changed
    }

    static func independent(_ id:UInt32,_ lid:UInt32)->Bool {
        var count:UInt32=0
        return CGGetOnlineDisplayList(0,nil,&count) == .success && count==2 &&
            id != lid && isHKC(id) && CGDisplayIsBuiltin(lid) != 0 &&
            [lid,id].allSatisfy {CGDisplayIsActive($0) != 0 && CGDisplayIsOnline($0) != 0 &&
                CGDisplayIsAsleep($0)==0 && CGDisplayIsInMirrorSet($0)==0}
    }

    static func rebuild(_ id:UInt32,_ lid:UInt32,_ permit:DisplayPermit)->Result {
        let lease=OutputLease.shared
        guard let mode=CGDisplayCopyDisplayMode(id) else {return .blocked}
        let before=ModeBackup(id:id,mode:mode)
        func hdmi()->Bool {
            independent(id,lid) && transport()==DeskProfile.transportName &&
                DDC.call(id,["get","input"])==String(DeskProfile.macInput)
        }
        return run(permit:permit,ready:{
            lease.parked==nil && hdmi() && DDC.call(id,["max","input"])==String(DeskProfile.windowsInput) &&
                independent(id,lid) && CGDisplayCopyDisplayMode(id).map(before.matches)==true
        },pause:{
            lease.pause(id,internalID:lid,rebuild:true)
        },resume:{
            Thread.sleep(forTimeInterval:0.9)
            return lease.resume()==id
        },readHDMI:{
            for _ in 0..<5 {
                if hdmi(){return true}
                Thread.sleep(forTimeInterval:0.25)
            }
            return false
        },originalMode:{CGDisplayCopyDisplayMode(id).map(before.matches)==true})
    }
}

struct RecoveryPanel:View {
    let busy:Bool
    let notice:String
    let quick:()->Void
    let rebuild:()->Void
    let dismiss:()->Void
    var body:some View {
        VStack(alignment:.leading,spacing:12){
            Label("Mac 外屏仍然黑屏？",systemImage:"display.trianglebadge.exclamationmark")
                .font(.headline)
            Text(notice.isEmpty ? "先确认显示器已选 HDMI。重建会短暂断开 Mac 外屏，窗口可能移到内屏。请保持开盖。":notice)
                .fixedSize(horizontal:false,vertical:true)
            HStack {
                if busy {ProgressView().controlSize(.small)}
                else {Button("快捷面板",action:quick)}
                Spacer()
                Button("关闭",action:dismiss)
                Button("重建 HDMI 输出",action:rebuild)
            }.disabled(busy)
        }.padding(16).frame(width:364)
    }
}

// DDC proves the selected input, never that the panel is showing pixels.
struct SignalCheck {
    enum Reading:String {
        case hdmi="HDMI", dp="DP", unknown="未知", unavailable="外屏未就绪", changed="HDMI 模式改变"
        var matches:Bool { self == .hdmi || self == .changed }
    }
    let samples:[Reading]
    var stable:Bool { samples.count>=2 && samples.suffix(2).allSatisfy(\.matches) }
    var summary:String {samples.map(\.rawValue).joined(separator:" → ")}
    func warning(restored:Bool)->String? {
        guard restored,stable else {return "未确认 HDMI 稳定，请检查显示器输入源和接线。"}
        return samples.last == .changed ? "HDMI 已接通，显示模式有变化。请核对分辨率和刷新率。" : nil
    }
    static func probe(valid:()->Bool,wait:()->Void,read:()->Reading)->SignalCheck? {
        var history=[Reading]()
        for i in 0..<4 {
            guard valid() else {return nil}
            if i>0 {wait()}
            guard valid() else {return nil}
            history.append(read())
            guard valid() else {return nil}
            if SignalCheck(samples:history).stable {break}
        }
        return SignalCheck(samples:history)
    }
    // A canceled check must not publish an acknowledgement for a later lease.
    static func beforeRelease(_ permit:DisplayPermit,restore:()->Bool,verify:()->SignalCheck?)->SignalCheck? {
        guard permit.active,restore(),permit.active else {return nil}
        let result=verify()
        return permit.active ? result:nil
    }
    static func verify(_ id:UInt32, before:ModeBackup?, permit:DisplayPermit)->SignalCheck? {
        probe(valid:{permit.active},wait:{Thread.sleep(forTimeInterval:0.45)},read:{
            guard isHKC(id),CGDisplayIsAsleep(id)==0,transport()==DeskProfile.transportName else {return .unavailable}
            switch DDC.call(id,["get","input"]) {
            case String(DeskProfile.macInput):
                guard let mode=CGDisplayCopyDisplayMode(id) else {return .unavailable}
                return before?.matches(mode)==false ? .changed:.hdmi
            case String(DeskProfile.windowsInput):return .dp
            default:return .unknown
            }
        })
    }
}

// Dismissing the hint never ends the session. Reopening it starts a fresh deadline.
final class ReturnHintTimer {
    static let duration:TimeInterval=6
    private var timer:Timer?
    func cancel(){timer?.invalidate();timer=nil}
    func start(after delay:TimeInterval=duration,hide:@escaping ()->Void){
        cancel()
        let next=Timer(timeInterval:delay,repeats:false){[weak self] fired in
            guard let self,self.timer === fired else {return}
            self.timer=nil
            hide()
        }
        // An unscheduled Timer can have an immediate initial fire date.
        next.fireDate=Date().addingTimeInterval(delay)
        timer=next
        RunLoop.main.add(next,forMode:.common)
    }
    deinit {cancel()}
}

struct ReturnHint:View {
    let shortcut:Bool
    let home:()->Void
    let quick:@MainActor ()->Void
    let dismiss:()->Void
    var body:some View {
        HStack(spacing:10){
            Button(action:home){
                HStack(spacing:9){
                    Label("切回 Mac",systemImage:"arrow.uturn.backward").fontWeight(.medium)
                    if shortcut {Text("⌃⌥⌘1").foregroundStyle(.secondary)}
                }
            }.accessibilityLabel("切回 Mac")
            Button(action:quick){Image(systemName:"ellipsis.circle")}
                .help("快捷面板").accessibilityLabel("快捷面板")
            Button(action:dismiss){Image(systemName:"xmark.circle.fill").foregroundStyle(.secondary)}
                .help("隐藏提示").accessibilityLabel("隐藏提示")
        }.buttonStyle(.plain).padding(.horizontal,14).padding(.vertical,11)
            .background(.regularMaterial,in:RoundedRectangle(cornerRadius:14))
            .fixedSize()
    }
}

struct ReturnCheckPanel:View {
    let message:String
    let problem,dismiss:()->Void
    var body:some View {
        VStack(alignment:.leading,spacing:10){
            HStack {
                Label("检查外屏信号",systemImage:"display.trianglebadge.exclamationmark").font(.headline)
                Spacer()
                Button(action:dismiss){Image(systemName:"xmark.circle")}.buttonStyle(.plain).accessibilityLabel("关闭")
            }
            Text(message).fixedSize(horizontal:false,vertical:true)
            Button("打开内屏救援",action:problem)
        }.padding(16).frame(width:340)
    }
}
