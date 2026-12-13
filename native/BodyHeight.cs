#if !STABLE
using System;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class BodyEdits
    {
        // A single subject only. Move complete scanlines to avoid bending
        // horizontal architectural seams around a raised silhouette. Between
        // shoulders and ankles the inverse map is affine. Head and shoulders
        // move together, shoes and ground keep their original rows.
        private sealed class HeightEdit
        {
            internal readonly double MaxShift;
            private readonly double ankle, shoulder, headroom;
            internal HeightEdit(BodyGeometry person,int height,double strength)
            {
                var points=person.Points;
                shoulder=Math.Max(points[11].Y,points[12].Y)*height;
                ankle=Math.Min(points[27].Y,points[28].Y)*height;
                double span=ankle-shoulder;
                shoulder+=span*.065;
                ankle-=span*.073;
                headroom=Math.Max(0,person.Top*height-.05*span);
                // When the crown touches the frame, limit any extra crop.
                double limit=.055*points[0].Y*height;
                MaxShift=strength*Math.Max(0,Math.Min(span*.038,Math.Max(.18*headroom,limit)));
            }
            internal double Shift(int y)
            {
                if(y>=ankle)return 0;
                double t=Math.Min(1,(ankle-y)/Math.Max(1,ankle-shoulder));
                if(y<headroom&&headroom>MaxShift*5)
                    t*=Smooth(y/headroom);
                return t*MaxShift;
            }
        }

        private static BitmapSource ApplyHeight(BitmapSource source,HeightEdit edit,
            Func<int,int,double> protect,BodyGuard guard,CancellationToken cancel)
        {
            int w=source.PixelWidth,h=source.PixelHeight;
            int halo=(int)Math.Ceiling(edit.MaxShift)+1;
            var output=new WriteableBitmap(source);
            for(int top=0;top<h;top+=48){
                int count=Math.Min(48,h-top),size=Math.Min(h-top,count+halo);
                var input=new ushort[w*size*4];var rows=new ushort[w*count*4];
                source.CopyPixels(new Int32Rect(0,top,w,size),input,w*8,0);
                Array.Copy(input,rows,rows.Length);
                for(int y=top;y<top+count;y++){
                    cancel.ThrowIfCancellationRequested();
                    double shift=edit.Shift(y);
                    if(shift<.001)continue;
                    // Unguarded rows have a single vertical fractional
                    // phase. Interpolate only two samples. Transparent
                    // transitions still use the premultiplied sampler.
                    if(guard==null&&protect==null){
                        double sy=Math.Min(h-1,y+shift)-top;
                        int row=(int)sy, next=Math.Min(row+1,size-1);
                        double fraction=sy-row;
                        int dst=(y-top)*w*4,i=row*w*4,j=next*w*4;
                        for(int x=0;x<w;x++,dst+=4,i+=4,j+=4){
                            if(input[i+3]!=input[j+3]){
                                Bilinear(input,w,x,sy,size,rows,dst);
                                continue;
                            }
                            for(int c=0;c<3;c++)rows[dst+c]=(ushort)(
                                input[i+c]*(1-fraction)+input[j+c]*fraction+.5);
                            rows[dst+3]=input[i+3];
                        }
                        continue;
                    }
                    for(int x=0;x<w;x++){
                        double move=shift;
                        if(guard!=null)move*=1-guard.At(x,y);
                        else if(protect!=null)move*=1-protect(x,y);
                        double sx=x,sy=Math.Min(h-1,y+move);
                        if(guard!=null)guard.LimitLine(x,y,ref sx,ref sy);
                        if(sy-y<.001||guard!=null&&guard.SamplesProtected(sx,sy))continue;
                        Bilinear(input,w,sx,sy-top,size,rows,((y-top)*w+x)*4);
                    }
                }
                output.WritePixels(new Int32Rect(0,top,w,count),rows,w*8,0);
            }
            output.Freeze();
            return output;
        }
    }
}
#endif
