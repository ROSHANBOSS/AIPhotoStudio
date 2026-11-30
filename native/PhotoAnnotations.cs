using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Imaging;
using DrawingPoint=System.Drawing.PointF;

namespace AIPhotoStudio
{
    internal sealed class PhotoAnnotation
    {
        public string kind {get;set;}
        public string text {get;set;}
        public string color {get;set;}
        public double x {get;set;}
        public double y {get;set;}
        public double endX {get;set;}
        public double endY {get;set;}
        internal PhotoAnnotation Copy(){return (PhotoAnnotation)MemberwiseClone();}
    }

    internal static class PhotoAnnotations
    {
        internal static void Check(PhotoAnnotation[] marks)
        {
            if(marks==null)return;
            if(marks.Length>32)throw new InvalidDataException("每张照片最多 32 个标注。");
            foreach(var m in marks){
                if(m==null||!new[]{"text","arrow","box"}.Contains(m.kind)||m.color==null||
                    !System.Text.RegularExpressions.Regex.IsMatch(m.color,@"\A#[0-9a-fA-F]{6}\z")||
                    new[]{m.x,m.y,m.endX,m.endY}.Any(v=>!(v>=0&&v<=1)))
                    throw new InvalidDataException("标注类型、颜色或位置无效。");
                if(m.kind=="text"&&(String.IsNullOrWhiteSpace(m.text)||m.text.Length>160||m.text.Any(Char.IsControl)))
                    throw new InvalidDataException("请输入 1 至 160 个可见字符。");
                if(m.kind=="arrow"?Math.Abs(m.x-m.endX)+Math.Abs(m.y-m.endY)<.01:
                    m.endX-m.x<.005||m.endY-m.y<.005)throw new InvalidDataException("标注范围太小。");
                if(m.kind!="text")m.text=null;
            }
        }

        // Build outlines at a stable design scale, then rasterize only the affected region.
        private static FontFamily TitleFont()
        {
            try{return new FontFamily("Microsoft YaHei UI");}
            catch(ArgumentException){return new FontFamily(System.Drawing.Text.GenericFontFamilies.SansSerif);}
        }
        private static GraphicsPath Shape(PhotoAnnotation m,int width,int height)
        {
            float unit=Math.Min(width,height)/1000f,w=width/unit,h=height/unit;
            float x=(float)m.x*w,y=(float)m.y*h,ex=(float)m.endX*w,ey=(float)m.endY*h;
            var path=new GraphicsPath();
            if(m.kind=="text"){
                using(var font=TitleFont())
                using(var format=(StringFormat)StringFormat.GenericTypographic.Clone()){
                    path.AddString(m.text,font,(int)System.Drawing.FontStyle.Bold,100,new DrawingPoint(0,0),format);
                }
                var box=path.GetBounds();
                if(box.Width>0&&box.Height>0){
                    float fit=Math.Min((ex-x)/box.Width,(ey-y)/box.Height);
                    using(var place=new Matrix(fit,0,0,fit,x-box.X*fit,y-box.Y*fit))path.Transform(place);
                }
            }else if(m.kind=="box"){
                float line=Math.Min(6,Math.Min(ex-x,ey-y)/2);
                path.FillMode=FillMode.Alternate;
                path.AddRectangle(new RectangleF(x,y,ex-x,ey-y));
                if(ex-x>line*2&&ey-y>line*2)path.AddRectangle(new RectangleF(x+line,y+line,ex-x-2*line,ey-y-2*line));
            }else{
                float dx=ex-x,dy=ey-y,len=(float)Math.Sqrt(dx*dx+dy*dy),ux=dx/len,uy=dy/len;
                float head=Math.Min(28,len*.4f),line=Math.Min(3,head*.15f);
                float bx=ex-ux*head,by=ey-uy*head;
                path.AddPolygon(new[]{new DrawingPoint(x-uy*line,y+ux*line),new DrawingPoint(bx-uy*line,by+ux*line),
                    new DrawingPoint(bx-uy*head*.45f,by+ux*head*.45f),new DrawingPoint(ex,ey),
                    new DrawingPoint(bx+uy*head*.45f,by-ux*head*.45f),new DrawingPoint(bx+uy*line,by-ux*line),
                    new DrawingPoint(x+uy*line,y-ux*line)});
            }
            using(var matrix=new Matrix(unit,0,0,unit,0,0))path.Transform(matrix);
            return path;
        }

