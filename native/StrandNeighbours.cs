using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class StrandRepair
    {
        internal static bool SameTrace(Path a,Path b)
        {
            if(a.polarity!=b.polarity||a.radius!=b.radius||a.repairVersion!=b.repairVersion||a.points.Length!=b.points.Length)return false;
            for(int i=0;i<a.points.Length;i++)if(a.points[i].x!=b.points[i].x||a.points[i].y!=b.points[i].y)return false;
            return true;
        }

        private sealed class Peak
        {
            internal Point At;
            internal Vector Direction;
            internal double Quality,Radius;
        }
        // A long curved trace is not a valid straight seed. Sample each side of
        // short local tangents, looking for continuous ridges of matching polarity.
        private static List<Peak> Peaks(Photo photo,Point[] line,double radius,double unit,int sign)
        {
            var found=new List<Peak>();
            double reach=Math.Min(44*unit,Math.Max(23*unit,6.5*radius));
            int stride=Math.Max(1,Math.Min(4,line.Length/5));
            for(int row=1;row<=7;row++){
                int index=(int)Math.Round(row*(line.Length-1)/8.0);
                var tangent=line[Math.Min(line.Length-1,index+stride)]-line[Math.Max(0,index-stride)];
                if(tangent.Length<3*unit)continue;
                tangent.Normalize();var normal=new Vector(-tangent.Y,tangent.X);
                for(int side=-1;side<=1;side+=2){
                    Peak last=null;double previous=0;
                    for(double d=Math.Max(2.8*unit,1.3*radius);d<=reach+unit;d+=unit){
                        var p=line[index]+normal*(d*side);
                        double guard=6*unit;
                        if(p.X<guard||p.X>=photo.W-guard||p.Y<guard||p.Y>=photo.H-guard)break;
                        var candidate=new Peak{At=p,Direction=tangent};
                        for(double r=2*unit;r<=Math.Min(8*unit,1.4*radius+unit);r+=2*unit){
                            double sum=0,low=255;
                            for(int k=-3;k<=3;k++){
                                double contrast=photo.Ridge(p+k*1.6*unit*tangent,tangent,r,sign);
                                sum+=contrast;low=Math.Min(low,contrast);
                            }
                            double quality=.7*sum/7+.3*low-.24*r/unit;
                            if(quality>candidate.Quality){candidate.Quality=quality;candidate.Radius=r;}
                        }
                        if(last!=null){
                            if(last.Quality>=3.1&&last.Quality>previous&&last.Quality>=candidate.Quality)found.Add(last);
                            previous=last.Quality;
                        }
                        last=candidate;
                    }
                }
            }
            return found;
        }
        // A high-contrast ridge inside a braid can have the same angle as a
        // flyaway on the sky. Compare the two donor flanks, not the hair itself.
        private static double BackgroundTone(Photo photo,Point[] path,double radius)
        {
            var light=new List<double>();
            for(int i=0;i<path.Length;i+=Math.Max(1,path.Length/24)){
                var tangent=path[Math.Min(path.Length-1,i+2)]-path[Math.Max(0,i-2)];
                if(tangent.Length<.01)continue;
                tangent.Normalize();
                double a,b;photo.Flanks(path[i],tangent,radius,out a,out b);
                light.Add(.5*(a+b));
            }
            light.Sort();
            return light.Count==0?double.NaN:light[light.Count/2];
        }
        private static double DistanceSquared(Point p,Point[] points,out int nearest)
        {
            double best=double.PositiveInfinity;nearest=0;
            for(int i=0;i<points.Length;i++){
                double dx=points[i].X-p.X,dy=points[i].Y-p.Y,d=dx*dx+dy*dy;
                if(d<best){best=d;nearest=i;}
            }
            return best;
        }
        private static bool ContainsPoint(Point p,Point[] points,double tolerance)
        {
            int ignored;
            return DistanceSquared(p,points,out ignored)<tolerance*tolerance;
        }
        internal static Path[] Neighbours(BitmapSource image,Path[] selected,int active,CancellationToken cancel)
        {
            if(active<0||active>=selected.Length)throw new ArgumentException("请选择当前发丝。");
            if(selected.Length>=MaxPaths)return new Path[0];
            var photo=new Photo(image);
            Func<LocalEdits.Mark,Point> pixel=p=>new Point(p.x*photo.W-.5,p.y*photo.H-.5);
            var known=selected.Select(s=>s.points.Select(pixel).ToArray()).ToList();
            var target=selected[active];var line=known[active];
            double side=Math.Min(photo.W,photo.H),unit=Math.Max(.55,Math.Min(1.5,side/1100)),radius=target.radius*side;
            int sign=target.polarity;
            var matches=new List<Path>();
            var peaks=Peaks(photo,line,radius,unit,sign);
            double background=BackgroundTone(photo,line,radius);
            int attempts=0;
            foreach(var seed in peaks.OrderByDescending(p=>p.Quality)){
                cancel.ThrowIfCancellationRequested();
                if(known.Any(v=>ContainsPoint(seed.At,v,Math.Max(2*unit,.95*radius))))continue;
                if(++attempts>24)break;
                photo.Symmetry=.22;
                double width=.5*(seed.Radius+photo.Width(seed.At,seed.Direction,sign,unit));
                if(width>1.9*radius||width>8*unit)continue;
                Path trace;
                try{trace=TraceRidge(photo,seed.At,seed.Direction,width,sign,unit,seed.Quality,cancel);}
                catch(InvalidOperationException){continue;}
                if(trace.points.Length<8||trace.points.Length>MaxPoints)continue;
                var path=trace.points.Select(pixel).ToArray();
                double near=Math.Max(2*unit,Math.Min(radius,width));
                // Stop at a crossing or a sustained change of direction. A brief
                // weak segment may separate two visible pieces of the same wisp.
                double reach=Math.Max(28*unit,7.5*radius);
                int origin;DistanceSquared(seed.At,path,out origin);
                Func<int,bool> belongs=j=>{
                    int k;
                    if(DistanceSquared(path[j],line,out k)>reach*reach)return false;
                    var t=line[Math.Min(line.Length-1,k+3)]-line[Math.Max(0,k-3)];
                    var u=path[Math.Min(path.Length-1,j+3)]-path[Math.Max(0,j-3)];
                    double scale=t.Length*u.Length;
                    return scale>0&&Math.Abs(Vector.Multiply(t,u))>.84*scale;
                };
                int left=origin,right=origin,parallel=0;
                for(int j=origin;j>=0&&left-j<=3;j--)if(belongs(j)){left=j;parallel++;}
                for(int j=origin+1;j<path.Length&&j-right<=3;j++)if(belongs(j)){right=j;parallel++;}
                int count=right-left+1;
                if(count<8||parallel<.72*count)continue;
                path=path.Skip(left).Take(count).ToArray();
                int overlap=0,samples=0;
                for(int j=0;j<path.Length;j+=Math.Max(1,path.Length/64)){
                    samples++;
                    if(known.Any(v=>ContainsPoint(path[j],v,near)))overlap++;
                }
                if(overlap>.15*samples||Math.Abs(BackgroundTone(photo,path,trace.radius*side)-background)>56)continue;
                trace.points=trace.points.Skip(left).Take(count).ToArray();
                trace.keep=target.keep;trace.strength=target.strength;
                matches.Add(trace);known.Add(path);
                if(matches.Count>=6||matches.Count+selected.Length>=MaxPaths)break;
            }
            var result=matches.ToArray();Validate(result);return result;
        }
    }
}
