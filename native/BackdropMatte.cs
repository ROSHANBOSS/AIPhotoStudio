using System;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class LocalEdits
    {
        // Reconstruct partial foreground colors at output resolution. Never
        // infer the screen color from the replacement or from a previous row.
        private sealed class BackdropMatte
        {
            private readonly double amount;
            private readonly int radius,offsetX,offsetY,fullW,fullH;
            private readonly byte[] prediction;
            private int top,bottom,stride;
            private ushort[] source;
            internal static int Radius(int size){return Math.Max(4,Math.Min(32,(size+59)/60));}
            internal BackdropMatte(MaskLayer layer,int width,int height,ToneRegion region,double level,CancellationToken cancel)
            {
                cancel.ThrowIfCancellationRequested();
                prediction=Convert.FromBase64String(layer.alpha);
                amount=level;radius=Radius(Math.Min(width,height));
                fullW=width;fullH=height;
                if(region!=null){offsetX=region.Area.X;offsetY=region.Area.Y;}
            }
            internal void BeginBand(BitmapSource frame,Int32Rect band)
            {
                top=Math.Max(0,band.Y-radius);
                bottom=Math.Min(frame.PixelHeight,band.Y+band.Height+radius);
                stride=4*frame.PixelWidth;
                if(source==null||source.Length<stride*(bottom-top))source=new ushort[stride*(bottom-top)];
                frame.CopyPixels(new Int32Rect(0,top,frame.PixelWidth,bottom-top),source,stride*2,0);
            }
            internal double Clean(ushort[] buf,int p,int x,int y,double weight,double strength)
            {
                if(weight<.012)return weight;
                // Strokes override all inferred coverage, including partial strokes.
                double baseWeight=SamplePrediction(prediction,(offsetX+x+.5)/fullW,(offsetY+y+.5)/fullH);
                if(Math.Abs(weight-baseWeight)>.000001)return weight;
                double r=0,g=0,b=0,square=0,n=0;
                // Dark strands can enter a few samples of an otherwise even,
                // bright backdrop. Keep an independent estimate of its lit part.
                double lr=0,lg=0,lb=0,ls=0,ln=0;
                for(int j=-2;j<=2;j++)for(int i=-2;i<=2;i++){
                    if(i==0&&j==0)continue;
                    int xx=x+i*radius/2,yy=y+j*radius/2;
                    if(xx<0||xx>=stride/4||yy<top||yy>=bottom)continue;
                    int q=(yy-top)*stride+4*xx;
                    if(source[q+3]!=65535||SamplePrediction(prediction,(offsetX+xx+.5)/fullW,(offsetY+yy+.5)/fullH)<.987)continue;
                    double a=source[q]/65535.0,d=source[q+1]/65535.0,e=source[q+2]/65535.0;
                    r+=a;g+=d;b+=e;square+=a*a+d*d+e*e;n++;
                    double bright=Clamp((Math.Min(a,Math.Min(d,e))-.68)/.12,0,1);
                    lr+=a*bright;lg+=d*bright;lb+=e*bright;ls+=(a*a+d*d+e*e)*bright;ln+=bright;
                }
                if(n<4)return weight;
                if(ln<2.5||ln<.54*n){
                    if(weight<.07)return weight;
                    ln=0;
                }
                if(ln>2.5&&ln>=.62*n){
                    double reliability=Clamp((ln/n-.62)/.18,0,1)*Clamp((ln-2.5)/2.5,0,1);
                    double scale=reliability*n/ln;
                    r=r*(1-reliability)+lr*scale;g=g*(1-reliability)+lg*scale;b=b*(1-reliability)+lb*scale;
                    square=square*(1-reliability)+ls*scale;
                }
                r/=n;g/=n;b/=n;
                double deviation=Math.Sqrt(Math.Max(0,(square/n-r*r-g*g-b*b)/3));
                double uniform=Clamp((r+g+b-2.32)/.29,0,1)*Clamp((.053-deviation)/.027,0,1);
                double feather=Clamp((weight-.07)/.35,0,1);
                double confidence=amount*Clamp((.068-deviation)/.04,0,1)*
                    (feather+uniform*(Clamp((weight-.012)/.215,0,1)-feather));
                if(confidence<=0)return weight;
                double dr=buf[p]/65535.0-r,dg=buf[p+1]/65535.0-g,db=buf[p+2]/65535.0-b;
                double diff=Math.Sqrt((dr*dr+dg*dg+db*db)/3);
                double contrast=Math.Max(.32,Math.Max(g,1-g)-.12);
                // Keep faint isolated fibers and suppress single-pixel holes
                // caused by compression noise at the color threshold.
                double distance=diff;
                if(x>0&&x+1<stride/4&&y>top&&y+1<bottom){
                    int center=(y-top)*stride+x*4;
                    for(int m=0;m<4;m++){
                        int at=center+(m==0?-4:m==1?4:m==2?-stride:stride);
                        double a=source[at]/65535.0-r,d=source[at+1]/65535.0-g,e=source[at+2]/65535.0-b;
                        distance+=.115*Clamp(Math.Sqrt((a*a+d*d+e*e)/3)-diff,-.041,.041);
                    }
                }
                double estimated=Clamp((distance-.003-.48*deviation)/contrast,0,1);
                double alpha=1-weight;
                // Quantisation in the mask can suppress the edge of a lock.
                // Favour shadow detail where the observed backdrop is bright.
                double thin=uniform;
                double faint=Clamp((.14-distance)/.09,0,1);
                estimated*=1-.65*uniform*faint;
                double target=estimated<alpha?estimated:Math.Min(estimated,alpha*3.4+thin*.31*Clamp(alpha*160,0,1));
                alpha+=confidence*(target-alpha);
                // Invert the local color mixture only where the estimate has
                // support. Limit amplification of quantization and sensor noise.
                double k=.70*confidence*strength*Math.Min(3.5+.7*uniform*faint,(1-alpha)/Math.Max(.08,alpha));
                // At low opacity, amplifying the chroma as strongly as
                // luminance produces flecks of saturated colour.
                double gray=.299*dr+.587*dg+.114*db;
                double mute=uniform*Clamp((.52-alpha)/.32,0,1)*.60;
                dr+=(gray-dr)*mute;dg+=(gray-dg)*mute;db+=(gray-db)*mute;
                buf[p]=(ushort)Math.Round(Clamp(buf[p]+k*65535*dr,0,65535));
                buf[p+1]=(ushort)Math.Round(Clamp(buf[p+1]+k*65535*dg,0,65535));
                buf[p+2]=(ushort)Math.Round(Clamp(buf[p+2]+k*65535*db,0,65535));
                return 1-alpha;
            }
        }
    }
}
