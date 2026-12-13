#if !STABLE
using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class BodyEdits
    {
        // A seated subject may have a walking stick or the straight leg
        // of a chair in the same mask as the trousers. Look for a narrow,
        // persistent pair of opposite edges spanning *both* joints.
        private sealed class LegSupport
        {
            internal double X,Y,Slope,Start,End,Radius;
            internal double Weight(V position)
            {
                double d=Math.Abs(position.X-X-Slope*(position.Y-Y));
                double outside=Math.Max(0,Math.Max(Start-position.Y,position.Y-End));
                return Smooth((Math.Max(d,outside)-Radius)/Radius);
            }
        }

        private static LegSupport FindLegSupport(BitmapSource image,BodyGeometry pose,V[] points)
        {
            if(image==null||pose.Legacy||!pose.Visible[25]||!pose.Visible[26])return null;
            int joint=points[25].Y>points[26].Y?25:26;
            if(!pose.HasBone(joint,joint+2))return null;
            V knee=points[joint],bone=points[joint+2]-knee;
            double breadth=(points[11]-points[12]).Length;
            if(breadth<32||Math.Abs(points[25].Y-points[26].Y)<.46*breadth||
               bone.Y<.42*breadth||Math.Abs(bone.X)>.45*bone.Y)return null;

            int w=image.PixelWidth,h=image.PixelHeight;
            int start=(int)Math.Round(knee.Y-.34*bone.Y),end=(int)Math.Round(knee.Y+1.23*bone.Y);
            if(start<0||end>=h||end-start<45)return null;
            const int count=67;
            int pad=Math.Max(1,(int)Math.Round(.015*breadth));
            int distance=(int)Math.Ceiling(.43*breadth+.18*bone.Y)+pad+2;
            int width=Math.Min(2*distance+1,w);
            var row=new ushort[width*4];
            var data=new double[count,width];
            var centres=new double[count];
            var ys=new int[count];
            BitmapSource source=image.Format==PixelFormats.Rgba64?image:
                new FormatConvertedBitmap(image,PixelFormats.Rgba64,null,0);
            for(int i=0;i<count;i++){
                int y=start+(int)Math.Round((end-start)*i/(count-1.0));
                double centre=knee.X+bone.X*(y-knee.Y)/bone.Y;
                int left=Math.Max(0,Math.Min(w-width,(int)Math.Round(centre)-distance));
                source.CopyPixels(new Int32Rect(left,y,width,1),row,width*8,0);
                centres[i]=centre-left;
                ys[i]=y;
                for(int x=pad;x<width-pad;x++){
                    int a=4*(x-pad),b=4*(x+pad);
                    if(row[a+3]!=65535||row[b+3]!=65535)continue;
                    data[i,x]=Luma(row,b)-Luma(row,a);
                }
            }

            LegSupport best=null;
            double strongest=0;
            double step=Math.Max(1,.006*breadth);
            for(int slope=-7;slope<=7;slope++){
                double delta=slope*.02;
                for(double offset=-.43*breadth;offset<=.43*breadth;offset+=step){
                    if(Math.Abs(offset)<.065*breadth)continue;
                    int positive=0,negative=0;
                    double a=0,b=0;
                    for(int i=0;i<count;i++){
                        int x=(int)Math.Round(centres[i]+offset+delta*(ys[i]-knee.Y));
                        if(x<0||x>=width)continue;
                        double g=data[i,x];
                        if(g>.09){positive++;a+=Math.Min(g,.22);}
                        if(g<-.09){negative++;b+=Math.Min(-g,.22);}
                    }
                    int direction=positive>=negative?1:-1;
                    double score=direction==1?a:b;
                    if(Math.Max(positive,negative)<.72*count||score<.11*count||score<=strongest)continue;
                    // The other side must be close and parallel. Reject a
                    // single long fold or an isolated edge of the subject.
                    for(int s=-1;s<=1;s+=2){
                        int hits=0;
                        for(int i=0;i<count;i++){
                            int x=(int)Math.Round(centres[i]+offset+delta*(ys[i]-knee.Y));
                            for(int k=pad;k<=4*pad;k++){
                                int j=x+s*k;
                                if(j>=0&&j<width&&data[i,j]*direction<-.09){hits++;break;}
                            }
                        }
                        if(hits<.65*count)continue;
                        strongest=score;
                        best=new LegSupport{X=knee.X+offset+s*pad,Y=knee.Y,Slope=bone.X/bone.Y+delta,
                            Start=start-.27*bone.Y,End=end,Radius=.102*breadth+Math.Max(w,h)/319.0};
                        break;
                    }
                }
            }
            return best;
        }
    }
}
#endif
