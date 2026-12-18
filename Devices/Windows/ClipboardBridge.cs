using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Devices;

sealed class ClipboardBridge : IDisposable
{
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    readonly Link link;
    readonly Dispatcher dispatcher;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    uint baseline;
    uint? incomingBaseline;
    Snapshot previous;
    public ClipboardBridge(Link service, Dispatcher ui)
    {
        link = service;
        dispatcher = ui;
        previous = link.View();
        link.Receiving += Begin;
        link.Received += Receive;
        link.Changed += Update;
        timer.Tick += (_,_) => Poll();
        SystemEvents.SessionSwitch += Session;
        SystemEvents.PowerModeChanged += Power;
    }

    void Session(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff
            or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
            link.Run(new("pauseAll"));
    }
    void Power(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) link.Run(new("pauseAll"));
    }

    void Update(Snapshot next) => dispatcher.InvokeAsync(() => {
        if (previous.Sharing.SequenceEqual(next.Sharing)) return;
        previous = next;
        timer.Stop();
        if (next.Sharing.Count == 0) return;
        baseline = GetClipboardSequenceNumber();
        if (next.Sharing.Keys.Any(k => k.StartsWith("发送"))) timer.Start();
    });

    void Poll()
    {
        var count = GetClipboardSequenceNumber();
        if (baseline == count) return;
        baseline = count;
        var sessions = link.View().Sharing;
        if (!sessions.SequenceEqual(previous.Sharing) || !sessions.Keys.Any(d => d.StartsWith("发送"))) return;
        try
        {
            var item = Clipboard.GetDataObject();
            var types = item?.GetFormats(false) ?? [];
            if (!ClipboardFormats.TryClassify(types, out var image)) { Skip(); return; }
            string direction = image ? "发送图片" : "发送文本";
            if (!sessions.TryGetValue(direction, out var token)) { Skip(); return; }
            byte[] data;
            if (image)
            {
                var source = Clipboard.GetImage();
                if (source == null || !Valid(source)) { Skip(); return; }
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                using var buffer = new MemoryStream();
                encoder.Save(buffer);
                if (buffer.Length > 4194304) { Skip(); return; }
                data = buffer.ToArray();
            }
            else
            {
                var text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (text.Length is 0 or > 262144 || text.Contains('\0')) { Skip(); return; }
                data = Encoding.UTF8.GetBytes(text);
            }
            if (GetClipboardSequenceNumber() == count) link.Run(new("copy",direction,token,data));
        }
        catch (Exception) { Skip(); }
    }

    static bool Valid(BitmapSource source) => source.PixelWidth is > 0 and <= 8192 &&
        source.PixelHeight is > 0 and <= 8192 && source.PixelWidth * source.PixelHeight <= 16777216;
    void Skip() => link.Run(new("skip"));
    void Begin(Transfer transfer) => dispatcher.InvokeAsync(() => {
        incomingBaseline = GetClipboardSequenceNumber();
    });
    void Receive(Transfer transfer) => dispatcher.InvokeAsync(() => {
        bool Current() => link.View().Sharing.TryGetValue(transfer.Direction,out var key) && key == transfer.Session;
        var expected = incomingBaseline;
        incomingBaseline = null;
        if (!Current() || expected != GetClipboardSequenceNumber()) return;
        if (baseline != GetClipboardSequenceNumber() && previous.Sharing.Keys.Any(d => d.StartsWith("发送")))
        {
            Poll();
            return;
        }
        var count = GetClipboardSequenceNumber();
        try
        {
            if (transfer.Direction == "接收文本")
            {
                var text = new UTF8Encoding(false,true).GetString(transfer.Data);
                if (text.Contains('\0')) { Skip(); return; }
                if (!Current() || count != GetClipboardSequenceNumber()) return;
                Clipboard.SetText(text,TextDataFormat.UnicodeText);
            }
            else if (transfer.Direction == "接收图片")
            {
                using var input = new MemoryStream(transfer.Data);
                var decoder = new PngBitmapDecoder(input,BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.OnDemand);
                var image = decoder.Frames[0];
                if (!Valid(image)) { Skip(); return; }
                if (!Current() || count != GetClipboardSequenceNumber()) return;
                Clipboard.SetImage(image);
            }
            baseline = GetClipboardSequenceNumber();
        }
        catch (Exception) { Skip(); }
    });

    public void Dispose()
    {
        timer.Stop();
        link.Receiving -= Begin;
        link.Received -= Receive;
        link.Changed -= Update;
        SystemEvents.SessionSwitch -= Session;
        SystemEvents.PowerModeChanged -= Power;
    }
}
