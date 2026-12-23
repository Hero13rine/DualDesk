import SwiftUI
import AppKit

struct ReceiveFolders:Decodable,Equatable {
    let Token:String
    let Single,Group:String?
    let Notice:String
}

struct RetryView:Decodable, Equatable {
    let Token,Detail:String
}

struct FileStatus:Decodable, Equatable {
    let Token,Name,Phase:String
    let Offset,Length:Int
    var Entries:Int?,ProgressText:String?
}

struct FileReference:Decodable, Equatable {
    let Token,Name:String
    let Length:Int
    var Entries:Int?
    var group:Bool { (Entries ?? 0)>0 }
    var detail:String {
        let count=group ? " · "+String(Entries ?? 0)+" 项" : ""
        return Name+count+" · "+String(Length)+" 字节"
    }
}
struct FileClipboardState:Decodable, Equatable {
    let Copy,Paste:Bool
    let Send,Receive:String
    let Outgoing,Incoming:FileReference?
    var Native:Bool?,Groups:Bool?,GroupClipboard:Bool?,CopyGroups:Bool?,PasteGroups:Bool?,Scanning:Bool?
    var SendGroup:String?,ReceiveGroup:String?
    var groupStatus:String {
        let sending=SendGroup?.isEmpty==false,receiving=ReceiveGroup?.isEmpty==false
        if CopyGroups==true && !sending && PasteGroups==true && !receiving {return "等待另一台电脑开启多项收发"}
        if CopyGroups==true && !sending {return "等待另一台电脑开启多项接收"}
        if PasteGroups==true && !receiving {return "等待另一台电脑开启多项发送"}
        return "多项已就绪"
    }
    var title:String {
        if !Send.isEmpty && !Receive.isEmpty { return "文件剪贴板 · 双向就绪" }
        if !Send.isEmpty { return "文件剪贴板 · 可发送" }
        if !Receive.isEmpty { return "文件剪贴板 · 可接收" }
        return Copy || Paste ? "文件剪贴板 · 等待另一台电脑开启" : "文件剪贴板"
    }
}
struct FilePanel:View, Equatable {
    // File actions consult the live store. Render only when their snapshot
    // changes, not when pointer ownership or another feature changes.
    let store:Store
    static func == (a:Self,b:Self)->Bool {
        a.settings==b.settings && a.store === b.store && a.peer.Id==b.peer.Id && a.peer.title==b.peer.title &&
        a.peer.SendFilesTrusted==b.peer.SendFilesTrusted && a.peer.SendGroupsTrusted==b.peer.SendGroupsTrusted &&
        a.d.Online==b.d.Online && a.d.deviceTitle==b.d.deviceTitle && a.d.InputSession==b.d.InputSession &&
        a.d.AutoReceive==b.d.AutoReceive && a.d.TransferFile==b.d.TransferFile && a.d.FileClipboard==b.d.FileClipboard &&
        a.d.FileDrag==b.d.FileDrag && a.d.RetryFile==b.d.RetryFile && a.d.FileMessage==b.d.FileMessage
    }
    let d:StateData
    let peer:Peer
    var settings=false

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
    private var groups:Bool { d.FileClipboard?.Groups==true }
    static func groupPaths(_ urls:[URL])->Data? {
        guard (1...128).contains(urls.count) else{return nil}
        var directory=false
        for url in urls {
            guard url.isFileURL, (url.host ?? "").isEmpty || url.host=="localhost",
                let flags=try? url.resourceValues(forKeys:[.isRegularFileKey,.isDirectoryKey,.isSymbolicLinkKey,.isAliasFileKey,.isPackageKey]),
                flags.isSymbolicLink != true, flags.isAliasFile != true, flags.isPackage != true,
                flags.isRegularFile==true || flags.isDirectory==true else {return nil}
            if flags.isDirectory==true{directory=true}
        }
        guard directory || urls.count>1 else {return nil}
        return try? JSONEncoder().encode(urls.map{$0.path})
    }

