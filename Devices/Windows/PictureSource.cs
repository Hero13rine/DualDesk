using System;
using System.IO;
using System.Linq;

namespace Devices;

sealed class PictureSource(MonitorRect screen) : IPictureSource
{
    HD? encoder;

    void Verify()
    {
        var current=ScreenService.Current(true);
        if (!Desk.Valid(current) || !current.Contains(screen)) throw new InvalidOperationException();
    }

    public byte[] Next()
    {
        Verify();
        encoder ??= new HD(new(screen.X,screen.Y,screen.W,screen.H));
        using var output=new MemoryStream();
        encoder.Encode(output,false);
        Verify();
        return output.ToArray();
    }

    public void Dispose() => encoder?.Dispose();
}
