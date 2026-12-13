#if !STABLE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class BodyGeometry
    {
        private bool ProfileVisible()
        {
            if (!Visible[0] || !Visible[7] || !Visible[8] ||
                !(HasBone(11,23) || HasBone(12,24))) return false;
            double ear=(Points[7].X+Points[8].X)*.5;
            double shoulder=(Points[11].X+Points[12].X)*.5, hip=(Points[23].X+Points[24].X)*.5;
            double sy=(Points[11].Y+Points[12].Y)*.5, hy=(Points[23].Y+Points[24].Y)*.5;
            if (hy-sy<.09 || (Points[7].Y+Points[8].Y)*.5>=sy-.012) return false;
            double lead=ear-shoulder, direction=Math.Sign(lead);
            double x=shoulder*.7+hip*.3, y=sy*.7+hy*.3;
            if(BodyAssets.Probability(Mask,x,y)<.55) return false;
            const double stride=1.0/BodyAssets.MaskSide;
            double left=x,right=x;
            while(left>stride && BodyAssets.Probability(Mask,left-stride,y)>.45)left-=stride;
            while(right<1-stride && BodyAssets.Probability(Mask,right+stride,y)>.45)right+=stride;
            double depth=right-left;
            // Measurements here share the horizontal coordinate axis, so the
            // decision is independent of the photo's aspect ratio.
            if(depth<.036 || Math.Abs(lead)<.12*depth || (shoulder-hip)*direction<-.10*depth ||
                (Points[0].X-ear)*direction<.018*depth ||
                Math.Abs(Points[7].X-Points[8].X)>.86*Math.Abs(lead) ||
                Math.Abs(Points[11].X-Points[12].X)>.71*depth) return false;
            // A second detected silhouette crossing the spine makes local
            // ownership ambiguous, including duplicate detections in diagrams.
            for(int k=0;k<=4;k++)
            {
                double t=k*.25, cx=shoulder+(hip-shoulder)*t,cy=sy+(hy-sy)*t;
                if(BodyAssets.Probability(Mask,cx,cy)<.45 ||
                    OtherPeople!=null && BodyAssets.Probability(OtherPeople,cx,cy)>.10) return false;
            }
            return true;
        }
    }

    public static partial class BodyEdits
    {
        private sealed class ProfileExtension
        {
            private readonly V head,shoulder,hip;
            private readonly double[] outside=new double[BodyAssets.MaskSide*BodyAssets.MaskSide];
            private readonly V[] hands;
            private readonly double trunk,strength,direction;
            internal readonly BodyGeometry Pose;
            internal readonly int Left,Right,Top,Bottom;

            internal ProfileExtension(BodyGeometry pose,int width,int height,double strength)
            {
                Pose=pose;this.strength=strength;
                Func<int,V> point=i=>new V(pose.Points[i].X*width-.5,pose.Points[i].Y*height-.5);
                head=(point(7)+point(8))*.5;shoulder=(point(11)+point(12))*.5;hip=(point(23)+point(24))*.5;
                trunk=hip.Y-shoulder.Y;direction=Math.Sign(head.X-shoulder.X);
                hands=new[]{15,16,17,18,19,20}.Where(i=>pose.Points[i].Visibility>=.26).Select(point).ToArray();
                Left=Math.Max(0,(int)Math.Floor(pose.Left*width-.40*trunk));
                Right=Math.Min(width,(int)Math.Ceiling(pose.Right*width+.40*trunk));
                Top=Math.Max(0,(int)Math.Floor(pose.Top*height-.37*trunk));
                Bottom=Math.Min(height,(int)Math.Ceiling(hip.Y));
                const int n=BodyAssets.MaskSide;
                double dx=(double)width/n,dy=(double)height/n,diag=Math.Sqrt(dx*dx+dy*dy);
                for(int i=0;i<outside.Length;i++)outside[i]=pose.Mask[i]>=64?0:1e8;
                // A source-pixel distance, accounting for rectangular mask cells.
                // The outer taper stays wide enough for a monotone inverse warp.
                for(int step=1;step>=-1;step-=2)
                    for(int y=step>0?0:n-1;y>=0&&y<n;y+=step)
                        for(int x=step>0?0:n-1;x>=0&&x<n;x+=step)
                        {
                            int px=x-step,py=y-step,ox=x+step,i=y*n+x;
                            double d=outside[i];
                            if(px>=0&&px<n)d=Math.Min(d,outside[y*n+px]+dx);
                            if(py>=0&&py<n)
                            {
                                d=Math.Min(d,outside[py*n+x]+dy);
                                if(px>=0&&px<n)d=Math.Min(d,outside[py*n+px]+diag);
                                if(ox>=0&&ox<n)d=Math.Min(d,outside[py*n+ox]+diag);
                            }
                            outside[i]=d;
                        }
            }

            private double DistanceOutside(double u,double v)
            {
                const int n=BodyAssets.MaskSide;
                double gx=Math.Max(0,Math.Min(n-1,u*n-.5)),gy=Math.Max(0,Math.Min(n-1,v*n-.5));
                int x=(int)gx,y=(int)gy,xx=Math.Min(n-1,x+1),yy=Math.Min(n-1,y+1);
                double fx=gx-x,fy=gy-y;
                return (1-fy)*((1-fx)*outside[y*n+x]+fx*outside[y*n+xx])+
                    fy*((1-fx)*outside[yy*n+x]+fx*outside[yy*n+xx]);
            }

            internal double Shift(int x,int y,int width,int height)
            {
                double t=(hip.Y-y)/trunk;
                if(t<=0)return 0;
                double u=(x+.5)/width,v=(y+.5)/height;
                if(OccupiedByOther(Pose,u,v))return 0;
                double weight=1;
                double neck=Smooth((shoulder.Y-y)/Math.Max(1,shoulder.Y-head.Y));
                double axis=hip.X+(shoulder.X-hip.X)*Math.Min(1,t)+(head.X-shoulder.X)*neck;
                double across=direction*(x-axis)/trunk;
                weight*=1-Smooth((Math.Abs(across)-.60)/.36);
                foreach(V hand in hands)
                {
                    double dx=(x-hand.X)/trunk,dy=(y-hand.Y)/trunk;
                    weight*=Smooth((Math.Sqrt(dx*dx+dy*dy)-.18)/.21);
                }
                // The head retracts as one unit. The upper torso hinges at the
                // pelvis. At the posterior mid-thorax a separate, smooth term
                // reduces the rounded bulge while preserving lower-back position.
                double thorax=Smooth(t), layers=thorax*(1-thorax)*4;
                double posterior=Smooth((.10-across)/.38);
                double retract=trunk*(.020*thorax+.033*neck-.038*layers*posterior)*weight;
                double reach=Math.Max(2,2.5*Math.Abs(retract));
                double taper=1-Smooth(DistanceOutside(u,v)/reach);
                return direction*strength*retract*taper;
            }

        }

        private static BitmapSource ApplyProfiles(BitmapSource source,List<ProfileExtension> profiles,
            Func<int,int,double> protect,BodyGuard guard,CancellationToken cancel)
        {
            int width=source.PixelWidth,height=source.PixelHeight,stride=checked(width*8);
            var output=new WriteableBitmap(width,height,source.DpiX,source.DpiY,PixelFormats.Rgba64,null);
            for(int top=0;top<height;top+=64)
            {
                cancel.ThrowIfCancellationRequested();
                int count=Math.Min(64,height-top);
                var area=new Int32Rect(0,top,width,count);
                var original=new ushort[checked(width*count*4)];
                source.CopyPixels(area,original,stride,0);
                var target=(ushort[])original.Clone();
                foreach(var profile in profiles)
                    for(int y=Math.Max(top,profile.Top);y<Math.Min(top+count,profile.Bottom);y++)
                    {
                        for(int x=profile.Left;x<profile.Right;x++)
                        {
                            double shift=profile.Shift(x,y,width,height);
                            if(Math.Abs(shift)<.002)continue;
                            double cover=guard!=null?guard.At(x,y):protect==null?0:protect(x,y);
                            double donor=Math.Max(0,Math.Min(width-1,x+shift*(1-cover)));
                            if(guard!=null){double row=y;guard.LimitLine(x,y,ref donor,ref row);}
                            if(Math.Abs(donor-x)<.002 || OtherSample(profile.Pose,donor,y,width,height) ||
                                guard!=null&&guard.SamplesProtected(donor,y) ||
                                protect!=null&&(protect((int)donor,y)>=.9999||protect((int)Math.Ceiling(donor),y)>=.9999)) continue;
                            int dest=((y-top)*width+x)*4;
                            Bilinear(original,width,donor,y-top,count,target,dest);
                        }
                    }
                output.WritePixels(area,target,stride,0);
            }
            output.Freeze();return output;
        }
    }
}
#endif
