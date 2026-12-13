using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;

namespace AIPhotoStudio
{
    internal static partial class PortraitSpots
    {
        // Average the colour of a patch before looking for a freckle. A single
        // pixel of pore texture is a poor reference for faint brown pigment.
        private sealed class SkinSums
        {
            internal readonly double[] Tone,Light,LightSquared;
            internal readonly int Stride;

            internal SkinSums(Plane p,bool measureNoise)
            {
                Stride=p.W+1;
                Tone=new double[Stride*(p.H+1)];
                Light=new double[Tone.Length];
                if(measureNoise)LightSquared=new double[Tone.Length];
                for(int y=0;y<p.H;y++){
                    double tone=0,light=0,squared=0;
                    for(int x=0;x<p.W;x++){
                        int at=(y*p.W+x)*4,i=(y+1)*Stride+x+1;
                        double red=p.Bytes[at+2];
                        double l=p.Lum(at);
                        tone+=(red-p.Bytes[at])/(red+24);
                        light+=l;
                        Tone[i]=Tone[i-Stride]+tone;
                        Light[i]=Light[i-Stride]+light;
                        if(measureNoise){
                            squared+=l*l;
                            LightSquared[i]=LightSquared[i-Stride]+squared;
                        }
                    }
                }
            }
            internal double Mean(double[] values,int x,int y,int half)
            {
                int a=(y-half)*Stride+x-half,side=half*2+1,b=a+side*Stride;
                return (values[b+side]-values[b]-values[a+side]+values[a])/(side*side);
            }
        }

        private static List<PortraitSpot> FindBrownMarks(Plane plane,SkinSums sums,PortraitScene scene,int index,
            int width,int height,double breadth,Func<int,int,bool> inRegion,List<PortraitSpot> primary,CancellationToken cancel)
        {
            var face=scene.Faces[index];
            var area=face.SpotArea.Value;
            var scores=new double[plane.W*plane.H];
            var scales=new byte[scores.Length];
            var tone=new double[8];var dark=new double[8];
            var radii=new[]{Math.Max(3,(int)Math.Round(breadth*.006)),Math.Max(4,(int)Math.Round(breadth*.011)),Math.Max(5,(int)Math.Round(breadth*.016))};
            for(int level=0;level<radii.Length;level++){
                int r=radii[level],half=Math.Max(1,(int)Math.Round(r/3d)),margin=r+half;
                var offsets=Enumerable.Range(0,8).Select(i=>new Point(Math.Round(r*Math.Cos(i*Math.PI/8)),
                    Math.Round(r*Math.Sin(i*Math.PI/8)))).ToArray();
                for(int y=margin;y<plane.H-margin;y++){
                    cancel.ThrowIfCancellationRequested();
                    for(int x=margin;x<plane.W-margin;x++){
                        int px=plane.X+x,py=plane.Y+y;
                        if(!inRegion(px,py))continue;
                        double center=sums.Mean(sums.Tone,x,y,half),light=sums.Mean(sums.Light,x,y,half);
                        // A brown mark should lose proportionally more blue than red.
                        // The broad first check also avoids scoring neutral grain and bright pores.
                        if(center-sums.Mean(sums.Tone,x,y,r)<.016)continue;
                        double low=1,high=0;
                        for(int i=0;i<8;i++){
                            int dx=(int)offsets[i].X,dy=(int)offsets[i].Y;
                            // Opposite patches cancel a locally linear illumination gradient.
                            tone[i]=center-.5*(sums.Mean(sums.Tone,x+dx,y+dy,half)+sums.Mean(sums.Tone,x-dx,y-dy,half));
                            double a=sums.Mean(sums.Light,x+dx,y+dy,half),b=sums.Mean(sums.Light,x-dx,y-dy,half);
                            dark[i]=.5*(a+b)-light;
                            low=Math.Min(low,Math.Min(a,b));high=Math.Max(high,Math.Max(a,b));
                        }
                        // A lens rim or a shadow edge has different surroundings on opposite
                        // sides. Keep the tolerance proportional to the local exposure.
                        if(high-low>.025+.18*light)continue;
                        Array.Sort(tone);Array.Sort(dark);
                        double chroma=(tone[2]+tone[4]+tone[5])/3,shade=(dark[2]+dark[4]+dark[5])/3;
                        if(chroma<.013||shade<.008)continue;
                        double score=Math.Min(chroma*1.8,shade*2.8)+.3*chroma+.25*shade;
                        int pos=y*plane.W+x;
                        if(score>.085 && score>scores[pos]){scores[pos]=score;scales[pos]=(byte)r;}
                    }
                }
            }
            var peaks=new List<PortraitSpot>();
            for(int y=1;y<plane.H-1;y++)for(int x=1;x<plane.W-1;x++){
                int pos=y*plane.W+x;
                if(scales[pos]==0)continue;
                bool peak=true;
                for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                    if(scores[pos+dy*plane.W+dx]>scores[pos])peak=false;
                if(!peak)continue;
                int px=x+plane.X,py=y+plane.Y,r=scales[pos];
                var spot=new PortraitSpot{face=index,x=Q(px/(width-1d)),y=Q(py/(height-1d)),
                    radius=Q(.92*r/Math.Min(width,height)),Score=scores[pos],SearchRadius=r};
                if(!Safe(scene,spot,width,height)||PortraitKeep.Overlaps(scene,spot)||
                    area.NearSmileFold(spot.x,spot.y,1.55)||OpenShadow(plane,spot,width,height,breadth)||
                    !area.OutsideOrbits(spot.x,spot.y)||Enumerable.Range(0,Directions).Any(i=>
                    !area.OutsideOrbits(spot.x+r*U[i]/width,spot.y+r*V[i]/height)))continue;
                if(!FitBetweenFreckles(plane,spot,width,height))continue;
                peaks.Add(spot);
            }
            var selected=new List<PortraitSpot>();
            double spacing=.05*breadth;
            foreach(var spot in peaks.OrderByDescending(s=>s.Score)){
                if(primary.Any(s=>Overlap(s,spot,width,height))||scene.Spots.Any(s=>Overlap(s,spot,width,height)))continue;
                if(selected.Any(s=>{
                    double dx=(s.x-spot.x)*width,dy=(s.y-spot.y)*height;
                    return dx*dx+dy*dy<spacing*spacing;
                }))continue;
                selected.Add(spot);
                if(selected.Count>=8)break;
            }
            return selected;
        }

