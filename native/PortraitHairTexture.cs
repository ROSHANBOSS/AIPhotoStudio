#if !STABLE
using System;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        private static readonly Vector[] fiberDirections={new Vector(1,0),new Vector(.7071,.7071),new Vector(0,1),new Vector(-.7071,.7071)};
        private static readonly Vector[] strandNormals={new Vector(1,0),new Vector(.92388,.38268),new Vector(.7071,.7071),new Vector(.38268,.92388),
            new Vector(0,1),new Vector(-.38268,.92388),new Vector(-.7071,.7071),new Vector(-.92388,.38268)};
        private static ColorSample Average(ColorSample a,ColorSample b){
            return new ColorSample((a.R+b.R)*.5,(a.G+b.G)*.5,(a.B+b.B)*.5);
        }
        private static double LightStrandSupport(BitmapSource source,Frame face,Func<double,double,double> cover)
        {
            // With dark hair a bright ridge can be background shining through a
            // curl. Learn the polarity only from the selected person's hair core.
            int samples=0,light=0;
            for(int y=0;y<16;y++)for(int x=0;x<20;x++){
                Point p=face.P[10]+(x-9.5)*.10*face.Breadth*face.Axis+(y-6.5)*.09*face.Height*face.Down;
                if(p.X<0||p.Y<0||p.X>=source.PixelWidth||p.Y>=source.PixelHeight||cover(p.X-.5,p.Y-.5)<.88)continue;
                var c=ReadPoint(source,p);
                double chroma=Math.Max(c.R,Math.Max(c.G,c.B))-Math.Min(c.R,Math.Min(c.G,c.B));
                if(c.Y>.32&&chroma<.35*(c.Y+.05))light++;
                samples++;
            }
            return samples<6?0:Fade(((double)light/samples-.09)/.25);
        }
        // Follow the selected hair's lower edge in the local head coordinates.
        // A crown lift should pull the silhouette up, not sample forehead skin
        // through a feathered root and leave the old outline behind.
        private sealed class CrownProfile
        {
            private const int Count=145;
            private readonly double[] edge=new double[Count];
            internal CrownProfile(Frame f,Func<double,double,double> cover){
                double[] raw=new double[Count];
                for(int i=0;i<Count;i++){
                    Point origin=f.P[10]+(.01*i-.72)*f.Breadth*f.Axis;
                    int clear=0,covered=0;
                    raw[i]=.08;
                    for(int row=20;row>=-112;row--){
                        double y=row*.005;
                        Point p=origin+y*f.Height*f.Down;
                        double alpha=cover(p.X-.5,p.Y-.5);
                        if(alpha<.30){clear++;covered=0;}
                        else if(alpha>.6){
                            if(clear<3)break;
                            if(++covered==2){
                                raw[i]=Math.Min(.08,y+.005);
                                break;
                            }
                        }
                    }
                }
                // A sparse column can lose the root altogether. Bound the
                // recovery in either direction before averaging the samples.
                for(int i=1;i<Count;i++)raw[i]=Math.Min(raw[i],raw[i-1]+.006);
                for(int i=Count-2;i>=0;i--)raw[i]=Math.Min(raw[i],raw[i+1]+.006);
                for(int i=0;i<Count;i++){
                    double sum=0,n=0;
                    for(int j=Math.Max(0,i-4);j<=Math.Min(Count-1,i+4);j++){
                        double w=5-Math.Abs(i-j);
                        sum+=raw[j]*w;n+=w;
                    }
                    edge[i]=sum/n;
                }
            }
            internal double Weight(double u,double v){
                double x=Math.Max(0,Math.Min(Count-1,u*100+72));
                int i=Math.Min(Count-2,(int)x);
                double root=edge[i]+(edge[i+1]-edge[i])*(x-i);
                double t=Math.Max(0,Math.Min(1,(root-v-.010)/.103));
                if(t<.15)return t*t/(.30*.85);
                if(t>.85)return 1-(1-t)*(1-t)/(.30*.85);
                return (t-.075)/.85;
            }
        }
        private static void HairDetail(Strip s,Frame f,Point p,Func<double,double,double> cover,Func<double,double,double> outer,
            Func<double,double,double> allowance,Appearance a,ref ColorSample c)
        {
            double x=p.X-.5,y=p.Y-.5,m=cover(x,y);
            Vector offset=p-f.P[10];
            double horizontal=Vector.Multiply(offset,f.Axis)/f.Breadth,vertical=Vector.Multiply(offset,f.Down)/f.Height;
            double sideDistance=Math.Abs(horizontal);
            if(a.LightFlyaway>0&&vertical>-.35&&vertical<1.0&&sideDistance>.72&&sideDistance<1.55){
                // Taper where the strand window meets the head. A binary extent visibly
                // clipped an otherwise continuous pale curl on a dark garden background.
                double edge=Fade((sideDistance-.72)/.115)*Fade((1.55-sideDistance)/.085)*
                    Fade((vertical+.35)/.07)*Fade((1.0-vertical)/.07)*Fade((.24-outer(x,y))/.09);
                double amount=a.LightFlyaway*edge*(allowance==null?1:allowance(x,y));
                if(TrimLightEdge(s,f,x,y,horizontal,outer,amount,ref c))return;
            }
            if(vertical>.64||vertical<-.77||Math.Abs(horizontal)>.94){
                if(outer!=null&&vertical>.25&&vertical<1.03&&Math.Abs(horizontal)>.74&&Math.Abs(horizontal)<1.85&&outer(x,y)<.62)
                    TrimOuterStrand(s,f,x,y,horizontal,outer,a.Flyaway*(allowance==null?1:allowance(x,y)),ref c);
                return;
            }
            if(a.Volume!=0||a.Hairline!=0){
                double crown=a.Crown==null?0:a.Crown.Weight(horizontal,vertical)*Fade((.71-Math.Abs(horizontal))/.24);
                double edge=Fade(1-Math.Abs(vertical+.015)/.19)*Fade((.51-Math.Abs(horizontal))/.22);
                // Inverse sample a short distance across the original boundary. The picked person's
                // matte travels with the sampled strand while the unselected background stays fixed.
                double shift=(.048*crown*a.Volume-.026*edge*a.Hairline)*f.Height;
                if(Math.Abs(shift)>.01){
                    double sx=x+shift*f.Down.X,sy=y+shift*f.Down.Y,other=cover(sx,sy);
                    if(other>.015||m>.015){
                        var donor=Sample(s,sx,sy);double blend=Math.Max(other,m);
                        c.Mix(donor,blend);
                    }
                }
            }
            if(m<=.025)return;
            double side=Fade((Math.Abs(horizontal)-.30)/.18)*Fade(1-Math.Abs(vertical-.18)/.37);
            if(a.Temple!=0&&side>0){
                double shade=Fade((c.Y-.067)/.13)*Fade((.86-c.Y)/.19);
                c.Light(-a.Temple*side*m*.17*c.Y*shade);
            }
            bool part=a.Part>0&&Math.Abs(horizontal)<.58&&vertical<.12;
            bool trim=a.Flyaway>0&&m<.95;
            if(!part&&!trim&&a.Smooth==0)return;
            double narrow=Math.Max(.8,Math.Min(6,.0065*f.Breadth));
            double wide=Math.Max(1.8,Math.Min(16,.023*f.Breadth));
            ColorSample along=c,flanks=c,background=c;
            double best=double.MaxValue,partScore=0,edgeScore=0;
            foreach(Vector dir in (a.Smooth>0?strandNormals:fiberDirections)){
                if(a.Smooth>0){
                    var u=Sample(s,x-dir.X*narrow,y-dir.Y*narrow);var v=Sample(s,x+dir.X*narrow,y+dir.Y*narrow);
                    double error=Math.Abs(u.Y-v.Y)+.6*Math.Abs((u.Y+v.Y)*.5-c.Y);
                    if(error<best){best=error;along=Average(u,v);}
                }
                if(part||trim){
                    double ax=x-dir.X*wide,ay=y-dir.Y*wide,bx=x+dir.X*wide,by=y+dir.Y*wide;
                    double ma=cover(ax,ay),mb=cover(bx,by);
                    var u=Sample(s,ax,ay);var v=Sample(s,bx,by);
                    if(part){
                        double score=Math.Min(ma,mb)*Math.Max(0,c.Y-Math.Max(u.Y,v.Y)-.035)*Fade((.28-Math.Abs(u.Y-v.Y))/.18);
                        if(score>partScore){partScore=score;flanks=Average(u,v);}
                    }
                    if(trim&&Math.Min(ma,mb)<.12){
                        // Only replace an isolated edge strand with agreement from both flanks.
                        double error=Math.Abs(u.R-v.R)+Math.Abs(u.G-v.G)+Math.Abs(u.B-v.B);
                        double score=Fade((.17-error)/.14)*Fade((Math.Abs(c.Y-(u.Y+v.Y)*.5)-.015)/.16);
                        if(score>edgeScore){edgeScore=score;background=Average(u,v);}
                    }
                }
            }
            if(partScore>0){
                // Preserve fine glints and stay on the original side of the
                // highlight. Replacing the whole pixel flattens nearby curls.
                double gleam=Fade((c.Y-.77)/.17)*Fade((.16-Math.Abs(c.R-c.B))/.13);
                c.Mix(flanks,.64*a.Part*m*Fade(partScore/.21)*(1-.76*gleam));
            }
            if(a.Smooth>0){
                double fiber=Fade((Math.Abs(c.Y-along.Y)-.006)/.044);
                c.Mix(along,.53*a.Smooth*m*Fade((.23-best)/.17)*(1-.55*fiber));
            }
            if(trim)c.Mix(background,.66*a.Flyaway*edgeScore*Fade(m/.22)*Fade((.95-m)/.37));
        }

        // A light flyaway on a darker surface has a ridge across the strand and a
        // continuous highlight along it. Require matching flanks at two distances.
        private static bool TrimLightEdge(Strip strip,Frame face,double x,double y,double horizontal,
            Func<double,double,double> cover,double amount,ref ColorSample color)
        {
            if(amount<=0)return false;
            Vector outward=Math.Sign(horizontal)*face.Axis;
            double reach=.28*face.Breadth;
            double inside=cover(x-outward.X*reach,y-outward.Y*reach);
            double nearer=cover(x-outward.X*reach*.86,y-outward.Y*reach*.86);
            double nearSupport=Fade((inside-.46)/.48)*Fade((nearer-.08)/.51);
            // The root of a curved flyaway can lie above or below the scanline.
            Point inward=new Point(x,y)-outward*reach*1.40;
            Vector lateral=face.Down*(.43*reach);
            double straight=cover(inward.X,inward.Y);
            double far=Math.Max(straight,Math.Max(cover(inward.X+lateral.X,inward.Y+lateral.Y),
                cover(inward.X-lateral.X,inward.Y-lateral.Y)));
            double farSupport=Fade((far-.38)/.48);
            amount*=Fade((.16-cover(x+outward.X*reach,y+outward.Y*reach))/.13);
            if(amount<=0||(nearSupport<=0&&farSupport<=0))return false;
            double span=Math.Max(2.2,Math.Min(16,.035*face.Breadth)),best=0;
            ColorSample target=color;
            foreach(Vector n in strandNormals){
                Vector a=n*span,t=new Vector(-a.Y,a.X)*.38;
                var left=Sample(strip,x-a.X,y-a.Y);var right=Sample(strip,x+a.X,y+a.Y);
                double l=Sample(strip,x-.23*a.X,y-.23*a.Y).Y,r=Sample(strip,x+.23*a.X,y+.23*a.Y).Y;
                double shift=l>color.Y&&l>=r?-.23:r>color.Y?.23:0;
                double peak=Math.Max(color.Y,Math.Max(l,r))-Math.Max(left.Y,right.Y);
                if(peak<=.009)continue;
                var near=Average(Sample(strip,x-.72*a.X,y-.72*a.Y),Sample(strip,x+.72*a.X,y+.72*a.Y));
                var donor=Average(left,right);
                double cx=x+shift*a.X,cy=y+shift*a.Y;
                double ridge=Math.Min(Sample(strip,cx-t.X,cy-t.Y).Y,Sample(strip,cx+t.X,cy+t.Y).Y)-donor.Y;
                double mismatch=Math.Max(Math.Abs(left.R-right.R),Math.Max(Math.Abs(left.G-right.G),Math.Abs(left.B-right.B)));
                double flankFit=Fade((.10-mismatch)/.075)*Fade((.054-Math.Abs(near.Y-donor.Y))/.045);
                double strong=Fade((peak-.033)/.060)*Fade((ridge-.024)/.051)*Fade((.09-mismatch)/.065);
                double angular=flankFit*Fade((peak-.009)/.061)*Fade((ridge-.006)/.043)*Math.Max(nearSupport,farSupport*strong);
                // Recovered off-axis shoulders require stronger evidence than a centred strand.
                double separation=Math.Max(Math.Abs(donor.R-color.R),Math.Max(Math.Abs(donor.G-color.G),Math.Abs(donor.B-color.B)));
                angular*=Fade((separation*angular-.008)/.018);
                double centralPeak=color.Y-Math.Max(left.Y,right.Y);
                double centralRidge=shift==0?ridge:Math.Min(Sample(strip,x-t.X,y-t.Y).Y,Sample(strip,x+t.X,y+t.Y).Y)-donor.Y;
                double direct=flankFit*Fade((centralPeak-.009)/.061)*Fade((centralRidge-.006)/.043);
                double distant=Fade((straight-.46)/.48)*Fade((centralPeak-.055)/.085)*Fade((centralRidge-.048)/.055)*Fade((.068-mismatch)/.052);
                double score=Math.Max(angular,direct*Math.Max(nearSupport,distant));
                if(score>best){best=score;target=donor;}
            }
            if(best<=0)return false;
            color.Mix(target,.77*amount*best);return true;
        }

        // A narrow loose curl can cross the soft edge of the hair matte. Require
        // selected hair inboard and open background outboard before fitting a donor.
        private static void TrimOuterStrand(Strip strip,Frame face,double x,double y,double horizontal,
            Func<double,double,double> cover,double amount,ref ColorSample color)
        {
            Vector outward=Math.Sign(horizontal)*face.Axis;
            double reach=.28*face.Breadth;
            if(cover(x+outward.X*reach,y+outward.Y*reach)>.12)return;
            if(Math.Max(cover(x-outward.X*reach,y-outward.Y*reach),
                cover(x-outward.X*reach*.5,y-outward.Y*reach*.5))<.62)return;
            double across=Math.Max(2.2,Math.Min(8,.024*face.Breadth));
            double best=0;
            ColorSample background=color;
            foreach(Vector axis in strandNormals){
                var left=Sample(strip,x-axis.X*across,y-axis.Y*across);
                var right=Sample(strip,x+axis.X*across,y+axis.Y*across);
                var donor=Average(left,right);
                // The sample may land on the light shoulder of a subpixel strand.
                // Find its dark centre within a small fraction of the flank distance.
                double offset=.29*across;
                double l=Sample(strip,x-axis.X*offset,y-axis.Y*offset).Y;
                double r=Sample(strip,x+axis.X*offset,y+axis.Y*offset).Y;
                double shift=l<color.Y&&l<=r?-offset:r<color.Y?offset:0;
                double contrast=Math.Min(left.Y,right.Y)-Math.Min(color.Y,Math.Min(l,r));
                if(contrast<=.014)continue;
                double spacing=.44*across,centreX=x+shift*axis.X,centreY=y+shift*axis.Y;
                var alongA=Sample(strip,centreX-axis.Y*spacing,centreY+axis.X*spacing);
                var alongB=Sample(strip,centreX+axis.Y*spacing,centreY-axis.X*spacing);
                double ridge=donor.Y-Math.Max(alongA.Y,alongB.Y);
                double disagreement=Math.Max(Math.Abs(left.R-right.R),Math.Max(Math.Abs(left.G-right.G),Math.Abs(left.B-right.B)));
                double score=Fade((contrast-.014)/.075)*Fade((ridge-.012)/.064)*Fade((.25-disagreement)/.14);
                if(score>best){best=score;background=donor;}
            }
            if(best>0)color.Mix(background,.88*amount*best);
        }
    }
}
#endif
