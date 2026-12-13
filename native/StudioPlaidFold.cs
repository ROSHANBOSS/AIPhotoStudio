using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class StudioFinish
    {
        // Compare the illumination across a fold at two scales. A weighted box
        // average discounts the edge of the brush and folds outside the selection.
        private sealed class ClothLightField
        {
            private readonly double[] sum,weight;
            private readonly int width,height,stride;
            internal ClothLightField(ushort[] pixels,int width,int height,int top,Func<int,int,double> coverage,CancellationToken cancel)
            {
                this.width=width;this.height=height;stride=width+1;
                sum=new double[stride*(height+1)];weight=new double[sum.Length];
                for(int y=0;y<height;y++){
                    cancel.ThrowIfCancellationRequested();
                    double lightRow=0,weightRow=0;
                    for(int x=0;x<width;x++){
                        int i=(y*width+x)*4,k=(y+1)*stride+x+1;
                        double mask=coverage(x,y+top)*pixels[i+3]/65535d;
                        lightRow+=mask*Lum(pixels,i);weightRow+=mask;
                        sum[k]=sum[k-stride]+lightRow;
                        weight[k]=weight[k-stride]+weightRow;
                    }
                }
            }
            internal double Mean(int x,int y,int radius,double fallback)
            {
                int left=Math.Max(0,x-radius),right=Math.Min(width,x+radius+1);
                int top=Math.Max(0,y-radius)*stride,bottom=Math.Min(height,y+radius+1)*stride;
                double mass=weight[bottom+right]-weight[bottom+left]-weight[top+right]+weight[top+left];
                if(mass<1)return fallback;
                return (sum[bottom+right]-sum[bottom+left]-sum[top+right]+sum[top+left])/mass;
            }
        }

        // A soft fabric mask can extend beyond a sleeve. Do not borrow the
        // illumination of much more colourful cloth for neutral background.
        private static double ChromaEdgeWeight(ushort[] data,int w,int h,int x,int y,int radius)
        {
            int here=(y*w+x)*4;
            int range=Math.Max(data[here],Math.Max(data[here+1],data[here+2]))-
                      Math.Min(data[here],Math.Min(data[here+1],data[here+2]));
            int largest=range;
            for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){
                if(dx==0&&dy==0)continue;
                int sx=x+dx*radius,sy=y+dy*radius;
                if(sx<0||sx>=w||sy<0||sy>=h)continue;
                int i=(sy*w+sx)*4;
                if(data[i+3]==0)continue;
                int chroma=Math.Max(data[i],Math.Max(data[i+1],data[i+2]))-
                           Math.Min(data[i],Math.Min(data[i+1],data[i+2]));
                largest=Math.Max(largest,chroma);
            }
            double t=Math.Max(0,Math.Min(1,((largest-range)/65535.0-.265)/.14));
            // A dark dyed yarn can have a small absolute range while still
            // being strongly saturated. Keep those threads in the correction.
            double peak=Math.Max(data[here],Math.Max(data[here+1],data[here+2]));
            double neutral=Math.Max(0,Math.Min(1,(.72-range/(peak+1285))/.15));
            return 1-t*t*(3-2*t)*neutral;
        }

        internal static BitmapSource RelievePlaidFold(BitmapSource source,double strength,Func<int,int,double> coverage,int shortEdge,CancellationToken cancel,bool fineChecks=false)
        {
            var src=source.Format==PixelFormats.Rgba64?source:new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);
            int w=src.PixelWidth,h=src.PixelHeight,row=w*4,wide=WeaveRadius(shortEdge),narrow=Math.Max(2,wide/5);
            var result=new WriteableBitmap(src);
            int rows=Math.Max(12,Math.Min(128,524288/Math.Max(1,w)));
            for(int start=0;start<h;start+=rows){
                cancel.ThrowIfCancellationRequested();
                int n=Math.Min(rows,h-start),top=Math.Max(0,start-wide),bottom=Math.Min(h,start+n+wide);
                var srcPixels=new ushort[(bottom-top)*row];var dest=new ushort[n*row];
                src.CopyPixels(new Int32Rect(0,top,w,bottom-top),srcPixels,row*2,0);
                Array.Copy(srcPixels,(start-top)*row,dest,0,dest.Length);
                var field=new ClothLightField(srcPixels,w,bottom-top,top,coverage,cancel);
                for(int dy=0;dy<n;dy++){
                    cancel.ThrowIfCancellationRequested();
                    for(int x=0;x<w;x++){
                        int i=(dy*w+x)*4;
                        if(dest[i+3]==0)continue;
                        double mask=coverage(x,start+dy);
                        if(mask<=0)continue;
                        int y=start+dy-top;double light=Lum(dest,i);
                        double inner=field.Mean(x,y,narrow,light),outer=field.Mean(x,y,wide,inner);
                        double valley=Math.Max(0,outer-inner-.002);
                        if(fineChecks){
                            // Lift the fabric illumination, without multiplying contrast at
                            // each crossing of dark and light threads.
                            if(valley<=0)continue;
                            double edge=ChromaEdgeWeight(srcPixels,w,bottom-top,x,y,wide);
                            double lift=valley/Math.Sqrt(1+valley*valley*65)*strength*.015*mask*edge;
                            double headroom=1-Math.Max(dest[i],Math.Max(dest[i+1],dest[i+2]))/65535d;
                            int offset=Code(Math.Min(lift,headroom)*65535);
                            for(int c=0;c<3;c++)dest[i+c]=(ushort)(dest[i+c]+offset);
                            continue;
                        }
                        // A common RGB gain preserves the hue of red yarn and black crossings.
                        double gain=Math.Min(.90,valley/(.045+inner))*strength*.019*mask;
                        int peak=Math.Max(dest[i],Math.Max(dest[i+1],dest[i+2]));
                        gain=Math.Min(gain,65535d/Math.Max(1,peak)-1);
                        for(int c=0;c<3;c++)dest[i+c]=Code(dest[i+c]*(1+gain));
                    }
                }
                result.WritePixels(new Int32Rect(0,start,w,n),dest,row*2,0);
            }
            result.Freeze();return result;
        }
    }
}
