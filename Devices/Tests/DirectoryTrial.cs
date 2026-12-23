using Devices;

static class DirectoryTrial
{
    internal static void Run(){
        if(!LocalEntry.Supported)return;
        var temp=Directory.CreateTempSubdirectory("DualDeskFolderLocation-");
        try{
            var root=LocalEntry.Canonical(temp.FullName);
            var child=Path.Combine(root,"接收 01","子目录 #1");
            Directory.CreateDirectory(child);
            var id=LocalEntry.Inspect(child,true);
            var found=id.DirectoryPath(root);
            if(found!=child || LocalEntry.Inspect(found,true)!=id)throw new IOException("path mismatch");
            Console.WriteLine("PASS local subfolder retrieved by ID with Unicode and spaces");
            string renamed=Path.Combine(root,"renamed");
            Directory.Move(child,renamed);
            Directory.CreateDirectory(child);
            if(id.DirectoryPath(root)!=renamed || LocalEntry.Inspect(child,true)==id)throw new IOException("replaced");
            Console.WriteLine("PASS folder ID follows original after rename without adopting replacement");
        }finally{temp.Delete(true);}
    }
}
