using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed class PrivacyCandidate
    {
        public string kind {get;set;}
        public double x {get;set;}
        public double y {get;set;}
        public double width {get;set;}
        public double height {get;set;}
    }

    internal static class PrivacyOcr
    {
        private sealed class Word
        {
            internal int Start,End;
            internal double X,Y,W,H;
        }

        private static readonly Regex Contacts=new Regex(
            @"(?<email>[\p{L}0-9._%+\-]+@[\p{L}0-9\-]+(?:\.[\p{L}0-9\-]+)*\.[\p{L}]{2,24})|(?<phone>(?<!\d)(?:(?:\+?86[ -]?)?1[3-9]\d(?:[ -]?\d){8}|(?:\+?1[ -]?)?\(?[2-9]\d{2}\)?[ -][2-9]\d{2}[ -]\d{4})(?!\d))",
            RegexOptions.CultureInvariant|RegexOptions.IgnoreCase);
        private static Type RuntimeType(string ns,string name)
        {
            return Type.GetType(ns+"."+name+", "+ns+", ContentType=WindowsRuntime",true);
        }
        private static double Coordinate(object box,string name)
        {
            return Convert.ToDouble(box.GetType().GetProperty(name).GetValue(box,null));
        }
        internal static async Task<PrivacyCandidate[]> Read(BitmapSource image)
        {
            int w=image.PixelWidth,h=image.PixelHeight;
            var gray=new FormatConvertedBitmap(image,PixelFormats.Gray8,null,0);
            byte[] pixels=new byte[checked(w*h)];gray.CopyPixels(pixels,w,0);
            try
            {
                return await Task.Run(async delegate {
                    var engine=RuntimeType("Windows.Media.Ocr","OcrEngine");
                    var bitmap=RuntimeType("Windows.Graphics.Imaging","SoftwareBitmap");
                    var pixelFormat=RuntimeType("Windows.Graphics.Imaging","BitmapPixelFormat");
                    var resultType=RuntimeType("Windows.Media.Ocr","OcrResult");
                    var lineType=RuntimeType("Windows.Media.Ocr","OcrLine");
                    var wordType=RuntimeType("Windows.Media.Ocr","OcrWord");
                    var instance=engine.GetMethod("TryCreateFromUserProfileLanguages").Invoke(null,null);
                    if(instance==null){
                        var languages=(IEnumerable)engine.GetProperty("AvailableRecognizerLanguages").GetValue(null,null);
                        object language=languages.Cast<object>().FirstOrDefault();
                        if(language!=null)instance=engine.GetMethod("TryCreateFromLanguage").Invoke(null,new[]{language});
                    }
                    if(instance==null)throw new NotSupportedException();
                    // Resolve the optional OS projection on demand so the editor opens without OCR.
                    var runtime=Assembly.LoadFrom(Path.Combine(System.Runtime.InteropServices.RuntimeEnvironment.GetRuntimeDirectory(),"System.Runtime.WindowsRuntime.dll"));
                    var buffers=runtime.GetType("System.Runtime.InteropServices.WindowsRuntime.WindowsRuntimeBufferExtensions",true);
                    var buffer=buffers.GetMethod("AsBuffer",new[]{typeof(byte[])}).Invoke(null,new object[]{pixels});
                    var extensions=runtime.GetType("System.WindowsRuntimeSystemExtensions",true);
                    var asTask=extensions.GetMethods().Single(m=>m.Name=="AsTask"&&m.IsGenericMethodDefinition&&m.GetParameters().Length==1&&m.GetParameters()[0].ParameterType.Name=="IAsyncOperation`1");
                    var surface=Activator.CreateInstance(bitmap,new object[]{Enum.Parse(pixelFormat,"Gray8"),w,h});
                    using((IDisposable)surface)
                    {
                        bitmap.GetMethod("CopyFromBuffer").Invoke(surface,new[]{buffer});
                        var op=engine.GetMethod("RecognizeAsync").Invoke(instance,new[]{surface});
                        var task=(Task)asTask.MakeGenericMethod(resultType).Invoke(null,new[]{op});
                        await task.ConfigureAwait(false);
                        object result=task.GetType().GetProperty("Result").GetValue(task,null);
                        var regions=new List<PrivacyCandidate>();
                        foreach(object line in (IEnumerable)resultType.GetProperty("Lines").GetValue(result,null)){
                            var joined=new StringBuilder();var words=new List<Word>();
                            foreach(object item in (IEnumerable)lineType.GetProperty("Words").GetValue(line,null)){
                                object bounds=wordType.GetProperty("BoundingRect").GetValue(item,null);
                                var word=new Word{X=Coordinate(bounds,"X"),Y=Coordinate(bounds,"Y"),W=Coordinate(bounds,"Width"),H=Coordinate(bounds,"Height")};
                                if(words.Count>0&&word.X-(words.Last().X+words.Last().W)>.22*Math.Max(word.H,words.Last().H))joined.Append(' ');
                                word.Start=joined.Length;
                                joined.Append(((string)wordType.GetProperty("Text").GetValue(item,null)).Normalize(NormalizationForm.FormKC));
                                word.End=joined.Length;words.Add(word);
                            }
                            foreach(Match match in Contacts.Matches(joined.ToString())){
                                var hit=words.Where(b=>b.End>match.Index&&b.Start<match.Index+match.Length).ToArray();
                                if(hit.Length==0)continue;
                                double pad=Math.Max(2,hit.Max(b=>b.H)*.12);
                                double x=Math.Max(0,hit.Min(b=>b.X)-pad),y=Math.Max(0,hit.Min(b=>b.Y)-pad);
                                double right=Math.Min(w,hit.Max(b=>b.X+b.W)+pad),bottom=Math.Min(h,hit.Max(b=>b.Y+b.H)+pad);
                                regions.Add(new PrivacyCandidate{kind=match.Groups["email"].Success?"email":"phone",x=x/w,y=y/h,width=(right-x)/w,height=(bottom-y)/h});
                                if(regions.Count>=65)return regions.ToArray();
                            }
                        }
                        return regions.ToArray();
                    }
                });
            }
            catch(Exception){
                throw new InvalidOperationException("本机文字识别不可用。请检查 Windows 的 OCR 语言组件，或手动画框。");
            }
        }
    }

    internal sealed partial class StudioBridge
    {
        private static Int32Rect PrivacyRect(Dictionary<string,object> region,int width,int height)
        {
            if(region==null||region.Count!=4||!new[]{"x","y","width","height"}.All(region.ContainsKey))
                throw new ArgumentException("请在照片上框选一小段文字。");
            double x=StudioWorkspace.Number(region["x"]),y=StudioWorkspace.Number(region["y"]);
            double w=StudioWorkspace.Number(region["width"]),h=StudioWorkspace.Number(region["height"]);
            if(!(x>=0&&y>=0&&w>0&&h>0&&x+w<=1.0000001&&y+h<=1.0000001))
                throw new ArgumentException("文字范围超出照片。");
            int left=(int)Math.Floor(width*x),top=(int)Math.Floor(height*y);
            int right=(int)Math.Ceiling(width*Math.Min(1,x+w)),bottom=(int)Math.Ceiling(height*Math.Min(1,y+h));
            int rw=right-left,rh=bottom-top;
            if(rw<24||rh<8)throw new ArgumentException("框选范围太小，请完整框住文字并留一点空白。");
            if(rw>1536||rh>1536||(long)rw*rh>1048576)
                throw new ArgumentException("请缩小到一两行文字，长边不超过 1536 原像素，总共不超过 104 万像素。");
            return new Int32Rect(left,top,rw,rh);
        }

        private static void CombinePrivacy(List<PrivacyCandidate> candidates,PrivacyCandidate item)
        {
            foreach(var c in candidates){
                if(c.kind!=item.kind)continue;
                double right=Math.Max(c.x+c.width,item.x+item.width),bottom=Math.Max(c.y+c.height,item.y+item.height);
                double w=Math.Max(0,Math.Min(c.x+c.width,item.x+item.width)-Math.Max(c.x,item.x));
                double h=Math.Max(0,Math.Min(c.y+c.height,item.y+item.height)-Math.Max(c.y,item.y));
                if(w*h<=.65*Math.Min(c.width*c.height,item.width*item.height))continue;
                // Keep both edges when one pass read a shorter prefix.
                c.x=Math.Min(c.x,item.x);c.y=Math.Min(c.y,item.y);
                c.width=right-c.x;c.height=bottom-c.y;
                return;
            }
            candidates.Add(item);
        }

        private async Task<object> SuggestPrivacyText(Dictionary<string,object> args)
        {
            Selected(args);
            string id=TextOf(args,"id"),path=work.PathFor(id);
            long revision=Convert.ToInt64(args["revision"]);
            work.VerifyPreviewRevision(id,revision);
            var neutral=work.NeutralFor(id,path,revision);
            bool local=args.ContainsKey("region");
            using(var job=CancellationTokenSource.CreateLinkedTokenSource(closing.Token)){
                lock(selectedPreviews)selectedPreviews.Add(job,id);
                try{
                    var token=job.Token;
                    int width=0,height=0;
                    Int32Rect rect=Int32Rect.Empty;
                    BitmapSource original;
                    if(local){
                        var region=args["region"] as Dictionary<string,object>;
                        await renderSlots.WaitAsync(token);
                        try{
                            original=await Task.Run(delegate {
                                token.ThrowIfCancellationRequested();
                                using(ImagingInput.OpenRead(path)){
                                    var info=Imaging.Inspect(path);
                                    width=Convert.ToInt32(info["width"]);height=Convert.ToInt32(info["height"]);
                                    rect=PrivacyRect(region,width,height);
                                    return Imaging.ReadViewport(path,neutral,rect,token);
                                }
                            },token);
                        }finally{renderSlots.Release();}
                    }else original=await Render(path,neutral,2400);
                    int edge=Math.Max(original.PixelWidth,original.PixelHeight);
                    // Magnify original pixels, not a crop of the reduced overview.
                    // Bound each OCR raster and keep coordinates in the upright frame.
                    double cap=2400.0/edge;
                    var scales=local?new[]{Math.Min(5,cap),Math.Min(2,cap),Math.Min(6,cap),1.0}:
                                     edge<=1200?new[]{1.0,2.0}:new[]{1.0};
                    var candidates=new List<PrivacyCandidate>();
                    foreach(double scale in scales.Distinct()){
                        token.ThrowIfCancellationRequested();
                        work.VerifyPreviewRevision(id,revision);
                        BitmapSource raster=original;
                        if(scale!=1){
                            raster=new TransformedBitmap(original,new ScaleTransform(scale,scale));
                            raster.Freeze();
                        }
                        foreach(var item in await PrivacyOcr.Read(raster)){
                            if(local){
                                // Small print may split the leading letters
                                // of an address into another OCR word. Keep
                                // a short safety margin within the chosen crop.
                                double margin=item.kind=="email"?item.height*rect.Height:1.0;
                                double left=Math.Max(0,item.x*rect.Width-margin);
                                double right=Math.Min(rect.Width,(item.x+item.width)*rect.Width+1);
                                double top=Math.Max(0,item.y*rect.Height-1);
                                double bottom=Math.Min(rect.Height,(item.y+item.height)*rect.Height+1);
                                item.x=(rect.X+left)/width;
                                item.y=(rect.Y+top)/height;
                                item.width=(right-left)/width;
                                item.height=(bottom-top)/height;
                            }
                            CombinePrivacy(candidates,item);
                            if(candidates.Count>64)break;
                        }
                        if(candidates.Count>64)break;
                    }
                    token.ThrowIfCancellationRequested();
                    work.VerifyPreviewRevision(id,revision);
                    return new {candidates=candidates.Take(64).ToArray(),truncated=candidates.Count>64};
                }finally{lock(selectedPreviews)selectedPreviews.Remove(job);}
            }
        }
    }
}