    private func sendGroup(_ urls:[URL])->Bool {
        guard groups, let selection=Self.groupPaths(urls) else {
            drop.notice=groups ? "请选择普通本地文件或文件夹，避开链接和应用包。":"请只拖入一个不超过 64 MiB 的普通文件。"
            return false
        }
        if peer.SendGroupsTrusted != true {
            let prompt=NSAlert()
            prompt.messageText="允许向 "+d.deviceTitle+" 批量发送副本？"
            prompt.informativeText="将复制所选的 "+String(urls.count)+" 项及文件夹内的子项目。批量发送许可只需确认一次，可在设备权限中撤销。"
            prompt.addButton(withTitle:"取消")
            prompt.addButton(withTitle:"允许并发送")
            guard prompt.runModal() == .alertSecondButtonReturn else {return false}
        }
        guard store.data?.Online==peer.Id, store.data?.TransferFile==nil else{return false}
        drop.notice=""
        store.send("offerGroup","",peer.Id,selection)
        return true
    }
    private func confirmDrop(_ urls:[URL]) -> Bool {
        guard let file=Self.localFile(urls) else {return sendGroup(urls)}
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
        dialog.title="发送副本给 "+d.deviceTitle
        dialog.prompt=peer.SendFilesTrusted==true ? "发送":"发送并记住"
        dialog.allowsMultipleSelection=groups
        dialog.canChooseDirectories=groups
        dialog.resolvesAliases=false
        dialog.message=groups ? "单文件最多 64 MiB。多选或文件夹合计最多 256 MiB、4096 项。跳过系统目录缓存，其他隐藏项或链接会停止整批发送。" : "仅复制一个普通文件（最多 64 MiB）。首次接收时需选择保存目录。"
        guard dialog.runModal() == .OK, let url=dialog.url, store.data?.Online==peer.Id else { return }
        if Self.localFile(dialog.urls) != nil {
            store.send("offerFile",url.path,peer.Id)
        } else { _=sendGroup(dialog.urls) }
    }
    private func save(_ file:FileStatus) {
        if (file.Entries ?? 0)>0 {
            let folder=NSOpenPanel()
            folder.title="接收来自 "+d.deviceTitle+" 的批量文件"
            folder.prompt="选择目录"
            folder.canChooseDirectories=true
            folder.canChooseFiles=false
            folder.canCreateDirectories=true
            folder.resolvesAliases=false
            folder.message="整批保存为一个文件夹，同名另存。以后仅此设备的批量发送自动保存到这里，可在设备权限中撤销。"
            guard folder.runModal() == .OK, let url=folder.url else{return}
            store.send("acceptFile",file.Token,peer.Id,Data(url.path.utf8))
            return
        }
        let dialog=NSSavePanel()
        dialog.title="接收来自 "+d.deviceTitle+" 的文件"
        dialog.nameFieldStringValue=file.Name
        dialog.message="以后来自此设备的文件自动保存到这个文件夹。同名另存，可在设备权限中撤销。"
        guard dialog.runModal() == .OK, let url=dialog.url else { return }
        store.send("acceptFile",file.Token,peer.Id,Data(url.path.utf8))
    }
    private func paste(_ item:FileReference) {
        if item.group {
            let folder=NSOpenPanel()
            folder.title="粘贴来自 "+d.deviceTitle+" 的多项或文件夹"
            folder.prompt="粘贴到这里"
            folder.canChooseDirectories=true
            folder.canChooseFiles=false
            folder.canCreateDirectories=true
            folder.resolvesAliases=false
            folder.message="保存为一个新文件夹，同名另存。不改变自动接收目录。"
            if folder.runModal() == .OK, let url=folder.url {
                store.send("pasteFile",item.Token,peer.Id,Data(url.path.utf8))
            }
            return
        }
        let dialog=NSSavePanel()
        dialog.title="粘贴来自 "+d.deviceTitle+" 的文件"
        dialog.nameFieldStringValue=item.Name
        dialog.message="本次选择不会更改自动接收目录。同名文件请另存。"
        guard dialog.runModal() == .OK, let url=dialog.url else { return }
        store.send("pasteFile",item.Token,peer.Id,Data(url.path.utf8))
    }
    @ViewBuilder private func groupControls(_ files:FileClipboardState)->some View {
        if files.GroupClipboard==true && (files.Copy || files.Paste) {
            HStack(spacing:16) {
                if files.Copy {
                    Toggle("发送多项和文件夹",isOn:Binding(get:{files.CopyGroups==true},set:{
                        store.send("groupClipboard",$0 ? "send":"stopSend",peer.Id)
                    }))
                }
                if files.Paste {
                    Toggle("接收多项和文件夹",isOn:Binding(get:{files.PasteGroups==true},set:{
                        store.send("groupClipboard",$0 ? "receive":"stopReceive",peer.Id)
                    }))
                }
            }
            if files.CopyGroups==true || files.PasteGroups==true {
                Text(files.groupStatus+"。仅在设备页粘贴，最多 256 MiB、4096 项。")
                    .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            }
            if files.Scanning==true,let token=files.SendGroup {
                HStack {
                    Text("正在核对所选项目…")
                    Button("取消"){store.send("cancelGroupScan","",token)}
                }
            }
        }
    }
    private func fileClipboard(_ files:FileClipboardState)->some View {
        VStack(alignment:.leading,spacing:6) {
            HStack {
                Label(files.title,systemImage:"doc.on.clipboard").font(.headline)
                Spacer()
                Picker("文件剪贴板方向",selection:Binding(get:{
                    (files.Copy ? 1:0)+(files.Paste ? 2:0)
                },set:{ store.send("fileClipboard",["off","send","receive","both"][$0],peer.Id) })) {
                    Text("关闭").tag(0)
                    Text("仅发送").tag(1)
                    Text("仅接收").tag(2)
                    Text("双向").tag(3)
                }.labelsHidden().fixedSize()
            }
            Text("粘贴前仅共享名称、项数和大小。")
                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            groupControls(files)
            if files.Paste {
                Toggle("允许 ⌘V 粘贴单文件到其他应用（实验）· 会替换本机剪贴板",isOn:Binding(
                    get:{files.Native==true},set:{store.send("systemPaste",$0 ? "on":"off",peer.Id)}))
                    .disabled(files.Native != true && !AXIsProcessTrusted())
                if !AXIsProcessTrusted() {
                    Text("系统粘贴只使用已有的辅助功能许可。仍可在设备页粘贴。").font(.caption).foregroundStyle(.secondary)
                } else if files.Native==true {
                    Text("开启后请重新复制文件。仅在文件可粘贴时检测 ⌘V。应用不支持时回桌面粘贴。")
                        .font(.caption).foregroundStyle(.secondary)
                }
            }
        }
    }
    @ViewBuilder private func clipboardActivity(_ files:FileClipboardState)->some View {
            if files.Scanning==true,let token=files.SendGroup {
                HStack {
                    Text("正在核对所选项目…")
                    Button("取消"){store.send("cancelGroupScan","",token)}
                }
            }
            if d.TransferFile==nil {
                if let item=files.Incoming {
                    HStack {
                        Text(item.detail).lineLimit(2).truncationMode(.middle)
                        Spacer()
                        Button(item.group ? "粘贴到文件夹…":"粘贴文件…") { paste(item) }.buttonStyle(.borderedProminent)
                    }
                } else if let item=files.Outgoing {
                    Text(item.Name+" · 等待 "+d.deviceTitle+" 粘贴").lineLimit(2).truncationMode(.middle)
                }
            }
    }
    @ViewBuilder private func dragControls(_ drag:FileDragState)->some View {
        VStack(alignment:.leading,spacing:6) {
            HStack {
                Label("跨屏拖文件 · 实验",systemImage:"arrow.up.right.and.arrow.down.left.rectangle").font(.headline)
                Spacer()
                if let active=drag.Incoming ?? drag.Outgoing {
                    Button("取消拖放"){store.send("dragCancel",active.File.Token,d.InputSession)}
                } else if let batch=drag.Batch,batch.Supported || drag.AtPointer==true {
                    let both=drag.Send && drag.AtPointer==true && batch.Send && batch.Receive
                    Button(both ? "停止双向拖放":"双向拖放文件和文件夹"){
                        store.send("dragBoth",both ? "off":"on",peer.Id)
                    }.disabled(!both && !batch.Supported)
                }
            }
            Text(drag.Status).font(.callout).foregroundStyle(.secondary)
            let pointer=drag.AtPointer==true
            if drag.Supported || drag.Send || pointer || !drag.Folder.isEmpty {
                HStack(spacing:15) {
                    Toggle("允许拖出",isOn:Binding(get:{drag.Send},set:{store.send("dragSend",$0 ? "on":"off",peer.Id)}))
                        .disabled(!drag.Supported && !drag.Send)
                    Toggle("在松手处接收",isOn:Binding(get:{pointer},
                        set:{store.send("dropAtPointer",$0 ? "on":"off",peer.Id)}))
                        .disabled(!drag.Supported && !pointer)
                }
                if !drag.Folder.isEmpty {
                    HStack {
                        Text("旧版接收仍开启。勾选「在松手处接收」即可切换。")
                        Button("停用旧版接收"){store.send("dragFolder","off",peer.Id)}
                    }.font(.callout)
                }
                if pointer && !AXIsProcessTrusted() {
                    Text("请在系统设置中允许 DualDesk 使用辅助功能，以识别落点。").foregroundStyle(.secondary)
                }
                if let batch=drag.Batch,(batch.Supported || batch.Send || batch.Receive),
                   (drag.Send || pointer) {
                    HStack(spacing:15) {
                        if drag.Send {
                            Toggle("拖出多项和文件夹",isOn:Binding(get:{batch.Send},
                                set:{store.send("dragSendGroups",$0 ? "on":"off",peer.Id)}))
                                .disabled(!batch.Supported && !batch.Send)
                        }
                        if pointer {
                            Toggle("接收拖来的多项和文件夹",isOn:Binding(get:{batch.Receive},
                                set:{store.send("dragReceiveGroups",$0 ? "on":"off",peer.Id)}))
                                .disabled(!batch.Supported && !batch.Receive)
                        }
                    }
                    if batch.Send || batch.Receive {
                        Text(batch.Status+"。含文件夹内全部项目，最多选 128 项，展开后 4096 项、256 MiB。")
                            .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                    }
                }
                Text("拖到另一台电脑的桌面或文件夹，松手复制。Esc 取消。单文件最多 64 MiB。")
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            }
        }
    }
    private func folderRow(_ settings:ReceiveFolders,group:Bool)->some View {
        let path=group ? settings.Group:settings.Single
        let kind=group ? "多项和文件夹":"单文件"
        return HStack(spacing:8) {
            Text(kind).frame(width:84,alignment:.leading)
            Text(path ?? "收到时询问")
                .lineLimit(1).truncationMode(.middle).foregroundStyle(.secondary)
                .help(path ?? "收到后再选择接收位置")
            Spacer(minLength:0)
            Button(path==nil ? "选择目录…":"更换…") {
                let dialog=NSOpenPanel()
                dialog.title="自动接收来自 "+d.deviceTitle+" 的"+kind
                dialog.prompt="选择目录"
                dialog.message="以后直接发送的"+kind+"将自动保存到这里。同名另存，不会自动打开。"
                dialog.canChooseDirectories=true
                dialog.canChooseFiles=false
                dialog.canCreateDirectories=true
                dialog.resolvesAliases=false
                guard dialog.runModal() == .OK, let url=dialog.url else{return}
                store.send(group ? "setGroupFolder":"setSingleFolder",settings.Token,peer.Id,Data(url.path.utf8))
            }.accessibilityLabel("选择"+kind+"自动接收目录")
            if path != nil {
                Button("停用") { store.send(group ? "clearGroupFolder":"clearSingleFolder",settings.Token,peer.Id) }
                    .help("下次接收时重新询问，已保存的文件保留")
                    .accessibilityLabel("停用"+kind+"自动接收")
            }
        }
    }
    private func transferPhase(_ phase:String)->String {
        switch phase {
        case "scan":return "正在核对"
        case "pack":return "正在准备副本"
        case "save":return "正在还原目录"
        case "pull":return "正在请求文件"
        case "wait":return "收到请求"
        case "offer":return "等待 "+d.deviceTitle+" 接收"
        case "send":return "发送中"
        default:return "接收中"
        }
    }
    var body:some View {
        VStack(alignment:.leading,spacing:8) {
            if settings {
                if let files=d.FileClipboard { fileClipboard(files); Divider() }
                if let drag=d.FileDrag { dragControls(drag) }
                if let settings=d.AutoReceive,d.TransferFile==nil {
                    Divider()
                    Label("自动接收",systemImage:"folder").font(.headline)
                    folderRow(settings,group:false)
                    if groups { folderRow(settings,group:true) }
                    Text("仅用于这台设备直接发送的文件。停用后，收到时重新询问。")
                        .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                    if !settings.Notice.isEmpty { Text(settings.Notice).foregroundStyle(.orange) }
                }
            } else {
                transfer
            }
        }.padding(12).background(.quaternary,in:RoundedRectangle(cornerRadius:10))
    }
    @ViewBuilder private var transfer:some View {
            if let files=d.FileClipboard { clipboardActivity(files) }
            if let drag=d.FileDrag,let active=drag.Incoming ?? drag.Outgoing {
                Button("取消拖放"){store.send("dragCancel",active.File.Token,d.InputSession)}
            }
            HStack {
                Label("文件传输",systemImage:"doc.on.doc").font(.headline)
                Spacer()
                if let f=d.TransferFile {
                    if f.Phase=="wait" { Button("保存到…") { save(f) }.buttonStyle(.borderedProminent) }
                    Button(f.Phase=="wait" ? "拒绝":"取消") { store.send("cancelFile",f.Token,peer.Id) }
                } else {
                    Button(groups ? "发送文件或文件夹…":"发送文件…") { choose() }
                }
            }
            if d.TransferFile==nil {
                Label(groups ? "拖到这里发送文件或文件夹":"拖入一个文件发送副本 · 最多 64 MiB",systemImage:"tray.and.arrow.down")
                    .frame(maxWidth:.infinity,minHeight:46)
                    .background(.blue.opacity(drop.highlighted ? 0.18:0.025),in:RoundedRectangle(cornerRadius:8))
                    .overlay(RoundedRectangle(cornerRadius:8).stroke(.secondary,style:StrokeStyle(lineWidth:1,dash:[5,4])))
                    .contentShape(Rectangle())
                    .dropDestination(for:URL.self) { urls,_ in confirmDrop(urls) }
                        isTargeted: { drop.highlighted=$0 }
                if !drop.notice.isEmpty { Text(drop.notice).foregroundStyle(.orange) }
            }
            if let f=d.TransferFile {
                let state=transferPhase(f.Phase)
                let detail=f.Entries.map { $0>0 ? " · "+String($0)+" 项" : "" } ?? ""
                Text(state+" · "+f.Name+detail).lineLimit(2).truncationMode(.middle)
                if f.Phase != "scan" {
                    Text(f.ProgressText ?? ByteCountFormatter.string(fromByteCount:Int64(f.Length),countStyle:.binary))
                        .font(.callout).monospacedDigit().foregroundStyle(.secondary)
                        .fixedSize(horizontal:false,vertical:true)
                }
                if f.Phase=="send" || f.Phase=="receive" {
                    ProgressView(value:Double(f.Length==0 ? 1:f.Offset),total:Double(max(f.Length,1)))
                        .accessibilityLabel("文件传输进度")
                }
            }
            if let retry=d.RetryFile,d.TransferFile==nil {
                Divider()
                Label("发送中断 · "+retry.Detail,systemImage:"arrow.clockwise")
                    .lineLimit(2).truncationMode(.middle)
                Text("先核对 "+peer.title+" 是否已保存。中断后 10 分钟内可从头重发，同名会另存。")
                    .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                HStack {
                    Button("重新发送") { store.send("retryFile",retry.Token,peer.Id) }
                    Button("忽略") { store.send("dismissRetry",retry.Token,peer.Id) }
                }
            } else if let message=d.FileMessage,!message.isEmpty { Text(message).foregroundStyle(.secondary) }
    }
}
