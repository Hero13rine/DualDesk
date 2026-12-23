using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Devices;

sealed class ClipboardBridge : IDisposable
{
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    readonly Link link;
    readonly Dispatcher dispatcher;
    readonly ApplicationPaste applicationPaste;
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    uint baseline;
    uint? incomingBaseline;
    Snapshot previous;
    public ClipboardBridge(Link service, Dispatcher ui)
    {
        link = service;
        dispatcher = ui;
        applicationPaste=new(service);
        previous = link.View();
        link.Receiving += Begin;
        link.Received += Receive;
        link.Changed += Update;
        timer.Tick += (_,_) => Poll();
    }

    void Update(Snapshot next) => dispatcher.InvokeAsync(() => {
        applicationPaste.Update(next);
        if(previous.Sharing.SequenceEqual(next.Sharing) && previous.FileClipboard?.Send==next.FileClipboard?.Send &&
            previous.FileClipboard?.Receive==next.FileClipboard?.Receive &&
            previous.FileClipboard?.SendGroup==next.FileClipboard?.SendGroup &&
            previous.FileClipboard?.ReceiveGroup==next.FileClipboard?.ReceiveGroup)return;
        previous = next;
        timer.Stop();
        bool files=next.FileClipboard is {Send.Length:>0} or {Receive.Length:>0};
        if(next.Sharing.Count==0 && !files)return;
        baseline=GetClipboardSequenceNumber();
        if(files || next.Sharing.Keys.Any(k=>k.StartsWith("发送")))timer.Start();
    });

    internal static byte[]? FilePath(IDataObject item,string[] formats,bool groups,out bool batch)
    {
        batch=false;
        if(!ClipboardFormats.PlainFiles(formats) || item.GetData(DataFormats.FileDrop,false) is not string[] paths ||
            paths.Length is 0 or >128 || !groups && paths.Length!=1)return null;
        foreach(string path in paths){
            if(string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
                path.StartsWith(@"\\") || path.StartsWith("//") || path.Contains('\0') ||
                new DriveInfo(Path.GetPathRoot(path)!).DriveType==DriveType.Network)return null;
        }
        batch=groups && (paths.Length>1 || Directory.Exists(paths[0]));
        return batch ? JsonSerializer.SerializeToUtf8Bytes(paths) : Encoding.UTF8.GetBytes(paths[0]);
    }

    void Poll()
    {
        if(applicationPaste.Publishing)return;
        var count = GetClipboardSequenceNumber();
        if(applicationPaste.Owns(count)){baseline=count;return;}
        if (baseline == count) return;
        baseline = count;
        var current=link.View();
        var sessions=current.Sharing;
        var files=current.FileClipboard;
        if(!sessions.SequenceEqual(previous.Sharing) || files?.Send!=previous.FileClipboard?.Send ||
            files?.Receive!=previous.FileClipboard?.Receive || files?.SendGroup!=previous.FileClipboard?.SendGroup ||
            files?.ReceiveGroup!=previous.FileClipboard?.ReceiveGroup)return;
        if(files is not {Send.Length:>0} && !sessions.Keys.Any(d=>d.StartsWith("发送"))){
            // A receive-only subscription watches only the sequence number.
            if(files?.Incoming!=null)link.Run(new("discardFileReference","",files.Receive));
            return;
        }
        try
        {
            var item = Clipboard.GetDataObject();
            var types = item?.GetFormats(false) ?? [];
            if(files is {Send.Length:>0} && item!=null && FilePath(item,types,files.SendGroup!="",out bool batch) is {} path){
                if(GetClipboardSequenceNumber()==count)
                    link.Run(new("copy",batch?"发送多项":"发送文件",batch?files.SendGroup:files.Send,path));
                return;
            }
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
        if(applicationPaste.Owns(incomingBaseline.Value))baseline=incomingBaseline.Value;
    });
    void Receive(Transfer transfer) => dispatcher.InvokeAsync(() => {
        bool Current() => link.View().Sharing.TryGetValue(transfer.Direction,out var key) && key == transfer.Session;
        var expected = incomingBaseline;
        incomingBaseline = null;
        if(transfer.Direction is "接收文件" or "接收多项"){
            var state=link.View();
            if(state.FileClipboard is not {} files)return;
            if((transfer.Direction=="接收多项" ? files.ReceiveGroup:files.Receive)!=transfer.Session)return;
            var sequence=GetClipboardSequenceNumber();
            if(expected!=sequence || baseline!=sequence)Poll();
            else if(transfer.Direction=="接收文件" && files.Native)applicationPaste.Publish(state,sequence);
            return;
        }
        if (!Current() || expected != GetClipboardSequenceNumber()) return;
        if (baseline != GetClipboardSequenceNumber() && (previous.Sharing.Keys.Any(d=>d.StartsWith("发送")) || previous.FileClipboard is {Send.Length:>0}))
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
        applicationPaste.Dispose();
        link.Receiving -= Begin;
        link.Received -= Receive;
        link.Changed -= Update;
    }
}
