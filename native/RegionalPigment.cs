using System;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    // Estimate low-frequency pigment at a face-relative scale. Full-resolution
    // pixels keep their own high frequencies; no donor patch is copied.
    internal sealed class RegionalPigment
    {
        private readonly int left,top,w,h;
        private readonly double scale;
        private readonly float[] correction;
        private readonly float[] softLuma;
        private readonly Int32Rect support;
        private readonly double gain=1;
        private readonly double guard,columnX,columnY,columnBias;
        private readonly double leftCap,noseCap,rightCap;
        private double focus;
        internal RegionalPigment WithFocus(double amount){
            if(guard<=0||softLuma==null)return this;
            // The preview can share measured planes. Per-frame controls must
            // never mutate an entry another render may still be using.
            var frame=(RegionalPigment)MemberwiseClone();
            frame.focus=amount;
            return frame;
        }
        // Reuse an immutable unit-strength plane. Every preview gets its own
        // multiplier, including while a previously cancelled request is unwinding.
        private RegionalPigment(RegionalPigment unit,double multiplier,double leftLimit=0,double noseLimit=0,double rightLimit=0){
            left=unit.left;top=unit.top;w=unit.w;h=unit.h;scale=unit.scale;
            support=unit.support;correction=unit.correction;softLuma=unit.softLuma;gain=multiplier;
            guard=unit.guard;columnX=unit.columnX;columnY=unit.columnY;columnBias=unit.columnBias;
            leftCap=Cap(gain,leftLimit);noseCap=Cap(gain,noseLimit);rightCap=Cap(gain,rightLimit);
        }
        internal static double SoftGain(double amount){return amount*(1+.23*(1-amount));}
        // Zero is the legacy default for all three controls. With protection
        // turned on, zero follows the master, and a positive value caps it.
        private static double Cap(double master,double limit){
            return limit<=0?master:Math.Min(master,SoftGain(limit));
        }
        internal RegionalPigment AtLimits(double amount,double l,double n,double r){
            return new RegionalPigment(this,SoftGain(amount),l,n,r);
        }
        internal RegionalPigment AtStrength(double amount){
            return amount==1?this:new RegionalPigment(this,amount);
        }
        private static double LocalMean(double[] sums,int stride,int x,int y,int r){
            int a=(y-r)*stride+x-r,b=(y+r+1)*stride+x-r,n=2*r+1;
            return (sums[b+n]-sums[b]-sums[a+n]+sums[a])/(n*n);
        }
        private static readonly int[,] Rays={{1,0},{0,1},{1,1},{1,-1},{2,1},{1,2},{2,-1},{1,-2}};

        internal RegionalPigment(BitmapSource source,FaceMesh face,double[] strengths,CancellationToken token)
        {
            int width=source.PixelWidth,height=source.PixelHeight;
            var box=face.Box;
            left=Math.Max(0,(int)(box.x*width));top=Math.Max(0,(int)(box.y*height));
            int right=Math.Min(width,(int)Math.Ceiling((box.x+box.w)*width));
            int bottom=Math.Min(height,(int)Math.Ceiling((box.y+box.h)*height));
            scale=Math.Min(1,480.0/(right-left));
            var crop=new CroppedBitmap(source,new Int32Rect(left,top,right-left,bottom-top));
            var resized=new TransformedBitmap(crop,new ScaleTransform(scale,scale));
            var plane=new FormatConvertedBitmap(resized,PixelFormats.Rgba64,null,0);
            w=plane.PixelWidth;h=plane.PixelHeight;
            var data=new ushort[w*h*4];plane.CopyPixels(data,w*8,0);
            correction=new float[w*h*3];
            var local=new float[w*h*3];
            // A 3x3 binomial low pass leaves pore-scale detail in the original layer.
            int stride=4*w;
            double small=0;
#if !STABLE
            // On small faces a full 3x3 average can swallow a mark before
            // either shoulder is measured. Keep some source signal, with a
            // two-pixel minimum separation between the opposing banks.
            if(w<230&&PortraitDetailControls.Amount(strengths,"pigment_soft")>0)
                small=PortraitDetailControls.Amount(strengths,"pigment_guard")*PortraitRegion.Ease((230-w)/145.0);
#endif
            for(int y=1;y<h-1;y++){
                token.ThrowIfCancellationRequested();
                for(int x=1;x<w-1;x++)for(int c=0;c<3;c++){
                    int p=(y*w+x)*4+c,above=p-stride,below=p+stride;
                    int sum=data[above-4]+2*data[above]+data[above+4]
                        +2*(data[p-4]+2*data[p]+data[p+4])
                        +data[below-4]+2*data[below]+data[below+4];
                    double tone=sum/(16.0*65535);
                    if(small>0)tone+=.54*small*(data[p]/65535d-tone);
                    local[3*(y*w+x)+c]=(float)tone;
                }
            }
            Func<int,Point> pt=k=>new Point(face.Points[k].X*width,face.Points[k].Y*height);
            Point nose=pt(4),eyes=pt(468)+(pt(473)-pt(468))*.5;
            Vector across=pt(263)-pt(33);across.Normalize();
            Vector down=new Vector(-across.Y,across.X);
            if(Vector.Multiply(down,pt(152)-eyes)<0)down=-down;
            double length=Math.Max(1,Vector.Multiply(pt(13)-eyes,down)),breadth=Math.Max(1,box.w*width);
            var near=new int[8];var far=new int[8];
            double nearRadius=Math.Max(.014*w,1.96*small),farRadius=Math.Max(.027*w,3.1*small);
            for(int i=0;i<8;i++){
                int u=Rays[i,0],v=Rays[i,1];double unit=1/Math.Sqrt(u*u+v*v);
                near[i]=(int)Math.Round(u*unit*nearRadius)+(int)Math.Round(v*unit*nearRadius)*w;
                far[i]=(int)Math.Round(u*unit*farRadius)+(int)Math.Round(v*unit*farRadius)*w;
            }
            int pad=Math.Max(2,(int)Math.Ceiling(farRadius)+2);
            var samples=new double[8];
            var robust=new double[3];
            // The smile-fold guard belongs to cheek edits. A nose-only recipe
            // retains its original feathered transition at the side of the nose.
            double dense=strengths.Length>35?strengths[35]:0;
            double soft=0;
#if !STABLE
            soft=PortraitDetailControls.Amount(strengths,"pigment_soft");
            if(soft>0)guard=PortraitDetailControls.Amount(strengths,"pigment_guard");
#endif
            soft=SoftGain(soft);
            if(guard>0){
                columnX=across.X/breadth;columnY=across.Y/breadth;
                columnBias=(.5-nose.X)*columnX+(.5-nose.Y)*columnY;
                leftCap=Cap(soft,strengths[30]);noseCap=Cap(soft,strengths[31]);rightCap=Cap(soft,strengths[32]);
                // One treatment only. Keep the original unguarded mixed-parameter
                // path intact for projects saved before this control existed.
                dense=0;
            }
            if(guard>0||soft>0&&strengths[30]==0&&strengths[31]==0&&strengths[32]==0&&dense==0){
                gain=soft;soft=1;softLuma=new float[w*h];
            }
            int extent=Math.Max(1,(int)Math.Round(Math.Max(.016*w,2.1*small)));
            double[] sums=null;
            if(soft>0){
                sums=new double[(1+w)*(1+h)];
                for(int y=0;y<h;y++){
                    token.ThrowIfCancellationRequested();
                    double rowSum=0;
                    for(int x=0;x<w;x++){
                        int i=(y*w+x)*3,j=(y+1)*(w+1)+x+1;
                        double y0=.299*local[i]+.587*local[i+1]+.114*local[i+2];
                        rowSum+=y0;
                        if(softLuma!=null)softLuma[y*w+x]=(float)y0;
                        sums[j]=sums[j-w-1]+rowSum;
                    }
                }
            }
            double ordinary=dense;
            dense=Math.Max(ordinary,soft);
            var folds=dense>0||strengths[30]>0||strengths[32]>0?SmileFoldProtection(face,width,height,local,token):null;
            var lens=face.UnobstructedEyes?PortraitGuardCache.Get(source,face,token,true,false):null;
            var fringe=PortraitFringe.Find(source,face,token);
            int minX=w,minY=h,maxX=-1,maxY=-1;
            for(int y=pad;y<h-pad;y++){
                token.ThrowIfCancellationRequested();
                for(int x=pad;x<w-pad;x++){
                    Point point=new Point(left+(x+.5)/scale,top+(y+.5)/scale);
                    double nx=point.X/width,ny=point.Y/height;
                    double row=Vector.Multiply(point-eyes,down)/length;
                    double col=Vector.Multiply(point-nose,across)/breadth;
                    double zone=PortraitRegion.Ease((.145-Math.Abs(col))/.085);
                    double cheek=col<0?strengths[30]:strengths[32];
                    double regional=guard>0?0:cheek*(1-zone)+strengths[31]*zone;
                    double weight=Math.Max(regional,dense)*
                        PortraitRegion.Ease((row+.035)/.18)*PortraitRegion.Ease((1.46-row)/.28);
                    if(weight<=0)continue;
                    weight*=face.SpotArea.Value.PigmentWeight(nx,ny,dense>0)*((cheek>0||dense>0)&&folds!=null?1-folds[y*w+x]:1);
                    if(weight<=0)continue;
                    // Frame ridges and their adjacent cast shadows are structural
                    // near the lenses. Restrict the exclusion to photographed pairs.
                    if(lens!=null&&lens.HasLensBridge){
                        double d=lens.At((int)Math.Round(point.X),(int)Math.Round(point.Y));
                        weight*=PortraitRegion.Ease((d-.018*breadth)/Math.Max(1,.025*breadth));
                    }
                    if(fringe!=null)weight*=1-fringe.At(point.X,point.Y);
                    if(weight<=0)continue;
                    int pos=y*w+x;
                    minX=Math.Min(minX,x);maxX=Math.Max(maxX,x);
                    minY=Math.Min(minY,y);maxY=Math.Max(maxY,y);
                    for(int channel=0;channel<3;channel++){
                        double center=local[3*pos+channel];
                        for(int i=0;i<8;i++){
                            int n=near[i],f=far[i];
                            // Opposite samples cancel a smooth lighting gradient. Use
                            // the weaker side to avoid borrowing across a hard shadow.
                            double a=.45*local[3*(pos+n)+channel]+.55*local[3*(pos+f)+channel];
                            double b=.45*local[3*(pos-n)+channel]+.55*local[3*(pos-f)+channel];
                            samples[i]=(a+b)*.5-.19*Math.Abs(a-b);
                        }
                        Array.Sort(samples);
                        double delta=Math.Max(0,.5*(samples[4]+samples[5])-center-.004);
                        double clean=Math.Min(.27,delta)*.98;
                        if(dense>0){
                            // A compact cluster darkens even some of its opposite
                            // reference pairs. Lift only supported troughs, taper
                            // very dark edges, and never stack two full corrections.
                            double gap=Math.Max(0,samples[6]-center-.005);
                            double supported=PortraitRegion.Ease((samples[4]-center-.004)/.035);
                            double extra=supported*Math.Min(.028,.35*Math.Max(0,gap-delta)+.09*delta);
                            robust[channel]=delta+extra;
                        }
                        correction[3*pos+channel]=(float)(weight*clean);
                    }
                    if(dense>0){
                        // One confidence for all channels avoids orange dots on a
                        // dark freckle where only the blue channel crosses the limit.
                        double luminance=.299*robust[0]+.587*robust[1]+.114*robust[2];
                        double confidence=(1-PortraitRegion.Ease((luminance-.29)/.16))*
                            PortraitRegion.Ease(luminance/.014);
                        double peak=Math.Max(robust[0],Math.Max(robust[1],robust[2]));
                        confidence*=Math.Min(1,.33/Math.Max(.0001,peak));
                        double scaleLift=dense;
                        if(soft>0){
                            // Local contrast caps the correction on bright slopes and
                            // retains the original grain. Do not add two full passes.
                            int p=3*pos;
                            double baseY=.299*local[p]+.587*local[p+1]+.114*local[p+2];
                            double depth=LocalMean(sums,w+1,x,y,extent)-baseY;
                            double limit=Math.Max(0,1.13*depth+.003);
                            double factor=Math.Min(1.12,limit/Math.Max(.0001,confidence*luminance));
                            scaleLift=Math.Max(ordinary,soft*factor);
                        }
                        for(int c=0;c<3;c++){
                            int k=3*pos+c;
                            correction[k]=(float)(Math.Max(regional*correction[k],weight*scaleLift*confidence*robust[c])/Math.Max(regional,dense));
                        }
                    }
                }
            }
            if(maxX>=minX){
                if(softLuma!=null)
                    RefineSoftEdges(local,sums,extent,minX,minY,maxX,maxY,token);
                if(guard>0)
                    ProtectSkin(data,sums,extent,minX,minY,maxX,maxY,token);
                // Include the adjacent texels used by bilinear interpolation.
                int x0=Math.Max(0,left+(int)Math.Floor((minX-1)/scale)-1);
                int y0=Math.Max(0,top+(int)Math.Floor((minY-1)/scale)-1);
                int x1=Math.Min(width,left+(int)Math.Ceiling((maxX+2)/scale)+1);
                int y1=Math.Min(height,top+(int)Math.Ceiling((maxY+2)/scale)+1);
                support=new Int32Rect(x0,y0,x1-x0,y1-y0);
            }
        }

        // Bound the lift at the shoulders of a spot with two scales of the
        // predicted result. Only the correction is filtered, never skin RGB.
        private void ProtectSkin(ushort[] source,double[] sums,int radius,int x0,int y0,int x1,int y1,CancellationToken token)
        {
            var before=(float[])correction.Clone();
            for(int y=0;y<h;y++){
                token.ThrowIfCancellationRequested();
                double sum=0;
                for(int x=0;x<w;x++){
                    int i=y*w+x,p=i*3,j=(y+1)*(w+1)+x+1;
                    sum+=softLuma[i]+.299*before[p]+.587*before[p+1]+.114*before[p+2];
                    sums[j]=sums[j-w-1]+sum;
                }
            }
            int half=Math.Max(1,radius/2);
            for(int y=y0;y<=y1;y++){
                token.ThrowIfCancellationRequested();
                for(int x=x0;x<=x1;x++){
                    int i=y*w+x,p=i*3;
                    double lift=.299*before[p]+.587*before[p+1]+.114*before[p+2];
                    if(lift<=.0001)continue;
                    double near=LocalMean(sums,w+1,x,y,half),far=LocalMean(sums,w+1,x,y,radius);
                    double raw=(.299*source[4*i]+.587*source[4*i+1]+.114*source[4*i+2])/65535;
                    double room=Math.Min(near,far)-softLuma[i]-.58*Math.Max(0,raw-softLuma[i])-.003;
                    double core=PortraitRegion.Ease((far-softLuma[i]-.041)/.062);
                    double safe=Math.Max(.34*lift,Math.Min(1.12*lift,room+core*.009));
                    double scale=safe/lift;
                    for(int c=0;c<3;c++){
                        int k=p+c;
                        double surrounding=(before[k-3]+before[k+3]+before[k-3*w]+before[k+3*w])*.25;
                        double blended=.56*before[k]+.44*Math.Min(surrounding,before[k]+.15*lift);
                        double corrected=scale*(.8*blended+.2*lift);
                        correction[k]=(float)(before[k]+guard*(corrected-before[k]));
                    }
                }
            }
            // A deep core carries its own steep gradient. A sudden drop
            // of correction across flat skin is a mask edge instead.
            for(int i=0;i<w*h;i++)
                before[i]=.299f*correction[3*i]+.587f*correction[3*i+1]+.114f*correction[3*i+2];
            for(int y=y0;y<=y1;y++){
                token.ThrowIfCancellationRequested();
                for(int x=x0;x<=x1;x++){
                    int i=y*w+x;
                    double lift=before[i],ceiling=lift;
                    if(lift<=.0001)continue;
                    for(int side=0;side<8;side++){
                        int dist=side<4?1:2;
                        int q=i+dist*(side%4==0?-1:side%4==1?1:side%4==2?-w:w);
                        double delta=(.299*(source[4*q]-source[4*i])+.587*(source[4*q+1]-source[4*i+1])+
                                     .114*(source[4*q+2]-source[4*i+2]))/65535;
                        double slope=Math.Max(0,Math.Min(delta,softLuma[q]-softLuma[i]));
                        ceiling=Math.Min(ceiling,before[q]+.009*dist+slope);
                    }
                    if(ceiling>=lift)continue;
                    float scale=(float)(1-guard*(1-Math.Max(.18,ceiling/lift)));
                    for(int c=0;c<3;c++)correction[i*3+c]*=scale;
                }
            }
            ProtectLongShadows(sums,x0,y0,x1,y1,token);
        }

        // A cast shadow where a finger touches the face can look like a
        // chain of spots on a single scan line. Require bright banks on both
        // sides of a sustained trough, then feather only the correction plane.
        private void ProtectLongShadows(double[] sums,int x0,int y0,int x1,int y1,CancellationToken token)
        {
            if(w<96)return;
            int bank=(int)Math.Round(.024*w),spacing=(int)Math.Round(.019*w);
            int step=Math.Max(1,(int)Math.Round(.005*w));
            int pad=2*spacing+bank+2;
            float[] mask=null,occlusion=null;
            int radius=(int)Math.Round(.09*w);
            int[] tangent=new int[8],side=new int[8];
            for(int k=0;k<8;k++){
                int dx=Rays[k,0],dy=Rays[k,1];
                double norm=1/Math.Sqrt(dx*dx+dy*dy);
                tangent[k]=(int)Math.Round(norm*dx*spacing)+w*(int)Math.Round(norm*dy*spacing);
                side[k]=(int)Math.Round(-norm*dy*bank)+w*(int)Math.Round(norm*dx*bank);
            }
            for(int y=Math.Max(y0,pad);y<=Math.Min(y1,h-pad-1);y+=step){
                token.ThrowIfCancellationRequested();
                for(int x=Math.Max(x0,pad);x<=Math.Min(x1,w-pad-1);x+=step){
                    int i=w*y+x;
                    if(correction[3*i+1]<.012)continue;
                    double depth=0;
                    int direction=0;
                    for(int k=0;k<8;k++){
                        int a=side[k];
                        double low=Math.Min(softLuma[i+a],softLuma[i-a])-softLuma[i];
                        if(low<.064)continue;
                        for(int t=-2;t<=2;t++){
                            if(t==0)continue;
                            int pos=i+t*tangent[k];
                            low=Math.Min(low,Math.Min(softLuma[pos+a],softLuma[pos-a])-softLuma[pos]);
                            if(low<.064)break;
                        }
                        if(low>depth){depth=low;direction=k;}
                    }
                    if(depth<=.064)continue;
                    double strength=PortraitRegion.Ease((depth-.064)/.058);
                    if(mask==null)mask=new float[w*h];
                    // A bright foreground object against a shaded cheek has
                    // a consistently brighter bank along the cast shadow.
                    // Extend protection on that side only. A bright freckle
                    // rim on one scanline cannot activate this extension.
                    int along=tangent[direction],across=side[direction];
                    double stepAcross=0,stable=1;
                    for(int t=-2;t<=2;t++){
                        int p=i+t*along;
                        double contrast=softLuma[p+across]-softLuma[p-across];
                        stepAcross+=contrast/5;
                        stable=Math.Min(stable,Math.Abs(contrast));
                    }
                    double confidence=strength*PortraitRegion.Ease((Math.Abs(stepAcross)-.064)/.060)*
                        PortraitRegion.Ease(stable/.048);
                    int u=Rays[direction,0],v=Rays[direction,1];
                    double normalScale=1/(radius*Math.Sqrt(u*u+v*v));
                    if(occlusion==null)occlusion=new float[w*h];
                    for(int j=Math.Max(-radius,y0-y);j<=Math.Min(radius,y1-y);j++)
                    for(int l=Math.Max(-radius,x0-x);l<=Math.Min(radius,x1-x);l++){
                        double d=(j*j+l*l)/(double)(radius*radius);
                        if(d>=1)continue;
                        int idx=i+j*w+l;
                        mask[idx]=Math.Max(mask[idx],(float)(strength*(1-d)));
                        // Continue an elongated shadow past the last complete
                        // five-sample support, without widening both banks.
                        double normal=(j*u-l*v)*normalScale;
                        double line=strength*PortraitRegion.Ease((.38-Math.Abs(normal))/.16);
                        double cover=confidence*PortraitRegion.Ease((Math.Sign(stepAcross)*normal+.10)/.23);
                        double extent=PortraitRegion.Ease((1-d)/.40);
                        occlusion[idx]=Math.Max(occlusion[idx],(float)(extent*Math.Max(line,cover)));
                    }
                }
            }
            if(mask==null)return;
            // The strip beside a shadow can still contain real freckles. Keep
            // the lift there only where it is supported at a wider scale.
            int span=Math.Min((int)Math.Round(.034*w),Math.Min(Math.Min(x0,w-1-x1),Math.Min(y0,h-1-y1)));
            for(int y=0;y<h;y++){
                token.ThrowIfCancellationRequested();
                double total=0;
                for(int x=0;x<w;x++){
                    int p=(y+1)*(w+1)+x+1;
                    total+=softLuma[y*w+x];
                    sums[p]=total+sums[p-w-1];
                }
            }
            for(int y=y0;y<=y1;y++){
                token.ThrowIfCancellationRequested();
                for(int x=x0;x<=x1;x++){
                    int i=w*y+x;
                    if(mask[i]<=0)continue;
                    double damp=PortraitRegion.Ease((mask[i]-.82)/.14);
                    double headroom=LocalMean(sums,w+1,x,y,span)-softLuma[i];
                    double gradient=.5*Math.Max(Math.Abs(softLuma[i-1]-softLuma[i+1]),
                                                Math.Abs(softLuma[i-w]-softLuma[i+w]));
                    double allowance=.010+.025*PortraitRegion.Ease((gradient-.025)/.048);
                    double safe=PortraitRegion.Ease((headroom-allowance)/.065);
                    damp=Math.Max(damp,PortraitRegion.Ease(mask[i]/.63)*(1-safe));
                    if(occlusion!=null)damp=Math.Max(damp,occlusion[i]);
                    float weight=(float)(1-guard*damp);
                    for(int k=0;k<3;k++) correction[3*i+k]*=weight;
                }
            }
        }

        // The first pass estimates pigment against the original skin, whose
        // mean can be biased by a group of nearby freckles. Re-measure the
        // *predicted* low-frequency result, once, before changing any sample.
        // Neighbouring dark cores get a small extra lift, while the lighter
        // saddle between them no longer receives both corrections.
        private void RefineSoftEdges(float[] local,double[] sums,int radius,int x0,int y0,int x1,int y1,CancellationToken token)
        {
            for(int y=0;y<h;y++){
                token.ThrowIfCancellationRequested();
                double row=0;
                for(int x=0;x<w;x++){
                    int p=3*(y*w+x),j=(y+1)*(w+1)+x+1;
                    row+=.299*(local[p]+correction[p])+.587*(local[p+1]+correction[p+1])+
                         .114*(local[p+2]+correction[p+2]);
                    sums[j]=sums[j-w-1]+row;
                }
            }
            for(int y=y0;y<=y1;y++){
                token.ThrowIfCancellationRequested();
                for(int x=x0;x<=x1;x++){
                    int p=3*(y*w+x);
                    double lift=.299*correction[p]+.587*correction[p+1]+.114*correction[p+2];
                    if(lift<=.0001)continue;
                    double raw=.299*local[p]+.587*local[p+1]+.114*local[p+2];
                    double localMean=LocalMean(sums,w+1,x,y,radius);
                    double coreMean=LocalMean(sums,w+1,x,y,Math.Max(1,radius/2));
                    // Distinguish compact dark cores from saddles surrounded by
                    // darker dots. Very close to the core the original, not the
                    // predicted tone, is the more reliable indication of shape.
                    int d=Math.Max(1,radius/2),diag=(int)Math.Round(.71*d);
                    double ring=0;
                    for(int i=0;i<4;i++){
                        int step=3*(i==0?d:i==1?d*w:i==2?diag*(w+1):diag*(w-1));
                        ring+=.299*(local[p-step]+local[p+step])+.587*(local[p-step+1]+local[p+step+1])+
                              .114*(local[p-step+2]+local[p+step+2]);
                    }
                    double core=PortraitRegion.Ease((ring*.125-raw)/.042);
                    double residual=coreMean+core*Math.Max(0,localMean-coreMean)-raw-lift;
                    double extra=residual>0?Math.Min(.20*lift,.70*residual)*PortraitRegion.Ease(lift/.04):
                                             Math.Max(-.72*lift,(1.65-.9*core)*residual);
                    float ratio=(float)(1+extra/lift);
                    // Keep the recovered brightness, but taper large opponent
                    // shifts. Independent RGB lifts can leave an abrupt hue
                    // transition along one side of a dense group of freckles.
                    double chroma=Math.Max(Math.Abs(correction[p]-correction[p+1]),
                        Math.Abs(correction[p+2]-correction[p+1]));
                    double neutral=.23*PortraitRegion.Ease(chroma/.034);
                    for(int c=0;c<3;c++)correction[p+c]=(float)(ratio*(correction[p+c]+neutral*(lift-correction[p+c])));
                }
            }
        }

#if !STABLE
        internal bool Supports(int x,int y)
        {
            return x>=support.X&&y>=support.Y&&x<support.X+support.Width&&y<support.Y+support.Height;
        }
        internal void ApplyTo(WriteableBitmap output,PortraitRegions regions,PortraitKeep.Field keep,CancellationToken cancel)
        {
            if(support.IsEmpty)return;
            int width=output.PixelWidth,height=output.PixelHeight;
            int chunk=Math.Min(96,support.Height);
            var pixels=new ushort[checked(support.Width*chunk*4)];
            for(int y=support.Y;y<support.Y+support.Height;y+=chunk){
                cancel.ThrowIfCancellationRequested();
                var rect=new Int32Rect(support.X,y,support.Width,Math.Min(chunk,support.Y+support.Height-y));
                output.CopyPixels(rect,pixels,rect.Width*8,0);
                for(int j=0;j<rect.Height;j++)for(int i=0;i<rect.Width;i++){
                    int p=4*(j*rect.Width+i),px=rect.X+i,py=rect.Y+j;
                    double nx=(px+.5)/width,ny=(py+.5)/height;
                    if(pixels[p+3]==0||regions.Guard.At(nx,ny)<=0)continue;
                    double weight=keep==null?1:keep.SkinWeight(nx,ny);
                    if(weight<=0)continue;
                    double r=pixels[p]/65535d,g=pixels[p+1]/65535d,b=pixels[p+2]/65535d;
                    Apply(px,py,weight,ref r,ref g,ref b);
                    pixels[p]=(ushort)Math.Round(Math.Min(1,r)*65535);
                    pixels[p+1]=(ushort)Math.Round(Math.Min(1,g)*65535);
                    pixels[p+2]=(ushort)Math.Round(Math.Min(1,b)*65535);
                }
                output.WritePixels(rect,pixels,rect.Width*8,0);
            }
        }
#endif
        // A crease crosses several neighbouring discs. Search the cheek beside
        // the mouth for a long trough with two brighter banks. An isolated
        // dark spot in the same anatomical strip lacks that continuation.
        private float[] SmileFoldProtection(FaceMesh face,int width,int height,float[] local,CancellationToken cancel)
        {
            var guard=new float[w*h];
            var light=new float[w*h];
            for(int i=0;i<light.Length;i++)
                light[i]=.299f*local[3*i]+.587f*local[3*i+1]+.114f*local[3*i+2];
            int reach=Math.Max(4,(int)Math.Round(.035*w));
            int bank=Math.Max(2,(int)Math.Round(.015*w));
            int feather=Math.Max(2,(int)Math.Round(.017*w));
            int pad=reach+bank+2,step=Math.Max(1,bank/3);
            for(int y=pad;y<h-pad;y+=step){
                cancel.ThrowIfCancellationRequested();
                for(int x=pad;x<w-pad;x+=step){
                    double nx=(left+(x+.5)/scale)/width,ny=(top+(y+.5)/scale)/height;
                    if(!face.SpotArea.Value.NearSmileFold(nx,ny))continue;
                    int pos=y*w+x;
                    double strongest=0;
                    for(int k=0;k<8;k++){
                        int dx=Rays[k,0],dy=Rays[k,1];
                        double norm=1/Math.Sqrt(dx*dx+dy*dy);
                        int cross=(int)Math.Round(-dy*norm*bank)+(int)Math.Round(dx*norm*bank)*w;
                        double depth=Math.Min(light[pos-cross],light[pos+cross])-light[pos];
                        if(depth<=.018)continue;
                        // Small bends can move the bottom a little either side
                        // of the straight tangent at the two remote sections.
                        int shift=(int)Math.Round(-dy*norm*bank*.4)+(int)Math.Round(dx*norm*bank*.4)*w;
                        for(int t=-2;t<=2;t++){
                            if(t==0)continue;
                            int i=pos+(int)Math.Round(.5*t*dx*norm*reach)+(int)Math.Round(.5*t*dy*norm*reach)*w;
                            double floor=Math.Min(light[i],Math.Min(light[i-shift],light[i+shift]));
                            depth=Math.Min(depth,Math.Min(light[i-cross],light[i+cross])-floor);
                        }
                        strongest=Math.Max(strongest,depth);
                    }
                    double weight=PortraitRegion.Ease((strongest-.018)/.045);
                    if(weight<=0)continue;
                    for(int j=-feather;j<=feather;j++)for(int i=-feather;i<=feather;i++){
                        double d=(double)(i*i+j*j)/(feather*feather);
                        if(d>=1)continue;
                        int q=pos+j*w+i;
                        guard[q]=Math.Max(guard[q],(float)(weight*PortraitRegion.Ease((1-d)/.72)));
                    }
                }
            }
            return guard;
        }
        internal void Apply(double x,double y,double weight,ref double r,ref double g,ref double b)
        {
            if(guard>0&&(noseCap!=leftCap||noseCap!=rightCap)){
                double col=x*columnX+y*columnY+columnBias;
                double cheek=col<0?leftCap:rightCap;
                double bridge=PortraitRegion.Ease((.145-Math.Abs(col))/.085);
                weight*=cheek+(noseCap-cheek)*bridge;
            }else weight*=guard>0?noseCap:gain;
            double px=(x-left+.5)*scale-.5,py=(y-top+.5)*scale-.5;
            if(px<0||py<0||px>=w-1||py>=h-1)return;
            int ix=(int)px,iy=(int)py;
            double a=px-ix,t=py-iy;
            if(softLuma!=null){
                // A thin bright ridge can lie between two dark samples of the
                // analysis plane. Retain small pore contrasts, but back off the
                // lift on highlights missed at that scale.
                int p=iy*w+ix;
                double low=((1-a)*softLuma[p]+a*softLuma[p+1])*(1-t)+
                           ((1-a)*softLuma[p+w]+a*softLuma[p+w+1])*t;
                double highlight=.299*r+.587*g+.114*b-low;
                double pore=.014+.05*guard+.004*focus;
                if(guard>0){
                    int k=3*p+1;
                    double peak=((1-a)*correction[k]+a*correction[k+3])*(1-t)+
                                ((1-a)*correction[k+3*w]+a*correction[k+3*w+3])*t;
                    // Gently compress strong relative lifts at a dark mark's
                    // shoulder. A similar absolute lift on brighter skin can
                    // retain its full range.
                    double relative=peak/Math.Max(.06,low+peak);
                    double shadow=PortraitRegion.Ease((.63-low-peak)/.13);
                    weight*=1-(.11+.085*focus)*guard*shadow*PortraitRegion.Ease((relative-.117)/.075);
                    if(focus>0){
                        // Limit the boost to mid-range deficits. Pale saddles
                        // keep their original correction, while the strongest
                        // shadows retain their lighting gradient.
                        double broad=PortraitRegion.Ease((peak-.030)/.044)*(1-PortraitRegion.Ease((peak-.084)/.052));
                        double ridge=PortraitRegion.Ease((highlight+.004)/.023);
                        // The bright rim of a dense spot can reach the same
                        // local gain as its dark core. Ease the lift on the upper
                        // shoulder instead of reducing detail in the skin plane.
                        double shoulder=PortraitRegion.Ease((peak-.065)/.120);
                        weight*=1+focus*guard*(broad*(.058-.088*ridge)-.069*shoulder);
                        // Retain more grain only when all four interpolation
                        // neighbours agree that the correction is shallow.
                        // Avoid introducing a step beside a deep trough.
                        double nearby=Math.Max(Math.Max(correction[k],correction[k+3]),
                            Math.Max(correction[k+3*w],correction[k+3*w+3]));
                        double grain=focus*guard*PortraitRegion.Ease((.064-nearby)/.035);
                        pore+=.017*focus*guard*PortraitRegion.Ease((.080-peak)/.040)+.116*grain;
                        // Pores on the nose need stronger contrast retention than
                        // the flatter cheek. Stay away from the darkest crevices.
                        double offset=Math.Abs(x*columnX+y*columnY+columnBias);
                        double bridge=PortraitRegion.Ease((.14-offset)/.09);
                        pore+=.116*grain*bridge*PortraitRegion.Ease((highlight+.026)/.012)*
                            PortraitRegion.Ease((peak-.010)/.010);
                        // Limit only the shoulder. Deep centres retain the same
                        // correction so a strong setting can still lift a dark spot.
                        double trough=PortraitRegion.Ease((peak-.033)/.042)*(1-PortraitRegion.Ease((peak-.078)/.052));
                        weight*=1-.026*focus*guard*bridge*trough;
                    }
                }
                weight*=1-(.26+.06*guard)*PortraitRegion.Ease((highlight-.007+.004*guard)/(.018+.009*guard));
                // A tiny holdback on the dark side of a pore preserves texture
                // at full strength without a second sharpening pass.
                weight*=1-pore*PortraitRegion.Ease((-highlight-.001)/.015);
            }
            double red=0,green=0,blue=0;
            for(int c=0;c<3;c++){
                int k=3*(iy*w+ix)+c;
                double d=((1-a)*correction[k]+a*correction[k+3])*(1-t)+
                         ((1-a)*correction[k+3*w]+a*correction[k+3*w+3])*t;
                if(c==0)red=d;else if(c==1)green=d;else blue=d;
            }
            // Red and green may see different banks from blue on a freckled
            // nose. Limit the extra yellow component at constant luminance.
            double tint=.5*(red+green)-blue;
            double yellow=guard*focus*(.94*Math.Max(0,tint-.002)-.69*Math.Max(0,-tint-.007));
            // Keep the original red-vs-green correction for a brown
            // mark when holding back blue would otherwise increase redness.
            double redBalance=Math.Max(0,-yellow)*.62;
            r+=weight*(red-.114*yellow-.644*redBalance);
            g+=weight*(green-.114*yellow+.356*redBalance);
            b+=weight*(blue+.886*yellow-.144*redBalance);
        }
    }
}
