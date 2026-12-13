using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace AIPhotoStudio
{
    internal static partial class SpotHealing
    {
        // The selected radius describes the dark core. A new-format stroke may
        // follow the connected pigment tail, but only over a bounded distance.
        internal static double ContourMargin(double radius){return Math.Min(12,1.35*radius);}

        private static bool HealPigmentContour(Surface surface,Spot spot,Spot[] marked,Func<int,int,bool> allowed,CancellationToken cancel,bool preserveDetail,bool touchesLip)
        {
            double radius=spot.Radius;
            if(radius<2.5)return false;
            double extent=radius+ContourMargin(radius);
            var samples=new List<Tap>();
            foreach(double scale in new[]{.85,1.02,1.19}){
                foreach(var tap in PigmentRing(surface,spot,marked,scale*extent)){
                    int x=spot.X+(int)Math.Round(tap.U*radius),y=spot.Y+(int)Math.Round(tap.V*radius);
                    if(allowed(x,y))samples.Add(tap);
                }
            }
            if(samples.Count<28)return false;
            var background=Model(samples.ToArray());if(background==null)return false;
            for(int i=0;i<2;i++){
                var good=samples.OrderBy(t=>(t.Target-background.Target.At(t.U,t.V)).Energy).Take(7*samples.Count/10).ToArray();
                background=Model(good);if(background==null)return false;
            }
            var center=PigmentRing(surface,spot,marked,Math.Max(1,.17*radius));
            if(center.Count<18)return false;
            double depth=Light(background.Target.Center)-MedianLight(center);
            double sigma=Math.Max(.004,background.Variation);
            if(depth<Math.Max(.034,2.4*sigma))return false;
            double threshold=Math.Max(.055*depth,.80*sigma);
            Func<int,int,double> deficit=(x,y)=>{
                Color3 original;
                if(!SkinSample(surface,x,y,out original))return 0;
                return Light(background.Target.At((x-spot.X)/radius,(y-spot.Y)/radius)-original);
            };
            // Stop each ray at the first recovered piece of skin. A second dark
            // dot on the far side of that gap is outside this connected mark.
            var reaches=new double[BoundarySamples];
            double step=Math.Max(.65,Math.Min(1.5,radius/9));
            for(int k=0;k<reaches.Length;k++){
                double recovered=-1;reaches[k]=extent;
                for(double d=.24*radius;d<=extent;d+=step){
                    int x=spot.X+(int)Math.Round(d*BoundaryX[k]),y=spot.Y+(int)Math.Round(d*BoundaryY[k]);
                    if(!allowed(x,y)||Occupied(x,y,0,marked,spot)){reaches[k]=d;break;}
                    if(deficit(x,y)<=threshold){
                        if(recovered<0)recovered=d;
                        if(d-recovered>=.9*step){reaches[k]=recovered+.6*step;break;}
                    }else recovered=-1;
                }
            }
            var sorted=reaches.OrderBy(d=>d).ToArray();
            double typical=sorted[sorted.Length/2];
            if(typical>.93*extent||typical<1.3)return false;
            var bounded=new double[reaches.Length];
            for(int k=0;k<bounded.Length;k++){
                double left=reaches[(k+reaches.Length-1)%reaches.Length],right=reaches[(k+1)%reaches.Length];
                bounded[k]=Math.Min(1.48*typical,Math.Min(reaches[k],.5*(left+right)+step));
            }
            double limit=Math.Max(.009,Math.Min(.041,1.65*sigma));
            // Estimate a smooth pigment lift over the connected spot. Pixels
            // on the same shell receive a common luminance offset, so an
            // individual pore is not driven towards the fitted background.
            double halfDepthRadius=0;
            if(preserveDetail){
                const int shells=6;
                double last=depth;
                for(int band=1;band<=shells;band++){
                    var residuals=new List<double>(bounded.Length);
                    for(int k=0;k<bounded.Length;k++){
                        double r=bounded[k]*band/shells;
                        int sx=spot.X+(int)Math.Round(r*BoundaryX[k]),sy=spot.Y+(int)Math.Round(r*BoundaryY[k]);
                        if(allowed(sx,sy)&&!Occupied(sx,sy,0,marked,spot))residuals.Add(deficit(sx,sy));
                    }
                    residuals.Sort();
                    double current=band==shells||residuals.Count==0?0:Clamp(residuals[residuals.Count/2],0,last);
                    if(current<=.5*depth){
                        halfDepthRadius=Clamp((band-1+(last-.5*depth)/(last-current))/shells,.23,.78)*typical;
                        break;
                    }
                    last=current;
                }
            }
            var rect=spot.Bounds;
            for(int y=rect.Y;y<rect.Y+rect.Height;y++){
                cancel.ThrowIfCancellationRequested();
                for(int x=rect.X;x<rect.X+rect.Width;x++){
                    int dx=x-spot.X,dy=y-spot.Y;
                    double d=Math.Sqrt((double)dx*dx+(double)dy*dy);
                    if(d>=extent||!allowed(x,y)||Occupied(x,y,0,marked,spot))continue;
                    double angle=Math.Atan2(dy,dx)*bounded.Length/(2*Math.PI);
                    if(angle<0)angle+=bounded.Length;
                    int k=(int)angle;
                    double reach=bounded[k]+(angle-k)*(bounded[(k+1)%bounded.Length]-bounded[k]);
                    double feather=Math.Max(1,Math.Min(3,.22*reach));
                    double weight=ImagingRecipe.Ramp(0,1,(reach+.50*feather-d)/feather);
                    if(weight<=0)continue;
                    Color3 original;if(!SkinSample(surface,x,y,out original))continue;
                    Color3 skin=background.Target.At(dx/radius,dy/radius);
                    double dark=Light(skin-original);
                    // Fade down at a recovered original pixel instead of copying
                    // the fitted plane across highlights, stray hairs or healthy skin.
                    if(d>.60*typical)weight*=ImagingRecipe.Ramp(-.35*threshold,1.35*threshold,dark);
                    if(d>radius&&dark<.24*depth){
                        int aheadX=x+(int)Math.Round(2*dx/d),aheadY=y+(int)Math.Round(2*dy/d);
                        // At a mouth or crease the outward intensity can fall again.
                        // A weak tail requires another brighter skin sample ahead.
                        double recovery=dark-deficit(aheadX,aheadY);
                        weight*=ImagingRecipe.Ramp(.45*threshold,1.45*threshold,recovery);
                    }
                    // The contour's original intensity guard rejects lip-border
                    // pixels even when a fitted skin ellipse reaches across them.
                    if(touchesLip&&weight<=0)continue;
                    Color3 tint=original-skin;double luma=Light(tint);
                    Color3 chroma=tint-new Color3(luma,luma,luma);
                    if(preserveDetail){
                        double scaled=d/(halfDepthRadius*(.8+.2*reach/typical));
                        double fade=ImagingRecipe.Ramp(0,1,(reach+.5*feather-d)/Math.Max(1,.4*reach));
                        double lift=depth*Math.Exp(-Math.Log(2)*scaled*scaled)*fade;
                        surface.Blend(x,y,original+new Color3(lift,lift,lift)-chroma*(.95*weight),spot.Strength);
                    }else{
                        double detail=Clamp(Light(SkinDetail(surface,x,y,original,1)),-limit,limit);
                        surface.Blend(x,y,skin+chroma*.05+new Color3(detail,detail,detail),weight*spot.Strength);
                    }
                }
            }
            return true;
        }
    }
}