        internal static BitmapSource Draw(BitmapSource image,PhotoAnnotation[] marks,CancellationToken cancel)
        {
            if(marks==null||marks.Length==0)return image;
            int w=image.PixelWidth,h=image.PixelHeight;
            var rgba=image.Format==System.Windows.Media.PixelFormats.Rgba64?image:new FormatConvertedBitmap(image,System.Windows.Media.PixelFormats.Rgba64,null,0);
            var output=new WriteableBitmap(rgba);
            foreach(var m in marks)using(var path=Shape(m,w,h)){
                var bounds=path.GetBounds();bounds.Inflate(2,2);
                var rect=Rectangle.Intersect(Rectangle.FromLTRB((int)Math.Floor(bounds.Left),(int)Math.Floor(bounds.Top),
                    (int)Math.Ceiling(bounds.Right),(int)Math.Ceiling(bounds.Bottom)),new Rectangle(0,0,w,h));
                if(rect.IsEmpty||rect.Width<=0||rect.Height<=0)continue;
                var color=ColorTranslator.FromHtml(m.color);
                double[] linear={ImagingRecipe.Linear[color.R*257],ImagingRecipe.Linear[color.G*257],ImagingRecipe.Linear[color.B*257]};
                for(int top=rect.Top;top<rect.Bottom;top+=64){
                    cancel.ThrowIfCancellationRequested();
                    int rows=Math.Min(64,rect.Bottom-top),width=rect.Width;
                    using(var overlay=new Bitmap(width,rows,PixelFormat.Format32bppArgb)){
                        using(var g=Graphics.FromImage(overlay)){
                            g.SmoothingMode=SmoothingMode.AntiAlias;
                            g.TranslateTransform(-rect.X,-top);
                            g.FillPath(Brushes.White,path);
                        }
                        var area=new Int32Rect(rect.X,top,width,rows);
                        var pixels=new ushort[width*rows*4];output.CopyPixels(area,pixels,width*8,0);
                        var data=overlay.LockBits(new Rectangle(0,0,width,rows),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
                        var alpha=new byte[width*rows*4];
                        try{Marshal.Copy(data.Scan0,alpha,0,alpha.Length);}finally{overlay.UnlockBits(data);}
                        for(int p=0;p<alpha.Length;p+=4){
                            double a=alpha[p+3]/255.0;if(a==0)continue;
                            double background=pixels[p+3]/65535.0*(1-a),total=background+a;
                            for(int c=0;c<3;c++)pixels[p+c]=(ushort)(ImagingRecipe.EncodeBounded((linear[c]*a+ImagingRecipe.Linear[pixels[p+c]]*background)/total)*65535+.5);
                            pixels[p+3]=(ushort)(total*65535+.5);
                        }
                        output.WritePixels(area,pixels,width*8,0);
                    }
                }
            }
            output.Freeze();return output;
        }
    }

    internal sealed partial class StudioBridge
    {
        private async Task<object> AnnotationAction(string method,Dictionary<string,object> args)
        {
            Selected(args);string id=TextOf(args,"id");
            long revision=Convert.ToInt64(args["revision"]);
            var values=work.PreviewValues(id,revision,null,true);
            string path=work.PathFor(id);
            var set=LocalEdits.ReadSet(values);LocalEdits.ValidateSource(set,path);
            if(method=="annotationData")return set.annotations??new PhotoAnnotation[0];
            var list=args["annotations"] as IList;
            if(list==null||list.Count>32)throw new ArgumentException("每张照片最多 32 个标注。");
            var marks=Json().ConvertToType<PhotoAnnotation[]>(list);PhotoAnnotations.Check(marks);
            set.annotations=marks.Length==0?null:marks;
            if(method=="saveAnnotations")return CommitPatch(args,LocalEdits.SaveSet(set,work.OriginalHash(id)),"文字与图形标注");
            var preview=await RenderPreview(path,values,840,false,set,id,false);
            work.VerifyPreviewRevision(id,revision);return preview;
        }
    }
}
