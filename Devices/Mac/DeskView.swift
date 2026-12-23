import SwiftUI
import ServiceManagement

struct LoginSetting:View {
    private final class Model:ObservableObject {
        @Published var enabled=SMAppService.mainApp.status == .enabled
        @Published var note=""
    }
    @StateObject private var model=Model()
    var body:some View {
        let login=Toggle("登录时启动",isOn:Binding(get:{model.enabled},set:{ value in
            do {
                model.note=""
                if value { try SMAppService.mainApp.register() }
                else { try SMAppService.mainApp.unregister() }
            } catch { model.note="请在系统设置的登录项中检查授权。" }
            let status=SMAppService.mainApp.status
            model.enabled=status == .enabled
            if status == .requiresApproval { model.note="请在系统设置中允许登录项。" }
        }))
        login.toggleStyle(.switch).controlSize(.small)
        if !model.note.isEmpty { Button(model.note) { SMAppService.openSystemSettingsLoginItems() }.buttonStyle(.link) }
    }
}

func identifyMac(_ screens:[MonitorRect]) {
    for screen in NSScreen.screens {
        guard let id=screen.deviceDescription[.init("NSScreenNumber")] as? UInt32,
              let index=screens.firstIndex(where:{$0.rect==CGDisplayBounds(id)}) else { continue }
        let panel=NSPanel(contentRect:NSRect(x:screen.frame.midX-72,y:screen.frame.midY-46,width:144,height:92),
                          styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
        panel.isReleasedWhenClosed=false
        panel.ignoresMouseEvents=true
        panel.level = .floating
        panel.backgroundColor = .clear
        panel.contentView=NSHostingView(rootView:Text("Mac  \(index+1)").font(.largeTitle.bold())
            .foregroundStyle(.white).frame(maxWidth:.infinity,maxHeight:.infinity).background(.blue,in:RoundedRectangle(cornerRadius:18)))
        panel.orderFrontRegardless()
        DispatchQueue.main.asyncAfter(deadline:.now()+2) { panel.close() }
    }
}

struct DeskView:View {
    @ObservedObject var store:Store
    let d:StateData
    let offline:DesktopMap?
    private final class Model:ObservableObject {
        @Published var zoom:CGFloat=1
        @Published var pan=CGSize.zero
    }
    var compact=false
    @StateObject private var model=Model()
    @GestureState private var moving=CGSize.zero
    @GestureState private var drag=CGSize.zero
    @GestureState private var sourceDrag=false
    private var map:DesktopMap {
        d.Board ?? offline ?? DesktopMap(Source:d.Monitors,Target:[],Shift:Offset(X:0,Y:0),Key:"")
    }
    var body:some View {
        VStack(spacing:12) {
            HStack {
                Label("屏幕排列",systemImage:"rectangle.3.group").font(.headline)
                Spacer()
                Button("识别屏幕") { store.send("identify") }.buttonStyle(.borderless)
            }
            GeometryReader { geo in
                let rects = map.local+map.remote
                let bounds=rects.isEmpty ? CGRect(x:0,y:0,width:1,height:1) : rects.reduce(.null){$0.union($1)}
                let scale=min((geo.size.width-96)/bounds.width,(geo.size.height-52)/bounds.height)*model.zoom
                let x=geo.size.width/2-bounds.midX*scale+model.pan.width+moving.width
                let y=geo.size.height/2-bounds.midY*scale+model.pan.height+moving.height-6
                ZStack(alignment:.topLeading) {
                    Canvas { c,size in
                        var dots=Path()
                        for i in stride(from:10,to:size.width,by:18) {
                            for j in stride(from:10,to:size.height,by:18) {
                                dots.addEllipse(in:CGRect(x:i,y:j,width:1.6,height:1.6))
                            }
                        }
                        c.fill(dots,with:.color(.secondary.opacity(0.19)))
                    }.background(Color.primary.opacity(0.033)).contentShape(Rectangle())
                        .gesture(DragGesture().updating($moving) { v,s,_ in s=v.translation }
                            .onEnded { model.pan.width += $0.translation.width; model.pan.height += $0.translation.height })
                    ForEach(rects.indices,id:\.self) { i in
                        let local=i<map.Source.count
                        let r=rects[i]
                        let index=local ? i : i-map.Source.count
                        tile(r,local,index,scale)
                            .opacity(offline != nil && !local ? 0.38:1)
                            .position(x:x+r.midX*scale,y:y+r.midY*scale)
                            .offset(local==sourceDrag ? drag:.zero)
                            .gesture(gesture(local,scale))
                    }
                    if drag == .zero && d.Board != nil {
                        Path { path in
                            for s in map.seams {
                                let (a,b)=s.line
                                path.move(to:CGPoint(x:x+a.x*scale,y:y+a.y*scale))
                                path.addLine(to:CGPoint(x:x+b.x*scale,y:y+b.y*scale))
                            }
                        }.stroke(Color.mint,style:StrokeStyle(lineWidth:3,lineCap:.round)).allowsHitTesting(false)
                    }
                    HStack(spacing:12) {
                        Button { model.zoom=max(0.45,model.zoom/1.2) } label:{ Image(systemName:"minus") }
                        Button { model.zoom=1;model.pan = .zero } label:{ Text("\(Int(round(model.zoom*100)))%").monospacedDigit() }.help("适应画布")
                        Button { model.zoom=min(3,model.zoom*1.2) } label:{ Image(systemName:"plus") }
                    }.buttonStyle(.plain).font(.caption.bold()).padding(.vertical,7).padding(.horizontal,12)
                        .background(.regularMaterial,in:Capsule()).padding(10)
                        .frame(maxWidth:.infinity,maxHeight:.infinity,alignment:.bottomTrailing)
                }
            }.frame(height:222).clipShape(RoundedRectangle(cornerRadius:16))
                .overlay(RoundedRectangle(cornerRadius:16).stroke(.secondary.opacity(0.18)))
            HStack {
                Image(systemName:"arrow.up.and.down.and.arrow.left.and.right").foregroundStyle(.secondary)
                Text(offline != nil ? "\(d.deviceTitle) 离线 · 上次的屏幕排列" : d.Board==nil ? "连接后显示已配对设备的屏幕，同机屏幕沿用系统排列。" :
                    map.fitted ? "两端对齐 · 拖动可换边，沿绿色接缝跨屏" : "拖动调整位置，沿绿色接缝跨屏").foregroundStyle(.secondary)
                Spacer()
            }.font(.callout)
        }
    }
    private func gesture(_ local:Bool,_ scale:CGFloat)->some Gesture {
        DragGesture(minimumDistance:3,coordinateSpace:.global)
            .updating($drag) { v,s,_ in if d.Board != nil { s=v.translation } }
            .updating($sourceDrag) { _,s,_ in s=local }
            .onEnded { v in
                guard let m=d.Board else { return }
                let factor=(local ? -1.0:1.0)/scale
                let dx=m.Shift.X+Int((v.translation.width*factor).rounded())
                let dy=m.Shift.Y+Int((v.translation.height*factor).rounded())
                store.send("arrange","\(m.Key),\(dx),\(dy)",d.Online)
            }
    }
    private func tile(_ r:CGRect,_ local:Bool,_ i:Int,_ scale:CGFloat)->some View {
        let w=max(1,r.width*scale-6), h=max(1,r.height*scale-6)
        let id=String(i+1)
        let label=id+" · "+(local ? "本机 "+d.Name : d.deviceTitle)
        let native = local ? r : map.Target[i].rect
        let size="\(Int(native.width)) × \(Int(native.height))"
        let tint=local ? Color(red:0.27,green:0.46,blue:0.9) : Color(red:0.02,green:0.62,blue:0.55)
        let active=local ? d.Across==true : d.OnMac==true
        return ZStack {
            RoundedRectangle(cornerRadius:12).fill(.background)
            RoundedRectangle(cornerRadius:12).fill(LinearGradient(colors:[tint.opacity(0.22),tint.opacity(0.07)],startPoint:.topLeading,endPoint:.bottomTrailing))
                .overlay(RoundedRectangle(cornerRadius:12).strokeBorder(tint.opacity(active ? 1:0.45),lineWidth:active ? 3:1.2))
            VStack(spacing:6) {
                if h>88 { Image(systemName:local ? "laptopcomputer":"display").font(.title2).foregroundStyle(tint) }
                Text(w>70 ? label:id).font(.headline).lineLimit(1).minimumScaleFactor(0.6)
                if h>58 && w>90 { Text(size).font(.caption.monospacedDigit()).opacity(0.85) }
            }.foregroundStyle(.primary).padding(4)
        }.frame(width:w,height:h).clipped().shadow(color:tint.opacity(0.09),radius:5,y:3).help(label+" · "+size)
    }
}

struct SharingControls:View {
    @ObservedObject var store:Store
    let d:StateData
    let p:Peer
    private func row(_ icon:String,_ title:String,_ note:String,_ tint:Color,
                     on:Bool,enabled:Bool=true,set:@escaping (Bool)->Void) -> some View {
        HStack(spacing:10) {
            Image(systemName:icon).foregroundStyle(tint).frame(width:32,height:32)
                .background(tint.opacity(0.12),in:RoundedRectangle(cornerRadius:9))
            VStack(alignment:.leading,spacing:2) {
                Text(title).font(.headline).lineLimit(1)
                Text(note).font(.caption).foregroundStyle(.secondary)
            }
            Spacer(minLength:2)
            Toggle(title,isOn:Binding(get:{on},set:set)).labelsHidden().toggleStyle(.switch).tint(tint).disabled(!enabled)
        }.padding(10).frame(maxWidth:.infinity,minHeight:60)
            .background(tint.opacity(on ? 0.075:0.025),in:RoundedRectangle(cornerRadius:14))
            .overlay(RoundedRectangle(cornerRadius:14).stroke(on ? tint.opacity(0.32):.secondary.opacity(0.16)))
    }
    private func clipboard(_ kind:String,_ symbol:String) -> some View {
        let wanted=d.Wanted.filter{$0.hasSuffix(kind)}
        let active=d.Sharing.keys.filter{$0.hasSuffix(kind)}
        let note=active.count==2 ? "双向同步中" : active.first ?? (wanted.isEmpty ? "同步新复制的"+kind : "等待另一台电脑开启")
        return row(symbol,kind+"剪贴板",note,.teal,on:!wanted.isEmpty) { on in
            store.send("clipKind",kind,p.Id,Data([on ? 1:0]))
        }
    }
    private func allow() -> Bool {
        store.edgeNotice=EdgeControl.permissionProblem(prompt:true) ?? ""
        return store.edgeNotice.isEmpty
    }
    var body:some View {
        VStack(alignment:.leading,spacing:10) {
            HStack(spacing:10) {
                keyboard
                if let files=d.FileClipboard {
                    let on=files.Copy || files.Paste
                    let note=on ? files.title.replacingOccurrences(of:"文件剪贴板 · ",with:"") : "粘贴时传输文件"
                    row("doc.on.doc","文件剪贴板",note,.teal,on:on) {
                        store.send("fileClipboard",$0 ? "both":"off",p.Id)
                    }
                }
            }
            if d.CanShare==true && p.AutoInput != (p.AutoReverse==true) {
                HStack {
                    Text("单向共享 · 使用"+(p.AutoInput ? "本机" : d.deviceTitle+" 的")+"键鼠").foregroundStyle(.secondary)
                    Spacer()
                    Button("关闭单向共享") { store.send("stopKeys","",p.Id) }
                }
            }
            if !store.edgeNotice.isEmpty { Text(store.edgeNotice).foregroundStyle(.orange) }
            HStack(spacing:10) {
                clipboard("文本","doc.on.clipboard")
                clipboard("图片","photo")
            }
        }
    }
    @ViewBuilder private var keyboard:some View {
        let mac=p.AutoInput || !d.Edge.isEmpty
        let win=p.AutoReverse==true || d.MacEdge==true && !d.macToken.isEmpty
        let both=p.AutoInput && p.AutoReverse==true
        let active=d.Shared==true
        let note=d.ExternalInput==true ? "Deskflow 正在运行" : active ? (d.OnMac==true ? "使用 \(d.deviceTitle) 的键鼠" : d.Across==true ? "使用本机键鼠" : "双向就绪") : both ? "等待另一台电脑开启" : "沿接缝跨屏"
        if d.CanShare==true {
            row("keyboard","键鼠共享",note,.blue,on:both,enabled:both || d.ExternalInput != true && d.Board != nil && (!d.InputWanted || !d.Edge.isEmpty) && (d.macRequest.isEmpty || d.MacEdge==true)) { on in
                if !on { store.send("stopKeys","",p.Id) }
                else if allow() { store.send("shareKeys","",p.Id) }
            }
        } else if d.InputAvailable {
            row("keyboard","键鼠共享","旧版设备 · 使用 Mac 键鼠",.blue,on:mac || win) { on in
                if !on { store.send("stopKeys","",p.Id) }
                else if allow() { store.send("always","",p.Id) }
            }
        }
    }
}