        private static List<PortraitSpot> FindCheekRelief(Plane plane,SkinSums sums,PortraitScene scene,int index,
            int width,int height,double breadth,Func<int,int,bool> inCheek,PortraitSpot[] existing,CancellationToken cancel)
        {
            var area=scene.Faces[index].SpotArea.Value;
            int sample=Math.Max(5,(int)Math.Round(.024*breadth)),shortEdge=Math.Min(width,height);
            var peaks=new List<PortraitSpot>();
            int r=Math.Max(3,(int)Math.Round(.013*breadth));
            for(int y=sample;y<plane.H-sample;y++){
                cancel.ThrowIfCancellationRequested();
                for(int x=sample;x<plane.W-sample;x++){
                    int px=x+plane.X,py=y+plane.Y;
                    if(!inCheek(px,py))continue;
                    double mean=sums.Mean(sums.Light,x,y,sample);
                    double variance=sums.Mean(sums.LightSquared,x,y,sample)-mean*mean;
                    double noise=Math.Max(.016,Math.Sqrt(Math.Max(0,variance)));
                    int at=(y*plane.W+x)*4;
                    double l=plane.Lum(at);
                    double neighbors=plane.Lum(at-4)+plane.Lum(at+4)+plane.Lum(at-4*plane.W)+plane.Lum(at+4*plane.W);
                    double core=.58*l+.105*neighbors;
                    // Compare with texture in the same cheek. Weak, nearly neutral relief
                    // in dark skin can have substantial local contrast despite little chroma.
                    double score=(mean-core)/noise;
                    if(score<1.8 || mean-core<.024)continue;
                    int closed=0;
                    for(int i=0;i<Directions;i++){
                        int dx=(int)Math.Round(r*U[i]),dy=(int)Math.Round(r*V[i]);
                        if(sums.Mean(sums.Light,x+dx,y+dy,1)>core+.45*noise)closed++;
                    }
                    if(closed<10||LinearTexture(sums,x,y,r))continue;
                    // On a raised spot the shadow and highlight belong to the same repair.
                    int hx=0,hy=0;double peak=mean+1.8*noise;
                    for(int dy=-r;dy<=r;dy++)for(int dx=-r;dx<=r;dx++){
                        if(dx*dx+dy*dy>r*r)continue;
                        int pos=at+4*(dy*plane.W+dx);
                        double hi=.6*plane.Lum(pos)+.1*(plane.Lum(pos-4)+plane.Lum(pos+4)+
                            plane.Lum(pos-plane.W*4)+plane.Lum(pos+plane.W*4));
                        if(hi>peak){peak=hi;hx=dx;hy=dy;}
                    }
                    double nx=(px+.5*hx)/(width-1d),ny=(py+.5*hy)/(height-1d);
                    var spot=new PortraitSpot{face=index,x=Q(nx),y=Q(ny),radius=Q(r/(double)shortEdge),Score=score,SearchRadius=r};
                    if(!Safe(scene,spot,width,height)||PortraitKeep.Overlaps(scene,spot)||
                        area.NearSmileFold(nx,ny,1.55)||!area.OutsideOrbits(nx,ny)||FollowsCrease(plane,spot,width,height)||
                        Enumerable.Range(0,Directions).Any(i=>!area.OutsideOrbits(nx+r*U[i]/width,ny+r*V[i]/height)))continue;
                    peaks.Add(spot);
                }
            }
            var selected=new List<PortraitSpot>();
            foreach(var spot in peaks.OrderByDescending(s=>s.Score)){
                if(existing.Any(s=>Overlap(s,spot,width,height))||scene.Spots.Any(s=>Overlap(s,spot,width,height)))continue;
                if(selected.Any(s=>{
                    double dx=(s.x-spot.x)*width,dy=(s.y-spot.y)*height;
                    return dx*dx+dy*dy<sample*sample;
                }))continue;
                selected.Add(spot);
                if(selected.Count==6)break;
            }
            return selected;
        }

        private static bool LinearTexture(SkinSums sums,int x,int y,int radius)
        {
            // Structure tensor of smoothed luminance. On a thin strand the gradient
            // repeatedly points across the same line; a compact mark has more than one axis.
            double xx=0,xy=0,yy=0;
            for(int dy=-radius;dy<=radius;dy+=2)for(int dx=-radius;dx<=radius;dx+=2){
                if(dx*dx+dy*dy>radius*radius)continue;
                int px=x+dx,py=y+dy;
                double gx=sums.Mean(sums.Light,px+1,py,1)-sums.Mean(sums.Light,px-1,py,1);
                double gy=sums.Mean(sums.Light,px,py+1,1)-sums.Mean(sums.Light,px,py-1,1);
                xx+=gx*gx;xy+=gx*gy;yy+=gy*gy;
            }
            double trace=xx+yy;
            return trace>0 && (xx-yy)*(xx-yy)+4*xy*xy>4d/9*trace*trace;
        }
    }
}

