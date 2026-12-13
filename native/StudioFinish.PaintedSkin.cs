using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class StudioFinish
    {
        // Preserve colour direction near the display ceiling. A maximum code at or
        // above 65280 already appears clipped on an 8-bit view. Start reducing gain
        // only after a third of the room is used, then smoothly approach the ceiling.
        internal static double HighlightGain(double code,double increase)
        {
            double room=65279-code;
            if(room<=0)return 0;
            if(increase<=room/3)return 1;
            double knee=room/3,remaining=room-knee,excess=increase-knee;
            return (knee+remaining*excess/(remaining+excess))/increase;
        }

        internal static int SpotRadius(int shortEdge){
            return Math.Max(3,Math.Min(42,(int)Math.Round(shortEdge*.009)));
        }
        private static readonly int[] RayX={10,9,7,4,0,-4,-7,-9},RayY={0,4,7,9,10,9,7,4};

        private static double SkinBase(ushort[] line,int i,int pitch){
            return (4d*line[i]+line[i-4]+line[i+4]+line[i-pitch]+line[i+pitch])/(8*65535d);
        }

        // A short hair can look like an isolated dark spot when a direction
        // sample lands between two pixels. Across its neighbourhood the edge
        // normals still agree. A round spot gives comparable gradient energy
        // on both axes. Use the tensor only on dark, supported candidates.
        private static double SpotRoundness(ushort[] pixels,int center,int pitch,int r)
        {
            int step=Math.Max(1,(r+2)/5),offset=Math.Max(1,r/9);
            double xx=0,xy=0,yy=0;
            for(int v=-2;v<=2;v++)for(int u=-2;u<=2;u++){
                int i=center+step*(v*pitch+4*u);
                int horizontal=offset*4,vertical=offset*pitch;
                double dx=Brightness(pixels,i+horizontal)-Brightness(pixels,i-horizontal);
                double dy=Brightness(pixels,i+vertical)-Brightness(pixels,i-vertical);
                double a=Brightness(pixels,i+horizontal+vertical)-Brightness(pixels,i-horizontal-vertical);
                double b=Brightness(pixels,i+horizontal-vertical)-Brightness(pixels,i-horizontal+vertical);
                dx=2*dx+a+b;dy=2*dy+a-b;
                xx+=dx*dx;xy+=dx*dy;yy+=dy*dy;
            }
            double coherence=Math.Sqrt((xx-yy)*(xx-yy)+4*xy*xy)/Math.Max(.000001,xx+yy);
            return 1-Ramp((coherence-.40)/.13);
        }

        // The dark intersection of a check or two crossing hairs can be
        // circular too. A skin spot should have a reasonably consistent
        // surrounding colour both close to the centre and farther out.
        private static double SpotBanks(ushort[] raw,int center,int pitch,int[] ray,bool close,double baseY,double restore)
        {
            int good=0;
            double y=0,yy=0,r=0,b=0,rr=0,bb=0,dx=0,dy=0,roughness=0;
            for(int k=0;k<8;k++)for(int sign=-1;sign<=1;sign+=2){
                int p=center+sign*ray[k];
                double l=Brightness(raw,p),scale=(l+.15)*65535;
                if(close&&l>baseY+.008)good++;
                if(!close)roughness+=Math.Abs(l-.25*(Brightness(raw,p-4)+Brightness(raw,p+4)+
                    Brightness(raw,p-pitch)+Brightness(raw,p+pitch)));
                double red=(raw[p]-raw[p+1])/scale,blue=(raw[p+2]-raw[p+1])/scale;
                y+=l;yy+=l*l;dx+=l*sign*RayX[k];dy+=l*sign*RayY[k];
                r+=red;rr+=red*red;
                b+=blue;bb+=blue*blue;
            }
            // Subtract the linear slope of the surrounding light. The
            // two ray vectors each have squared length 784 over 16 samples.
            double variance=yy-y*y/16;
            double residual=(variance-(dx*dx+dy*dy)/784)/16;
            double spread=variance/16;
            double colour=(rr+bb-(r*r+b*b)/16)/16;
            double depth=y/16-baseY;
            double support=close?1:1-Ramp((roughness/16-.004)/.004)*(1-Ramp((depth-.048)/.021));
            if(!close){
                double chroma=Math.Sqrt(r*r+b*b)/16;
                double white=Ramp((y/16-.54)/.20)*(1-Ramp((chroma-.083)/.050));
                support*=1-white;
            }
            if(close&&good<12)restore=0;
            if(!close){
                // A deep, compact mark can sit on coarse skin texture. Keep
                // the colour and broad variance checks in that case.
                double trend=Math.Max(0,spread-residual);
                double coloured=Ramp((Math.Sqrt(r*r+b*b)/16-.19)/.085);
                double local=spread-.95*trend*coloured;
                restore=Ramp(((r-b)/16-.125)/.10)*Ramp((depth-.071)/.044)*
                    Ramp((.0016-local)/.0008)*Ramp((.0025-colour)/.0014)*
                    Ramp((depth-1.12*Math.Sqrt(Math.Max(0,spread)))/.05);
            }
            double core=close?Ramp((y/16-baseY-.009)/.018):1;
            return Math.Max(restore,support*core*Ramp((.00051-residual)/.00036)*
                Ramp(((close?.0016:.0022)-spread)/(close?.0012:.0016))*Ramp((.004-colour)/.0028));
        }

        // Measure the reference once. The first stroke defines an anchor only,
        // subsequent paint and erase strokes define the actual correction area.
        private static double[] ReferenceChroma(BitmapSource source,LocalEdits.Mark sample,int radius)
        {
            int w=source.PixelWidth,h=source.PixelHeight;
            int x=(int)Math.Round(sample.x*(w-1)),y=(int)Math.Round(sample.y*(h-1));
            int l=Math.Max(0,x-radius),t=Math.Max(0,y-radius);
            var rect=new Int32Rect(l,t,Math.Min(w,x+radius+1)-l,Math.Min(h,y+radius+1)-t);
            var pixels=new ushort[rect.Width*rect.Height*4];
            source.CopyPixels(rect,pixels,rect.Width*8,0);
            var rg=new double[pixels.Length/4];var bg=new double[rg.Length];var light=new double[rg.Length];int n=0;
            for(int i=0;i<pixels.Length;i+=4){
                if(pixels[i+3]!=65535)continue;
                light[n]=Brightness(pixels,i);double denom=.16+light[n];
                rg[n]=(pixels[i]-pixels[i+1])/(65535d*denom);
                bg[n++]=(pixels[i+2]-pixels[i+1])/(65535d*denom);
            }
            if(n==0)return null;
            Array.Sort(rg,0,n);Array.Sort(bg,0,n);Array.Sort(light,0,n);
            double span=light[(9*n)/10]-light[n/10];
            double scatter=rg[(9*n)/10]-rg[n/10]+bg[(9*n)/10]-bg[n/10];
            return new[]{rg[n/2],bg[n/2],light[n/2],Math.Sqrt(rg[n/2]*rg[n/2]+bg[n/2]*bg[n/2]),span,scatter};
        }

        internal static BitmapSource RefinePaintedSkin(BitmapSource source,double strength,Func<int,int,double> coverage,
            int shortEdge,LocalEdits.Mark reference,CancellationToken cancel,int mode=0,Func<int,int,double> softCoverage=null)
        {
            var src=source.Format==PixelFormats.Rgba64?source:new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);
            int w=src.PixelWidth,h=src.PixelHeight,r=SpotRadius(shortEdge),pitch=4*w;
            if(mode==2)r*=2;
            int step=Math.Max(1,r/3);
            var sample=reference==null?null:ReferenceChroma(src,reference,step);
            if(reference!=null&&sample==null)return source;
            int reach=mode==3?0:sample!=null?step:r+1;
            if(w<=reach*2||h<=reach*2)return source;
            int[] ray=new int[8];
            for(int k=0;k<8;k++)ray[k]=4*(int)Math.Round(RayX[k]*r*.1)+pitch*(int)Math.Round(RayY[k]*r*.1);
            int[] inner=null;
            if(mode==1){
                inner=new int[8];
                int mid=Math.Max(1,(int)Math.Round(.38*r));
                for(int k=0;k<8;k++)inner[k]=4*(int)Math.Round(RayX[k]*mid*.1)+pitch*(int)Math.Round(RayY[k]*mid*.1);
            }
            var opposite=new double[8];
            var ordered=new double[8];var delta=new double[3];
            var result=new WriteableBitmap(src);
            int rows=Math.Max(4,Math.Min(96,400000/w));
            for(int first=reach;first<h-reach;first+=rows){
                cancel.ThrowIfCancellationRequested();
                int count=Math.Min(rows,h-first-reach);
                var raw=new ushort[pitch*(count+2*reach)];var output=new ushort[count*pitch];
                src.CopyPixels(new Int32Rect(0,first-reach,w,count+2*reach),raw,pitch*2,0);
                Array.Copy(raw,reach*pitch,output,0,output.Length);
                bool touched=false;
                for(int j=0;j<count;j++)for(int x=reach;x<w-reach;x++){
                    double weight=coverage(x,j+first)*strength*.01;
                    int o=j*pitch+4*x,i=o+reach*pitch;
                    if(weight<=0||raw[i+3]!=65535)continue;
                    if(mode==3){
                        // Local fill in the photographed mask, independent of eye landmarks.
                        // A common exposure gain rolls off on specular highlights.
                        double y=Brightness(raw,i);
                        double peak=Math.Max(raw[i],Math.Max(raw[i+1],raw[i+2]));
                        double add=.34*weight*Ramp((y-.025)/.095)*Ramp((.90-y)/.57);
                        // A bright stage-lit face needs far less fill than a face in shadow.
                        // Roll it off before the brightest channel loses local contrast.
                        add*=1-.70*Ramp((peak/65535d-.60)/.20);
                        add*=HighlightGain(peak,peak*add);
                        if(add<=0)continue;
                        for(int c=0;c<3;c++)output[o+c]=Code(raw[i+c]*(1+add));
                        touched=true;continue;
                    }
                    if(sample==null){
                        if(mode!=0){
                            // A line continues along at least one axis. A compact spot
                            // has lighter flanks on most axes, including near the core.
                            double lum=Brightness(raw,i),baseY=0;
                            for(int c=0;c<3;c++)baseY+=SkinBase(raw,i+c,pitch)*(c==0?.299:c==1?.587:.114);
                            double direction=mode==2?-1:1;
                            int votes=0;
                            for(int k=0;k<8;k++){
                                int d=ray[k];
                                double a=direction*(Brightness(raw,i+d)-baseY);
                                double b=direction*(Brightness(raw,i-d)-baseY);
                                opposite[k]=Math.Min(a,b);
                                if(opposite[k]>.008)votes++;
                            }
                            Array.Sort(opposite);
                            if(mode==2){
                                // Remove only the luminance shared by the channels.
                                // Local chroma and high-frequency structure stay intact.
                                double sheen=Ramp((baseY-.42)/.28)*Ramp((opposite[4]-.008)/.048);
                                double drop=weight*sheen*Math.Min(.115,Math.Max(0,.76*opposite[4]));
                                if(drop<=0)continue;
                                for(int c=0;c<3;c++)output[o+c]=Code(raw[i+c]-drop*65535);
                                touched=true;continue;
                            }
                            if(votes<4||opposite[4]<.008)continue;
                            double roundness=SpotRoundness(raw,i,pitch,r);
                            // A narrow isolated spot may look elongated. Give it
                            // a second chance only if all eight outer pairs return
                            // to a substantially lighter neighbourhood.
                            double isolated=Ramp((opposite[0]-.048)/.045)*Ramp(((raw[i]-raw[i+2])/65535d-.025)/.075);
                            if(roundness<=0&&isolated<=0)continue;
                            // A raised spot can cast one bright glint onto its inner ring.
                            // Only the outer skin ring and six good axes can override that.
                            double restore=votes>=6?Ramp((opposite[4]-.033)/.021):0;
                            weight*=SpotBanks(raw,i,pitch,ray,false,baseY,0)*SpotBanks(raw,i,pitch,inner,true,baseY,restore);
                            if(weight<=0)continue;
                            double along=1,peak=0;
                            for(int k=0;k<8;k++){
                                int d=inner[k];
                                double innerGap=.5*(Brightness(raw,i+d)+Brightness(raw,i-d))-lum;
                                along=Math.Min(along,innerGap);peak=Math.Max(peak,innerGap);
                            }
                            double line=Ramp((peak-.018)/.04)*Ramp((.33*peak-along)/Math.Max(.01,.36*peak));
                            // On a slope, the darker side can hide a shallow mark.
                            // Require light on every inner diameter to accept it.
                            double bounded=isolated*Ramp((along-.010)/.022);
                            roundness=Math.Max(roundness,bounded);
                            line*=1-bounded;
                            double compact=Ramp((along-.012)/.018)*Ramp((along-.26*peak)/.012);
                            if(votes<5||opposite[4]<.014)weight*=compact;
                            double flank=Math.Max(opposite[4],.82*along*compact);
                            weight*=Ramp((flank-.012)/.018)*roundness*(1-line)*Ramp((baseY-.04)/.1);
                            if(weight<=0)continue;
                        }
                        // Compare opposite banks in eight directions. A seam or a
                        // cast shadow seldom has two lighter banks in most directions.
                        for(int c=0;c<3;c++){
                            double center=SkinBase(raw,i+c,pitch);
                            for(int k=0;k<ray.Length;k++){
                                int d=ray[k];
                                double a=SkinBase(raw,i+c+d,pitch),b=SkinBase(raw,i+c-d,pitch);
                                ordered[k]=(a+b)*.5-.28*Math.Abs(a-b);
                            }
                            Array.Sort(ordered);
                            delta[c]=.5*(ordered[3]+ordered[4])-center;
                        }
                        double gap=.299*delta[0]+.587*delta[1]+.114*delta[2];
                        weight*=Ramp((gap-.008)/.028)*(1-Ramp((gap-.24)/.15));
                        if(weight<=0)continue;
                        if(mode==1){
                            // Taper the dark centre rather than filling up to
                            // the ring mean. Leave grain on the shallow edges.
                            double fine=0;
                            for(int c=0;c<3;c++)fine+=(SkinBase(raw,i+c,pitch)-raw[i+c]/65535d)*(c==0?.299:c==1?.587:.114);
                            // Isolated sub-code responses on a glint, thread or
                        // sweat bead are not convincing body blemishes.
                        double signal=weight*gap;
                        double shallow=Ramp((Brightness(raw,i)-.42)/.15)*Ramp((.055-gap)/.025);
                            weight*=Ramp((signal-.007-.014*shallow)/.015);
                            // Reject clipped shadows with no reliable colour bank.
                            weight*=Ramp((Math.Min(raw[i],Math.Min(raw[i+1],raw[i+2]))/65535d-.005)/.027);
                        if(weight<=0)continue;
                        double core=.76*Ramp((gap-.016)/.020)*Math.Min(.03,Math.Max(0,fine));
                            for(int c=0;c<3;c++)delta[c]+=core;
                        }
                        for(int c=0;c<3;c++)delta[c]=Math.Min(.26,Math.Max(0,.98*delta[c]-.002));
                    }else{
                        double rg=0,bg=0,luma=0,mass=0;
                        for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){
                            int p=i+step*(dy*pitch+4*dx);
                            if(raw[p+3]!=65535)continue;
                            double k=(dx==0?2:1)*(dy==0?2:1);
                            rg+=k*(raw[p]-raw[p+1])/65535d;
                            bg+=k*(raw[p+2]-raw[p+1])/65535d;
                            luma+=k*Brightness(raw,p);mass+=k;
                        }
                        double y=luma/mass,denom=.16+y;
                        double red=sample[0]*denom-rg/mass,blue=sample[1]*denom-bg/mass;
                        double distance=Math.Sqrt(red*red+blue*blue);
                        if(softCoverage!=null){
                            // A pale highlight, grey reflection or strongly coloured mark is
                            // poor evidence for removing the subject's existing skin chroma.
                            // Compare the two samples in the same luminance-normalised plane.
                            double ar=rg/(mass*denom),ab=bg/(mass*denom);
                            double localChroma=Math.Sqrt(ar*ar+ab*ab);
                            double referenceChroma=sample[3];
                            double faded=(1-Ramp((referenceChroma-.065)/.105))*
                                Ramp((localChroma-referenceChroma-.008)/.064);
                            double tint=Ramp((referenceChroma-.44)/.19)*
                                Ramp((referenceChroma-localChroma-.08)/.20);
                            double reflected=Ramp((sample[2]-y-.14)/.20)*
                                Ramp((localChroma-referenceChroma-.075)/.18);
                            double loss=1-(ar*sample[0]+ab*sample[1])/Math.Max(.001,localChroma*localChroma);
                            double desaturation=.64*Ramp((loss-.145)/.31)*Ramp((distance-.020)/.045);
                            double risk=Math.Max(Math.Max(reflected,desaturation),Math.Max(faded,tint));
                            // A bright highlight, lipstick or makeup can look like a
                        // valid reference in isolation. Respect the destination
                        // hue direction when normalised saturation disagrees.
                        double angular=1-(ar*sample[0]+ab*sample[1])/
                            Math.Max(.001,localChroma*referenceChroma);
                        double mismatch=Ramp((angular-.12)/.29)*Ramp((distance-.024)/.047);
                        risk=Math.Max(risk,Math.Max(mismatch,.87*Ramp((loss-.18)/.36)));
                        // A hair strand, glasses rim or glint can share the
                            // hue of skin but has unusually high local variation.
                            // Require contextual support before attenuating dark
                            // samples so a dark, uniform cheek remains usable.
                            double low=Ramp((.31-sample[2])/.11);
                            double noise=Ramp((sample[4]-.11)/.095);
                            double weak=1-Ramp((referenceChroma-.26)/.18);
                            double edge=low*Math.Max(weak*noise,Ramp((sample[5]-.20)/.20));
                            double dark=Ramp((.15-sample[2])/.063)*Ramp((y-sample[2]-.090)/.21);
                            double sheen=Ramp((sample[2]-.49)/.12)*Ramp((sample[4]-.15)/.11);
                            double shade=low*weak*Ramp((sample[1]+.092)/.07)*Ramp((sample[4]-.036)/.075);
                            double caution=Math.Max(Math.Max(edge,dark),Math.Max(sheen,shade));
                            double glare=Ramp((sample[2]-.78)/.075)*Ramp((sample[2]-y-.08)/.16);
                            weight*=1-.94*Math.Max(caution,glare);
                            double soften=Math.Max(risk,.72*Ramp((distance-.025)/.055));
                            if(soften>0){
                                // Widen the feather only inside the existing target support.
                                // Never permit colour onto erased areas or the reference.
                                double soft=softCoverage(x,j+first)*strength*.01;
                                weight+=soften*(Math.Min(weight,soft)-weight);
                                weight*=1-.79*risk;
                            }
                        }
                        weight*=Ramp((y-.035)/.10)*Ramp((.98-y)/.08)*Math.Min(1,.08/Math.Max(.001,distance));
                        // Zero net luminance shift. Keep the original shading.
                        double green=-.299*red-.114*blue;
                        delta[0]=red+green;delta[1]=green;delta[2]=blue+green;
                        if(softCoverage!=null){
                            // Bound the entire chroma vector together at the gamut boundary.
                            for(int c=0;c<3;c++){
                                double v=delta[c]*65535d;
                                if(v>0&&weight*v>65535-raw[i+c])weight=(65535-raw[i+c])/v;
                                if(v<0&&-weight*v>raw[i+c])weight=-raw[i+c]/v;
                            }
                        }
                    }
                    for(int c=0;c<3;c++)output[o+c]=Code(raw[i+c]+weight*delta[c]*65535d);
                    touched=true;
                }
                if(touched)result.WritePixels(new Int32Rect(0,first,w,count),output,pitch*2,0);
            }
            result.Freeze();return result;
        }
    }
}
