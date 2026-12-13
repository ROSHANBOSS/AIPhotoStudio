using System;
using System.Collections;
using System.Collections.Generic;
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
    internal static class PhotoCollage
    {
        internal static Int32Rect[] Cells(string layout,int count,int size)
        {
            if(count<2||count>4||size<1||size>1600)throw new ArgumentException("请选择 2 至 4 张照片。");
            var boxes=new Int32Rect[count];
            for(int i=0;i<count;i++){
                switch(layout){
                    case "row": boxes[i]=new Int32Rect(i*size,0,size,size);break;
                    case "stack": boxes[i]=new Int32Rect(0,i*size,size,size);break;
                    case "grid":
                        boxes[i]=new Int32Rect(i%2*size,i/2*size,count==3&&i==2?size*2:size,size);break;
                    default:throw new ArgumentException("请选择有效的拼图排列。");
                }
            }
            return boxes;
        }
        internal static BitmapSource Compose(Int32Rect[] boxes,Func<int,BitmapSource> read,double[] x,double[] y,CancellationToken cancel)
        {
            var result=new WriteableBitmap(boxes.Max(r=>r.X+r.Width),boxes.Max(r=>r.Y+r.Height),96,96,PixelFormats.Rgba64,null);
            for(int i=0;i<boxes.Length;i++){
                cancel.ThrowIfCancellationRequested();var rect=boxes[i];
                var target=new ExportCanvas{Width=rect.Width,Height=rect.Height,X=x[i],Y=y[i]};
                var tile=target.Apply(read(i),cancel);
                int stride=rect.Width*8;var pixels=new byte[stride*Math.Min(rect.Height,64)];
                for(int top=0;top<rect.Height;top+=64){
                    cancel.ThrowIfCancellationRequested();int rows=Math.Min(64,rect.Height-top);
                    tile.CopyPixels(new Int32Rect(0,top,rect.Width,rows),pixels,stride,0);
                    result.WritePixels(new Int32Rect(rect.X,rect.Y+top,rect.Width,rows),pixels,stride,0);
                }
            }
            result.Freeze();return result;
        }
    }
    internal sealed partial class StudioBridge
    {
        private CancellationTokenSource collagePreviewJob;
        private async Task<object> CollageAction(string method,Dictionary<string,object> args)
        {
            var list=args["cells"] as IList;
            bool paper=false;
#if !STABLE
            paper=TextOf(args,"layout")=="print";
#endif
            if(list==null||list.Count<(paper?1:2)||list.Count>4)throw new ArgumentException("请选择 2 至 4 张照片。");
            var raw=list.Cast<object>().Select(Map).ToArray();
            var photos=raw.Select(work.SetPhotoAt).ToArray();
            if(photos.Select(p=>p.Id).Distinct().Count()!=photos.Length)throw new ArgumentException("请选择不同的照片或编辑版本。");
            var x=raw.Select(m=>ExportCanvas.Fraction(m,"x")).ToArray();
            var y=raw.Select(m=>ExportCanvas.Fraction(m,"y")).ToArray();
            bool save=method=="collageExport";
            int size=ExportSettings.ReadInteger(args,"size",800,320,1600);
            var boxes=paper?null:PhotoCollage.Cells(TextOf(args,"layout"),photos.Length,save?size:192);
#if !STABLE
            var page=paper?new PrintLayout(TextOf(args,"paper"),photos.Length,
                ExportSettings.ReadInteger(args,"margin",5,0,20),ExportSettings.ReadInteger(args,"gap",3,0,12),
                TextOf(args,"orientation")=="landscape",TextOf(args,"fit")=="pad",ExportSettings.ReadInteger(args,"bleed",0,0,3)):null;
#endif
            var check=new Action(delegate{
                foreach(var p in photos)work.CheckSetPhoto(p.Id,p.Revision);
                work.EnsureNoPrivacyDrafts(photos.Select(p=>p.Id));
            });
            check();
            string target=null,format=TextOf(args,"format");
            if(save){
                if(format!="jpeg"&&format!="png")throw new ArgumentException("请选择 JPEG 或 PNG。");
                string ext=format=="png"?"png":"jpg";
                using(var dialog=new SaveFileDialog{Title=L("另存分享拼图","Save collage as"),Filter=ext.ToUpperInvariant()+"|*."+ext,DefaultExt=ext,
                    FileName=L("分享拼图","Collage"),InitialDirectory=work.LastOutputDirectory(),AddExtension=true,OverwritePrompt=false}){
                    if(dialog.ShowDialog(owner)!=DialogResult.OK)return new {cancelled=true};
                    target=dialog.FileName;
                    if(!new ExportSettings{Format=format}.Accepts(target))throw new ArgumentException("文件后缀与所选导出格式不一致，请重新选择文件名。");
                }
            }
            using(var stop=CancellationTokenSource.CreateLinkedTokenSource(closing.Token)){
                // Restoring a crop can queue an identical debounced preview while
                // the explicit face request is still reading its source.
                bool autoPreview=!save;
#if !STABLE
                if(paper&&args.ContainsKey("focusCell"))autoPreview=false;
#endif
                if(autoPreview){if(collagePreviewJob!=null)collagePreviewJob.Cancel();collagePreviewJob=stop;}
                try{return await Task.Run<object>(delegate{
                    var handles=new List<FileStream>();
                    try{
                        foreach(var photo in photos)handles.Add(WorkspacePaths.OpenRead(photo.Path,FileShare.Read));
                        check();
                        var fingerprints=photos.Select(p=>BodyAssets.SourceDigest(p.Path)).ToArray();
                        if(save&&raw.Where((m,i)=>TextOf(m,"source")!=fingerprints[i]).Any())
                            throw new InvalidOperationException("原片已变化，请重新预览拼图。");
                        Func<int,BitmapSource> render=i=>Imaging.Render(photos[i].Path,photos[i].Values,save?0:1024,stop.Token);
                        BitmapSource image;
#if !STABLE
                        // Use the edited, oriented and privacy-checked image for
                        // positioning. Its full-frame landmarks never leave the UI.
                        if(!save&&page!=null&&args.ContainsKey("focusCell")){
                            int index=ExportSettings.ReadInteger(args,"focusCell",0,0,photos.Length-1);
                            var cell=page.Cells[index];
                            var photo=render(index);
                            check();
                            return new {preview=EncodeFrame(photo,false,stop.Token),source=fingerprints[index],
                                aspect=(double)cell.Width/cell.Height};
                        }
                        if(page!=null)image=page.Render(render,x,y,save,stop.Token);
                        else
#endif
                        image=PhotoCollage.Compose(boxes,render,x,y,stop.Token);
                        check();
                        if(!save)return new {preview=EncodeFrame(image,false,stop.Token),sources=fingerprints};
                        var info=Imaging.WriteOutput(photos[0].Path,target,()=>image,stop.Token,0,92,null,"srgb",null,f=>check());
                        return new {path=target,width=info.width,height=info.height,bytes=info.bytes};
                    }finally{foreach(var stream in handles)stream.Dispose();}
                },stop.Token);}
                finally{if(collagePreviewJob==stop)collagePreviewJob=null;}
            }
        }
    }
}
