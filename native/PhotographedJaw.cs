using System;
using System.Windows;

namespace AIPhotoStudio
{
    // A truncated mesh can sit well inside the photographed cheek. Follow its
    // visible edge only when a distinct, fairly uniform background supports it.
    internal sealed class PhotographedJaw
    {
        private readonly int top,side;
        private readonly double left,scale,breadth;
        private readonly double[] boundary,shift,clearance,innerWidth;
        private readonly Point chin;
        private PhotographedJaw(int top,double left,double scale,int side,double breadth,double[] boundary,double[] shift,double[] clearance,double[] innerWidth,Point chin)
        {
            this.top=top;this.left=left;this.scale=scale;this.side=side;this.breadth=breadth;
            this.boundary=boundary;this.shift=shift;this.clearance=clearance;this.innerWidth=innerWidth;this.chin=chin;
        }
        private static int Difference(byte[] pixels,int x,int y,int width,int[] reference)
        {
            int i=(y*width+x)*4;
            return Math.Max(Math.Abs(pixels[i]-reference[0]),Math.Max(Math.Abs(pixels[i+1]-reference[1]),Math.Abs(pixels[i+2]-reference[2])));
        }
        internal static PhotographedJaw Find(FaceMesh face,byte[] pixels,int width,int height,int left,int top,double scale,int sourceWidth,int sourceHeight)
        {
            if(!face.CroppedCheek)return null;
            int sign=face.CroppedJawSide==0?1:-1;
            int[] indices=sign<0?new[]{234,93,132,58,172,136,150,149,176,148,152}:
                new[]{454,323,361,288,397,365,379,378,400,377,152};
            Point[] points=new Point[indices.Length];
            for(int k=0;k<points.Length;k++){
                Point p=face.Points[indices[k]];
                points[k]=new Point((p.X*sourceWidth-left)*scale,(p.Y*sourceHeight-top)*scale);
                if(k>0&&points[k].Y<=points[k-1].Y)return null;
            }
            int first=Math.Max(1,(int)Math.Ceiling(points[0].Y)),last=Math.Min(height-2,(int)points[points.Length-1].Y);
            if(last-first<18)return null;
            int n=last-first+1;double breadth=face.Box.w*sourceWidth*scale;
            var edge=new double[n];var move=new double[n];var free=new double[n];
            int valid=0,seg=1;
            for(int row=0;row<n;row++){
                int y=first+row;
                while(seg<points.Length-1&&y>points[seg].Y)seg++;
                Point a=points[seg-1],b=points[seg];
                int mesh=(int)Math.Round(a.X+(y-a.Y)*(b.X-a.X)/(b.Y-a.Y));
                edge[row]=mesh;
                int baseX=mesh+sign*(int)Math.Round(.18*breadth);
                int innerX=mesh-sign*(int)Math.Round(.025*breadth);
                if(Math.Min(baseX,innerX)<4||Math.Max(baseX,innerX)>=width-4)continue;
                var plate=new int[3];
                for(int c=0;c<3;c++){
                    int[] samples=new int[13];
                    for(int j=-6;j<=6;j++){int q=Math.Max(0,Math.Min(width-1,baseX+(int)Math.Round(j*.012*breadth)));samples[j+6]=pixels[4*(y*width+q)+c];}
                    Array.Sort(samples);plate[c]=samples[6];
                }
                int contrast=Difference(pixels,innerX,y,width,plate);
                if(contrast<45)continue;
                int band=Math.Max(12,Math.Min(34,(int)(.30*contrast)));
                int stop=mesh+sign*(int)Math.Round(.155*breadth);
                int x=innerX;
                while(sign*(stop-x)>0&&Difference(pixels,x,y,width,plate)>band)x+=sign;
                if(sign*(stop-x)<=0)continue;
                // A metal crossing often has a much brighter, less red core than
                // its adjacent skin. Suppress displacement all the way through the join.
                int inside=x-2*sign,reference=(y*width+innerX)*4,seed=(y*width+inside)*4;
                if(inside<0||inside>=width)continue;
                int coreContrast=pixels[seed+2]-pixels[seed],skinContrast=pixels[reference+2]-pixels[reference];
                if(Math.Abs(coreContrast-skinContrast)>.60*contrast+8)continue;
                edge[row]=x-.5*sign;
                int open=0,reach=(int)Math.Ceiling(.105*breadth);
                for(int j=1;j<=reach;j++){
                    int front=x+j*sign;
                    if(front<1||front>=width-1||Difference(pixels,front,y,width,plate)>band)break;
                    open=j;
                }
                free[row]=open;
                double t=(double)row/(n-1);
                double envelope=PortraitRegion.Ease(t/.42)*PortraitRegion.Ease((1-t)/.32);
                move[row]=Math.Min(.027*breadth*envelope,Math.Max(0,(open-2)*.32));
                valid++;
            }
            if(valid<.50*n)return null;
            // Bound the change in displacement along the jaw, including both sides
            // of every ambiguous contact. This prevents a sharp reversal by the lip.
            for(int i=1;i<n;i++)move[i]=Math.Min(move[i],move[i-1]+.10);
            for(int i=n-2;i>=0;i--)move[i]=Math.Min(move[i],move[i+1]+.10);
            double[] soft=new double[n];
            for(int i=0;i<n;i++){
                double total=0,sum=0;int r=Math.Max(2,(int)Math.Ceiling(.021*breadth));
                for(int j=Math.Max(0,i-r);j<=Math.Min(n-1,i+r);j++){
                    int weight=r+1-Math.Abs(i-j);sum+=weight*move[j];total+=weight;
                }
                soft[i]=Math.Min(move[i],sum/total);
            }
            // The photographed silhouette may be close to the lip on a turned face.
            // Limit its interior reach to the observed lip envelope, including the
            // sampling footprint around the corner. A neck or chin control is separate.
            var lip=new Point[FaceMesh.Lips.Length];
            for(int j=0;j<lip.Length;j++){
                Point point=face.Points[FaceMesh.Lips[j]];
                lip[j]=new Point((point.X*sourceWidth-left)*scale,(point.Y*sourceHeight-top)*scale);
            }
            var interior=new double[n];
            for(int row=0;row<n;row++){
                double limit=.115*breadth;
                for(int j=0;j<lip.Length;j++){
                    Point a=lip[j],b=lip[(j+1)%lip.Length];
                    if(a.Y>b.Y){Point swap=a;a=b;b=swap;}
                    double pad=.019*breadth,lo=Math.Max(a.Y,first+row-pad),hi=Math.Min(b.Y,first+row+pad);
                    if(hi<lo)continue;
                    double extent=Math.Max(.001,b.Y-a.Y);
                    double x0=a.X+(b.X-a.X)*(lo-a.Y)/extent,x1=a.X+(b.X-a.X)*(hi-a.Y)/extent;
                    double distance=Math.Min(sign*(edge[row]-x0),sign*(edge[row]-x1));
                    limit=Math.Min(limit,Math.Max(0,distance-.017*breadth));
                }
                interior[row]=limit;
            }
            // Extend a nearby lip constraint gradually through adjacent rows.
            for(int i=1;i<n;i++)interior[i]=Math.Min(interior[i],interior[i-1]+.6);
            for(int i=n-2;i>=0;i--)interior[i]=Math.Min(interior[i],interior[i+1]+.6);
            return new PhotographedJaw(first,left,scale,sign,breadth,edge,soft,free,interior,points[points.Length-1]);
        }
        internal double Offset(int x,int y,int sourceTop,double amount)
        {
            double row=(y-sourceTop+.5)*scale-.5-top;
            if(row<0||row>=shift.Length-1)return 0;
            int i=(int)row;double f=row-i;
            double movement=(1-f)*shift[i]+f*shift[i+1];
            if(movement<=0)return 0;
            double edge=(1-f)*boundary[i]+f*boundary[i+1];
            double d=side*((x-left+.5)*scale-.5-edge);
            // Interior skin moves with the line while free background fades back
            // to its source before the next photographed object.
            double inner=(1-f)*innerWidth[i]+f*innerWidth[i+1];
            if(d<0&&-d>=inner)return 0;
            double weight=d<0?PortraitRegion.Ease((d+inner)/Math.Max(1,.70*inner)):
                PortraitRegion.Ease(1-d/Math.Max(1,(1-f)*clearance[i]+f*clearance[i+1]));
            double cx=(x-left+.5)*scale-.5-chin.X,cy=row+top-chin.Y;
            double chinWeight=PortraitRegion.Ease((Math.Sqrt(cx*cx+cy*cy)-.032*breadth)/(.048*breadth));
            return side*amount*movement*weight*chinWeight/scale;
        }
    }
}
