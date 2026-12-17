using System.Net;
using System.Security.Cryptography;

static class Device {
    public const string Primary="DEL40F4",Shared="HKC2773";
    public const int ControlPort=43680,StreamPort=43681;
    public static string Mac {get;private set;}="";
    public static string Fingerprint {get;private set;}="";
    public static void Parse(string text,ECDsa key) {
        var fields=text.Replace("\r","").Trim().Split('\n');
        if(fields.Length!=3 || fields[0]!="DualDesk/1" || !IPAddress.TryParse(fields[1],out var ip) ||
            ip.ToString()!=fields[1] || ip.GetAddressBytes() is not {Length:4} bytes) throw new InvalidDataException();
        #if WINDOWS
        if(!(bytes[0]==10 || bytes[0]==172 && bytes[1] is >=16 and <=31 || bytes[0]==192 && bytes[1]==168))
            throw new InvalidDataException();
        #endif
        var pub=Convert.FromBase64String(fields[2]);
        key.ImportSubjectPublicKeyInfo(pub,out var n);
        if(n!=pub.Length || key.ExportParameters(false).Curve.Oid.Value!="1.2.840.10045.3.1.7") throw new InvalidDataException();
        Mac=fields[1];
        Fingerprint=Convert.ToHexString(SHA256.HashData(pub).AsSpan(0,8));
    }
    #if WINDOWS
    public static bool Load(string dir,ECDsa controller) {
        var saved=Path.Combine(dir,"controller.pair");
        var existing=File.Exists(saved);
        var path=existing?saved:Path.Combine(AppContext.BaseDirectory,"DualDesk.pair");
        try {
            if(!File.Exists(path)){
                using var dialog=new OpenFileDialog{Title="请在 Mac 的 DualDesk 菜单中导出配对文件，然后选择它",Filter="DualDesk 配对文件|*.pair"};
                if(dialog.ShowDialog()!=DialogResult.OK)return false;
                path=dialog.FileName;
            }
            if(new FileInfo(path).Length>1024) throw new InvalidDataException();
            string text=File.ReadAllText(path);
            Parse(text,controller);
            if(!existing) {
                if(MessageBox.Show($"请核对 Mac 菜单「…」里的指纹。\n\nMac    {Mac}\n指纹    {Fingerprint}\n\n配对后，此 Mac 可切换屏幕、查看桌面并控制键鼠。","信任这台 Mac？",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return false;
                using var f=new StreamWriter(new FileStream(saved,FileMode.CreateNew,FileAccess.Write,FileShare.None));
                f.Write(text);
            }
            return true;
        } catch {
            MessageBox.Show("无法读取配对文件。请检查 %LOCALAPPDATA%\\DualDesk\\controller.pair 或重新从 Mac 导出。","DualDesk");
            return false;
        }
    }
    #endif
}
