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
        // A stand often hides the waist but leaves the lower shirt visible. Follow
        // an actual shirt-to-trouser transition before extending the editable rows.
        private sealed class ClosedHem
        {
            private struct Colour
            {
                internal double R,G,B;
                internal Colour(double r,double g,double b){R=r;G=g;B=b;}
                public static Colour operator -(Colour a,Colour b){return new Colour(a.R-b.R,a.G-b.G,a.B-b.B);}
                public static Colour operator +(Colour a,Colour b){return new Colour(a.R+b.R,a.G+b.G,a.B+b.B);}
                public static Colour operator *(Colour a,double n){return new Colour(a.R*n,a.G*n,a.B*n);}
                internal V Chroma {get{return new V(R-G,B-G);}}
                internal double Contrast {get{return Chroma.Length+.32*Math.Abs((R+G+B)/3);}}
            }
            private struct Edge {internal double Slope,Offset;internal bool Supported;}
            private readonly Edge[] sides=new Edge[2];
            private readonly V[][] fabric=new V[2][];
            private double scale,originX,originY,centre,start,end,tilt;
            internal bool Covers(double y){double v=(y-originY)*scale;return v>start-3&&v<end+19;}

            internal static ClosedHem Detect(BitmapSource im,V hip,double breadth)
            {
                int x0=Math.Max(0,(int)Math.Round(hip.X-breadth)),y0=Math.Max(0,(int)Math.Round(hip.Y-.36*breadth));
                int x1=Math.Min(im.PixelWidth,(int)Math.Round(hip.X+breadth)),y1=Math.Min(im.PixelHeight,(int)Math.Round(hip.Y+.87*breadth));
                if(breadth<42||x1-x0<1.6*breadth||y1-y0<.8*breadth)return null;
                double scale=148/breadth;
                var small=new TransformedBitmap(new CroppedBitmap(im,new Int32Rect(x0,y0,x1-x0,y1-y0)),new ScaleTransform(scale,scale));
                var rgb=new FormatConvertedBitmap(small,PixelFormats.Bgra32,null,0);
                int w=rgb.PixelWidth,h=rgb.PixelHeight,cx=(int)Math.Round((hip.X-x0)*scale),cy=(int)Math.Round((hip.Y-y0)*scale);
                if(cx<112||cx+112>=w||cy<3)return null;
                byte[] pixels=new byte[w*h*4];rgb.CopyPixels(pixels,w*4,0);
                var plane=new Colour[w*h];
                // Exact five-by-five box sums, maintained as a rolling five-row window.
                // The largest channel sum is 6375; integer addition is lossless here.
                var columns=new int[w*3];
                for(int row=0;row<h;row++){
                    int source=row*w*4,expired=source-5*w*4;
                    for(int x=0;x<w;x++,source+=4,expired+=4){
                        int k=3*x;
                        columns[k]+=pixels[source+2];columns[k+1]+=pixels[source+1];columns[k+2]+=pixels[source];
                        if(expired<0)continue;
                        columns[k]-=pixels[expired+2];columns[k+1]-=pixels[expired+1];columns[k+2]-=pixels[expired];
                    }
                    if(row<4)continue;
                    int r=0,g=0,b=0;
                    for(int x=0;x<w;x++){
                        int k=3*x;
                        r+=columns[k];g+=columns[k+1];b+=columns[k+2];
                        if(x>=5){r-=columns[k-15];g-=columns[k-14];b-=columns[k-13];}
                        if(x>=4)plane[(row-2)*w+x-2]=new Colour(r/25.0,g/25.0,b/25.0);
                    }
                }
                var hem=new ClosedHem{scale=scale,originX=x0,originY=y0,centre=cx,start=cy};
                V hemColour=new V();double best=8;var cuts=new V[16];
                for(int y=cy+26;y<Math.Min(cy+116,h-18);y++)for(int slope=-2;slope<=2;slope++){
                    Colour sum=new Colour();int n=0;
                    for(int dx=-45;dx<=45;dx+=6){
                        int p=(y+(int)Math.Round(dx*.09*slope))*w+cx+dx;
                        Colour change=plane[p+5*w]-plane[p-5*w];cuts[n++]=change.Chroma;sum+=change;
                    }
                    Colour mean=sum*(1.0/n);V colour=mean.Chroma;
                    double score=colour.Length+.22*Math.Abs((mean.R+mean.B+mean.G)/3);
                    if(score<=best||colour.Length<6||cuts.Count(v=>v.Dot(colour)>20)<.7*n)continue;
                    best=score;hemColour=colour.Unit;hem.end=y;hem.tilt=slope*.09;
                }
                if(hem.end<=cy+26)return null;
                for(int side=0;side<2;side++){
                    int sign=side==0?-1:1;
                    Edge e=hem.Trace(plane,w,h,cx,cy,sign,hemColour);hem.sides[side]=e;
                    if(!e.Supported)continue;
                    hem.fabric[side]=new V[h];
                    for(int y=0;y<h;y++){
                        int x=(int)Math.Round(e.Offset+e.Slope*y);
                        if(x<24||x>=w-24)continue;
                        hem.fabric[side][y]=(plane[y*w+x-sign*10].Chroma+plane[y*w+x-sign*16].Chroma)*.5;
                    }
                }
                return hem.sides.Any(e=>e.Supported)?hem:null;
            }
            private Edge Trace(Colour[] a,int w,int h,int cx,int cy,int side,V hemColour)
            {
                var marks=new List<V>();
                for(int y=cy;y<end-3;y+=3){
                    double score=7;int winner=0;
                    for(int d=55;d<107;d++){
                        int x=cx+side*d,p=y*w+x;
                        double edge=(a[p+side*4]-a[p-side*4]).Contrast-.18*Math.Abs(d-86);
                        if(edge>score){score=edge;winner=x;}
                    }
                    if(winner>0)marks.Add(new V(y,winner));
                }
                var fit=new Edge();int support=0;
                foreach(V m in marks)foreach(V n in marks){
                    if(n.X-m.X<17)continue;
                    double slope=(n.Y-m.Y)/(n.X-m.X),b=m.Y-slope*m.X;
                    if(Math.Abs(slope)>.28)continue;
                    int votes=marks.Count(v=>Math.Abs(v.Y-b-slope*v.X)<2.7);
                    if(votes>support){support=votes;fit.Slope=slope;fit.Offset=b;}
                }
                if(support<8||support<.58*((end-cy)/3))return fit;
                var good=marks.Where(v=>Math.Abs(v.Y-fit.Offset-fit.Slope*v.X)<2.7).ToArray();
                double mx=good.Average(v=>v.X),my=good.Average(v=>v.Y);
                fit.Slope=good.Sum(v=>(v.X-mx)*(v.Y-my))/good.Sum(v=>(v.X-mx)*(v.X-mx));
                fit.Offset=my-fit.Slope*mx;
                // A pole can form the strongest vertical edge next to the shirt.
                // Inside a genuine clothing edge the same hem colour change must
                // be visible. A shaft continuing into the trouser area fails here.
                int edgeX=(int)Math.Round((fit.Slope*(end-tilt*cx)+fit.Offset)/(1-fit.Slope*tilt));
                double evidence=0;int count=0;
                for(int d=4;d<=12;d+=2){
                    int x=edgeX-side*d,y=(int)Math.Round(end+(x-cx)*tilt);
                    if(y-18<2||y+21>=h-2||x<2||x>=w-2)return fit;
                    for(int k=0;k<8;k++){
                        evidence+=(a[(y+12+k)*w+x]-a[(y-18+k)*w+x]).Chroma.Dot(hemColour);count++;
                    }
                }
                fit.Supported=evidence/count>=6.4;return fit;
            }
            internal V Delta(V p,double strength)
            {
                double y=(p.Y-originY)*scale,x=(p.X-originX)*scale;
                if(!Covers(p.Y))return new V();
                int side=x<centre?-1:1;Edge e=sides[side<0?0:1];
                if(!e.Supported)return new V();
                double edge=e.Slope*y+e.Offset,inside=side*(edge-x),atHem=end+(x-centre)*tilt;
                double horizontal=Smooth((inside+6)/6)*Smooth((51-inside)/34);
                double along=Smooth((y-start)/20)*Smooth((atHem-y)/16);
                return new V(side*(6.4/scale)*strength*horizontal*along,0);
            }
            internal double ClothAt(int x,int y,ushort[] pixels,int index)
            {
                double row=(y-originY)*scale,col=(x-originX)*scale;
                int side=col<centre?0:1,sign=side==0?-1:1;var track=fabric[side];
                if(track==null||row<start-2||row>=track.Length-1)return 1;
                var e=sides[side];double inside=sign*(e.Offset+row*e.Slope-col);
                if(inside>15)return 1;
                // Where colour across the edge belongs to another person, leave
                // the original destination alone. The exposed shirt can still
                // sample up to its photographed boundary.
                var own=track[(int)Math.Round(row)];
                double red=(pixels[index]-pixels[index+1])/257.0-own.X;
                double blue=(pixels[index+2]-pixels[index+1])/257.0-own.Y;
                return Smooth((12-Math.Max(Math.Abs(red),Math.Abs(blue)))/7)*Smooth((inside+2.5)/2);
            }
        }
    }
}
#endif
