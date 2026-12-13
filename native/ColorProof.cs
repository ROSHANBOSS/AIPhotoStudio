#if !STABLE
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private async Task<object> ColorProof(Dictionary<string,object> args)
        {
            string id=TextOf(args,"id"),target=TextOf(args,"target");
            long revision=Convert.ToInt64(args["revision"]);
            var values=work.PreviewValues(id,revision,null,true);
            string profile=OutputProof.Profile(target,owner==null?IntPtr.Zero:owner.Handle);
            string source=work.PathFor(id);
            await renderSlots.WaitAsync(closing.Token);
            try{
                object result=await Task.Run(()=>OutputProof.Compare(source,values,target,profile,closing.Token),closing.Token);
                work.VerifyPreviewRevision(id,revision);
                return result;
            }finally{renderSlots.Release();}
        }
    }

    internal static class OutputProof
    {
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool GetICMProfile(IntPtr dc,ref uint length,StringBuilder profile);
        [DllImport("gdi32.dll",CharSet=CharSet.Unicode)]
        private static extern IntPtr CreateDC(string driver,string device,string output,IntPtr mode);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr dc);

        internal static string Profile(string target,IntPtr window)
        {
            string profile;
            string folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),"spool","drivers","color");
            switch(target){
                case "adobeRgb":profile=Imaging.AdobeRgbProfile;break;
                case "swop":profile=Path.Combine(folder,"USWebCoatedSWOP.icc");break;
                case "screen":
                    if(window==IntPtr.Zero)throw new InvalidOperationException("当前窗口没有可用的显示器。");
                    string device=System.Windows.Forms.Screen.FromHandle(window).DeviceName;
                    IntPtr dc=CreateDC("DISPLAY",device,null,IntPtr.Zero);
                    try{
                        uint n=2048;var path=new StringBuilder((int)n);
                        if(dc==IntPtr.Zero||!GetICMProfile(dc,ref n,path))throw new InvalidOperationException("Windows 未返回此屏幕的 ICC 配置。");
                        profile=path.ToString();
                    }finally{if(dc!=IntPtr.Zero)DeleteDC(dc);}
                    break;
                default:throw new InvalidDataException("不支持此校样目标。");
            }
            if(!profile.StartsWith(folder+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||
               !File.Exists(profile)||new FileInfo(profile).Length>8*1024*1024)
                throw new InvalidOperationException("本机缺少所选 ICC 配置，未执行校样。");
            return profile;
        }

        internal static string Png(BitmapSource bitmap)
        {
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using(var s=new MemoryStream()){
                encoder.Save(s);
                return "data:image/png;base64,"+Convert.ToBase64String(s.GetBuffer(),0,(int)s.Length);
            }
        }

        private static string Png(byte[] rgb,int w,int h)
        {
            return Png(BitmapSource.Create(w,h,96,96,PixelFormats.Rgb24,null,rgb,w*3));
        }

        internal static object Compare(string source,Dictionary<string,double> values,string target,string path,CancellationToken token)
        {
            var rendered=Imaging.Render(source,values,640,token);
            int w=rendered.PixelWidth,h=rendered.PixelHeight;
            int n=w*h;
            var frame=new ushort[n*4];
            if(rendered.Format!=PixelFormats.Rgba64)rendered=new FormatConvertedBitmap(rendered,PixelFormats.Rgba64,null,0);
            rendered.CopyPixels(frame,w*8,0);
            // Composite transparencies against proof white before the device pass.
            var sourceRgb=new ushort[n*4];
            byte[] before=new byte[n*3],after=new byte[n*3],warn=new byte[n*3];
            for(int i=0;i<n;i++){
                double alpha=frame[4*i+3]/65535.0;
                for(int c=0;c<3;c++){
                    ushort v=(ushort)Math.Round(65535*(1-alpha)+alpha*frame[4*i+c]);
                    sourceRgb[4*i+c]=v;
                    before[3*i+c]=(byte)((v+128)/257);
                }
                sourceRgb[4*i+3]=65535;
            }
            token.ThrowIfCancellationRequested();
            var profile=new ColorContext(new Uri(path));
            var srgb=new ColorContext(PixelFormats.Bgra32);
            var image=BitmapSource.Create(w,h,96,96,PixelFormats.Rgba64,null,sourceRgb,w*8);
            var format=target=="swop"?PixelFormats.Cmyk32:PixelFormats.Rgba64;
            var encoded=new ColorConvertedBitmap(image,srgb,profile,format);
            // Materialize device samples so an intermediate profile cannot be
            // elided, and the proof reflects the actual target quantization.
            int stride=w*(format.BitsPerPixel/8);
            byte[] device=new byte[stride*h];
            encoded.CopyPixels(device,stride,0);
            var proof=BitmapSource.Create(w,h,96,96,format,null,device,stride);
            var returned=new ColorConvertedBitmap(proof,profile,srgb,PixelFormats.Rgb24);
            returned.CopyPixels(after,w*3,0);
            int peak=0,marked=0;long sum=0;
            for(int i=0;i<n;i++){
                int at=3*i,delta=0;
                for(int c=0;c<3;c++)delta=Math.Max(delta,Math.Abs(before[at+c]-after[at+c]));
                if(delta>=10)marked++;
                peak=Math.Max(peak,delta);sum+=delta;
                warn[at]=delta>=10?(byte)242:before[at];
                warn[at+1]=delta>=10?(byte)42:before[at+1];
                warn[at+2]=delta>=10?(byte)187:before[at+2];
            }
            token.ThrowIfCancellationRequested();
            return new{width=w,height=h,profile=Path.GetFileName(path),target,device=format.ToString(),
                before=Png(before,w,h),after=Png(after,w,h),overlay=Png(warn,w,h),peak,marked,
                mean=Math.Round((double)sum/n,3),samples=n};
        }
    }
}
#endif
