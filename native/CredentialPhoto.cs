#if !STABLE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    // Local, user-supplied requirements. They are not an official standards
    // registry and changing them never modifies a saved photo.
    internal sealed class PhotoRequirement
    {
        public string id,region,purpose,source,date,format,background;
        public int revision,width,height,minBytes,maxBytes,tolerance;

        private static string Field(Dictionary<string,object> fields,string key,int max)
        {
            string text=(StudioBridge.TextOf(fields,key)??"").Trim();
            if(text.Length>max||text.Any(Char.IsControl))throw new ArgumentException("请检查规格文字的长度和换行。");
            return text;
        }

        internal static PhotoRequirement Read(Dictionary<string,object> fields)
        {
            var item=new PhotoRequirement{
                region=Field(fields,"region",64),purpose=Field(fields,"purpose",96),
                source=Field(fields,"source",512),date=Field(fields,"date",10),
                format=Field(fields,"format",8),background=Field(fields,"background",7),
                width=StudioBridge.ExportSettings.ReadInteger(fields,"width",0,1,65535),
                height=StudioBridge.ExportSettings.ReadInteger(fields,"height",0,1,65535),
                minBytes=StudioBridge.ExportSettings.ReadInteger(fields,"minBytes",0,0,500000000),
                maxBytes=StudioBridge.ExportSettings.ReadInteger(fields,"maxBytes",0,0,500000000),
                tolerance=StudioBridge.ExportSettings.ReadInteger(fields,"tolerance",12,0,64)
            };
            if(item.width==0||item.height==0||(long)item.width*item.height>80000000)
                throw new ArgumentException("请填写有效的证件照宽高，最多 8000 万像素。");
            if(item.format!="jpeg"&&item.format!="png"&&item.format!="tiff")throw new ArgumentException("不支持的成品格式。");
            if(item.maxBytes>0&&item.minBytes>item.maxBytes)throw new ArgumentException("文件下限不能大于上限。");
            if(item.background.Length!=0&&!System.Text.RegularExpressions.Regex.IsMatch(item.background,@"\A#[0-9a-fA-F]{6}\z"))
                throw new ArgumentException("背景色请使用六位 RGB 颜色。");
            DateTime day;
            if(item.date.Length!=0&&!DateTime.TryParseExact(item.date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day))
                throw new ArgumentException("请填写完整的规格日期。");
            return item;
        }

        private static int Orientation(BitmapFrame frame)
        {
            try{
                var metadata=frame.Metadata as BitmapMetadata;
                if(metadata!=null){
                    string query=frame.Decoder is TiffBitmapDecoder?"/ifd/{ushort=274}":"/app1/ifd/{ushort=274}";
                    if(metadata.ContainsQuery(query))return Convert.ToInt32(metadata.GetQuery(query));
                }
                return 1;
            }catch(NotSupportedException){return 0;}
             catch(ArgumentException){return 0;}
        }

        // Decode the saved file, including its real container, instead of
        // assuming an extension, export setting or preview reflects the bytes.
        internal object Inspect(string path,CancellationToken cancel)
        {
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                cancel.ThrowIfCancellationRequested();
                var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
                string actual=decoder is JpegBitmapDecoder?"jpeg":decoder is PngBitmapDecoder?"png":decoder is TiffBitmapDecoder?"tiff":"";
                if(actual.Length==0||decoder.Frames.Count==0)throw new InvalidDataException("只支持核对 JPEG、PNG 和 TIFF 成品。");
                var frame=decoder.Frames[0];
                int w=frame.PixelWidth,h=frame.PixelHeight;
                if(w<1||h<1||(long)w*h>80000000)throw new InvalidDataException("请使用不超过 8000 万像素的成品。");
                var failures=new List<string>();
                if(w!=width||h!=height)failures.Add("像素尺寸");
                if(actual!=format)failures.Add("实际格式");
                if(stream.Length<minBytes||maxBytes>0&&stream.Length>maxBytes)failures.Add("文件大小");
                int orientation=Orientation(frame);
                if(orientation!=1)failures.Add("方向标记需复核");
                if(decoder.Frames.Count!=1)failures.Add("包含多帧");
                var samples=new List<object>();
                int total=0,mismatch=0;
                if(background.Length>0){
                    int r=Convert.ToInt32(background.Substring(1,2),16),g=Convert.ToInt32(background.Substring(3,2),16),
                        b=Convert.ToInt32(background.Substring(5,2),16);
                    var pixels=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
                    int dx=Math.Max(1,Math.Min(96,w/25)),dy=Math.Max(1,Math.Min(96,h/25));
                    var bytes=new byte[dx*dy*4];
                    foreach(int y in new[]{0,h/5})foreach(int x in new[]{0,w-dx}){
                        cancel.ThrowIfCancellationRequested();
                        pixels.CopyPixels(new Int32Rect(x,y,dx,dy),bytes,dx*4,0);
                        int different=0;
                        for(int k=0;k<bytes.Length;k+=4)
                            if(bytes[k+3]!=255||Math.Abs(bytes[k+2]-r)>tolerance||Math.Abs(bytes[k+1]-g)>tolerance||
                               Math.Abs(bytes[k]-b)>tolerance)different++;
                        samples.Add(new{x=x,y=y,width=dx,height=dy,different=different});
                        total+=dx*dy;mismatch+=different;
                    }
                    if(mismatch!=0)failures.Add("背景抽样");
                }
                return new {name=Path.GetFileName(path),width=w,height=h,format=actual,bytes=stream.Length,
                    orientation=orientation,frames=decoder.Frames.Count,samples=samples,total=total,mismatch=mismatch,failures=failures};
            }
        }
    }

    public sealed partial class StudioWorkspace
    {
        private const string RequirementPrefix="photo-requirement/v1/";
        internal object PhotoRequirements(Dictionary<string,object> args)
        {
            string action=StudioBridge.TextOf(args,"action");
            if(action!="list"&&action!="save"&&action!="remove")throw new ArgumentException("不支持的规格操作。");
            lock(gate)return db.Transaction<object>(action!="list",delegate{
                string changed=null;
                if(action!="list"){
                    var fields=StudioBridge.Map(args["item"]);
                    string key=StudioBridge.TextOf(fields,"id")??"";
                    int revision=0;
                    if(key.Length>0){
                        string serialized=(string)db.Scalar("SELECT value FROM settings WHERE name=?",RequirementPrefix+key);
                        var old=serialized==null?null:json.Deserialize<PhotoRequirement>(serialized);
                        if(old==null||old.id!=key||old.revision!=StudioBridge.ExportSettings.ReadInteger(fields,"revision",0,1,Int32.MaxValue))
                            throw new InvalidOperationException("规格已改变，请重新打开导出窗口。");
                        revision=old.revision;
                    }
                    if(action=="remove"){
                        if(key.Length==0)throw new ArgumentException("请选择待移除的规格。");
                        db.Run("DELETE FROM settings WHERE name=?",RequirementPrefix+key);
                    }else{
                        var item=PhotoRequirement.Read(fields);
                        if(item.region.Length==0||item.purpose.Length==0)throw new ArgumentException("请填写适用地区与用途。");
                        if(key.Length==0&&Convert.ToInt32(db.Scalar("SELECT count(*) FROM settings WHERE name GLOB ?",RequirementPrefix+"*"))>=96)
                            throw new InvalidOperationException("最多可保存 96 条证件照规格。");
                        item.id=changed=key.Length==0?NewId():key;item.revision=checked(revision+1);
                        db.Run("INSERT OR REPLACE INTO settings(name,value) VALUES(?,?)",RequirementPrefix+item.id,json.Serialize(item));
                    }
                }
                var list=db.Rows("SELECT value FROM settings WHERE name GLOB ? ORDER BY rowid",RequirementPrefix+"*")
                    .Select(r=>json.Deserialize<PhotoRequirement>((string)r[0])).ToArray();
                return new {items=list,selected=changed};
            });
        }
    }

    internal sealed partial class StudioBridge
    {
        private async Task<object> InspectCredentialPhoto(Dictionary<string,object> args)
        {
            Selected(args);
            var rule=PhotoRequirement.Read(Map(args["item"]));
            using(var dialog=new OpenFileDialog{Title=L("选择待核对的证件照成品","Check a saved ID photo"),
                Filter="JPEG / PNG / TIFF|*.jpg;*.jpeg;*.png;*.tif;*.tiff",CheckFileExists=true,Multiselect=false}){
                if(dialog.ShowDialog(owner)!=DialogResult.OK)return null;
                string file=dialog.FileName;
                return await Task.Run(()=>rule.Inspect(file,closing.Token),closing.Token);
            }
        }
    }
}
#endif
