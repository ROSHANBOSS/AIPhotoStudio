using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class PortraitSpots
    {
        internal static bool InsideCircle(double[] box,double x,double y)
        {
            double u=2*(x-box[0])/box[2]-1,v=2*(y-box[1])/box[3]-1;
            return u*u+v*v<=1;
        }
        internal static bool CircleFootprint(double[] box,PortraitSpot p,int w,int h)
        {
            double r=p.radius*Math.Min(w,h);
            return Enumerable.Range(0,Directions).All(i=>InsideCircle(box,p.x+r*U[i]/w,p.y+r*V[i]/h));
        }
        // Only a user-drawn ellipse enables the lower threshold and light-spot channel.
        // Percentile comparisons reject sloping shadows that are dark on just one side.
        private static double CircleSignal(Plane p,int x,int y,double r,double[] tone,double[] red)
        {
            int q=p.At(x,y);
            if(p.Bytes[q+3]<238)return 0;
            double l=0,c=0;int inner=Math.Max(1,(int)Math.Round(.22*r));
            for(int i=0;i<4;i++){
                int a=p.At(x+(i<2?(i==0?inner:-inner):0),y+(i>=2?(i==2?inner:-inner):0));
                l+=p.Lum(a);c+=p.Red(a);
            }
            l=l*.11+.56*p.Lum(q);c=c*.11+.56*p.Red(q);
            for(int i=0;i<Directions;i++){
                int a=p.At(x+(int)Math.Round(r*U[i]),y+(int)Math.Round(r*V[i]));
                if(p.Bytes[a+3]<238)return 0;
                tone[i]=p.Lum(a);red[i]=p.Red(a);
            }
            Array.Sort(tone);Array.Sort(red);
            double dark=tone[3]-l,light=l-tone[8],reddish=c-red[8];
            return Math.Max(Math.Max(dark,light*.78)-.35*(tone[8]-tone[3]),
                1.20*reddish-.30*(red[8]-red[3]))+.22*Math.Max(0,Math.Min(dark,reddish));
        }
        private static bool DrawnSkinContinues(Plane p,int x,int y,double r,double breadth,Vector inward)
        {
            // Sloping light on a turned forehead can change all three channel levels
            // while preserving their proportions. Compare against this person's inner skin.
            double d=Math.Max(2*r,.045*breadth);
            int ix=x+(int)Math.Round(inward.X*d),iy=y+(int)Math.Round(inward.Y*d);
            int half=Math.Max(1,(int)Math.Round(.24*r));
            var reference=Enumerable.Range(0,3).Select(c=>PatchChannel(p,ix,iy,half,c)).ToArray();
            double total=reference.Sum();if(!(total>30))return false;
            for(int i=0;i<Directions;i++){
                int xx=x+(int)Math.Round(1.38*r*U[i]),yy=y+(int)Math.Round(1.38*r*V[i]);
                var rgb=Enumerable.Range(0,3).Select(c=>PatchChannel(p,xx,yy,half,c)).ToArray();
                double sum=rgb.Sum();
                if(!(sum>.64*total&&sum<1.36*total)||Enumerable.Range(0,3).Any(c=>Math.Abs(rgb[c]/sum-reference[c]/total)>.068))return false;
            }
            return true;
        }
        private static PortraitSpot FitDeepCircle(Plane plane,PortraitSpot s,PortraitScene scene,double[] box,int w,int h)
        {
            int cx=(int)Math.Round(s.x*(w-1)),cy=(int)Math.Round(s.y*(h-1));double r=s.radius*Math.Min(w,h);
            var ring=new double[Directions];var middle=new double[Directions];
            for(int i=0;i<Directions;i++){
                ring[i]=plane.Lum(plane.At(cx+(int)Math.Round(1.8*r*U[i]),cy+(int)Math.Round(1.8*r*V[i])));
                middle[i]=plane.Lum(plane.At(cx+(int)Math.Round(r*U[i]),cy+(int)Math.Round(r*V[i])));
            }
            double skin=ring.OrderBy(v=>v).ElementAt(6);
            double depth=skin-plane.Lum(plane.At(cx,cy));
            if(depth<.045)return null;
            if(skin-middle.OrderBy(v=>v).ElementAt(5)<.015){
                if(depth<.11)return null;
                // Leave room for the colour tail of a steep red or brown core.
                // Only the rendering fit decides which of these skin pixels to touch.
                var compact=s.Adjusted(100,true);compact.AdaptiveRepair=false;compact.radius=Q(1.45*s.radius);
                return Safe(scene,compact,w,h)&&CircleFootprint(box,compact,w,h)&&!PortraitKeep.Overlaps(scene,compact)?compact:null;
            }
            double dx=0,dy=0,total=0;int span=(int)Math.Ceiling(1.35*r);
            for(int y=-span;y<=span;y++)for(int x=-span;x<=span;x++){
                if(x*x+y*y>span*span)continue;
                double weight=Math.Max(0,skin-.025-plane.Lum(plane.At(cx+x,cy+y)));
                dx+=weight*x;dy+=weight*y;total+=weight;
            }
            if(total<=0)return null;
            var fit=s.Adjusted(100,true);fit.AdaptiveRepair=false;double limit=Math.Max(1,Math.Sqrt(dx*dx+dy*dy)/(.45*r*total));
            fit.x=Q((cx+dx/(total*limit))/(w-1));fit.y=Q((cy+dy/(total*limit))/(h-1));
            for(double size=1.85;size>=1.15;size-=.15){
                fit.radius=Q(s.radius*size);
                if(Safe(scene,fit,w,h)&&CircleFootprint(box,fit,w,h)&&!PortraitKeep.Overlaps(scene,fit))return fit;
            }
            return null;
        }
        private static bool FitLipMark(Plane p,PortraitScene scene,PortraitSpot spot,int w,int h,double breadth)
        {
            var face=scene.Faces[spot.face];int cx=(int)Math.Round(spot.x*(w-1)),cy=(int)Math.Round(spot.y*(h-1));
            if(face.Regions.Value.Lips.At(spot.x,spot.y)>=.15)return false;
            double radius=spot.radius*Math.Min(w,h),probe=Math.Max(3.5,Math.Min(.033*breadth,1.65*radius));
            var ring=new double[Directions];var reach=new double[Directions];
            double center=p.Lum(p.At(cx,cy));
            for(int i=0;i<Directions;i++)
                ring[i]=p.Lum(p.At(cx+(int)Math.Round(probe*U[i]),cy+(int)Math.Round(probe*V[i])));
            Array.Sort(ring);
            double depth=ring[6]-center;
            // A compact ink/brown spot is surrounded by lighter skin on every
            // side. Open lip folds, dark corners and teeth do not meet this test.
            if(depth<.085||ring[1]-center<.50*depth)return false;
            for(int i=0;i<Directions;i++){
                double d=1;
                for(;d<=probe;d+=.75){
                    double value=p.Lum(p.At(cx+(int)Math.Round(d*U[i]),cy+(int)Math.Round(d*V[i])));
                    if(value>=center+.65*depth)break;
                }
                reach[i]=d;
            }
            Array.Sort(reach);
            if(reach[1]<1.5||reach[10]>2.6*reach[1]||reach[10]>probe)return false;
            double fitted=Math.Min(.025*breadth,Math.Min(radius*1.3,1.6*reach[9]));
            spot.LipMargin=true;spot.AdaptiveRepair=true;
            for(double r=fitted;r>=Math.Max(2,.85*reach[6]);r-=.5){
                spot.radius=Q(r/Math.Min(w,h));
                if(Safe(scene,spot,w,h))return true;
            }
            return false;
        }
        internal static bool FitManualLip(PortraitSpot point,PortraitSpot[] candidates,PortraitScene scene,int w,int h)
        {
            double radius=point.radius*Math.Min(w,h);
            var nearest=candidates.Where(s=>s.LipMargin&&s.face==point.face)
                .Select(s=>new {Spot=s,Distance=Math.Sqrt(Math.Pow((s.x-point.x)*(w-1),2)+Math.Pow((s.y-point.y)*(h-1),2))})
                .Where(item=>item.Distance<=Math.Min(.52*radius,.67*item.Spot.radius*Math.Min(w,h)))
                .OrderBy(item=>item.Distance).FirstOrDefault();
            if(nearest==null)return false;
            point.x=nearest.Spot.x;point.y=nearest.Spot.y;
            point.radius=Math.Min(point.radius,nearest.Spot.radius);
            point.AdaptiveRepair=true;point.LipMargin=true;point.Edge=false;
            return Safe(scene,point,w,h);
        }
        private static bool CrossesFineLine(Plane p,int x,int y,double radius)
        {
            // A pore beside a long crease can have local contrast of its own.
            // Read beyond both ends of the brush before suggesting it.
            int first=Math.Max(4,Math.Min(7,(int)Math.Round(radius)));
            for(int r=first;r<=first+4;r+=4){
                Vector middle=TextureOrientation(p,x,y,r,true);
                double strength=middle.Length;
                if(strength<.53)continue;
                middle/=strength;
                double angle=.5*Math.Atan2(middle.Y,middle.X);
                int dx=(int)Math.Round(-1.35*r*Math.Sin(angle)),dy=(int)Math.Round(1.35*r*Math.Cos(angle));
                double left=TextureOrientation(p,x+dx,y+dy,r,true)*middle;
                double right=TextureOrientation(p,x-dx,y-dy,r,true)*middle;
                if(Math.Min(left,right)>.28&&left+right>.90)return true;
            }
            return false;
        }
        internal static PortraitSpot[] FindCircle(BitmapSource image,PortraitScene scene,int index,double[] box,CancellationToken cancel)
        {
            if(box==null||box.Length!=4||box.Any(v=>double.IsNaN(v)||double.IsInfinity(v))||box[0]<0||box[1]<0||
                box[2]<=0||box[3]<=0||box[0]+box[2]>1.000001||box[1]+box[3]>1.000001)throw new ArgumentException("请在原图上圈出查找范围。");
            int w=image.PixelWidth,h=image.PixelHeight;var face=scene.Faces[index];var area=face.SpotArea.Value;
            double breadth=Math.Min(face.Box.w*w,face.Box.h*h);
            int left=(int)Math.Floor(box[0]*(w-1)),top=(int)Math.Floor(box[1]*(h-1));
            int right=(int)Math.Ceiling((box[0]+box[2])*(w-1)),bottom=(int)Math.Ceiling((box[1]+box[3])*(h-1));
            int pad=(int)Math.Ceiling(.08*breadth)+4;
            var p=new Plane{X=Math.Max(0,left-pad),Y=Math.Max(0,top-pad)};
            p.W=Math.Min(w,right+pad+1)-p.X;p.H=Math.Min(h,bottom+pad+1)-p.Y;
            p.Bytes=new byte[checked(p.W*p.H*4)];
            new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0).CopyPixels(new Int32Rect(p.X,p.Y,p.W,p.H),p.Bytes,p.W*4,0);
            var scales=new[]{Math.Max(2.3,.008*breadth),Math.Max(3.4,.015*breadth),Math.Max(5.1,.026*breadth)};
            var tone=new double[Directions];var red=new double[Directions];var widths=new double[Directions];
            var hits=new List<PortraitSpot>();int step=Math.Max(1,(int)(breadth/450));
            Vector inward=new Vector((face.Points[9].X-face.Points[10].X)*(w-1),(face.Points[9].Y-face.Points[10].Y)*(h-1));
            if(inward.Length>0)inward.Normalize();
            for(int y=top;y<=bottom;y+=step){
                cancel.ThrowIfCancellationRequested();
                for(int x=left;x<=right;x+=step){
                    double nx=x/(w-1d),ny=y/(h-1d);
                    if(!InsideCircle(box,nx,ny)||!area.OutsideOrbits(nx,ny))continue;
                    bool margin=area.LipMarginAt(nx,ny);
                    if(!area.Contains(nx,ny,true,true,true,margin))continue;
                    double best=.016,r=0;
                    foreach(double scale in scales){
                        double s=CircleSignal(p,x,y,scale,tone,red);
                        if(s>best+.002){best=s;r=scale;}
                    }
                    if(r==0)continue;
                    double radius=Math.Max(2.1,Math.Min(1.35*r,RepairRadius(p,x,y,r,widths)));
                    var spot=new PortraitSpot{face=index,x=Q(nx),y=Q(ny),radius=Q(radius/Math.Min(w,h)),SearchRadius=r,Score=best};
                    if(margin){
                        if(!FitLipMark(p,scene,spot,w,h,breadth))continue;
                    }else if(!area.Contains(nx,ny,true,true)){
                        if(inward.Length<.5||!DrawnSkinContinues(p,x,y,radius,breadth,inward))continue;
                        spot.Edge=true;
                    }
                    // At a brow bank a large brush can cross into the protected ring although
                    // the small spot is visibly separate. Keep the tested inner footprint.
                    while(spot.radius*Math.Min(w,h)>Math.Max(2.8,.46*radius)&&!Safe(scene,spot,w,h))
                        spot.radius=Q(.82*spot.radius);
                    if(CircleFootprint(box,spot,w,h)&&Safe(scene,spot,w,h)&&!PortraitKeep.Overlaps(scene,spot))hits.Add(spot);
                }
            }
            var result=new List<PortraitSpot>();
            var fringe=hits.Count>0?PortraitFringe.Find(image,face,cancel):null;
            var guard=hits.Count>0&&face.UnobstructedEyes?PortraitGuardCache.Get(image,face,cancel,true,false):null;
            foreach(var spot in hits.OrderByDescending(v=>v.Score)){
                int x=(int)Math.Round(spot.x*(w-1)),y=(int)Math.Round(spot.y*(h-1));
                double r=spot.radius*Math.Min(w,h);
                if(scene.Spots.Any(s=>Overlap(spot,s,w,h)))continue;
                // Nearby local maxima may be two distinct small marks. Retain the
                // strongest center, then fit the second brush to the intervening gap.
                double gap=result.Select(s=>Math.Sqrt(Math.Pow((spot.x-s.x)*(w-1),2)+Math.Pow((spot.y-s.y)*(h-1),2))-s.radius*Math.Min(w,h))
                    .DefaultIfEmpty(r).Min();
                if(gap<Math.Max(2.1,.42*r))continue;
                if(gap<r)spot.radius=Q(gap/Math.Min(w,h));
                // A bright bank on the nose or beside a smile fold is often a
                // curved contour. It can look like a closed highlight to the short
                // circle samples. Require a dark core to offer it as a blemish.
                if(area.NearSmileFold(spot.x,spot.y,1.25)||area.AtNoseContour(spot.x,spot.y,.55*r/h)){
                    for(int i=0;i<Directions;i++)tone[i]=p.Lum(p.At(x+(int)Math.Round(r*U[i]),y+(int)Math.Round(r*V[i])));
                    Array.Sort(tone);
                    double core=0;
                    for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)core+=p.Lum(p.At(x+dx,y+dy));
                    if(tone[Directions/2]-core/9<.025)continue;
                }
                if(!FitBetweenFreckles(p,spot,w,h)||ContinuousStrand(p,spot,w,h)||FollowsCrease(p,spot,w,h)||
                    area.NearHiddenEye(spot.x,spot.y,r/h)||fringe!=null&&fringe.At(x,y)>.25||
                    guard!=null&&guard.HasLensBridge&&guard.At(x,y)<r)continue;
                result.Add(spot);if(result.Count>=20)break;
            }
            // Reject ambiguous contours on the ranked shortlist. A discarded
            // wrinkle should not be replaced with a weaker pore elsewhere.
            result.RemoveAll(s=>!s.LipMargin&&CrossesFineLine(p,(int)Math.Round(s.x*(w-1)),
                (int)Math.Round(s.y*(h-1)),s.radius*Math.Min(w,h)));
            foreach(var s in result)if(!s.LipMargin)s.DeepFit=FitDeepCircle(p,s,scene,box,w,h);
            return result.OrderBy(s=>s.y).ThenBy(s=>s.x).ToArray();
        }
    }
}
