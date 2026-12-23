using Devices;
using System.Text.Json;

var temp = args is ["--trial"] ? Directory.CreateTempSubdirectory() : null;
try
{
    var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DualDeskDevices");
    using var link = temp == null ? new Link(dir, sender:true,macPicture:true,samePicture:true,initialSuspension:args.Where(a=>a is "lock" or "screens" or "session"),externalKeyboard:args.Contains("deskflow")) :
        new Link(temp.FullName, System.Net.IPAddress.Loopback, "Trial", port: 0, remotePort: 0);
    link.MacFrameRequested += request => Console.WriteLine(JsonSerializer.Serialize(request));
    link.Frame += frame => Console.WriteLine(JsonSerializer.Serialize(frame));
    link.ReverseReceived += batch => Console.WriteLine(JsonSerializer.Serialize(batch));
    link.Receiving += transfer => Console.WriteLine(JsonSerializer.Serialize(transfer));
    link.Received += transfer => Console.WriteLine(JsonSerializer.Serialize(transfer));
    link.Changed += state => Console.WriteLine(JsonSerializer.Serialize(state));
    Console.WriteLine(JsonSerializer.Serialize(link.View()));
    while (Console.ReadLine() is {} line)
        if (JsonSerializer.Deserialize<Command>(line) is {} cmd){
            if(cmd.Action=="pasteApplication")_ = Reply(link,cmd);
            else if(cmd.Action=="pasteUnavailable")link.ApplicationPasteUnavailable(cmd.Id,cmd.Value);
            else link.Run(cmd);
        }
}
finally { temp?.Delete(true); }

static async Task Reply(Link link,Command command)
{
    if(await link.DeliverApplicationPaste(command) is {} result)
        Console.WriteLine(JsonSerializer.Serialize(result));
}
