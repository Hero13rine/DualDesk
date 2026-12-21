using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Devices;

public sealed record FileView(string Token,string Name,long Length,long Offset,string Phase);
public sealed partial class Link
{
    const long MaxFile=64L*1024*1024;
    const int BlockSize=65536;
    sealed record FileHeader(string Token,string Phase,string Name="",long Length=0,long Offset=0,string Digest="");
    sealed class Job(FileView view)
    {
        public FileView View=view;
        public string Path="", Temp="";
        public long Stamp;
        public FileStream? Stream;
        public readonly IncrementalHash Hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public string Digest="";
        public long Contact=Now;
    }
    Job? job;
    bool canFiles;
    string interruptedFilePeer="", fileMessage="", lastFile="", lastResult="";
    int FileOffer => inputVersion<10 || role=="" ? 0 : job==null ? 1 : 2;
    static bool PlainName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length>160 || name.Trim()!=name ||
            name.StartsWith('.') || name.EndsWith('.') || name.IndexOfAny(['/', '\\', ':','*','?','"','<','>','|'])>=0 ||
            name.Any(c=>char.IsControl(c) || char.IsSurrogate(c) || char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format)) return false;
        var stem=name.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is not ("AUX" or "CON" or "PRN" or "NUL") &&
            !(stem.Length==4 && stem[..3] is "COM" or "LPT" && char.IsDigit(stem[3]));
    }
    static bool LocalPath(string path) => Path.IsPathFullyQualified(path) &&
        !path.StartsWith(@"\\") && PlainName(Path.GetFileName(path));

    void FinishFile(string message,string result="cancel")
    {
        if (job==null) return;
        var item=job;
        job=null;
        lastFile=item.View.Token;
        lastResult=result;
        fileMessage=message;
        item.Hash.Dispose();
        try { item.Stream?.Dispose(); }
        catch(IOException) { fileMessage="无法关闭文件，请检查本机存储。"; }
        if (item.Temp!="")
        {
            try { File.Delete(item.Temp); }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { fileMessage="请清理接收目录中的 .dualdesk-*.part 临时文件"; }
        }
    }
    static bool UsableFolder(string folder)
    {
        if(!Path.IsPathFullyQualified(folder) || folder.StartsWith(@"\\") || !Directory.Exists(folder)) return false;
        for(var d=new DirectoryInfo(folder);d!=null;d=d.Parent)
        {
            // Standard macOS aliases are system managed and precede the per-user temp folder.
            if(OperatingSystem.IsMacOS() && (d.FullName=="/var" && d.LinkTarget=="private/var" ||
                d.FullName=="/tmp" && d.LinkTarget=="private/tmp")) continue;
            if((d.Attributes & FileAttributes.ReparsePoint)!=0 || d.Name.StartsWith('.') ||
                d.Name.Equals("Startup",StringComparison.OrdinalIgnoreCase) ||
                d.Name.Equals("LaunchAgents",StringComparison.OrdinalIgnoreCase) ||
                d.Name.Equals("LaunchDaemons",StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    void ReceiveKnownFile(FileHeader offer)
    {
        if(Current.Grants?.Contains("接收文件")!=true || Current.ReceiveFolder is not {} folder) return;
        try
        {
            if(!UsableFolder(folder)) { fileMessage="接收目录不可用，请重新选择"; return; }
            for(int i=0;i<1000;i++)
            {
                string name=i==0 ? offer.Name : Path.GetFileNameWithoutExtension(offer.Name)+$" ({i})"+Path.GetExtension(offer.Name);
                if(!PlainName(name)) break;
                string path=Path.Combine(folder,name);
                if(File.Exists(path) || Directory.Exists(path)) continue;
                FileCommand(new("acceptFile",offer.Token,online,Encoding.UTF8.GetBytes(path)));
                return;
            }
            fileMessage="请另选文件名";
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { fileMessage="接收目录不可用，请重新选择"; }
    }
    void FileCommand(Command cmd)
    {
        if(!canFiles || online=="" || cmd.Id!=online) return;
        try
        {
            if(cmd.Action=="offerFile" && job==null)
            {
                if(!LocalPath(cmd.Value)) { fileMessage="请选择名称兼容的普通文件"; return; }
                var info=new FileInfo(cmd.Value);
                if(!info.Exists || info.LinkTarget!=null || info.Length>MaxFile)
                { fileMessage="仅支持不超过 64 MiB 的普通文件"; return; }
                if(!Current.SendFilesTrusted) Remember(Current with {SendFilesTrusted=true},"发送文件");
                job=new(new(Guid.NewGuid().ToString("N"),info.Name,info.Length,0,"offer"))
                    { Path=info.FullName,Stamp=info.LastWriteTimeUtc.Ticks };
                fileMessage="";
            }
            if(job==null || cmd.Value!=job.View.Token) return;
            if(cmd.Action=="cancelFile") FinishFile("本次文件传输已取消");
            else if(cmd.Action=="acceptFile" && job.View.Phase=="wait" && cmd.Data is {Length:>0 and <32768})
            {
                var path=new UTF8Encoding(false,true).GetString(cmd.Data);
                if(!LocalPath(path) || File.Exists(path) || Directory.Exists(path))
                { fileMessage="文件名不可用或已存在，请另选名称"; return; }
                var full=Path.GetFullPath(path);
                var temp=Path.Combine(Path.GetDirectoryName(full)!,".dualdesk-"+Guid.NewGuid().ToString("N")+".part");
                var folder=Path.GetDirectoryName(full)!;
                if(!UsableFolder(folder)) { fileMessage="请使用普通本地文件夹，避开链接和启动目录"; return; }
                job.Stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                job.Temp=temp;
                try {
                    if(Current.ReceiveFolder!=folder || Current.Grants?.Contains("接收文件")!=true)
                        Remember(Current with {ReceiveFolder=folder},"接收文件");
                } catch {
                    FinishFile("无法保存接收目录");
                    throw;
                }
                job.Path=full;
                job.View=job.View with {Phase="receive"};
                job.Contact=Now;
                fileMessage="";
            }
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { fileMessage="无法打开本机文件，请检查路径和权限"; }
    }

    static void VerifySource(Job item)
    {
        var info=new FileInfo(item.Path);
        if(!info.Exists || info.LinkTarget!=null || info.Length!=item.View.Length || info.LastWriteTimeUtc.Ticks!=item.Stamp)
            throw new IOException();
    }

    // Exchange a bounded header each round. File names are display hints only.
    // All paths originate in a local picker. No path is sent to the peer.
    FileHeader FileState()
    {
        if(job==null) return new(lastFile,lastResult);
        var v=job.View;
        return new(v.Token,v.Phase,v.Phase=="offer"?v.Name:"",v.Length,v.Offset,job.Digest);
    }

    async Task FileRound(TcpClient client,Wire wire,CancellationToken ct)
    {
        FileHeader local;
        lock(gate)
        {
            if(active!=client) return;
            local=FileState();
        }
        var other=JsonSerializer.Deserialize<FileHeader>(await wire.Exchange(JsonSerializer.Serialize(local),ct,2048))
            ?? throw new InvalidDataException();
        if(other.Phase is not ("" or "wait" or "offer" or "receive" or "send" or "cancel" or "done") ||
            other.Phase!="" && !Guid.TryParseExact(other.Token,"N",out _) || other.Length is <0 or >MaxFile ||
            other.Offset<0 || other.Offset>other.Length || other.Phase=="offer" && !PlainName(other.Name))
            throw new InvalidDataException();
        if (local.Phase is "" or "done" or "cancel")
        {
            lock(gate) if(active==client && job==null && other.Phase=="offer" && other.Token!=lastFile)
            {
                job=new(new(other.Token,other.Name,other.Length,0,"wait"));
                fileMessage="";
                ReceiveKnownFile(other);
                Publish();
            }
            return;
        }
        bool sending=local.Phase=="send";
        bool exchange=(local.Phase,other.Phase) is ("send","receive") or ("receive","send");
        byte[]? block=null;
        lock(gate)
        {
            if(active!=client) return;
            if(job?.View.Token==local.Token)
            {
                if(local.Token!=other.Token)
                {
                    if(other.Phase is "offer" or "wait" or "send" or "receive")
                    { FinishFile("双方同时发起，请稍后重试"); Publish(); }
                    return;
                }
                if(other.Phase=="cancel" || other.Phase=="done")
                {
                    bool ok=other.Phase=="done" && sending && local.Offset==local.Length && job.Digest!="";
                    FinishFile(ok?"另一台电脑已校验并保存文件":"另一台电脑已取消或无法完成传输");
                    Publish();
                    return;
                }
                if(local.Length!=other.Length || local.Offset!=other.Offset) throw new InvalidDataException();
                try
                {
                    if(local.Phase=="offer" && other.Phase=="receive")
                    {
                        VerifySource(job);
                        job.Stream=new FileStream(job.Path,FileMode.Open,FileAccess.Read,FileShare.Read);
                        if(!job.Stream.CanSeek || job.Stream.Length!=local.Length) throw new IOException();
                        job.View=job.View with {Phase="send"};
                        job.Contact=Now;
                        if (local.Length==0) job.Digest=Convert.ToHexString(job.Hash.GetHashAndReset());
                        Publish();
                    }
                    if(exchange && local.Offset==local.Length && !sending)
                    {
                        string digest=Convert.ToHexString(job.Hash.GetHashAndReset());
                        if(digest!=other.Digest || job.Stream!.Length!=local.Length) throw new IOException();
                        job.Stream.Flush(true);
                        job.Stream.Dispose();
                        if(!UsableFolder(Path.GetDirectoryName(job.Path)!)) throw new IOException();
                        File.Move(job.Temp,job.Path,false);
                        job.Temp="";
                        FinishFile("文件已校验并保存 · "+Path.GetFileName(job.Path),"done");
                        Publish();
                    }
                    if(exchange && local.Offset<local.Length)
                    {
                        block=new byte[(int)Math.Min(BlockSize,local.Length-local.Offset)];
                        if(sending)
                        {
                            job.Stream!.ReadExactly(block);
                            if(local.Offset+block.Length==local.Length) VerifySource(job);
                        }
                    }
                }
                catch(Exception e) when(e is IOException or UnauthorizedAccessException)
                { block=null; FinishFile("文件已改变、校验失败或无法保存，请重新发送"); Publish(); }
            }
        }
        if(!exchange || local.Offset>=local.Length) return;
        if(await wire.Exchange(block==null?"skip":"block",ct)!="block" || block==null) return;
        await wire.Duplex(sending?block:default,sending?default:block,ct);
        lock(gate)
        {
            if(active!=client || job?.View.Token!=local.Token) return;
            try
            {
                if(!sending) job.Stream!.Write(block);
                job.Hash.AppendData(block);
                long offset=local.Offset+block.Length;
                job.Contact=Now;
                job.View=job.View with {Offset=offset};
                if(sending && offset==local.Length) job.Digest=Convert.ToHexString(job.Hash.GetHashAndReset());
                if(offset==local.Length || offset%(1024*1024)==0) Publish();
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException)
            { FinishFile("写入失败，请检查剩余空间和权限"); Publish(); }
        }
    }
}
