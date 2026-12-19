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
        switch(e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.SessionLogoff: link.Run(new("suspend","lock")); break;
            case SessionSwitchReason.SessionUnlock: link.Run(new("resume","lock")); break;
            case SessionSwitchReason.ConsoleDisconnect:
            case SessionSwitchReason.RemoteDisconnect: link.Run(new("suspend","session")); break;
            case SessionSwitchReason.ConsoleConnect:
            case SessionSwitchReason.RemoteConnect: link.Run(new("resume","session")); break;
        }
    }
    void Power(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) link.Run(new("suspend","sleep"));
        if (e.Mode == PowerModes.Resume) link.Run(new("resume","sleep"));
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
            if (image && sessions.TryGetValue("发送图片", out var imageToken))
            {
                var bytes = ReadImage(item!,types);
                if (bytes != null)
                {
                    if (GetClipboardSequenceNumber() == count) link.Run(new("copy","发送图片",imageToken,bytes));
                    return;
                }
            }
            bool textAvailable = ClipboardFormats.HasText(types);
            if (textAvailable && sessions.TryGetValue("发送文本", out var textToken))
            {
                var text = Clipboard.GetText(TextDataFormat.UnicodeText);
                if (text.Length == 0) text = Clipboard.GetText(TextDataFormat.Text);
                if (text.Length is > 0 and <= 262144 && !text.Contains('\0'))
                {
                    if (GetClipboardSequenceNumber() == count)
                        link.Run(new("copy","发送文本",textToken,Encoding.UTF8.GetBytes(text)));
                    return;
                }
            }
            Skip(image && !sessions.ContainsKey("发送图片") ? "发送图片" :
                textAvailable && !sessions.ContainsKey("发送文本") ? "发送文本" : "");
        }
        catch (Exception) { Skip(); }
    }

    static byte[]? ReadImage(IDataObject item,string[] types)
    {
        foreach (bool png in new[]{true,false})
        {
            try
            {
                BitmapSource? source;
                if (png)
                {
                    if (!types.Contains("PNG") || item.GetData("PNG",false) is not MemoryStream stream ||
                        stream.Length > 16777216) continue;
                    stream.Position = 0;
                    source = new PngBitmapDecoder(stream,BitmapCreateOptions.IgnoreColorProfile,
                        BitmapCacheOption.OnDemand).Frames[0];
                }
                else source = Clipboard.GetImage();
                if (source == null || !Valid(source)) continue;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                using var buffer = new MemoryStream();
                encoder.Save(buffer);
                if (buffer.Length <= 4194304) return buffer.ToArray();
            }
            catch (Exception) { /* A second native representation may still work. */ }
        }
        return null;
    }

    static bool Valid(BitmapSource source) => source.PixelWidth is > 0 and <= 8192 &&
        source.PixelHeight is > 0 and <= 8192 && source.PixelWidth * source.PixelHeight <= 16777216;
    void Skip(string direction = "") => link.Run(new("skip",direction));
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
