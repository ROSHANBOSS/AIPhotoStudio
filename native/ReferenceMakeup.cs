#if !STABLE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        // Explicitly selected person only. No catalog traversal, face search,
        // transfer of landmarks, or creation of a persistent reference asset.
        private async Task<object> MakeupSample(Dictionary<string,object> args)
        {
            Selected(args);
            string id=TextOf(args,"id"),path=work.PathFor(id);
            var values=work.ValuesFor(id);
            var scene=PortraitAssets.Resolve(values);
            double index=StudioWorkspace.Number(args["person"]);
            if(scene==null||!(index>=0&&index<scene.Faces.Length&&index==Math.Truncate(index)))
                throw new ArgumentException("请先识别并点选要取样的人脸。");
            var neutral=work.NeutralFor(id,path,Convert.ToInt64(args["revision"]));
            var original=await Render(path,neutral,1600);
            var sample=await Task.Run(()=>{
                PortraitAssets.ValidateFile(path,values,true);
                return PortraitRetouch.ReadMakeup(original,scene.Faces[(int)index]);
            },closing.Token);
            Selected(args);
            return new {name=Path.GetFileName(path),sample};
        }
    }

    internal static partial class PortraitRetouch
    {
        private sealed class SampleBand
        {
            private readonly List<double> values=new List<double>();
            internal void Add(double v){values.Add(v);}
            internal double? Read(double fraction=.5,int needed=12)
            {
                if(values.Count<needed)return null;
                values.Sort();return values[(int)(fraction*(values.Count-1))];
            }
        }

        // Sample the original before any user edits. Red/green contrast
        // relative to adjacent skin is a colour observation, not a classifier
        // of which products the subject used.
        internal static object ReadMakeup(BitmapSource original,FaceMesh face)
        {
            BitmapSource image=original;
            if(image.Format!=PixelFormats.Rgba64)image=new FormatConvertedBitmap(image,PixelFormats.Rgba64,null,0);
            int w=image.PixelWidth,h=image.PixelHeight;
            var regions=face.Regions.Value;
            Func<int,Point> point=i=>new Point(face.Points[i].X*w,face.Points[i].Y*h);
            var axis=point(263)-point(33);
            if(axis.Length<4)throw new InvalidOperationException("人脸太小，无法可靠取样。");
            axis.Normalize();
            var down=new Vector(-axis.Y,axis.X);
            if(Vector.Multiply(down,point(152)-point(10))<0)down=-down;
            double breadth=(point(454)-point(234)).Length;
            double length=(point(10)-point(152)).Length;
            var left=point(116)+.5*(point(205)-point(116));
            var right=point(345)+.5*(point(425)-point(345));
            var cheeks=new[]{left,right};
            var forehead=new[]{point(105)-.058*length*down,point(334)-.058*length*down};
            var red=new SampleBand();var green=new SampleBand();var blue=new SampleBand();
            var cheekRed=new[]{new SampleBand(),new SampleBand()};
            var background=new[]{new SampleBand(),new SampleBand()};
            var brow=new[]{new SampleBand(),new SampleBand()};
            var foreheadY=new[]{new SampleBand(),new SampleBand()};
            bool lips=face.Available("lip_swatch")&&face.Available("lip_color")&&(point(61)-point(291)).Length>=14;
            bool brows=face.Available("brow_color")&&face.UnobstructedEyes;
            bool blush=face.Available("blush")&&!face.CroppedCheek;
            if(!lips&&!brows&&!blush)throw new InvalidOperationException("当前人脸缺少可取样的妆容区域。");
            var fit=lips?FittedLipColour.For(image,face,false):null;
            int x0=0,y0=0,x1=w,y1=h;
            regions.Outline.IntersectPixels(w,h,ref x0,ref y0,ref x1,ref y1);
            if(fit!=null){
                x0=Math.Min(x0,fit.Bounds.X);x1=Math.Max(x1,fit.Bounds.X+fit.Bounds.Width);
                y0=Math.Min(y0,fit.Bounds.Y);y1=Math.Max(y1,fit.Bounds.Y+fit.Bounds.Height);
            }
            if(x1<=x0||y1<=y0)throw new InvalidOperationException("当前人脸缺少可取样的妆容区域。");
            int width=x1-x0;
            var data=new ushort[width*(y1-y0)*4];
            image.CopyPixels(new Int32Rect(x0,y0,width,y1-y0),data,width*8,0);
            for(int y=y0;y<y1;y++)for(int x=x0;x<x1;x++){
                int i=((y-y0)*width+x-x0)*4;
                if(data[i+3]<63000)continue;
                double r=data[i]/65535d,g=data[i+1]/65535d,b=data[i+2]/65535d;
                double lum=.299*r+.587*g+.114*b;
                if(lum<.025||lum>.93)continue;
                Point p=new Point(x+.5,y+.5);
                double nx=p.X/w,ny=p.Y/h;
                if(fit!=null&&fit.At(p)>.67&&regions.Mouth.At(nx,ny)<.1){
                    red.Add(r);green.Add(g);blue.Add(b);
                }
                if((!brows&&!blush)||regions.Outline.At(nx,ny)<.85)continue;
                for(int side=0;side<2;side++){
                    if(brows){
                        if((side==0?regions.LeftBrow:regions.RightBrow).At(nx,ny)>.55)brow[side].Add(lum);
                        if((p-forehead[side]).LengthSquared<.0012*breadth*breadth)foreheadY[side].Add(lum);
                    }
                    if(!blush||regions.Lips.At(nx,ny)>.02)continue;
                    Vector delta=p-cheeks[side];
                    double u=Vector.Multiply(delta,axis)/breadth,v=Vector.Multiply(delta,down)/breadth;
                    double relative=(r-g)/(.22+lum);
                    if(u*u+v*v<.0027)cheekRed[side].Add(relative);
                    v-=.104;u+=(side==0?-1:1)*.03;
                    if(u*u+v*v<.0018)background[side].Add(relative);
                }
            }
            double? rr=red.Read(.5,32),gg=green.Read(.5,32),bb=blue.Read(.5,32);
            int? color=null,strength=null;
            if(rr.HasValue&&gg.HasValue&&bb.HasValue){
                double r=rr.Value,g=gg.Value,b=bb.Value;
                color=((int)Math.Round(255*r)<<16)|((int)Math.Round(255*g)<<8)|(int)Math.Round(255*b);
                double chroma=Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
                strength=(int)Math.Round(Math.Min(95,44+85*chroma));
            }
            double?[] contrasts=new double?[2],warmth=new double?[2];
            for(int side=0;side<2;side++){
                double? reference=foreheadY[side].Read(),shade=brow[side].Read(.32);
                if(reference.HasValue&&shade.HasValue&&reference.Value>.095)
                    contrasts[side]=1-shade.Value/reference.Value;
                warmth[side]=cheekRed[side].Read()-background[side].Read();
            }
            double? depth=null,tint=null;
            if(contrasts.All(v=>v.HasValue&&v.Value>=-.08&&v.Value<.93)&&
               Math.Abs(contrasts[0].Value-contrasts[1].Value)<.29)depth=.5*(contrasts[0]+contrasts[1]);
            if(warmth.All(v=>v.HasValue)&&Math.Abs(warmth[0].Value-warmth[1].Value)<.10)
                tint=.5*(warmth[0]+warmth[1]);
            if(!color.HasValue&&!depth.HasValue&&!tint.HasValue)
                throw new InvalidOperationException("阴影、遮挡或可用像素不足，未提取到可靠的局部色彩。");
            return new {color,strength,depth,tint};
        }
    }
}
#endif
