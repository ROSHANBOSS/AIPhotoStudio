using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class LocalEdits
    {
        internal static Func<int,int,double> BodyClothCoverage(MaskSet set,int person,int w,int h,CancellationToken cancel)
        {
            if(set==null)return null;
            var grids=set.layers.Where(layer=>layer.kind=="clothes"&&(!layer.person.HasValue||layer.person==person))
                .Select(layer=>CoverageGrid(set,layer.slot,w,h,cancel,false)).ToArray();
            if(grids.Length==0)return null;
            return (x,y)=>{
                double visible=0;
                foreach(var grid in grids)visible=Math.Max(visible,grid.At(grid.Mask,x,y)*(1-grid.At(grid.Protect,x,y)));
                return visible;
            };
        }
    }

    public static partial class BodyEdits
    {
        private sealed class SurfaceAdjustment
        {
            private readonly BodyGeometry pose;
            private readonly V[] points;
            private readonly V shoulder, spine, down;
            private readonly double shoulderWidth, hipWidth, handLevel, clothLevel;
            private readonly bool[] hands;
            private readonly bool[] forearms;
            private Func<int,int,double> clothMask;
            private bool colour;
#if !STABLE
            private double fabricWhite;
            private bool dyedCloth;
#endif
            internal readonly int Step;

            internal SurfaceAdjustment(BodyGeometry pose,int w,int h,double hand,double cloth)
            {
                this.pose=pose; handLevel=hand; clothLevel=cloth;
                points=pose.Points.Select(p=>new V(p.X*w-.5,p.Y*h-.5)).ToArray();
                hands=new[]{hand!=0&&pose.HasPalm(0),hand!=0&&pose.HasPalm(1)};
                forearms=new[]{pose.HasBone(13,15),pose.HasBone(14,16)};
                shoulder=(points[11]+points[12])*.5;
                spine=(points[23]+points[24])*.5-shoulder;down=spine.Unit;
                shoulderWidth=(points[11]-points[12]).Length;
                hipWidth=(points[23]-points[24]).Length;
                Step=Math.Max(2,Math.Min(42,(int)Math.Round(shoulderWidth*.024)));
            }

            internal void Prepare(BitmapSource image,Func<int,int,double> garment)
            {
                clothMask=garment;
                int w=image.PixelWidth,h=image.PixelHeight;
                int l=Math.Max(0,(int)(pose.Box.x*w)),r=Math.Min(w,(int)Math.Ceiling((pose.Box.x+pose.Box.w)*w));
                if(r<=l)return;
                var row=new ushort[(r-l)*4];int colourful=0,inside=0;
#if !STABLE
                int white=0,dyed=0;
#endif
                for(int j=1;j<=12;j++)
                {
                    int y=Math.Max(0,Math.Min(h-1,(int)((pose.Box.y+pose.Box.h*j/13)*h)));
                    image.CopyPixels(new Int32Rect(l,y,r-l,1),row,(r-l)*8,0);
                    for(int x=l;x<r;x+=Math.Max(1,(r-l)/32))
                    {
                        if(BodyAssets.Probability(pose.Mask,(x+.5)/w,(y+.5)/h)<.75)continue;
                        int i=(x-l)*4;
#if !STABLE
                        if(Math.Min(row[i],Math.Min(row[i+1],row[i+2]))>190*257)white++;
                        if(row[i]>46*257&&row[i]>3*row[i+1]&&row[i]>2*row[i+2])dyed++;
#endif
                        if(Math.Max(row[i],Math.Max(row[i+1],row[i+2]))-Math.Min(row[i],Math.Min(row[i+1],row[i+2]))>2600)colourful++;
                        inside++;
                    }
                }
                colour=colourful>Math.Max(2,inside*.06);
#if !STABLE
                fabricWhite=Smooth(((double)white/Math.Max(1,inside)-.08)/.15);
                // A narrow coloured belt on a light print must not
                // classify the entire garment as saturated cloth.
                dyedCloth=dyed>Math.Max(5,.045*inside);
                PrepareFabric(image);
#endif
            }

            private static double BoneDistance(V q,V a,V b)
            {
                V line=b-a;
                double t=Math.Max(0,Math.Min(1,(q-a).Dot(line)/Math.Max(.0001,line.Dot(line))));
                return (q-a-line*t).Length;
            }

            private double Palm(V q,int side)
            {
                V wrist=points[15+side],fingers=(points[17+side]+points[19+side])*.5;
                V axis=fingers-wrist;
                if(axis.Length<2)return 0;
                V relative=q-wrist;
                double along=relative.Dot(axis.Unit)/axis.Length;
                // Stop short of distal fingers, nails and the watch band at the wrist.
                double across=Math.Abs(relative.Dot(axis.Unit.Normal));
                double radius=Math.Max(axis.Length*.23,(points[17+side]-points[19+side]).Length*.49);
                return Smooth((along-.06)/.21)*Smooth((.91-along)/.22)*Smooth((radius-across)/(.45*radius));
            }

            private double Cloth(V q)
            {
                V relative=q-shoulder;
                double t=relative.Dot(down)/Math.Max(1,spine.Length);
                if(t<=.20||t>=.95)return 0;
                double width=(1-t)*shoulderWidth+t*hipWidth;
                double weight=Smooth((t-.20)/.12)*Smooth((.95-t)/.14)*
                    Smooth((.51*width-Math.Abs(relative.Dot(down.Normal)))/(.14*width));
                for(int side=0;side<2&&weight>0;side++)
                {
                    if(!forearms[side])continue;
                    double arm=BoneDistance(q,points[13+side],points[15+side]);
                    weight*=Smooth((arm-.15*shoulderWidth)/(.08*shoulderWidth));
                }
                return weight;
            }

            private static double Skin(ushort[] src,int i)
            {
                double r=src[i]/65535.0,g=src[i+1]/65535.0,b=src[i+2]/65535.0;
                double y=.299*r+.587*g+.114*b,cb=.5+.564*(b-y),cr=.5+.713*(r-y);
                return Smooth((cb-.24)/.07)*Smooth((.562-cb)/.06)*Smooth((cr-.49)/.038)*
                    Smooth((.79-cr)/.09)*Smooth((y-.025)/.08)*Smooth((.99-y)/.08);
            }

#if !STABLE
            // A bright fabric panel can contain a large transfer print.
            // Keep white gaps inside lettering with their surrounding ink.
            // A coarse distance field avoids inspecting a large neighbourhood
            // at every output pixel. Only sample the chest, not the face.
            private int inkX,inkY,inkW,inkH;
            private byte[] ink;
            private void PrepareFabric(BitmapSource image)
            {
                if(clothLevel<=0||pose.Legacy||shoulderWidth<12)return;
                int w=image.PixelWidth,h=image.PixelHeight;
                int left=Math.Max(0,(int)(Math.Min(shoulder.X,shoulder.X+spine.X)-.58*shoulderWidth));
                int right=Math.Min(w,(int)Math.Ceiling(Math.Max(shoulder.X,shoulder.X+spine.X)+.58*shoulderWidth));
                int top=Math.Max(0,(int)Math.Min(shoulder.Y,shoulder.Y+spine.Y));
                int bottom=Math.Min(h,(int)Math.Ceiling(Math.Max(shoulder.Y,shoulder.Y+spine.Y)));
                int width=right-left;
                if(width<6||bottom-top<Step)return;
                var row=new ushort[width*4];
                if(dyedCloth){
                    int broad=0;
                    for(int n=0;n<9;n++){
                        V mid=shoulder+spine*(.25+n*.0625);
                        int y=(int)Math.Round(mid.Y);
                        if(y<0||y>=h)continue;
                        image.CopyPixels(new Int32Rect(left,y,width,1),row,width*8,0);
                        int red=0;
                        for(int p=-12;p<=12;p++){
                            int x=(int)Math.Round(mid.X+shoulderWidth*p/30)-left;
                            if(x<0||x>=width)continue;
                            int i=x*4;
                            if(row[i]>46*257&&row[i]>3*row[i+1]&&row[i]>2*row[i+2])red++;
                        }
                        if(red>=5)broad++;
                    }
                    dyedCloth=broad>=4;
                }
                if(fabricWhite<.3)return;
                inkX=left;inkY=top;
                inkW=(width+Step-1)/Step;
                inkH=(bottom-top+Step-1)/Step;
                ink=new byte[inkW*inkH];
                int stride=Math.Max(1,Step/2);
                for(int y=0;y<bottom-top;y+=stride){
                    image.CopyPixels(new Int32Rect(left,y+top,width,1),row,width*8,0);
                    for(int x=0;x<width;x+=stride){
                        int i=4*x;
                        int lo=Math.Min(row[i],Math.Min(row[i+1],row[i+2]));
                        int hi=Math.Max(row[i],Math.Max(row[i+1],row[i+2]));
                        if(hi-lo>50*257&&lo<130*257)
                            ink[(y/Step)*inkW+x/Step]=5;
                    }
                }
                // Include the unprinted holes in a large emblem. Keep
                // separate fasteners separate, so the cloth between them
                // remains adjustable.
                var seen=new bool[ink.Length];
                var queue=new Queue<int>();
                var blocked=new List<Int32Rect>();
                for(int seed=0;seed<ink.Length;seed++){
                    if(ink[seed]==0||seen[seed])continue;
                    int minX=inkW,minY=inkH,maxX=0,maxY=0,count=0;
                    seen[seed]=true;queue.Enqueue(seed);
                    while(queue.Count>0){
                        int cur=queue.Dequeue();
                        int x=cur%inkW,y=cur/inkW;
                        minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);
                        minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);
                        count++;
                        for(int v=Math.Max(0,y-1);v<=Math.Min(y+1,inkH-1);v++)
                            for(int u=Math.Max(0,x-1);u<=Math.Min(x+1,inkW-1);u++){
                                int k=v*inkW+u;
                                if(ink[k]==0||seen[k])continue;
                                seen[k]=true;queue.Enqueue(k);
                            }
                    }
                    int width1=maxX-minX+1,height1=maxY-minY+1;
                    // Reject connected strips extending down the
                    // entire torso, which usually represent exposed arms.
                    if(width1*Step>.41*shoulderWidth&&height1*Step>.17*shoulderWidth&&
                       width1*Step<.85*shoulderWidth&&height1*Step<.69*shoulderWidth&&
                       count>.29*width1*height1)
                        blocked.Add(new Int32Rect(minX,minY,width1,height1));
                }
                foreach(var bounds in blocked)
                    for(int y=Math.Max(0,bounds.Y-2);y<Math.Min(inkH,bounds.Y+bounds.Height+2);y++)
                        for(int x=Math.Max(0,bounds.X-2);x<Math.Min(inkW,bounds.X+bounds.Width+2);x++)
                            ink[y*inkW+x]=5;
                // Fade the boundary in two passes, without allocating a full image mask.
                for(int k=0;k<ink.Length;k++){
                    if(k%inkW!=0&&ink[k-1]>ink[k])ink[k]=(byte)(ink[k-1]-1);
                    if(k>=inkW&&ink[k-inkW]>ink[k])ink[k]=(byte)(ink[k-inkW]-1);
                }
                for(int k=ink.Length-1;k>=0;k--){
                    if(k%inkW+1<inkW&&ink[k+1]>ink[k])ink[k]=(byte)(ink[k+1]-1);
                    if(k+inkW<ink.Length&&ink[k+inkW]>ink[k])ink[k]=(byte)(ink[k+inkW]-1);
                }
            }
            private double PrintRoom(int x,int y)
            {
                if(ink==null||x<inkX||y<inkY)return 1;
                int i=(x-inkX)/Step,j=(y-inkY)/Step;
                if(i>=inkW||j>=inkH)return 1;
                return Smooth((3-ink[j*inkW+i])*.5);
            }

            // Dense coloured cloth and a dark buckle can have very
            // similar luminance. Compare the dominant colour on both
            // flanks and lift the fabric proportionally in all channels.
            // A seam, a different ink or a skin-tone boundary is excluded.
            private double DyedFold(ushort[] src,int i,int stride)
            {
                int r=src[i],g=src[i+1],b=src[i+2];
                if(r<46*257||r<3*g||r<2*b||r>230*257)return 0;
                int skip=Step/2;
                double lift=0;
                for(int axis=0;axis<4;axis++){
                    int delta=axis==0?4:axis==1?stride:axis==2?stride+4:stride-4;
                    double valley=1;
                    for(int sign=-1;sign<=1;sign+=2){
                        int close=i+sign*delta*skip,far=i+sign*delta*Step;
                        int red=src[far];
                        if(red<=r||src[close]<.84*r||
                           Math.Abs(src[far+1]-g)>13*257||Math.Abs(src[far+2]-b)>18*257||
                           Math.Abs(src[close+1]-g)>11*257||Math.Abs(src[close+2]-b)>14*257){
                            valley=0;break;
                        }
                        double step=(.70*red+.30*src[close]-r)/65535;
                        valley=Math.Min(valley,step);
                    }
                    lift=Math.Max(lift,valley*Smooth((.13-valley)/.064));
                }
                return Math.Min(.085,.46*lift*65535/r);
            }

            // A crease can be shallow across one axis while a printed line
            // or a buckle crosses a different one. Inspect the same footprint
            // in all directions before lifting any dark sample.
            private double FabricRoom(ushort[] src,int i,int stride)
            {
                // Flat thread interiors can tolerate a small, bounded lift
                // even in a high-contrast weave. Leave corners untouched.
                double centre=Luma(src,i);
                double texture=Math.Max(Math.Abs(Luma(src,i-4)-centre),Math.Abs(Luma(src,i+4)-centre));
                texture=Math.Max(texture,Math.Max(Math.Abs(Luma(src,i-stride)-centre),Math.Abs(Luma(src,i+stride)-centre)));
                // Neutral mid-tone cotton may have strong short-range
                // luminance texture but little chroma. Preserve a bounded
                // correction there, while keeping print edges untouched.
                double chroma=Math.Max(Math.Abs(src[i]-src[i+1]),Math.Abs(src[i+1]-src[i+2]))/65535.0;
                double neutral=(1-fabricWhite)*Smooth((.043-chroma)/.030)*Smooth((centre-.32)/.16)*Smooth((.80-centre)/.10);
                double plain=.24*Smooth((.058-texture)/.039)*neutral;
                double pattern=0;
                double peak=0;
                for(int axis=0;axis<4;axis++){
                    int delta=axis==0?4:axis==1?stride:axis==2?stride+4:stride-4;
                    for(int sign=-1;sign<=1;sign+=2)for(int k=1;k<=2;k++){
                        int j=i+sign*delta*(k*Step/2);
                        int r=src[j]-src[i],g=src[j+1]-src[i+1],b=src[j+2]-src[i+2];
                        double colour=Math.Max(Math.Abs(r-g),Math.Max(Math.Abs(r-b),Math.Abs(g-b)));
                        double step=Math.Abs(.299*r+.587*g+.114*b);
                        peak=Math.Max(peak,Math.Max(1.85*colour,step));
                        pattern=Math.Max(pattern,colour/65535.0);
                        if(peak>=.20*65535&&plain<=0)return 0;
                    }
                }
                if(peak>=.20*65535)return plain*Smooth((.11-pattern)/.06);
                double room=Smooth((.19-peak/65535)/.08)*Smooth((.052-texture)/.034);
                room+=neutral*(Smooth((.20-peak/65535)/.095)-room);
                return (plain+(1-plain)*room)*Smooth((.093-pattern)/.04)*Smooth((centre-.085)/.068);
            }
