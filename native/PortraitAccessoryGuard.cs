using System;
using System.Threading;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    // A small distance field in source coordinates. Only elongated ridges outside
    // the lids/lips, and dark hair near the temples, seed a guard.
    internal sealed class PortraitAccessoryGuard
    {
        private readonly int left,top,w,h;
        private readonly double scale;
        private readonly float[] distance;
        private double eyePadding;
        internal bool HasLensBridge {get{return eyePadding>0;}}
#if !STABLE
        // Appearance-only check for a clipped bridge. Keep the geometry
        // travel distance independent of a partial, one-eyed observation.
        internal bool PartialBridge {get;private set;}
#endif
        private int clippedLensEdge=-1,clippedLensDirection;
        private double clippedLensMargin;
        internal readonly bool RevisedGuardUseful;
        internal readonly PhotographedJaw PhotoJaw;
#if !STABLE
        // A thin dark line behind a textured jaw can merge with the collar and
        // be protected like a wide pendant. Confirm both pale flanks below the
        // jaw, then taper towards the traced line without pulling on it.
        private sealed class BackdropLine
        {
            internal double X,Y,Slope,Breadth;
            internal int Direction;
        }
        private BackdropLine backdrop;
        // A pendant can touch the chin while both chains cross skin and
        // continue onto the shoulders. A single connected ridge cannot
        // represent the gaps in such a chain. Require two distinct bright
        // ribs under the chin and repeated light/dark returns beside each ear.
        private sealed class ChainLine
        {
            internal double X,Y,Slope,Radius,Top,Bottom;
            internal int SoftSamples;
            internal double Distance(double x,double y)
            {
                double t=Math.Max(Top,Math.Min(Bottom,y));
                // The chain separates the mobile cheek from the fixed
                // background. Never bring the background back into motion
                // on the far side of a chain. Its top hangs from a fixed ear.
                double d=(X+Slope*Math.Max(0,t-Y)-x)*Math.Sign(Slope);
                return Math.Max(d,Math.Abs(y-t))-Radius;
            }
        }
        private ChainLine leftChain,rightChain;
        internal bool SoftChainLeft {get{return leftChain!=null&&leftChain.SoftSamples>=4;}}
        internal bool SoftChainRight {get{return rightChain!=null&&rightChain.SoftSamples>=4;}}
        private ChainLine TraceChain(Point ear,int sign,double breadth,byte[] grey)
        {
            int step=Math.Max(1,(int)Math.Round(.014*breadth));
            double best=.30,shift=0,slope=0;
            for(int start=-2;start<=8;start++)for(int angle=3;angle<=8;angle++){
                double score=0;
                for(int j=0;j<24;j++){
                    double rise=j*.015*breadth;
                    int x=(int)Math.Round(ear.X+sign*(.02*start*breadth+rise*.10*angle));
                    int y=(int)Math.Round(ear.Y+rise);
                    if(y<0||y>=h||x<3*step||x>=w-3*step)continue;
                    int i=y*w+x,v=grey[i-3*step],low=v,high=v,up=0,down=0;
                    for(int k=-2;k<=3;k++){
                        int next=grey[i+k*step];
                        up=Math.Max(up,next-v);down=Math.Max(down,v-next);
                        low=Math.Min(low,next);high=Math.Max(high,next);v=next;
                    }
                    score+=Math.Min(1,(high-low)/80d)*Math.Min(1,Math.Min(up,down)/31d);
                }
                if(score/24>best){best=score/24;shift=.02*start;slope=.10*angle;}
            }
            if(slope==0)return null;
            return new ChainLine{X=ear.X+sign*shift*breadth,Y=ear.Y,Slope=sign*slope,
                Radius=.086*breadth,Top=ear.Y-.25*breadth,Bottom=ear.Y+.56*breadth};
        }
        private void ProtectChain(FaceMesh face,byte[] grey,int width,int height)
        {
            Func<int,Point> at=i=>new Point((face.Points[i].X*width-left)*scale-.5,(face.Points[i].Y*height-top)*scale-.5);
            Point tip=at(152),a=at(234),b=at(454);
            double breadth=(b-a).Length;
            if(breadth<68||Math.Abs(.5*(a.X+b.X)-tip.X)>.25*breadth||tip.Y+.22*breadth>=h)return;
            int reach=(int)Math.Round(.34*breadth),step=Math.Max(2,(int)Math.Round(.05*breadth));
            int topRow=(int)Math.Round(tip.Y+.05*breadth),bottomRow=Math.Min(h-1,(int)Math.Round(tip.Y+.26*breadth));
            if(topRow<0||bottomRow<=topRow)return;
            int x0=Math.Max(step,(int)tip.X-reach),x1=Math.Min(w-1-step,(int)tip.X+reach);
            if(x1<=x0)return;
            var scores=new double[x1-x0+1];
            for(int x=x0;x<=x1;x++){
                double s=0;
                for(int y=topRow;y<=bottomRow;y++){
                    int i=y*w+x;
                    int contrast=grey[i]-Math.Max(grey[i-step],grey[i+step]);
                    s+=Math.Min(1,Math.Max(0,(contrast-15)/52d));
                }
                scores[x-x0]=s/(bottomRow-topRow+1);
            }
            int l=0,r=0;
            double best=.52;
            for(int i=0;i<scores.Length;i++)if(scores[i]>best)
                for(int j=i+(int)Math.Ceiling(.115*breadth);j<scores.Length&&j-i<=.34*breadth;j++){
                    double pair=Math.Min(scores[i],scores[j]);
                    if(pair>best){best=pair;l=x0+i;r=x0+j;}
                }
            if(l==r)return;
            var first=TraceChain(at(132),-1,breadth,grey);
            var second=TraceChain(at(361),1,breadth,grey);
            if(first==null||second==null)return;
            leftChain=first;rightChain=second;
            // A bright grazing jaw edge can be connected to the chain at the
            // shoulder. A strand turns inwards and back within one sampled
            // row. Release a single monotone cheek edge between both chains.
            int half=Math.Max(2,(int)Math.Round(.038*breadth));
            for(int side=0;side<2;side++){
                Point corner=at(side==0?172:397),upper=at(side==0?132:361),lower=at(side==0?150:379);
                for(int y=Math.Max(0,(int)upper.Y);y<=Math.Min(h-1,(int)lower.Y);y++){
                    Point begin=y<corner.Y?upper:corner,end=y<corner.Y?corner:lower;
                    double t=(y-begin.Y)/Math.Max(1,end.Y-begin.Y);
                    double center=begin.X+t*(end.X-begin.X);
                    int start=Math.Max(half,(int)(center-.08*breadth));
                    int stop=Math.Min(w-1-half,(int)(center+.08*breadth));
                    for(int x=start;x<=stop;x++){
                        int i=y*w+x;
                        if(distance[i]>0||first.Distance(x,y)<.022*breadth||second.Distance(x,y)<.022*breadth)continue;
                        int peak=Math.Max(grey[i]-Math.Max(grey[i-half],grey[i+half]),Math.Min(grey[i-half],grey[i+half])-grey[i]);
                        int sign=side==0?1:-1,inner=grey[i+sign*half],outer=grey[i-sign*half];
                        // A soft shadow between two light surfaces can have
                        // a dark ridge without the return of a metal link.
                        bool soft=grey[i]>=104&&inner>=170&&outer>=135&&grey[i]>.55*inner&&grey[i]<inner;
                        if(soft)(side==0?first:second).SoftSamples++;
                        if(peak<16||soft)distance[i]=(float)(.090*breadth);
                    }
                }
            }
            // Follow the rigid top bar and the enclosed opening. Do not let
            // a shadow adjustment sample the opposite side through the gap.
            int firstRow=Math.Max(0,(int)(tip.Y-.031*breadth));
            int endRow=Math.Min(h-1,(int)(tip.Y+.30*breadth));
            for(int y=firstRow;y<=endRow;y++)
                for(int x=l;x<=r;x++)
                    distance[y*w+x]=Math.Min(distance[y*w+x],(float)(-.109*breadth));
        }

        private void FitBackdropLine(FaceMesh face,byte[] grey,int width,int height)
        {
            if(face.CroppedCheek||HasHangingJaw||HasShadowSegment)return;
            double size=face.Box.w*width*scale;
            if(size<105)return;
            int flank=Math.Max(3,(int)Math.Round(.025*size));
            double best=0;
            for(int side=0;side<2;side++){
                Point jaw=face.Points[side==0?172:397];
                int dir=side==0?1:-1;
                double ax=(jaw.X*width-left)*scale,ay=(jaw.Y*height-top)*scale;
                int first=(int)Math.Round(ay),last=first+(int)(.24*size);
                if(first<0||last>=h)continue;
                for(int d=(int)(size*.04);d<=.20*size;d++)for(int slope=-4;slope<=4;slope++){
                    double anchor=ax-dir*d,rate=slope*.025,score=0;
                    int valid=0;
                    for(int y=first;y<=last;y++){
                        int x=(int)Math.Round(anchor+(y-ay)*rate);
                        if(x<=flank||x>=w-flank-1)continue;
                        int i=y*w+x;
                        int ridge=grey[i],pale=Math.Min(grey[i-flank],grey[i+flank]);
                        if(pale<154||pale-ridge<52)continue;
                        valid++;score+=pale-ridge;
                    }
                    if(valid<.83*(last-first+1)||score<=best)continue;
                    best=score;
                    backdrop=new BackdropLine{X=anchor,Y=ay,Slope=rate,Direction=dir,Breadth=size};
                }
            }
        }
        internal bool HasBackdropLine {get{return backdrop!=null;}}
        // Keep a detected rigid background ridge anchored even where it
        // meets the lower cheek. Never extend it over the temple.
        internal double CheekLineWeight(double x,double y,double travel)
        {
            var p=backdrop;
            if(p==null)return 1;
            double dy=(y-top)*scale-p.Y;
            if(dy<-.20*p.Breadth||dy>.42*p.Breadth)return 1;
            double dx=((x-left)*scale-p.X-p.Slope*dy)*p.Direction;
            double contact=PortraitRegion.Ease((dy/p.Breadth+.20)/.10)*PortraitRegion.Ease((.42-dy/p.Breadth)/.15);
            double free=PortraitRegion.Ease((dx-.024*p.Breadth)/(.027*p.Breadth+travel*scale));
            return 1-contact*(1-free);
        }
        internal double JawLineWeight(int x,int y,double initial)
        {
            var p=backdrop;
            double dy=(y-top)*scale-p.Y,dx=((x-left)*scale-p.X-p.Slope*dy)*p.Direction;
            if(dx<0||dx>.24*p.Breadth||Math.Abs(dy)>.25*p.Breadth)return initial;
            double mix=PortraitRegion.Ease((.25-Math.Abs(dy)/p.Breadth)/.13)*
                PortraitRegion.Ease((.24-dx/p.Breadth)/.09);
            double gap=Math.Max(0,dx-.013*p.Breadth);
            double support=.115*p.Breadth;
            double open=gap/Math.Sqrt(gap*gap+support*support);
            return initial+mix*(open-initial);
        }
#endif
        internal double PhotoOffset(int x,int y,double amount){return PhotoJaw.Offset(x,y,top,amount);}
        private readonly HangingJaw[] hanging=new HangingJaw[2];
        internal bool HasHangingJaw{get{return hanging[0]!=null||hanging[1]!=null;}}
        internal bool HasWideningJaw{get{return (hanging[0]!=null&&hanging[0].Returns)||(hanging[1]!=null&&hanging[1].Returns);}}
        private sealed class ShadowSegment
        {
            internal double X,Y,Slope,Span,Radius;
            internal double Distance(double x,double y)
            {
                double dx=x-X,dy=y-Y;
                double t=Math.Max(-Span,Math.Min(Span,(dx*Slope+dy)/(1+Slope*Slope)));
                dx-=t*Slope;dy-=t;
                return Math.Sqrt(dx*dx+dy*dy)-Radius;
            }
        }
        private readonly ShadowSegment[] shadow=new ShadowSegment[2];
        internal bool HasShadowSegment {get{return shadow[0]!=null||shadow[1]!=null;}}
        internal bool HasShadowOnSide(int side){return shadow[side]!=null;}
        internal double ShadowDistance(double x,double y)
        {
            double px=(x-left+.5)*scale-.5,py=(y-top+.5)*scale-.5,nearest=10000;
            foreach(var segment in shadow)if(segment!=null)nearest=Math.Min(nearest,segment.Distance(px,py));
            return (nearest-.8)/scale;
        }

        // When a descending wire enters the photographed cheek, the newly exposed
        // material is visible a little farther down the same strand. Transport
        // this narrow patch along the observed strand, leaving its free arc fixed.
        private sealed class HangingJaw
        {
            internal double[] Contour,WidthFactor;
            internal int Top,Sign;
            internal bool Returns;
            internal double Breadth,Slope,Start,Peak,Entry,NormalRate,Lower,ReachEnd,End,Confidence;
            internal double Weight(double x,double y)
            {
                double row=y-Top;
                if(row<0||row>=Contour.Length-1)return 0;
                int i=(int)row;
                double boundary=Contour[i]+(row-i)*(Contour[i+1]-Contour[i]);
                double width=WidthFactor[i]+(row-i)*(WidthFactor[i+1]-WidthFactor[i]);
                double d=Sign*(x-boundary)/(Breadth*width);
                // The ear-side opening stays narrow. Below the jaw bend the skin
                // can return over a larger distance without shifting the upper hoop.
                double shoulder=.5*(Peak+Start);
                double reach=.035*(1+PortraitRegion.Ease((y-shoulder)/(ReachEnd-shoulder)));
                return PortraitRegion.Ease((reach-d)/(reach+.040))*PortraitRegion.Ease((d+.23)/.12)*
                    PortraitRegion.Ease((y-Start)/(Peak-Start))*PortraitRegion.Ease((End-y)/(End-Lower));
            }
            internal double Travel(int x,int y,double amount)
            {
                // Integrate along the photographed strand. A single long step can
                // overtake its neighbour where the wire leaves the cheek.
                double scale=amount*.047*Breadth/2;
                double speed=Weight(x,y);
                if(speed==0)return 0;
                double travel=0;
                for(int step=0;step<2;step++){
                    double midpoint=travel+.5*scale*speed;
                    travel+=scale*Weight(x+Slope*midpoint,y+midpoint);
                    if(step<1)speed=Weight(x+Slope*travel,y+travel);
                }
                return travel;
            }
        }
        // Only the emitting side needs the narrow hand-off onto the wire.
        // On the opposite cheek a full-width rigid transition prevents the
        // inverse warp from overtaking adjacent samples.
        internal bool HasWideningReturn(double displacementX)
        {
            return (displacementX>0&&hanging[0]!=null&&hanging[0].Returns)||
                (displacementX<0&&hanging[1]!=null&&hanging[1].Returns);
        }
        // Across the upper return of a hoop, nearby skin should cross the
        // attachment with a common transverse motion. Fade towards the face's
        // usual field on both ends, and retain the rigid upper arm.
        internal void SmoothWideningContact(int x,int y,double amount,double raw,ref double shift)
        {
            foreach(var wire in hanging){
                if(wire==null||!wire.Returns)continue;
                int row=y-wire.Top;
                if(row<0||row>=wire.Contour.Length)continue;
                double above=(wire.Entry-y)/wire.Breadth;
                if(above<-.020||above>.153)continue;
                double across=wire.Sign*(x-wire.Contour[row])/wire.Breadth;
                double support=.75*PortraitRegion.Ease((.060-across)/.046)*PortraitRegion.Ease((across+.129)/.079)*
                    PortraitRegion.Ease((.153-above)/.034)*PortraitRegion.Ease((above+.020)/.030);
                support*=PortraitRegion.Ease(Math.Abs(raw)/(.006*wire.Breadth));
                if(support<=0)continue;
                support*=1-PortraitRegion.Ease((above-.075)/.030)*PortraitRegion.Ease((across-.006)/.021)*
                    (1-PortraitRegion.Ease(At(x,y)/(.022*wire.Breadth)));
                double transverse=-wire.Sign*.018*wire.Breadth*amount*(1.75-.75*amount);
                shift+=support*(transverse-shift);
            }
        }

        internal int ShadowGrainDirection(int x,int y,double breadth,out double weight)
        {
            weight=0;int direction=0;
            for(int side=0;side<shadow.Length;side++){
                var line=shadow[side];
                if(line==null)continue;
                double horizontal=(x-left+.5-(line.X+.5)/scale)/breadth;
                double vertical=(y-top+.5-(line.Y+.5)/scale)/breadth;
                double value=PortraitRegion.Ease((.30-Math.Abs(horizontal))/.075)*PortraitRegion.Ease((.34-Math.Abs(vertical))/.09);
                if(value>weight){weight=value;direction=side==0?-1:1;}
            }
            return direction;
        }

        internal double HangingCheekWeight(double x,double y)
        {
            double weight=0;
            foreach(var wire in hanging)
                if(wire!=null)weight=Math.Max(weight,wire.Weight(x,y));
            return weight;
        }
        internal void Transport(int x,int y,double amount,bool widening,ref double dx,ref double dy)
        {
            double largest=0,shiftX=0,shiftY=0;
            foreach(var wire in hanging){
                if(wire==null||(widening&&!wire.Returns))continue;
                double travel=wire.Travel(x,y,amount);
                if(travel<=largest)continue;
                largest=travel;
                // At the observed attachment the metal changes into skin or shadow.
                // Transporting that seam up the wire pulls a sharp colour step into
                // the cheek. Transfer motion to the jaw normal before the contact,
                // and release both components as the exposed wire becomes free.
                double above=(wire.Entry-y)/wire.Breadth;
                // The cheek's colour edge can vary along the strand before the
                // metal first catches the light. Finish the vertical transfer
                // above that root so nearby rows sample the same skin boundary.
                double along=PortraitRegion.Ease((above-.040)/.220);
                double across=PortraitRegion.Ease((above+.048)/.085);
                shiftX=travel*(wire.Slope+wire.Sign*wire.NormalRate*(1-along)*across);
                shiftY=travel*along;
            }
            dx+=shiftX;dy+=shiftY;
        }

        // On a turned face the far drop can emerge below the jaw, with its first
        // short segment in shadow. Continue the observed narrow attachment only
        // across the gap between the lit ridge and the underside of the chin.
        private void ProtectShadowedDrop(FaceMesh face,int[] component,int count,int x0,int y0,int x1,int y1,int width,int height)
        {
            double breadth=face.Box.w*width*scale;
            int length=y1-y0;
            if(face.CroppedCheek||length<.20*breadth||length<1.6*(x1-x0)||x1-x0>.22*breadth)return;
            Point tip=face.Points[152];
            double tipY=(tip.Y*height-top)*scale;
            if(y0<tipY||y0>tipY+.14*breadth)return;
            int lo=w,hi=0;
            for(int k=0;k<count;k++){
                int p=component[k];
                if(p/w>y0+.14*length)continue;
                lo=Math.Min(lo,p%w);hi=Math.Max(hi,p%w);
            }
            if(hi<lo||hi-lo>.08*breadth)return;
            double centre=.5*(lo+hi);
            int[] jaw={172,136,150,149,176,148,152,377,400,378,379,365,397};
            double edge=Double.NegativeInfinity;
            for(int k=1;k<jaw.Length;k++){
                Point a=face.Points[jaw[k-1]],b=face.Points[jaw[k]];
                double ax=(a.X*width-left)*scale,bx=(b.X*width-left)*scale;
                if(centre<Math.Min(ax,bx)||centre>Math.Max(ax,bx)||Math.Abs(bx-ax)<1)continue;
                double y=((a.Y+(centre-ax)/(bx-ax)*(b.Y-a.Y))*height-top)*scale;
                edge=Math.Max(edge,y);
            }
            double gap=y0-edge;
            if(gap<0||gap>.085*breadth)return;
            double radius=.5*(hi-lo)+.018*breadth;
            for(int y=Math.Max(0,(int)Math.Floor(edge));y<=Math.Min(h-1,y0+radius);y++)
                for(int x=Math.Max(0,(int)(centre-radius));x<=Math.Min(w-1,centre+radius);x++){
                    double dx=x-centre,dy=Math.Max(0,y-y0);
                    distance[y*w+x]=Math.Min(distance[y*w+x],(float)Math.Max(edge-y,Math.Sqrt(dx*dx+dy*dy)-radius));
                }
        }

        // Filigree has a patch of closely spaced illuminated ridges. Moving
        // only the metal outlines leaves the skin/background between them
        // shimmering. Fill the small interstices on the exterior of the jaw.
        private void ProtectFiligree(FaceMesh face,byte[] accepted,int width,int height)
        {
            if(face.CroppedCheek)return;
            double breadth=face.Box.w*width*scale;
            int radius=Math.Max(3,(int)Math.Round(.027*breadth)),size=2*radius+1;
            var ridges=new int[w];var light=new int[w];
            var outline=face.Regions.Value.Outline;
            double middle=(face.Box.x+.5*face.Box.w)*width;
            for(int row=0;row<h;row++){
                int entering=row*w,leaving=(row-size)*w;
                for(int x=0;x<w;x++){
                    byte v=accepted[entering+x];
                    if(v>0)ridges[x]++;if(v==2)light[x]++;
                    if(leaving<0)continue;
                    v=accepted[leaving+x];
                    if(v>0)ridges[x]--;if(v==2)light[x]--;
                }
                if(row<size-1)continue;
                int y=row-radius;
                double ny=(top+(y+.5)/scale)/height;
                if(ny<face.Box.y+.50*face.Box.h)continue;
                int count=0,bright=0;
                for(int col=0;col<w;col++){
                    count+=ridges[col];bright+=light[col];
                    if(col>=size){count-=ridges[col-size];bright-=light[col-size];}
                    if(col<size-1||count<.17*size*size||bright<.010*size*size)continue;
                    int x=col-radius;
                    double sx=left+(x+.5)/scale;
                    if(Math.Abs(sx-middle)*scale<.26*breadth)continue;
                    // Admit the outline's small fitting error, keeping the
                    // textured interior of the cheek out of the rigid patch.
                    double nx=(sx+Math.Sign(sx-middle)*.012*breadth/scale)/width;
                    if(outline.At(nx,ny)<.15)distance[y*w+x]=Math.Min(distance[y*w+x],-1.3f);
                }
            }
        }

        private bool HasLobeContrast(byte[] rgb,int x,int y,int sign,double breadth)
        {
            int offset=(int)Math.Round(.10*breadth),span=Math.Max(1,(int)Math.Round(.027*breadth));
            int outer=x+sign*offset,inner=x-sign*offset;
            if(outer-span<0||outer+span>=w||inner<0||inner>=w||y-span<0||y+span>=h)return false;
            int outside=4*(y*w+outer),inside=4*(y*w+inner);
            int contrast=0;
            for(int c=0;c<3;c++){
                contrast=Math.Max(contrast,Math.Abs(rgb[inside+c]-rgb[outside+c]));
                for(int yy=-span;yy<=span;yy+=span)for(int xx=-span;xx<=span;xx+=span)
                    if(Math.Abs(rgb[outside+4*(yy*w+xx)+c]-rgb[outside+c])>20)return false;
            }
            return contrast>24;
        }

        // A short earring has no hanging chain to trace. Look for paired, localized
        // highlights along the photographed earlobe just outside the mesh. A
        // single skin glint or a broad background edge cannot define a stud.
        private void ProtectLobeHighlights(FaceMesh face,byte[] grey,byte[] rgb,int width,int height)
        {
            if(face.CroppedCheek)return;
            bool leftPair=ProtectLobeSide(face,grey,rgb,width,height,0,false);
            bool rightPair=ProtectLobeSide(face,grey,rgb,width,height,1,false);
            // A confirmed opposite ornament allows a second search below the dark lobe.
            // The lower band still needs two independent glints against its own backdrop.
            if(leftPair!=rightPair)ProtectLobeSide(face,grey,rgb,width,height,leftPair?1:0,true);
        }

        // A short highlight behind hair can end long before the hanging-ridge
        // length threshold. Follow only a narrow, sustained highlight flanked
        // by dark, chromatically noisy material on both sides of the jaw.
        private void ProtectShadowSegment(FaceMesh face,byte[] grey,byte[] rgb,int width,int height,int side)
        {
            if(face.CroppedCheek)return;
            int[] jaw=side==0?new[]{132,58,172,136}:new[]{361,288,397,365};
            double breadth=face.Box.w*width*scale;
            int span=Math.Max(2,(int)Math.Round(.017*breadth)),pad=2*span+4;
            double best=0,slope=0;int bx=0,by=0;
            for(int seg=1;seg<jaw.Length;seg++){
                Point a=face.Points[jaw[seg-1]],b=face.Points[jaw[seg]];
                double ay=(a.Y*height-top)*scale,byEnd=(b.Y*height-top)*scale;
                if(byEnd<=ay)continue;
                for(int y=Math.Max(pad,(int)Math.Ceiling(ay));y<Math.Min(h-pad,(int)Math.Ceiling(byEnd));y++){
                    double edge=((a.X+(b.X-a.X)*(y-ay)/(byEnd-ay))*width-left)*scale;
                    int lo=Math.Max(pad,(int)Math.Ceiling(edge+(side==0?-.155:.025)*breadth));
                    int hi=Math.Min(w-pad-1,(int)Math.Floor(edge+(side==0?-.025:.155)*breadth));
                    for(int x=lo;x<=hi;x++){
                        int center=y*w+x;
                        if(grey[center]<54||grey[center]<Math.Max(grey[center-span],grey[center+span])+12)continue;
                        for(int k=-2;k<=2;k++){
                            int count=0;double lift=0,flanks=0,noise=0;
                            for(int j=-span;j<=span;j++){
                                int p=(y+j)*w+x+(int)Math.Round(.25*k*j);
                                double core=(2*grey[p]+grey[p-1]+grey[p+1])*.25;
                                double flank=.5*Math.Max(grey[p-span]+grey[p-span-1],grey[p+span]+grey[p+span+1]);
                                if(core-flank>16)count++;
                                lift+=core-flank;flanks+=flank;
                                int leftSample=4*(p-span-2),rightSample=4*(p+span+2);
                                noise+=.5*(Math.Abs((rgb[leftSample]-rgb[leftSample+1])-(rgb[leftSample-4]-rgb[leftSample-3]))+
                                    Math.Abs((rgb[rightSample]-rgb[rightSample+1])-(rgb[rightSample+4]-rgb[rightSample+5])));
                            }
                            int samples=2*span+1;
                            if(count<.80*samples||flanks>=48*samples||noise<=12*samples||lift<=Math.Max(24,best)*samples)continue;
                            best=lift/samples;bx=x;by=y;slope=.25*k;
                        }
                    }
                }
            }
            if(best==0)return;
            var segment=new ShadowSegment{X=bx,Y=by,Slope=slope,Span=span,Radius=Math.Max(2,.013*breadth)};
            shadow[side]=segment;
        }

        private bool ProtectLobeSide(FaceMesh face,byte[] grey,byte[] rgb,int width,int height,int side,bool lowerHoop)
        {
            double breadth=face.Box.w*width*scale;
            int r=Math.Max(2,(int)Math.Round(.020*breadth));
            double sumX=0,sumY=0;
            int pairCount=0;
            Point upper=face.Points[side==0?234:454],lower=face.Points[side==0?132:361];
            double topY=(upper.Y*height-top)*scale,bottomY=(lower.Y*height-top)*scale;
            if(bottomY-topY<.10*breadth)return false;
            int[] steps={1,w,w-1,w+1};
            var points=new List<Point>();
            int first=Math.Max(r+1,(int)(lowerHoop?bottomY:topY+.12*(bottomY-topY)));
            int last=Math.Min(h-1-r,(int)(bottomY+(lowerHoop?.11:.035)*breadth));
            for(int y=first;y<=last;y++){
                double t=(y-topY)/(bottomY-topY);
                double edge=((upper.X+t*(lower.X-upper.X))*width-left)*scale;
                int lo=Math.Max(r+1,(int)Math.Floor(edge+(side==0?-.12:-.004)*breadth));
                int hi=Math.Min(w-1-r,(int)Math.Ceiling(edge+(side==0?.004:.12)*breadth));
                for(int x=lo;x<=hi;x++){
                    int i=y*w+x,g=grey[i];if(g<68)continue;
                    if(g<Math.Max(Math.Max(grey[i-1],grey[i+1]),Math.Max(grey[i-w],grey[i+w])))continue;
                    int n=0;
                    foreach(int step in steps)
                        if(g-Math.Max(grey[i-r*step],grey[i+r*step])>20)n++;
                    if(n>=2&&HasLobeContrast(rgb,x,y,side==0?-1:1,breadth))points.Add(new Point(x,y));
                }
            }
            foreach(Point a in points)foreach(Point b in points){
                double dy=b.Y-a.Y,dx=b.X-a.X;
                if(dy<.025*breadth||dy>.095*breadth||Math.Abs(dx)>.055*breadth)continue;
                pairCount++;
                if(lowerHoop){sumX+=.5*(a.X+b.X);sumY+=.5*(a.Y+b.Y);}
                double axis=dx*dx+dy*dy,radius=Math.Max(2.5,(lowerHoop?.060:.050)*breadth);
                for(int y=Math.Max(0,(int)(a.Y-radius));y<=Math.Min(h-1,b.Y+radius);y++)
                    for(int x=Math.Max(0,(int)(Math.Min(a.X,b.X)-radius));x<=Math.Min(w-1,Math.Max(a.X,b.X)+radius);x++){
                        double u=Math.Max(0,Math.Min(1,((x-a.X)*dx+(y-a.Y)*dy)/axis));
                        double rx=x-a.X-u*dx,ry=y-a.Y-u*dy;
                        distance[y*w+x]=Math.Min(distance[y*w+x],(float)(Math.Sqrt(rx*rx+ry*ry)-radius));
                    }
            }
            if(lowerHoop&&pairCount>0){
                double cx=sumX/pairCount,cy=sumY/pairCount;
                // Spread the return of jaw motion across the cheek below a fixed hoop.
                for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                    double dx=x-cx,dy=y-cy;
                    // Half the distance gives the skin twice the normal recovery length.
                    float feather=(float)(.50*Math.Sqrt(dx*dx+dy*dy));
                    distance[y*w+x]=Math.Min(distance[y*w+x],feather);
                }
            }
            return pairCount>0;
        }

        private void ObserveHangingJaw(FaceMesh face,int[] component,int count,int x0,int y0,int x1,int y1,int width,int height)
        {
            var box=face.Box;
            double breadth=box.w*width;
            if(y1-y0<.20*breadth*scale || y1-y0<1.35*(x1-x0) || x1-x0>.25*breadth*scale)return;
            int side=left+.5*(x0+x1)/scale<(box.x+.5*box.w)*width?0:1;
            if(face.CroppedCheek)return;
            int[] indices=side==0?new[]{93,132,58,172,136,150}:new[]{323,361,288,397,365,379};
            var pts=new Point[indices.Length];
            for(int k=0;k<pts.Length;k++){
                Point pt=face.Points[indices[k]];
                pts[k]=new Point(pt.X*width,pt.Y*height);
                if(k>0 && pts[k].Y<=pts[k-1].Y+1)return;
            }
            // Medians in horizontal sections suppress isolated sparkles on the
            // background. In a closed loop only the arm meeting the cheek qualifies.
            var upper=new List<int>();
            var lower=new List<int>();
            var entry=new List<int>();
            double dy=y1-y0;
            for(int k=0;k<count;k++){
                int point=component[k],x=point%w,y=point/w;
                if(y<=y0+.09*dy)entry.Add(x);
                if(y>=y0+.16*dy&&y<=y0+.30*dy)upper.Add(x);
                if(y>=y0+.48*dy&&y<=y0+.62*dy)lower.Add(x);
            }
            if(entry.Count<2||upper.Count<3||lower.Count<3)return;
            entry.Sort();upper.Sort();lower.Sort();
            double tipX=left+(entry[entry.Count/2]+.5)/scale,tipY=top+(y0+.045*dy+.5)/scale;
            double slope=(lower[lower.Count/2]-upper[upper.Count/2])/(.32*dy);
            if(Math.Abs(slope)>.45||tipY<pts[1].Y||tipY>pts[4].Y)return;
            // Widening would hold back a straight strand of hair as well.
            // Require the bottom of the observed component to bend away from
            // the fitted upper arm before transporting a hoop outwards.
            int curvedSamples=0;
            double upperX=upper[upper.Count/2],upperY=y0+.23*dy;
            for(int k=0;k<count;k++){
                int p=component[k],y=p/w;
                if(y>y0+.66*dy&&Math.Abs(p%w-upperX-slope*(y-upperY))>.04*breadth*scale)curvedSamples++;
            }
            int topRow=(int)Math.Ceiling(pts[0].Y),bottomRow=(int)Math.Floor(pts[5].Y);
            var contour=new double[bottomRow-topRow+1];
            int seg=1;
            for(int y=topRow;y<=bottomRow;y++){
                while(seg+1<pts.Length&&y>pts[seg].Y)seg++;
                Point a=pts[seg-1],b=pts[seg];
                contour[y-topRow]=a.X+(y-a.Y)*(b.X-a.X)/(b.Y-a.Y);
            }
            int row=(int)Math.Round(tipY)-topRow;
            if(row<0||row>=contour.Length)return;
            // A strand running alongside the cheek remains attached in place.
            // Sliding is supported only where it actually emerges across the contour.
            int span=Math.Max(1,(int)Math.Round(.016*breadth));
            int ahead=Math.Min(contour.Length-1,row+span),behind=Math.Max(0,row-span);
            if(ahead<=behind)return;
            double tangent=(contour[ahead]-contour[behind])/(ahead-behind);
            double crossing=(side==0?-1:1)*(slope-tangent)/Math.Sqrt((1+slope*slope)*(1+tangent*tangent));
            double gap=Math.Abs(tipX-contour[row])/breadth;
            if(gap>.055)return;
            if(crossing<=-.24)return;
            if(crossing<.24){
                // The first illuminated segment can start below the attachment.
                // Include the root's sampling footprint in the rigid distance field.
                double cx=(tipX-left)*scale-.5,cy=(tipY-top)*scale-.5;
                double radius=Math.Max(2,.030*breadth*scale);
                for(int y=Math.Max(0,(int)(cy-radius));y<=Math.Min(h-1,cy+radius);y++)
                    for(int x=Math.Max(0,(int)(cx-radius));x<=Math.Min(w-1,cx+radius);x++){
                        double u=x-cx,v=y-cy;
                        distance[y*w+x]=Math.Min(distance[y*w+x],(float)(Math.Sqrt(u*u+v*v)-radius));
                    }
                return;
            }
            double confidence=1-gap/.055;
            if(hanging[side]!=null&&hanging[side].Confidence>=confidence)return;
            // At the bend the jaw turns almost horizontal. Measuring the band
            // only along scanlines squeezed both the skin and the end taper
            // into the same pixels. Use the normal width there and allow the
            // release to follow the wire as it separates from the lower face.
            double peak=pts[2].Y,bend=Math.Max(peak+1,pts[3].Y-.068*breadth);
            double end=pts[5].Y;
            foreach(int nextIndex in side==0?new[]{149,176,148,152}:new[]{378,400,377,152}){
                Point p=face.Points[nextIndex];
                double nextY=p.Y*height;
                if(nextY<=end+1)break;
                int previousLast=contour.Length-1;
                end=Math.Min(nextY,pts[5].Y+.072*breadth);
                Array.Resize(ref contour,(int)Math.Floor(end)-topRow+1);
                double fromX=contour[previousLast],fromY=topRow+previousLast;
                for(int k=previousLast+1;k<contour.Length;k++)
                    contour[k]=fromX+(k-previousLast)*(p.X*width-fromX)/(nextY-fromY);
                if(end<nextY||end>=pts[5].Y+.072*breadth)break;
            }
            var widthFactor=new double[contour.Length];
            int tangentRadius=Math.Max(2,(int)Math.Round(.045*breadth));
            int bendIndex=Math.Min(contour.Length-1,Math.Max(0,(int)(bend-topRow)));
            double bendX=contour[bendIndex];
            for(int k=0;k<contour.Length;k++){
                int lo=Math.Max(0,k-tangentRadius),hi=Math.Min(contour.Length-1,k+tangentRadius);
                double tangentX=(contour[hi]-contour[lo])/(hi-lo);
                widthFactor[k]=1+PortraitRegion.Ease((topRow+k-peak)/(.060*breadth))*(Math.Sqrt(1+tangentX*tangentX)-1);
            }
            for(int k=bendIndex+1;k<contour.Length;k++)
                contour[k]=.42*contour[k]+.58*(bendX+slope*(topRow+k-bend));
            hanging[side]=new HangingJaw{Top=topRow,Sign=side==0?-1:1,Returns=curvedSamples>=Math.Max(3,.025*breadth*scale),Contour=contour,WidthFactor=widthFactor,Breadth=breadth,
                Start=pts[0].Y,Peak=peak,Entry=tipY,NormalRate=Math.Min(.60,Math.Abs(tangent-slope)),Lower=bend,ReachEnd=Math.Max(peak+1,pts[3].Y-.025*breadth),End=end,Slope=slope,Confidence=confidence};
        }

        internal PortraitAccessoryGuard(BitmapSource image,FaceMesh face,CancellationToken cancel,bool eyeArea,bool jawArea,bool assessOnly=false)
        {
            int width=image.PixelWidth,height=image.PixelHeight;
            var box=face.Box;
            left=Math.Max(0,(int)((box.x-.19*box.w)*width));
            top=Math.Max(0,(int)((box.y-.05*box.h)*height));
            int right=Math.Min(width,(int)Math.Ceiling((box.x+1.19*box.w)*width));
            int bottom=Math.Min(height,(int)Math.Ceiling((box.y+1.3*box.h)*height));
            scale=Math.Min(1,300/Math.Max(1,box.w*width));
            var crop=new CroppedBitmap(image,new Int32Rect(left,top,right-left,bottom-top));
            var small=new TransformedBitmap(crop,new ScaleTransform(scale,scale));
            var pixels=new FormatConvertedBitmap(small,PixelFormats.Bgra32,null,0);
            w=pixels.PixelWidth;h=pixels.PixelHeight;
            var rgb=new byte[w*h*4];pixels.CopyPixels(rgb,w*4,0);
            if(jawArea)PhotoJaw=PhotographedJaw.Find(face,rgb,w,h,left,top,scale,width,height);
            var grey=new byte[w*h];distance=new float[w*h];
            for(int i=0;i<grey.Length;i++){
                grey[i]=(byte)((29*rgb[4*i]+150*rgb[4*i+1]+77*rgb[4*i+2])/256);
                distance[i]=10000;
            }
            int r=Math.Max(2,(int)Math.Round(box.w*width*scale*.023));
            var regions=face.Regions.Value;
            // The photographed lash line sits outside the mesh's eye opening.
            // Use a wider exclusion for automatic seeds, leaving the tone and iris masks intact.
            var leftLid=eyeArea?new PortraitRegion(face,FaceMesh.LeftEye,2,5):regions.LeftEye;
            var rightLid=eyeArea?new PortraitRegion(face,FaceMesh.RightEye,2,5):regions.RightEye;
            var wire=new bool[w*h];
            var highlights=new bool[w*h];
            var histogram=new int[256];
            foreach(byte value in grey)histogram[value]++;
            int reference=0,total=0;
            while(reference<255&&(total+=histogram[reference])<.84*grey.Length)reference++;
            int bright=(int)Math.Max(42,Math.Min(165,.80*reference));
            // With one photographed eye, inner corners or forehead bounds on the
            // other side can be extrapolated by the detector. Do not propagate
            // those estimates into the usable eye. Keep the local ridge guard.
            bool pairedEyes=eyeArea&&face.UnobstructedEyes;
            bool bridge=pairedEyes&&HasBridge(face,grey,width,height,r);
            if(bridge)eyePadding=Math.Max(1,box.w*width*scale*.014);
#if !STABLE
            if(eyeArea&&face.VerifiedParts&&(face.Points[168].X<=.001||face.Points[168].X>=.999))
                PartialBridge=HasBridge(face,grey,width,height,r);
#endif
            bool updated=face.RevisedCropGuard||assessOnly;
            if(bridge&&face.CroppedCheek&&updated){
                bool cutLeft=face.CroppedJawSide==(face.Points[468].X<face.Points[473].X?0:1);
                clippedLensEdge=(int)Math.Round((cutLeft?box.x:box.x+box.w)*width);
                clippedLensDirection=cutLeft?1:-1;
                // Ridge samples need r+2 neighbours. Across this missing strip
                // the edge of the lens has no photographed continuation to warp.
                clippedLensMargin=(r+2)/scale;
            }
            double[] fringeLimit=null;
            if(eyeArea&&face.CroppedCheek&&!bridge){
                // In a very close crop, natural creases outside the opening can
                // be the strongest lines. Widen the lid exclusion only on a side
                // where the band above the lashes is predominantly bare skin.
                bool leftSkin=SkinAboveLid(face,159,rgb,width,height,r),rightSkin=SkinAboveLid(face,386,rgb,width,height,r);
                if(leftSkin)leftLid=new PortraitRegion(face,FaceMesh.LeftEye,3,13);
                if(rightSkin)rightLid=new PortraitRegion(face,FaceMesh.RightEye,3,13);
                if(updated&&pairedEyes&&!leftSkin&&!rightSkin)fringeLimit=FringeAtEyes(face,width,height);
            }
            RevisedGuardUseful=clippedLensEdge>=0||fringeLimit!=null;
            if(assessOnly)return;
            bool[] fringe=pairedEyes?new bool[w*h]:null;
            var tintedFringe=fringeLimit!=null?new bool[w*h]:null;
            var clearLeft=pairedEyes&&ClearAboveLid(face,159,grey,width,height,r,reference)
                ?new PortraitRegion(face,FaceMesh.LeftEye,2,10):null;
            var clearRight=pairedEyes&&ClearAboveLid(face,386,grey,width,height,r,reference)
                ?new PortraitRegion(face,FaceMesh.RightEye,2,10):null;
            for(int y=r+2;y<h-r-2;y++){
                cancel.ThrowIfCancellationRequested();
                for(int x=r+2;x<w-r-2;x++){
                    double nx=(left+(x+.5)/scale)/width,ny=(top+(y+.5)/scale)/height;
                    double u=(nx-box.x)/box.w,v=(ny-box.y)/box.h;
                    bool outer=u<.26||u>.74;
                    bool upper=v>.10&&v<.64;
                    bool jaw=jawArea&&v>.38;
                    int i=y*w+x,g=grey[i];
                    if(fringe!=null&&v>-.04&&v<.61&&u>-.10&&u<1.10)
                    {
                        // Trace dark connected hair down from the forehead. A lower
                        // lid or an isolated eyebrow cannot initiate a strand here.
                        int lineContrast=Math.Max(Math.Min(grey[i-r],grey[i+r])-g,
                            Math.Min(grey[i-2],grey[i+2])-g);
                        bool dark=g<Math.Max(23,.43*reference) || g<.91*reference && lineContrast>5;
                        // On a very close cropped portrait, lateral lighting can turn a
                        // whole cheek into one connected dark region. Continue a hair
                        // strand there only across a local ridge or low-chroma hair.
                        if(face.CroppedCheek&&dark){
                            int red=rgb[4*i+2],blue=rgb[4*i];
                            dark=lineContrast>8||g<.43*reference&&red-blue<Math.Max(8,.17*g);
                        }
                        bool tinted=tintedFringe!=null&&y<fringeLimit[x]&&(dark||g<.43*reference);
                        if(dark||tinted)
                        {
                            fringe[i]=dark&&(v<.08||FromRowAbove(fringe,i));
                            if(tinted)tintedFringe[i]=v<.08||FromRowAbove(tintedFringe,i);
                            // Dark lashes can touch the forehead component. Keep
                            // an exposed lid mobile when the skin above it is clear.
                            if((fringe[i]||tinted&&tintedFringe[i])&&upper&&(clearLeft==null||clearLeft.At(nx,ny)<.02)&&
                                (clearRight==null||clearRight.At(nx,ny)<.02))
                                distance[i]=Math.Min(distance[i],(float)(-Math.Max(1,r*1.12)));
                        }
                    }
                    if(!(eyeArea&&upper)&&!jaw)continue;
                    bool inLid=leftLid.At(nx,ny)>.02||rightLid.At(nx,ny)>.02;
                    if(inLid ||
                        regions.Lips.At(nx,ny)>.02)continue;
                    bool line=false,faintWire=false;
                    foreach(int direction in Directions){
                        int step=direction==0?1:direction==1?w:direction==2?w+1:w-1;
                        int along=direction==0?w:direction==1?1:direction==2?w-1:w+1;
                        int lo=Math.Min(grey[i-step*r],grey[i+step*r]);
                        int hi=Math.Max(grey[i-step*r],grey[i+step*r]);
                        int variation=Math.Max(Math.Abs(g-grey[i+along*2]),Math.Abs(g-grey[i-along*2]));
                        double ridge=Math.Max(lo-g,g-hi);
                        if(ridge>11+.85*variation)faintWire=true;
                        if(ridge>24+variation*.65){line=true;break;}
                    }
                    bool hair=upper&&outer&&g<48&&rgb[4*i+2]-rgb[4*i]<24;
                    if(eyeArea&&upper&&(line||hair||bridge&&faintWire))distance[i]=Math.Min(distance[i],0);
                    if(jaw&&faintWire){
                        wire[i]=true;
                        // A hanging metal or polished edge has small highlights along its
                        // length. Dark strands outside the skin should move with the contour.
                        highlights[i]=g>=bright;
                    }
                }
            }
            // Isolated creases and the skin-to-jacket boundary can look like metal
            // in a single cross-section. A jaw guard needs a connected hanging ridge.
            var queue=new int[w*h];
            var accepted=jawArea?new byte[w*h]:null;
#if !STABLE
            bool broadLowerTexture=false;
#endif
            for(int i=0;jawArea&&i<wire.Length;i++){
                if(!wire[i])continue;
                int head=0,count=1,brightCount=0,x0=i%w,x1=x0,y0=i/w,y1=y0;
                queue[0]=i;wire[i]=false;
                while(head<count){
                    int current=queue[head++],cx=current%w,cy=current/w;
                    if(highlights[current])brightCount++;
                    x0=Math.Min(x0,cx);x1=Math.Max(x1,cx);y0=Math.Min(y0,cy);y1=Math.Max(y1,cy);
                    for(int yy=-2;yy<=2;yy++)for(int xx=-2;xx<=2;xx++){
                        int j=current+yy*w+xx;
                        if(wire[j]){wire[j]=false;queue[count++]=j;}
                    }
                }
                double breadth=box.w*width*scale;
                if(brightCount<Math.Max(2,.012*count)||y1-y0<.15*breadth||count<.26*breadth||
                   count>.38*(x1-x0+1)*(y1-y0+1)&&x1-x0>.07*breadth)continue;
                // A broad, shadowed texture crossing the entire lower face can
                // fuse into a single ridge (e.g. salt-and-pepper stubble). It
                // should follow the skin. Preserve isolated wires and drops.
                double centre=((box.x+box.w*.5)*width-left)*scale;
                double lower=((box.y+box.h*.55)*height-top)*scale;
                if(x0<centre-.30*breadth&&x1>centre+.30*breadth&&x1-x0>.78*breadth&&
                    y0>lower&&y1-y0<x1-x0&&brightCount<.14*count){
#if !STABLE
                    broadLowerTexture=true;
#endif
                    continue;
                }
                ObserveHangingJaw(face,queue,count,x0,y0,x1,y1,width,height);
                ProtectShadowedDrop(face,queue,count,x0,y0,x1,y1,width,height);
                for(int k=0;k<count;k++){
                    int p=queue[k];distance[p]=Math.Min(distance[p],0);
                    // A shadowed metal ridge may still be brighter than both
                    // neighbours while remaining far below the global highlights.
                    bool raised=highlights[p];
                    foreach(int direction in Directions){
                        int step=direction==0?1:direction==1?w:direction==2?w+1:w-1;
                        if(grey[p]>Math.Max(3,grey[p]*.075)+Math.Max(grey[p-r*step],grey[p+r*step])){raised=true;break;}
                    }
                    accepted[p]=raised?(byte)2:(byte)1;
                }
            }
            if(jawArea){
                ProtectFiligree(face,accepted,width,height);
                ProtectLobeHighlights(face,grey,rgb,width,height);
                ProtectShadowSegment(face,grey,rgb,width,height,0);
                ProtectShadowSegment(face,grey,rgb,width,height,1);
#if !STABLE
                if(broadLowerTexture)FitBackdropLine(face,grey,width,height);
                ProtectChain(face,grey,width,height);
#endif
            }
            // Chamfer distance, followed by bilinear lookup during the inverse map.
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                int i=y*w+x;float d=distance[i];
                if(x>0)d=Math.Min(d,distance[i-1]+1);
                if(y>0){d=Math.Min(d,distance[i-w]+1);
                    if(x>0)d=Math.Min(d,distance[i-w-1]+1.4142f);
                    if(x+1<w)d=Math.Min(d,distance[i-w+1]+1.4142f);}
                distance[i]=d;
            }
            for(int y=h-1;y>=0;y--)for(int x=w-1;x>=0;x--){
                int i=y*w+x;float d=distance[i];
                if(x+1<w)d=Math.Min(d,distance[i+1]+1);
                if(y+1<h){d=Math.Min(d,distance[i+w]+1);
                    if(x>0)d=Math.Min(d,distance[i+w-1]+1.4142f);
                    if(x+1<w)d=Math.Min(d,distance[i+w+1]+1.4142f);}
                distance[i]=d;
            }
        }

        private bool FromRowAbove(bool[] mask,int i)
        {
            for(int dx=-2;dx<=2;dx++)if(mask[i-w+dx]||mask[i-2*w+dx])return true;
            return false;
        }

        private double[] FringeAtEyes(FaceMesh face,int width,int height)
        {
            // Coloured lighting gives hair a strong red-blue difference, just like
            // shaded skin. Track the dark mass from above, stopping before the
            // photographed eye openings so that an iris cannot become its root.
            var pupils=new[]{face.Points[468],face.Points[473]};
            var spans=new[]{Math.Abs(face.Points[133].X-face.Points[33].X)*width*scale,
                            Math.Abs(face.Points[362].X-face.Points[263].X)*width*scale};
            double ax=(pupils[0].X*width-left)*scale,ay=(pupils[0].Y*height-top)*scale;
            double bx=(pupils[1].X*width-left)*scale,by=(pupils[1].Y*height-top)*scale;
            if(Math.Abs(bx-ax)<2||Math.Abs(by-ay)>.85*Math.Abs(bx-ax))return null;
            var limits=new double[w];
            for(int x=0;x<w;x++){
                double line=ay+(by-ay)*(x-ax)/(bx-ax);
                double a=(x-ax)/Math.Max(1,.82*spans[0]),b=(x-bx)/Math.Max(1,.82*spans[1]);
                limits[x]=line-Math.Max(spans[0]*.43*Math.Max(0,1-a*a),spans[1]*.43*Math.Max(0,1-b*b));
            }
            return limits;
        }

        private bool ClearAboveLid(FaceMesh face,int upper,byte[] grey,int width,int height,int r,int reference)
        {
            int x=(int)Math.Round((face.Points[upper].X*width-left)*scale);
            int y=(int)Math.Round((face.Points[upper].Y*height-top)*scale)-3*r;
            int clear=0,total=0;
            for(int j=-r;j<=r;j++)for(int k=-r;k<=r;k++)
            {
                if(x+k<0||x+k>=w||y+j<0||y+j>=h)continue;
                if(grey[(y+j)*w+x+k]>.55*reference)clear++;
                total++;
            }
            return total>0&&clear>.68*total;
        }

        private bool SkinAboveLid(FaceMesh face,int upper,byte[] rgb,int width,int height,int r)
        {
            int x=(int)Math.Round((face.Points[upper].X*width-left)*scale);
            int y=(int)Math.Round((face.Points[upper].Y*height-top)*scale)-2*r;
            int skin=0,total=0;
            for(int j=-r;j<=r;j++)for(int k=-2*r;k<=2*r;k++){
                if(x+k<0||x+k>=w||y+j<0||y+j>=h)continue;
                int i=4*((y+j)*w+x+k),red=rgb[i+2],green=rgb[i+1],blue=rgb[i];
                if(red-green>7&&green>=blue&&red-blue>Math.Max(13,.18*red))skin++;
                total++;
            }
            return total>0&&skin>.81*total;
        }

        private bool HasBridge(FaceMesh face,byte[] grey,int width,int height,int r)
        {
            // The bridge continues horizontally across the gap between the inner
            // lid corners. Search a gently sloped path so head tilt is preserved.
            var a=face.Points[133];var b=face.Points[362];
            double ax=(a.X*width-left)*scale,bx=(b.X*width-left)*scale;
            double ay=(a.Y*height-top)*scale,by=(b.Y*height-top)*scale;
            int n=Math.Max(5,(int)(Math.Abs(bx-ax)*.71));
            for(int offset=-3*r;offset<=r;offset++)
            {
                int hits=0;
                for(int j=0;j<n;j++)
                {
                    double t=.14+.72*j/(n-1);
                    int x=(int)Math.Round(ax+(bx-ax)*t),y=(int)Math.Round(ay+(by-ay)*t+offset);
                    if(x<2||x>=w-2||y<=r||y>=h-r-1)continue;
                    int i=y*w+x,g=grey[i];
                    int ridge=Math.Max(Math.Min(grey[i-r*w],grey[i+r*w])-g,g-Math.Max(grey[i-r*w],grey[i+r*w]));
                    if(ridge>6+.55*Math.Abs(grey[i-2]-grey[i+2]))hits++;
                }
                if(hits>=.41*n)return true;
            }
            return false;
        }
        private static readonly int[] Directions={0,1,2,3};
