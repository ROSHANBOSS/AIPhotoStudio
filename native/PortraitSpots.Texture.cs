using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace AIPhotoStudio
{
    internal static partial class SpotHealing
    {
        private static double Light(Color3 c){return .299*c.R+.587*c.G+.114*c.B;}

        private static bool SkinSample(Surface surface,int x,int y,out Color3 color)
        {
            double alpha;
            return surface.OriginalAt(x,y,out color,out alpha)&&alpha>=.92;
        }

        private static List<Tap> PigmentRing(Surface surface,Spot spot,Spot[] marked,double radius)
        {
            var ring=new List<Tap>(BoundarySamples);
            for(int i=0;i<BoundarySamples;i++){
                int dx=(int)Math.Round(radius*BoundaryX[i]),dy=(int)Math.Round(radius*BoundaryY[i]);
                int x=spot.X+dx,y=spot.Y+dy;
                Color3 color;
                if(Occupied(x,y,0,marked,spot)||!SkinSample(surface,x,y,out color))continue;
                ring.Add(new Tap{U=dx/spot.Radius,V=dy/spot.Radius,Target=color});
            }
            return ring;
        }

        private static double MedianLight(List<Tap> ring)
        {
            var light=ring.Select(t=>Light(t.Target)).OrderBy(v=>v).ToArray();
            return (light[(light.Length-1)/2]+light[light.Length/2])*.5;
        }

        private static bool HealPortraitTexture(Surface surface,Spot spot,Spot[] marked,CancellationToken cancel,bool adaptive)
        {
            if(spot.Radius<3)return false;
            var outside=PigmentRing(surface,spot,marked,1.35*spot.Radius);
            var core=PigmentRing(surface,spot,marked,Math.Max(1,.10*spot.Radius));
            if(outside.Count<18||core.Count<18)return false;
            double center=MedianLight(core),reference=MedianLight(outside);
            // Very faint or light marks have no measurable dark shoulder. Let the
            // ordinary donor reconstruction handle them inside the confirmed brush.
            if(reference-center<.025)return false;
            double shoulder=spot.Radius,edge=spot.Radius,previous=0,previousRadius=0;
            for(int i=2;i<=12;i++){
                double radius=i*spot.Radius/10;
                var ring=PigmentRing(surface,spot,marked,radius);
                if(ring.Count<18)continue;
                double recovery=(MedianLight(ring)-center)/(reference-center);
                if(recovery>=.78&&previous<.78)
                    edge=Math.Min(edge,previousRadius+(radius-previousRadius)*(.78-previous)/(recovery-previous));
                if(recovery>=.90){
                    shoulder=radius;break;
                }
                previous=recovery;previousRadius=radius;
            }
            var samples=PigmentRing(surface,spot,marked,1.14*shoulder);
            samples.AddRange(PigmentRing(surface,spot,marked,1.40*shoulder));
            if(samples.Count<36)return false;
            var fit=Model(samples.ToArray());
            if(fit==null)return false;
            // Neighbouring freckles and isolated highlights should not set the
            // skin tone under this mark. Refit the local slope to the inliers.
            var inliers=samples.OrderBy(t=>(t.Target-fit.Target.At(t.U,t.V)).Energy)
                .Take((int)(.78*samples.Count)).ToArray();
            fit=Model(inliers);
            if(fit==null)return false;
            // At a broad, graded edge the nearest ring can still carry pigment.
            // Check its fitted centre against the wider median, with a bounded
            // luminance correction that fades out before reaching healthy skin.
            double lightOffset=Clamp(.55*(reference-Light(fit.Target.Center)),-.006,.006);
            double support=Math.Min(spot.Radius,1.35*edge);
            int step=Math.Max(1,Math.Min(3,(int)Math.Round(.25*shoulder)));
            var noise=new List<double>();
            foreach(var tap in inliers){
                int x=spot.X+(int)Math.Round(spot.Radius*tap.U),y=spot.Y+(int)Math.Round(spot.Radius*tap.V);
                noise.Add(Math.Abs(Light(SkinDetail(surface,x,y,tap.Target,step))));
            }
            noise.Sort();
            double limit=Math.Max(.006,2.0*noise[noise.Count*5/6]);
            // In an optically soft blemish the broad intensity transition is much
            // stronger than neighbouring fine grain. A short circular feather
            // can leave the untreated tail as a ring around a corrected centre.
            bool softMark=adaptive&&reference-center>.085&&noise[noise.Count*4/5]<.012;
            if(softMark)support=Math.Min(spot.Radius,2.05*edge);
            Color3 pigment=softMark?fit.Target.Center-core.Aggregate(new Color3(),(sum,t)=>sum+t.Target)*(1d/core.Count):new Color3();
            double pigmentLight=Light(pigment);
            Color3 chroma=pigment-new Color3(pigmentLight,pigmentLight,pigmentLight);
            double chromaEnergy=chroma.R*chroma.R+chroma.G*chroma.G+chroma.B*chroma.B;
            double coreBias=0;
            foreach(var tap in core){
                int x=spot.X+(int)Math.Round(spot.Radius*tap.U),y=spot.Y+(int)Math.Round(spot.Radius*tap.V);
                coreBias+=Light(SkinDetail(surface,x,y,tap.Target,step));
            }
            // The centre of a small dark spot can bias a high-pass sample low.
            // Compensate at most one display code to avoid a bright cap.
            coreBias=Clamp(coreBias/core.Count,-.0035,0);
            var rect=spot.Bounds;
            for(int y=rect.Y;y<rect.Y+rect.Height;y++){
                cancel.ThrowIfCancellationRequested();
                for(int x=rect.X;x<rect.X+rect.Width;x++){
                    int dx=x-spot.X,dy=y-spot.Y;
                    double distance=Math.Sqrt((double)dx*dx+(double)dy*dy)/support;
                    if(distance>=1)continue;
                    Color3 original;
                    if(!SkinSample(surface,x,y,out original))continue;
                    // Keep fine texture from this position, including pores and
                    // sensor grain. Only replace the broad colour of the mark.
                    var fine=SkinDetail(surface,x,y,original,step);
                    double luminance=Light(fine);
                    if(softMark&&chromaEnergy>.002){
                        double along=((fine.R-luminance)*chroma.R+(fine.G-luminance)*chroma.G+(fine.B-luminance)*chroma.B)/chromaEnergy;
                        luminance-=.8*Clamp(along*pigmentLight,-limit,limit);
                    }
                    double grain=Clamp(luminance,-limit,limit)
                        -coreBias*ImagingRecipe.Ramp(0,.72,1-distance)
                        +lightOffset*ImagingRecipe.Ramp(.25,.82,1-distance);
                    var detail=new Color3(grain,grain,grain);
                    Color3 skin=fit.Target.At(dx/spot.Radius,dy/spot.Radius);
                    Color3 tint=original-skin;
                    double luma=Light(tint);
                    skin+=(tint-new Color3(luma,luma,luma))*(softMark?.025:.04);
                    double amount=spot.Strength*ImagingRecipe.Ramp(0,.30,1-distance);
                    surface.Blend(x,y,skin+detail,amount);
                }
            }
            return true;
        }
    }
}
