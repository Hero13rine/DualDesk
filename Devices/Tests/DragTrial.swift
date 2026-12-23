import AppKit
import SwiftUI

@MainActor
enum DragTrial {
    static let from=MonitorRect(Key:"local",X:-1280,Y:-100,W:1280,H:720)
    static let to=MonitorRect(Key:"other",X:200,Y:-400,W:1920,H:1080)
    static let entry=DragSeam(From:from,To:to,Edge:"right",Gate:DragArea(X:-10,Y:-96,W:10,H:712),First:-394,Last:673)
    static func capture() throws {
        var sent=[String]()
        let file=DragChoice(paths:["/demo"],batch:false)
        let start=CGPoint(x:-1,y:260)
        let back=CGPoint(x:-1279,y:260)
        func open(_ accepted:Bool=true)->DragCapture {
            sent.removeAll()
            let g=FileDragGesture(seam:entry,location:start,session:"shared",choice:file,
                send:{action,_,_,_ in sent.append(action)})!
            let capture=DragCapture(g,10)
            g.begin()
            if accepted {
                let ref=FileReference(Token:g.token,Name:"file",Length:5)
                let ready=DragView(File:ref,Point:g.point,Step:g.step,Released:false,Ready:true,Confirmed:true)
                capture.observe(ready,permitted:true,DragContact(10.06,true))
            }
            return capture
        }
        let repeated=open()
        repeated.gesture.begin()
        repeated.cancel(DragContact(10.1,false))
        repeated.gesture.begin()
        guard sent==["dragStart","dragCancel"] else {
            print("FAIL reentrant native callback started the same gesture twice")
            throw CocoaError(.coderInvalidValue)
        }
        let pending=FileDragGesture(seam:entry,location:start,session:"shared",choice:file,
            send:{action,_,_,_ in sent.append(action)})!
        pending.cancel()
        pending.begin()
        precondition(sent==["dragStart","dragCancel"])
        print("PASS Mac repeated start ignored and cancel before native capture sends no command")
        let pendingMotion=open()
        let target=CGPoint(x:-720,y:321)
        precondition(pendingMotion.move(CGPoint(x:-721,y:321),DragContact(10.10,true)))
        let g=pendingMotion.gesture
        let approved=DragView(File:FileReference(Token:g.token,Name:"file",Length:5),Point:g.point,
            Step:g.step,Released:false,Ready:true,Confirmed:true)
        pendingMotion.observe(approved,permitted:true,DragContact(10.105,true))
        precondition(pendingMotion.ready && pendingMotion.move(target,DragContact(10.108,true)))
        pendingMotion.observe(approved,permitted:true,DragContact(10.109,true))
        precondition(!pendingMotion.ready && !pendingMotion.drop(CGPoint(x:-721,y:321),choice:file,DragContact(10.11,false)) &&
            sent==["dragStart","dragMove","dragCancel"])
        print("PASS Mac queued point immediately disarms an earlier hint even on a repeated acknowledgment")
        let immediate=open(false)
        immediate.gesture.finishAtPointer=true
        precondition(immediate.move(target,DragContact(10.01,true)))
        precondition(immediate.drop(target,choice:file,DragContact(10.012,false)) &&
            immediate.gesture.point==entry.project(target) && sent==["dragStart","dragRelease"])
        print("PASS Mac pointer release before final motion tick uses exact point")
        let sampled=open()
        sampled.tick(DragContact(10.016,true),location:target)
        sampled.tick(DragContact(10.032,true),location:target)
        sampled.tick(DragContact(10.05,false),location:back)
        precondition(sampled.gesture.point==entry.project(target) && sent==["dragStart","dragMove"])
        print("PASS Mac samples a held drag between callbacks without releasing on a timer")
        let rapid=open()
        // The last event of a burst can be the last native update until drop.
        let last=CGPoint(x:-643,y:261)
        for x in -800 ... -644 {
            precondition(rapid.move(CGPoint(x:x,y:261),DragContact(10.206,true)))
        }
        precondition(rapid.move(last,DragContact(10.208,true)))
        rapid.tick(DragContact(10.240,true))
        guard rapid.gesture.point==entry.project(last),rapid.gesture.step==3 else {
            print("FAIL last native position lost when pointer stops inside throttle interval")
            throw CocoaError(.coderInvalidValue)
        }
        precondition(!rapid.move(back,DragContact(10.243,true)) && rapid.shielding)
        precondition(sent==["dragStart","dragMove","dragMove","dragPulse","dragCancel"])
        print("PASS Mac burst of 158 events preserves the last position, coalesces moves and cancels immediate return")
        let backtrack=open()
        guard !backtrack.move(back,DragContact(10.1,true)),!backtrack.tracking,backtrack.shielding,backtrack.returnHome else {
            print("FAIL return removed protection before physical release")
            throw CocoaError(.coderInvalidValue)
        }
        backtrack.tick(DragContact(10.6,true))
        precondition(backtrack.shielding && !backtrack.drop(start,choice:file,DragContact(10.7,false)))
        backtrack.tick(DragContact(10.7,false))
        precondition(!backtrack.shielding && sent==["dragStart","dragCancel"])
        print("PASS Mac backtrack requests pointer return, shields until button-up and rejects a late native drop")
        for reason in 0...6 {
            let source=open(reason != 0)
            let at=DragContact(11.2,true)
            switch reason {
            case 0:source.tick(at)
            case 1:source.tick(DragContact(10.2,true,false))
            case 2:source.observe(nil,permitted:true,at)
            case 3:source.observe(nil,permitted:false,at)
            case 4:source.tick(DragContact(70,true))
            case 5:source.cancel(at)
            default:precondition(!source.prepare(start,at))
            }
            precondition(source.shielding && !source.tracking && !source.returnHome)
            source.cancel(DragContact(71,true))
            source.tick(DragContact(reason==4 ? 75.1:16.3,true))
            precondition(!source.shielding && sent==["dragStart","dragCancel"])
        }
        let lock=open()
        lock.tick(DragContact(10.3,true,desktop:false))
        precondition(!lock.shielding && !lock.tracking)
        let secured=open()
        secured.cancel(DragContact(10.1,true))
        secured.tick(DragContact(10.2,true,desktop:false))
        precondition(!secured.shielding)
        print("PASS Mac source timeout, focus loss, revocation, disconnect, deadline, leave, invalid target, lock and shield timeout")
        let ok=open()
        let anchor=ok.gesture.anchor
        ok.tick(DragContact(10.2,true))
        ok.tick(DragContact(10.3,false))
        precondition(ok.prepare(anchor,DragContact(10.42,false)))
        precondition(ok.drop(anchor,choice:file,DragContact(10.43,false)))
        precondition(!ok.drop(anchor,choice:file,DragContact(10.44,false)) && ok.returnHome && !ok.shielding &&
            sent==["dragStart","dragPulse","dragRelease"])
        for sample in [DragContact(10.56,false),DragContact(10.34,true),DragContact(10.35,false,false)] {
            let expired=open()
            expired.tick(DragContact(10.3,false))
            precondition(!expired.drop(anchor,choice:file,sample) && sent==["dragStart","dragCancel"])
        }
        let early=open(false)
        precondition(!early.drop(anchor,choice:file,DragContact(10.02,false)) && sent==["dragStart","dragCancel"])
        print("PASS Mac one native release within grace, late release, new press, lost focus and premature drop rejected")
    }
    static func coverage() throws {
        let controller=DesktopFileDrag(edge:EdgeControl()){_,_,_,_ in}
        for edge in ["left","right","top","bottom"] {
            let vertical=edge=="left" || edge=="right"
            let rect=vertical ? DragArea(X:edge=="right" ? -10:-1280,Y:-96,W:10,H:712) :
                                DragArea(X:-1276,Y:edge=="bottom" ? 610:-100,W:1272,H:10)
            let route=DragSeam(From:from,To:to,Edge:edge,Gate:rect,First:0,Last:480)
            let sign:CGFloat=edge=="right" || edge=="bottom" ? 1:-1
            let pin=vertical ? CGPoint(x:sign>0 ? -1:-1280,y:220):CGPoint(x:-575,y:sign>0 ? 619:-100)
            let delta=vertical ? CGPoint(x:sign*120,y:7):CGPoint(x:7,y:sign*120)
            var lead=DragLead()
            lead.sample(pin,delta,routes:[route])
            precondition(lead.offset(for:route) == .zero)
            for _ in 0..<3 {lead.sample(pin,delta,routes:[route])}
            var track=PinnedDrag(pin:pin,seam:route,position:route.anchor(pin)!)
            let start=route.project(track.position)!
            track.advance(lead.offset(for:route))
            let fast=route.project(track.position)!
            precondition(abs((vertical ? fast.X-start.X:fast.Y-start.Y)-Int(sign)*360)<=1)
            precondition(vertical ? fast.Y==start.Y:fast.X==start.X)
            for _ in 0..<30 {track.advance(delta)}
            precondition(track.pin==pin && route.project(track.position) != nil)
            track.advance(CGPoint(x:-50*delta.x,y:-50*delta.y))
            precondition(route.project(track.position)==nil)
            lead.sample(CGPoint(x:-500,y:200),delta,routes:[route])
            precondition(lead.offset(for:route) == .zero)
            let gate=FileDragGate(route,owner:controller)
            let image=NSBitmapImageRep(bitmapDataPlanes:nil,pixelsWide:rect.W,pixelsHigh:rect.H,
                bitsPerSample:8,samplesPerPixel:4,hasAlpha:true,isPlanar:false,
                colorSpaceName:.deviceRGB,bytesPerRow:0,bitsPerPixel:0)!
            let context=NSGraphicsContext(bitmapImageRep:image)!
            func render()->NSColor {
                NSGraphicsContext.saveGraphicsState()
                NSGraphicsContext.current=context
                gate.draw(gate.bounds)
                NSGraphicsContext.restoreGraphicsState()
                return image.colorAt(x:rect.W/2,y:rect.H/2)!
            }
            let idle=render()
            precondition(idle.alphaComponent>0 && idle.alphaComponent<0.01)
            gate.armed=false
            let waiting=render()
            precondition(waiting.alphaComponent>0.6 && waiting.blueComponent>waiting.greenComponent)
            gate.armed=true
            let ready=render()
            precondition(ready.alphaComponent>0.6 && ready.greenComponent>ready.blueComponent)
            gate.armed=nil
            precondition(render().alphaComponent==idle.alphaComponent)
            var open=0,transparent=0
            for y in 0..<rect.H {
                for x in 0..<rect.W where route.atEdge(CGPoint(x:rect.X+x,y:rect.Y+y)) {
                    open+=1
                    if image.colorAt(x:x,y:y)!.alphaComponent==0 {transparent+=1}
                }
            }
            guard open==2*max(rect.W,rect.H),transparent==0 else {
                print("FAIL entry band \(edge) transparent=\(transparent) of \(open)")
                throw CocoaError(.coderInvalidValue)
            }
        }
        print("PASS Mac seam stays quiet until file validation, blue then green and quiet on cancellation")
        print("PASS Mac native file gates cover the two active edge columns or rows on all four sides")
    }
    static func run() throws {
        let edge=EdgeControl()
        var wakes=0
        edge.replayFileRoutes([entry])
        edge.onFileDrag={ wakes+=1 }
        func mouse(_ type:CGEventType,_ x:Int) {
            let event=CGEvent(mouseEventSource:nil,mouseType:type,mouseCursorPosition:CGPoint(x:x,y:100),mouseButton:.left)!
            precondition(!edge.replay(type,event,display:from.rect,remote:to.rect.size))
        }
        mouse(.leftMouseDown,-100)
        mouse(.leftMouseDragged,-98)
        mouse(.leftMouseUp,-98)
        mouse(.leftMouseDown,-1)
        mouse(.leftMouseUp,-1)
        precondition(wakes==0)
        mouse(.leftMouseDown,-100)
        mouse(.leftMouseDragged,-90)
        mouse(.leftMouseDragged,-1)
        mouse(.leftMouseUp,-1)
        precondition(wakes==1)
        mouse(.leftMouseDown,-4)
        mouse(.leftMouseDragged,-1)
        mouse(.leftMouseUp,-1)
        precondition(wakes==2)
        edge.replayFileRoutes([])
        mouse(.leftMouseDown,-100)
        mouse(.leftMouseDragged,-1)
        mouse(.leftMouseUp,-1)
        precondition(wakes==2)
        print("PASS Mac clicks and jitter stay idle, fast and near-edge drags wake once with a route")
        try coverage()
        try capture()
        let root=FileManager.default.temporaryDirectory.appendingPathComponent("DualDeskDrag-"+UUID().uuidString,isDirectory:true)
        try FileManager.default.createDirectory(at:root,withIntermediateDirectories:false)
        defer{try? FileManager.default.removeItem(at:root)}
        try FinderDropTrial.run(root)
        let item=root.appendingPathComponent("拖放 01.txt")
        try Data("test".utf8).write(to:item)
        let board=NSPasteboard(name:NSPasteboard.Name("DualDeskTrial-"+UUID().uuidString))
        defer{board.releaseGlobally()}
        board.clearContents()
        precondition(board.writeObjects([item as NSURL]))
        let single=DragChoice(paths:[item.path],batch:false)
        func read(_ groups:Bool=false)->DragChoice? {DesktopFileDrag.read(board,[.copy,.move],groups:groups)}
        precondition(read()==single && read(true)==single)
        precondition(DesktopFileDrag.read(board,.move,groups:true)==nil)
        board.clearContents()
        let folder=root.appendingPathComponent("目录",isDirectory:true)
        try FileManager.default.createDirectory(at:folder,withIntermediateDirectories:false)
        precondition(board.writeObjects([item as NSURL,folder as NSURL]))
        let many=DragChoice(paths:[item.path,folder.path],batch:true)
        precondition(read()==nil && read(true)==many)
        board.clearContents()
        precondition(board.writeObjects([folder as NSURL]))
        precondition(read()==nil && read(true)==DragChoice(paths:[folder.path],batch:true))
        board.clearContents()
        precondition(board.writeObjects([item as NSURL,item as NSURL]) && read(true)==nil)
        board.clearContents()
        board.setString("test",forType:.string)
        precondition(read(true)==nil)
        board.clearContents()
        let privateItem=NSPasteboardItem()
        privateItem.setString(item.absoluteString,forType:.fileURL)
        privateItem.setString("",forType:.init("org.nspasteboard.ConcealedType"))
        precondition(board.writeObjects([privateItem]) && read(true)==nil)
        print("PASS drag source accepts a single copy URL, rejects move-only, mixed items and text on a named board")
        var sent=[(String,String,String,Data?)]()
        let start=CGPoint(x:-5,y:260)
        func open(_ choice:DragChoice?=nil)->FileDragGesture {
            let gesture=FileDragGesture(seam:entry,location:start,session:"shared",choice:choice ?? single,
                send:{sent.append(($0,$1,$2,$3))})!
            gesture.begin()
            return gesture
        }
        precondition(entry.anchor(CGPoint(x:-5,y:-99))==nil && entry.project(CGPoint(x:-1278,y:40))==nil)
        precondition(entry.atEdge(CGPoint(x:-1,y:260)) && !entry.atEdge(start))
        let gesture=open()
        precondition(gesture.anchor.x == -1264 && gesture.point.Screen=="other" && gesture.point.X==224)
        let initial=try JSONDecoder().decode(DragPoint.self,from:sent[0].3!)
        precondition(initial.Path==item.path && sent[0].0=="dragStart")
        let source=FileReference(Token:gesture.token,Name:item.lastPathComponent,Length:4)
        let stale=DragView(File:source,Point:gesture.point,Step:1,Released:false,Ready:true,Confirmed:false)
        gesture.update(stale)
        precondition(gesture.ready)
        let mid=CGPoint(x:-640,y:260)
        precondition(gesture.move(mid) && gesture.move(mid))
        gesture.update(stale)
        precondition(gesture.step==2 && !gesture.ready && gesture.point.X==1160 && gesture.point.Y==140)
        let active=DragView(File:source,Point:gesture.point,Step:2,Released:false,Ready:true,Confirmed:false)
        gesture.update(active)
        gesture.pulse()
        precondition(gesture.drop(mid,choice:single) && !gesture.drop(mid,choice:single))
        gesture.cancel()
        precondition(sent.map{$0.0}==["dragStart","dragMove","dragPulse","dragRelease"])
        precondition(sent.allSatisfy{$0.1==gesture.token && $0.2=="shared"})
        let move=try JSONDecoder().decode(DragPoint.self,from:sent[1].3!)
        precondition(move.Path==nil)
        let again=open()
        again.update(active)
        precondition(!again.drop(mid,choice:single) && sent.last?.0=="dragCancel")
        let back=open()
        precondition(!back.move(CGPoint(x:-1279,y:80)))
        back.cancel()
        precondition(sent.last?.0=="dragCancel")
        let group=open(many)
        let startGroup=try JSONDecoder().decode(DragPoint.self,from:sent.last!.3!)
        precondition(startGroup.Paths==many.paths && startGroup.Path==nil)
        group.update(DragView(File:FileReference(Token:group.token,Name:"示例",Length:30,Entries:2),
            Point:group.point,Step:1,Released:false,Ready:true,Confirmed:true))
        precondition(group.ready && !group.drop(group.anchor,choice:single) && sent.last?.0=="dragCancel")
        print("PASS Mac batch opt-in, single folder, duplicate selection and change at release")
        print("PASS Mac virtual seam, stale hover, redundant motion, one release, cancel and return without pointer injection")
    }
    static func render(_ window:NSWindow,_ store:Store,_ input:StateData,_ peer:Peer) throws {
        func save(_ panel:NSView,_ name:String) throws {
            window.contentView=panel
            if let guide=panel as? FileDragGuide {
                let expected=guide.folder.isEmpty ? DragArea.follow(guide.screen,guide.view.Point).size : guide.compact ? DragArea.card(guide.screen).rect.size:guide.screen.rect.size
                window.setContentSize(expected)
                precondition(guide.bounds.size==expected)
            } else {window.setContentSize(panel.fittingSize)}
            RunLoop.current.run(until:Date().addingTimeInterval(0.12))
            let image=panel.bitmapImageRepForCachingDisplay(in:panel.bounds)!
            panel.cacheDisplay(in:panel.bounds,to:image)
            try image.representation(using:.png,properties:[:])!.write(to:URL(fileURLWithPath:"build/file-drag-"+name+".png"))
        }
        var state=input
        let path="/Demo/收到的资料"
        state.FileDrag=FileDragState(Supported:true,Send:true,Folder:"",CanStart:true,RemoteSend:true,
            RemoteReceive:true,Routes:[entry],Status:"可双向拖放",Direct:true,
            Batch:DragBatch(Supported:true,Send:true,Receive:true,Ready:true,Receiving:true,Scanning:false,
                            Status:"多项和文件夹已就绪"),AtPointer:true,RemotePointer:true)
        var standby=state
        standby.Shared=true
        standby.InputSession="standby"
        let edge=EdgeControl()
        let observer=DesktopFileDrag(edge:edge){_,_,_,_ in preconditionFailure()}
        if NSEvent.pressedMouseButtons==0 {
            observer.update(standby)
            precondition(!observer.polling)
            edge.onFileDrag?()
            RunLoop.main.run(until:Date().addingTimeInterval(0.08))
            if NSEvent.pressedMouseButtons==0 {precondition(!observer.polling)}
            observer.stop()
            precondition(!observer.polling)
            print("PASS Mac idle drag timer stays off and stops after a press")
        }
        let panel=NSHostingView(rootView:FilePanel(store:store,d:state,peer:peer,settings:true).frame(width:460).padding()
            .background(Color(nsColor:.windowBackgroundColor)))
        try save(panel,"panel")
        let screen=MonitorRect(Key:"panel",X:-640,Y:-300,W:640,H:300)
        let view=DragView(File:FileReference(Token:"sample",Name:"设计资料",Length:1048651,Entries:42),
            Point:DragPoint(Screen:screen.Key,X:-183,Y:-126),Step:2,Released:false,Ready:true,Confirmed:true)
        precondition(DragArea.card(screen).rect.contains(view.Point.point))
        let guide=FileDragGuide(screen,view,path)
        try save(guide,"guide")
        let over=DragView(File:view.File,Point:DragPoint(Screen:screen.Key,X:-610,Y:-245),
                          Step:3,Released:false,Ready:true,Confirmed:true,Detail:"设计资料 · 共 42 项 · 1 MiB")
        let direct=FileDragGuide(screen,over,path,compact:true)
        direct.hint=DropHint(waiting:false,path:path+"/美术稿")
        try save(direct,"direct")
        direct.hint=DropHint(waiting:false,path:nil)
        try save(direct,"unavailable")
        let follow=FileDragGuide(screen,over,"",compact:true)
        follow.hint=DropHint(waiting:false,path:path+"/美术稿")
        follow.setFrameSize(DragArea.follow(screen,over.Point).size)
        try save(follow,"pointer")
        print("PASS offscreen Mac file drag permissions, receiver card and focus marker")
    }
}
