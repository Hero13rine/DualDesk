import AppKit
import ScreenCaptureKit
import ImageIO
import UniformTypeIdentifiers

struct MacFrameRequest: Decodable {
    let MacDemand, Token: String
}

// The helper sends one local credit after approval and again after consuming
// the previous JPEG. Never capture on discovery, pairing or reconnect.
final class MacPictureSource {
    private var task: Task<Void,Never>?
    private var token = ""
    private var filter: SCContentFilter?
    private var displayID: CGDirectDisplayID?

    func update(_ picture:PictureState?) {
        let next = picture.flatMap { $0.Sending == true && $0.Live ? $0.Token : nil } ?? ""
        guard next != token else {return}
        task?.cancel()
        filter=nil
        displayID=nil
        token=next
    }
    static func encode(_ image: CGImage) -> Data? {
        let data=NSMutableData()
        guard let writer=CGImageDestinationCreateWithData(data,UTType.jpeg.identifier as CFString,1,nil) else {return nil}
        CGImageDestinationAddImage(writer,image,[kCGImageDestinationLossyCompressionQuality:0.82] as CFDictionary)
        guard CGImageDestinationFinalize(writer) else {return nil}
        return data as Data
    }

    @MainActor func request(_ credit: MacFrameRequest, _ store: Store) {
        guard let picture=store.data?.Picture,picture.Live,picture.Sending==true,
              token==credit.Token,picture.Token==credit.Token else {return}
        task=Task { @MainActor [weak self,weak store] in
            guard let self,let store else {return}
            let screen=picture.Screen
            let start=ProcessInfo.processInfo.systemUptime
            func connected() -> Bool {
                !Task.isCancelled && token==credit.Token && !store.paused &&
                store.data?.Picture?.Token==credit.Token
            }
            func current() -> CGDirectDisplayID? {
                NSScreen.screens.compactMap { item -> CGDirectDisplayID? in
                    guard let id=item.deviceDescription[NSDeviceDescriptionKey("NSScreenNumber")] as? UInt32,
                          MonitorRect.current(id)==screen else {return nil}
                    return id
                }.first
            }
            do {
                guard CGPreflightScreenCaptureAccess() else {
                    store.edgeNotice="请在「设置 → 屏幕」检查 Mac 屏幕录制权限，再重新发起查看。"
                    throw CancellationError()
                }
                guard let id=current() else {throw CancellationError()}
                if filter==nil {
                    let content=try await SCShareableContent.excludingDesktopWindows(false,onScreenWindowsOnly:true)
                    guard connected(),let selected=content.displays.first(where:{$0.displayID==id}) else {throw CancellationError()}
                    filter=SCContentFilter(display:selected,excludingWindows:[])
                    displayID=id
                }
                guard let filter,displayID==id,current()==id,connected() else {throw CancellationError()}
                let config=SCStreamConfiguration()
                config.width=screen.W
                config.height=screen.H
                config.showsCursor=true
                let frame=try await SCScreenshotManager.captureImage(contentFilter:filter,configuration:config)
                guard connected(),frame.width==screen.W,frame.height==screen.H else {throw CancellationError()}
                let data=await Task.detached(priority:.userInitiated) { Self.encode(frame) }.value
                let remaining=0.05-(ProcessInfo.processInfo.systemUptime-start)
                if remaining>0 {try await Task.sleep(nanoseconds:UInt64(remaining*1e9))}
                guard connected(),current()==id,let data else {throw CancellationError()}
                store.send("macFrame",credit.MacDemand,credit.Token,data)
            } catch {
                if connected() {store.send("macFrame",credit.MacDemand,credit.Token)}
            }
        }
    }
}
