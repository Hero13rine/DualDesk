import SwiftUI

struct HandoffData:Decodable {
    let Local,Remote,Phase,Token,Note,RemoteId:String
}

struct HandoffPanel:View {
    final class Draft:ObservableObject {
        @Published var port=""
        @Published var screen=""
        @Published var open=false
    }
    @StateObject private var draft=Draft()
    @ObservedObject var store:Store
    let d:StateData
    let h:HandoffData
    func send(_ action:String,_ value:String) { store.send(action,value,d.Online) }
    var body:some View {
        DisclosureGroup(h.Note.contains("人工确认") ? h.Note : "共享显示器 · 手动交接",isExpanded:Binding(
            get:{draft.open || !h.Phase.isEmpty},
            set:{draft.open=$0})) {
            VStack(alignment:.leading,spacing:8) {
                Text("本机 \(h.Local.isEmpty ? "未绑定":h.Local)   ·   \(d.deviceTitle) \(h.Remote.isEmpty ? "未绑定":h.Remote)")
                Text(h.Note).foregroundStyle(.secondary)
                if h.Phase.isEmpty {
                    if h.Local.isEmpty {
                        Picker("本机输出",selection:$draft.screen) {
                            Text("选择共享屏幕").tag("")
                            ForEach(d.Monitors.indices,id:\.self) { i in
                                let m=d.Monitors[i]
                                Text("屏幕 \(i+1) · \(m.W) × \(m.H)").tag(m.Key)
                            }
                        }
                        HStack {
                            TextField("显示器上的接口名称",text:$draft.port)
                            Button("确认绑定") { send("bindDisplay",draft.screen+"|"+draft.port) }
                                .disabled(draft.screen.isEmpty || draft.port.isEmpty)
                        }
                    } else {
                        HStack {
                            Button("在本机使用") { send("takeDisplay",h.RemoteId) }.disabled(h.Remote.isEmpty)
                            Button("解除绑定") { send("unbindDisplay","") }
                        }
                    }
                } else {
                    HStack {
                        if h.Phase=="offer" { Button("可回切，允许并记住") { send("allowDisplay",h.Token) } }
                        if h.Phase=="switch" { Button("已看到本机画面") { send("seenDisplay",h.Token) } }
                        Button("取消交接") { send("cancelDisplay",h.Token) }
                    }
                }
            }.padding(10)
        }.padding(10)
    }
}
