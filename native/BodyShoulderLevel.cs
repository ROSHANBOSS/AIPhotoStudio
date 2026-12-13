#if !STABLE
using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class BodyEdits
    {
        private static BitmapSource ApplyDrawnShoulders(BitmapSource image,LocalEdits.AreaMark[] marks,LocalEdits.Stroke[] brushes,CancellationToken cancel)
        {
            int w=image.PixelWidth,h=image.PixelHeight;
            if(w<3||h<3)return image;
            var protectedStrokes=brushes!=null&&brushes.Any(s=>s.kind=="protect")?LocalEdits.RepairCoverage(w,h,brushes,true,cancel):null;
            var guards=marks.Where(m=>!m.WaistContour&&!m.ShoulderLevel&&m.kind!="redactRect").ToArray();
            var guard=guards.Length>0||protectedStrokes!=null?new BodyGuard(guards,w,h,protectedStrokes,cancel):null;
            if(image.Format!=PixelFormats.Rgba64)image=new FormatConvertedBitmap(image,PixelFormats.Rgba64,null,0);
            var output=new WriteableBitmap(image);
            foreach(var mark in marks.OfType<LocalEdits.ContourMark>().Where(m=>m.ShoulderLevel&&m.amount>0)){
                var left=mark.points[0];var right=mark.points[1];
                double span=Math.Abs(right.x-left.x)*w;
                double level=Math.Max(-.11*span,Math.Min(.11*span,(right.y-left.y)*h*.5))*mark.amount/100;
                // Independent compact fields leave the centre of the neck and adjacent people fixed.
                double rx=.34*span,ry=.34*span;
                for(int side=0;side<2;side++){
                    var p=side==0?left:right;
                    double cx=p.x*w-.5,cy=p.y*h-.5,shift=side==0?level:-level;
                    if(Math.Abs(shift)<.005)continue;
                    double destY=cy+shift;
                    int x0=Math.Max(0,(int)Math.Floor(cx-rx)),x1=Math.Min(w,(int)Math.Ceiling(cx+rx)+1);
                    int y0=Math.Max(0,(int)Math.Floor(destY-ry-Math.Abs(shift))-1),y1=Math.Min(h,(int)Math.Ceiling(destY+ry+Math.Abs(shift))+2);
                    int width=x1-x0,height=y1-y0;
                    if(width<2||height<2)continue;
                    var rect=new Int32Rect(x0,y0,width,height);var input=new ushort[width*height*4];
                    output.CopyPixels(rect,input,width*8,0);var dest=(ushort[])input.Clone();
                    for(int y=y0;y<y1;y++){
                        cancel.ThrowIfCancellationRequested();
                        for(int x=x0;x<x1;x++){
                            double dx=(x-cx)/rx,dy=(y-destY)/ry,r=dx*dx+dy*dy;
                            if(r>=1)continue;
                            double sx=x,sy=y-shift*Smooth(1-r);
                            if(guard!=null){sy+=(y-sy)*guard.At(x,y);guard.LimitLine(x,y,ref sx,ref sy);}
                            if(Math.Abs(sy-y)<.006||guard!=null&&guard.SamplesProtected(sx,sy))continue;
                            Bilinear(input,width,x-x0,Math.Max(0,Math.Min(height-1,sy-y0)),height,dest,4*((y-y0)*width+x-x0));
                        }
                    }
                    output.WritePixels(rect,dest,width*8,0);
                }
            }
            output.Freeze();return output;
        }
    }
}
#endif
