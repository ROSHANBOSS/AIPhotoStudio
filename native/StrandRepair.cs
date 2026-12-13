using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class StrandRepair
    {
        internal const int TraceEdge=2600,MaxPaths=24,MaxPoints=1024;
        internal sealed class Path
        {
            public LocalEdits.Mark[] points {get;set;}
            public double radius {get;set;}
            public int strength {get;set;}
            public int polarity {get;set;}
            public int repairVersion {get;set;}
            public LocalEdits.Mark[][] keep {get;set;}
            internal static LocalEdits.Mark[] CopyLine(LocalEdits.Mark[] line){return line.Select(p=>new LocalEdits.Mark{x=p.x,y=p.y}).ToArray();}
            internal Path Copy(){return new Path{radius=radius,strength=strength,polarity=polarity,repairVersion=repairVersion,points=CopyLine(points),keep=keep==null?null:keep.Select(CopyLine).ToArray()};}
        }
        internal static void Validate(Path[] paths)
        {
            if(paths==null)return;
            if(paths.Length>MaxPaths)throw new InvalidDataException("单张最多保存 24 根发丝。");
            foreach(var p in paths){
                if(p!=null&&p.keep!=null&&(p.keep.Length>6||p.keep.Any(k=>k==null||k.Length<1||k.Length>160||k.Any(a=>a==null||!(a.x>=0&&a.x<=1&&a.y>=0&&a.y<=1)))))
                    throw new InvalidDataException("每根发丝最多添加六笔邻域保护。");
                if(p==null||p.points==null||p.points.Length<2||p.points.Length>MaxPoints||p.strength<0||p.strength>100||
                    p.repairVersion<0||p.repairVersion>3||Math.Abs((double)p.polarity)!=1||!(p.radius>=.0002&&p.radius<=.03)||
                    p.points.Any(a=>a==null||!(a.x>=0&&a.x<=1&&a.y>=0&&a.y<=1)))throw new InvalidDataException("发丝路径、宽度或强度无效。");
            }
        }
        private sealed class Photo
        {
            internal readonly int W,H;
            private readonly byte[] grey;
            internal double Symmetry=.22;
            internal Photo(BitmapSource source)
            {
                W=source.PixelWidth;H=source.PixelHeight;
                var pixels=new FormatConvertedBitmap(source,PixelFormats.Bgra32,null,0);
                var row=new byte[W*4];grey=new byte[W*H];
                for(int y=0;y<H;y++){
                    pixels.CopyPixels(new Int32Rect(0,y,W,1),row,W*4,0);
                    for(int x=0,i=0;x<W;x++,i+=4)grey[y*W+x]=(byte)((29*row[i]+150*row[i+1]+77*row[i+2]+128)>>8);
                }
            }
            private double Light(double x,double y)
            {
                x=Math.Max(0,Math.Min(W-1.001,x));y=Math.Max(0,Math.Min(H-1.001,y));
                int col=(int)x,row=(int)y,at=row*W+col;double u=x-col,v=y-row;
                return (grey[at]*(1-u)+grey[at+1]*u)*(1-v)+(grey[at+W]*(1-u)+grey[at+W+1]*u)*v;
            }
            private double Along(Point p,Vector t){return .5*Light(p.X,p.Y)+.25*(Light(p.X+t.X,p.Y+t.Y)+Light(p.X-t.X,p.Y-t.Y));}
            internal void Flanks(Point p,Vector tangent,double radius,out double left,out double right)
            {
                var normal=new Vector(-tangent.Y,tangent.X)*radius;
                left=Along(p+normal,tangent);right=Along(p-normal,tangent);
            }
            internal double Ridge(Point p,Vector t,double radius,int sign)
            {
                Vector n=new Vector(-t.Y,t.X)*radius;
                double c=Along(p,t),a=Along(p+n,t),b=Along(p-n,t);
                return sign*(c-.5*(a+b))-Symmetry*Math.Abs(a-b);
            }
            internal double Width(Point at,Vector tangent,int sign,double unit)
            {
                double peak=0,best=2*unit;
                // Pick the first cross-section that captures nearly all the contrast.
                for(double r=1.5*unit;r<=11*unit;r+=unit){
                    double value=Ridge(at,tangent,r,sign);
                    if(value>peak*1.15+.60){peak=value;best=r;}
                }
                return Math.Max(2*unit,best+unit);
            }
            private List<Point> NarrowBranch(Point origin,Vector direction,double radius,int sign,double unit,List<Point> path,CancellationToken cancel)
            {
                // Test the narrow continuation when one flank hits another strand.
                if(path.Count<5 || radius<5*unit || path.Count*2*unit>radius*7) return path;
                double inner=3.15*unit;
                var other=Extend(origin,direction,inner,sign,unit,cancel);
                if(other.Count<path.Count+5||other.Count*2*unit>radius*13)return path;
                int firm=0;
                for(int i=1;i<other.Count-1;i++){
                    var t=other[i+1]-other[i-1];if(t.Length<unit)continue;t.Normalize();
                    if(Ridge(other[i],t,inner,sign)>8)firm++;
                }
                if(firm<other.Count*.55)return path;
                return other;
            }
            // Reacquire a steep bend only where several consecutive, narrow
            // cross sections support the same polarity on both sides.
            internal List<Point> Follow(Point origin,Vector direction,double radius,int sign,double unit,CancellationToken cancel)
            {
                var path=NarrowBranch(origin,direction,radius,sign,unit,Extend(origin,direction,radius,sign,unit,cancel),cancel);
                // A long established path has already reached a distant edge. A
                // fresh search there can silently jump into the body of the hair.
                if(path.Count<4||path.Count*Math.Max(1.1,2*unit)>9*radius)return path;
                // A shallow, broad strand beside a darker lock can lose its
                // second flank. Continue only along the measured direction and
                // require consistent support from the same clean side.
                if(radius>8*unit&&path.Count>=8&&path.Count*unit<2.2*radius&&
                    Math.Abs(Ridge(origin,direction,radius,sign))<19){
                    var anchor=path.Last();
                    double l,r;Flanks(origin,direction,radius,out l,out r);
                    double tone=Along(origin,direction);
                    Vector axis=anchor-origin;
                    if(axis.Length<unit)return path;
                    axis.Normalize();
                    if(Vector.Multiply(axis,direction)>.963&&Math.Abs(l-r)<20){
                        double al,ar;Flanks(anchor,direction,radius,out al,out ar);
                        var track=new List<Point>();int side=sign*(ar-al)>0?1:-1;
                        for(int j=1;j<=21;j++){
                            Vector normal=new Vector(-direction.Y,direction.X);
                            double t=Math.Min(1,j/5.0);
                            Point p=anchor+2*j*unit*direction+side*normal*(.58*radius*t*t*(3-2*t));
                            double c=Along(p,direction),left,right;
                            Flanks(p,direction,radius,out left,out right);
                            double delta=side==1?c-left:c-right;
                            if(delta*sign<3||delta*sign>34||Math.Abs((side==1?l-left:r-right))>12||
                                Math.Abs(c-tone)>16||p.X<radius||p.X>=W-radius||p.Y<radius||p.Y>=H-radius)break;
                            track.Add(p);
                        }
                        if(track.Count>=6){
                            Vector normal=new Vector(-direction.Y,direction.X);
                            path.AddRange(track);
                            int end=path.Count-track.Count-1;
                            for(int k=-6;k<=track.Count;k++){
                                double t=Math.Min(1,(k+7)/11.0);
                                double w=t*t*(3-2*t);
                                Point refPoint=k<=0?path[end+k]:anchor+2*k*unit*direction;
                                Point target=anchor+2*k*unit*direction+side*normal*(.92*radius);
                                path[end+k]=refPoint+w*(target-refPoint);
                            }
                            for(int pass=0;pass<3;pass++){
                                for(int k=Math.Max(1,end-8);k+1<path.Count;k++)path[k]=path[k]+.25*(path[k-1]-path[k])+.25*(path[k+1]-path[k]);
                            }
                            return path;
                        }
                    }
                }
                double initial=Ridge(origin,direction,radius,sign);
                if(initial<13)return path;
                // Do not lock onto the gap between two bright strands after
                // losing a dark one (or vice versa) at a material boundary.
                for(int i=1;i<path.Count-3;i++){
                    Vector local=path[i+1]-path[i-1];
                    if(local.Length<unit)continue;
                    local.Normalize();
                    double left,right;
                    Flanks(path[i],local,Math.Min(radius,5*unit),out left,out right);
                    if(sign*(Along(path[i],local)-.5*(left+right)) < -7)return path;
                }
                double gate=Math.Max(3,Math.Min(11,.15*initial));
                for(int hop=0;hop<2&&path.Count*Math.Max(1.1,2*unit)<12*radius;hop++){
                    cancel.ThrowIfCancellationRequested();
                    int bestAt=-1;double best=0;
                    Point start=new Point();Vector bestDir=new Vector();
                    for(int back=0;back<Math.Min(5,path.Count-3);back++){
                        int at=path.Count-1-back;
                        Vector tangent=path[at]-path[at-3];
                        if(tangent.Length<unit)continue;
                        tangent.Normalize();Vector normal=new Vector(-tangent.Y,tangent.X);
                        Vector wide=path[at]-path[Math.Max(0,at-8)];
                        bool curved=wide.Length>unit&&Vector.Multiply(wide,tangent)<.83*wide.Length;
                        Point p=path[at];
                        double startShade=Along(p,tangent);
                        double nearLeft,nearRight;Flanks(path[at-3],tangent,radius,out nearLeft,out nearRight);
                        for(int turn=-14;turn<=14;turn++){
                            if(initial>68&&!curved&&Math.Abs(turn)>3)continue;
                            double angle=turn*.135;
                            Vector t=Math.Cos(angle)*tangent+Math.Sin(angle)*normal;
                            double score=0;
                            for(int k=1;k<=6;k++){
                                Point q=p+k*1.7*unit*t;
                                if(q.X<radius||q.Y<radius||q.X>=W-radius||q.Y>=H-radius){score=0;break;}
                                double v=Ridge(q,t,Math.Min(radius,3.7*unit),sign);
                                if((v<gate||Math.Abs(Along(q,t)-startShade)>49)&&k>=3){score=0;break;}
                                score+=Math.Min(30,v);
                            }
                            if(score<53)continue;
                            double farLeft,farRight;Flanks(p+5*unit*t,t,radius,out farLeft,out farRight);
                            if(Math.Abs(nearLeft+nearRight-farLeft-farRight)>90)continue;
                            score-=back*5+Math.Abs(turn)*1.8;
                            if(score>best){best=score;bestAt=at;start=p;bestDir=t;}
                        }
                    }
                    if(bestAt<0)break;
                    var extra=Extend(start,bestDir,Math.Min(radius,4.2*unit),sign,unit,cancel);
                    if(extra.Count<5||extra.Count*Math.Max(1.1,2*unit)>14*radius||extra.Any(q=>path.Take(Math.Max(0,bestAt-4)).Any(v=>(v-q).Length<2*unit)))break;
                    path.RemoveRange(bestAt+1,path.Count-1-bestAt);path.AddRange(extra);
                }
                return path;
            }
            internal List<Point> Extend(Point origin,Vector tangent,double radius,int sign,double unit,CancellationToken cancel)
            {
                var result=new List<Point>();Point p=origin;
                double step=Math.Max(1.1,2*unit),length=0,weak=0,fading=0;
                int trusted=0;
                double minimum=Math.Max(2.6,Math.Min(12,.26*Ridge(origin,tangent,radius,sign)));
                double previousLeft,previousRight;
                Flanks(origin,tangent,radius,out previousLeft,out previousRight);
                for(int j=0;j<450&&length<.38*Math.Min(W,H);j++){
                    cancel.ThrowIfCancellationRequested();
                    Vector normal=new Vector(-tangent.Y,tangent.X),bestDirection=tangent;
                    Point next=p+step*tangent;double best=Double.NegativeInfinity,signal=0;
                    for(int turn=-2;turn<=2;turn++){
                        double angle=.14*turn;
                        Vector trial=Math.Cos(angle)*tangent+Math.Sin(angle)*normal;
                        var side=new Vector(-trial.Y,trial.X);
                        for(int drift=-1;drift<=1;drift++){
                            Point candidate=p+step*trial+drift*.55*unit*side;
                            double contrast=Ridge(candidate,trial,radius,sign);
                            double look=Ridge(candidate+step*trial,trial,radius,sign);
                            double score=.60*contrast+.40*look-1.8*Math.Abs(angle)-.7*Math.Abs(drift);
                            if(score>best){best=score;next=candidate;bestDirection=trial;signal=contrast;}
                        }
                    }
                    if(next.X<radius+1||next.Y<radius+1||next.X>=W-radius-1||next.Y>=H-radius-1)break;
                    double left,right;
                    Flanks(next,bestDirection,radius,out left,out right);
                    // Both donors moving abruptly towards the strand tone indicates entry
                    // into the bulk hair. Stop before the root becomes a substitute ridge.
                    if(Math.Min(sign*(left-previousLeft),sign*(right-previousRight))>32)break;
                    // Let a fading tip continue across a quiet background. Keep the
                    // stronger confidence threshold where the donors contain texture.
                    bool quiet=Math.Max(Math.Abs(left-right),Math.Max(Math.Abs(left-previousLeft),Math.Abs(right-previousRight)))<12;
                    bool thinTip=quiet&&radius<=7*unit;
                    double threshold=thinTip?Math.Min(2.7,minimum):minimum;
                    fading=signal<minimum?fading+step:Math.Max(0,fading-step);
                    if(thinTip&&fading>3.4*radius)break;
                    Vector motion=next-p;length+=motion.Length;
                    if(signal<threshold){weak+=step;next=p+step*tangent;}
                    else {weak=0;if(signal>threshold+.5)trusted=result.Count+1;}
                    if(weak>Math.Max(6*unit,(thinTip?1.5:.80)*radius))break;
                    if(result.Count>14&&result.Take(result.Count-10).Any(q=>(next-q).Length<2*unit))break;
                    result.Add(next);
                    if(signal>=threshold){
                        motion=next-p;motion.Normalize();tangent=.49*tangent+.23*bestDirection+.28*motion;tangent.Normalize();
                        previousLeft+=.14*(left-previousLeft);previousRight+=.14*(right-previousRight);
                    }
                    p=next;
                }
                if(trusted<result.Count)result.RemoveRange(trusted,result.Count-trusted);
                return result;
            }
        }
        internal static Path Trace(BitmapSource image,LocalEdits.Mark[] seed,CancellationToken cancel)
        {
            if(seed==null||seed.Length<2||seed.Length>160||seed.Any(n=>n==null||!(n.x>=0&&n.x<=1&&n.y>=0&&n.y<=1)))
                throw new ArgumentException("请沿目标发丝划一小段。");
            var photo=new Photo(image);
            var input=seed.Select(n=>new Point(n.x*photo.W-.5,n.y*photo.H-.5)).ToArray();
            double unit=Math.Max(.55,Math.Min(1.5,Math.Min(photo.W,photo.H)/1100.0));
            Vector direction=input.Last()-input.First();double span=direction.Length;
            if(span<3*unit||span>.22*Math.Min(photo.W,photo.H))throw new ArgumentException("请沿着同一根发丝划一小段，留出两端供跟踪。");
            direction.Normalize();var normal=new Vector(-direction.Y,direction.X);
            int sign=1;double best=0,radius=3*unit,offset=0;
            for(int polarity=-1;polarity<=1;polarity+=2)for(double r=2*unit;r<=11*unit;r+=2*unit){
                for(int shift=-2;shift<=2;shift++){
                    double sum=0;
                    for(int k=0;k<7;k++){
                        Point c=input.First()+(input.Last()-input.First())*(k/6.0)+shift*unit*normal;
                        sum+=photo.Ridge(c,direction,r,polarity);
                    }
                    double score=sum/7-.18*r/unit-.35*Math.Abs(shift);
                    if(score>best){best=score;sign=polarity;radius=r;offset=shift*unit;}
                }
            }
            if(best<2.0)throw new InvalidOperationException("这一小段与背景对比不足。请放大后沿较清楚的一段再划。");
            var center=input.First()+.5*(input.Last()-input.First())+offset*normal;
            radius=.5*radius+.5*photo.Width(center,direction,sign,unit);
            // A strong isolated ridge must remain distinct from each flank.
            // Faint strands can cross a slowly sloping wooden or leafy surface.
            return TraceRidge(photo,center,direction,radius,sign,unit,best,cancel);
        }
        private static Path TraceRidge(Photo photo,Point center,Vector direction,double radius,int sign,double unit,double best,CancellationToken cancel)
        {
            photo.Symmetry=.22+.26*PortraitRegion.Ease((best-17)/16);
            var path=photo.Follow(center,-direction,radius,sign,unit,cancel);
            path.Reverse();path.Add(center);path.AddRange(photo.Follow(center,direction,radius,sign,unit,cancel));
            if(path.Count<4)throw new InvalidOperationException("未找到连续发丝。请选择方向清楚的一段。");
            // A soft light strand includes a dim skirt outside its ridge;
            // release the extra width as the broad measured profile takes over.
            if(sign>0)radius*=1+.25*PortraitRegion.Ease((11*unit-radius)/(5*unit));
            var result=new Path{points=path.Select(p=>new LocalEdits.Mark{x=(p.X+.5)/photo.W,y=(p.Y+.5)/photo.H}).ToArray(),
                radius=Math.Max(.0002,Math.Min(.03,radius/Math.Min(photo.W,photo.H))),strength=75,polarity=sign,repairVersion=3};
            return result;
        }
        internal static Path Correct(Path original,int first,int last,LocalEdits.Mark[] stroke,int width,int height)
        {
            if(first<0||last>=original.points.Length||last<=first||stroke==null||stroke.Length<2||stroke.Length>160||
                stroke.Any(p=>p==null||!(p.x>=0&&p.x<=1&&p.y>=0&&p.y<=1)))throw new ArgumentException("补描线段无效。");
            Func<LocalEdits.Mark,Point> pixel=p=>new Point(p.x*width,p.y*height);
            var coords=original.points.Select(pixel).ToArray();
            var drawn=new List<LocalEdits.Mark>();
            foreach(var p in stroke)if(drawn.Count==0||(pixel(p)-pixel(drawn.Last())).Length>=.65)drawn.Add(p);
            if(drawn.Count<2)throw new ArgumentException("请沿需要修正的发丝拖动。");
            Func<Point,int> nearest=p=>{
                int best=first;double distance=(coords[first]-p).LengthSquared;
                for(int i=first+1;i<=last;i++){double d=(coords[i]-p).LengthSquared;if(d<distance){distance=d;best=i;}}
                return best;
            };
            Point start=pixel(drawn.First()),end=pixel(drawn.Last());
            int a=nearest(start),b=nearest(end);
            double reach=Math.Max(4,2*original.radius*Math.Min(width,height));
            double da=(start-coords[a]).Length,db=(end-coords[b]).Length;
            if((a==b&&a!=first&&a!=last)||Math.Min(da,db)>reach||(da>reach&&a!=first&&a!=last)||(db>reach&&b!=first&&b!=last))
                throw new ArgumentException("请从已选路径接上，沿发丝补描至另一端。");
            Vector tangent=coords[Math.Min(last,a+1)]-coords[Math.Max(first,a-1)];
            if(b<a||(a==b&&Vector.Multiply(end-start,tangent)<0)){
                drawn.Reverse();int swap=a;a=b;b=swap;
            }
            // Keep a terminal anchor when the entire stroke extends from the same tip.
            // Between distinct vertices, the new centreline replaces the touched span.
            var points=new List<LocalEdits.Mark>();
            for(int i=first;i<a;i++)points.Add(original.points[i]);
            if(a==b&&a==last)points.Add(original.points[a]);
            points.AddRange(drawn);
            if(a==b&&b==first)points.Add(original.points[b]);
            for(int i=b+1;i<=last;i++)points.Add(original.points[i]);
            if(points.Count>MaxPoints)throw new ArgumentException("路径过长，请分成两根修发。");
            var corrected=original.Copy();corrected.points=points.ToArray();return corrected;
        }
        internal static BitmapSource Apply(BitmapSource source,Path[] paths,CancellationToken cancel)
        {
            if(paths==null||!paths.Any(p=>p.strength>0))return source;
            if(source.Format!=PixelFormats.Rgba64){source=new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);source.Freeze();}
            var output=new WriteableBitmap(source);
            foreach(var path in paths)if(path.strength>0)ApplyPath(output,path,cancel);
            output.Freeze();return output;
        }
        internal static Int32Rect Bounds(BitmapSource source,Path[] paths)
        {
            int width=source.PixelWidth,height=source.PixelHeight;
            int left=width,top=height,right=0,bottom=0;
            foreach(var path in paths){
                // Include the unchanged donor taps and bilinear filter footprint.
                double pad=4*Math.Max(1,path.radius*Math.Min(width,height))+6+(path.repairVersion>=1?6:0);
                foreach(var p in path.points){
                    double x=p.x*width-.5,y=p.y*height-.5;
                    left=Math.Min(left,(int)Math.Floor(x-pad));right=Math.Max(right,(int)Math.Ceiling(x+pad)+1);
                    top=Math.Min(top,(int)Math.Floor(y-pad));bottom=Math.Max(bottom,(int)Math.Ceiling(y+pad)+1);
                }
            }
            left=Math.Max(0,left);top=Math.Max(0,top);right=Math.Min(width,right);bottom=Math.Min(height,bottom);
            return right>left&&bottom>top?new Int32Rect(left,top,right-left,bottom-top):Int32Rect.Empty;
        }
        internal static BitmapSource Patch(BitmapSource source,Path[] paths,Int32Rect rect,CancellationToken cancel)
        {
            var patch=new CroppedBitmap(source,rect);patch.Freeze();
            int w=source.PixelWidth,h=source.PixelHeight;
            var translated=paths.Select(p=>new Path{strength=p.strength,polarity=p.polarity,repairVersion=p.repairVersion,
                radius=p.radius*Math.Min(w,h)/Math.Min(rect.Width,rect.Height),
                keep=p.keep==null?null:p.keep.Select(line=>line.Select(a=>new LocalEdits.Mark{x=(a.x*w-rect.X)/rect.Width,y=(a.y*h-rect.Y)/rect.Height}).ToArray()).ToArray(),
                points=p.points.Select(a=>new LocalEdits.Mark{x=(a.x*w-rect.X)/rect.Width,y=(a.y*h-rect.Y)/rect.Height}).ToArray()}).ToArray();
            return Apply(patch,translated,cancel);
        }
        private static double Sample(ushort[] pixels,int w,int h,double x,double y,int channel)
        {
            x=Math.Max(0,Math.Min(w-1,x));y=Math.Max(0,Math.Min(h-1,y));
            int ix=(int)x,iy=(int)y,rx=Math.Min(w-1,ix+1),by=Math.Min(h-1,iy+1);
            double a=x-ix,b=y-iy;
            return ((1-a)*pixels[(iy*w+ix)*4+channel]+a*pixels[(iy*w+rx)*4+channel])*(1-b)+
                ((1-a)*pixels[(by*w+ix)*4+channel]+a*pixels[(by*w+rx)*4+channel])*b;
        }
        private static double KeepWeight(int x,int y,Point[][] keep,double radius)
        {
            double nearest=Double.MaxValue;var position=new Point(x,y);
            foreach(Point[] line in keep){
                Point a=line[0];
                foreach(Point b in line){
                    Vector v=b-a,d=position-a;double squared=v.LengthSquared;
                    double t=squared<1e-8?0:Math.Max(0,Math.Min(1,Vector.Multiply(d,v)/squared));
                    nearest=Math.Min(nearest,(d-t*v).LengthSquared);a=b;
                }
            }
            return PortraitRegion.Ease((Math.Sqrt(nearest)-radius)/Math.Max(1,.45*radius));
        }
        private static readonly int[] LowWeights={1,4,6,4,1};
        private static ushort[] LowPass(ushort[] source,int w,int h,int left,int right)
        {
            int columns=right-left;
            var low=new ushort[source.Length];var rows=new int[5*columns*4];
            for(int y=0;y<h+2;y++){
                int sy=Math.Min(y,h-1),row=y%5*columns*4;
                for(int x=left;x<right;x++){
                    int total=0,red=0,green=0,blue=0;
                    for(int dx=-2;dx<=2;dx++){
                        int p=(sy*w+Math.Max(0,Math.Min(w-1,x+dx)))*4,weight=LowWeights[dx+2];
                        if(source[p+3]!=65535)continue;
                        total+=weight;red+=weight*source[p];green+=weight*source[p+1];blue+=weight*source[p+2];
                    }
                    int at=row+(x-left)*4;rows[at]=red;rows[at+1]=green;rows[at+2]=blue;rows[at+3]=total;
                }
                if(y<2)continue;
                int dest=((y-2)*w+left)*4;
                for(int x=left;x<right;x++,dest+=4){
                    int total=0,red=0,green=0,blue=0;
                    for(int i=0;i<5;i++){
                        int at=(Math.Max(0,y-4+i)%5*columns+x-left)*4,weight=LowWeights[i];
                        total+=weight*rows[at+3];red+=weight*rows[at];green+=weight*rows[at+1];blue+=weight*rows[at+2];
                    }
                    if(total==0)continue;
                    low[dest]=(ushort)((red+total/2)/total);low[dest+1]=(ushort)((green+total/2)/total);
                    low[dest+2]=(ushort)((blue+total/2)/total);low[dest+3]=65535;
                }
            }
            return low;
        }
        private static ushort[] StrandLowPass(ushort[] source,int w,int h,int x0,int row,int end,Point[] points,double radius)
        {
            double lo=w,hi=0,pad=2.4*radius+7;
            for(int pair=1;pair<points.Length;pair++){
                var a=points[pair-1];var b=points[pair];
                if(Math.Min(a.Y,b.Y)>end+radius||Math.Max(a.Y,b.Y)<row-radius)continue;
                double xa=a.X,xb=b.X,dy=b.Y-a.Y;
                if(Math.Abs(dy)>.01){
                    double first=Math.Max(0,Math.Min(1,(row-radius-a.Y)/dy));
                    double last=Math.Max(0,Math.Min(1,(end+radius-a.Y)/dy));
                    xa=a.X+(b.X-a.X)*first;xb=a.X+(b.X-a.X)*last;
                }
                lo=Math.Min(lo,Math.Min(xa,xb)-x0-pad);hi=Math.Max(hi,Math.Max(xa,xb)-x0+pad);
            }
            return hi<=lo?source:LowPass(source,w,h,Math.Max(0,(int)Math.Floor(lo)),Math.Min(w,(int)Math.Ceiling(hi)+1));
        }
        private static double RetainedDetail(ushort[] source,ushort[] low,int w,int h,int x,int y,Vector tangent,int channel)
        {
            int at=(y*w+x)*4+channel;double detail=source[at]-low[at],coherent=0;
            // The fine ridge of a narrow hair repeats along its own tangent.
            // Distinguish that repeatable signal from the local photographic grain.
            for(int i=-2;i<=2;i++){
                if(i==0)continue;
                double sx=x+i*2*tangent.X,sy=y+i*2*tangent.Y;
                coherent+=Sample(source,w,h,sx,sy,channel)-Sample(low,w,h,sx,sy,channel);
            }
            coherent*=.25;
            double repeat=coherent*detail>0?Math.Min(Math.Abs(coherent),Math.Abs(detail)):0;
            double grain=1-PortraitRegion.Ease((repeat/257-3)/7);
            return grain*(detail-Math.Sign(coherent)*Math.Max(0,Math.Abs(coherent)-385));
        }
        private static double Brightness(ushort[] low,int w,int h,double x,double y)
        {
            return (.299*Sample(low,w,h,x,y,0)+.587*Sample(low,w,h,x,y,1)+.114*Sample(low,w,h,x,y,2))/257;
        }
        // A second hair cuts across the chosen strand. Test the pixel along
        // the chosen tangent as well as across it. Solid material boundaries
        // and transverse ridges should not inherit the opposite donor.
        private static double ProtectCrossing(ushort[] low,int w,int h,double x,double y,Vector tangent,double radius,
            Point left,Point right,int sign,double offset,ref double blend,ref double limit)
        {
            double a=Brightness(low,w,h,left.X,left.Y),b=Brightness(low,w,h,right.X,right.Y);
            double here=Brightness(low,w,h,x,y);
            double range=Math.Abs(a-b),edge=PortraitRegion.Ease((range-14)/36);
            double signal=sign*(here-(a+(b-a)*blend));
            double step=Math.Min(8,Math.Max(2,.70*radius));
            double f=Brightness(low,w,h,x+tangent.X*step,y+tangent.Y*step);
            double g=Brightness(low,w,h,x-tangent.X*step,y-tangent.Y*step);
            double crossing=sign*(here-.5*(f+g));
            limit=257*(3.5+100*PortraitRegion.Ease((36-Math.Abs(signal))/20));
            double rim=PortraitRegion.Ease((offset/radius-.07)/.20);
            double overlap=rim*PortraitRegion.Ease((crossing-6)/18)*PortraitRegion.Ease((crossing-.45*signal)/12);
            double sided=PortraitRegion.Ease((1.8-sign*(here-a))/9)*PortraitRegion.Ease((1.8-sign*(here-b))/9);
            double closest=Math.Abs(here-a)<Math.Abs(here-b)?0:1;
            double agreement=PortraitRegion.Ease((Math.Abs(Math.Abs(here-b)-Math.Abs(here-a))-4)/24);
            double same=PortraitRegion.Ease((9-Math.Min(Math.Abs(here-a),Math.Abs(here-b)))/8);
            blend+=(closest-blend)*edge*agreement*same;
            return (1-overlap)*(1-edge*Math.Max(sided,same)*rim);
        }
        private static double TurnWeight(Point[] points,int index,double radius)
        {
            int lo=index-1,hi=index;Point mid=points[lo]+(points[hi]-points[lo])*.5;
            double reach=radius*1.45;
            while(lo>0&&index-lo<12&&(points[lo]-mid).LengthSquared<reach*reach)lo--;
            while(hi<points.Length-1&&hi-index<12&&(points[hi]-mid).LengthSquared<reach*reach)hi++;
            Vector a=mid-points[lo],b=points[hi]-mid;
            double size=a.Length*b.Length;
            if(size<radius*radius*.35)return 0;
            return PortraitRegion.Ease((.3-Vector.Multiply(a,b)/size)/.5);
        }
        // A normal at a tight turn may land on the returning part of this
        // very strand. Rate that donor using the nearby polyline in image space.
        private static double ReturnRisk(Point donor,Point[] points,int index,double radius)
        {
            double closest=radius*radius;
            for(int j=Math.Max(1,index-12);j<=Math.Min(points.Length-1,index+12);j++){
                Vector v=points[j]-points[j-1],d=donor-points[j-1];
                double t=Math.Max(0,Math.Min(1,Vector.Multiply(d,v)/Math.Max(.0001,v.LengthSquared)));
                closest=Math.Min(closest,(d-t*v).LengthSquared);
            }
            return PortraitRegion.Ease((.96-Math.Sqrt(closest)/radius)/.62);
        }
        private static void ApplyPath(WriteableBitmap image,Path path,CancellationToken cancel)
        {
            int width=image.PixelWidth,height=image.PixelHeight;double radius=Math.Max(.65,path.radius*Math.Min(width,height));
            Point[] points=path.points.Select(p=>new Point(p.x*width-.5,p.y*height-.5)).ToArray();
            var keep=path.keep==null?null:path.keep.Select(line=>line.Select(p=>new Point(p.x*width-.5,p.y*height-.5)).ToArray()).ToArray();
            bool texture=path.repairVersion>=1;
            double pad=3*radius+3+(texture?6:0);
            int x0=Math.Max(0,(int)Math.Floor(points.Min(p=>p.X)-pad)),y0=Math.Max(0,(int)Math.Floor(points.Min(p=>p.Y)-pad));
            int x1=Math.Min(width,(int)Math.Ceiling(points.Max(p=>p.X)+pad)+1),y1=Math.Min(height,(int)Math.Ceiling(points.Max(p=>p.Y)+pad)+1);
            // Work in strips so a long diagonal on a high-resolution photo never
            // requires a second full-frame buffer. Read the pre-edit donors once.
            ushort[] previous=null;int previousTop=0;
            int w=x1-x0;
            for(int row=y0;row<y1;row+=48){
                cancel.ThrowIfCancellationRequested();int end=Math.Min(row+48,y1);
                int top=Math.Max(y0,row-(int)pad-1),bottom=Math.Min(y1,end+(int)pad+1),h=bottom-top;
                var original=new ushort[w*h*4];image.CopyPixels(new Int32Rect(x0,top,w,h),original,w*8,0);
                // The previous strip still contains the pre-edit donor rows
                // above this write. Carry only the overlap, including when
                // the sampling radius spans several strips.
                if(previous!=null&&row>top)Array.Copy(previous,(top-previousTop)*w*4,original,0,(row-top)*w*4);
                previous=original;previousTop=top;
                var low=texture?StrandLowPass(original,w,h,x0,row,end,points,radius):original;
                var patch=new ushort[w*(end-row)*4];Array.Copy(original,(row-top)*w*4,patch,0,patch.Length);
                var distances=Enumerable.Repeat(Double.MaxValue,w*(end-row)).ToArray();bool touched=false;
                for(int i=1;i<points.Length;i++){
                    Point a=points[i-1],b=points[i];Vector v=b-a;double length=v.Length;
                    double corner=path.repairVersion>=3?TurnWeight(points,i,radius):0;
                    if(length<.01||Math.Max(a.Y,b.Y)+radius<row||Math.Min(a.Y,b.Y)-radius>=end)continue;
                    v/=length;Vector n=new Vector(-v.Y,v.X);
                    int ylo=Math.Max(row,(int)Math.Floor(Math.Min(a.Y,b.Y)-radius)),yhi=Math.Min(end-1,(int)Math.Ceiling(Math.Max(a.Y,b.Y)+radius));
                    int lo=Math.Max(x0,(int)Math.Floor(Math.Min(a.X,b.X)-radius)),hi=Math.Min(x1-1,(int)Math.Ceiling(Math.Max(a.X,b.X)+radius));
                    for(int y=ylo;y<=yhi;y++)for(int x=lo;x<=hi;x++){
                        Vector diff=new Point(x,y)-a;double t=Math.Max(0,Math.Min(length,Vector.Multiply(diff,v)));
                        Point q=a+t*v;Vector delta=new Point(x,y)-q;double distance=delta.Length;
                        int at=(y-row)*w+x-x0;if(distance>=radius||distance>=distances[at])continue;
                        distances[at]=distance;
                        double weight=PortraitRegion.Ease((radius-distance)/Math.Max(.55,.55*radius))*path.strength/100.0;
                        if(keep!=null)weight*=KeepWeight(x,y,keep,radius);
                        double side=Vector.Multiply(delta,n),sampleRadius=radius+Math.Max(.65,.15*radius);
                        Point l=q-sampleRadius*n,r=q+sampleRadius*n;
                        int origin=((y-top)*w+x-x0)*4;
                        if(original[origin+3]!=65535||Sample(original,w,h,l.X-x0,l.Y-top,3)<65534.9||Sample(original,w,h,r.X-x0,r.Y-top,3)<65534.9)continue;
                        double blend=.5+.5*side/sampleRadius;
                        double limit=Double.PositiveInfinity;
                        double drawnWeight=weight;
                        if(path.repairVersion>=2)weight*=ProtectCrossing(low,w,h,x-x0,y-top,v,radius,
                            new Point(l.X-x0,l.Y-top),new Point(r.X-x0,r.Y-top),path.polarity,distance,ref blend,ref limit);
                        if(path.repairVersion>=3){
                            double leftRisk=corner>0?ReturnRisk(l,points,i,radius):0,rightRisk=corner>0?ReturnRisk(r,points,i,radius):0;
                            double turn=Math.Abs(leftRisk-rightRisk);
                            double ridge=Math.Abs(Brightness(low,w,h,x-x0,y-top)-
                                ((1-blend)*Brightness(low,w,h,l.X-x0,l.Y-top)+blend*Brightness(low,w,h,r.X-x0,r.Y-top)));
                            limit=Math.Min(limit,257*(4+30*PortraitRegion.Ease((16-ridge)/12)));
                            if(turn>0){
                                double leftY=Brightness(low,w,h,l.X-x0,l.Y-top),rightY=Brightness(low,w,h,r.X-x0,r.Y-top);
                                double contrast=path.polarity*(leftRisk>rightRisk?leftY-rightY:rightY-leftY);
                                double confidence=turn*PortraitRegion.Ease((contrast+2)/9);
                                // At a hairpin the tangent also cuts through the target.
                                // Relax only the automatic crossing guard, never a keep stroke.
                                double bend=corner*turn*PortraitRegion.Ease((34-Math.Abs(leftY-rightY))/16);
                                weight+=(drawnWeight-weight)*bend;
                                blend+=((leftRisk>rightRisk?1:0)-blend)*confidence;
                                limit=Math.Min(limit,257*(3.5+50*(1-turn)*(1-turn)));
                            }
                        }
                        for(int c=0;c<3;c++){
                            double donor=(1-blend)*Sample(low,w,h,l.X-x0,l.Y-top,c)+blend*Sample(low,w,h,r.X-x0,r.Y-top,c);
                            if(texture)donor=Math.Max(0,Math.Min(65535,donor+Math.Max(-limit,Math.Min(limit,RetainedDetail(original,low,w,h,x-x0,y-top,v,c)))));
                            patch[at*4+c]=(ushort)Math.Round(original[origin+c]+weight*(donor-original[origin+c]));
                        }
                        touched=true;
                    }
                }
                if(touched)image.WritePixels(new Int32Rect(x0,row,w,end-row),patch,w*8,0);
            }
        }
    }
}
