import AppKit
import Carbon

struct FinderIdentity:Equatable {
    let pid:pid_t
    let window,hit:AXUIElement
    static func ==(a:Self,b:Self)->Bool {
        a.pid==b.pid && CFEqual(a.window,b.window) && CFEqual(a.hit,b.hit)
    }
}

enum FinderDrop {
    struct Node {
        let role:String
        var subrole=""
        var link:URL?
    }
    private static let lists:Set<String>=["AXTable","AXList","AXGrid","AXCollection","AXOutline","AXBrowser"]
    private static let bars:Set<String>=["AXPathBar","AXPathControl"]
    private static let excluded:Set<String>=["AXToolbar","AXMenu","AXMenuBar","AXSheet","AXDialog",
        "AXSidebar","AXSourceList","AXPreview","AXTabGroup","AXScrollBar","AXTextField","AXSearchField"]

    // Empty scope is only used for the separately granted pointer mode.
    // A regular file, sidebar or ambiguous item never falls back to its parent.
    static func folder(_ nodes:[Node],document:URL?,root:String)->String? {
        guard let leaf=nodes.first, !nodes.contains(where:{excluded.contains($0.role) || excluded.contains($0.subrole)}) else {return nil}
        let candidate:URL?
        if root.isEmpty && nodes.last?.role=="AXDesktop" {
            if nodes.count==1 || nodes.count==2 && leaf.role=="AXGroup" {candidate=document}
            else {candidate=unique(nodes.dropLast())}
        }else if leaf.role=="AXPathComponent" {candidate=leaf.link}
        else if let edge=nodes.firstIndex(where:{bars.contains($0.role)}) {
            guard edge>0 else {return nil}
            candidate=unique(nodes.prefix(edge))
        }else if let body=nodes.firstIndex(where:{lists.contains($0.role)}) {
            if body==0 {
                guard ["AXTable","AXList","AXGrid","AXCollection"].contains(leaf.role) else {return nil}
                candidate=document
            }else{
                guard nodes.prefix(body).contains(where:{["AXRow","AXCell","AXImage","AXIcon","AXButton","AXStaticText","AXGroup"].contains($0.role)}) else {return nil}
                candidate=unique(nodes.prefix(body))
            }
        }else{return nil}
        guard let url=candidate,url.isFileURL,(url.host ?? "").isEmpty || url.host=="localhost",
              url.user==nil,url.password==nil,url.port==nil,url.query==nil,url.fragment==nil,
              !url.path(percentEncoded:true).lowercased().contains("%2f") else {return nil}
        let path=normalize(url.path)
        guard path.first=="/",path != "/",root.isEmpty ||
              (root.first=="/" && root != "/" && (path==root || path.hasPrefix(root+"/"))) else {return nil}
        guard !path.split(separator:"/").contains(where:{s in
            s.hasPrefix(".") || ["launchagents","launchdaemons","startup"].contains(s.lowercased()) ||
            s.contains(where:{$0.isNewline || $0=="\0"})
        }) else {return nil}
        return path
    }
    private static func unique(_ nodes:ArraySlice<Node>)->URL? {
        let links=nodes.compactMap(\.link)
        guard let first=links.first,links.allSatisfy({$0==first}) else {return nil}
        return first
    }
    static func normalize(_ path:String)->String {
        path.hasPrefix("/var/") || path.hasPrefix("/tmp/") ? "/private"+path:path
    }
    // A selected row may append itself to Finder's path bar. Use only
    // the adjacent, verified directory of a top-level selection.
    static func listDirectory(_ last:URL,previous:URL?,selection:URL?,title:String)->URL? {
        let candidate:URL
        if let selection,selection==last {
            guard let previous,previous.isFileURL,previous.path==last.deletingLastPathComponent().path else {return nil}
            candidate=previous
        }else {candidate=last}
        guard candidate.isFileURL,candidate.lastPathComponent==title ||
              FileManager.default.displayName(atPath:candidate.path)==title else {return nil}
        return candidate
    }
    static func usable(_ path:String,root:String)->Bool {
        let root=root.isEmpty ? path:root
        guard path==root || path.hasPrefix(root+"/") else {return false}
        let keys:Set<URLResourceKey>=[.isDirectoryKey,.isPackageKey,.isSymbolicLinkKey,.isAliasFileKey,
            .volumeIsLocalKey,.isHiddenKey]
        var url=URL(fileURLWithPath:root,isDirectory:true)
        for name in [""]+path.dropFirst(root.count).split(separator:"/").map(String.init) {
            if !name.isEmpty {url.appendPathComponent(name,isDirectory:true)}
            guard let info=try? url.resourceValues(forKeys:keys),
                  info.isDirectory==true,info.volumeIsLocal==true,info.isPackage==false,
                  info.isSymbolicLink==false,info.isAliasFile==false,info.isHidden != true else {return false}
        }
        return FileManager.default.isWritableFile(atPath:path)
    }

