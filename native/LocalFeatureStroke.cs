using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class LocalEdits
    {
        // The first stroke is an explicit local axis. Never estimate a missing eye
        // or reuse the orientation of another face. Erasing limits both endpoints
        // of a displacement, including the subpixel donor footprint.
        private static BitmapSource ApplyFeatureStroke(BitmapSource image,Stroke[] strokes,double heightAmount,
            double widthAmount,double protection,CancellationToken cancel)
        {
            var axis=strokes.FirstOrDefault(s=>s.strength>0 && s.kind=="maskPaint" && s.points.Length>0);
            int w=image.PixelWidth,h=image.PixelHeight;
            if(axis==null||w<5||h<5)return image;
            double r=axis.radius*Math.Min(w,h);
            if(r<1)return image;
            Mark a=axis.points[0],b=axis.points[axis.points.Length-1];
            double ax=a.x*(w-1),ay=a.y*(h-1),bx=b.x*(w-1),by=b.y*(h-1);
            double cx=(ax+bx)*.5,cy=(ay+by)*.5;
            double len=Math.Sqrt((ax-bx)*(ax-bx)+(ay-by)*(ay-by));
            if(len<1)return image;
            double ux=(bx-ax)/len,uy=(by-ay)/len;
            double half=.5*len;
            double gainX=widthAmount*.0019,gainY=heightAmount*.0025;
            int l=Math.Max(0,(int)(Math.Min(ax,bx)-r-2)),t=Math.Max(0,(int)(Math.Min(ay,by)-r-2));
            int right=Math.Min(w,(int)Math.Ceiling(Math.Max(ax,bx)+r+2)),bottom=Math.Min(h,(int)Math.Ceiling(Math.Max(ay,by)+r+2));
            if(right<=l||bottom<=t)return image;
            if(image.Format!=PixelFormats.Rgba64)image=new FormatConvertedBitmap(image,PixelFormats.Rgba64,null,0);
            var coverage=new DetailBrush(strokes,w,h,cancel);
            var output=new WriteableBitmap(image);
            int unit=Math.Max(1,Math.Min(4,(int)Math.Round(Math.Min(w,h)*.0011)));
            double cap=Math.Min(.35*r,.012*Math.Min(w,h));
            double core=Math.Max(1,Math.Min(.10*r,5*unit)),fall=Math.Max(1,Math.Min(.16*r,7*unit));
            int soften=Math.Max(1,(int)Math.Round(Math.Min(.15*r,.8*cap)));
            // The line detector, its feather and the full donor footprint must all
            // fit in the halo. Otherwise a protected frame can break at tile edges.
            int pad=2+(int)Math.Ceiling(cap)+(protection>0?6*unit+(int)Math.Ceiling(core+fall)+soften:0);
            int start=Math.Max(0,l-pad),end=Math.Min(w,right+pad);
            int span=end-start,pitch=span*4,chunk=Math.Max(1,Math.Min(96,1000000/pitch));
            var pixels=new ushort[checked(pitch*Math.Min(h,chunk+2*pad))];
            var row=new ushort[checked((right-l)*4)];
            var field=protection>0?new float[pixels.Length/4]:null;
            var work=field!=null?new float[field.Length]:null;
            for(int y=t;y<bottom;y+=chunk){
                cancel.ThrowIfCancellationRequested();
                int stop=Math.Min(bottom,y+chunk),baseY=Math.Max(0,y-pad),last=Math.Min(h,stop+pad);
                image.CopyPixels(new Int32Rect(start,baseY,span,last-baseY),pixels,pitch*2,0);
                if(field!=null)StrokeLines(pixels,span,last-baseY,unit,core,fall,field,work,soften,
                    cx-start,cy-baseY,ux,uy,half,cancel);
                for(int py=y;py<stop;py++){
                    bool touched=false;
                    Array.Copy(pixels,(py-baseY)*pitch+4*(l-start),row,0,row.Length);
                    for(int px=l;px<right;px++){
                        double x=px-cx,v=py-cy,u=x*ux+v*uy,z=-x*uy+v*ux;
                        double d=Math.Max(0,Math.Abs(u)-half);
                        double radial=(d*d+z*z)/(r*r);
                        if(radial>=1)continue;
                        double mask=coverage.At(px,py);
                        if(mask<=0)continue;
                        double scale=mask*(1-radial*radial);
                        double dx=(u*gainX*ux-z*gainY*uy)*scale,dy=(u*gainX*uy+z*gainY*ux)*scale;
                        double length=Math.Sqrt(dx*dx+dy*dy);
                        if(length<.003)continue;
                        if(length>cap){dx*=cap/length;dy*=cap/length;}
                        int k=(py-baseY)*pitch+4*(px-start);
                        if(pixels[k+3]!=65535)continue;
                        if(field!=null){
                            int ox=(int)Math.Floor(px-dx)-start,oy=(int)Math.Floor(py-dy)-baseY;
                            double cover=field[k/4];
                            if(ox>=0&&oy>=0&&ox+1<span&&oy+1<last-baseY){
                                int o=oy*span+ox;
                                double fx0=px-dx-start-ox,fy0=py-dy-baseY-oy;
                                double top0=field[o]+fx0*(field[o+1]-field[o]);
                                double low0=field[o+span]+fx0*(field[o+span+1]-field[o+span]);
                                cover=Math.Max(cover,top0+fy0*(low0-top0));
                            }
                            // Attenuate displacement, not RGB. Crossfading shifted
                            // and stationary copies would produce a second rim.
                            // Close tiny fractional gaps in the protected core.
                            // Keep the original response outside the last tenth
                            // so that a soft outline can still move smoothly.
                            if(cover>.90){
                                double tail=Math.Min(1,(cover-.90)/.07);
                                cover+=(1-cover)*tail*tail*(3-2*tail);
                            }
                            double motion=1-protection*.01*cover;
                            if(motion<=0)continue;
                            dx*=motion;dy*=motion;
                        }
                        double sx=px-dx,sy=py-dy;
                        int ix=(int)Math.Floor(sx),iy=(int)Math.Floor(sy);
                        if(ix<start||ix+1>=end||iy<baseY||iy+1>=last)continue;
                        int q=(iy-baseY)*pitch+4*(ix-start);
                        if(pixels[q+3]!=65535||pixels[q+7]!=65535||pixels[q+pitch+3]!=65535||pixels[q+pitch+7]!=65535)continue;
                        double donor=Math.Min(Math.Min(coverage.At(ix,iy),coverage.At(ix+1,iy)),Math.Min(coverage.At(ix,iy+1),coverage.At(ix+1,iy+1)));
                        if(donor<=0)continue;
                        double mix=Math.Min(1,donor*2);
                        if(mix<=0)continue;
                        double fx=sx-ix,fy=sy-iy;
                        for(int c=0;c<3;c++){
                            double top=(1-fx)*pixels[q+c]+fx*pixels[q+4+c];
                            double low=(1-fx)*pixels[q+pitch+c]+fx*pixels[q+pitch+4+c];
                            double value=(1-fy)*top+fy*low;
                            row[4*(px-l)+c]=(ushort)Math.Round(pixels[k+c]+mix*(value-pixels[k+c]));
                        }
                        touched=true;
                    }
                    if(touched)output.WritePixels(new Int32Rect(l,py,right-l,1),row,row.Length*2,0);
                }
            }
            output.Freeze();return output;
        }
        // Feather a compact neighbourhood around ridge evidence in both directions.
        // Adjacent support bridges isolated gaps from glare or antialiased edges.
        private static void StrokeLines(ushort[] data,int w,int h,int unit,double core,double fall,float[] field,
            float[] work,int soften,double cx,double cy,double ux,double uy,double half,CancellationToken cancel)
        {
            int margin=6*unit;
            double reach=core+fall;
            // The marked centre is intentional. Look for weaker sunlit
            // filaments on the flanks of broad strokes, where they otherwise
            // follow the moving face. Narrow eyelid marks keep the old guard.
            double loose=Math.Min(1,Math.Max(0,(core/unit-2)*.5));
            double rim=Math.Max(.35*half,2*soften);
            for(int y=0;y<h;y++){
                cancel.ThrowIfCancellationRequested();
                for(int x=0;x<w;x++){
                    int p=y*w+x;
                    double end=loose*Math.Min(1,Math.Max(0,(Math.Abs((x-cx)*ux+(y-cy)*uy)-.62*half)/rim));
                    double v=x<margin||y<margin||x+margin>=w||y+margin>=h?0:
                        StrokeRidge(data,4*p,4*w,unit,end)*reach;
                    if(x>0)v=Math.Max(v,field[p-1]-1);
                    if(y>0){
                        v=Math.Max(v,field[p-w]-1);
                        if(x>0)v=Math.Max(v,field[p-w-1]-1.4142);
                        if(x+1<w)v=Math.Max(v,field[p-w+1]-1.4142);
                    }
                    field[p]=(float)v;
                }
            }
            for(int y=h-1;y>=0;y--){
                for(int x=w-1;x>=0;x--){
                    int p=y*w+x;
                    double v=field[p];
                    if(x+1<w)v=Math.Max(v,field[p+1]-1);
                    if(y+1<h){
                        v=Math.Max(v,field[p+w]-1);
                        if(x>0)v=Math.Max(v,field[p+w-1]-1.4142);
                        if(x+1<w)v=Math.Max(v,field[p+w+1]-1.4142);
                    }
                    field[p]=(float)v;
                }
            }
            for(int i=0;i<w*h;i++){
                double v=Math.Min(1,field[i]/fall);
                field[i]=(float)(v*v*(3-2*v));
            }
            // Filter the guard, never the photograph. A jagged map of individual
            // strands turns a smooth displacement into a row of kinks in the lid.
            int side=2*soften+1;
            for(int y=0;y<h;y++){
                int first=y*w;
                double sum=0;
                for(int x=-soften;x<w;x++){
                    if(x+soften<w)sum+=field[first+x+soften];
                    if(x>soften)sum-=field[first+x-soften-1];
                    if(x>=0)work[first+x]=(float)(sum/side);
                }
            }
            for(int x=0;x<w;x++){
                double sum=0;
                for(int y=-soften;y<h;y++){
                    if(y+soften<h)sum+=work[(y+soften)*w+x];
                    if(y>soften)sum-=work[(y-soften-1)*w+x];
                    if(y>=0){
                        double v=Math.Min(1,Math.Max(0,sum/(.78*side)));
                        field[y*w+x]=(float)(v*v*(3-2*v));
                    }
                }
            }
        }
        private static double StrokeLight(ushort[] data,int k)
        {
            return (data[k]+2.0*data[k+1]+data[k+2])/(4*65535.0);
        }
        // A frame, fine chain or rim-lit hair must carry the same signed
        // contrast on both sides and along the line, not just at a single dot.
        private static double StrokeRidge(ushort[] data,int k,int pitch,int unit,double end)
        {
            double best=0;
            for(int i=0;i<4;i++){
                int tangent=(i==0?4:i==1?pitch:i==2?pitch+4:pitch-4)*unit;
                int normal=(i==0?pitch:i==1?4:i==2?pitch-4:pitch+4)*unit;
                for(int radius=1;radius<=3;radius++){
                    double m=1,n=1;
                    for(int j=-3;j<=3;j+=3){
                        int p=k+j*tangent;
                        double y=StrokeLight(data,p);
                        double a=y-StrokeLight(data,p+radius*normal),b=y-StrokeLight(data,p-radius*normal);
                        m=Math.Min(m,Math.Min(a,b));n=Math.Min(n,Math.Min(-a,-b));
                    }
                    best=Math.Max(best,Math.Max(m,n));
                }
            }
            // A rim-lit curl or a braided chain is rarely horizontal, vertical
            // or diagonal. Follow the same signed ridge at intermediate slopes.
            // The middle and both endpoints need a local contrast, so isolated
            // pores cannot by themselves seed a broad zone of fixed pixels.
            if(best<.157){
                double middle=StrokeLight(data,k);
                for(int i=0;i<2;i++){
                    int t=(i==0?pitch:4)*unit,n=(i==0?4:pitch)*unit;
                    for(int radius=1;radius<=3;radius++){
                        int side=radius*n;
                        double low=middle-StrokeLight(data,k-side),high=middle-StrokeLight(data,k+side);
                        if(low*high<=0)continue;
                        double m=Math.Min(Math.Abs(low),Math.Abs(high));
                        if(m<.025)continue;
                        int sign=low<0?-1:1;
                        for(int j=-2;j<=2;j++){
                            if(j==0)continue;
                            int step=3*t+j*n;
                            double a=StrokeLight(data,k-step),b=StrokeLight(data,k+step);
                            double c=Math.Min(m,Math.Min(sign*(a-StrokeLight(data,k-step-side)),sign*(a-StrokeLight(data,k-step+side))));
                            if(c<=0)continue;
                            c=Math.Min(c,Math.Min(sign*(b-StrokeLight(data,k+step-side)),sign*(b-StrokeLight(data,k+step+side))));
                            best=Math.Max(best,c);
                        }
                    }
                }
            }
            // A sunlit curl can turn within the six-sample span above. A short
            // bright ridge is useful only with signed support on both sides
            // of its centre and at both neighbouring positions. A broad light
            // transition or isolated glint then has no effect on the field.
            if(best<.134&&end>0){
                double middle=StrokeLight(data,k);
                // Taper out in deep shadow and white cloth to avoid freezing
                // skin pores, reflective fabric and isolated hot pixels.
                double signal=end*Math.Min(1,Math.Min((middle-.31)/.12,(.78-middle)/.13));
                for(int i=0;i<2&&signal>0;i++){
                    int t=(i==0?pitch:4)*unit,n=(i==0?4:pitch)*unit;
                    int side=2*n;
                    double center=middle-Math.Max(StrokeLight(data,k-side),StrokeLight(data,k+side));
                    if(center<.047)continue;
                    for(int j=-2;j<=2;j++){
                        int step=2*t+j*n;
                        double a=StrokeLight(data,k-step)-Math.Max(StrokeLight(data,k-step-side),StrokeLight(data,k-step+side));
                        if(a<.014)continue;
                        double b=StrokeLight(data,k+step)-Math.Max(StrokeLight(data,k+step-side),StrokeLight(data,k+step+side));
                        if(b<.014)continue;
                        double supported=Math.Min(center,Math.Min(a,b)*.5+.25*(a+b));
                        best=Math.Max(best,1.65*signal*supported);
                    }
                }
            }
            double v=Math.Min(1,Math.Max(0,(best-.030)/.104));
            return v*v*(3-2*v);
        }
    }
}
