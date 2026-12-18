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
    var publish: ((String, String, Data?) -> Void)?

    init(_ board: NSPasteboard = .general) { self.board = board }
    func update(_ next: [String:String]) {
        guard sessions != next else { return }
        timer?.invalidate()
        timer = nil
        sessions = next
        guard !next.isEmpty else { return }
        baseline = board.changeCount
        if next.keys.contains(where: { $0.hasPrefix("发送") }) {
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
        let count = board.changeCount
        guard !sessions.isEmpty, baseline != count else { return }
        baseline = count
        let allowed: Set<NSPasteboard.PasteboardType> = [.string,.png,.tiff,.html,.rtf,
            .init("NSStringPboardType"),.init("Apple PNG pasteboard type"),.init("NeXT TIFF v4.0 pasteboard type"),.init("NSTIFFPboardType"),.init("public.utf16-external-plain-text")]
        guard let types = board.types, !types.isEmpty, Set(types).isSubset(of:allowed),
              board.pasteboardItems?.count == 1 else { publish?("","",nil); return }
        let image = types.contains(.png) || types.contains(.tiff)
        let direction = image ? "发送图片" : "发送文本"
        guard let session = sessions[direction] else { publish?("","",nil); return }
        var payload: Data?
        if image {
            if let raw = board.data(forType:types.contains(.png) ? .png : .tiff) { payload = png(raw) }
        } else if let text = board.string(forType:.string), !text.isEmpty,
                  !text.utf8.contains(0), text.utf8.count <= 262144 {
            payload = Data(text.utf8)
        }
        guard board.changeCount == count else { return }
        publish?(direction,session,payload)
    }
    func receive(_ item: Incoming) {
        guard sessions[item.Direction] == item.Session else { return }
        // The empty frame precedes the payload on the same ordered local pipe.
        if item.Data.isEmpty { incomingBaseline = board.changeCount; return }
        let expected = incomingBaseline
        incomingBaseline = nil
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
