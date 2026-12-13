#if !STABLE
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
        // Perforated sheet music stands have several rows of horizontally elongated
        // holes in a continuous, similarly coloured backing. A single seam or a
        // shirt check is insufficient evidence of a foreground panel.
        private sealed class PerforatedPanel
        {
            private struct Dot { internal double X,Y,Aspect; internal int R,G,B; }
            private struct Band { internal double Left,Right,Slope,Top,Bottom; }
            private readonly List<Band> bands=new List<Band>();
            private double scale,originX,originY,openTop,openBottom;
            private double leftSlope,leftStart,rightSlope,rightStart;
            internal bool HasOpening { get { return openBottom>openTop; } }
            private static double Average(byte[] gray,int w,int x,int y,int span)
            {
                int sum=0;
                for(int j=-span;j<=span;j++)sum+=gray[y*w+x+j];
                return (double)sum/(2*span+1);
            }
            internal static PerforatedPanel Detect(BitmapSource image,V shoulder,V hip,double breadth)
            {
                double height=hip.Y-shoulder.Y;
                if(breadth<42||height<.6*breadth||height>3*breadth||Math.Abs(hip.X-shoulder.X)>.6*breadth)return null;
                int left=Math.Max(0,(int)Math.Round(shoulder.X-1.9*breadth)),right=Math.Min(image.PixelWidth,(int)Math.Round(shoulder.X+1.9*breadth));
                int top=Math.Max(0,(int)Math.Round(shoulder.Y+.10*height)),bottom=Math.Min(image.PixelHeight,(int)Math.Round(hip.Y+.13*height));
                if(right-left<12||bottom-top<12)return null;
                double scale=152/breadth;
                var small=new TransformedBitmap(new CroppedBitmap(image,new Int32Rect(left,top,right-left,bottom-top)),new ScaleTransform(scale,scale));
                var rgb=new FormatConvertedBitmap(small,PixelFormats.Bgra32,null,0);
                int w=rgb.PixelWidth,h=rgb.PixelHeight;
                if(w<24||h<16)return null;
                var pixels=new byte[w*h*4];rgb.CopyPixels(pixels,w*4,0);
                var gray=new byte[w*h];var marked=new bool[w*h];
                for(int i=0;i<gray.Length;i++)gray[i]=(byte)((pixels[4*i]+5*pixels[4*i+1]+2*pixels[4*i+2])/8);
                for(int y=5;y<h-5;y++)for(int x=0;x<w;x++){
                    int i=y*w+x,back=Math.Max(gray[i-5*w],gray[i+5*w]);
                    marked[i]=back<104&&gray[i]>back+20;
                }
                var dots=new List<Dot>();var queue=new int[w*h];
                for(int seed=0;seed<marked.Length;seed++){
                    if(!marked[seed])continue;
                    int head=0,n=1,x0=w,x1=0,y0=h,y1=0,sx=0,sy=0;
                    marked[seed]=false;queue[0]=seed;
                    while(head<n){
                        int i=queue[head++],x=i%w,y=i/w;
                        sx+=x;sy+=y;x0=Math.Min(x0,x);x1=Math.Max(x1,x);y0=Math.Min(y0,y);y1=Math.Max(y1,y);
                        for(int yy=y-1;yy<=y+1;yy++)for(int xx=Math.Max(0,x-1);xx<=Math.Min(w-1,x+1);xx++){
                            int j=yy*w+xx;
                            if(marked[j]){marked[j]=false;queue[n++]=j;}
                        }
                    }
                    int dx=x1-x0+1,dy=y1-y0+1;double aspect=(double)dx/dy;
                    if(dx<3||dx>17||dy>8||aspect<1.35||aspect>7.5||n<.41*dx*dy)continue;
                    var d=new Dot{X=(double)sx/n,Y=(double)sy/n,Aspect=aspect};
                    int k=4*((int)Math.Round(d.Y)*w+(int)Math.Round(d.X)),step=20*w;
                    d.B=(pixels[k-step]+pixels[k+step])/2;d.G=(pixels[k-step+1]+pixels[k+step+1])/2;d.R=(pixels[k-step+2]+pixels[k+step+2])/2;
                    dots.Add(d);
                }
                if(dots.Count<10)return null;
                var panel=new PerforatedPanel{scale=scale,originX=left,originY=top};
                var used=new bool[dots.Count];
                for(int i=0;i<dots.Count;i++){
                    if(used[i])continue;
                    var group=new List<Dot>{dots[i]};used[i]=true;
                    for(int k=0;k<group.Count;k++)for(int j=0;j<dots.Count;j++){
                        if(used[j])continue;
                        var a=group[k];var b=dots[j];
                        if(Math.Abs(a.X-b.X)>=31||Math.Abs(a.Y-b.Y)>=13||
                           Math.Max(Math.Abs(a.R-b.R),Math.Max(Math.Abs(a.G-b.G),Math.Abs(a.B-b.B)))>21)continue;
                        used[j]=true;group.Add(b);
                    }
                    if(group.Count<10)continue;
                    double lo=group.Min(d=>d.X),hi=group.Max(d=>d.X);
                    if(hi-lo<85||group.Select(d=>d.Aspect).OrderBy(v=>v).ElementAt(group.Count/2)<1.7)continue;
                    double mx=group.Average(d=>d.X),my=group.Average(d=>d.Y);
                    double slope=group.Sum(d=>(d.X-mx)*(d.Y-my))/group.Sum(d=>(d.X-mx)*(d.X-mx));
                    double upper=group.Min(d=>d.Y-slope*d.X),lower=group.Max(d=>d.Y-slope*d.X);
                    if(Math.Abs(slope)>.55||lower-upper>45)continue;
                    panel.bands.Add(new Band{Left=lo-40,Right=hi+65,Slope=slope,Top=upper-29,Bottom=lower+27});
                }
                if(panel.bands.Count==0)return null;
                panel.FindOpening(gray,w,h,(shoulder.X-left)*scale,height*scale);
                return panel;
            }
            private void FindOpening(byte[] gray,int w,int h,double center,double height)
            {
                // Follow the two edges of a broad dark inner shirt above the panel.
                // Demand repeated bilateral contrast before enabling a clothing edit.
                var traces=new List<V[]>();int first=Math.Max(5,(int)center-94),last=Math.Min(w-6,(int)center+55);
                for(int y=2;y<Math.Min(h-3,.46*height);y+=5){
                    double best=0;int left=0,right=0;
                    for(int x=first;x<last;x++){
                        if(Average(gray,w,x,y,2)>46||Average(gray,w,x-4,y,1)-Average(gray,w,x+2,y,1)<27)continue;
                        for(int e=x+37;e<=Math.Min(last,x+103);e++){
                            double r=Average(gray,w,e+3,y,1)-Average(gray,w,e-2,y,1);
                            if(r<27)continue;
                            double max=0,min=255;
                            for(int t=x+4;t<e-3;t+=4){double v=Average(gray,w,t,y,1);max=Math.Max(max,v);min=Math.Min(min,v);}
                            if(max>48||max-min>24)continue;
                            double score=Math.Min(60,r)+Math.Min(60,Average(gray,w,x-4,y,1)-Average(gray,w,x+2,y,1))-.20*Math.Abs((x+e)*.5-center);
                            if(score>best){best=score;left=x;right=e;}
                        }
                    }
                    if(best>0)traces.Add(new[]{new V(y,left),new V(y,right)});
                }
                if(traces.Count<7)return;
                double top=traces.First()[0].X,bottom=traces.Last()[0].X;
                if(bottom-top<.23*height)return;
                double[] slopes=new double[2],starts=new double[2];
                for(int side=0;side<2;side++){
                    double x=traces.Average(t=>t[side].X),v=traces.Average(t=>t[side].Y);
                    double slope=traces.Sum(t=>(t[side].X-x)*(t[side].Y-v))/traces.Sum(t=>(t[side].X-x)*(t[side].X-x));
                    double start=v-slope*x;
                    if(Math.Abs(slope)>.60||traces.Count(t=>Math.Abs(t[side].Y-start-slope*t[side].X)>4)>traces.Count/4)return;
                    slopes[side]=slope;starts[side]=start;
                }
                // Below the lapel notch the edges belong to the torso. Above it,
                // microphones, raised hands and collars can cross the same trace.
                leftSlope=slopes[0];rightSlope=slopes[1];leftStart=starts[0];rightStart=starts[1];openTop=Math.Max(top,.12*height);openBottom=bottom;
            }
            internal double Opening(V p,out double direction)
            {
                direction=0;if(!HasOpening)return 0;
                double y=(p.Y-originY)*scale;
                if(y<=openTop||y>=openBottom)return 0;
                double x=(p.X-originX)*scale,l=leftStart+y*leftSlope,r=rightStart+y*rightSlope;
                direction=x<(l+r)*.5?-1:1;
                double dx=Math.Abs(x-(direction<0?l:r));
                return Smooth(1-dx/27)*Smooth((y-openTop)/18)*Smooth((openBottom-y)/14);
            }
            internal V Adjust(V q,V shift,double strength)
            {
                double dir,op=Opening(q,out dir);
                if(op>0)shift=shift*(1-op)+new V(dir*6/scale*strength*op,0);
                if(shift.X==0&&shift.Y==0)return shift;
                double x=(q.X-originX)*scale,y=(q.Y-originY)*scale,weight=1;
                foreach(var b in bands){
                    double dy=y-x*b.Slope;
                    double d=Math.Max(Math.Max(b.Left-x,x-b.Right),Math.Max(b.Top-dy,dy-b.Bottom));
                    weight=Math.Min(weight,Smooth(d/16));
                }
                return shift*weight;
            }
        }
    }
}
#endif
