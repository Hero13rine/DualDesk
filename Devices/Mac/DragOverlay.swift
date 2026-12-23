import AppKit

extension DragArea {
    static func follow(_ screen:MonitorRect,_ point:DragPoint)->CGRect {
        let width=min(260,screen.W-16)
        let x=max(screen.X+8,min(point.X-20,screen.X+screen.W-width-8))
        let y=point.Y+77<=screen.Y+screen.H ? point.Y+29:point.Y-77
        return CGRect(x:x,y:y,width:width,height:48)
    }
}

// Quartz points, including negative origins, are converted only at the edge
// of AppKit. Neither the source surface nor the receiving guide takes focus.
@MainActor
final class FileDragPanel:NSPanel {
    override var canBecomeKey:Bool {false}
    override var canBecomeMain:Bool {false}
    static func frame(_ rect:CGRect)->CGRect {
        let top=NSScreen.screens.first?.frame.maxY ?? 0
        return CGRect(x:rect.minX,y:top-rect.maxY,width:rect.width,height:rect.height)
    }
    init(_ rect:CGRect,view:NSView,receiver:Bool) {
        super.init(contentRect:Self.frame(rect),styleMask:[.borderless,.nonactivatingPanel],backing:.buffered,defer:false)
        isReleasedWhenClosed=false
        isOpaque=false
        hidesOnDeactivate=false
        hasShadow=false
        level = .statusBar
        collectionBehavior=[.canJoinAllSpaces,.fullScreenAuxiliary,.stationary,.ignoresCycle]
        backgroundColor = .clear
        ignoresMouseEvents=receiver
        isMovable=false
        contentView=view
        setFrame(Self.frame(rect),display:true)
    }
}

@MainActor
enum DragDrawing {
    static let navy=NSColor(srgbRed:0.07,green:0.14,blue:0.23,alpha:0.97)
    static let blue=NSColor(srgbRed:0.30,green:0.74,blue:1.0,alpha:1)
    static let green=NSColor(srgbRed:0.28,green:0.92,blue:0.68,alpha:1)
    static func card(_ rect:CGRect,accent:NSColor) {
        let path=NSBezierPath(roundedRect:rect.insetBy(dx:1,dy:1),xRadius:15,yRadius:15)
        navy.setFill()
        path.fill()
        path.lineWidth=2
        accent.setStroke()
        path.stroke()
    }
    static func text(_ label:String,_ rect:CGRect,_ size:CGFloat,_ color:NSColor,bold:Bool=false) {
        let style=NSMutableParagraphStyle()
        style.lineBreakMode = .byTruncatingMiddle
        style.alignment = .center
        let font=NSFont.systemFont(ofSize:size,weight:bold ? .semibold:.regular)
        (label as NSString).draw(in:rect,withAttributes:[.font:font,.foregroundColor:color,.paragraphStyle:style])
    }
}

@MainActor
final class FileDragGuide:NSView {
    override var isFlipped:Bool {true}
    var screen:MonitorRect
    var view:DragView
    var folder:String
    let compact:Bool
    var hint:DropHint?
    init(_ screen:MonitorRect,_ view:DragView,_ folder:String,compact:Bool=false) {
        self.compact=compact
        self.screen=screen
        self.view=view
        self.folder=folder
        super.init(frame:CGRect(origin:.zero,size:compact ? DragArea.card(screen).rect.size:screen.rect.size))
    }
    required init?(coder:NSCoder){nil}
    override func draw(_ dirtyRect:NSRect) {
        NSColor.clear.setFill()
        dirtyRect.fill(using:.copy)
        let area=DragArea.card(screen).rect
        let card=compact ? bounds:area.offsetBy(dx:-CGFloat(screen.X),dy:-CGFloat(screen.Y))
        let ok=view.Confirmed && view.Ready && (hint==nil || hint?.path != nil)
        let color=ok ? DragDrawing.green:DragDrawing.blue
        if folder.isEmpty {
            DragDrawing.card(bounds,accent:color)
            let name=hint?.path.map{URL(fileURLWithPath:$0).lastPathComponent}
            let label=name.map{"复制到 "+$0} ?? (hint?.waiting==true ? "正在识别位置…" : "此处无法接收")
            DragDrawing.text(label,CGRect(x:9,y:5,width:bounds.width-18,height:20),14,color,bold:true)
            DragDrawing.text(view.Detail ?? view.File.detail,CGRect(x:9,y:25,width:bounds.width-18,height:18),12,.white)
            return
        }
        let hit=area.contains(view.Point.point)
        let label:String
        if view.Released {label="正在核对接收位置…"}
        else if ok {label=hint==nil ? "松开鼠标，复制到这里":"松开鼠标，复制到窗口中的文件夹"}
        else if let hint {
            label=hint.waiting ? "正在识别 Finder 位置…":hint.path==nil ? "移到 Finder 文件夹或这张卡片":"正在确认，请停留…"
        } else {label=hit ? "正在确认，请停留…":"拖到这里接收副本"}
        DragDrawing.card(card,accent:color)
        func line(_ y:CGFloat)->CGRect {CGRect(x:card.minX+14,y:card.minY+y,width:card.width-28,height:24)}
        DragDrawing.text(label,line(11),16,color,bold:true)
        var name=URL(fileURLWithPath:folder).lastPathComponent
        if let path=hint?.path,path.hasPrefix(folder+"/") {
            name+="  ›  "+path.dropFirst(folder.count+1).split(separator:"/").joined(separator:"  ›  ")
        }
        DragDrawing.text(name,line(40),15,.white,bold:true)
        DragDrawing.text((view.Detail ?? view.File.detail)+"   ·   Esc 取消",line(70),13,NSColor(white:0.88,alpha:1))
        if hint != nil {return}
        let p=CGPoint(x:view.Point.point.x-(compact ? area.minX:CGFloat(screen.X)),
                      y:view.Point.point.y-(compact ? area.minY:CGFloat(screen.Y)))
        let circle=NSBezierPath(ovalIn:CGRect(x:p.x-9,y:p.y-9,width:18,height:18))
        NSColor.black.setStroke()
        circle.lineWidth=5
        circle.stroke()
        color.setStroke()
        circle.lineWidth=3
        circle.stroke()
        color.setFill()
        NSBezierPath(ovalIn:CGRect(x:p.x-2,y:p.y-2,width:4,height:4)).fill()
    }
}

