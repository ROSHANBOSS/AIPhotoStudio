#if !STABLE
using System;
using System.Threading;

namespace AIPhotoStudio
{
    internal static partial class SpotHealing
    {
        // Infer a straight or weakly converging structure from opposite sides of
        // the repair circle. Only used by the dedicated local structure repair tool.
        private sealed class ThroughLine
        {
            internal double Cos,Sin,Spread,Cost=double.PositiveInfinity,Noise;
        }
        private static bool ReadLinear(Surface surface,double x,double y,out Color3 color)
        {
            int i=(int)Math.Floor(x),j=(int)Math.Floor(y);
            Color3 a,b,c,d;double alpha;color=new Color3();
            if(!surface.OriginalAt(i,j,out a,out alpha)||alpha<.99||
                !surface.OriginalAt(i+1,j,out b,out alpha)||alpha<.99||
                !surface.OriginalAt(i,j+1,out c,out alpha)||alpha<.99||
                !surface.OriginalAt(i+1,j+1,out d,out alpha)||alpha<.99)return false;
            double u=x-i,v=y-j;
            color=(a*(1-u)+b*u)*(1-v)+(c*(1-u)+d*u)*v;return true;
        }
        private static bool Section(Surface surface,Spot spot,ThroughLine axis,double across,double side,out Color3 average)
        {
            average=new Color3();
            for(int i=0;i<3;i++){
                double along=(1.045+.11*i)*side;
                double normal=across*(1+axis.Spread*along);
                Color3 color;
                if(!ReadLinear(surface,spot.X+spot.Radius*(normal*axis.Cos-along*axis.Sin),
                    spot.Y+spot.Radius*(normal*axis.Sin+along*axis.Cos),out color))return false;
                average+=color*(i==0?.50:i==1?.30:.20);
            }
            return true;
        }
        private static void ScoreSection(Surface surface,Spot spot,ThroughLine best,double theta,double spread)
        {
            var axis=new ThroughLine{Cos=Math.Cos(theta),Sin=Math.Sin(theta),Spread=spread};
            double contrast=0,outer=0,error=0,aa=0,bb=0,ab=0;Color3 previous=new Color3(),left=new Color3(),right=new Color3();
            const int samples=21;
            for(int j=0;j<samples;j++){
                double u=(2.0*j/(samples-1)-1)*.88;
                Color3 a,b;
                if(!Section(surface,spot,axis,u,-1,out a)||!Section(surface,spot,axis,u,1,out b))return;
                var mid=(a+b)*.5;
                if(j>0){
                    double d=(mid-previous).Energy;
                    contrast+=d;
                    double ga=BrushLuma(a-left),gb=BrushLuma(b-right);
                    aa+=ga*ga;bb+=gb*gb;ab+=ga*gb;
                    if(Math.Abs(u-.044)>.35)outer+=d;
                }
                previous=mid;left=a;right=b;
                error+=(a-b).Energy;
            }
            // Opposite profiles must agree and contain a non-trivial edge.
            // Penalize perspective unless the data really supports it.
            if(contrast<.0014)return;
            // Prefer evidence on both flanks over an isolated dark streak
            // crossing the centre (such as a wire in front of moulding).
            double cost=(error+.0001)/(contrast+.0038)+Math.Abs(spread)*.44;
            double support=ImagingRecipe.Ramp(.12,.48,outer/contrast);
            cost+=.72*(1-support);
            // A seam can run through a cast shadow. Its two flanks can
            // have different absolute levels but matching signed gradients.
            double noise=Math.Sqrt(error/samples);
            double match=ab/Math.Sqrt(Math.Max(1e-12,aa*bb));
            if(cost>.83)cost+=.70;
            if(noise<.105&&Math.Min(aa,bb)>.009&&match>.72)
                cost=Math.Min(cost,.84+(1-match)*1.5+noise+Math.Abs(spread)*.8);
            if(cost<best.Cost){
                best.Cos=axis.Cos;best.Sin=axis.Sin;best.Spread=spread;best.Cost=cost;
                best.Noise=Math.Min(noise,.036);
            }
        }
        private static bool TryLinearRepair(Surface surface,Spot spot,Func<int,int,double> protect,CancellationToken cancel)
        {
            if(spot.Radius<3)return false;
            var best=new ThroughLine();
            const int steps=64;
            for(int k=0;k<steps;k++){
                if((k&7)==0)cancel.ThrowIfCancellationRequested();
                ScoreSection(surface,spot,best,k*Math.PI/steps,0);
            }
            if(best.Cost>2.5)return false;
            double theta=Math.Atan2(best.Sin,best.Cos);
            for(int k=-4;k<=4;k++){
                cancel.ThrowIfCancellationRequested();
                for(int j=-2;j<=2;j++)ScoreSection(surface,spot,best,theta+k*Math.PI/256,j*.035);
            }
            if(best.Cost>1.43)return false;
            var box=spot.Bounds;
            for(int y=box.Y;y<box.Y+box.Height;y++){
                cancel.ThrowIfCancellationRequested();
                for(int x=box.X;x<box.X+box.Width;x++){
                    double u=(x-spot.X)/spot.Radius,v=(y-spot.Y)/spot.Radius;
                    double d=u*u+v*v;
                    if(d>=1)continue;
                    double along=v*best.Cos-u*best.Sin;
                    double across=(u*best.Cos+v*best.Sin)/(1+best.Spread*along);
                    Color3 a,b,original;double alpha;
                    if(!surface.OriginalAt(x,y,out original,out alpha)||alpha<.99||
                        !Section(surface,spot,best,across,-1,out a)||!Section(surface,spot,best,across,1,out b))continue;
                    double blend=.5+.44*along;
                    var predicted=a*(1-blend)+b*blend;
                    // Keep the actual texture wherever it matches the continuation.
                    double noise=Math.Max(.007,.62*best.Noise+.36*Math.Sqrt((a-b).Energy));
                    double confidence=ImagingRecipe.Ramp(noise,2.6*noise,Math.Sqrt((predicted-original).Energy));
                    double amount=spot.Strength*confidence*Falloff(Math.Sqrt(d));
                    if(protect!=null)amount*=1-protect(x,y);
                    surface.Blend(x,y,predicted,amount);
                }
            }
            return true;
        }
    }
}
#endif
