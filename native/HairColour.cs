using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static class HairColour
    {
        internal sealed class Swatch
        {
            public double x {get;set;}
            public double y {get;set;}
            public double r {get;set;}
            public double g {get;set;}
            public double b {get;set;}
            internal double Luma{get{return .299*r+.587*g+.114*b;}}
            internal Swatch Copy(){return (Swatch)MemberwiseClone();}
        }
        internal sealed class Edit
        {
            public string kind {get;set;}
            public Swatch root {get;set;}
            public Swatch tip {get;set;}
            public LocalEdits.Mark[] points {get;set;}
            public double radius {get;set;}
            public int strength {get;set;}
            internal bool Fibers {get{return kind!=null&&kind.EndsWith("Fiber",StringComparison.Ordinal);}}
            internal bool Tapered {get{return Fibers||kind!=null&&kind.EndsWith("Taper",StringComparison.Ordinal);}}
            internal string Mode {get{return Tapered?kind.Substring(0,kind.Length-5):kind;}}
            internal Edit Copy(){var e=(Edit)MemberwiseClone();e.root=root.Copy();e.tip=tip.Copy();e.points=StrandRepair.Path.CopyLine(points);return e;}
        }
        private static bool Unit(double v){return v>=0&&v<=1;}
        private static bool Valid(Swatch c){return c!=null&&Unit(c.x)&&Unit(c.y)&&Unit(c.r)&&Unit(c.g)&&Unit(c.b);}
        internal static void Validate(Edit[] edits){
            if(edits==null)return;
            if(edits.Length>24)throw new InvalidDataException("单张最多保存 24 笔局部发色。");
            foreach(var e in edits)if(e==null||(e.Mode!="white"&&e.Mode!="rootToTip"&&e.Mode!="tipToRoot")||
                !Valid(e.root)||!Valid(e.tip)||!(e.radius>=.0005&&e.radius<=.1)||e.strength<0||e.strength>100||
                e.points==null||e.points.Length<1||e.points.Length>160||e.points.Any(p=>p==null||!Unit(p.x)||!Unit(p.y)))
                throw new InvalidDataException("局部发色的取样或笔迹无效。");
        }
        internal static Swatch Sample(BitmapSource source,double x,double y){
            if(!Unit(x)||!Unit(y))throw new ArgumentException("请选择原片内的发色。");
            if(source.Format!=PixelFormats.Rgba64)source=new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);
            int w=source.PixelWidth,h=source.PixelHeight,cx=Math.Min(w-1,(int)(x*w)),cy=Math.Min(h-1,(int)(y*h));
            int l=Math.Max(0,cx-1),t=Math.Max(0,cy-1),r=Math.Min(w,cx+2),b=Math.Min(h,cy+2);
            var field=new ushort[(r-l)*(b-t)*4];source.CopyPixels(new Int32Rect(l,t,r-l,b-t),field,(r-l)*8,0);
            var valid=Enumerable.Range(0,field.Length/4).Where(i=>field[i*4+3]==65535).ToArray();
            if(valid.Length==0)throw new InvalidDataException("透明处无法取发色。");
            Func<int,double> median=c=>valid.Select(i=>(double)field[i*4+c]).OrderBy(v=>v).ElementAt(valid.Length/2)/65535;
            return new Swatch{x=x,y=y,r=median(0),g=median(1),b=median(2)};
        }
        internal static Swatch WhiteTarget(BitmapSource source,LocalEdits.Mark[] line){
            // Starting a brush stroke at the edge of a grey strand can land on a
            // dark transition. Sample equal arc lengths so pointer speed has no weight.
            int w=source.PixelWidth,h=source.PixelHeight;
            var distance=new double[line.Length];
            for(int i=1;i<line.Length;i++){
                double dx=(line[i].x-line[i-1].x)*w,dy=(line[i].y-line[i-1].y)*h;
                distance[i]=distance[i-1]+Math.Sqrt(dx*dx+dy*dy);
            }
            double length=distance[line.Length-1];
            if(length<1)return Sample(source,line[0].x,line[0].y);
            int count=Math.Min(25,1+(int)Math.Ceiling(length));var samples=new Swatch[count];int segment=1;
            for(int i=0;i<count;i++){
                double at=length*i/(count-1);
                while(segment+1<distance.Length&&distance[segment]<at)segment++;
                var a=line[segment-1];var b=line[segment];
                double u=(at-distance[segment-1])/Math.Max(1e-9,distance[segment]-distance[segment-1]);
                samples[i]=Sample(source,a.x+(b.x-a.x)*u,a.y+(b.y-a.y)*u);
            }
            var usable=samples.Where(s=>Math.Min(s.r,Math.Min(s.g,s.b))<.90).OrderBy(s=>s.Luma).ToArray();
            if(usable.Length==0)usable=samples.OrderBy(s=>s.Luma).ToArray();
            return usable[(int)Math.Round((usable.Length-1)*.70)];
        }
        private static Int32Rect Bounds(Edit e,int w,int h){
            double pad=e.radius*Math.Min(w,h)+2;
            int x=Math.Max(0,(int)Math.Floor(e.points.Min(p=>p.x)*w-pad)),y=Math.Max(0,(int)Math.Floor(e.points.Min(p=>p.y)*h-pad));
            int r=Math.Min(w,(int)Math.Ceiling(e.points.Max(p=>p.x)*w+pad)),b=Math.Min(h,(int)Math.Ceiling(e.points.Max(p=>p.y)*h+pad));
            return new Int32Rect(x,y,r-x,b-y);
        }
        internal static Int32Rect Bounds(Edit[] edits,int w,int h){
            int x=w,y=h,r=0,b=0;
            foreach(var e in edits){var a=Bounds(e,w,h);x=Math.Min(x,a.X);y=Math.Min(y,a.Y);r=Math.Max(r,a.X+a.Width);b=Math.Max(b,a.Y+a.Height);}
            return r>x&&b>y?new Int32Rect(x,y,r-x,b-y):Int32Rect.Empty;
        }
        private static void PaintCoverage(float[] values,int left,int top,int w,int h,Point a,Point b,double radius,double offset,double pathLength,bool tapered,bool fibers){
            Vector v=b-a;double length=v.LengthSquared;
            int l=Math.Max(left,(int)Math.Floor(Math.Min(a.X,b.X)-radius)),r=Math.Min(left+w-1,(int)Math.Ceiling(Math.Max(a.X,b.X)+radius));
            int t=Math.Max(top,(int)Math.Floor(Math.Min(a.Y,b.Y)-radius)),end=Math.Min(top+h-1,(int)Math.Ceiling(Math.Max(a.Y,b.Y)+radius));
            for(int y=t;y<=end;y++)for(int x=l;x<=r;x++){
                double dx=x-a.X,dy=y-a.Y,u=length<1e-12?0:Math.Max(0,Math.Min(1,(dx*v.X+dy*v.Y)/length));
                dx-=u*v.X;dy-=u*v.Y;double d=dx*dx+dy*dy;
                if(d>=radius*radius)continue;
                float weight=(float)PortraitRegion.Ease((radius-Math.Sqrt(d))/(.52*radius));
                if(tapered){
                    double edge=PortraitRegion.Ease(1-Math.Sqrt(d)/radius);
                    // Ease into and out of short strokes. A tap uses a soft radial footprint.
                    double along=offset+u*Math.Sqrt(length);
                    double ends=pathLength<1?1:.34+.66*PortraitRegion.Ease(Math.Min(along,pathLength-along)/Math.Min(1.5*radius,.45*pathLength));
                    if(fibers&&pathLength>=1){
                        // A round stamp at each end leaves a spot in the highlight of a lock.
                        double onset=Math.Min(2.6*radius,.45*pathLength);
                        // Project on the infinite line here. Clamping to each short
                        // segment would paint past the tip from an interior stamp.
                        double projected=length<1e-12?along:offset+((x-a.X)*v.X+(y-a.Y)*v.Y)/Math.Sqrt(length);
                        ends=PortraitRegion.Ease(Math.Min(projected,pathLength-projected)/onset);
                        edge=PortraitRegion.Ease(1-d/(radius*radius));
                    }
                    weight=(float)(edge*ends);
                }
                int i=(y-top)*w+x-left;if(weight>values[i])values[i]=weight;
            }
        }
        private static void Paint(WriteableBitmap output,Edit e,int w,int h,int ox,int oy,CancellationToken cancel)
        {
            var target=e.Mode=="tipToRoot"?e.root:e.tip;
            var reference=e.Mode=="tipToRoot"?e.tip:e.root;
            var points=e.points.Select(p=>new Point(p.x*w-.5,p.y*h-.5)).ToArray();
            var rect=Bounds(e,w,h);double radius=Math.Max(.6,e.radius*Math.Min(w,h));
            bool white=e.Mode=="white",fibers=e.Fibers,tapered=e.Tapered;
            var arc=new double[points.Length];
            for(int i=1;i<points.Length;i++)arc[i]=arc[i-1]+(points[i]-points[i-1]).Length;
            double targetY=target.Luma,refY=reference.Luma,dy=(refY-targetY)*(white?.82:.80);
            double dr=(reference.r-refY)-(target.r-targetY)+dy,dg=(reference.g-refY)-(target.g-targetY)+dy,
                db=(reference.b-refY)-(target.b-targetY)+dy;
            for(int row=rect.Y;row<rect.Y+rect.Height;row+=48){
                cancel.ThrowIfCancellationRequested();int rows=Math.Min(48,rect.Y+rect.Height-row);
                var coverage=new float[rect.Width*rows];
                for(int i=0;i<points.Length;i++)PaintCoverage(coverage,rect.X,row,rect.Width,rows,points[Math.Max(0,i-1)],points[i],radius,arc[Math.Max(0,i-1)],arc[arc.Length-1],tapered,fibers);
                var strip=new Int32Rect(rect.X-ox,row-oy,rect.Width,rows);var rgb=new ushort[coverage.Length*4];
                output.CopyPixels(strip,rgb,rect.Width*8,0);
                for(int i=0;i<coverage.Length;i++){
                    int c=i*4;
                    if(coverage[i]==0||rgb[c+3]!=65535)continue;
                    double r=rgb[c]/65535.0,g=rgb[c+1]/65535.0,b=rgb[c+2]/65535.0,y=.299*r+.587*g+.114*b;
                    double chroma=Math.Max(Math.Abs((r-y)-(target.r-targetY)),Math.Abs((b-y)-(target.b-targetY)));
                    double use=coverage[i]*e.strength/100*(1-PortraitRegion.Ease((chroma-.09)/.23));
                    // A single bright clipped channel is common on warm blond hair.
                    // Protect a neutral specular reflection separately from that hair colour.
                    use*=1-PortraitRegion.Ease((Math.Min(r,Math.Min(g,b))-.82)/.13);
                    if(white){
                        use*=PortraitRegion.Ease((y-refY-.005)/Math.Max(.10,.62*(targetY-refY)));
                        use*=1-PortraitRegion.Ease((y-targetY-.13)/.20);
                    }
                    if(fibers){
                        // Keep neighbouring strands, shadow gaps and specular streaks distinct.
                        // Reject outliers relative to this photo's sampled hair, not a fixed hue.
                        double spread=white?.46:.55;
                        use*=1-PortraitRegion.Ease((Math.Abs(y-targetY)-.035)/spread);
                        use*=1-PortraitRegion.Ease((chroma-.066)/.19);
                        if(!white){
                            // Fade back to a tiny correction where neighbouring colours
                            // are already near the reference.
                            double remaining=Math.Abs(y-refY)+.55*chroma;
                            use*=.28+.72*PortraitRegion.Ease(remaining/Math.Max(.08,Math.Abs(refY-targetY)*.74));
                        }
                    }
                    if(tapered){
                        // Keep changes in the available channel range. Compress extreme two-tone
                        // corrections continuously while maintaining luminance variations along a lock.
                        double shift=Math.Max(Math.Abs(dr),Math.Max(Math.Abs(dg),Math.Abs(db)));
                        use/=1+(fibers&&!white?2.0:1.5)*shift;
                        double limit=Math.Min(ChannelRoom(r,dr),Math.Min(ChannelRoom(g,dg),ChannelRoom(b,db)));
                        use=Math.Min(use,limit);
                    }
                    double rr=r+dr*use,gg=g+dg*use,bb=b+db*use;
                    rgb[c]=Code(rr);rgb[c+1]=Code(gg);rgb[c+2]=Code(bb);
                }
                output.WritePixels(strip,rgb,rect.Width*8,0);
            }
        }
        private static double ChannelRoom(double value,double delta){return delta>0?(1-value)/delta:delta<0?-value/delta:1;}
        private static ushort Code(double n){return (ushort)Math.Round(Math.Max(0,Math.Min(1,n))*65535);}
        internal static BitmapSource Apply(BitmapSource source,Edit[] edits,bool crop,CancellationToken cancel){
            if(edits==null||edits.Length==0||!crop&&edits.All(e=>e.strength==0))return source;
            int w=source.PixelWidth,h=source.PixelHeight,ox=0,oy=0;
            if(crop){var box=Bounds(edits,w,h);source=new CroppedBitmap(source,box);ox=box.X;oy=box.Y;}
            if(source.Format!=PixelFormats.Rgba64)source=new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);
            var surface=new WriteableBitmap(source);
            foreach(var e in edits)if(e.strength!=0)Paint(surface,e,w,h,ox,oy,cancel);
            surface.Freeze();return surface;
        }
    }
}
