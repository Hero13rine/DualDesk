import SwiftUI

struct LocalScene:Codable {
    var Id="",Name="",Main="未指定",Keys="保持",Text="保持",Images="保持"
    var Audio="保持",Files="保持",Windows="保持"
}
struct ScenePlan:Decodable {
    let Id,Token,Summary:String
    let KeysChanged,NeedsInput:Bool
}
struct ScenePanel:View {
    final class Editor:ObservableObject {
        @Published var draft=LocalScene()
        @Published var open=false
        @Published var deleting=""
    }
    @StateObject private var editor=Editor()
    @ObservedObject var store:Store
    let d:StateData
    private func send(_ action:String,_ value:String) { store.send(action,value,d.Online) }
    private func choice(_ name:String,_ binding:Binding<String>,_ values:[String]=["保持","推荐","发送","接收","双向","关闭"]) -> some View {
        Picker(name,selection:binding) {
            ForEach(values,id:\.self) { Text($0=="另一台电脑" ? d.deviceTitle : $0).tag($0) }
        }
    }
    var body:some View {
        DisclosureGroup("本机场景",isExpanded:$editor.open) {
            VStack(alignment:.leading,spacing:10) {
                Text("方向以本机为准。保持表示不改该项。保存不会启动共享。").foregroundStyle(.secondary)
                if let message=d.SceneNotice,!message.isEmpty { Text(message) }
                if let review=d.Review {
                    Text(review.Summary).fixedSize(horizontal:false,vertical:true)
                    HStack {
                        Button("确认应用可用项") {
                            if review.NeedsInput, let warning=EdgeControl.permissionProblem(prompt:true) { store.edgeNotice=warning; return }
                            send("applyScene",review.Token)
                        }.buttonStyle(.borderedProminent)
                        Button("取消") { send("dismissScene","") }
                    }
                    if !store.edgeNotice.isEmpty { Text(store.edgeNotice).foregroundStyle(.orange) }
                } else {
                    ForEach(d.Scenes ?? [],id:\.Id) { item in
                        HStack {
                            Text(item.Name).lineLimit(1)
                            Spacer()
                            Button("预览") { send("previewScene",item.Id) }
                            Button("编辑") { editor.draft=item }
                            Button(editor.deleting==item.Id ? "确认删除":"删除") {
                                if editor.deleting==item.Id {
                                    send("deleteScene",item.Id)
                                    if editor.draft.Id==item.Id { editor.draft=LocalScene() }
                                    editor.deleting=""
                                } else { editor.deleting=item.Id }
                            }
                        }
                    }
                    Divider()
                    TextField("场景名称",text:$editor.draft.Name)
                    choice("主力机",$editor.draft.Main,["未指定","本机","另一台电脑"])
                    HStack {
                        choice("键鼠",$editor.draft.Keys)
                        choice("文本",$editor.draft.Text)
                        choice("图片",$editor.draft.Images)
                    }
                    DisclosureGroup("仅保存偏好 · 尚未接入") {
                        HStack {
                            choice("音频",$editor.draft.Audio)
                            choice("文件",$editor.draft.Files)
                            choice("应用窗口",$editor.draft.Windows)
                        }
                    }
                    HStack {
                        Button(editor.draft.Id.isEmpty ? "保存新场景":"更新场景") {
                            guard let bytes=try? JSONEncoder().encode(editor.draft) else { return }
                            send("saveScene",String(decoding:bytes,as:UTF8.self))
                        }.disabled(editor.draft.Name.isEmpty)
                        Button("清空表单") { editor.draft=LocalScene(); editor.deleting="" }
                    }
                }
            }.padding(10)
        }.padding(10)
    }
}
