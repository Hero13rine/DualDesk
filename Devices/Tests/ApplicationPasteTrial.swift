import AppKit

struct ApplicationPasteTrial {
    static func handleArguments()throws->Bool{
        if CommandLine.arguments.dropFirst().first=="--provide-file" {PasteboardOwner.run()}
        if CommandLine.arguments.count==3 && ["--read","--read-large"].contains(CommandLine.arguments[1]) {
            let expected=CommandLine.arguments[1]=="--read" ? Data("合成文件".utf8):Data(repeating:0x69,count:2*1024*1024+13)
            let key=CommandLine.arguments[2]
            guard key.hasPrefix("DualDeskTrial-") else{exit(4)}
            let board=NSPasteboard(name:.init(key))
            let items=board.readObjects(forClasses:[NSURL.self],options:[.urlReadingFileURLsOnly:true]) as? [URL]
            guard let items,items.count==1,let file=items.first else{exit(2)}
            guard file.lastPathComponent=="验收 1.txt",file.deletingLastPathComponent().lastPathComponent.hasPrefix("DualDeskPaste-"),
                try Data(contentsOf:file)==expected else {exit(3)}
            exit(0)
        }
        if CommandLine.arguments.count==3 && CommandLine.arguments[1]=="--test-native" {
            try exercise()
            try integration(CommandLine.arguments[2])
            return true
        }
        return false
    }
    static func integration(_ executable:String)throws {
        let board=NSPasteboard(name:.init("DualDeskTrial-"+UUID().uuidString))
        defer{board.releaseGlobally()}
        board.clearContents()
        var held=false,requests=0,attempt="",ticks=0
        let application=ApplicationPaste(board,keys:{PasteShortcut(vDown:held,flags:.maskCommand)},trusted:{true})
        let bridge=PasteboardBridge(board,owner:application)
        defer{bridge.update([:])}
        bridge.publish={_,_,_ in preconditionFailure("echo")}
        bridge.discard={_ in preconditionFailure("invalidated by our own owner")}
        let process=Process(),input=Pipe(),output=Pipe()
        process.executableURL=URL(fileURLWithPath:executable)
        process.arguments=["--native-paste"]
        process.standardInput=input
        process.standardOutput=output
        try process.run()
        defer{if process.isRunning {process.terminate()}}
        var dest:URL?
        application.start={device,token,request,file in
            requests+=1
            dest=file
            attempt=request
            let message=["Action":"pasteApplication","Value":token+request,"Id":device,"Data":Data(file.path.utf8).base64EncodedString()]
            var bytes=try! JSONEncoder().encode(message)
            bytes.append(10)
            try! input.fileHandleForWriting.write(contentsOf:bytes)
        }
        func wait(_ what:String,_ ok:()->Bool)throws{
            let until=Date().addingTimeInterval(20)
            while !ok() && Date()<until {RunLoop.current.run(until:Date().addingTimeInterval(0.01))}
            if !ok(){print("FAIL "+what);throw CocoaError(.fileReadUnknown)}
        }
        var delivered=false
        let handle:(Data)->Void={data in
            let decoder=JSONDecoder()
            if let s=try? decoder.decode(StateData.self,from:data){
                bridge.update(s.clipboardSessions,device:s.Online,files:s.FileClipboard)
            } else if let incoming=try? decoder.decode(Incoming.self,from:data){
                bridge.receive(incoming)
            } else if let result=try? decoder.decode(PasteCompletion.self,from:data){
                precondition(result.Delivered && !attempt.isEmpty && attempt==result.PasteRequest)
                delivered=true
                application.complete(result)
            } else {preconditionFailure("unexpected test message")}
        }
        DispatchQueue.global().async {
            var message=Data()
            while true {
                let block=output.fileHandleForReading.availableData
                if block.isEmpty {return}
                message.append(block)
                while let i=message.firstIndex(of:10){
                    let line=Data(message[..<i])
                    message.removeSubrange(...i)
                    DispatchQueue.main.async {handle(line)}
                }
            }
        }
        try wait("native TLS offer"){application.sequence==board.changeCount}
        precondition(requests==0 && board.types?.contains(.fileURL)==true)
        bridge.poll()
        let consumer=Process()
        consumer.executableURL=Bundle.main.executableURL
        consumer.arguments=["--read-large",board.name.rawValue]
        held=true
        let timer=Timer.scheduledTimer(withTimeInterval:0.03,repeats:true){_ in
            if requests==1 && !delivered{ticks+=1}
        }
        defer{timer.invalidate()}
        try consumer.run()
        defer{if consumer.isRunning{consumer.terminate()}}
        try wait("native TLS consumer"){!consumer.isRunning && !process.isRunning}
        precondition(process.terminationStatus==0 && consumer.terminationStatus==0 && requests==1 && delivered && ticks>0)
        bridge.update([:])
        precondition(!FileManager.default.fileExists(atPath:dest!.path))
        print("PASS Mac named pasteboard, F02 and helper IPC delivered 2097165 bytes to another process with responsive UI")
    }
    static func exercise()throws{
        let board=NSPasteboard(name:.init("DualDeskTrial-"+UUID().uuidString))
        defer{board.releaseGlobally()}
        var held=false,requests=0,allowed=true,fallbacks=0
        var flags:CGEventFlags = .maskCommand
        let owner=ApplicationPaste(board,keys:{PasteShortcut(vDown:held,flags:flags)},trusted:{allowed})
        let ref=FileReference(Token:"ref",Name:"验收 1.txt",Length:12)
        let state=FileClipboardState(Copy:false,Paste:true,Send:"",Receive:"session",Outgoing:nil,Incoming:ref,Native:true)
        let secret="本机新内容"
        var dest:URL?
        owner.unavailable={_,_ in fallbacks+=1}
        owner.start={device,token,request,file in
            precondition(device=="peer" && token==ref.Token && request.count==32)
            requests+=1
            dest=file
            DispatchQueue.main.asyncAfter(deadline:.now()+0.18){
                try! Data("合成文件".utf8).write(to:file,options:.withoutOverwriting)
                owner.complete(PasteCompletion(PasteRequest:request,Delivered:true))
            }
        }
        func wait(_ what:String,_ ok:()->Bool)throws{
            let until=Date().addingTimeInterval(5)
            while !ok() && Date()<until {RunLoop.current.run(until:Date().addingTimeInterval(0.01))}
            if !ok(){print("FAIL "+what);throw CocoaError(.fileReadUnknown)}
        }
        func first()throws{
            board.clearContents()
            board.setString(secret,forType:.string)
            owner.update("peer",state)
            owner.offer(board.changeCount)
            try wait("install"){owner.sequence != nil && owner.sequence==board.changeCount}
            precondition(board.types?.contains(.fileURL)==true)
        }
        func read()throws->Int32{
            let p=Process()
            p.executableURL=Bundle.main.executableURL
            p.arguments=["--read",board.name.rawValue]
            try p.run()
            defer{if p.isRunning{p.terminate()}}
            try wait("consumer"){!p.isRunning}
            return p.terminationStatus
        }
        defer{owner.stop()}
        try first()
        precondition(requests==0)
        for extra:CGEventFlags in [.maskShift,.maskAlternate,.maskControl,.maskSecondaryFn] {
            flags=[.maskCommand,extra]
            held=true
            let before=owner.sequence!
            let denied=try read()
            precondition(denied==2 && requests==0)
            flags = .maskCommand
            try wait("reject modified V"){owner.sequence != nil && owner.sequence != before && owner.sequence==board.changeCount}
            let stillHeld=try read()
            precondition(stillHeld==2 && requests==0)
            owner.stop()
            held=false
            try first()
        }
        print("PASS Mac modified shortcuts and releasing extra modifiers while holding V do not fetch")
        let old=owner.sequence!
        let premature=try read()
        precondition(premature==2 && requests==0)
        try wait("retry"){owner.sequence != nil && owner.sequence != old && owner.sequence==board.changeCount}
        print("PASS metadata does not fetch, unsolicited read declined and provider renewed")
        held=true
        let result=try read()
        precondition(result==0 && requests==1)
        held=false
        print("PASS separate Mac consumer materialized one file on synthetic Command-V")
        let cached=try read()
        precondition(cached==0 && requests==1)
        board.clearContents()
        board.setString(secret,forType:.string)
        owner.update("peer",nil)
        precondition(!FileManager.default.fileExists(atPath:dest!.path))
        precondition(board.string(forType:.string)==secret)
        precondition(fallbacks==0)
        print("PASS repeated local use, stop removes staging and leaves a newer item untouched")
        allowed=false
        owner.update("peer",state)
        owner.offer(board.changeCount)
        precondition(board.string(forType:.string)==secret && owner.sequence==nil && fallbacks==1)
        allowed=true
        let stale=board.changeCount
        board.clearContents()
        board.setString("new",forType:.string)
        owner.offer(stale)
        precondition(!owner.installing && board.string(forType:.string)=="new")
        held=true
        try first()
        let alreadyDown=try read()
        precondition(alreadyDown==2 && requests==1)
        owner.stop()
        precondition(board.types?.contains(.fileURL) != true)
        print("PASS unavailable permission, superseded offer and held shortcut do not fetch")
        held=false
        try first()
        var staleReply=false,cancelled=""
        owner.cancel={device,token,attempt in
            precondition(device=="peer" && token==ref.Token && cancelled.isEmpty)
            cancelled=attempt
        }
        owner.start={_,_,attempt,file in
            requests+=1
            dest=file
            owner.complete(PasteCompletion(PasteRequest:"unexpected",Delivered:true))
            DispatchQueue.main.asyncAfter(deadline:.now()+0.1){
                let folder=file.deletingLastPathComponent()
                let partial=folder.appendingPathComponent("synthetic.part")
                try! Data([42]).write(to:partial,options:.withoutOverwriting)
                owner.update("peer",nil)
                precondition(cancelled==attempt && FileManager.default.fileExists(atPath:partial.path))
                try! FileManager.default.removeItem(at:partial)
                owner.complete(PasteCompletion(PasteRequest:"wrong",Delivered:false))
                precondition(FileManager.default.fileExists(atPath:folder.path))
                owner.complete(PasteCompletion(PasteRequest:attempt,Delivered:false))
                staleReply=true
            }
        }
        held=true
        let aborted=try read()
        try wait("late reply"){staleReply}
        precondition(aborted==2 && requests==2 && owner.sequence==nil)
        precondition(!FileManager.default.fileExists(atPath:dest!.deletingLastPathComponent().path))
        print("PASS stop during a request rejects stale replies and discards the temporary directory")
    }
}