#endif
            // A shallow dark valley crosses a fold. Requiring lighter fabric on
            // both sides rejects steps at seams and preserves the texture at its base.
            private double Fold(ushort[] src,int i,int stride)
            {
                double centre=Luma(src,i),lift=0;
                for(int axis=0;axis<4;axis++)
                {
                    int delta=axis==0?4:axis==1?stride:axis==2?stride+4:stride-4;
                    int d=delta*Step;
                    double inner=.25*(Luma(src,i-delta)+2*centre+Luma(src,i+delta));
                    double lo=Luma(src,i-d),hi=Luma(src,i+d);
                    double depth=Math.Min(lo,hi)-inner;
                    double fine=Math.Abs(centre-inner);
                    double weight=Smooth((.21-depth)/.10)*Smooth((.053-fine)/.034);
                    // A high-chroma ridge is commonly an inked plaid stripe or motif.
                    double chroma=0;
                    for(int c=0;c<2;c++)
                    {
                        double baseColour=src[i+c]-src[i+c+1];
                        chroma=Math.Max(chroma,Math.Abs((src[i-d+c]-src[i-d+c+1])-baseColour)/65535);
                        chroma=Math.Max(chroma,Math.Abs((src[i+d+c]-src[i+d+c+1])-baseColour)/65535);
                    }
                    lift=Math.Max(lift,Math.Max(0,depth-.005)*weight*Smooth((.10-chroma)/.065));
                }
#if !STABLE
                if(lift>0&&!pose.Legacy){
                    double pale=Smooth((centre-.56)/.18);
                    // Restrict corrections on white uniforms to diffuse
                    // highlights. Preserve darker needlework and ink.
                    double chroma=Math.Max(Math.Abs(src[i]-src[i+1]),Math.Abs(src[i+1]-src[i+2]))/65535.0;
                    double clean=Smooth((centre-.70)/.08)*Smooth((.051-chroma)/.030);
                    double strength=1+.70*pale;
                    strength+=fabricWhite*(clean*2.94-strength);
                    lift*=FabricRoom(src,i,stride)*strength;
                }
#endif
                return Math.Min(.068,lift*.52)*clothLevel;
            }

            internal void Row(ushort[] input,ushort[] output,int width,int height,int first,int top,int y,
                Func<int,int,double> protect,BodyGuard guard)
            {
                int start=Math.Max(Step,(int)(pose.Left*width)),end=Math.Min(width-Step,(int)Math.Ceiling(pose.Right*width));
                if(y<Math.Max(Step,pose.Top*height)||y>=Math.Min(height-Step,pose.Bottom*height))return;
                for(int x=start;x<end;x++)
                {
                    V q=new V(x,y);
                    double hand=Math.Max(hands[0]?Palm(q,0):0,hands[1]?Palm(q,1):0);
                    // In a monochrome photo skin and a grey garment have the same
                    // chroma. Use the user's clothing mask for that ambiguous case.
                    double cloth=clothLevel>0&&(colour||clothMask!=null)?Cloth(q):0;
                    if(cloth>0&&clothMask!=null)cloth*=clothMask(x,y);
                    if(hand+cloth<=0)continue;
                    double u=(x+.5)/width,v=(y+.5)/height;
                    double prob=BodyAssets.Probability(pose.Mask,u,v);
                    if(prob<=.6||OccupiedByOther(pose,u,v))continue;
                    int i=((y-first)*width+x)*4,j=((y-top)*width+x)*4;
                    if(input[i+3]==0)continue;
                    double skin=Skin(input,i),lum=Luma(input,i);
                    double shift=0;
                    if(hand>0)
                    {
                        int d=4*Math.Max(1,Step/3);
                        double edge=Math.Max(Math.Abs(Luma(input,i+d)-Luma(input,i-d)),
                            Math.Abs(Luma(input,i+d*width)-Luma(input,i-d*width)));
                        shift=hand*(colour?skin:1)*handLevel*.11*Math.Sin(Math.PI*lum)*
                            Smooth((.26-edge)/.15)*Smooth((.93-lum)/.16);
                    }
                    if(cloth>0){
                        double room=clothMask==null?1-skin:1;
#if !STABLE
                        if(!pose.Legacy){
                            room*=Smooth((lum-.18)/.10)*PrintRoom(x,y);
                            if(dyedCloth)room*=Smooth((lum-.29)/.08);
                        }
#endif
                        if(room>0)shift+=cloth*room*Fold(input,i,width*4);
                    }
                    double keep=guard!=null?guard.At(x,y):protect==null?0:protect(x,y);
                    shift*=Smooth((prob-.6)/.25)*(1-keep);
#if !STABLE
                    if(cloth>0&&!pose.Legacy&&fabricWhite<.30&&dyedCloth){
                        // Keep the central placket and the belt out of
                        // colour corrections, even with a warm buckle.
                        V offset=q-shoulder;
                        double depth=offset.Dot(down)/Math.Max(1,spine.Length);
                        double across=Math.Abs(offset.Dot(down.Normal))/Math.Max(1,shoulderWidth);
                        double allowance=Smooth((.635-depth)/.055)*Smooth((across-.097)/.050);
                        double gain=allowance*DyedFold(input,i,width*4)*cloth*clothLevel*Smooth((prob-.6)/.25)*(1-keep);
                        if(gain>.001){
                            for(int c=0;c<3;c++)output[j+c]=(ushort)Math.Min(65535,Math.Round(input[i+c]*(1+gain)));
                            continue;
                        }
                    }
#endif
                    if(Math.Abs(shift)<.000015)continue;
                    for(int c=0;c<3;c++)output[j+c]=(ushort)Math.Max(0,Math.Min(65535,Math.Round(input[i+c]+65535*shift)));
                }
            }
        }

        private static BitmapSource ApplySurface(BitmapSource source,List<SurfaceAdjustment> edits,
            Func<int,int,double> protect,BodyGuard guard,CancellationToken cancel)
        {
            var output=new WriteableBitmap(source);
            int w=source.PixelWidth,h=source.PixelHeight,halo=edits.Max(e=>e.Step);
            for(int top=0;top<h;top+=64)
            {
                cancel.ThrowIfCancellationRequested();
                int count=Math.Min(64,h-top),first=Math.Max(0,top-halo),end=Math.Min(h,top+count+halo);
                var input=new ushort[(end-first)*w*4];var rows=new ushort[count*w*4];
                source.CopyPixels(new Int32Rect(0,first,w,end-first),input,w*8,0);
                Array.Copy(input,(top-first)*w*4,rows,0,rows.Length);
                foreach(var edit in edits)for(int y=top;y<top+count;y++)
                {
                    if((y&7)==0)cancel.ThrowIfCancellationRequested();
                    edit.Row(input,rows,w,h,first,top,y,protect,guard);
                }
                output.WritePixels(new Int32Rect(0,top,w,count),rows,w*8,0);
            }
            output.Freeze();
            return output;
        }
    }
}
