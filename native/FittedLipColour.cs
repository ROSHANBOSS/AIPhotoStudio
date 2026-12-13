#if !STABLE
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        // Fit a small coverage map to the photographed vermilion. The landmark ring
        // supplies seeds and a search radius; source colour determines the final edge.
        private sealed class FittedLipColour
        {
            internal readonly Int32Rect Bounds;
            private readonly int gridW,gridH;
            private readonly double[] alpha,pigment,filled;
            internal readonly double MedianLight;
            private readonly PortraitRegion aperture;
            private readonly double closedTint,lipHueR,lipHueB,turnGuard;
            private readonly Point farSide;
            private readonly Vector across;

            private static double Median(List<double> a){a.Sort();return a[a.Count/2];}
            private static double Red(ColorSample c){return (c.R-c.G)/(.18+c.Y);}
            private static double Blue(ColorSample c){return (c.B-c.G)/(.18+c.Y);}
            private sealed class Geometry {
                internal readonly PortraitRegion Support,ColorRim,Outside,Mouth,SoftCore,Stain;
                internal readonly double Turn;
                internal Geometry(FaceMesh face){
                    double ratio=Math.Max(.001,face.Box.w);
                    double lipWidth=(face.Points[291]-face.Points[61]).Length;
                    double reach=Math.Max(3,Math.Min(14,lipWidth/ratio*32));
                    var axis=face.Points[291]-face.Points[61];
                    var center=face.Points[0]+.5*(face.Points[17]-face.Points[0]);
                    double along=Vector.Multiply(center-face.Points[61],axis)/Math.Max(.000001,axis.LengthSquared);
                    double turn=Fade((Math.Abs(along-.5)-.13)/.25);
                    Turn=turn;
                    Support=new PortraitRegion(face,FaceMesh.Lips,3+(reach-3)*turn,.35+reach*.72*turn);
                    ColorRim=new PortraitRegion(face,FaceMesh.Lips,3,3.0);
                    Outside=new PortraitRegion(face,FaceMesh.Lips,reach,reach*1.65);
                    SoftCore=new PortraitRegion(face,FaceMesh.Lips,Math.Max(6,reach*.87),-.42);
                    Stain=new PortraitRegion(face,FaceMesh.Lips,Math.Max(3,reach*.48),reach*.52);
                    Mouth=face.MouthOpen?new PortraitRegion(face,FaceMesh.Mouth,1.4,.85):null;
                }
            }
            private static readonly ConditionalWeakTable<FaceMesh,Geometry> shapes=new ConditionalWeakTable<FaceMesh,Geometry>();
            private static readonly ConditionalWeakTable<BitmapSource,ConditionalWeakTable<FaceMesh,FittedLipColour>> cache=
                new ConditionalWeakTable<BitmapSource,ConditionalWeakTable<FaceMesh,FittedLipColour>>();
            private static readonly ConditionalWeakTable<BitmapSource,ConditionalWeakTable<FaceMesh,FittedLipColour>> fadeCache=
                new ConditionalWeakTable<BitmapSource,ConditionalWeakTable<FaceMesh,FittedLipColour>>();
            internal static FittedLipColour For(BitmapSource source,FaceMesh face,bool extended){
                if(!source.IsFrozen)return new FittedLipColour(source,face,face.Regions.Value,extended);
                return (extended?fadeCache:cache).GetValue(source,bitmap=>new ConditionalWeakTable<FaceMesh,FittedLipColour>())
                    .GetValue(face,mesh=>new FittedLipColour(source,mesh,mesh.Regions.Value,extended));
            }
            private FittedLipColour(BitmapSource source,FaceMesh face,PortraitRegions regions,bool extended){
                int w=source.PixelWidth,h=source.PixelHeight;
                var geometry=shapes.GetValue(face,k=>new Geometry(k));
                var support=geometry.Support;var outside=geometry.Outside;var mouth=geometry.Mouth;
                int x0=0,x1=w,y0=0,y1=h;outside.IntersectPixels(w,h,ref x0,ref y0,ref x1,ref y1);
                Bounds=new Int32Rect(x0,y0,Math.Max(0,x1-x0),Math.Max(0,y1-y0));
                if(Bounds.Width==0||Bounds.Height==0)return;
                BitmapSource patch=new CroppedBitmap(source,Bounds);
                double scale=Math.Min(1,196d/Math.Max(Bounds.Width,Bounds.Height));
                if(scale<1)patch=new TransformedBitmap(patch,new ScaleTransform(scale,scale));
                if(patch.Format!=source.Format)patch=new FormatConvertedBitmap(patch,source.Format,null,0);
                gridW=patch.PixelWidth;gridH=patch.PixelHeight;var px=new ushort[gridW*gridH*4];
                patch.CopyPixels(px,gridW*8,0);alpha=new double[gridW*gridH];pigment=extended?new double[alpha.Length]:null;
                var skinR=new List<double>();var skinB=new List<double>();
                var lipR=new List<double>();var lipB=new List<double>();var lights=new List<double>();
                var gapR=new List<double>();var gapB=new List<double>();var gapL=new List<double>();
                int enamel=0;
                var ring=new double[alpha.Length];var prior=new double[alpha.Length];filled=prior;var oral=new double[alpha.Length];
                for(int i=0;i<alpha.Length;i++){
                    double x=(x0+((i%gridW)+.5)*Bounds.Width/gridW)/w,y=(y0+((i/gridW)+.5)*Bounds.Height/gridH)/h;
                    ring[i]=support.At(x,y);prior[i]=regions.Lips.At(x,y);
                    oral[i]=mouth==null?regions.Mouth.At(x,y):mouth.At(x,y);
                    var c=new ColorSample(px[4*i]/65535d,px[4*i+1]/65535d,px[4*i+2]/65535d);
                    if(mouth!=null&&oral[i]>.95){
                        gapR.Add(Red(c));gapB.Add(Blue(c));gapL.Add(c.Y);
                        if(c.Y>.36&&Red(c)<.17&&Math.Abs(Blue(c))<.27)enamel++;
                    }
                    if(prior[i]>.9&&oral[i]<.03&&regions.Guard.At(x,y)>.2){
                        lipR.Add(Red(c));lipB.Add(Blue(c));lights.Add(c.Y);
                    }else if(ring[i]<.08&&outside.At(x,y)>.2&&regions.Outline.At(x,y)>.55){
                        skinR.Add(Red(c));skinB.Add(Blue(c));
                    }
                }
                MedianLight=lights.Count==0?.4:Median(lights);
                bool reliable=skinR.Count>=6&&lipR.Count>=6;
                double sr=reliable?Median(skinR):0,sb=reliable?Median(skinB):0;
                double dr=reliable?Median(lipR)-sr:0,db=reliable?Median(lipB)-sb:0,distance=dr*dr+db*db;
                // A fitted mouth may straddle a closed, glossy lower lip.
                // Recover colour only with measured lip hue on both sides of
                // that gap, no tooth cluster, and no deep open-mouth shadow.
                double evidence=Fade((Math.Sqrt(distance)-.06)/.19);
                aperture=mouth;
                lipHueR=sr+dr;lipHueB=sb+db;
                turnGuard=Fade((geometry.Turn-.10)/.42)*Fade((Math.Sqrt(distance)-.06)/.10);
                var center=face.Points[0]+.5*(face.Points[17]-face.Points[0]);
                bool left=(center-face.Points[61]).LengthSquared<(center-face.Points[291]).LengthSquared;
                farSide=face.Points[left?61:291];
                across=face.Points[left?291:61]-farSide;
                across/=Math.Max(.00000001,across.LengthSquared);
                double vivid=Fade((dr-.23)/.19)*Fade((sr+dr-.49)/.22);
                if(mouth!=null&&reliable&&gapR.Count>16){
                    double ratio=Median(gapL)/Math.Max(.06,MedianLight);
                    closedTint=Fade((ratio-.51)/.17)*Fade((1.10-ratio)/.20)*
                        Fade((.115-Math.Abs(Median(gapR)-sr-dr))/.07)*
                        Fade((.078-Math.Abs(Median(gapB)-sb-db))/.05)*
                        Fade((.065-enamel/(double)gapL.Count)/.05);
                }
                for(int i=0;i<alpha.Length;i++){
                    double nx=(x0+((i%gridW)+.5)*Bounds.Width/gridW)/w,ny=(y0+((i/gridW)+.5)*Bounds.Height/gridH)/h;
                    double stain=geometry.Stain.At(nx,ny);
                    if((oral[i]>=1&&closedTint<=0&&vivid<=0)||!extended&&ring[i]<=0&&stain<=0){filled[i]=0;continue;}
                    var c=new ColorSample(px[4*i]/65535d,px[4*i+1]/65535d,px[4*i+2]/65535d);
                    double membership=prior[i],extension=0;
                    if(distance>.0025){
                        double dot=((Red(c)-sr)*dr+(Blue(c)-sb)*db)/distance;
                        double color=Fade((dot-.08)/.61);
                        membership=ring[i]*color;
                        // Only extend beyond the mesh along the photographed
                        // lipstick hue. A pink cheek alone is insufficient.
                        if(mouth!=null&&vivid>0&&stain>0&&dr>.23&&dot>.38){
                            double mismatch=Math.Abs((Red(c)-sr)*db-(Blue(c)-sb)*dr)/distance;
                            extension=stain*vivid*Fade((dot-.44)/.33)*Fade((.57-mismatch)/.36);
                        }
                        // Strong original lipstick can sit just beyond the fitted vermilion.
                        // Extend fading only along its measured chroma, with a narrow geometric stop.
                        double orth=!extended?1:Math.Abs((Red(c)-sr)*db-(Blue(c)-sb)*dr)/distance;
                        if(dot>.68&&orth<.40){
                            double x=(x0+((i%gridW)+.5)*Bounds.Width/gridW)/w,y=(y0+((i/gridW)+.5)*Bounds.Height/gridH)/h;
                            pigment[i]=geometry.ColorRim.At(x,y)*Fade((dot-.68)/.38)*Fade((.40-orth)/.25)*(1-oral[i]);
                        }
                    }
                    // Chroma alone underestimates dark or specular lip interiors. The
                    // additional mode fills only the trusted interior of the mesh.
                    double interior=Fade((prior[i]-.52)/.45);
                    double body=Fade((geometry.SoftCore.At(nx,ny)-.15)/.84);
                    double baseTint=.88*body+(Math.Max(membership,.82*interior)-.88*body)*evidence;
                    double lipInside=vivid*Fade((Red(c)-Math.Max(.46,.62*(sr+dr)))/.22);
                    double cut=oral[i]*(1-closedTint);
                    if(lipInside>0)cut*=1-lipInside*(1-regions.Mouth.At(nx,ny));
                    filled[i]=Math.Max(baseTint,extension)*(1-cut);
                    // Preserve the original non-fill swatch and fading modes.
                    if(oral[i]>=1||!extended&&ring[i]<=0)continue;
                    alpha[i]=membership*(1-oral[i]);if(extended)pigment[i]=Math.Max(alpha[i],pigment[i]);
                }
            }
            internal double Preserve(double coverage,double x,double y,ColorSample c){
                if(coverage<=0)return 0;
                if(aperture!=null&&closedTint<1)
                    coverage*=1-(1-closedTint)*(1-Fade((Red(c)-.47)/.23))*Fade((aperture.At(x,y)-.34)/.62);
                // Luminance is measured per original full-resolution pixel.
                // Sub-pixel speculars and dark seams can disappear in the grid.
                double light=c.Y,ratio=light/Math.Max(.065,MedianLight);
                double dark=Fade((ratio-.32+.26*Fade((Red(c)-.40)/.30))/.36);
                if(turnGuard>0){
                    // The far corner of a turned face may be projected onto
                    // hair or background. Demand both hue and pigment there.
                    double t=Vector.Multiply(new Point(x,y)-farSide,across);
                    double tip=turnGuard*Fade((.24-t)/.16);
                    double tint=Fade((Red(c)-.69*lipHueR)/.095)*Fade((.080-Math.Abs(Blue(c)-lipHueB))/.04);
                    coverage*=1-tip*(1-tint);
                }
                double specular=Fade((light-MedianLight-.14)/.22)*Fade((light-.47)/.22);
                return coverage*dark*(1-.96*specular);
            }
            internal double At(Point p,bool originalPigment=false,bool fillInterior=false){
                if(alpha==null||p.X<Bounds.X||p.Y<Bounds.Y||p.X>=Bounds.X+Bounds.Width||p.Y>=Bounds.Y+Bounds.Height)return 0;
                double x=Math.Max(0,(p.X-Bounds.X)*gridW/Bounds.Width-.5),y=Math.Max(0,(p.Y-Bounds.Y)*gridH/Bounds.Height-.5);
                int ix=(int)x,iy=(int)y,rx=Math.Min(gridW-1,ix+1),by=Math.Min(gridH-1,iy+1);
                double fx=x-ix,fy=y-iy;
                var field=originalPigment?pigment:fillInterior?filled:alpha;
                return (field[iy*gridW+ix]*(1-fx)+field[iy*gridW+rx]*fx)*(1-fy)+(field[by*gridW+ix]*(1-fx)+field[by*gridW+rx]*fx)*fy;
            }
        }
    }
}
#endif
