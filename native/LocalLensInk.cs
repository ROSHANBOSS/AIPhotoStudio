using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class LocalEdits
    {
        // A mark follows the visible upper lash line. The start end does not
        // determine the side, so reversing the same path is safe.
        private sealed class InkLine
        {
            internal readonly double Radius,Left,Right,Top,Bottom;
            private readonly Point[] p;
            private readonly Vector normal;
            internal InkLine(Stroke s,int w,int h)
            {
                p=s.points.Select(m=>new Point(m.x*(w-1),m.y*(h-1))).ToArray();
                var axis=p[p.Length-1]-p[0];
                if(axis.Length<1)return;
                if(axis.X<0)axis=-axis;
                axis.Normalize();
                normal=new Vector(axis.Y,-axis.X);
                // A wide brush must not turn a short mark into a cheek relight.
                Radius=Math.Min(s.radius*Math.Min(w,h),Math.Max(2,Math.Min(.028*Math.Min(w,h),.4*(p[0]-p[p.Length-1]).Length)));
                Left=p.Min(m=>m.X)-Radius;Right=p.Max(m=>m.X)+Radius;
                Top=p.Min(m=>m.Y)-Radius;Bottom=p.Max(m=>m.Y)+Radius;
            }
            internal void Nearest(int x,int y,ref double best,ref double height,ref Vector up,ref double radius,ref double over)
            {
                if(x<Left||x>Right||y<Top||y>Bottom)return;
                double dist=best*Radius*Radius;
                for(int i=1;i<p.Length;i++){
                    Vector u=p[i]-p[i-1],d=new Point(x,y)-p[i-1];
                    if(u.LengthSquared<.0001)continue;
                    double projection=Vector.Multiply(d,u)/u.LengthSquared;
                    d-=u*Math.Max(0,Math.Min(1,projection));
                    double dd=d.LengthSquared;
                    if(dd>=dist)continue;
                    dist=dd;best=dist/(Radius*Radius);
                    height=Vector.Multiply(d,normal)/Radius;
                    // The end of the traced lid is a stopping point. Taper only
                    // the part of the round brush extending beyond that endpoint.
                    // Leave the side of the stroke and all inner joints alone.
                    over=i==1&&projection<0?-projection*u.Length/Radius:
                        i==p.Length-1&&projection>1?(projection-1)*u.Length/Radius:0;
                    up=normal;radius=Radius;
                }
            }
        }
        private static double InkGate(double v)
        {
            return v<=0?0:v>=1?1:v*v*(3-2*v);
        }
        private sealed class InkSamples
        {
            internal int W,H;
            internal ushort[] Pixels;
            internal int At(double x,double y)
            {
                return 4*(Math.Max(0,Math.Min(W-1,(int)Math.Round(x)))+W*Math.Max(0,Math.Min(H-1,(int)Math.Round(y))));
            }
            internal int Probe(Point origin,Vector up,double offset,double along)
            {
                return At(origin.X+up.X*offset-up.Y*along,origin.Y+up.Y*offset+up.X*along);
            }
            internal double Read(Point origin,Vector up,double offset,double along)
            {
                return StrokeLight(Pixels,Probe(origin,up,offset,along));
            }
            internal void Adjust(int x,int y,Vector up,double r,double height,double weight,double liner,double lash,ushort[] row,int q)
            {
                Point at=new Point(x,y);
                int k=4*(y*W+x);
                if(Pixels[k+3]!=65535)return;
                double dark=StrokeLight(Pixels,k);
                if(dark>.63)return;
                // Keep the ink on the brow side of the stroke. This is also
                // the fallback when no face mesh exists or the eye was hidden.
                weight*=InkGate((height+.20)/.24)*InkGate((.86-height)/.38);
                if(weight<=0)return;
                // A broad stroke can overlap the opposite side of a clear
                // lens gap. Stop before reaching a second bar across that gap.
                if(height>.28){
                    double bridge=dark;
                    for(int i=1;i<=3;i++){
                        double offset=-height*r*i*.25;
                        double mid=Read(at,up,offset,0);
                        double sides=.5*(Read(at,up,offset,.25*r)+Read(at,up,offset,-.25*r));
                        bridge=Math.Max(bridge,.65*mid+.35*sides);
                    }
                    weight*=1-InkGate((bridge-dark-.12)/.15);
                    if(weight<=0)return;
                }
                // A clean gap under a coherent dark bar belongs to the frame.
                // Distinguish it from isolated roots with a dark iris beneath.
                double farL=Read(at,up,0,-r),farR=Read(at,up,0,r);
                double below=Math.Max(Read(at,up,-.62*r,0),Read(at,up,-r,0));
                double raised=Math.Max(Read(at,up,.7*r,0),Read(at,up,1.12*r,0));
                double bar=InkGate((Math.Min(below,raised)-dark-.105)/.13)*
                    InkGate((.26+dark-Math.Max(farL,farR))/.17);
                if(bar>=1)return;
                // Find supported skin in the narrow strip before the upper rim.
                // Ignore an isolated white glint, and do not sample through a
                // second dark line into the area outside the lens.
                double light=dark;
                int tint=k;
                for(int i=1;i<=4;i++){
                    double d=r*(.14+.31*i);
                    int mid=Probe(at,up,d,0);
                    if(Pixels[mid+3]!=65535)break;
                    double v=StrokeLight(Pixels,mid);
                    double sides=.5*(Read(at,up,d,-.31*r)+Read(at,up,d,.31*r));
                    double mean=.42*v+.58*sides;
                    if(mean+.10<light)break;
                    if(mean>light&&v<.94){tint=mid;light=mean;}
                }
                double l=Read(at,up,0,-.4*r),right=Read(at,up,0,.4*r);
                double exposure=Math.Max(.10,Math.Min(.48,light));
                double strand=InkGate((.5*(l+right)-dark-.02*exposure)/(.30*exposure));
                double baseInk=InkGate((.60-height)/.40)*(1-.65*strand);
                double hairs=Math.Max(strand,.48*InkGate((height+.05)/.36));
                double control=Math.Max(liner*baseInk,lash*hairs)*.01;
                double lift=weight*(1-bar)*control*InkGate((light-dark-.035*exposure)/(.32*exposure))*
                    InkGate((.63-dark)/.20)*Math.Min(.18,.58*(light-dark));
                if(lift<=0)return;
                double hue=StrokeLight(Pixels,tint);
                for(int c=0;c<3;c++){
                    double colour=1+.54*(Pixels[tint+c]/65535d-hue)/Math.Max(.14,hue);
                    row[q+c]=(ushort)Math.Min(65535,Math.Round(Pixels[k+c]+lift*colour*65535));
                }
            }
        }
        private static BitmapSource ApplyLensInk(BitmapSource image,Stroke[] strokes,double liner,double lash,CancellationToken cancel,
            IDictionary<string,double> values=null)
        {
            int w=image.PixelWidth,h=image.PixelHeight;
            if(w<5||h<5||liner<=0&&lash<=0)return image;
            var lines=strokes.Where(s=>s.kind=="maskPaint"&&s.strength>0&&s.points.Length>1)
                .Select(s=>new InkLine(s,w,h)).Where(line=>line.Radius>=1).ToArray();
            if(lines.Length==0)return image;
            int l=Math.Max(0,(int)Math.Floor(lines.Min(s=>s.Left))),t=Math.Max(0,(int)Math.Floor(lines.Min(s=>s.Top)));
            int right=Math.Min(w,(int)Math.Ceiling(lines.Max(s=>s.Right))+1),bottom=Math.Min(h,(int)Math.Ceiling(lines.Max(s=>s.Bottom))+1);
            int pad=2+(int)Math.Ceiling(1.6*lines.Max(s=>s.Radius));
            if(l>=right||t>=bottom)return image;
            var brush=new DetailBrush(strokes,w,h,cancel);
            var scene=values==null?null:PortraitAssets.Resolve(values);
            var keep=new List<PortraitRegion>();
            if(scene!=null)foreach(var face in scene.Faces){
                keep.Add(new PortraitRegion(face,FaceMesh.LeftEye,1.5,.8));
                keep.Add(new PortraitRegion(face,FaceMesh.RightEye,1.5,.8));
                keep.Add(face.Regions.Value.LeftBrow);
                keep.Add(face.Regions.Value.RightBrow);
            }
            if(image.Format!=PixelFormats.Rgba64)image=new FormatConvertedBitmap(image,PixelFormats.Rgba64,null,0);
            var result=new WriteableBitmap(image);
            var row=new ushort[checked(4*(right-l))];
            // Restrict memory to a strip. The halo comes from the brush scale,
            // not from the short edge of the entire original photograph.
            int start=Math.Max(0,l-pad),end=Math.Min(w,right+pad);
            var tile=new InkSamples{W=end-start,Pixels=new ushort[checked(4*(end-start)*Math.Min(h,64+2*pad))]};
            for(int y=t;y<bottom;y+=64){
                int stop=Math.Min(bottom,y+64),first=Math.Max(0,y-pad);
                tile.H=Math.Min(h,stop+pad)-first;
                image.CopyPixels(new Int32Rect(start,first,tile.W,tile.H),tile.Pixels,8*tile.W,0);
                for(int py=y;py<stop;py++){
                    cancel.ThrowIfCancellationRequested();
                    Array.Copy(tile.Pixels,4*((py-first)*tile.W+l-start),row,0,row.Length);
                    for(int px=l;px<right;px++){
                        double mask=brush.At(px,py);
                        if(mask<=0)continue;
                        bool blocked=false;
                        foreach(var shape in keep)if(shape.At((px+.5)/w,(py+.5)/h)>0){blocked=true;break;}
                        if(blocked)continue;
                        double best=1,height=0,r=0,over=0;
                        Vector up=new Vector();
                        foreach(var line in lines)line.Nearest(px,py,ref best,ref height,ref up,ref r,ref over);
                        if(best>=1)continue;
                        if(over>.5)mask*=InkGate((.75-over)/.25);
                        if(mask<=0)continue;
                        tile.Adjust(px-start,py-first,up,r,height,mask*InkGate((1-best)/.6),liner,lash,row,4*(px-l));
                    }
                    result.WritePixels(new Int32Rect(l,py,right-l,1),row,2*row.Length,0);
                }
            }
            result.Freeze();
            return result;
        }
    }
}
