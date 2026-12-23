using Devices;
using System.Net;

static class ViewOnlyPreference
{
    public static void Run()
    {
        foreach(bool mac in new[]{false,true}){
            var dir=Directory.CreateTempSubdirectory();
            try {
                Link Open(bool deskflow=false)=>new(dir.FullName,IPAddress.Loopback,"Test",0,0,
                    receiver:mac ? null : new InputSink(_=>false),sender:mac,externalKeyboard:deskflow);
                string name=mac?"Mac":"Windows";
                string id;
                using(var link=Open()){
                    id=link.View().Id;
                    link.Run(new("viewOnly","on"));
                    if(!link.View().ViewOnly)throw new Exception("toggle on");
                }
                foreach(bool expected in new[]{true,false}){
                    for(int i=0;i<2;i++){
                        using var link=Open();
                        if(link.View().Id!=id || link.View().ViewOnly!=expected)
                            throw new Exception($"{name}: expected ViewOnly={expected} before reconnect");
                        if(i==1 && expected) link.Run(new("viewOnly","off"));
                    }
                }
                Console.WriteLine($"PASS {name} explicit view-only on/off, two restarts each, same identity");
                if(mac){
                    using(var link=Open(true)){
                        if(!link.View().ExternalInput || link.View().ViewOnly)throw new Exception("temporary Deskflow pause persisted");
                    }
                    using(var link=Open()){
                        if(link.View().ViewOnly || link.View().ExternalInput)throw new Exception("Deskflow pause survived restart");
                    }
                    Console.WriteLine("PASS temporary Deskflow restriction is not a user preference");
                }
                var pref=Path.Combine(dir.FullName,"picture-input");
                var registry=Path.Combine(dir.FullName,"devices.json");
                const string legacy="""{"Selected":"","Peers":[{"Id":"saved","Name":"Twin","Address":"192.0.2.9","Epoch":"old","Grants":["发送文本"]}]}""";
                File.WriteAllText(registry,legacy);
                File.Delete(pref);
                void Only(Link link){
                    var s=link.View();
                    if(!s.ViewOnly || s.PictureAllowed || s.Id!=id || s.Peers.Single().Grants is not ["发送文本"] ||
                        File.ReadAllText(registry)!=legacy)throw new Exception("unsafe fallback");
                }
                using(var link=Open())Only(link);
                File.WriteAllText(pref,"allow-with-grants-v1?");
                using(var link=Open()){
                    Only(link);
                    if(link.View().PictureWarning=="")throw new Exception("silent corruption");
                    link.Run(new("viewOnly","on"));
                }
                Directory.CreateDirectory(pref);
                using(var link=Open()){
                    Only(link);
                    link.Run(new("viewOnly","off"));
                    Only(link);
                    if(link.View().PictureWarning=="")throw new Exception("silent write failure");
                }
                Directory.Delete(pref);
                using(var link=Open()){
                    Only(link);
                    link.Run(new("viewOnly","off"));
                    if(link.View().ViewOnly || link.View().PictureWarning!="")throw new Exception("retry");
                }
                Console.WriteLine($"PASS {name} legacy profile, damaged preference, blocked write and retry preserve trust");
            } finally {dir.Delete(true);}
        }
    }
}
