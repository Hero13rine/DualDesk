using System;
using System.Linq;

namespace Devices;

internal static class ClipboardFormats
{
    // Only read portable data. A native format can coexist with arbitrary editor metadata.
    public static bool HasText(string[] formats) =>
        formats.Any(f => f is "UnicodeText" or "Text" or "OEMText");

    public static bool TryClassify(string[] formats, out bool image)
    {
        image = formats.Any(f => f is "Bitmap" or "PNG" or "DeviceIndependentBitmap" or "Format17" or "Dib" or "DibV5");
        if (!image && !HasText(formats)) return false;
        return !formats.Any(f => f.ToLowerInvariant() is
            "filedrop" or "filename" or "filenamew" or "filecontents" or "filegroupdescriptor" or
            "filegroupdescriptorw" or "shell idlist array" or "excludeclipboardcontentfrommonitorprocessing"
            or "canincludeinclipboardhistory" or "canuploadtocloudclipboard" or "clipboard viewer ignore"
            || f.Contains("password",StringComparison.OrdinalIgnoreCase)
            || f.Contains("sensitive",StringComparison.OrdinalIgnoreCase)
            || f.Contains("confidential",StringComparison.OrdinalIgnoreCase));
    }
}
