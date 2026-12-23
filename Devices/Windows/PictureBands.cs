using System;
using System.Buffers.Binary;
using System.IO;

namespace Devices;

// DDH1 uses zero-length bands to reuse the previous frame of this session.
// Validate the complete packet before modifying the destination bitmap.
internal static class PictureBands
{
    public static ArraySegment<byte>[] Parse(byte[] data,MonitorRect screen,bool hasPrevious)
    {
        if(data.Length<24 || !data.AsSpan().StartsWith("DDH1"u8) ||
           screen.W is <1 or >4096 || screen.H is <4 or >4096 || screen.H%4!=0 ||
           BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(4))!=screen.W ||
           BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(6))!=screen.H)
            throw new InvalidDataException();
        int offset=8;
        var bands=new ArraySegment<byte>[4];
        for(int i=0;i<bands.Length;i++){
            if(data.Length-offset<4) throw new InvalidDataException();
            int size=BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(offset));
            offset+=4;
            if(size<0 || size>data.Length-offset || size==0 && !hasPrevious)
                throw new InvalidDataException();
            bands[i]=new(data,offset,size);
            offset+=size;
        }
        if(offset!=data.Length) throw new InvalidDataException();
        return bands;
    }
}
