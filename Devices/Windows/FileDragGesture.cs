using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;

namespace Devices;

// This object owns a single local drag, never an injected mouse button.
// Native callbacks and the authenticated link may arrive in different orders.
sealed class FileDragGesture
{
    readonly Action<Command> send;
    readonly string session;
    readonly DragChoice selection;
    internal sealed record DragChoice(string[] Paths,bool Batch);
    readonly DragSeam seam;
    public string Token {get;}=Guid.NewGuid().ToString("N");
    public Offset Anchor {get;}
    public Offset Home {get;}
    public DragPoint Point {get;private set;}
    public int Step {get;private set;}=1;
    public bool Ready {get;private set;}
    public bool Returning {get;init;}
    public bool FinishAtPointer {get;set;}
    bool began,ended;
    internal bool Began=>began;
    internal DragPoint? Project(int x,int y)=>seam.Project(x,y);

    public static DragChoice? Read(IDataObject data,DragDropEffects allowed,bool groups)
    {
        try{
            if(!allowed.HasFlag(DragDropEffects.Copy) || !ClipboardFormats.DragFiles(data.GetFormats(false)) ||
                !data.GetDataPresent(DataFormats.FileDrop,false) ||
                data.GetData(DataFormats.FileDrop,false) is not string[] { Length:>0 and <=128 } files ||
                files.Length>1 && !groups)return null;
            var paths=new string[files.Length];
            bool batch=files.Length>1;
            for(int i=0;i<files.Length;i++){
                string file=files[i];
                if(string.IsNullOrWhiteSpace(file) || !Path.IsPathFullyQualified(file) || file.StartsWith(@"\\") ||
                    file.StartsWith("//") || new DriveInfo(Path.GetPathRoot(file)!).DriveType==DriveType.Network)return null;
                var flags=File.GetAttributes(file);
                if((flags&(FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.System|FileAttributes.Hidden))!=0)
                    return null;
                if(flags.HasFlag(FileAttributes.Directory)){
                    if(!groups)return null;
                    batch=true;
                }else if(!batch && new FileInfo(file).Length>64L*1024*1024)return null;
                paths[i]=Path.TrimEndingDirectorySeparator(Path.GetFullPath(file));
            }
            if(paths.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=paths.Length)return null;
            return new(paths,batch);
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
            or COMException or InvalidOperationException or System.Security.SecurityException){return null;}
    }

    public FileDragGesture(DragSeam seam,int x,int y,string session,DragChoice selection,Action<Command> send)
    {
        this.seam=seam;
        this.session=session;
        this.selection=selection;
        this.send=send;
        Anchor=seam.Anchor(x,y);
        Point=seam.Project(Anchor.X,Anchor.Y) ?? throw new ArgumentOutOfRangeException(nameof(seam));
        var from=seam.From;
        Home=seam.Edge switch {
            "right"=>new(from.X+from.W-26,y),"left"=>new(from.X+25,y),
            "bottom"=>new(x,from.Y+from.H-26),_=>new(x,from.Y+25)
        };
    }
    public void Begin()
    {
        if(began || ended)return;
        began=true;
        send(new("dragStart",Token,session,JsonSerializer.SerializeToUtf8Bytes(
            new{Point.Screen,Point.X,Point.Y,Returning,Path=selection.Batch?null:selection.Paths[0],
                Paths=selection.Batch?selection.Paths:null})));
    }
    public void Update(DragView? view)=>Ready=began && !ended && view is {Ready:true,Released:false} &&
        view.File.Token==Token && view.Point==Point && view.Step==Step;
    public bool Move(int x,int y)
    {
        if(!began || ended || seam.Project(x,y) is not {} next)return false;
        if(next==Point)return true;
        Point=next;
        Ready=false;
        Step++;
        send(new("dragMove",Token,session,JsonSerializer.SerializeToUtf8Bytes(Point)));
        return true;
    }
    public void Pulse(){if(began && !ended)send(new("dragPulse",Token,session));}
    public void Cancel()
    {
        if(ended)return;
        ended=true;
        Ready=false;
        if(began)send(new("dragCancel",Token,session));
    }
    public bool Drop(int x,int y,DragChoice? current)
    {
        if(!began || ended || current==null || selection.Batch!=current.Batch ||
            !selection.Paths.SequenceEqual(current.Paths) || seam.Project(x,y) is not {} final ||
            !FinishAtPointer && (!Ready || final!=Point)){Cancel();return false;}
        Point=final;
        ended=true;
        send(new("dragRelease",Token,session,JsonSerializer.SerializeToUtf8Bytes(Point)));
        return true;
    }
}
