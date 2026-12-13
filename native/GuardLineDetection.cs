#if !STABLE
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private async Task<object> GuardShadowAt(Dictionary<string,object> args)
        {
            Selected(args);
            string id=TextOf(args,"id"),path=work.PathFor(id);
            var point=new System.Windows.Point(StudioWorkspace.Number(args["x"]),StudioWorkspace.Number(args["y"]));
            if(!(point.X>=0&&point.X<=1&&point.Y>=0&&point.Y<=1))throw new ArgumentException("请点栏边的暗带。");
            var marks=LocalEdits.ReadAreas(args["rails"],true);
            var image=await Render(path,work.NeutralFor(id,path,Convert.ToInt64(args["revision"])),1400);
            var shadow=await Task.Run(()=>GuardLineDetection.TraceShadow(image,point,marks,closing.Token));
            Selected(args);return shadow;
        }

        private async Task<object> GuardLineAt(Dictionary<string,object> args)
        {
            Selected(args);
            double x=StudioWorkspace.Number(args["x"]),y=StudioWorkspace.Number(args["y"]);
            if(!(x>=0&&x<=1&&y>=0&&y<=1))throw new ArgumentException("请点照片内的一条直边。");
            bool cross=args.ContainsKey("endX")||args.ContainsKey("endY");
            if(cross&&!(args.ContainsKey("endX")&&args.ContainsKey("endY")))throw new ArgumentException("请横划照片内一根栏杆的两侧。");
            double endX=cross?StudioWorkspace.Number(args["endX"]):x,endY=cross?StudioWorkspace.Number(args["endY"]):y;
            if(!(endX>=0&&endX<=1&&endY>=0&&endY<=1))throw new ArgumentException("请横划照片内一根栏杆的两侧。");
            string id=TextOf(args,"id"),path=work.PathFor(id);
            var neutral=work.NeutralFor(id,path,Convert.ToInt64(args["revision"]));
            var image=await Render(path,neutral,1400);
            var line=await Task.Run(()=>cross?GuardLineDetection.Rail(image,x,y,endX,endY,closing.Token):GuardLineDetection.Find(image,x,y,closing.Token));
            Selected(args);return line;
        }
    }

    internal sealed class GuardLineDetection
    {
        private readonly int width,height;
        private readonly byte[] pixels;
        private struct ColorStep
        {
            internal double R,G,B;
            internal double Length {get{return Math.Sqrt(R*R+G*G+B*B);}}
            internal double Along(ColorStep other){return R*other.R+G*other.G+B*other.B;}
        }
        private GuardLineDetection(BitmapSource image)
        {
            var rgb=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
            width=rgb.PixelWidth;height=rgb.PixelHeight;pixels=new byte[width*height*4];rgb.CopyPixels(pixels,width*4,0);
        }
        private int Pixel(double x,double y)
        {
            return (Math.Max(0,Math.Min(height-1,(int)Math.Round(y)))*width+
                Math.Max(0,Math.Min(width-1,(int)Math.Round(x))))*4;
        }
        private ColorStep Edge(double x,double y,double nx,double ny)
        {
            int a=Pixel(x+nx*2,y+ny*2),b=Pixel(x-nx*2,y-ny*2);
            return new ColorStep{R=pixels[a+2]-pixels[b+2],G=pixels[a+1]-pixels[b+1],B=pixels[a]-pixels[b]};
        }
        private double LightAt(System.Windows.Point p){
            int i=Pixel(p.X,p.Y);
            return .299*pixels[i+2]+.587*pixels[i+1]+.114*pixels[i];
        }

        internal static LocalEdits.AreaMark TraceShadow(BitmapSource image,System.Windows.Point click,LocalEdits.AreaMark[] rails,CancellationToken cancel)
        {
            int w=image.PixelWidth,h=image.PixelHeight,shortSide=Math.Min(w,h);
            var here=new System.Windows.Point(click.X*w-.5,click.Y*h-.5);
            double radius=0,distance=double.MaxValue,length=0,along=0;
            var foot=here;var axis=new System.Windows.Vector();var normal=axis;
            foreach(var rail in rails){
                if(rail.kind!="guardRail"&&rail.kind!="guardLine")continue;
                var a=new System.Windows.Point(rail.points[0].x*w-.5,rail.points[0].y*h-.5);
                var t=new System.Windows.Vector((rail.points[1].x-rail.points[0].x)*w,(rail.points[1].y-rail.points[0].y)*h);
                double len=t.Length;if(len<5)continue;t/=len;
                double pos=System.Windows.Vector.Multiply(here-a,t);
                if(pos<0||pos>len)continue;
                var f=a+pos*t;var n=here-f;double d=n.Length,rr=rail.radius.Value*shortSide;
                if(d<Math.Max(1,.65*rr)||d>rr+.024*shortSide||d>=distance)continue;
                distance=d;foot=f;axis=t;normal=n/d;radius=rr;length=len;along=pos;
            }
            if(distance==double.MaxValue)throw new ArgumentException("请先标出栏杆，再点其旁边的阴影。");
            var data=new GuardLineDetection(image);var points=new List<LocalEdits.Mark>();
            int step=Math.Max(2,(int)Math.Round(.004*shortSide));
            int span=Math.Max(step*3,(int)Math.Round(.064*shortSide));
            Func<int,LocalEdits.Mark> sample=offset=>{
                var center=foot+offset*axis;
                double minimum=255,best=distance,search=Math.Max(2,.005*shortSide);
                for(double d=Math.Max(radius*.65,distance-search);d<=distance+search;d++){
                    var p=center+d*normal;
                    double lum=(data.LightAt(p-axis)+2*data.LightAt(p)+data.LightAt(p+axis))*.25;
                    double score=lum+.65*Math.Abs(d-distance);
                    if(score<minimum){minimum=score;best=d;}
                }
                var target=center+best*normal;
                if(target.X<1||target.X>=w-1||target.Y<1||target.Y>=h-1)return null;
                // A photographed trough must be darker than both the rail and adjacent surface.
                double side=Math.Max(4,.010*shortSide);
                if(Math.Min(data.LightAt(target-side*normal),data.LightAt(target+side*normal))-minimum<9)return null;
                return new LocalEdits.Mark{x=(target.X+.5)/w,y=(target.Y+.5)/h};
            };
            var middle=sample(0);if(middle!=null){
                for(int d=-step;d>=-span&&along+d>=0;d-=step){cancel.ThrowIfCancellationRequested();var p=sample(d);if(p==null)break;points.Add(p);}
                points.Reverse();points.Add(middle);
                for(int d=step;d<=span&&along+d<=length;d+=step){cancel.ThrowIfCancellationRequested();var p=sample(d);if(p==null)break;points.Add(p);}
            }
            if(points.Count<4)throw new ArgumentException("这段阴影太短或与皮肤接近，请手描可见暗带。");
            // Allow for the width of the trough when it fans out towards the jaw.
            double extent=Math.Max(.011,Math.Min(.018,(distance-radius+step*2.35)/shortSide));
            return new LocalEdits.AreaMark{kind="railShadowFit",radius=extent,points=points.ToArray()};
        }

        private double Response(double x,double y,double nx,double ny,ColorStep color)
        {
            return Math.Max(0,Edge(x,y,nx,ny).Along(color));
        }
        private double Extent(double x,double y,double tx,double ty,double nx,double ny,ColorStep color,double threshold)
        {
            int last=0,gap=0;
            for(int d=1;d<Math.Max(width,height)*1.42;d++)
            {
                double px=x+tx*d,py=y+ty*d;
                if(px<2||py<2||px>=width-2||py>=height-2)break;
                double response=Math.Max(Response(px,py,nx,ny,color),
                    Math.Max(Response(px+nx,py+ny,nx,ny,color),Response(px-nx,py-ny,nx,ny,color)));
                if(response>=threshold){last=d;gap=0;}else if(++gap>=4)break;
            }
            return last;
        }
        internal static LocalEdits.AreaMark Find(BitmapSource image,double u,double v,CancellationToken cancel)
        {
            var detector=new GuardLineDetection(image);
            return detector.Find(u,v,cancel,0,0,true);
        }
        private ColorStep Across(double x,double y,double tx,double ty,double nx,double ny,double side,double margin)
        {
            var step=new ColorStep();
            for(int i=-1;i<=1;i++){
                double px=x+nx*(side+i),py=y+ny*(side+i);
                int a=Pixel(px+margin*tx,py+margin*ty),b=Pixel(px-margin*tx,py-margin*ty);
                step.R+=(pixels[a+2]-pixels[b+2])/3.0;step.G+=(pixels[a+1]-pixels[b+1])/3.0;step.B+=(pixels[a]-pixels[b])/3.0;
            }
            return step;
        }
        // A frame which ends at an occluding garment loses both of its surface
        // colours together. Leave the circular cap inside the visible frame so
        // that its falloff does not pin the crossing garment to the background.
        private double EndInset(double x,double y,double tx,double ty,double extent,double radius)
        {
            double margin=Math.Max(3,2*radius),nx=-ty,ny=tx;
            x+=tx*extent;y+=ty*extent;
            if(x<margin||x>=width-margin||y<margin||y>=height-margin)return 0;
            var a=Across(x,y,tx,ty,nx,ny,3,margin);
            var b=Across(x,y,tx,ty,nx,ny,-3,margin);
            if(Math.Min(a.Length,b.Length)<17||a.Along(b)<.75*a.Length*b.Length)return 0;
            double inside=Edge(x-margin*tx,y-margin*ty,nx,ny).Length;
            double outside=Edge(x+margin*tx,y+margin*ty,nx,ny).Length;
            if(inside<6||outside>inside*.72)return 0;
            return Math.Min(.35*extent,3*radius);
        }
        private LocalEdits.AreaMark Find(double u,double v,CancellationToken cancel,double normalX,double normalY,bool inset)
        {
            double cx=u*width-.5,cy=v*height-.5,best=0,bx=0,by=0,dx=0,dy=0,min=0,max=0;
            int reach=Math.Max(9,Math.Min(22,(int)Math.Round(Math.Min(width,height)*.022)));
            int snap=Math.Max(3,Math.Min(8,(int)Math.Round(Math.Min(width,height)*.006)));
            for(int degrees=0;degrees<180;degrees+=2)
            {
                cancel.ThrowIfCancellationRequested();
                double angle=degrees*Math.PI/180,tx=Math.Cos(angle),ty=Math.Sin(angle),nx=-ty,ny=tx;
                if(Math.Abs(tx*normalX+ty*normalY)>.24)continue;
                for(int offset=-snap;offset<=snap;offset++)
                {
                    double x=cx+offset*nx,y=cy+offset*ny;var color=Edge(x,y,nx,ny);
                    double magnitude=color.Length;if(magnitude<5)continue;
                    color.R/=magnitude;color.G/=magnitude;color.B/=magnitude;
                    double threshold=Math.Max(4,Math.Min(22,.22*magnitude)),sum=0;int supported=0,n=0;
                    for(int t=-reach;t<=reach;t+=2){
                        double c=Response(x+t*tx,y+t*ty,nx,ny,color);
                        if(c>=threshold)supported++;
                        sum+=Math.Min(c,50);n++;
                    }
                    if(supported<n*.76)continue;
                    double left=Extent(x,y,-tx,-ty,nx,ny,color,threshold);
                    double right=Extent(x,y,tx,ty,nx,ny,color,threshold);
                    if(left+right<2.2*reach||Math.Min(left,right)<reach*.28)continue;
                    // Prefer coherent long edges and the click's own boundary
                    // over a stronger but differently oriented foreground edge.
                    double score=(sum/n+12)*Math.Pow((double)supported/n,3)*
                        (1+.32*Math.Log(1+(left+right)/reach))/(1+.32*Math.Abs(offset));
                    if(score<=best)continue;
                    best=score;bx=x;by=y;dx=tx;dy=ty;min=left;max=right;
                }
            }
            if(best==0)throw new InvalidOperationException("这里没有连续的可见直边。请点在线条中段。");
            double shortSide=Math.Min(width,height),radius=Math.Max(.0015*shortSide,2.5);
            if(inset){
                min-=EndInset(bx,by,-dx,-dy,min,radius);
                max-=EndInset(bx,by,dx,dy,max,radius);
            }
            return new LocalEdits.AreaMark{kind="guardLine",radius=radius/shortSide,
                points=new[]{new LocalEdits.Mark{x=(bx-dx*min+.5)/width,y=(by-dy*min+.5)/height},
                    new LocalEdits.Mark{x=(bx+dx*max+.5)/width,y=(by+dy*max+.5)/height}}};
        }
        internal static LocalEdits.AreaMark Rail(BitmapSource image,double u,double v,double endU,double endV,CancellationToken cancel)
        {
            var d=new GuardLineDetection(image);
            double nx=(endU-u)*d.width,ny=(endV-v)*d.height,span=Math.Sqrt(nx*nx+ny*ny),shortSide=Math.Min(d.width,d.height);
            if(span<2||span>.10*shortSide)throw new InvalidOperationException("请从一根栏杆的一侧横划到另一侧，范围不超过照片短边的十分之一。");
            nx/=span;ny/=span;
            // A solid rail often loses one outside edge against the face or the
            // sky. Its highlight and its other edge still provide a long axis.
            // Keep the width and centre supplied by the user's cross-section.
            double extent=0,tx=0,ty=0,bx=0,by=0;
            int samples=Math.Max(3,Math.Min(15,(int)Math.Ceiling(span/2)+1));
            for(int i=0;i<samples;i++){
                double f=i/(double)(samples-1);LocalEdits.AreaMark edge;
                try{edge=d.Find(u+(endU-u)*f,v+(endV-v)*f,cancel,nx,ny,false);}
                catch(InvalidOperationException){continue;}
                var a=edge.points[0];var b=edge.points[1];
                double ex=(b.x-a.x)*d.width,ey=(b.y-a.y)*d.height,len=Math.Sqrt(ex*ex+ey*ey);
                if(len<=extent)continue;
                extent=len;tx=ex/len;ty=ey/len;bx=a.x*d.width;by=a.y*d.height;
            }
            if(extent<Math.Max(16,2*span))throw new InvalidOperationException("栏杆内没有足够长的直边。请在两边都清楚的中段重新横划，或分别点选直边。");
            double cx=(u+endU)*.5*d.width,cy=(v+endV)*.5*d.height;
            double lo=(bx-cx)*tx+(by-cy)*ty,hi=lo+extent;
            // Offsetting the detected physical edge to the drawn centre can
            // move its endpoints outside the frame. Clip along the same axis.
            ClipAxis(cx,tx,d.width,ref lo,ref hi);ClipAxis(cy,ty,d.height,ref lo,ref hi);
            double radius=Math.Min(.05,Math.Max(.0005,(.5*span*Math.Abs(nx*ty-ny*tx)+1.5)/shortSide));
            return new LocalEdits.AreaMark{kind="guardRail",radius=radius,
                points=new[]{new LocalEdits.Mark{x=(cx+lo*tx)/d.width,y=(cy+lo*ty)/d.height},
                    new LocalEdits.Mark{x=(cx+hi*tx)/d.width,y=(cy+hi*ty)/d.height}}};
        }
        private static void ClipAxis(double center,double step,int size,ref double lo,ref double hi)
        {
            if(Math.Abs(step)<1e-9)return;
            double a=(.5-center)/step,b=(size-.5-center)/step;
            lo=Math.Max(lo,Math.Min(a,b));hi=Math.Min(hi,Math.Max(a,b));
        }

    }
}
#endif
