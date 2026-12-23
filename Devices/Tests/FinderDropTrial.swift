import AppKit

@MainActor
enum FinderDropTrial {
    static func run(_ base:URL) throws {
        let manager=FileManager.default
        let root=FinderDrop.normalize(base.path)
        let url=URL(fileURLWithPath:root,isDirectory:true)
        let spot=url.appendingPathComponent("图稿 01",isDirectory:true)
        let child=spot.path
        try manager.createDirectory(at:spot,withIntermediateDirectories:false)
        let file=spot.appendingPathComponent("局部.txt")
        try Data([1]).write(to:file)
        let alias=url.appendingPathComponent("链接")
        try manager.createSymbolicLink(at:alias,withDestinationURL:spot)
        let package=url.appendingPathComponent("Demo.app",isDirectory:true)
        try manager.createDirectory(at:package,withIntermediateDirectories:false)
        precondition(FinderDrop.usable(child,root:root))
        for entry in [file,alias,package,url.deletingLastPathComponent()] {
            precondition(!FinderDrop.usable(entry.path,root:root))
        }
        typealias Node=FinderDrop.Node
        let list=Node(role:"AXTable"),icon=Node(role:"AXImage",link:spot)
        let table=[icon,Node(role:"AXCell"),list,Node(role:"AXScrollArea")]
        func path(_ nodes:[Node],_ doc:URL?=nil)->String? {
            FinderDrop.folder(nodes,document:doc,root:root)
        }
        precondition(path(table)==child && path([list],spot)==child)
        precondition(path([Node(role:"AXPathComponent",link:spot)])==child)
        precondition(path([Node(role:"AXButton",link:spot),Node(role:"AXPathControl")])==child)
        precondition(path([list])==nil && path([Node(role:"AXCell"),list],spot)==nil)
        precondition(path([Node(role:"AXOutline")],spot)==nil)
        precondition(path([icon,Node(role:"AXCell",link:url),list])==nil)
        precondition(path([Node(role:"AXPathControl",link:spot)])==nil)
        for block in ["AXToolbar","AXSidebar","AXSourceList","AXPreview","AXScrollBar","AXMenu","AXSearchField"] {
            precondition(path(table+[Node(role:block)])==nil && path(table+[Node(role:"AXGroup",subrole:block)])==nil)
        }
        for bad in [URL(string:"smb://server/share")!,URL(string:"file://server/share")!,
                    url.appendingPathComponent(".hidden"),url.appendingPathComponent("Startup"),
                    URL(fileURLWithPath:root+"x"),URL(string:spot.absoluteString+"?copy")!] {
            precondition(path([Node(role:"AXImage",link:bad),list],spot)==nil)
        }
        print("PASS synthetic Finder item, path segment, explicit background, scope, link, package and ambiguous views")

        let desktop=Node(role:"AXDesktop")
        precondition(FinderDrop.folder([Node(role:"AXGroup"),desktop],document:spot,root:"")==child)
        precondition(FinderDrop.folder([icon,desktop],document:url,root:"")==child)
        precondition(FinderDrop.folder([Node(role:"AXImage"),desktop],document:url,root:"")==nil)
        precondition(FinderDrop.folder([list],document:spot,root:"")==child)
        precondition(FinderDrop.folder([list],document:URL(fileURLWithPath:"/"),root:"")==nil)
        precondition(!FinderDrop.usable(file.path,root:"") && !FinderDrop.usable(package.path,root:""))
        print("PASS Mac desktop and folder targets, no fallback for unknown icons or files")
        let title=url.lastPathComponent
        precondition(FinderDrop.listDirectory(spot,previous:url,selection:spot,title:title)==url)
        precondition(FinderDrop.listDirectory(spot,previous:url,selection:nil,title:title)==nil)
        precondition(FinderDrop.listDirectory(spot,previous:file,selection:spot,title:title)==nil)
        precondition(FinderDrop.listDirectory(spot,previous:url,selection:spot,title:"unrelated")==nil)
        print("PASS Finder blank area with a selected row still resolves only its verified directory")
        let screen=MonitorRect(Key:"panel",X:-640,Y:-300,W:640,H:300)
        let note=FileReference(Token:"file",Name:"说明.txt",Length:20)
        func location(_ x:Int,_ y:Int)->DragPoint {DragPoint(Screen:screen.Key,X:x,Y:y)}
        func sample(_ step:Int,_ released:Bool=false)->DragView {
            DragView(File:note,Point:location(-639+step*24,-290),Step:step,Released:released,Ready:false,Confirmed:false)
        }
        let test=WindowDrop<Int>()
        let found=WindowDrop<Int>.Place(identity:25,path:child)
        func at(_ view:DragView,_ now:Double,_ enabled:Bool=true)->DragTarget? {
            test.update("session",view,root,enabled,DragTarget.card(view,screen,root),now)
        }
        let pointer=WindowDrop<Int>()
        for step in 1...10 {
            let v=sample(step)
            let time=Double(step)*0.015
            precondition(pointer.update("s",v,"",true,DragTarget.card(v,screen,""),time)==nil)
            precondition(pointer.next(time+0.014)==nil)
        }
        let final=pointer.next(0.20)!
        precondition(final.step==10 && pointer.resolve(final,found,0.21)?.Path==child)
        let released=sample(10,true)
        precondition(pointer.update("s",released,"",true,DragTarget.card(released,screen,""),0.22)==nil)
        precondition(pointer.next(0.22)?.released==true)
        print("PASS Finder skips transient pixels and rechecks the final target immediately")
        let card=DragArea.card(screen)
        let here=DragView(File:note,Point:location(card.X,card.Y),Step:2,Released:false,Ready:false,Confirmed:false)
        precondition(at(sample(1),0,false)?.Path=="" && test.next(1)==nil)
        precondition(at(here,0)?.Path==root && test.next(1)==nil)
        let above=DragArea.follow(screen,location(-320,-151))
        let below=DragArea.follow(screen,location(-320,-150))
        precondition(below.minY==above.minY+1)
        for x in [-640,-320,-1] {for y in [-300,-150,-1] {
            let p=location(x,y),box=FileDragArrow.area(screen,p)
            let badge=DragArea.follow(screen,p)
            precondition(!badge.contains(p.point) && screen.rect.contains(badge))
            precondition(!box.contains(p.point) && screen.rect.contains(box))
        }}
        precondition(at(sample(1),0)==nil && test.next(0.139)==nil)
        let old=test.next(0.14)!
        precondition(test.next(0.19)==nil && at(sample(2),0.25)==nil && old.canceled)
        precondition(test.resolve(old,found,0.26)==nil)
        let active=test.next(0.4)!
        let hover=test.resolve(active,found,0.45)
        precondition(hover?.Path==child && hover?.Direct==true && test.resolve(active,nil,0.451)==nil)
        precondition(at(sample(2),0.475)==nil && test.next(0.49)==nil)
        precondition(at(sample(2,true),0.5)==nil)
        precondition(test.resolve(test.next(0.5)!,WindowDrop<Int>.Place(identity:26,path:child),0.56)?.Path=="")
        test.clear()
        precondition(at(sample(2,true),0.7)?.Path=="")
        for result in [found,WindowDrop<Int>.Place(identity:25,path:root),nil] {
            test.clear()
            precondition(at(sample(1),0)==nil)
            precondition(test.resolve(test.next(0.14)!,found,0.145)?.Path==child)
            precondition(at(sample(1,true),0.17)==nil)
            let end=test.resolve(test.next(0.17)!,result,0.2)!
            precondition(end.Released && end.Direct && end.Path==(result==found ? child:""))
        }
        print("PASS Mac card priority, marker bounds, stale query and release recheck")
        test.clear()
        precondition(at(sample(1),0)==nil)
        let slow=test.next(0.14)!
        precondition(test.expire(0.939,false)==nil && test.expire(0.941,false)?.Path=="" && slow.canceled)
        precondition(test.resolve(slow,found,0.95)==nil)
        precondition(at(sample(2),1.2)==nil && test.resolve(test.next(1.35)!,found,2.2)?.Path=="")
        precondition(at(sample(1),2.5)==nil && test.resolve(test.next(2.65)!,found,2.7)?.Path==child)
        precondition(test.expire(4.51,false)?.Path=="" && test.hint?.path==nil)
        print("PASS Mac delayed replies expire without enabling a release")
    }
}
