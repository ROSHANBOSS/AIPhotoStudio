using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class StudioFinish
    {
        internal static int WeaveRadius(int shortEdge)
        {
            return Math.Max(4,Math.Min(50,(int)Math.Round(shortEdge*.019)));
        }
        private struct ClothSample
        {
            internal double light,red,blue;
            internal ClothSample(ushort[] data,int i)
            {
                light=Lum(data,i);
                red=(data[i]-data[i+1])/65535.0/(.12+light);
                blue=(data[i+2]-data[i+1])/65535.0/(.12+light);
            }
            internal double Shoulder(ClothSample center)
            {
                double distance=Math.Abs(red-center.red)+Math.Abs(blue-center.blue);
                return (light-center.light)*(1-ImagingRecipe.Ramp(.18,.50,distance));
            }
        }
        private static readonly int[,] WeaveAxes={{1,0},{0,1},{1,1},{1,-1}};
        internal static BitmapSource RelieveWeaveFold(BitmapSource source,double strength,Func<int,int,double> coverage,int shortEdge,CancellationToken cancel)
        {
            var src=source.Format==PixelFormats.Rgba64?source:new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);
            int width=src.PixelWidth,height=src.PixelHeight,row=4*width,radius=WeaveRadius(shortEdge);
            int rows=Math.Max(6,Math.Min(72,1048576/(row*2)));
            var result=new WriteableBitmap(src);
            var options=new ParallelOptions{CancellationToken=cancel,MaxDegreeOfParallelism=Math.Min(6,Environment.ProcessorCount)};
            for(int start=0;start<height;start+=rows)
            {
                cancel.ThrowIfCancellationRequested();
                int count=Math.Min(rows,height-start),top=Math.Max(0,start-radius-2),bottom=Math.Min(height,start+count+radius+2);
                var data=new ushort[(bottom-top)*row];var output=new ushort[count*row];
                src.CopyPixels(new Int32Rect(0,top,width,bottom-top),data,row*2,0);
                Array.Copy(data,(start-top)*row,output,0,output.Length);
                // Average the illumination before comparing the fold and its flanks.
                // The additive correction leaves the source's individual threads in place.
                var smooth=new ClothSample[(bottom-top)*width];
                var selected=new byte[smooth.Length];
                Parallel.For(0,bottom-top,options,y=>{
                    var mean=new ushort[4];
                    for(int x=0;x<width;x++){
                        int at=y*width+x;
                        selected[at]=(byte)Math.Round(255*Math.Max(0,Math.Min(1,coverage(x,top+y))));
                        if(selected[at]==0||data[4*at+3]==0)continue;
                        for(int c=0;c<3;c++){
                            int sum=0;
                            for(int dy=-2;dy<=2;dy+=2)for(int dx=-2;dx<=2;dx+=2)
                                sum+=data[4*(Math.Max(0,Math.Min(bottom-top-1,y+dy))*width+Math.Max(0,Math.Min(width-1,x+dx)))+c];
                            mean[c]=(ushort)(sum/9);
                        }
                        smooth[at]=new ClothSample(mean,0);
                    }
                });
                Parallel.For(0,count,options,dy=>{
                    int y=start+dy-top;
                    for(int x=0;x<width;x++){
                        int at=y*width+x;
                        if(selected[at]==0||data[4*at+3]==0)continue;
                        double lift=0;
                        for(int a=0;a<4;a++){
                            int r=a>1?(int)Math.Round(radius*.707):radius,dx=WeaveAxes[a,0]*r,shiftY=WeaveAxes[a,1]*r;
                            if(x-dx<0||x+dx>=width||y-Math.Abs(shiftY)<0||y+Math.Abs(shiftY)>=bottom-top)continue;
                            int delta=shiftY*width+dx,p=at+delta,q=at-delta;
                            if(selected[p]<40||selected[q]<40)continue;
                            double a1=smooth[p].Shoulder(smooth[at]),a2=smooth[q].Shoulder(smooth[at]);
                            double valley=Math.Min(2.4*Math.Min(a1,a2),.5*(a1+a2));
                            lift=Math.Max(lift,valley);
                        }
                        double change=Math.Min(.16,Math.Max(0,lift-.006))*1.18*strength/100*selected[at]/255*65535;
                        int i=4*at,o=4*(dy*width+x);
                        change=Math.Min(change,65535-Math.Max(data[i],Math.Max(data[i+1],data[i+2])));
                        for(int c=0;c<3;c++)output[o+c]=Code(data[i+c]+change);
                    }
                });
                result.WritePixels(new Int32Rect(0,start,width,count),output,row*2,0);
            }
            result.Freeze();return result;
        }
    }
}
