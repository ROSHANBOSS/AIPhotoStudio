#if !STABLE
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class BodyEdits
    {
        // Colour and garment layout do not depend on slider strength. Bind observations
        // to the exact immutable input raster and person so edits earlier in the stack
        // cannot reuse patches detected on the wrong image.
        private sealed class GarmentDetails
        {
            private static readonly ConditionalWeakTable<BitmapSource,ConditionalWeakTable<BodyGeometry,GarmentDetails>> Observations=
                new ConditionalWeakTable<BitmapSource,ConditionalWeakTable<BodyGeometry,GarmentDetails>>();
            internal readonly LayeredWaist Layers;
            internal readonly PerforatedPanel Panel;
            internal readonly ClosedHem Hem;
            private readonly Rect[] patches;
            private readonly double feather;

            internal static GarmentDetails Read(BitmapSource image,BodyGeometry pose,V[] points)
            {
                if(!image.IsFrozen)return new GarmentDetails(image,pose,points);
                return Observations.GetOrCreateValue(image).GetValue(pose,p=>new GarmentDetails(image,p,points));
            }
            private GarmentDetails(BitmapSource image,BodyGeometry pose,V[] points)
            {
                Layers=LayeredWaist.Detect(image,pose,points);
                V shoulder=(points[11]+points[12])*.5,hip=(points[23]+points[24])*.5;
                double breadth=(points[11]-points[12]).Length;
                Panel=PerforatedPanel.Detect(image,shoulder,hip,breadth);
                if(Panel!=null&&!Panel.HasOpening)Hem=ClosedHem.Detect(image,hip,breadth);
                feather=Math.Max(3,.11*breadth);
                patches=FindPatches(image,shoulder,hip,breadth);
            }
            internal V PreservePatches(V q,V shift)
            {
                if(patches.Length==0||(shift.X==0&&shift.Y==0))return shift;
                double weight=1;
                foreach(Rect box in patches){
                    double dx=Math.Max(0,Math.Max(box.Left-q.X,q.X-box.Right));
                    double dy=Math.Max(0,Math.Max(box.Top-q.Y,q.Y-box.Bottom));
                    if(dx<feather&&dy<feather)weight=Math.Min(weight,Smooth(Math.Sqrt(dx*dx+dy*dy)/feather));
                }
                return shift*weight;
            }

            private static Rect[] FindPatches(BitmapSource image,V shoulder,V hip,double breadth)
            {
                // A compact multitone island surrounded by one dominant fabric is a
                // candidate for a sewn badge or lettering. Open/plaid textiles rarely
                // have a reliable surrounding colour. Leave these to the manual guard.
                var found=new List<Rect>();
                double torsoHeight=hip.Y-shoulder.Y;
                if(breadth<48||torsoHeight<.6*breadth||torsoHeight>3*breadth||Math.Abs(hip.X-shoulder.X)>.60*breadth)return found.ToArray();
                int left=Math.Max(0,(int)Math.Round(shoulder.X-.72*breadth)),right=Math.Min(image.PixelWidth,(int)Math.Round(shoulder.X+.72*breadth));
                int top=Math.Max(0,(int)Math.Round(shoulder.Y-.12*breadth)),bottom=Math.Min(image.PixelHeight,(int)Math.Round(hip.Y+.05*breadth));
                if(right-left<16||bottom-top<16)return found.ToArray();
                var crop=new CroppedBitmap(image,new Int32Rect(left,top,right-left,bottom-top));
                double scale=108/breadth;
                var small=new TransformedBitmap(crop,new ScaleTransform(scale,scale));
                var rgb=new FormatConvertedBitmap(small,PixelFormats.Bgra32,null,0);
                int w=rgb.PixelWidth,h=rgb.PixelHeight;
                var pixels=new byte[w*h*4];rgb.CopyPixels(pixels,w*4,0);
                var hues=new int[w*h];var votes=new int[24];int total=0;
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                    int i=y*w+x,k=i*4;
                    hues[i]=-1;
                    if(Math.Abs(x-.5*w)>=44||y<=16||y>=.88*h)continue;
                    total++;
                    int r=pixels[k+2],g=pixels[k+1],b=pixels[k],high=Math.Max(r,Math.Max(g,b)),low=Math.Min(r,Math.Min(g,b));
                    if(high-low<=.38*Math.Max(32,high))continue;
                    int bin=Math.Min(23,(int)(System.Drawing.Color.FromArgb(r,g,b).GetHue()/15));
                    hues[i]=bin;votes[bin]++;
                }
                if(total<30)return found.ToArray();
                int dominant=0,largest=0;
                for(int i=0;i<24;i++){
                    int count=votes[(i+23)%24]+votes[i]+votes[(i+1)%24];
                    if(count>largest){largest=count;dominant=i;}
                }
                if(largest<.32*total)return found.ToArray();
                var rs=new List<double>();var gs=new List<double>();
                for(int i=0;i<hues.Length;i++){
                    int d=Math.Abs(hues[i]-dominant);
                    if(hues[i]<0||Math.Min(d,24-d)>1)continue;
                    int k=4*i;double sum=1+pixels[k]+pixels[k+1]+pixels[k+2];
                    rs.Add(pixels[k+2]/sum);gs.Add(pixels[k+1]/sum);
                }
                rs.Sort();gs.Sort();
                double red=rs[rs.Count/2],green=gs[gs.Count/2];int fabricCount=0;
                var islands=new bool[w*h];
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                    int i=y*w+x,k=i*4;double sum=1+pixels[k]+pixels[k+1]+pixels[k+2];
                    double dr=pixels[k+2]/sum-red,dg=pixels[k+1]/sum-green;
                    bool fabric=Math.Max(Math.Abs(dr+dg),Math.Max(Math.Abs(dr),Math.Abs(dg)))<.111&&Math.Max(pixels[k],Math.Max(pixels[k+1],pixels[k+2]))>32;
                    islands[i]=!fabric;
                    if(fabric&&Math.Abs(x-.5*w)<44&&y>16&&y<.88*h)fabricCount++;
                }
                if(fabricCount<.52*total)return found.ToArray();
                // Join fine embroidery, then split thin seams joining a patch to a
                // larger foreground object. Integral sums make each pass linear.
                islands=Morph(Morph(islands,w,h,1,true),w,h,1,false);
                islands=Morph(Morph(islands,w,h,3,false),w,h,3,true);
                var queue=new int[w*h];var lum=new int[256];int[] neighbors={-1,1,-w,w};
                double sx=(double)(right-left)/w,sy=(double)(bottom-top)/h;
                for(int seed=0;seed<islands.Length;seed++){
                    if(!islands[seed])continue;
                    islands[seed]=false;queue[0]=seed;
                    int head=0,size=1,x0=w,y0=h,x1=0,y1=0;
                    Array.Clear(lum,0,lum.Length);
                    while(head<size){
                        int i=queue[head++],x=i%w,y=i/w,k=i*4;
                        x0=Math.Min(x0,x);y0=Math.Min(y0,y);x1=Math.Max(x1,x);y1=Math.Max(y1,y);
                        lum[Math.Max(pixels[k],Math.Max(pixels[k+1],pixels[k+2]))]++;
                        foreach(int step in neighbors){
                            int j=i+step;
                            if(j<0||j>=islands.Length||step==-1&&x==0||step==1&&x+1==w||!islands[j])continue;
                            islands[j]=false;queue[size++]=j;
                        }
                    }
                    int ww=x1-x0+1,hh=y1-y0+1;
                    if(x0<2||y0<2||x1>=w-2||y1>=h-2||ww<12||ww>56||hh<9||hh>44||ww<.55*hh||ww>3.5*hh||size<.58*ww*hh)continue;
                    int low=Percentile(lum,.10*size),high=Percentile(lum,.90*size);
                    if(high-low<72)continue;
                    Rect box=new Rect(left+x0*sx,top+y0*sy,ww*sx,hh*sy);
                    box.Inflate(.037*breadth,.037*breadth);found.Add(box);
                }
                return found.ToArray();
            }

            private static int Percentile(int[] counts,double rank)
            {
                int seen=0;
                for(int i=0;i<counts.Length;i++){
                    seen+=counts[i];
                    if(seen>=rank)return i;
                }
                return counts.Length-1;
            }

            private static bool[] Morph(bool[] input,int w,int h,int radius,bool expand)
            {
                int stride=w+1;var sums=new int[stride*(h+1)];
                for(int y=0;y<h;y++){
                    int row=0;
                    for(int x=0;x<w;x++){if(input[y*w+x])row++;sums[(y+1)*stride+x+1]=row+sums[y*stride+x+1];}
                }
                var result=new bool[w*h];int area=(2*radius+1)*(2*radius+1);
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                    int a=Math.Max(0,x-radius),b=Math.Min(w,x+radius+1),c=Math.Max(0,y-radius),d=Math.Min(h,y+radius+1);
                    int count=sums[d*stride+b]-sums[c*stride+b]-sums[d*stride+a]+sums[c*stride+a];
                    result[y*w+x]=expand?count>0:count==area;
                }
                return result;
            }
        }
    }
}
#endif