#if !STABLE
        // Pigment stays at its source pixel, so it does not need the
        // extra travel clearance reserved for geometry around a lens.
        internal double PigmentClearance(int x,int y){return At(x,y)+Math.Max(0,eyePadding-1.4)/scale;}
#endif
        internal double At(int x,int y)
        {
            double edge=clippedLensEdge<0?10000:Math.Max(0,clippedLensDirection*(x-clippedLensEdge)-clippedLensMargin);
            double px=(x-left+.5)*scale-.5,py=(y-top+.5)*scale-.5;
#if !STABLE
            if(leftChain!=null){
                double linked=Math.Min(leftChain.Distance(px,py),rightChain.Distance(px,py));
                if(linked>0){
                    // Where the bright contour met a necklace, limit the
                    // change in clearance across neighbouring skin rows.
                    double radius=leftChain.Radius;
                    double side=PortraitRegion.Ease(.5+((leftChain.X+rightChain.X)*.5-px)/(4*radius));
                    double blend=side*(leftChain.SoftSamples>=4?1:.15)+(1-side)*(rightChain.SoftSamples>=4?1:.15);
                    if(blend>0){
                        double support=1.03+.14*PortraitRegion.Ease((blend-.15)/.85);
                        double t=linked/(support*radius);
                        linked*=1-blend*(1-1/Math.Sqrt(1+t*t));
                    }
                }
                edge=Math.Min(edge,linked/scale);
            }
#endif
            if(px<0||py<0||px>=w-1||py>=h-1)return edge;
            int ix=(int)px,iy=(int)py,i=iy*w+ix;
            double a=px-ix,b=py-iy;
            return Math.Min(edge,(((1-a)*distance[i]+a*distance[i+1])*(1-b)+((1-a)*distance[i+w]+a*distance[i+w+1])*b-.8-eyePadding)/scale);
        }
    }
}
