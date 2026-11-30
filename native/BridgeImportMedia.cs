using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public sealed partial class StudioWorkspace
    {
        internal const long IngestLimit=512L*1024*1024;
        internal const string AssetPattern=@"\AOriginals/[a-f0-9]{64}\.(?:jpg|jpeg|png|tif|tiff|heic|heif|nef|nrw|cr2|cr3|crw|arw|sr2|srf|raf|rw2|orf|dng)\z";
        internal string ImportMedia(string staged,string name)
        {
            string ext=Path.GetExtension(name).ToLowerInvariant();
            string channel=Path.GetDirectoryName(Path.GetDirectoryName(databasePath));
            using(var stagedFile=new OriginalFile(staged))
            {
                if(stagedFile.Bytes<=0||stagedFile.Bytes>IngestLimit)throw new InvalidDataException("单个拖入文件最多为 512 MiB。");
                string hash=HexDigest(Convert.FromBase64String(stagedFile.Digest()));
                string asset="Originals/"+hash+ext;
                if(!Regex.IsMatch(asset,AssetPattern))throw new InvalidDataException("此格式无法导入图库。");
                var info=Imaging.Inspect(staged);
                string path=Path.GetFullPath(Path.Combine(channel,asset));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                string temp=Path.Combine(Path.GetDirectoryName(path),"."+NewId()+".part");
                if(!File.Exists(path))
                {
                    try{
                        File.Copy(staged,temp,false);
                        try{File.Move(temp,path);}catch(IOException){if(!File.Exists(path))throw;}
                    }finally{if(File.Exists(temp))File.Delete(temp);}
                }
                using(var owned=new OriginalFile(path)){
                    if(owned.Digest()!=stagedFile.Digest())throw new IOException("图库内的原片副本校验失败。");
                    return RegisterPhoto(path,owned,info,true,asset,name);
                }
            }
        }
    }

    internal sealed partial class StudioBridge
    {
        private sealed class Ingest : IDisposable
        {
            internal string Ticket,Path,Name;
            internal long Expected;
            internal FileStream Output;
            public void Dispose(){if(Output!=null)Output.Dispose();if(File.Exists(Path))File.Delete(Path);}
        }
        private Ingest ingest;
        private string SafeMediaName(string name)
        {
            if(name!=Path.GetFileName(name)||name.Length>255||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||!extensions.Contains(Path.GetExtension(name)))
                throw new ArgumentException("此格式无法导入图库。");
            return name;
        }
        private string StagePath(string ext)
        {
            string dir=Path.Combine(channelDirectory,"Cache","Import");
            Directory.CreateDirectory(dir);return Path.Combine(dir,Guid.NewGuid().ToString("N")+ext);
        }
        private async Task<object> IngestAction(string method,Dictionary<string,object> args)
        {
            if(method=="pasteImage")
            {
                var clipboard=System.Windows.Clipboard.GetDataObject();
                if(clipboard==null)throw new InvalidDataException("剪贴板中没有可导入的照片。");
                if(clipboard.GetDataPresent(System.Windows.DataFormats.FileDrop))
                {
                    string[] paths=(string[])clipboard.GetData(System.Windows.DataFormats.FileDrop);
                    var photos=paths.Where(p=>!p.StartsWith(@"\\")&&extensions.Contains(Path.GetExtension(p))).ToArray();
                    if(photos.Length==0)throw new InvalidDataException("剪贴板中没有可导入的照片。");
                    var errors=new List<string>();int added=0;
                    await Task.Run(()=>{foreach(string p in photos){
                        closing.Token.ThrowIfCancellationRequested();
                        string stage=StagePath(Path.GetExtension(p));
                        try{using(var source=WorkspacePaths.OpenRead(p,FileShare.Read)){
                            if(source.Length>StudioWorkspace.IngestLimit)throw new InvalidDataException("单个拖入文件最多为 512 MiB。");
                            using(var output=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None))source.CopyTo(output);
                        }work.ImportMedia(stage,SafeMediaName(Path.GetFileName(p)));added++;}
                        catch(Exception ex){errors.Add(Path.GetFileName(p)+" · "+LocalMessage(ex.GetBaseException().Message,"importFiles"));}
                        finally{if(File.Exists(stage))File.Delete(stage);}
                    }});
                    if(added==0)throw new InvalidDataException(String.Join("\n",errors.Take(8)));
                    var snap=Snapshot();snap["importErrors"]=errors;return snap;
                }
                string temp=StagePath(".png");
                try{
                    using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    {
                        var png=clipboard.GetData("PNG") as Stream;
                        if(png!=null){
                            if(png.CanSeek){if(png.Length>StudioWorkspace.IngestLimit)throw new InvalidDataException("单个拖入文件最多为 512 MiB。");png.Position=0;}
                            byte[] chunk=new byte[65536];int n;
                            while((n=png.Read(chunk,0,chunk.Length))!=0){if(output.Length+n>StudioWorkspace.IngestLimit)throw new InvalidDataException("单个拖入文件最多为 512 MiB。");output.Write(chunk,0,n);}
                        }
                        else{
                            var image=System.Windows.Clipboard.GetImage();
                            if(image==null)throw new InvalidDataException("剪贴板中没有可导入的照片。");
                            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(image));enc.Save(output);
                        }
                    }
                    await Task.Run(()=>work.ImportMedia(temp,"Clipboard-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".png"));return Snapshot();
                }finally{if(File.Exists(temp))File.Delete(temp);}
            }
            if(method=="mediaBegin")
            {
                string name=SafeMediaName(TextOf(args,"name"));long size=Convert.ToInt64(args["size"]);
                if(size<1||size>StudioWorkspace.IngestLimit)throw new ArgumentException("单个拖入文件最多为 512 MiB。");
                if(ingest!=null)throw new InvalidOperationException("正在导入另一张照片。");
                string path=StagePath(Path.GetExtension(name));
                ingest=new Ingest{Ticket=Guid.NewGuid().ToString("N"),Name=name,Expected=size,Path=path,Output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)};
                return ingest.Ticket;
            }
            var job=ingest;
            if(job==null||job.Ticket!=TextOf(args,"ticket"))throw new InvalidOperationException("此次导入已结束。");
            if(method=="mediaChunk")
            {
                var bytes=Convert.FromBase64String(TextOf(args,"bytes"));
                if(bytes.Length==0||bytes.Length>128*1024||job.Output.Position!=Convert.ToInt64(args["offset"])||job.Output.Position+bytes.Length>job.Expected)
                    throw new InvalidDataException("导入数据不完整。");
                job.Output.Write(bytes,0,bytes.Length);return true;
            }
            ingest=null;
            using(job){
                if(method=="mediaCancel")return true;
                if(job.Output.Position!=job.Expected)throw new InvalidDataException("导入数据不完整。");
                job.Output.Dispose();job.Output=null;
                await Task.Run(()=>work.ImportMedia(job.Path,job.Name));return Snapshot();
            }
        }
    }
}
