#if !STABLE
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private async Task<object> GainPreview(Dictionary<string,object> args)
        {
            string id=TextOf(args,"id"),path=work.PathFor(id);
            long revision=Convert.ToInt64(args["revision"]);
            var values=work.PreviewValues(id,revision,null,true);
            bool neutral=Imaging.Controls.All(c=>!values.ContainsKey(c.key)||values[c.key]==c.initial);
            string action=TextOf(args,"action"),target=null;
            // Only global exposure commutes with scene-linear gain. Reject all
            // other edits, including geometries and masks, instead of silently
            // exporting a different image or misaligning the auxiliary plane.
            double ev;
            bool exposureOnly=!neutral&&values.TryGetValue("exposure",out ev)&&ev!=0&&ev>=-5&&ev<=5&&
                Imaging.Controls.All(c=>c.key=="exposure"||!values.ContainsKey(c.key)||values[c.key]==c.initial);
            double applied=exposureOnly?values["exposure"]:0;
            if(action=="export"||action=="exportExposure"){
                if(action=="export"?!neutral:!exposureOnly)throw new InvalidOperationException("HDR 仅支持原片或仅调整了曝光的版本。");
                work.EnsureNoPrivacyDrafts(new[]{id});
                using(var dialog=new SaveFileDialog{
                    Title=exposureOnly?L("另存曝光版 HDR","Save exposure-adjusted HDR as"):L("另存原片 HDR","Save original HDR as"),
                    Filter="OpenEXR RGB 32-bit float|*.exr",DefaultExt="exr",AddExtension=true,
                    OverwritePrompt=false,InitialDirectory=work.LastOutputDirectory(),
                    FileName=Path.GetFileNameWithoutExtension(path)+"-HDR"}){
                    if(dialog.ShowDialog(owner)!=DialogResult.OK)return new{cancelled=true};
                    target=dialog.FileName;
                    if(!String.Equals(Path.GetExtension(target),".exr",StringComparison.OrdinalIgnoreCase)||File.Exists(target))
                        throw new IOException("请使用新的 .exr 文件名。");
                }
            }else if(action!=""&&action!="inspect")throw new ArgumentException("不支持此增益图操作。");
            await renderSlots.WaitAsync(closing.Token);
            try{
                Action verify=()=>{
                    work.VerifyPreviewRevision(id,revision);
                    if(target!=null)work.EnsureNoPrivacyDrafts(new[]{id});
                };
                verify();
                var result=await Task.Run(()=>HeifGainPreview.Read(path,neutral,applied,target,TextOf(args,"digest"),verify,closing.Token),closing.Token);
                if(target==null)verify();
                return result;
            }finally{renderSlots.Release();}
        }
    }

    internal sealed partial class HeifGainPreview
    {
        internal static object Read(string path)
        {
            return Read(path,true,0,null,null,()=>{},CancellationToken.None);
        }
        internal static object Read(string path,bool neutral,double exposure,string target,string digest,Action verify,CancellationToken stop)
        {
            string ext=Path.GetExtension(path).ToLowerInvariant();
            if(ext!=".heic"&&ext!=".heif")throw Unsupported();
            using(var stream=ImagingInput.OpenRead(path)){
                if(stream.Length<64||stream.Length>64L*1024*1024)throw Unsupported();
                byte[] data=new byte[(int)stream.Length];
                for(int p=0;p<data.Length;){
                    int n=stream.Read(data,p,data.Length-p);if(n<=0)throw Unsupported();p+=n;
                }
                string hash;
                using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");
                if(target!=null&&((!neutral&&exposure==0)||digest!=hash))throw new InvalidOperationException("原片或编辑状态已改变，请重新查看增益图。");
                var info=new HeifGainPreview(data);
                int width,height;
                info.SelectAuxiliary(out width,out height);
                using(var src=new MemoryStream(data,false)){
                    var frame=BitmapDecoder.Create(src,BitmapCreateOptions.IgnoreColorProfile|BitmapCreateOptions.IgnoreImageCache,
                        BitmapCacheOption.OnDemand).Frames[0];
                    if(frame.PixelWidth!=width||frame.PixelHeight!=height)throw Unsupported();
                    stop.ThrowIfCancellationRequested();
                    BitmapSource display=frame;
                    double factor=768d/Math.Max(width,height);
                    if(factor<1)display=new TransformedBitmap(frame,new ScaleTransform(factor,factor));
                    object scene=null;
                    if(info.curve!=null){
                        stream.Position=0;
                        try{scene=info.CreateScene(stream,frame,exposure,target,verify,stop);}
                        catch(InvalidDataException){if(target!=null)throw;}
                    }
                    if(target!=null){
                        if(scene==null)throw Unsupported();
                        return scene;
                    }
                    return new{width,height,pixelFormat=frame.Format.ToString(),image=OutputProof.Png(display),scene,digest=hash,neutral,exposure};
                }
            }
        }

        private static byte Code(double linear)
        {
            if(linear<=0)return 0;
            if(linear>=1)return 255;
            return (byte)Math.Round(255*(linear<=.0031308?12.92*linear:1.055*Math.Pow(linear,1/2.4)-.055));
        }

        private object CreateScene(Stream source,BitmapSource gain,double exposure,string target,Action verify,CancellationToken stop)
        {
            var input=ImagingInput.Read(source,"HEIC");
            if(originalWidth!=input.Frame.PixelWidth||originalHeight!=input.Frame.PixelHeight||
               input.Orientation!=1||input.Profile==null||(long)originalWidth*originalHeight>32000000)throw Unsupported();
            var profile=InputGamut.MatrixProfile.Read(input.Profile);
            if(profile==null)throw Unsupported();
            int gw=gain.PixelWidth,gh=gain.PixelHeight;
            // Only scalar maps are decoded. Chroma differences of a few levels
            // are allowed for YCbCr quantization, not for an RGB gain curve.
            var samples=new byte[gw*gh];
            var gray=new byte[gw*3*16];
            var aux=new FormatConvertedBitmap(gain,PixelFormats.Rgb24,null,0);
            for(int y=0;y<gh;y+=16){
                stop.ThrowIfCancellationRequested();
                int block=Math.Min(16,gh-y);
                aux.CopyPixels(new System.Windows.Int32Rect(0,y,gw,block),gray,3*gw,0);
                for(int i=0;i<gw*block;i++){
                    int a=gray[i*3],b=gray[i*3+1],c=gray[i*3+2];
                    if(Math.Max(a,Math.Max(b,c))-Math.Min(a,Math.Min(b,c))>3)throw Unsupported();
                    samples[y*gw+i]=(byte)((a+2*b+c+2)/4);
                }
            }
            var primary=new FormatConvertedBitmap(input.Frame,PixelFormats.Rgba64,null,0);
            // The same per-pixel transform feeds both the full linear file and
            // the reduced diagnostic view. Sampling at pixel centres preserves
            // gain alignment without relying on an SDR tone curve.
            double ratio=target==null?Math.Min(1,768d/Math.Max(originalWidth,originalHeight)):1;
            int w=Math.Max(1,(int)Math.Round(originalWidth*ratio)),h=Math.Max(1,(int)Math.Round(originalHeight*ratio));
            byte[] sdr=target==null?new byte[w*h*3]:null,hdr=target==null?new byte[w*h*3]:null;
            int above=0;
            double displayEv=curve.CapacityMax+Math.Max(0,exposure),multiplier=Math.Pow(2,exposure);
            double peak=0,scale=Math.Pow(2,-displayEv);
            float[] rgb=new float[w*3];
            ushort[] stripe=new ushort[originalWidth*4*32];
            int offset=-32;
            var matrix=profile.ToSrgb;
            double[][] lookup=new double[3][];
            for(int k=0;k<3;k++){
                lookup[k]=new double[65536];
                for(int i=0;i<65536;i++){
                    double q=profile.Curves[k](i/65535.0);
                    if(!(q>=-.05&&q<=1.1))throw Unsupported();
                    lookup[k][i]=q;
                }
            }
            Action<int> row=y=>{
                stop.ThrowIfCancellationRequested();
                int sy=(int)((y+.5)*originalHeight/h);
                if(sy>=offset+32){
                    offset=sy;
                    primary.CopyPixels(new System.Windows.Int32Rect(0,offset,originalWidth,Math.Min(32,originalHeight-offset)),
                        stripe,originalWidth*8,0);
                }
                double v=Math.Max(0,Math.Min(gh-1,(sy+.5)*gh/originalHeight-.5));
                int a=(int)v,b=Math.Min(gh-1,a+1);v-=a;
                for(int x=0;x<w;x++){
                    int sx=(int)((x+.5)*originalWidth/w),p=4*((sy-offset)*originalWidth+sx);
                    if(stripe[p+3]!=65535)throw Unsupported();
                    double u=Math.Max(0,Math.Min(gw-1,(sx+.5)*gw/originalWidth-.5));
                    int c=(int)u,d=Math.Min(c+1,gw-1);u-=c;
                    double sample=((1-v)*((1-u)*samples[a*gw+c]+u*samples[a*gw+d])+
                        v*((1-u)*samples[b*gw+c]+u*samples[b*gw+d]))/255;
                    double gainFactor=curve.Multiplier(sample);
                    double r=lookup[0][stripe[p]],g=lookup[1][stripe[p+1]],blue=lookup[2][stripe[p+2]];
                    for(int k=0;k<3;k++){
                        double value=matrix[k,0]*r+matrix[k,1]*g+matrix[k,2]*blue;
                        double lin=((value+curve.OffsetSdr)*gainFactor-curve.OffsetHdr)*multiplier;
                        if(!(lin>=-512&&lin<=512))throw Unsupported();
                        rgb[x*3+k]=(float)lin;
                        if(target==null){sdr[(y*w+x)*3+k]=Code(value*scale*multiplier);hdr[(y*w+x)*3+k]=Code(lin*scale);}
                    }
                    double light=.2126*rgb[x*3]+.7152*rgb[x*3+1]+.0722*rgb[x*3+2];
                    if(light>1)above++;
                    peak=Math.Max(peak,light);
                }
            };
            if(target!=null){
                LinearExr.Write(target,w,h,rgb,row,verify,stop);
                return new{file=Path.GetFileName(target),width=w,height=h,peak,above};
            }
            for(int y=0;y<h;y++)row(y);
            return new{width=w,height=h,peak,above,ev=displayEv,
                reference=OutputProof.Png(BitmapSource.Create(w,h,96,96,PixelFormats.Rgb24,null,sdr,3*w)),
                extended=OutputProof.Png(BitmapSource.Create(w,h,96,96,PixelFormats.Rgb24,null,hdr,3*w))};
        }
    }
}
#endif