@MainActor
final class FileDragArrow:NSView {
    override var isFlipped:Bool {true}
    private var right=false,down=false,ready=false
    static func area(_ screen:MonitorRect,_ point:DragPoint)->CGRect {
        CGRect(x:point.X+(point.X+27<=screen.X+screen.W ? 3:-27),
               y:point.Y+(point.Y+27<=screen.Y+screen.H ? 3:-27),width:24,height:24)
    }
    func update(_ screen:MonitorRect,_ view:DragView,_ found:Bool) {
        let frame=Self.area(screen,view.Point)
        right=frame.minX>view.Point.point.x
        down=frame.minY>view.Point.point.y
        ready=found && view.Ready && view.Confirmed
        needsDisplay=true
    }
    override func draw(_ dirtyRect:NSRect) {
        NSColor.clear.setFill()
        dirtyRect.fill(using:.copy)
        func aim(_ x:CGFloat,_ y:CGFloat)->CGPoint {
            CGPoint(x:right ? x:bounds.width-x,y:down ? y:bounds.height-y)
        }
        let arrow=NSBezierPath()
        arrow.move(to:aim(2,2))
        for p in [aim(21,8),aim(13,11),aim(19,18),aim(17,20),aim(10,13),aim(8,21)]{arrow.line(to:p)}
        arrow.close()
        (ready ? DragDrawing.green:DragDrawing.blue).setFill()
        arrow.fill()
        arrow.lineWidth=1.5
        NSColor.black.setStroke()
        arrow.stroke()
    }
}

@MainActor
final class FileDragGate:NSView {
    weak var controller:DesktopFileDrag?
    let seam:DragSeam
    // nil until AppKit has delivered a validated file drag at this seam.
    var armed:Bool? {didSet{if oldValue != armed{needsDisplay=true}}}
    override var isFlipped:Bool {true}
    init(_ seam:DragSeam,owner:DesktopFileDrag) {
        self.seam=seam
        self.controller=owner
        super.init(frame:CGRect(origin:.zero,size:seam.Gate.rect.size))
        registerForDraggedTypes([.fileURL])
    }
    required init?(coder:NSCoder){nil}
    override func draw(_ dirtyRect:NSRect) {
        // A fully transparent pixel can miss native drag callbacks. Keep
        // the hit surface, including its corners, without painting a cue.
        NSColor.black.withAlphaComponent(1.0/255).setFill()
        bounds.fill(using:.copy)
        guard let armed else {return}
        (armed ? DragDrawing.green:DragDrawing.blue).withAlphaComponent(0.70).setFill()
        NSBezierPath(roundedRect:bounds.insetBy(dx:2,dy:2),xRadius:3,yRadius:3).fill()
    }
    override func draggingEntered(_ sender:NSDraggingInfo)->NSDragOperation {
        controller?.enter(self,sender)==true ? .copy:[]
    }
    override func draggingUpdated(_ sender:NSDraggingInfo)->NSDragOperation {
        controller?.over(self,sender)==true ? .copy:[]
    }
    override func wantsPeriodicDraggingUpdates()->Bool {true}
    override func draggingExited(_ sender:NSDraggingInfo?){controller?.leave(self)}
    override func prepareForDragOperation(_ sender:NSDraggingInfo)->Bool {
        controller?.prepare(self,sender)==true
    }
    override func performDragOperation(_ sender:NSDraggingInfo)->Bool {
        controller?.drop(self,sender)==true
    }
    override func draggingEnded(_ sender:NSDraggingInfo){controller?.leave(self)}
}

@MainActor
final class DragSourceHint:NSView {
    var title="" {didSet{if oldValue != title {needsDisplay=true}}}
    override func draw(_ dirtyRect:NSRect) {
        NSColor.clear.setFill()
        bounds.fill(using:.copy)
        DragDrawing.card(bounds,accent:DragDrawing.blue)
        DragDrawing.text(title,bounds.insetBy(dx:12,dy:16),15,.white,bold:true)
    }
}
