#if !STABLE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private async Task<object> LipAnchorAt(Dictionary<string,object> args)
        {
            Selected(args);
            string id=TextOf(args,"id"),path=work.PathFor(id),kind=TextOf(args,"anchor");
            var values=work.ValuesFor(id);
            var scene=PortraitAssets.Resolve(values);
            if(scene==null)throw new InvalidOperationException("请先识别人像，或用补保护笔手动固定。");
            var start=new Point(StudioWorkspace.Number(args["x"]),StudioWorkspace.Number(args["y"]));
            var end=new Point(StudioWorkspace.Number(args["endX"]),StudioWorkspace.Number(args["endY"]));
            bool seam=args.ContainsKey("seam")&&args["seam"] is bool&&(bool)args["seam"];
            var neutral=work.NeutralFor(id,path,Convert.ToInt64(args["revision"]));
            var image=await Render(path,neutral,1800);
            var result=await Task.Run(()=>{
                PortraitAssets.ValidateFile(path,values,true);
                return PortraitAnchor.Find(scene,image,start,end,kind,seam);
            },closing.Token);
            Selected(args);
            return result;
        }
    }

    // Emit ordinary per-photo brush geometry. Snapping never edits the
    // detection mesh or grants access to a hidden eye or an unverified lip.
    internal static class PortraitAnchor
    {
        private static readonly int[][] Edges={
            new[]{61,185,40,39,37,0,267,269,270,409,291},
            new[]{61,146,91,181,84,17,314,405,321,375,291},
            new[]{78,191,80,81,82,13,312,311,310,415,308},
            new[]{78,95,88,178,87,14,317,402,318,324,308}
        };
        private sealed class Candidate
        {
            internal Point[] Line;
            internal Point Upper,Lower;
            internal Point[] Opening;
            internal double Scale,Score;
        }
        private static bool Inside(Point p){return p.X>=0&&p.X<=1&&p.Y>=0&&p.Y<=1;}
        private static double Closest(Point[] pts,Point p,out double along)
        {
            double best=Double.PositiveInfinity,offset=0;
            along=0;
            for(int i=1;i<pts.Length;i++){
                Vector segment=pts[i]-pts[i-1];
                double length=segment.Length;
                if(length<.01)continue;
                double u=Math.Max(0,Math.Min(1,Vector.Multiply(p-pts[i-1],segment)/(length*length)));
                double distance=(pts[i-1]+u*segment-p).Length;
                if(distance<best){best=distance;along=offset+u*length;}
                offset+=length;
            }
            return best;
        }
        private static Point At(Point[] pts,double d)
        {
            for(int i=1;i<pts.Length;i++){
                Vector delta=pts[i]-pts[i-1];
                if(delta.Length<.01)continue;
                if(d<=delta.Length)return pts[i-1]+(d/delta.Length)*delta;
                d-=delta.Length;
            }
            return pts[pts.Length-1];
        }
        private static Candidate Locate(FaceMesh face,int w,int h,Point a,Point b,string kind)
        {
            Func<int,Point> point=i=>new Point(face.Points[i].X*w,face.Points[i].Y*h);
            bool eye=kind=="eyeCorner";
            if(!eye&&!face.Available("mouth_width"))return null;
            Candidate best=null;
            double mouth=(point(61)-point(291)).Length;
            if(kind!="lipEdge"){
                foreach(int i in eye?new[]{33,133,362,263}:new[]{61,291}){
                    int side=i==33||i==133?0:1;
                    if(eye&&!face.EyeVisible(side))continue;
                    double width=eye?(point(side==0?33:263)-point(side==0?133:362)).Length:mouth;
                    if(width<9)continue;
                    double distance=(a-point(i)).Length/width;
                    if(distance>(eye?.28:.20)||best!=null&&best.Score<=distance)continue;
                    best=new Candidate{Line=new[]{point(i)},Scale=width,Score=distance};
                    if(!eye&&(point(13)-point(14)).Length>.13*mouth){
                        // Pinning just the centre of a wide smile can drag the
                        // first exposed tooth away from the corner. Cover the
                        // visible aperture on this side in the same stroke.
                        int[] top=i==61?new[]{78,191,80,81,82,13}:new[]{308,415,310,311,312,13};
                        int[] low=i==61?new[]{78,95,88,178,87,14}:new[]{308,324,318,402,317,14};
                        var band=new List<Point>{point(top[0])};
                        for(int j=1;j<top.Length;j++){
                            Point upper=point(top[j]),lower=point(low[j]);
                            Point priorTop=point(top[j-1]),priorLow=point(low[j-1]);
                            band.Add(priorTop+.5*(upper-priorTop));
                            band.Add(priorLow+.5*(lower-priorLow));
                            band.Add(lower);band.Add(upper);
                        }
                        best.Opening=band.ToArray();
                    }
                }
            }else if(mouth>=14){
                foreach(var indices in Edges){
                    Point[] pts=indices.Select(point).ToArray();
                    double first,last;
                    double da=Closest(pts,a,out first),db=Closest(pts,b,out last);
                    double score=Math.Max(da,db)+.25*(da+db);
                    if(Math.Max(da,db)>.13*mouth||best!=null&&best.Score<=score/mouth)continue;
                    if(first>last){double swap=last;last=first;first=swap;}
                    double total=0;
                    for(int i=1;i<pts.Length;i++)total+=(pts[i]-pts[i-1]).Length;
                    if((b-a).Length<.035*mouth){
                        first=Math.Max(0,first-.13*mouth);last=Math.Min(last+.13*mouth,total);
                    }
                    if(last-first<.04*mouth||last-first>.72*mouth)continue;
                    int count=Math.Max(4,Math.Min(36,(int)Math.Ceiling((last-first)/(.025*mouth))));
                    var line=new Point[count+1];
                    for(int i=0;i<=count;i++)line[i]=At(pts,first+(last-first)*i/count);
                    best=new Candidate{Line=line,Scale=mouth,Score=score/mouth};
                }
            }
            if(best!=null){best.Upper=point(13);best.Lower=point(14);}
            return best;
        }
        private static void Refine(BitmapSource image,Candidate c)
        {
            // Search only along the contour normal in a narrow band. This
            // keeps a dark strand outside the mouth from attracting the stroke.
            Point[] line=c.Line;
            double radius=Math.Min(5,.027*c.Scale);
            if(radius<1||line.Length<4)return;
            int w=image.PixelWidth,h=image.PixelHeight;
            int pad=(int)Math.Ceiling(radius)+4;
            int x0=Math.Max(0,(int)line.Min(p=>p.X)-pad),x1=Math.Min(w,(int)line.Max(p=>p.X)+pad);
            int y0=Math.Max(0,(int)line.Min(p=>p.Y)-pad),y1=Math.Min(h,(int)line.Max(p=>p.Y)+pad);
            if(x1<=x0||y1<=y0)return;
            var crop=new CroppedBitmap(image,new Int32Rect(x0,y0,x1-x0,y1-y0));
            var pixels=new byte[(x1-x0)*(y1-y0)*4];
            new FormatConvertedBitmap(crop,PixelFormats.Bgra32,null,0).CopyPixels(pixels,(x1-x0)*4,0);
            Func<Point,int> index=p=>4*(Math.Max(0,Math.Min(y1-y0-1,(int)p.Y-y0))*(x1-x0)+Math.Max(0,Math.Min(x1-x0-1,(int)p.X-x0)));
            var offsets=new Vector[line.Length];
            for(int i=1;i<line.Length-1;i++){
                Vector d=line[i+1]-line[i-1];
                if(d.Length<.01)continue;
                Vector normal=new Vector(-d.Y,d.X)/d.Length;
                double best=15;
                for(int step=-(int)radius;step<=(int)radius;step++){
                    int a=index(line[i]+normal*(step-1.5)),b=index(line[i]+normal*(step+1.5));
                    double red=pixels[a+2]-pixels[b+2],green=pixels[a+1]-pixels[b+1],blue=pixels[a]-pixels[b];
                    double quality=Math.Abs(red-green)+.36*Math.Abs(red+green+blue)-6*Math.Abs(step);
                    if(quality>best){best=quality;offsets[i]=step*normal;}
                }
            }
            for(int i=1;i<line.Length-1;i++)
                line[i]+=.25*(offsets[i-1]+2*offsets[i]+offsets[i+1]);
        }
        internal static LocalEdits.AreaMark[] Find(PortraitScene scene,BitmapSource image,Point start,Point end,string kind,bool seam)
        {
            if(kind!="mouthCorner"&&kind!="lipEdge"&&kind!="eyeCorner"||!Inside(start)||!Inside(end))
                throw new ArgumentException("请在原片内指定一个嘴角、眼角或一小段唇线。");
            int w=image.PixelWidth,h=image.PixelHeight;
            Point a=new Point(start.X*w,start.Y*h),b=new Point(end.X*w,end.Y*h);
            var options=scene.Faces.Select(f=>Locate(f,w,h,a,b,kind)).Where(c=>c!=null).OrderBy(c=>c.Score).ToArray();
            if(options.Length==0)throw new InvalidOperationException("未找到可用落点。请靠近可见轮廓重试，或切换到补保护。");
            if(options.Length>1&&options[1].Score-options[0].Score<.05)
                throw new InvalidOperationException("两张脸的轮廓重叠，请放大后用补保护笔固定。");
            Candidate best=options[0];
            if(kind=="lipEdge")Refine(image,best);
            Func<Point[],double,LocalEdits.AreaMark> brush=(points,factor)=>new LocalEdits.AreaMark{
                kind="guardPaint",radius=Math.Max(.0005,Math.Min(.06,Math.Max(1.6,factor*best.Scale)/Math.Min(w,h))),
                points=points.Select(p=>new LocalEdits.Mark{x=Math.Max(0,Math.Min(1,p.X/w)),y=Math.Max(0,Math.Min(1,p.Y/h))}).ToArray()
            };
            var result=new List<LocalEdits.AreaMark>{brush(best.Line,kind=="lipEdge"?.032:kind=="eyeCorner"?.095:.067)};
            if(seam&&kind!="eyeCorner")result.Add(brush(best.Opening??new[]{best.Upper,best.Lower},.044));
            return result.ToArray();
        }
    }
}
#endif
