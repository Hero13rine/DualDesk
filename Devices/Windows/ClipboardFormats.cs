using System;
using System.Linq;

namespace Devices;

internal static class ClipboardFormats
{
    public static bool TryClassify(string[] formats, out bool image)
    {
        bool nativeBitmap = formats.Contains("Bitmap", StringComparer.Ordinal);
        image = nativeBitmap || formats.Any(f => f is "PNG" or "DeviceIndependentBitmap" or "Format17" or "Dib" or "DibV5");
        // WPF advertises managed aliases alongside the native bitmap. Never read
        // those objects, and never accept the aliases without a native bitmap.
        return formats.Length != 0 && formats.All(f => f switch
        {
            "Text" or "UnicodeText" or "System.String" or "OEMText" or "Locale" or
            "HTML Format" or "Rich Text Format" or "Bitmap" or "DeviceIndependentBitmap" or
            "Format17" or "PNG" or "Dib" or "DibV5" => true,
            "System.Drawing.Bitmap" or "System.Windows.Media.Imaging.BitmapSource" => nativeBitmap,
            _ => false
        });
    }
}
