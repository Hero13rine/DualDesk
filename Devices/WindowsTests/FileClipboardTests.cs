#nullable enable
using Devices;
using System.IO;
using System.Text;
using System.Windows;

static class FileClipboardTests
{
    public static void Run()
    {
        byte[]? Read(IDataObject value)=>ClipboardBridge.FilePath(value,value.GetFormats(false),false,out _);
        var source=new DataObject();
        var path=Path.Combine(Path.GetTempPath(),"合成 文件.txt");
        source.SetFileDropList(new(){path});
        if(!Encoding.UTF8.GetBytes(path).SequenceEqual(Read(source) ?? []))throw new Exception("file drop missing");
        source.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(),false);
        if(Read(source)!=null)throw new Exception("concealed item offered");
        foreach(var names in new[]{new[]{path,path},new[]{@"\\server\share\file.txt"},new[]{"relative.txt"}}){
            var item=new DataObject();
            item.SetData(DataFormats.FileDrop,names,false);
            if(Read(item)!=null)throw new Exception("non-local or multiple files accepted");
        }
        byte[]? Group(IDataObject value){
            var bytes=ClipboardBridge.FilePath(value,value.GetFormats(false),true,out bool group);
            return group?bytes:null;
        }
        var selection=new DataObject();
        var dir=Directory.CreateTempSubdirectory("DualDeskCopy-");
        try{
            string[] chosen=[path,dir.FullName];
            selection.SetData(DataFormats.FileDrop,chosen,false);
            if(Read(selection)!=null ||
               !chosen.SequenceEqual(System.Text.Json.JsonSerializer.Deserialize<string[]>(Group(selection)!)!))
                throw new Exception("multi-selection");
            var single=new DataObject();
            single.SetData(DataFormats.FileDrop,new[]{dir.FullName},false);
            if(System.Text.Json.JsonSerializer.Deserialize<string[]>(Group(single)!)!.Single()!=dir.FullName)
                throw new Exception("folder");
            selection.SetData("ExcludeClipboardContentFromMonitorProcessing",new MemoryStream(),false);
            if(Group(selection)!=null)throw new Exception("private batch");
        }finally{dir.Delete();}
        Console.WriteLine("PASS opt-in WPF multi-selection, one folder and concealed batch");
        var promise=new DataObject();
        promise.SetFileDropList(new(){path});
        promise.SetData("FileGroupDescriptorW",new MemoryStream(),false);
        if(Read(promise)!=null)throw new Exception("forwarded a virtual file");
        Console.WriteLine("PASS WPF single local file, privacy marker, multiple, UNC and promises, no system clipboard");
    }
}
