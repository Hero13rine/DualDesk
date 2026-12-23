using System.IO;

namespace Devices;

// Local to this installation. An old client can rewrite devices.json without
// losing this choice. The marker never substitutes for either device's grants.
internal sealed class PicturePreference
{
    readonly string path;
    static ReadOnlySpan<byte> Conditional => "allow-with-grants-v1"u8;
    internal bool ViewOnly {get; private set;}=true;
    internal string Warning {get; private set;}="";

    internal PicturePreference(string directory,bool newProfile)
    {
        path=Path.Combine(directory,"picture-input");
        try {
            using var file=File.OpenRead(path);
            Span<byte> bytes=stackalloc byte[Conditional.Length];
            if(file.Length==bytes.Length){
                file.ReadExactly(bytes);
                if(bytes.SequenceEqual(Conditional)){
                    ViewOnly=false;
                    return;
                }
            }
            Warning="只看设置损坏，已限制为只看";
        } catch(FileNotFoundException) {
            // No marker on an existing profile means explicit view-only or a legacy upgrade.
            if(newProfile) Set(false);
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException){
            Warning="无法读取只看设置，已限制为只看";
        }
    }

    internal void Set(bool enabled)
    {
        try {
            if(enabled) File.Delete(path);
            else {
                var temp=path+"."+Guid.NewGuid().ToString("N");
                try {
                    using(var file=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        file.Write(Conditional);
                        file.Flush(true);
                    }
                    File.Move(temp,path,true);
                } finally {
                    try {File.Delete(temp);} catch(Exception e) when(e is IOException or UnauthorizedAccessException){}
                }
            }
            ViewOnly=enabled;
            Warning="";
        } catch(Exception e) when(e is IOException or UnauthorizedAccessException){
            ViewOnly=true;
            Warning="设置未保存，本次保持只看。请检查目录权限，重启后核对";
        }
    }
}
