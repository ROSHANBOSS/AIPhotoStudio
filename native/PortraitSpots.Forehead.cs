using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class PortraitSpots
    {
        private static List<PortraitSpot> FindForeheadMargin(BitmapSource image,PortraitScene scene,int index,
            double breadth,List<PortraitSpot> primary,CancellationToken cancel)
        {
            var face=scene.Faces[index];var area=face.SpotArea.Value;
            int w=image.PixelWidth,h=image.PixelHeight;
            Point[] edge=new[]{67,109,10,338,297,332}.Select(i=>new Point(face.Points[i].X*(w-1),face.Points[i].Y*(h-1))).ToArray();
            int pad=(int)Math.Ceiling(.12*breadth);
            int left=Math.Max(0,(int)edge.Min(p=>p.X)-pad),top=Math.Max(0,(int)edge.Min(p=>p.Y)-pad);
            int right=Math.Min(w,(int)edge.Max(p=>p.X)+pad+1),bottom=Math.Min(h,(int)edge.Max(p=>p.Y)+pad+1);
            var plane=new Plane{X=left,Y=top,W=right-left,H=bottom-top};
            plane.Bytes=new byte[plane.W*plane.H*4];
            image.CopyPixels(new Int32Rect(left,top,plane.W,plane.H),plane.Bytes,plane.W*4,0);
            Vector inward=new Vector((face.Points[9].X-face.Points[10].X)*(w-1),(face.Points[9].Y-face.Points[10].Y)*(h-1));
            var accepted=new List<PortraitSpot>();var hits=new List<PortraitSpot>();
            if(inward.Length<2)return accepted;
            inward.Normalize();
            var luma=new double[Directions];var red=new double[Directions];var widths=new double[Directions];
            var scales=new[]{Math.Max(3,.012*breadth),Math.Max(4,.022*breadth),Math.Max(5,.037*breadth)};
            int step=Math.Max(1,(int)(breadth/360));
            for(int y=top;y<bottom;y+=step){
                cancel.ThrowIfCancellationRequested();
                for(int x=left;x<right;x+=step){
                    double nx=x/(w-1d),ny=y/(h-1d),weight=face.Regions.Value.Outline.At(nx,ny);
                    // Add a second review only along the inner forehead feather. The face
                    // mesh may end well below the actual hairline on a turned forehead.
                    if(weight<.12||weight>=.985||!area.Forehead(nx,ny)||!area.OutsideOrbits(nx,ny))continue;
                    double best=.032,r=0;
                    foreach(double scale in scales){
                        double score=Score(plane,x,y,scale,luma,red);
                        if(score>best){best=score;r=scale;}
                    }
                    if(r==0)continue;
                    double radius=RepairRadius(plane,x,y,r,widths);
                    if(radius>.036*breadth||!ForeheadSkinContinues(plane,x,y,radius,breadth,inward))continue;
                    var spot=new PortraitSpot{face=index,x=Q(nx),y=Q(ny),radius=Q(radius/Math.Min(w,h)),SearchRadius=r,Score=best};
                    if(!Safe(scene,spot,w,h)||PortraitKeep.Overlaps(scene,spot)||
                        !FitBetweenFreckles(plane,spot,w,h)||FollowsCrease(plane,spot,w,h)||OpenShadow(plane,spot,w,h,breadth))continue;
                    hits.Add(spot);
                }
            }
            foreach(var spot in hits.OrderByDescending(s=>s.Score)){
                if(primary.Any(s=>Overlap(s,spot,w,h))||scene.Spots.Any(s=>Overlap(s,spot,w,h))||
                    accepted.Any(s=>Overlap(s,spot,w,h)))continue;
                accepted.Add(spot);
                if(accepted.Count==3)break;
            }
            return accepted;
        }

        private static bool ForeheadSkinContinues(Plane p,int x,int y,double r,double breadth,Vector inward)
        {
            // Compare the entire surrounding ring with a patch further inside this same
            // forehead. Hair, eyebrows and background usually cross a colour or light edge.
            double distance=Math.Max(2*r,.045*breadth);
            int ix=x+(int)Math.Round(inward.X*distance),iy=y+(int)Math.Round(inward.Y*distance);
            int half=Math.Max(1,(int)Math.Round(.28*r));
            int extent=(int)Math.Ceiling(1.45*r)+half;
            if(x-extent<p.X||x+extent>=p.X+p.W||y-extent<p.Y||y+extent>=p.Y+p.H||
                ix-half<p.X||ix+half>=p.X+p.W||iy-half<p.Y||iy+half>=p.Y+p.H)return false;
            for(int c=0;c<3;c++){
                double inside=PatchChannel(p,ix,iy,half,c),low=255,high=0;
                for(int k=0;k<Directions;k++){
                    double v=PatchChannel(p,x+(int)Math.Round(1.45*r*U[k]),y+(int)Math.Round(1.45*r*V[k]),half,c);
                    low=Math.Min(low,v);high=Math.Max(high,v);
                }
                double tolerance=12+.12*inside;
                if(double.IsNaN(low)||double.IsNaN(inside)||high-low>tolerance||low<inside-tolerance||high>inside+tolerance)return false;
            }
            return true;
        }

        private static double PatchChannel(Plane p,int x,int y,int half,int c)
        {
            double sum=0;
            for(int dy=-half;dy<=half;dy++)for(int dx=-half;dx<=half;dx++){
                int at=p.At(x+dx,y+dy);
                if(p.Bytes[at+3]<238)return double.NaN;
                sum+=p.Bytes[at+c];
            }
            int side=2*half+1;
            return sum/(side*side);
        }

        private static Vector TextureOrientation(Plane p,int x,int y,int radius,bool square=false)
        {
            double xx=0,xy=0,yy=0;
            for(int dy=-radius;dy<=radius;dy+=2)for(int dx=-radius;dx<=radius;dx+=2){
                if(!square&&dx*dx+dy*dy>radius*radius)continue;
                // Centered differences of 3x3 box averages, with common columns cancelled.
                int px=x+dx,py=y+dy;double gx=0,gy=0;
                for(int i=-1;i<=1;i++){
                    gx+=p.Lum(p.At(px+2,py+i))+p.Lum(p.At(px+1,py+i))-p.Lum(p.At(px-1,py+i))-p.Lum(p.At(px-2,py+i));
                    gy+=p.Lum(p.At(px+i,py+2))+p.Lum(p.At(px+i,py+1))-p.Lum(p.At(px+i,py-1))-p.Lum(p.At(px+i,py-2));
                }
                xx+=gx*gx;xy+=gx*gy;yy+=gy*gy;
            }
            return new Vector(xx-yy,2*xy)/Math.Max(1e-8,xx+yy);
        }

        private static bool ContinuousStrand(Plane p,PortraitSpot spot,int w,int h)
        {
            int x=(int)Math.Round(spot.x*(w-1)),y=(int)Math.Round(spot.y*(h-1));
            int r=Math.Max(4,Math.Min(8,(int)Math.Round(spot.radius*Math.Min(w,h))));
            Vector middle=TextureOrientation(p,x,y,r);
            if(middle.Length<.70)return false;
            double angle=.5*Math.Atan2(middle.Y,middle.X);
            int dx=(int)Math.Round(-1.4*r*Math.Sin(angle)),dy=(int)Math.Round(1.4*r*Math.Cos(angle));
            // A narrow mark can have a strong direction at its own center. A strand
            // continues with the same direction beyond both ends of the candidate.
            for(int side=-1;side<=1;side+=2){
                Vector neighbor=TextureOrientation(p,x+side*dx,y+side*dy,r);
                if(neighbor.Length<.60||neighbor*middle<.90*neighbor.Length*middle.Length)return false;
            }
            return true;
        }
    }
}
