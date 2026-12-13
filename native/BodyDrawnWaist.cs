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
        // Walk from the garment edge into the photographed material. An isolated
        // printed thread is insufficient: the new tone must persist over two windows.
        private static double InnerClothBoundary(ushort[] row,int edge,int sign,double radius)
        {
            int w=row.Length/4,step=Math.Max(2,(int)Math.Round(.07*radius));
            int inside=edge+sign*step*2;
            if(inside<step||inside+step>=w)return radius*1.18;
            int last=(int)Math.Ceiling(radius*1.18);
            for(int d=step*4;d<last;d++){
                int x=edge+sign*d;
                if(x<step*2||x+step*2>=w)break;
                double change=0;
                for(int c=0;c<3;c++){
                    double anchor=.5*(row[4*inside+c]+row[4*(inside+sign*step)+c]);
                    double a=row[4*x+c]-anchor,b=row[4*(x+sign*step)+c]-anchor;
                    double jump=row[4*x+c]-row[4*(x-sign*step)+c];
                    if(a*b>0&&jump*a>0)change+=Math.Min(Math.Min(Math.Abs(a),Math.Abs(b)),1.8*Math.Abs(jump));
                }
                if(change>3*.135*65535)return Math.Max(step*3,d-1);
            }
            return radius*1.18;
        }

        private static void SmoothClothTrack(double[] centers,double[] limits,double radius)
        {
            // Use the median clearance as an upper bound. Propagate a nearby
            // tight sleeve gradually in both directions instead of changing the
            // available displacement abruptly between two scanlines.
            var raw=(double[])limits.Clone();
            var original=(double[])centers.Clone();
            var samples=new double[5];
            int radiusY=Math.Max(2,Math.Min(18,(int)Math.Round(.12*radius)));
            for(int i=0;i<limits.Length;i++){
                for(int k=-2;k<=2;k++)samples[k+2]=raw[Math.Max(0,Math.Min(raw.Length-1,i+k))];
                Array.Sort(samples);
                limits[i]=samples[2];
                double sum=0,weight=0;
                for(int j=Math.Max(0,i-radiusY);j<=Math.Min(i+radiusY,limits.Length-1);j++){
                    double t=radiusY+1-Math.Abs(i-j);
                    sum+=t*original[j];weight+=t;
                }
                centers[i]=sum/weight;
            }
            for(int i=1;i<limits.Length;i++)limits[i]=Math.Min(limits[i],limits[i-1]+.88);
            for(int i=limits.Length-2;i>=0;i--)limits[i]=Math.Min(limits[i],limits[i+1]+.88);
        }

        // Integrate a capped ramp velocity. Unlike a cubic easing on a very short
        // stroke, this retains more central travel without a steeper boundary.
        private static double ShortWaistTravel(double fraction)
        {
            const double ramp=.145;
            if(fraction>=1)return 1;
            if(fraction<=0)return 0;
            double t=Math.Min(fraction,1-fraction);
            double result=(t<ramp?.5*t*t/ramp:t-.5*ramp)/(1-ramp);
            return fraction>.5?1-result:result;
        }

        // The marked path is the garment guide. Span endpoints are hard cut-offs,
        // independent of the original path: the cuff can be moved without retracing.
        // The inverse map has a bounded slope on both sides of the garment.
        // One continuous edge trace and a shared outer ramp. Only ease the
        // stronger side of a join, so zero really restores the entire section
        // and equal strengths give the exact unsegmented result.
        private static double WaistSectionStrength(LocalEdits.WaistSections sections,double y,double h,double radius)
        {
            double a=h*sections.first*.01,b=h*sections.second*.01;
            double transition=Math.Min(radius*.52,h*.22);
            if(y<a)return sections.upper-Math.Max(0,sections.upper-sections.middle)*
                (1-Smooth((a-y)/Math.Min(a,transition)));
            if(y>=b)return sections.lower-Math.Max(0,sections.lower-sections.middle)*
                (1-Smooth((y-b)/Math.Min(h-b,transition)));
            double width=Math.Min(transition,(b-a)*.5);
            return sections.middle-Math.Max(0,sections.middle-sections.upper)*(1-Smooth((y-a)/width))
                -Math.Max(0,sections.middle-sections.lower)*(1-Smooth((b-y)/width));
        }

        private static void ApplyWaistSpan(WriteableBitmap output,LocalEdits.WaistSpan mark,
            LocalEdits.Mark[] path,BodyGuard guard,int w,int h,CancellationToken cancel)
        {
            var parts=mark as LocalEdits.DividedWaist;
            double start=path[0].y*h-.5,length=(path[path.Length-1].y-path[0].y)*h;
            double top=start+length*mark.begin*.01,bottom=start+length*mark.end*.01;
            double height=bottom-top,radius=mark.radius.Value*Math.Min(w,h);
            if(height<2||radius<1)return;
            int inward=mark.kind.StartsWith("waistLeft",StringComparison.Ordinal)?1:-1;
            int first=Math.Max(0,(int)Math.Ceiling(top)),last=Math.Min(h,(int)Math.Ceiling(bottom));
            double tight=mark.TrackedWaist?1-Smooth((mark.margin-14)/10.0):0;
            var edge=mark.TrackedWaist?TraceWaistEdge(output,path,first,last,w,h,radius,inward,tight,cancel):null;
            double print=edge!=null&&mark.margin>24
                ?WaistPrintCoverage(output,edge,first,inward,w,radius,cancel)*Smooth((mark.margin-28)/12.0):0;
            double outsideGuide=0;
            if(print>0&&edge.Length>0){
                // Average over the stroke. Reacting to a single dark
                // stripe can make an otherwise straight grid buckle.
                int part=0;
                for(int i=0;i<edge.Length;i++){
                    double v=(first+i+.5)/h;
                    while(part+2<path.Length&&path[part+1].y<v)part++;
                    double t=(v-path[part].y)/Math.Max(1e-8,path[part+1].y-path[part].y);
                    double guide=(path[part].x*(1-t)+path[part+1].x*t)*w-.5;
                    outsideGuide+=Smooth((guide-edge[i])*inward/(.07*radius));
                }
                outsideGuide=Smooth((outsideGuide/edge.Length-.56)/.23);
            }
            var armStops=print>0?WaistArmStops(output,edge,first,inward,w,radius,cancel):null;
            var contact=edge!=null&&armStops==null?WaistContactStops(output,edge,first,inward,w,radius,cancel):null;
            int left=Math.Max(0,(int)Math.Floor(path.Min(p=>p.x)*w-1.6*radius)-3);
            int right=Math.Min(w,(int)Math.Ceiling(path.Max(p=>p.x)*w+1.6*radius)+3);
            int width=right-left;
            if(width<4)return;
            double fade=Math.Min(.40*height,radius*.60);
            double outside=radius*.01*mark.margin;
            double brief=edge==null?0:Smooth((1.60-height/radius)/.50);
            double peak=Math.Min(radius*.167,height*.084)*mark.amount*.01;
            if(edge!=null){
                // Shorten the depth of compression on a check pattern. Keep the peak
                // shift, and taper it over more rows instead of bending each stripe.
                fade=Math.Min(.34*height,radius*(.60+.10*print));
                peak=Math.Min(radius*.167,height*.134)*mark.amount*.01;
            }
            var row=new ushort[width*4];var result=new ushort[row.Length];
            int seamWidth=tight>0&&mark.margin<6?(int)Math.Min(64,Math.Ceiling(peak)):0;
            double narrow=Smooth((radius-height*.38)/(.12*radius));
            var seam=seamWidth>0?new ushort[(last-first)*seamWidth*4]:null;
            var seamStart=seamWidth>0?new int[last-first]:null;
            int j=0;
            for(int y=Math.Max(0,(int)Math.Ceiling(top));y<h&&y<bottom;y++){
                cancel.ThrowIfCancellationRequested();
                double t=Math.Min(y-top,bottom-y);
                double ramp=Smooth(t/fade);
                if(brief>0)ramp+=brief*(ShortWaistTravel(t/(height*.285))-ramp);
                double move=peak*ramp;
                if(parts!=null)move*=WaistSectionStrength(parts.sections,y-top,height,radius)*.01;
                if(move<.005)continue;
                double v=(y+.5)/h;
                while(j+2<path.Length&&path[j+1].y<v)j++;
                double u=Math.Max(0,Math.Min(1,(v-path[j].y)/Math.Max(1e-8,path[j+1].y-path[j].y)));
                double line=(path[j].x*(1-u)+path[j+1].x*u)*w-.5-left;
                double drawn=line,pencil=line;
                double pinned=tight*(1-Smooth(mark.margin/6.0));
                pencil+=inward*Math.Max(0,radius-height*.38)*.10*pinned;
                if(edge!=null){
                    // The actual silhouette may sit inside a generously drawn guide.
                    // Keep room on its outer side for the transition even at zero margin.
                    double target=edge[y-first]-left+inward*Math.Max(-2,-.057*radius);
                    double follow=1-(.86+.08*print)*Smooth(Math.Max(0,Math.Min(1,(mark.margin-18)/20.0)));
                    line+=(target-line)*follow;
                    // Keep the compression just outside a guide
                    // drawn over dense checks within the garment.
                    line-=inward*radius*print*(.036+.108*outsideGuide);
                }
                // A short visible sliver must not carry the adjustment deep
                // into a neighbouring coat, even at a large radius.
                double band=outside+move,inner=Math.Min(radius*(.91-.54*print),height*.70);
                double soften=Math.Min(1,1.8*outside/move);
                var rect=new Int32Rect(left,y,width,1);
                output.CopyPixels(rect,row,width*8,0);Array.Copy(row,result,row.Length);
                // The extended contact shadow belongs to a wrist. Under
                // compression a colour-opponent adjustment can turn this narrow
                // strip grey. Estimate the underlying hue from the undistorted,
                // stationary wrist on the same row. Never cross a user guard.
                double greenRatio=0,blueRatio=0,armSupport=0;
                if(contact!=null&&guard==null){
                    double border=contact[y-first]*inward-left;
                    if(border>0&&border<width){
                        double redSum=0,greenSum=0,blueSum=0;
                        int pad=Math.Max(2,(int)Math.Round(radius*.045));
                        int middle=(int)Math.Round(border-inward*.13*radius);
                        for(int k=Math.Max(0,middle-pad);k<=Math.Min(width-1,middle+pad);k++){
                            int i=4*k;
                            if(row[i+3]!=65535||row[i]<row[i+1]+14*257||row[i+1]<row[i+2]+4*257)continue;
                            redSum+=row[i];greenSum+=row[i+1];blueSum+=row[i+2];armSupport++;
                        }
                        if(redSum>0){
                            greenRatio=greenSum/redSum;blueRatio=blueSum/redSum;
                            armSupport=Smooth((armSupport/(pad*2+1)-.45)/.4);
                        }
                    }
                }
                // At zero margin the exterior is pinned to a subpixel stroke.
                // A bright fraction of a cuff crossing the stroke can otherwise
                // remain between two copies of the dark contour. Only include
                // a pixel straddling the guide when its colour still belongs
                // to the inner material or a narrow valley that returns to it.
                if(pinned>0){
                    int stop=inward*((int)Math.Floor(pencil*inward-outside)+1);
                    int pad=Math.Max(1,(int)Math.Round(radius*.052));
                    for(int k=0;k<pad+2;k++){
                        int p=stop-inward;
                        if(p<pad||p>=width-pad||(p-drawn)*inward<-.5)break;
                        double inside=0,step=0,ends=0;
                        for(int c=p*4;c<p*4+3;c++){
                            ends+=Math.Abs(row[c+4*inward*pad]-row[c-4*inward*pad]);
                            inside+=Math.Abs(row[c]-row[c+4*inward*pad]);
                            step+=Math.Abs(row[c+4*inward*pad]-row[c-4*inward]);
                        }
                        if(inside>.36*step&&ends>.33*inside&&Math.Max(step,inside)>=3*257*18)break;
                        stop=p;
                        pencil+=(stop+inward*(outside-.01)-pencil)*pinned;
                    }
                }
                for(int x=Math.Max(0,(int)(line-radius*1.36));x<Math.Min(width,(int)Math.Ceiling(line+radius*1.36));x++){
                    double z=(x-line)*inward;
                    if(edge!=null&&(x-pencil)*inward<=-outside)continue;
                    if(z>=inner||row[x*4+3]!=65535)continue;
                    double factor=0;
                    if(tight<1&&z>-outside){
                        if(z<move){
                            double k=(z+outside)/band;
                            factor=k+soften*(Smooth(k)-k);
                            if(edge!=null&&outside<move)factor+=(1-factor)*.26*(1-outside/move);
                        }else factor=Smooth((inner-z)/(inner-move));
                        if(edge!=null){
                            double gap=(x-pencil)*inward+outside;
                            factor*=Smooth(gap/Math.Max(.38,move*.095));
                        }
                    }
                    if(tight>0){
                        // Measure the ramp from the fixed pencil boundary to the
                        // garment, not from the garment to itself. A narrow exterior
                        // must still sample a range of donor pixels along each row.
                        double gap=(x-pencil)*inward+outside;
                        double clearance=(line-pencil)*inward+outside;
                        double reserve=Math.Max(1.0,clearance-.035*radius);
                        double end=move+reserve;
                        double ratio=gap/end;
                        double curve=Math.Min(.22,reserve/move);
                        double span=gap<end?ratio+curve*(Smooth(ratio)-ratio)
                            :Smooth((inner-z)/Math.Max(.1,inner+clearance-end));
                        if(pinned>0){
                            double peakAt=Math.Max(2,clearance+move);
                            double pinnedFactor=gap<peakAt?.22+.78*gap/peakAt:
                                Smooth((inner-z)/Math.Max(.1,inner+clearance-peakAt));
                            // Retain the donor on the editable side until the
                            // feather has cleared the stationary sleeve.
                            double free=Math.Max(0,(x-drawn)*inward+outside);
                            double join=Smooth(free/2.5);
                            double travel=move*pinnedFactor;
                            double limit=gap+.90;
                            double shoulder=Math.Max(0,1-Math.Abs(travel-limit));
                            // Ease into a shortened guide. Preserve the first
                            // complete dark cuff pixel when the user placed
                            // the pencil directly on the exterior.
                            double core=Math.Min(travel,limit);
                            pinnedFactor=(core*(1-narrow*(1-join))-.25*shoulder*shoulder*(1-narrow))/move;
                            span+=pinned*(pinnedFactor-span);
                        }
                        factor+=tight*(span-factor);
                    }
                    if(armStops!=null){
                        double room=(left+x)*inward-armStops[y-first];
                        factor*=1-Smooth(print*2)*(1-Smooth(room/Math.Max(2,1.65*move)));
                    }
                    if(contact!=null){
                        double room=(left+x)*inward-contact[y-first];
                        factor=Math.Min(factor,Math.Max(0,.88*room/move));
                    }
                    double shift=inward*move*factor;
                    if(Math.Abs(shift)<.005)continue;
                    double sx=left+x-shift,sy=y;
                    if(guard!=null){
                        sx+=guard.At(left+x,y)*shift;guard.LimitLine(left+x,y,ref sx,ref sy);
                        if(guard.SamplesProtected(sx,sy))continue;
                    }
                    sx-=left;
                    if(sx<0||sx>=width-1||Math.Abs(sx-x)<.005)continue;
                    int k0=(int)sx*4;
                    if(row[k0+3]!=65535||row[k0+7]!=65535)continue;
                    Bilinear(row,width,sx,0,1,result,x*4);
                    if(pinned>0){
                        double gap=(x-pencil)*inward+outside;
                        double blend=pinned*Smooth(move/2)*(1-Smooth(gap/Math.Max(7,1.1*move)));
                        // Cross-fade towards the stationary side of the seam.
                        // A line or a protected feature also limits this donor.
                        if(blend>0){
                            int fixedPixel=inward*(int)Math.Floor(pencil*inward-outside);
                            if(guard!=null){
                                double bx=left+fixedPixel,by=y;
                                guard.LimitLine(left+x,y,ref bx,ref by);
                                if(bx!=left+fixedPixel||by!=y||fixedPixel<0||fixedPixel>=width||
                                   guard.SamplesProtected(bx,by))blend=0;
                                else blend*=Math.Min(1,Math.Abs((x-sx)/shift));
                            }
                            if(blend>0&&fixedPixel>=0&&fixedPixel<width&&row[4*fixedPixel+3]==65535){
                                for(int c=0;c<3;c++)result[4*x+c]=(ushort)Math.Round(
                                    result[4*x+c]+blend*(row[4*fixedPixel+c]-result[4*x+c]));
                            }
                        }
                    }
                    // The stretched contact shadow must not borrow the wrist's
                    // full warmth. Attenuate only chroma near the fixed edge;
                    // use the final guarded lookup so a protected pixel stays
                    // put. Let the effect fall off again inside the garment.
                    if(contact!=null){
                        double depth=(left+sx)*inward-contact[y-first];
                        double local=1-Smooth((depth/radius-.032)/.040);
                        if(local<=0||result[x*4]<=result[x*4+1])continue;
                        int ix=x*4;
                        double warm=Smooth((result[ix+1]-result[ix+2])/(8*257.0));
                        double reach=Smooth(Math.Abs(x-sx)/Math.Max(1,.047*radius));
                        // Preserve green/blue contrast at a cool cloth boundary. Moving
                        // just the red opponent instead of all chroma avoids losing
                        // this cue against the dark folds of a sleeve.
                        double red=(.42+.21*reach)*local*warm*reach*(result[ix]-result[ix+1]);
                        double gain=.299/.701*red;
                        result[ix]=(ushort)Math.Round(result[ix]-red);
                        for(int c=ix+1;c<ix+3;c++)result[c]=(ushort)Math.Min(65535,Math.Round(result[c]+gain));
                        if(armSupport>0){
                            double amount=armSupport*local*reach*Smooth((result[ix+1]-result[ix+2])/(4*257.0));
                            double green=result[ix]*greenRatio,blue=result[ix]*blueRatio;
                            result[ix+1]=(ushort)Math.Round(result[ix+1]+amount*(green-result[ix+1]));
                            result[ix+2]=(ushort)Math.Round(result[ix+2]+amount*(blue-result[ix+2]));
                        }
                    }
                }
                if(seam!=null){
                    int at=y-first;
                    int startX=inward*((int)Math.Floor(pencil*inward-outside)+1);
                    seamStart[at]=startX;
                    double backing=guard==null&&radius>=20?PreserveCuff(row,result,startX,inward,radius,move,pinned):0;
                    for(int k=0;k<seamWidth;k++){
                        int x=startX+k*inward;
                        if(x<0||x>=width)continue;
                        int c=x*4;
                        if(result[c]==row[c]&&result[c+1]==row[c+1]&&result[c+2]==row[c+2])continue;
                        int dest=(at*seamWidth+k)*4;
                        for(int channel=0;channel<3;channel++)seam[dest+channel]=result[c+channel];
                        seam[dest+3]=(ushort)Math.Round(65535*pinned*(1-backing)*Smooth((move-k)/Math.Max(1,.45*move)));
                    }
                }
                output.WritePixels(rect,result,width*8,0);
            }
            if(seam!=null)BlendPinnedSeam(output,seam,seamStart,seamWidth,left,first,width,inward,cancel);
        }

        // A short dark silhouette against a brighter, even background can
        // be stretched sideways by the pinned seam. Keep the actual silhouette,
        // including its tapered end. Require a smooth exterior sample on all
        // three channels before continuing its shaded colour behind the arm.
        private static double PreserveCuff(ushort[] row,ushort[] result,int start,int inward,
            double radius,double move,double pinned)
        {
            int w=row.Length/4,pad=Math.Max(4,(int)Math.Round(.13*radius));
            int reach=Math.Max(15,(int)Math.Round(.38*radius));
            int width=(int)Math.Ceiling(move)+pad;
            int anchor=start-inward*reach,last=anchor-inward*width;
            int inside=start+inward*Math.Max(width,3*pad);
            if(last<0||last>=w||inside<0||inside>=w)return 0;
            double amount=pinned*Smooth((move-1)/2),scale=1;
            int tip=-2*pad;
            if(amount<=0)return 0;
            for(int k=-reach-width;k<=Math.Max(width,3*pad);k++)
                if(row[4*(start+inward*k)+3]!=65535)return 0;
            for(int c=0;c<3;c++){
                double inner=0,outer=0,min=65535,max=0,dark=65535;
                for(int k=0;k<pad;k++)inner+=row[4*(start+inward*(2*pad+k))+c];
                for(int k=0;k<width;k++){
                    double value=row[4*(anchor-inward*k)+c];
                    outer+=value;min=Math.Min(min,value);max=Math.Max(max,value);
                }
                inner/=pad;outer/=width;
                if(outer<=inner||outer-inner>45*257||max-min>29*257)return 0;
                scale=Math.Min(scale,.93*inner/outer);
                int below=0;
                for(int k=-2*pad;k<reach;k++){
                    double pixel=row[4*(start-inward*k)+c];
                    dark=Math.Min(dark,pixel);
                    if(pixel<inner-14*257){below++;tip=Math.Max(tip,-k);}
                }
                amount=Math.Min(amount,Smooth((inner-dark-10*257)/(23*257))*
                    Smooth((.46-below/radius)/.13));
            }
            if(amount<=0||tip < -pad)return 0;
            for(int k=0;k<width;k++){
                int i=4*(start+inward*k),donor=4*(anchor-inward*k);
                if(result[i]==row[i]&&result[i+1]==row[i+1]&&result[i+2]==row[i+2])continue;
                double a=amount*Smooth((width-k)*2.0/pad)*Smooth((move+tip-k+1.25)/1.6);
                double cover=Smooth((k-tip+.3)/1.65)*Smooth((move+tip-k+.6)/1.9);
                for(int c=0;c<3;c++){
                    double gap=Math.Min(0,Math.Max(-13*257,row[donor+c]*scale-row[i+c]));
                    double target=row[i+c]+cover*gap;
                    double mix=target<result[i+c]?Smooth((result[i+c]-target)/(16*257)):Smooth((target-result[i+c])/(9*257));
                    result[i+c]=(ushort)Math.Round(result[i+c]+mix*a*(target-result[i+c]));
                }
            }
            return amount;
        }

        // In a narrow dark fold a subpixel jump between stationary rows can
        // create repeated horizontal bands. Compare only pixels already moved
        // on adjacent rows at the same depth in the compressed seam.
        private static void BlendPinnedSeam(WriteableBitmap output,ushort[] seam,int[] starts,int width,
            int left,int first,int available,int inward,CancellationToken cancel)
        {
            var row=new ushort[width*4];
            for(int i=0;i<starts.Length;i++){
                cancel.ThrowIfCancellationRequested();
                int x0=starts[i]+Math.Min(0,(width-1)*inward);
                if(x0<0||x0+width>available)continue;
                var rect=new Int32Rect(left+x0,first+i,width,1);
                output.CopyPixels(rect,row,width*8,0);
                bool changed=false;
                for(int k=0;k<width;k++){
                    int pos=(i*width+k)*4;
                    if(seam[pos+3]==0)continue;
                    for(int c=0;c<3;c++){
                        double total=0,sum=0;
                        for(int j=Math.Max(0,i-4);j<=Math.Min(i+4,starts.Length-1);j++){
                            int other=(j*width+k)*4;
                            if(seam[other+3]==0||Math.Abs(starts[j]-starts[i])>4)continue;
                            double weight=5-Math.Abs(i-j);
                            weight*=1-Smooth((Math.Abs((int)seam[other+c]-seam[pos+c])/257.0-33)/17);
                            sum+=weight*seam[other+c];
                            total+=weight;
                        }
                        double value=seam[pos+c];
                        // Follow the cuff over a continuous strip rather than
                        // letting the near edge switch donors row by row.
                        double delta=(sum/total-value)*seam[pos+3]/65535;
                        // Avoid deepening a shadow next to a fixed highlight.
                        if(delta<0){
                            double depth=Smooth((k-1)/4.0);
                            double low=Math.Max(-7*257,delta*.76);
                            delta=low+depth*(delta-low);
                        }
                        row[4*(starts[i]+k*inward-x0)+c]=(ushort)Math.Round(value+delta);
                    }
                    changed=true;
                }
                if(changed)output.WritePixels(rect,row,width*8,0);
            }
        }

        private static BitmapSource ApplyDrawnWaist(BitmapSource image,LocalEdits.AreaMark[] marks,LocalEdits.Stroke[] brushes,CancellationToken cancel)
        {
            int w=image.PixelWidth,h=image.PixelHeight;
            if(w<4||h<3)return image;
            var protect=brushes!=null&&brushes.Any(s=>s.kind=="protect")?LocalEdits.RepairCoverage(w,h,brushes,true,cancel):null;
            var guards=marks.Where(m=>!m.WaistContour&&!m.ShoulderLevel&&m.kind!="redactRect").ToArray();
            var guard=guards.Length>0||protect!=null?new BodyGuard(guards,w,h,protect,cancel):null;
            if(image.Format!=PixelFormats.Rgba64)image=new FormatConvertedBitmap(image,PixelFormats.Rgba64,null,0);
            var output=new WriteableBitmap(image);
            foreach(var mark in marks.OfType<LocalEdits.ContourMark>().Where(m=>m.WaistContour)){
                if(mark.amount<=0)continue;
                var path=mark.points.OrderBy(p=>p.y).ToArray();
                if(mark.BoundedWaist){
                    ApplyWaistSpan(output,(LocalEdits.WaistSpan)mark,path,guard,w,h,cancel);
                    continue;
                }
                double radius=mark.radius.Value*Math.Min(w,h),top=path[0].y*h-.5,bottom=path[path.Length-1].y*h-.5;
                double cap=Math.Max(1,Math.Min((bottom-top)*.12,radius*.16));
                double fade=Math.Max(2,Math.Min((bottom-top)*.28,radius*.52));
                if(mark.SmoothWaist){
                    cap=Math.Min((bottom-top)*.20,radius*.28);
                    fade=Math.Max(2,Math.Min((bottom-top)*.42,radius*.7));
                }
                int first=Math.Max(0,(int)Math.Floor(top-cap)),last=Math.Min(h-1,(int)Math.Ceiling(bottom+cap));
                int left=Math.Max(0,(int)Math.Floor(path.Min(p=>p.x)*w-1.7*radius)-3);
                int right=Math.Min(w,(int)Math.Ceiling(path.Max(p=>p.x)*w+1.7*radius)+3);
                if(right-left<4||first>last)continue;
                int width=right-left;var row=new ushort[width*4];var result=new ushort[row.Length];
                var centers=new double[last-first+1];
                var pin=mark.PinnedEdge?new double[centers.Length]:null;
                int inward=mark.kind.StartsWith("waistLeft",StringComparison.Ordinal)?1:-1;
                var boundaries=mark.FollowsCloth?new double[centers.Length]:null;
                int j=0;
                for(int y=first;y<=last;y++){
                    cancel.ThrowIfCancellationRequested();
                    double v=(y+.5)/h;
                    while(j+2<path.Length&&path[j+1].y<v)j++;
                    double t=Math.Max(0,Math.Min(1,(v-path[j].y)/Math.Max(1e-8,path[j+1].y-path[j].y)));
                    double x=(path[j].x*(1-t)+path[j+1].x*t)*w-.5-left;
                    image.CopyPixels(new Int32Rect(left,y,width,1),row,width*8,0);
                    // Search only within the drawn boundary's immediate neighbourhood.
                    // Distance bias keeps a nearby printed seam from stealing the stroke.
                    double reach=Math.Max(2,Math.Min(.15*radius,.006*Math.Min(w,h))),best=0,edge=x;
                    int start=Math.Max(2,(int)Math.Ceiling(x-reach)),end=Math.Min(width-3,(int)Math.Floor(x+reach));
                    for(int k=start;k<=end;k++){
                        double gradient=0;
                        for(int c=0;c<3;c++)gradient+=Math.Abs(row[(k-2)*4+c]-row[(k+2)*4+c]);
                        double score=gradient/(1+.32*Math.Abs(k-x));
                        if(score>best){best=score;edge=k;}
                    }
                    centers[y-first]=best>1800?edge:x;
                    if(boundaries!=null)boundaries[y-first]=InnerClothBoundary(row,(int)Math.Round(centers[y-first]),inward,radius);
                    if(mark.PinnedEdge){
                        // Prefer sustained transitions over individual check threads.
                        // The guide is approximate and can be a few pixels inside the cloth.
                        int span=Math.Max(3,(int)Math.Round(radius*.104));
                        int seek=Math.Max(3,(int)Math.Round(radius*.27));
                        double highest=0,found=x;
                        for(int k=Math.Max(span,(int)x-seek);k<=Math.Min(width-span-1,(int)x+seek);k++){
                            double grad=0;
                            for(int c=0;c<3;c++){
                                double across=0;
                                for(int u=1;u<=span;u++)across+=row[4*(k+u)+c]-row[4*(k-u)+c];
                                grad+=Math.Abs(across)/span;
                            }
                            double score=grad/(1+Math.Abs(k-x)*.045);
                            if(score>highest){highest=score;found=k;}
                        }
                        // Look for an edge inside the specified boundary. A strong
                        // neighbouring sleeve must not pull the anchor outside.
                        pin[y-first]=x;
                        double measured=highest>7200?found:x;
                        centers[y-first]=x+inward*Math.Max(0,inward*(measured-x));
                        // Do not mistake a print inside a continuous garment for a cuff.
                        if(boundaries!=null)boundaries[y-first]=Math.Max(radius*.81,boundaries[y-first]);
                    }
                }
                if(mark.SmoothWaist)SmoothClothTrack(centers,boundaries,radius);
                // When a narrow gap opens next to the fixed sleeve, smooth
                // only the stretched exterior sample along the same contour.
                var outer=pin!=null && guard==null?new double[centers.Length*3]:null;
                double inset=Math.Min(.7,radius*.014);
                if(outer!=null){
                    for(int k=0;k<pin.Length;k++){
                        int sample=Math.Max(0,Math.Min(width-1,(int)Math.Round(pin[k]-inward*1.65)));
                        image.CopyPixels(new Int32Rect(left+sample,first+k,1,1),row,8,0);
                        for(int c=0;c<3;c++)outer[3*k+c]=row[3]==65535?row[c]:-1;
                    }
                }
                var neighborhood=new double[5];
                for(int y=first;y<=last;y++){
                    cancel.ThrowIfCancellationRequested();
                    int at=y-first;double edge=(centers[Math.Max(0,at-2)]+2*centers[at]+centers[Math.Min(centers.Length-1,at+2)])*.25;
                    double taper=Smooth((y-top+cap)/fade)*Smooth((bottom+cap-y)/fade);
                    double move=inward*.24*radius*mark.amount/100*taper;
                    double innerReach=1.18*radius;
                    if(boundaries!=null){
                        for(int k=0;k<5;k++)neighborhood[k]=boundaries[Math.Max(0,Math.Min(at+k-2,boundaries.Length-1))];
                        Array.Sort(neighborhood);
                        double boundary=mark.SmoothWaist?boundaries[at]:neighborhood[2];
                        if(boundary<innerReach){
                            move=inward*Math.Min(Math.Abs(move),.40*boundary);
                            innerReach=Math.Max(1,boundary-Math.Abs(move));
                        }
                    }
                    if(mark.PinnedEdge)move=inward*Math.Min(Math.Abs(move),.155*radius);
                    if(Math.Abs(move)<.006)continue;
                    var rect=new Int32Rect(left,y,width,1);
                    output.CopyPixels(rect,row,width*8,0);Array.Copy(row,result,row.Length);
                    if(pin!=null)edge=pin[at]+inward*Math.Max(inset,(edge-pin[at])*inward);
                    double destination=edge+move;
                    // Keep a fixed outer strip at the photographed edge when a wrist
                    // or frame is nearby. The ramp remains at least twice the move.
                    double exterior=mark.WristGuard?.24*radius+Math.Abs(move):.82*radius;
                    for(int x=Math.Max(0,(int)(destination-radius*1.2));x<Math.Min(width,(int)Math.Ceiling(destination+radius*1.2));x++){
                        double reach=(x-destination)*inward<0?exterior:innerReach;
                        double shift=move*Smooth(1-Math.Abs(x-destination)/reach);
                        if(mark.PinnedEdge && (x-destination)*inward<0){
                            double fixedEdge=pin[at]+inward*inset;
                            double depth=(x-fixedEdge)*inward, gap=(destination-fixedEdge)*inward;
                            double band=.4;
                            if(gap<Math.Abs(move))gap=Math.Abs(move);
                            if(depth<=-band)continue;
                            double t=(depth+band)/(gap+band);
                            // Ramp from a fixed exterior into full translation;
                            // bound the slope so donor coordinates never reverse.
                            shift=move*t;
                        }
                        if(Math.Abs(shift)<.006)continue;
                        double sx=x+left-shift,sy=y;
                        if(guard!=null){
                            double keep=guard.At(left+x,y);
                            sx+=keep*shift;guard.LimitLine(left+x,y,ref sx,ref sy);
                        }
                        sx=Math.Max(left,Math.Min(right-1,sx));
                        if(Math.Abs(sx-(x+left))<.006||guard!=null&&guard.SamplesProtected(sx,y))continue;
                        Bilinear(row,width,sx-left,0,1,result,x*4);
                        if(outer!=null){
                            double depth=(x-pin[at])*inward-inset, gap=(destination-pin[at])*inward-inset;
                            if(depth>0 && gap>depth && result[x*4+3]==65535){
                                double mix=Smooth(depth/1.8)*Smooth((gap-depth)/3.5)
                                    *Smooth(2.3-gap/Math.Abs(move));
                                for(int c=0;c<3;c++){
                                    double sum=0,weights=0;
                                    for(int k=-3;k<=3;k++){
                                        double v=outer[3*Math.Max(0,Math.Min(centers.Length-1,at+k))+c];
                                        if(v<0)continue;
                                        sum+=(4-Math.Abs(k))*v;weights+=4-Math.Abs(k);
                                    }
                                    int index=4*x+c;
                                    if(weights>0)result[index]=(ushort)Math.Round(result[index]*(1-mix)+mix*sum/weights);
                                }
                            }
                        }

                    }
                    output.WritePixels(rect,result,width*8,0);
                }
            }
            output.Freeze();return output;
        }
    }
}
#endif

