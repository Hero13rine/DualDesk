using System;
using System.Linq;

namespace Devices;

internal static class ClipboardFormats
{
    // Only read portable data. A native format can coexist with arbitrary editor metadata.
    public static bool HasText(string[] formats) =>
        formats.Any(f => f is "UnicodeText" or "Text" or "OEMText");

    static bool Private(string f) => f.ToLowerInvariant() is
        "filecontents" or "filegroupdescriptor" or "filegroupdescriptorw" or
        "excludeclipboardcontentfrommonitorprocessing" or "canincludeinclipboardhistory" or
        "canuploadtocloudclipboard" or "clipboard viewer ignore"
        || f.Contains("password",StringComparison.OrdinalIgnoreCase)
        || f.Contains("sensitive",StringComparison.OrdinalIgnoreCase)
        || f.Contains("confidential",StringComparison.OrdinalIgnoreCase)
        || f.Contains("concealed",StringComparison.OrdinalIgnoreCase);

    public static bool PlainFiles(string[] formats)=>formats.Contains("FileDrop") && !formats.Any(Private);

    // Explorer also advertises promised content alongside actual HDROP
    // paths. Ignore those formats only for a native Shell drag. Never read
    // promised bytes or let the Shell formats override a privacy marker.
    public static bool DragFiles(string[] formats)=>PlainFiles(formats) ||
        formats.Contains("FileDrop") && formats.Contains("Shell IDList Array") &&
        !formats.Any(f=>Private(f) && f.ToLowerInvariant() is not
            ("filecontents" or "filegroupdescriptor" or "filegroupdescriptorw"));

    public static bool TryClassify(string[] formats, out bool image)
    {
        image = formats.Any(f => f is "Bitmap" or "PNG" or "DeviceIndependentBitmap" or "Format17" or "Dib" or "DibV5");
        if (!image && !HasText(formats)) return false;
        return !formats.Any(f=>Private(f) || f.ToLowerInvariant() is
            "filedrop" or "filename" or "filenamew" or "shell idlist array");
    }
}
