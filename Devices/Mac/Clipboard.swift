import AppKit
import ImageIO

struct Incoming: Decodable {
    let Direction, Session: String
    let Data: Foundation.Data
}

// The general pasteboard is only consulted during a negotiated session.
final class PasteboardBridge {
    private let board: NSPasteboard
    private var baseline = 0
    private var incomingBaseline: Int?
    private var sessions: [String:String] = [:]
    private var timer: Timer?
    var discard: ((String) -> Void)?
    var publish: ((String, String, Data?) -> Void)?

    let application:ApplicationPaste
    init(_ board:NSPasteboard = .general,owner:ApplicationPaste?=nil) {
        self.board=board
        application=owner ?? ApplicationPaste(board)
        application.installed={ [weak self] count in
            guard let self else {return}
            if self.incomingBaseline==self.baseline {self.incomingBaseline=count}
            self.baseline=count
        }
    }
    func update(_ next:[String:String],device:String="",files:FileClipboardState?=nil) {
        application.update(device,files)
        guard sessions != next else { return }
        timer?.invalidate()
        timer = nil
        sessions = next
        guard !next.isEmpty else { return }
        baseline = board.changeCount
        if next.keys.contains(where: { $0.hasPrefix("发送") }) || next["接收文件"] != nil {
            timer = Timer.scheduledTimer(withTimeInterval:0.25,repeats:true) { [weak self] _ in self?.poll() }
        }
    }
    private func png(_ data: Data) -> Data? {
        guard data.count <= 16777216, let source = CGImageSourceCreateWithData(data as CFData,nil),
              let properties = CGImageSourceCopyPropertiesAtIndex(source,0,nil) as? [CFString:Any],
              let width = properties[kCGImagePropertyPixelWidth] as? Int,
              let height = properties[kCGImagePropertyPixelHeight] as? Int,
              (1...8192).contains(width), (1...8192).contains(height), width*height <= 16777216,
              let image = CGImageSourceCreateImageAtIndex(source,0,nil),
              let result = NSBitmapImageRep(cgImage:image).representation(using:.png,properties:[:]),
              result.count <= 4194304 else { return nil }
        return result
    }
    func poll() {
        guard !application.installing else {return}
        let count = board.changeCount
        guard !sessions.isEmpty, baseline != count else { return }
        baseline = count
        guard sessions.keys.contains(where: { $0.hasPrefix("发送") }) else {
            if let token=sessions["接收文件"] { discard?(token) }
            return
        }
        // A clipboard entry often contains private editor metadata alongside
        // a portable representation. Never load the opaque representations.
        guard let types=board.types, !types.contains(where: Self.excluded),
              let items=board.pasteboardItems, (1...128).contains(items.count),
              !items.contains(where: { $0.types.contains(where:Self.excluded) }) else {
            publish?("","",nil); return
        }
        if types.contains(.fileURL) {
            guard let token=sessions["发送文件"], items.count==1 || sessions["发送多项"] != nil else {
                publish?("","",nil); return
            }
            let urls=items.compactMap { item in
                item.string(forType:.fileURL).flatMap {URL(string:$0)}
            }
            guard urls.count==items.count else {publish?("","",nil);return}
            if let file=FilePanel.localFile(urls) {
                if board.changeCount==count { publish?("发送文件",token,Data(file.path.utf8)) }
            } else if let key=sessions["发送多项"],let selection=FilePanel.groupPaths(urls) {
                if board.changeCount==count { publish?("发送多项",key,selection) }
            } else { publish?("","",nil) }
            return
        }
        guard items.count==1 else {publish?("","",nil);return}
        guard !types.contains(where: { ["nsfilenamespboardtype","com.apple.finder.node"].contains($0.rawValue.lowercased()) })
            else { publish?("","",nil); return }
        let images: [NSPasteboard.PasteboardType] = [.png,.tiff,.init("public.jpeg"),.init("public.heic"),
            .init("public.webp"),.init("org.webmproject.webp"),.init("com.compuserve.gif"),.init("com.microsoft.bmp")]
        let candidates = images.filter(types.contains)
        if let session = sessions["发送图片"] {
            for type in candidates {
                guard let raw = board.data(forType:type), let payload = png(raw) else { continue }
                if board.changeCount == count { publish?("发送图片",session,payload) }
                return
            }
        }
        let textTypes: [NSPasteboard.PasteboardType] = [.string,.init("public.utf16-external-plain-text"),
            .init("public.utf16-plain-text"),.init("public.plain-text"),.URL]
        let texts = textTypes.filter(types.contains)
        if let session = sessions["发送文本"] {
            for type in texts {
                guard let text = board.string(forType:type), !text.isEmpty,
                      !text.utf8.contains(0), text.utf8.count <= 262144,
                      !text.lowercased().hasPrefix("file:") || type != .URL else { continue }
                if board.changeCount == count { publish?("发送文本",session,Data(text.utf8)) }
                return
            }
        }
        guard board.changeCount == count else { return }
        let missing = !candidates.isEmpty && sessions["发送图片"] == nil ? "发送图片" :
            !texts.isEmpty && sessions["发送文本"] == nil ? "发送文本" : ""
        publish?(missing,"",nil)
    }
    static func excluded(_ type:NSPasteboard.PasteboardType) -> Bool {
        let name = type.rawValue.lowercased()
        return ["org.nspasteboard.concealedtype","org.nspasteboard.transienttype","org.nspasteboard.autogeneratedtype",
                "com.agilebits.onepassword","de.petermaurer.transientpasteboardtype","com.typeit4me.clipping",
                "nsfilespromisepboardtype","com.apple.filepromise"].contains(name)
            || name.hasPrefix("com.apple.pasteboard.promised") || name.contains("nsfilepromise")
            || name.contains("password") || name.contains("sensitive") || name.contains("confidential")
            || name.contains("concealed") || name.contains("file-promise")
    }
    func receive(_ item: Incoming) {
        guard sessions[item.Direction] == item.Session else { return }
        // The empty frame precedes the payload on the same ordered local pipe.
        if item.Data.isEmpty { incomingBaseline = board.changeCount; return }
        let expected = incomingBaseline
        incomingBaseline = nil
        if item.Direction=="接收文件" || item.Direction=="接收多项" {
            if expected != board.changeCount || baseline != board.changeCount { poll() }
            else if item.Direction=="接收文件" { application.offer(baseline) }
            return
        }
        guard expected == board.changeCount else { return }
        if board.changeCount != baseline {
            if sessions.keys.contains(where: { $0.hasPrefix("发送") }) { poll(); return }
            baseline = board.changeCount
        }
        let result = NSPasteboardItem()
        if item.Direction == "接收文本", item.Data.count <= 262144,
           let text = String(data:item.Data,encoding:.utf8), !text.utf8.contains(0) {
            result.setString(text,forType:.string)
        } else if item.Direction == "接收图片", let image = png(item.Data) {
            result.setData(image,forType:.png)
        } else { publish?("","",nil); return }
        guard board.changeCount == baseline else { return }
        board.clearContents()
        if !board.writeObjects([result]) { publish?("","",nil) }
        baseline = board.changeCount
    }
}
