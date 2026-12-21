import SwiftUI
import AppKit

struct FileStatus:Decodable {
    let Token,Name,Phase:String
    let Offset,Length:Int
}

struct FilePanel:View {
    @ObservedObject var store:Store
    let d:StateData
    let peer:Peer

    final class Drop: ObservableObject {
        @Published var highlighted=false
        @Published var notice=""
    }
    @StateObject private var drop=Drop()

    static func localFile(_ urls:[URL]) -> URL? {
        guard urls.count==1, let url=urls.first,url.isFileURL,
              (url.host ?? "").isEmpty || url.host=="localhost",
              let flags=try? url.resourceValues(forKeys:[.isRegularFileKey,.isSymbolicLinkKey,.isAliasFileKey,.fileSizeKey]),
              flags.isRegularFile==true, flags.isSymbolicLink != true, flags.isAliasFile != true,
              let size=flags.fileSize,size<=64*1024*1024 else { return nil }
        return url
    }
    private func confirmDrop(_ urls:[URL]) -> Bool {
        guard let file=Self.localFile(urls) else {
            drop.notice="请只拖入一个不超过 64 MiB 的普通文件。"
            return false
        }
        drop.notice=""
        let prompt=NSAlert()
        prompt.messageText="发送副本到 "+d.deviceTitle+"？"
        prompt.informativeText=file.path+"\n以后拖入即发送，可在设备权限中撤销。"
        prompt.addButton(withTitle:"取消")
        prompt.addButton(withTitle:"发送并记住")
        guard peer.SendFilesTrusted==true || prompt.runModal() == .alertSecondButtonReturn,store.data?.Online==peer.Id,
              store.data?.TransferFile==nil else { return false }
        store.send("offerFile",file.path,peer.Id)
        return true
    }
    private func choose() {
        let dialog=NSOpenPanel()
        dialog.title="选择发送给 "+d.deviceTitle+" 的文件"
        dialog.prompt=peer.SendFilesTrusted==true ? "发送":"发送并记住"
        dialog.allowsMultipleSelection=false
        dialog.canChooseDirectories=false
        dialog.resolvesAliases=false
        dialog.message="仅复制一个普通文件（最多 64 MiB）。首次接收时需选择保存目录。"
        guard dialog.runModal() == .OK, let url=dialog.url, store.data?.Online==peer.Id else { return }
        store.send("offerFile",url.path,peer.Id)
    }
    private func save(_ file:FileStatus) {
        let dialog=NSSavePanel()
        dialog.title="接收来自 "+d.deviceTitle+" 的文件"
        dialog.nameFieldStringValue=file.Name
        dialog.message="以后来自此设备的文件自动保存到这个文件夹。同名另存，可在设备权限中撤销。"
        guard dialog.runModal() == .OK, let url=dialog.url else { return }
        store.send("acceptFile",file.Token,peer.Id,Data(url.path.utf8))
    }
    var body:some View {
        VStack(alignment:.leading,spacing:8) {
            HStack {
                Label("文件传输",systemImage:"doc.on.doc").font(.headline)
                Spacer()
                if let f=d.TransferFile {
                    if f.Phase=="wait" { Button("选择位置并记住") { save(f) }.buttonStyle(.borderedProminent) }
                    Button(f.Phase=="wait" ? "拒绝":"取消") { store.send("cancelFile",f.Token,peer.Id) }
                } else {
                    Button("选择文件发送…") { choose() }
                }
            }
            if d.TransferFile==nil {
                Label("拖入一个文件发送副本 · 最多 64 MiB",systemImage:"tray.and.arrow.down")
                    .frame(maxWidth:.infinity,minHeight:46)
                    .background(.blue.opacity(drop.highlighted ? 0.18:0.025),in:RoundedRectangle(cornerRadius:8))
                    .overlay(RoundedRectangle(cornerRadius:8).stroke(.secondary,style:StrokeStyle(lineWidth:1,dash:[5,4])))
                    .contentShape(Rectangle())
                    .dropDestination(for:URL.self) { urls,_ in confirmDrop(urls) }
                        isTargeted: { drop.highlighted=$0 }
                if !drop.notice.isEmpty { Text(drop.notice).foregroundStyle(.orange) }
            }
            if let f=d.TransferFile {
                let state=f.Phase=="wait" ? "收到请求" : f.Phase=="offer" ? "等待 \(d.deviceTitle) 接收" : f.Phase=="send" ? "发送中":"接收中"
                Text("\(state) · \(f.Name) · \(f.Length) 字节").lineLimit(2).truncationMode(.middle)
                if f.Phase=="send" || f.Phase=="receive" {
                    ProgressView(value:Double(f.Offset),total:Double(max(f.Length,1)))
                }
            }
            if let message=d.FileMessage,!message.isEmpty { Text(message).foregroundStyle(.secondary) }
        }.padding(12).background(.quaternary,in:RoundedRectangle(cornerRadius:10))
    }
}
