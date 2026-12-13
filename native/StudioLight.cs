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
        internal static int FabricLightRadius(int edge){return Math.Max(6,Math.Min(54,(int)Math.Round(edge*.018)));}
        private static int NearReflectionRadius(int edge){return Math.Min(88,(int)Math.Round(FabricLightRadius(edge)*1.8));}
        internal static int ReflectionRadius(int edge){return Math.Min(138,NearReflectionRadius(edge)*3);}
        // The two scales isolate folds and broad reflections. The original
        // pixels carry fine texture. A sum of squares flags silhouette edges.
        private struct StudioWindow
        {
            internal double Sum,Square;
            internal static StudioWindow Around(StudioWindow[] plane,int pitch,int width,int height,int x,int y,int r)
            {
                int x0=Math.Max(0,x-r),x1=Math.Min(width,x+r+1);
                int y0=Math.Max(0,y-r),y1=Math.Min(height,y+r+1);
                var a=plane[y0*pitch+x0];var b=plane[y0*pitch+x1];
                var c=plane[y1*pitch+x0];var d=plane[y1*pitch+x1];
                double area=(x1-x0)*(y1-y0);
                return new StudioWindow{Sum=(a.Sum+d.Sum-b.Sum-c.Sum)/area,
                    Square=(a.Square+d.Square-b.Square-c.Square)/area};
            }
        }
        internal static BitmapSource ShapeLight(BitmapSource image,double amount,Func<int,int,double> cover,
            int shortEdge,bool floor,CancellationToken cancel)
        {
            var src=image.Format==PixelFormats.Rgba64?image:new FormatConvertedBitmap(image,PixelFormats.Rgba64,null,0);
            int w=src.PixelWidth,h=src.PixelHeight,pitch=w+1,r=floor?ReflectionRadius(shortEdge):FabricLightRadius(shortEdge),lightRadius=floor?NearReflectionRadius(shortEdge):r,small=Math.Max(2,lightRadius/(floor?9:5));
            var output=new WriteableBitmap(src);
            int rows=Math.Min(144,Math.Max(16,524288/w));
            var options=new ParallelOptions{CancellationToken=cancel,MaxDegreeOfParallelism=Math.Min(6,Environment.ProcessorCount)};
            for(int y0=0;y0<h;y0+=rows){
                cancel.ThrowIfCancellationRequested();
                int top=Math.Max(0,y0-r),count=Math.Min(rows,h-y0),lines=Math.Min(h,y0+count+r)-top;
                var data=new ushort[lines*w*4];var dest=new ushort[count*w*4];
                src.CopyPixels(new Int32Rect(0,top,w,lines),data,w*8,0);
                Array.Copy(data,(y0-top)*w*4,dest,0,dest.Length);
                var plane=new StudioWindow[(lines+1)*pitch];
                for(int y=0;y<lines;y++){
                    double sum=0,sq=0;
                    for(int x=0;x<w;x++){
                        int p=y*pitch+x+1;
                        double light=Lum(data,4*(y*w+x));
                        sum+=light;sq+=light*light;
                        plane[p+pitch]=new StudioWindow{Sum=plane[p].Sum+sum,Square=plane[p].Square+sq};
                    }
                }
                Parallel.For(0,count,options,dy=>{
                    int y=y0+dy-top;
                    for(int x=0;x<w;x++){
                        int i=(y*w+x)*4;
                        if(data[i+3]!=65535)continue;
                        double weight=cover(x,y0+dy)*amount*.01;
                        if(weight<=0)continue;
                        var baseTone=StudioWindow.Around(plane,pitch,w,lines,x,y,lightRadius);
                        var middle=StudioWindow.Around(plane,pitch,w,lines,x,y,small);
                        double detail=middle.Sum-baseTone.Sum;
                        double edge=Math.Max(0,middle.Square-middle.Sum*middle.Sum);
                        double peak=Math.Max(data[i],Math.Max(data[i+1],data[i+2]));
                        double minimum=Math.Min(data[i],Math.Min(data[i+1],data[i+2]));
                        double chroma=(peak-minimum)/65535d;
                        double change;
                        if(floor){
                            // Reflections on a dark surface can be mid-gray.
                            // Separate local contrast from the absolute white level.
                            // Keep narrow seams, colored material and hard edges.
                            double near=StudioWindow.Around(plane,pitch,w,lines,x,y,Math.Max(1,small/2)).Sum;
                            // Broad, shallow glints have little contrast at the small radius.
                            // Ask for a gradual rise on two scales and a diffuse surround.
                            var far=StudioWindow.Around(plane,pitch,w,lines,x,y,r);
                            double slope=near-baseTone.Sum,wide=baseTone.Sum-far.Sum;
                            double softRise=ImagingRecipe.Ramp(.012,.053,slope)*ImagingRecipe.Ramp(.025,.095,wide)*
                                (1-ImagingRecipe.Ramp(.012,.037,far.Square-far.Sum*far.Sum))*(1-ImagingRecipe.Ramp(.59,.79,near));
                            double extra=softRise*Math.Min(.119,Math.Max(0,wide));
                            double rise=Math.Max(0,slope+extra);
                            detail+=extra;
                            // Broad light rolls off gradually. Reduce the response on
                            // bright white plateaus bounded by abrupt dark edges.
                            double mid=StudioWindow.Around(plane,pitch,w,lines,x,y,Math.Max(3,lightRadius/3)).Sum;
                            double soft=Math.Max(softRise,ImagingRecipe.Ramp(.008,.075,near-mid));
                            weight*=.18+.82*ImagingRecipe.Ramp(.028,.115,rise);
                            weight*=1-(1-soft)*ImagingRecipe.Ramp(.46,.70,near)*.8;
                            weight*=1-ImagingRecipe.Ramp(.0012,.009,edge);
                            weight*=1-ImagingRecipe.Ramp(.045,.20,chroma);
                            weight*=ImagingRecipe.Ramp(.24,.52,near);
                            weight*=1-.38*ImagingRecipe.Ramp(.68,.90,near);
                            weight*=1-ImagingRecipe.Ramp(.38,.64,rise);
                            change=-Math.Min(.125,Math.Max(0,detail)*.72+Math.Max(0,near-middle.Sum)*.16);
                        }else{
                            weight*=1-ImagingRecipe.Ramp(.0006,.0045,edge);
                            weight*=1-ImagingRecipe.Ramp(.11,.34,chroma);
                            weight*=1-ImagingRecipe.Ramp(.06,.17,Math.Abs(detail));
                            weight*=ImagingRecipe.Ramp(.44,.82,baseTone.Sum);
                            change=.88*detail;
                        }
                        double delta=Math.Max(-minimum*.65,Math.Min((65535-peak)*.74,weight*change*65535));
                        int o=(dy*w+x)*4;
                        for(int c=0;c<3;c++)dest[o+c]=Code(data[i+c]+delta);
                    }
                });
                output.WritePixels(new Int32Rect(0,y0,w,count),dest,w*8,0);
            }
            output.Freeze();return output;
        }
    }
}