    typealias Probe=WindowDrop<FinderIdentity>
    private static var available:Bool {
        guard AXIsProcessTrusted(),!IsSecureEventInputEnabled(),
            let session=CGSessionCopyCurrentDictionary() as? [String:Any],
            session["CGSSessionScreenIsLocked"] as? Bool != true,
            session["kCGSSessionOnConsoleKey"] as? Bool==true else {return false}
        return true
    }
    static func locate(_ ticket:Probe.Ticket)->Probe.Place? {
        guard !ticket.canceled,available else {return nil}
        let system=AXUIElementCreateSystemWide()
        func hit()->AXUIElement? {
            var element:AXUIElement?
            guard !ticket.canceled, AXUIElementCopyElementAtPosition(system,Float(ticket.point.X),Float(ticket.point.Y),&element) == .success else {return nil}
            return element
        }
        var pid:pid_t=0
        guard let leaf=hit(),AXUIElementGetPid(leaf,&pid) == .success,
              let app=NSRunningApplication(processIdentifier:pid),
              app.bundleIdentifier=="com.apple.finder",
              app.bundleURL?.path=="/System/Library/CoreServices/Finder.app" else {return nil}
        var failed=false
        func value(_ node:AXUIElement,_ key:String)->CFTypeRef? {
            guard !ticket.canceled,!failed else {return nil}
            var result:CFTypeRef?
            let error=AXUIElementCopyAttributeValue(node,key as CFString,&result)
            if error != .success && error != .noValue && error != .attributeUnsupported {failed=true}
            return result
        }
        func element(_ node:AXUIElement,_ key:String)->AXUIElement? {
            guard let raw=value(node,key),CFGetTypeID(raw)==AXUIElementGetTypeID() else {return nil}
            return (raw as! AXUIElement)
        }
        func url(_ node:AXUIElement,_ key:String)->URL? {
            guard let raw=value(node,key) else {return nil}
            if let link=raw as? NSURL {return link.filePathURL}
            if let text=raw as? String,let link=URL(string:text){return link}
            failed=true
            return nil
        }
        func owned(_ node:AXUIElement)->Bool {
            var owner:pid_t=0
            return !ticket.canceled && AXUIElementGetPid(node,&owner) == .success && owner==pid &&
                AXUIElementSetMessagingTimeout(node,0.08) == .success
        }
        guard owned(leaf),let window=element(leaf,kAXWindowAttribute),owned(window) else {return nil}
        let pointer=ticket.root.isEmpty
        let desktop=pointer && value(window,kAXRoleAttribute) as? String=="AXScrollArea" &&
            element(window,kAXParentAttribute).map{CFEqual($0,AXUIElementCreateApplication(pid))}==true
        guard desktop || (value(window,kAXRoleAttribute) as? String=="AXWindow" &&
              value(window,kAXSubroleAttribute) as? String=="AXStandardWindow" &&
              value(window,kAXMinimizedAttribute) as? Bool==false) else {return nil}

        func children(_ node:AXUIElement)->[AXUIElement] {
            value(node,kAXChildrenAttribute) as? [AXUIElement] ?? []
        }
        var cursor=leaf,nodes=[Node](),body:AXUIElement?
        for _ in 0..<18 {
            if CFEqual(cursor,window){break}
            guard owned(cursor),var role=value(cursor,kAXRoleAttribute) as? String else {return nil}
            let subrole=value(cursor,kAXSubroleAttribute) as? String ?? ""
            if pointer && role=="AXOutline" {
                guard value(cursor,kAXIdentifierAttribute) as? String=="ListView" else {return nil}
                role="AXTable"
            }
            if lists.contains(role) && body==nil {body=cursor}
            var link=nodes.count<5 && !lists.contains(role) && !bars.contains(role) ? url(cursor,kAXURLAttribute):nil
            if pointer && role=="AXTextField" && link != nil {role="AXStaticText"}
            if pointer && role=="AXCell" {
                let links=children(cursor).compactMap{url($0,kAXURLAttribute)}
                if links.count>1 {return nil}
                link=links.first
            }
            nodes.append(Node(role:role,subrole:subrole,link:link))
            guard let parent=element(cursor,kAXParentAttribute) else {return nil}
            cursor=parent
        }
        if desktop {nodes.append(Node(role:"AXDesktop"))}
        func document()->URL? {
            if desktop {return FileManager.default.urls(for:.desktopDirectory,in:.userDomainMask).first}
            guard let role=nodes.first?.role,lists.contains(role) else {return nil}
            if let explicit=url(window,kAXDocumentAttribute){return explicit}
            // Finder list view can omit AXDocument. Only use the path bar
            // belonging to this content pane, with an independent title match.
            guard pointer,let body,let scroll=element(body,kAXParentAttribute),
                  value(scroll,kAXRoleAttribute) as? String=="AXScrollArea",
                  let pane=element(scroll,kAXParentAttribute),
                  value(pane,kAXRoleAttribute) as? String=="AXSplitGroup",
                  let title=value(window,kAXTitleAttribute) as? String else {return nil}
            let trails=children(pane).filter{value($0,kAXRoleAttribute) as? String=="AXList"}
            guard trails.count==1 else {return nil}
            let trail=children(trails[0])
            guard let last=trail.last,let address=url(last,kAXURLAttribute),address.isFileURL else {return nil}
            var selected:URL?
            if let rows=value(body,kAXSelectedRowsAttribute) as? [AXUIElement],rows.count==1 {
                let links=children(rows[0]).flatMap(children).compactMap{url($0,kAXURLAttribute)}
                guard links.count==1,value(rows[0],kAXDisclosureLevelAttribute) as? Int==0 else {return nil}
                selected=links[0]
            }
            let previous=trail.dropLast().last.flatMap{url($0,kAXURLAttribute)}
            return listDirectory(address,previous:previous,selection:selected,title:title)
        }
        let doc=document()
        guard !failed,CFEqual(cursor,window),let path=folder(nodes,document:doc,root:ticket.root),
              !ticket.canceled,usable(path,root:ticket.root),let latest=hit(),CFEqual(leaf,latest),
              let current=element(latest,kAXWindowAttribute),CFEqual(window,current),
              doc==nil || document()==doc,
              !ticket.canceled,!failed,available else {return nil}
        return Probe.Place(identity:FinderIdentity(pid:pid,window:window,hit:leaf),path:path)
    }
}
