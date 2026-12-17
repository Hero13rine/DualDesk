import AppKit
import CryptoKit

@MainActor enum Setup {
  static func configure() -> Bool {
    NSApp.activate(ignoringOtherApps: true)
    let dialog = NSAlert()
    dialog.messageText = "连接两台电脑"
    dialog.informativeText = "填写两台电脑的局域网 IPv4 地址。仅允许指定的 Windows 设备回连。"
    let mac = NSTextField(frame: NSRect(x: 0, y: 0, width: 300, height: 24))
    let windows = NSTextField(frame: mac.frame)
    mac.placeholderString = "Mac 的局域网地址"
    windows.placeholderString = "Windows 的局域网地址"
    let stack = NSStackView(views: [mac, windows])
    stack.orientation = .vertical
    stack.frame = NSRect(x: 0, y: 0, width: 300, height: 60)
    stack.alignment = .leading
    mac.widthAnchor.constraint(equalToConstant: 300).isActive = true
    windows.widthAnchor.constraint(equalToConstant: 300).isActive = true
    dialog.accessoryView = stack
    dialog.addButton(withTitle: "保存")
    dialog.addButton(withTitle: "退出")
    while dialog.runModal() == .alertFirstButtonReturn {
      let network = DeskProfile.Network(
        mac: mac.stringValue.trimmingCharacters(in: .whitespaces),
        windows: windows.stringValue.trimmingCharacters(in: .whitespaces))
      guard network.valid else {
        dialog.informativeText = "请填写两个不同的局域网 IPv4 地址。"
        continue
      }
      do {
        _ = try Bridge.key()
        try JSONEncoder().encode(network).write(to: DeskProfile.file, options: .atomic)
        return true
      } catch { dialog.informativeText = "无法保存本机设置，请检查用户目录权限。" }
    }
    return false
  }
  static func export(_ model: Monitor) {
    let panel = NSSavePanel()
    panel.nameFieldStringValue = "DualDesk.pair"
    panel.message = "将此文件与 Windows 应用放在同一目录，仅包含 Mac 地址和公钥。"
    NSApp.activate(ignoringOtherApps: true)
    guard panel.runModal() == .OK, let url = panel.url else { return }
    do {
      try Bridge.pairing(DeskProfile.mac).write(to: url, options: .atomic)
      model.message = "已导出配对文件，请核对 Windows 显示的指纹。"
    } catch { model.message = "配对文件未保存" }
  }
  static var fingerprint: String {
    guard let pub = try? Bridge.key().publicKey.derRepresentation else { return "不可用" }
    return SHA256.hash(data: pub).prefix(8).map { String(format: "%02X", $0) }.joined()
  }
}
