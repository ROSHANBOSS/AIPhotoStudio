using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class BodyEdits
    {
        // A person mask has one label for sleeve, shirt and undershirt. Look for a
        // continuous opening in the actual clothes before moving its two visible edges.
        private sealed class LayeredWaist
        {
            private const int Samples = 145;
            private const int Rows = 31;
            private struct Opening
            {
                internal double T, Left, Right, Score;
            }
            private sealed class Fit
            {
                internal double Left, Right, LeftSlope, RightSlope, Start, End, Evidence;
            }
            private readonly V shoulder, spine;
            private readonly double breadth, wristY;
            private readonly Fit panel;
            private readonly Fit[] gaps;
            private readonly HandGuard[] hands;

            private LayeredWaist(V shoulder,V spine,double breadth,double wristY,Fit panel,Fit[] gaps,HandGuard[] hands)
            {
                this.shoulder=shoulder; this.spine=spine; this.breadth=breadth;
                this.wristY=wristY; this.panel=panel; this.gaps=gaps; this.hands=hands;
            }

            private sealed class FabricSample
            {
                internal readonly int X, Y, Width, Height;
                internal readonly double ScaleX, ScaleY;
                private readonly byte[] pixels;
                internal FabricSample(BitmapSource source,V shoulder,V spine,double breadth)
                {
                    X=Math.Max(0,(int)Math.Floor(Math.Min(shoulder.X,shoulder.X+spine.X)-1.45*breadth));
                    Y=Math.Max(0,(int)Math.Floor(shoulder.Y+.10*spine.Y));
                    int right=Math.Min(source.PixelWidth,(int)Math.Ceiling(Math.Max(shoulder.X,shoulder.X+spine.X)+1.45*breadth));
                    int bottom=Math.Min(source.PixelHeight,(int)Math.Ceiling(shoulder.Y+.92*spine.Y));
                    var crop=new CroppedBitmap(source,new Int32Rect(X,Y,Math.Max(1,right-X),Math.Max(1,bottom-Y)));
                    double scale=Math.Min(1,160/breadth);
                    BitmapSource small=scale<1 ? (BitmapSource)new TransformedBitmap(crop,new ScaleTransform(scale,scale)) : crop;
                    var color=new FormatConvertedBitmap(small,PixelFormats.Bgra32,null,0);
                    Width=color.PixelWidth; Height=color.PixelHeight;
                    ScaleX=(double)Width/crop.PixelWidth; ScaleY=(double)Height/crop.PixelHeight;
                    pixels=new byte[Width*Height*4];
                    color.CopyPixels(pixels,Width*4,0);
                }

                internal double[] Mean(double x,double y)
                {
                    int col=(int)Math.Round((x-X)*ScaleX),row=(int)Math.Round((y-Y)*ScaleY);
                    double[] values=new double[5]; int count=0;
                    for(int j=Math.Max(0,row-2);j<=Math.Min(Height-1,row+2);j++)
                        for(int i=Math.Max(0,col-1);i<=Math.Min(Width-1,col+1);i++)
                        {
                            int k=(j*Width+i)*4;
                            int a=pixels[k],b=pixels[k+1],c=pixels[k+2];
                            int high=Math.Max(a,Math.Max(b,c));
                            values[0]+=high-Math.Min(a,Math.Min(b,c)); values[1]+=high;
                            values[2]+=a; values[3]+=b; values[4]+=c; count++;
                        }
                    if(count==0)return null;
                    for(int i=0;i<values.Length;i++)values[i]/=255*count;
                    return values;
                }
            }

            // Finger tips and the exposed wrist may sit above the pose-model wrist
            // when a hand is tucked into a pocket. Protect photographed skin near
            // the observed hands, including a donor margin and a soft transition.
            private sealed class HandGuard
            {
                private const int Size=51;
                private readonly double[,] weights=new double[Size,Size];
                private readonly double left,top,step;
                internal HandGuard(FabricSample image,V wrist,double breadth)
                {
                    step=breadth*.020;left=wrist.X-breadth*.50;top=wrist.Y-breadth*.56;
                    for(int y=0;y<Size;y++)for(int x=0;x<Size;x++)weights[y,x]=1;
                    var skin=new bool[Size,Size];
                    for(int y=7;y<=35;y++)for(int x=7;x<=43;x++)
                    {
                        double[] pixel=image.Mean(left+x*step,top+y*step);
                        if(pixel==null)continue;
                        double red=pixel[4],rg=red-pixel[3],gb=pixel[3]-pixel[2];
                        skin[y,x]=red>=.17&&rg>=.05&&rg<=.36&&gb>=.018&&gb<=.28&&rg<=2.8*gb+.04;
                    }
                    for(int y=7;y<=35;y++)for(int x=7;x<=43;x++)
                    {
                        if(!skin[y,x])continue;
                        // Sunlit checks can have the same hue as a fingertip. Away
                        // from the wrist require a patch of skin, not a lone check.
                        if((x-25)*(x-25)+(y-28)*(y-28)>121)
                        {
                            int support=0;
                            for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++)
                                if(skin[y+dy,x+dx])support++;
                            if(support<5)continue;
                        }
                        for(int dy=-7;dy<=7;dy++)for(int dx=-7;dx<=7;dx++)
                        {
                            double fall=Smooth((Math.Sqrt(dx*dx+dy*dy)-2.7)/4.2);
                            weights[y+dy,x+dx]=Math.Min(weights[y+dy,x+dx],fall);
                        }
                    }
                }

                internal double At(V q)
                {
                    double x=(q.X-left)/step,y=(q.Y-top)/step;
                    if(x<0||y<0||x>=Size-1||y>=Size-1)return 1;
                    int i=(int)x,j=(int)y;double u=x-i,v=y-j;
                    return (1-v)*((1-u)*weights[j,i]+u*weights[j,i+1])+
                        v*((1-u)*weights[j+1,i]+u*weights[j+1,i+1]);
                }
            }

            internal static LayeredWaist Detect(BitmapSource source,BodyGeometry pose,V[] points)
            {
                if(!pose.HandsBesideWaist())return null;
                V shoulder=(points[11]+points[12])*.5,hip=(points[23]+points[24])*.5,spine=hip-shoulder;
                double breadth=Math.Abs(points[11].X-points[12].X);
                if(breadth<22||spine.Y<30||Math.Abs(spine.X)>.32*spine.Y)return null;
                var samples=new FabricSample(source,shoulder,spine,breadth);
                var openings=new[]{new List<Opening>(),new List<Opening>()};
                var gapRows=new[]{new List<Opening>(),new List<Opening>()};
                for(int row=0;row<Rows;row++)
                {
                    double t=.18+.65*row/(Rows-1); V centre=shoulder+spine*t;
                    var profiles=new[]{new double[Samples],new double[Samples]};
                    for(int i=0;i<Samples;i++)
                    {
                        var color=samples.Mean(centre.X+(i-72)*breadth/160,centre.Y);
                        if(color==null)return null;
                        for(int band=0;band<2;band++)profiles[band][i]=color[band];
                    }
                    for(int band=0;band<2;band++)FindOpenings(profiles[band],band,t,openings[band]);
                    for(int side=0;side<2;side++)
                    {
                        int joint=(points[11].X<points[12].X)==(side==0)?11:12;
                        V elbow=points[joint+2],wrist=points[joint+4];
                        if(centre.Y>wrist.Y-.12*breadth)continue;
                        V a=centre.Y<elbow.Y?points[joint]:elbow, b=centre.Y<elbow.Y?elbow:wrist;
                        double u=(centre.Y-a.Y)/Math.Max(1,b.Y-a.Y);
                        double armX=a.X+(b.X-a.X)*Math.Max(0,Math.Min(1,u));
                        FindGap(samples,centre,breadth,armX,side==0?-1:1,t,gapRows[side]);
                    }
                }
                var panel=openings.Select(o=>FitEdges(o,10,.22,.07,0)).Where(f=>f!=null).OrderByDescending(f=>f.Evidence).FirstOrDefault();
                if(panel==null)return null;
                var gaps=gapRows.Select(o=>FitEdges(o,4,.055,.026,4)).ToArray();
                var hands=new[]{new HandGuard(samples,points[15],breadth),new HandGuard(samples,points[16],breadth)};
                return new LayeredWaist(shoulder,spine,breadth,Math.Min(points[15].Y,points[16].Y),panel,gaps,hands);
            }

            private static void FindOpenings(double[] profile,int band,double t,List<Opening> output)
            {
                double threshold=band==0?.13:.19;
                for(int i=0;i<Samples;)
                {
                    if(profile[i]>=threshold){i++;continue;}
                    int start=i;
                    while(i<Samples&&profile[i]<threshold)i++;
                    if(start<4||i>Samples-4||i-start<8||i-start>114||Math.Abs((start+i)*.5-72)>49)continue;
                    double left=0,right=0,inside=0;
                    int nl=Math.Min(start,14),nr=Math.Min(Samples-i,14);
                    for(int j=1;j<=nl;j++)left+=profile[start-j];
                    for(int j=0;j<nr;j++)right+=profile[i+j];
                    for(int j=start;j<i;j++)inside+=profile[j];
                    double separation=Math.Min(left/nl,right/nr)-inside/(i-start);
                    if(separation<(band==0?.075:.09))continue;
                    output.Add(new Opening{T=t,Left=(start-72)/160.0,Right=(i-1-72)/160.0,
                        Score=separation*Math.Sqrt(Math.Min(43,i-start)/43.0)});
                }
            }

            private static double Difference(double[] a,double[] b)
            {
                return Math.Max(Math.Abs(a[2]-b[2]),Math.Max(Math.Abs(a[3]-b[3]),Math.Abs(a[4]-b[4])));
            }

            // Narrow slots of visible background can disappear at the resolution of the
            // person mask. Require the exterior colour to repeat between two fabric edges.
            private static void FindGap(FabricSample samples,V centre,double breadth,double armX,int side,double t,List<Opening> output)
            {
                var exterior=samples.Mean(armX+side*.32*breadth,centre.Y);
                if(exterior==null)return;
                int first=-1;
                for(int i=0;i<=48;i++)
                {
                    double x=armX-side*breadth*(.055+i*.006);
                    var color=samples.Mean(x,centre.Y);
                    if(color==null)return;
                    bool match=i<48 && Difference(color,exterior)<.14;
                    if(match){if(first<0)first=i;continue;}
                    if(first>=2 && i-first>=2)
                    {
                        double outer=armX-side*breadth*(.055+first*.006);
                        var sleeve=samples.Mean(outer+side*.026*breadth,centre.Y);
                        var shirt=samples.Mean(x-side*.026*breadth,centre.Y);
                        if(sleeve!=null&&shirt!=null&&Math.Min(Difference(sleeve,exterior),Difference(shirt,exterior))>.17)
                            output.Add(new Opening{T=t,Left=(Math.Min(outer,x)-centre.X)/breadth,
                                Right=(Math.Max(outer,x)-centre.X)/breadth,Score=.2});
                    }
                    first=-1;
                }
            }

            // Pair both edges and count distinct cross-sections. A single check, button or
            // pocket cannot win by supplying many matches on the same scanline.
            private static Fit FitEdges(List<Opening> rows,int required,double span,double tolerance,int minimumRun)
            {
                Fit best=null;
                for(int i=0;i<rows.Count;i++)for(int j=i+1;j<rows.Count;j++)
                {
                    Opening a=rows[i],b=rows[j]; double dt=b.T-a.T;
                    if(dt<span)continue;
                    double dl=(b.Left-a.Left)/dt,dr=(b.Right-a.Right)/dt;
                    if(Math.Max(Math.Abs(dl),Math.Abs(dr))>1.15)continue;
                    double left=a.Left-dl*a.T,right=a.Right-dr*a.T;
                    double total=0,start=1,end=0,lastT=-1,top=0;int count=0,run=0,longest=0;
                    foreach(Opening s in rows)
                    {
                        double error=Math.Max(Math.Abs(s.Left-(left+dl*s.T)),Math.Abs(s.Right-(right+dr*s.T)));
                        if(error>=tolerance)continue;
                        double score=(1-Math.Pow(error/tolerance,2))*Math.Min(s.Score,.28);
                        if(s.T!=lastT)
                        {
                            run=s.T-lastT<.024?run+1:1;longest=Math.Max(longest,run);
                            total+=top;top=0;count++;lastT=s.T;
                        }
                        top=Math.Max(score,top); start=Math.Min(start,s.T); end=Math.Max(end,s.T);
                    }
                    total+=top;
                    if(count>=required && longest>=minimumRun && end-start>=span && (best==null||total>best.Evidence))
                        best=new Fit{Left=left,Right=right,LeftSlope=dl,RightSlope=dr,Start=start,End=end,Evidence=total};
                }
                return best;
            }

            internal V Adjust(V q,V ordinary,double strength)
            {
                double t=(q.Y-shoulder.Y)/spine.Y, cx=shoulder.X+spine.X*t, x=(q.X-cx)/breadth;
                double hand=Smooth((wristY-q.Y-.09*breadth)/(.22*breadth))*hands[0].At(q)*hands[1].At(q);
                ordinary=ordinary*hand;
                double vertical=hand*Smooth((t-.18)/.24)*Smooth((.87-t)/.19);
                if(vertical<=0)return ordinary;
                ordinary=ordinary*(1-.34*vertical);
                double left=panel.Left+panel.LeftSlope*t,right=panel.Right+panel.RightSlope*t;
                double width=right-left,mid=(right+left)*.5,local=x-mid;
                if(width>.035)
                {
                    double distance=Math.Abs(local);
                    double blend=vertical*Smooth((t-panel.Start+.06)/.10)*Smooth((panel.End+.06-t)/.10)*
                        Smooth((.19+width*.5-distance)/.17);
                    // Keep the centre of the undershirt planted. Limit narrower openings
                    // by their actual width so the two panels never meet each other.
                    double move=Math.Sign(local)*Math.Min(.054,.21*width)*breadth*strength*
                        Smooth((distance-.06*width)/(.33*width));
                    ordinary=ordinary*(1-blend)+new V(move*blend,0);
                }
                int side=x<0?0:1,sign=side==0?-1:1;
                Fit gap=gaps[side];
                if(gap==null)return ordinary;
                double lo=gap.Left+gap.LeftSlope*t,hi=gap.Right+gap.RightSlope*t;
                double edge=sign<0?hi:lo,inside=(edge-x)*sign;
                double span=Math.Max(.009,hi-lo);
                double near=Smooth((.27-inside)/.18)*Smooth((inside+.35)/.1);
                double strip=Smooth((inside+.86*span)/Math.Max(.025,span));
                double amount=hand*Smooth((t-gap.Start+.055)/.055)*Smooth((gap.End+.055-t)/.055);
                double reach=Math.Min(.043,span*.69)*breadth;
                return ordinary*(1-amount*near)+new V(sign*strength*reach*amount*near*strip,0);
            }
        }
    }
}
