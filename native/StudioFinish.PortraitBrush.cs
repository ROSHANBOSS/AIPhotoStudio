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
        internal static bool PortraitBrush(string kind){return kind=="enamel"||kind=="matureSkin"||kind=="balancedSkin"||kind=="browFiber";}

        private static int DetailSpan(string kind,int edge)
        {
            if(kind=="browFiber")return 0;
            return kind=="enamel"?Math.Max(2,Math.Min(10,(int)Math.Round(edge*.0025))):
                Math.Max(4,Math.Min(32,(int)Math.Round(edge*.009)));
        }
        private static double Ramp(double x)
        {
            x=Math.Max(0,Math.Min(1,x));
            return x*x*(3-2*x);
        }
        private static double Brightness(ushort[] input,int i)
        {
            return (.299*input[i]+.587*input[i+1]+.114*input[i+2])/65535;
        }
        private static BitmapSource ApplyPortraitBrush(BitmapSource source,string kind,double strength,
            Func<int,int,double> coverage,CancellationToken cancel,int sourceShortEdge)
        {
            BitmapSource src=source.Format==PixelFormats.Rgba64?source:new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);
            int w=src.PixelWidth,h=src.PixelHeight,stride=checked(w*8);
            int span=DetailSpan(kind,sourceShortEdge>0?sourceShortEdge:Math.Min(w,h));
            bool enamel=kind=="enamel";
            var result=new WriteableBitmap(src);
            var parallel=new ParallelOptions{CancellationToken=cancel,MaxDegreeOfParallelism=Math.Min(6,Environment.ProcessorCount)};
            int rows=Math.Max(1,Math.Min(72,1500000/stride));
            for(int start=0;start<h;start+=rows){
                cancel.ThrowIfCancellationRequested();
                int count=Math.Min(rows,h-start),top=Math.Max(0,start-span),end=Math.Min(h,start+count+span);
                var input=new ushort[checked((end-top)*w*4)];
                var output=new ushort[checked(count*w*4)];
                src.CopyPixels(new Int32Rect(0,top,w,end-top),input,stride,0);
                Array.Copy(input,(start-top)*w*4,output,0,output.Length);
                Parallel.For(0,count,parallel,row=>{
                    int y=start+row;
                    for(int x=0;x<w;x++){
                        double weight=coverage(x,y)*strength/100;
                        if(weight<=.001||x<span||y<span||x>=w-span||y>=h-span)continue;
                        int i=((y-top)*w+x)*4,o=(row*w+x)*4;
                        if(input[i+3]!=65535)continue;
                        double r=input[i]/65535d,g=input[i+1]/65535d,b=input[i+2]/65535d;
                        double light=Brightness(input,i);
                        if(kind=="browFiber"){
                            // Work in the photographed shade, including its grain.
                            // Already dark brow hairs should not pile up into black ink.
                            double shade=weight*(.18+.25*Ramp((light-.065)/.32));
                            output[o]=Code(input[i]*(1-shade));
                            output[o+1]=Code(input[i+1]*(1-.96*shade));
                            output[o+2]=Code(input[i+2]*(1-.89*shade));
                        }else if(enamel){
                            // Reject saturated gum and elastics, glossy peaks, dark metal and
                            // strong two-sided edges. The brush defines the intended row and
                            // its exact eraser is authoritative at unclassifiable transparent edges.
                            double red=(r-g)/(.20+light),blue=(b-g)/(.20+light);
                            double confidence=Ramp((light-.25)/.18)*Ramp((.96-light)/.14)*
                                Ramp((.21-red)/.10)*Ramp((red+.085)/.070)*Ramp((.095-blue)/.09);
                            if(confidence<=0)continue;
                            int sx=4*span,sy=4*w*span;
                            double edge=Math.Max(Math.Abs(light-Brightness(input,i-sx)),Math.Abs(light-Brightness(input,i+sx)));
                            edge=Math.Max(edge,Math.Max(Math.Abs(light-Brightness(input,i-sy)),Math.Abs(light-Brightness(input,i+sy))));
                            confidence*=Ramp((.115-edge)/.075);
                            double a=weight*confidence;
                            if(a<=0)continue;
                            double yellow=Math.Max(0,.5*(r+g)-b);
                            double lift=Math.Min(.052,.095*(1-light))*a;
                            double neutral=Math.Min(.068,.48*yellow)*a;
                            output[o]=Code((r+lift-.20*neutral)*65535);
                            output[o+1]=Code((g+lift-.10*neutral)*65535);
                            output[o+2]=Code((b+lift+.82*neutral)*65535);
                        }else{
                            // A signed middle-frequency correction leaves the pore band in
                            // the source. Require brighter skin on opposite sides of a line.
                            int fine=Math.Max(1,span/4),fx=4*fine,fy=4*fine*w;
                            double center=(2*light+Brightness(input,i-fx)+Brightness(input,i+fx)+
                                Brightness(input,i-fy)+Brightness(input,i+fy))/6;
                            int sx=4*span,sy=4*w*span,diag=4*Math.Max(1,(int)(span*.70));
                            double a=Math.Min(Brightness(input,i-sx),Brightness(input,i+sx));
                            double b1=Math.Min(Brightness(input,i-sy),Brightness(input,i+sy));
                            double c=Math.Min(Brightness(input,i-diag*(w+1)),Brightness(input,i+diag*(w+1)));
                            double d=Math.Min(Brightness(input,i-diag*(w-1)),Brightness(input,i+diag*(w-1)));
                            double hollow=Math.Max(0,Math.Max(Math.Max(a,b1),Math.Max(c,d))-center-.007);
                            double gain=weight*Ramp((light-.055)/.13)*Ramp((.94-light)/.18)*
                                Math.Min(.052,.44*hollow)/(.20+light);
                            if(gain<=0)continue;
                            output[o]=Code((r+gain*(r+.20))*65535);
                            output[o+1]=Code((g+gain*(g+.20))*65535);
                            output[o+2]=Code((b+gain*(b+.20))*65535);
                        }
                    }
                });
                result.WritePixels(new Int32Rect(0,start,w,count),output,stride,0);
            }
            result.Freeze();return result;
        }
    }
}
