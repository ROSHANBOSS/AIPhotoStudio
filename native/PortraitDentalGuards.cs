#if !STABLE
using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        private sealed partial class Frame
        {
            internal DentalGuards Dental;
        }

        // Detect repeated coloured orthodontic ties. Bridge only short gaps along
        // their shared axis so the wire is protected and enamel above it can change.
        private sealed class DentalGuards
        {
            const int Columns=96,Rows=48;
            readonly byte[] coverage=new byte[Columns*Rows];
            readonly Vector axis,down;
            readonly Point center;
            readonly double spacing,gap;
            bool shadowSupport,clearArc;
            // Keep spatial evidence only for supported arch candidates.
            double[,] archLight;
            int archMid,archTilt,archCurve;

            internal static DentalGuards Find(BitmapSource source,Frame frame)
            {
                var guard=new DentalGuards(frame);
                return guard.spacing>=.28&&guard.Read(source)?guard:null;
            }
            DentalGuards(Frame frame)
            {
                center=frame.Mid(13,14);
                axis=frame.P[308]-frame.P[78];
                spacing=Math.Max(.001,axis.Length/(Columns-8));
                gap=(frame.P[13]-frame.P[14]).Length/spacing;
                if(axis.Length>0)axis=axis/axis.Length;
                down=new Vector(-axis.Y,axis.X);
            }
            bool Read(BitmapSource source)
            {
                double spread=spacing*(Columns+Rows)*.5+2;
                int x0=Math.Max(0,(int)Math.Floor(center.X-spread)),y0=Math.Max(0,(int)Math.Floor(center.Y-spread));
                int x1=Math.Min(source.PixelWidth,(int)Math.Ceiling(center.X+spread)),y1=Math.Min(source.PixelHeight,(int)Math.Ceiling(center.Y+spread));
                if(x1<=x0||y1<=y0)return false;
                var rect=new Int32Rect(x0,y0,x1-x0,y1-y0);
                BitmapSource sample=new CroppedBitmap(source,rect);
                double scale=480d/Math.Max(rect.Width,rect.Height);
                if(scale<1)sample=new TransformedBitmap(sample,new ScaleTransform(scale,scale));
                if(sample.Format!=PixelFormats.Rgba64)sample=new FormatConvertedBitmap(sample,PixelFormats.Rgba64,null,0);
                double scaleX=(double)sample.PixelWidth/rect.Width,scaleY=(double)sample.PixelHeight/rect.Height;
                var pixels=new ushort[sample.PixelWidth*sample.PixelHeight*4];
                sample.CopyPixels(pixels,sample.PixelWidth*8,0);
                var brightness=new double[Rows,Columns];var enamel=new bool[Rows,Columns];
                var seeds=new bool[Rows,Columns];int groups=0,warm=0,cool=0,bright=0;
                var toothTone=new bool[Rows,Columns];
                for(int y=0;y<Rows;y++)for(int x=0;x<Columns;x++){
                    Point p=center+(x-Columns*.5)*spacing*axis+(y-Rows*.5)*spacing*down;
                    int xx=(int)Math.Floor((p.X-x0)*scaleX),yy=(int)Math.Floor((p.Y-y0)*scaleY);
                    if(xx<0||xx>=sample.PixelWidth||yy<0||yy>=sample.PixelHeight)continue;
                    int i=4*(yy*sample.PixelWidth+xx);double r=pixels[i]/65535d,g=pixels[i+1]/65535d,b=pixels[i+2]/65535d;
                    brightness[y,x]=.299*r+.587*g+.114*b;
                    enamel[y,x]=brightness[y,x]>.45&&r-g<.29&&r-g<.10+1.3*Math.Max(0,g-b)&&g-b<.43;
                    toothTone[y,x]=brightness[y,x]>.27&&r-g<.205&&r-g<.055+1.33*Math.Max(0,g-b)&&g-b<.31;
                    if(Math.Abs(y-Rows*.5)<.42*gap&&x>12&&x<84&&brightness[y,x]>.49&&
                        r-g<.145&&r-g<.062+1.14*Math.Max(0,g-b)&&Math.Abs(g-b)<.26)bright++;
                    if(Math.Abs(y-Rows*.5)>Rows*.36)continue;
                    if(Math.Min(g,b)-r>.052&&Math.Abs(g-b)<.14){
                        seeds[y,x]=true;cool++;groups|=1<<(x/12);
                    }
                    if(r>.46&&r>b+.045&&Math.Abs(r-g)<.13)warm++;
                }
                int occupied=0;for(int bits=groups;bits!=0;bits>>=1)occupied+=bits&1;
                shadowSupport=bright>=Math.Max(30,3*gap);
                if(occupied<3||cool<20||warm<28){
                    if(FitArch(brightness,enamel)){shadowSupport=false;return true;}
                    if(!shadowSupport)return false;
                    FitEnamelEdge(brightness,toothTone);
                    return true;
                }
                shadowSupport=false;
                for(int y=0;y<Rows;y++)for(int x=0;x<Columns;x++)if(seeds[y,x]){
                    Stamp(x,y);
                    for(int dx=3;dx<=15&&x+dx<Columns;dx++){
                        for(int dy=-2;dy<=2;dy++)if(y+dy>=0&&y+dy<Rows&&seeds[y+dy,x+dx])
                            for(int t=1;t<dx;t++)Stamp(x+t,y+(int)Math.Round(dy*t/(double)dx));
                    }
                }
                return true;
            }
            // A retained edge between two tooth-coloured rows, not the
            // outside of a lip. Only a supported sequence forms a guard.
            void FitEnamelEdge(double[,] light,bool[,] tone)
            {
                if(gap<11||spacing<1.5)return;
                var edges=new int[Columns];int total=0;
                int radius=(int)Math.Min(10,.36*gap);
                for(int x=5;x<Columns-5;x++){
                    double best=.056;
                    for(int y=Rows/2-radius;y<=Rows/2+radius;y++){
                        if(!tone[y-2,x]||!tone[y+2,x])continue;
                        double a=0,b=0;
                        for(int j=x-1;j<=x+1;j++){
                            a+=light[y-1,j]+light[y-2,j];
                            b+=light[y+1,j]+light[y+2,j];
                        }
                        // A bright upper row meeting the dark mouth is not a
                        // clear attachment. Require similar enamel on both sides.
                        double drop=(a-b)/6;
                        if(a>4.60||b<.53*a||b<1.66||drop>.245)continue;
                        if(drop>best){best=drop;edges[x]=y;}
                    }
                    if(edges[x]!=0)total++;
                }
                if(total<16)return;
                clearArc=true;
                for(int x=7;x<Columns-7;x++){
                    int n=0;double sum=0,weight=0;
                    for(int j=x-7;j<=x+7;j++){
                        if(edges[j]==0)continue;
                        double a=8-Math.Abs(x-j);
                        n++;sum+=a*edges[j];weight+=a;
                    }
                    if(n<4)continue;
                    double center=sum/weight,support=Fade((n-3)/4.0);
                    // Feather across, not along, a continuous fitted arc. Stamps
                    // on individual columns leave a visible scalloped border.
                    for(int y=(int)center-5;y<=center+5;y++){
                        double dist=Math.Abs(y-center);
                        double keep=support*(y<center?Fade((5.25-dist)/3.75):Fade((3.45-dist)/2.06));
                        coverage[y*Columns+x]=Math.Max(coverage[y*Columns+x],(byte)Math.Round(255*keep));
                    }
                    // A second, smaller coherent enamel ridge is independent
                    // of the lower edge. Do not fit isolated sparkle.
                    for(int yy=(int)center-8;yy<=center-3;yy++){
                        double top=0,bottom=0;
                        for(int j=x-1;j<=x+1;j++){
                            top+=.5*(light[yy,j]+light[yy-1,j]);
                            bottom+=.5*(light[yy+1,j]+light[yy+2,j]);
                        }
                        if(top-bottom>.085&&top-bottom<.33&&light[yy,x]>light[yy+1,x]+.020&&light[yy,x]>.41)
                            for(int j=Math.Max(0,yy-4);j<=Math.Min(Rows-1,yy+4);j++)
                                for(int i=x-5;i<=x+5;i++){
                                    double dx=(i-x)/5.7,dy=(j-yy)/4.8;
                                    double keep=Fade((1-Math.Sqrt(dx*dx+dy*dy))/.81);
                                    int key=j*Columns+i;
                                    coverage[key]=Math.Max(coverage[key],(byte)Math.Round(255*keep));
                                }
                    }
                }
            }
            internal double Tone(double x,double y,double r,double g,double b,double amount)
            {
                if(shadowSupport){
                    // Amber enamel in shade can be darker and warmer than a
                    // front tooth. Reject pink tissue and the deep seam.
                    double light=.299*r+.587*g+.114*b,rg=r-g,gb=g-b;
                    double shadow=.54*Fade((light-.295)/.15)*Fade((.61-light)/.12)*
                        Fade((.221-rg)/.096)*Fade((.405-r+b)/.122)*Fade((.050+1.36*gb-rg)/.085);
                    amount=Math.Max(amount,shadow);
                }
                // Strongly saturated bronze sockets are not yellow teeth.
                else {
                    // Cool metal and specular brass have opposing casts. Expanding
                    // the whole wire mask also covers the short crowns beside it.
                    double blue=Fade((b-g-.012)/.045)*Fade((.77-g)/.19);
                    double brass=Fade((g-b-.188)/.055)*Fade((.15-r+g)/.06)*Fade((r-.88)/.10);
                    amount*=(1-blue)*(1-brass)*(1-Fade((g-b-.17)/.085)*Fade((.34-b)/.11));
                }
                // A narrow salmon edge along the gingiva survives the general
                // tooth brightness test. Separate a red excess from the yellow
                // cast of shaded ivory, using the original colour per pass.
                double red=r-g,amber=Math.Max(0,g-b);
                double tissue=Fade((red-.075)/.068)*Fade((red-.87*amber-.046)/.054);
                if(amount<=0&&archLight==null)return 0;
                double open=Enamel(x,y);
                if(!shadowSupport)open*=1-Fade((.68-g)/.145)*Fade((.9-open)/.26);
                if(archLight!=null){
                    // Uniform, brightly lit ivory on either side of an arched
                    // wire can be more yellow than metal on a warm stage.
                    // Keep the high-frequency shadows at the sockets intact.
                    double relief=ArchRelief(x,y);
                    double satin=Fade((.35-relief)/.185)*Fade((g-.62)/.135)*Fade((b-.4)/.14)*
                        Fade((r-.94)/.055)*Fade((amber-.095)/.08)*Fade((.30-amber)/.05)*Fade((.265-red)/.07);
                    double socket=Fade((relief-.135)/.12)*Fade((r-b-.32)/.08)*Fade((.68-g)/.14);
                    double recovered=.5*satin*Fade((red-.03)/.06)*Fade((.24-Math.Abs(red-amber))/.08);
                    return Math.Max(amount*open*(1-socket),recovered)*(1-tissue);
                }
                return amount*(1-tissue*(clearArc?.55:1))*open;
            }
            // A metal wire has a shallow arch with repeated dark sockets inside
            // enamel. A lip seam has no bright enamel on its opposite side.
            bool FitArch(double[,] light,bool[,] enamel)
            {
                var ridge=new double[Rows,Columns];
                for(int y=3;y<Rows-3;y++)for(int x=0;x<Columns;x++){
                    if(!enamel[y-3,x]||!enamel[y+3,x])continue;
                    double across=Math.Min(light[y-3,x],light[y+3,x]);
                    ridge[y,x]=Math.Max(0,Math.Min(.25,across-light[y,x]-.02));
                }
                double best=0;int bestY=0,bestTilt=0,bestCurve=0;
                for(int y=5;y<=31;y++)for(int tilt=-5;tilt<=5;tilt++)for(int curve=-12;curve<=2;curve+=2){
                    int supported=0,bins=0;double sum=0;
                    for(int x=12;x<84;x++){
                        int j=ArchRow(x,y,tilt,curve);
                        if(j<2||j>=Rows-2)continue;
                        double r=Math.Max(ridge[j,x],.80*Math.Max(ridge[j-1,x],ridge[j+1,x]));
                        if(r>.045){supported++;bins|=1<<((x-12)/12);}
                        sum+=r;
                    }
                    if(supported<25||bins!=63||sum<=best)continue;
                    best=sum;bestY=y;bestTilt=tilt;bestCurve=curve;
                }
                if(best<3.6)return false;
                int start=Columns,end=0;
                for(int x=7;x<Columns-7;x++){
                    int y=ArchRow(x,bestY,bestTilt,bestCurve);
                    if(y<2||y>=Rows-2||Math.Max(ridge[y,x],Math.Max(ridge[y-1,x],ridge[y+1,x]))<.05)continue;
                    start=Math.Min(start,x);end=x;
                }
                archLight=light;
                archMid=bestY;archTilt=bestTilt;archCurve=bestCurve;
                for(int x=start;x<=end;x++){
                    int y=ArchRow(x,bestY,bestTilt,bestCurve);
                    for(int offset=-1;offset<=1;offset++)Stamp(x,y+offset);
                    for(int d=-2;d<=2;d++)if(y+d>=0&&y+d<Rows&&ridge[y+d,x]>.045)Stamp(x,y+d);
                }
                return true;
            }
            double ArchRelief(double x,double y)
            {
                Vector d=new Point(x,y)-center;
                int i=(int)Math.Round(Vector.Multiply(d,axis)/spacing+Columns*.5);
                int j=(int)Math.Round(Vector.Multiply(d,down)/spacing+Rows*.5);
                if(i<1||j<1||i>=Columns-1||j>=Rows-1)return 1;
                double low=1,high=0;
                for(int a=j-1;a<=j+1;a++)for(int b=i-1;b<=i+1;b++){
                    low=Math.Min(low,archLight[a,b]);high=Math.Max(high,archLight[a,b]);
                }
                double dist=Math.Abs(Vector.Multiply(d,down)/spacing+Rows*.5-ArchRow(i,archMid,archTilt,archCurve));
                return high-low+.52*Fade((3.3-dist)/.95);
            }
            static int ArchRow(int x,int mid,int tilt,int curve)
            {
                double t=(x-48)/36.0;
                return (int)Math.Round(mid+tilt*t+curve*t*t);
            }
            void Stamp(int x,int y)
            {
                for(int j=Math.Max(0,y-2);j<=Math.Min(Rows-1,y+2);j++)
                    for(int i=Math.Max(0,x-2);i<=Math.Min(Columns-1,x+2);i++){
                        int distance=(j-y)*(j-y)+(i-x)*(i-x);
                        if(distance>6)continue;
                        int k=j*Columns+i;
                        coverage[k]=Math.Max(coverage[k],(byte)(distance<=2?255:distance<=4?200:100));
                    }
            }
            internal double Enamel(double x,double y)
            {
                Vector d=new Point(x,y)-center;
                double u=Vector.Multiply(d,axis)/spacing+Columns*.5,v=Vector.Multiply(d,down)/spacing+Rows*.5;
                int i=(int)Math.Floor(u),j=(int)Math.Floor(v);
                if(i<0||j<0||i>=Columns-1||j>=Rows-1)return 1;
                int k=j*Columns+i;u-=i;v-=j;
                double open=1-((1-v)*((1-u)*coverage[k]+u*coverage[k+1])+v*((1-u)*coverage[k+Columns]+u*coverage[k+Columns+1]))/255;
                return clearArc?open*Fade((open-.056)/.065):open*Fade((open-.14)/.13);
            }
        }
    }
}
#endif
