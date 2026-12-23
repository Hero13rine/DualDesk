using System.Globalization;

namespace Devices;

// Both clients measure local progress with a monotonic clock. No peer-provided
// rate or system clock is trusted. Samples are sparse even on a fast link.
internal sealed class FileMeter
{
    const int RefreshMs=300,WindowMs=4000,StallMs=2000;
    readonly Queue<(long At,long Bytes)> samples=new();
    long reported,lastByte;
    internal long Rate {get;private set;}
    internal bool Waiting {get;private set;}

    internal void Begin(long now)
    {
        if(samples.Count!=0)return;
        samples.Enqueue((now,0));
        reported=lastByte=now;
    }

    internal bool CheckStall(long now)
    {
        if(samples.Count==0 || Waiting || now-lastByte<StallMs)return false;
        Waiting=true;
        Rate=0;
        return true;
    }

    internal bool Advance(long now,long offset,bool finished)
    {
        if(Waiting || now-lastByte>=StallMs){
            // Start a new measuring interval. Never extrapolate through a stall.
            samples.Clear();
            samples.Enqueue((now,offset));
            reported=lastByte=now;
            Waiting=false;
            Rate=0;
            return true;
        }
        lastByte=now;
        if(!finished && now-reported<RefreshMs)return false;
        while(samples.Count>1 && now-samples.Peek().At>WindowMs)samples.Dequeue();
        var first=samples.Peek();
        long duration=now-first.At;
        Rate=duration<RefreshMs ? 0 : (offset-first.Bytes)*1000/duration;
        reported=now;
        samples.Enqueue((now,offset));
        return true;
    }

    internal static string Size(long bytes)
    {
        if(bytes<1024)return bytes+" 字节";
        bool small=bytes<1024*1024;
        double amount=bytes/(small?1024d:1048576d);
        return amount.ToString("0.#",CultureInfo.InvariantCulture)+(small?" KiB":" MiB");
    }

    static string Duration(long seconds)
    {
        if(seconds<60)return seconds+" 秒";
        if(seconds<3600)return seconds/60+" 分"+(seconds%60==0?"":" "+seconds%60+" 秒");
        return seconds/3600+" 小时"+(seconds/60%60==0?"":" "+seconds/60%60+" 分");
    }

    internal static string Progress(FileView file)
    {
        if(file.Phase is not ("send" or "receive"))return Size(file.Length);
        if(file.Offset>=file.Length)return Size(file.Length)+(file.Phase=="send" ? " · 等待接收端确认":" · 正在校验");
        string transferred=Size(file.Offset),total=Size(file.Length);
        string amount=transferred==total ? "还剩 "+Size(file.Length-file.Offset) : transferred+" / "+total;
        string progress=$"{file.Offset*100/file.Length}% · {amount}";
        if(file.Waiting)return progress+" · 正在等待数据";
        if(file.BytesPerSecond<=0)return progress;
        return progress+" · "+Size(file.BytesPerSecond)+"/s · 约 "+Duration(file.SecondsLeft);
    }
}
