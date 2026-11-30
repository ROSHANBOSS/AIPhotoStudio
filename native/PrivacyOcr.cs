using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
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
            @"(?<email>[A-Z0-9._%+\-]+@[A-Z0-9\-]+(?:\.[A-Z0-9\-]+)*\.[A-Z]{2,24})|(?<phone>(?<!\d)(?:(?:\+?86[ -]?)?1[3-9]\d(?:[ -]?\d){8}|(?:\+?1[ -]?)?\(?[2-9]\d{2}\)?[ -][2-9]\d{2}[ -]\d{4})(?!\d))",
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
        private async Task<object> SuggestPrivacyText(Dictionary<string,object> args)
        {
            Selected(args);
            string id=TextOf(args,"id"),path=work.PathFor(id);
            long revision=Convert.ToInt64(args["revision"]);
            var original=await Render(path,work.NeutralFor(id,path,revision),2400);
            var candidates=(await PrivacyOcr.Read(original)).ToList();
            // A second local pass can recover small antialiased print on screenshots.
            // Both passes return source-normalized boxes, including after enlargement.
            if(candidates.Count<=64&&Math.Max(original.PixelWidth,original.PixelHeight)<=1200){
                Selected(args);
                var enlarged=new TransformedBitmap(original,new ScaleTransform(2,2));enlarged.Freeze();
                foreach(var item in await PrivacyOcr.Read(enlarged)){
                    bool duplicate=candidates.Any(c=>{
                        if(c.kind!=item.kind)return false;
                        double w=Math.Max(0,Math.Min(c.x+c.width,item.x+item.width)-Math.Max(c.x,item.x));
                        double h=Math.Max(0,Math.Min(c.y+c.height,item.y+item.height)-Math.Max(c.y,item.y));
                        return w*h>.65*Math.Min(c.width*c.height,item.width*item.height);
                    });
                    if(!duplicate)candidates.Add(item);
                    if(candidates.Count>64)break;
                }
            }
            Selected(args);
            return new {candidates=candidates.Take(64).ToArray(),truncated=candidates.Count>64};
        }
    }
}
