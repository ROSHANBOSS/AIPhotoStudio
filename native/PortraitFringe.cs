using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    // Only use this field when a continuous dark mass actually covers the
    // unobserved eye. A skin-coloured hand still needs the geometric fallback.
    internal sealed class PortraitFringe
    {
        private readonly int left,top,w,h;
        private readonly double scale;
        private readonly float[] coverage;
        private PortraitFringe(int x,int y,int width,int height,double ratio,float[] values)
        {
            left=x;top=y;w=width;h=height;scale=ratio;coverage=values;
        }
        internal static PortraitFringe Find(BitmapSource image,FaceMesh face,CancellationToken cancel)
        {
            int bits=face.EyeBits&3;
            if(bits!=1&&bits!=2)return null;
            int width=image.PixelWidth,height=image.PixelHeight;
            var b=face.Box;
            int left=Math.Max(0,(int)(b.x*width)),top=Math.Max(0,(int)(b.y*height));
            int right=Math.Min(width,(int)Math.Ceiling((b.x+b.w)*width)),bottom=Math.Min(height,(int)Math.Ceiling((b.y+b.h)*height));
            double scale=Math.Min(1,224d/(right-left));
            var crop=new CroppedBitmap(image,new Int32Rect(left,top,right-left,bottom-top));
            var thumb=new TransformedBitmap(crop,new ScaleTransform(scale,scale));
            var luma=new FormatConvertedBitmap(thumb,PixelFormats.Gray8,null,0);
            int w=luma.PixelWidth,h=luma.PixelHeight;
            if(w<16||h<16)return null;
            var light=new byte[w*h];luma.CopyPixels(light,w,0);
            Func<int,int> anchor=k=>Math.Max(0,Math.Min(w-1,(int)((face.Points[k].X*width-left)*scale)))+
                w*Math.Max(0,Math.Min(h-1,(int)((face.Points[k].Y*height-top)*scale)));
            int radius=Math.Max(1,(int)Math.Round(.038*w));
            var sample=new byte[(2*radius+1)*(2*radius+1)];
            Func<int,int> median=k=>{
                int at=anchor(k),count=0,x=at%w,y=at/w;
                for(int j=Math.Max(0,y-radius);j<=Math.Min(h-1,y+radius);j++)
                    for(int i=Math.Max(0,x-radius);i<=Math.Min(w-1,x+radius);i++)sample[count++]=light[j*w+i];
                Array.Sort(sample,0,count);
                return sample[count/2];
            };
            int[] skin={median(4),median(205),median(425),median(9),median(152)};
            Array.Sort(skin);
            int reference=skin[3],hidden=bits==1?473:468;
            if(reference<16||median(hidden)>.97*reference)return null;
            int limit=(int)(.83*reference);
            var mask=new float[w*h];var queue=new int[w*h];int head=0,countVisited=0;
            Action<int> add=i=>{if(mask[i]==0&&light[i]<=limit){mask[i]=1;queue[countVisited++]=i;}};
            for(int x=0;x<w;x++)add(x);
            for(int y=0;y<h*.65;y++){add(y*w);add(y*w+w-1);}
            while(head<countVisited){
                if((head&2047)==0)cancel.ThrowIfCancellationRequested();
                int pos=queue[head++],x=pos%w;
                if(x>0)add(pos-1);if(x+1<w)add(pos+1);
                if(pos>=w)add(pos-w);if(pos+w<mask.Length)add(pos+w);
            }
            // Verify coverage on both sides of the predicted hidden lid. A
            // single dark pupil, brow or crease does not establish an occluder.
            int center=anchor(hidden),support=0,total=0,r=2*radius;
            double across=0,down=0;
            for(int y=Math.Max(2,center/w-r);y<=Math.Min(h-3,center/w+r);y++)
                for(int x=Math.Max(2,center%w-r);x<=Math.Min(w-3,center%w+r);x++){
                    int i=y*w+x;
                    if(mask[i]>0)support++;total++;
                    across+=Math.Abs(light[i-2]-light[i+2]);
                    down+=Math.Abs(light[i-2*w]-light[i+2*w]);
                }
            // Long falling strands have more change across them than down them.
            // Horizontal fingers can also cast a continuous dark shadow.
            if(total==0||support<.55*total||across<1.20*down)return null;
            // Cover small intervening highlights without treating an isolated
            // dark freckle as hair. Distance is measured only to the connected mass.
            for(int i=0;i<mask.Length;i++)mask[i]=mask[i]>0?0:10000;
            for(int i=0;i<mask.Length;i++){
                if(i%w>0)mask[i]=Math.Min(mask[i],mask[i-1]+1);
                if(i>=w)mask[i]=Math.Min(mask[i],mask[i-w]+1);
            }
            for(int i=mask.Length-1;i>=0;i--){
                if(i%w+1<w)mask[i]=Math.Min(mask[i],mask[i+1]+1);
                if(i+w<mask.Length)mask[i]=Math.Min(mask[i],mask[i+w]+1);
            }
            for(int i=0;i<mask.Length;i++)
                mask[i]=(float)PortraitRegion.Ease((.032*w-mask[i])/Math.Max(1,.020*w));
            return new PortraitFringe(left,top,w,h,scale,mask);
        }
        internal double At(double x,double y)
        {
            double px=(x-left+.5)*scale-.5,py=(y-top+.5)*scale-.5;
            if(px<0||py<0||px>=w-1||py>=h-1)return 0;
            int ix=(int)px,iy=(int)py,i=iy*w+ix;double a=px-ix,b=py-iy;
            return ((1-a)*coverage[i]+a*coverage[i+1])*(1-b)+((1-a)*coverage[i+w]+a*coverage[i+w+1])*b;
        }
    }
}
