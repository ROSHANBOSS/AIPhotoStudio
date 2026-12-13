#if !STABLE
using System;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class BodyEdits
    {
        // A repeated colour reversal across many rows is likely a printed pattern.
        // A single seam, a shadow or a high contrast edge should not shorten the falloff.
        private static double WaistPrintCoverage(WriteableBitmap image,double[] edge,
            int first,int inward,int w,double radius,CancellationToken cancel)
        {
            if(radius<10||edge.Length<4)return 0;
            int length=Math.Min(w,1+(int)Math.Ceiling(radius*1.13));
            int step=Math.Max(1,(int)Math.Round(radius*.04));
            var row=new ushort[4*length];
            int rows=0;
            double printed=0;
            for(int i=0;i<edge.Length;i+=Math.Max(1,edge.Length/32)){
                cancel.ThrowIfCancellationRequested();
                int start=(int)Math.Round(edge[i]);
                int left=Math.Max(0,inward>0?start:start-length+1);
                int end=Math.Min(w,inward>0?start+length:start+1);
                if(end-left<=6*step)continue;
                image.CopyPixels(new Int32Rect(left,first+i,end-left,1),row,8*length,0);
                int strongest=0;
                for(int ch=0;ch<3;ch++){
                    int lastSign=0,changes=0;
                    for(int x=step;x<end-left;x+=step){
                        int c=4*x+ch;
                        int diff=row[c]-row[c-4*step];
                        if(Math.Abs(diff)<20*257)continue;
                        int sign=Math.Sign(diff);
                        if(lastSign!=0&&lastSign!=sign)changes++;
                        lastSign=sign;
                    }
                    strongest=Math.Max(strongest,changes);
                }
                rows++;
                printed+=Smooth((strongest-4)/4.0);
            }
            return rows==0?0:Smooth((printed/rows-.16)/.57);
        }

        // An arm in front of checked fabric often ends in a narrow dark occlusion.
        // Require a long, warm exterior run and a transition before the pencil.
        // Its last pixels can be well outside a manually protected wrist box.
        private static double[] WaistArmStops(WriteableBitmap image,double[] edges,
            int first,int inward,int w,double radius,CancellationToken cancel)
        {
            int reach=Math.Max(1,(int)Math.Round(radius*.96));
            int length=Math.Min(w,reach+1);
            var row=new ushort[4*length];
            var stops=new double[edges.Length];
            for(int i=0;i<edges.Length;i++){
                cancel.ThrowIfCancellationRequested();
                int x=(int)Math.Round(edges[i]);
                int left=Math.Max(0,inward>0?x-reach:x);
                int right=Math.Min(w,inward>0?x+1:x+reach+1);
                double baseline=inward*edges[i]-radius*1.1;
                stops[i]=baseline;
                if(right-left<reach*.6)continue;
                image.CopyPixels(new Int32Rect(left,first+i,right-left,1),row,length*8,0);
                int run=0;
                for(int u=0;u<right-left;u++){
                    int pos=inward>0?left+u:right-1-u;
                    int k=4*(pos-left);
                    int r=row[k]/257,g=row[k+1]/257,b=row[k+2]/257;
                    if(r>85&&b>50&&r-b>18&&r-g<90&&g>b-6&&g-b<47){
                        run++;
                    }else{
                        if(run>=radius*.28&&u<right-left-1){
                            stops[i]=pos*inward+Math.Max(1,.022*radius);
                            break;
                        }
                        run=0;
                    }
                }
            }
            var raw=(double[])stops.Clone();
            var window=new double[5];
            for(int i=0;i<stops.Length;i++){
                for(int j=-2;j<=2;j++)window[j+2]=raw[Math.Min(raw.Length-1,Math.Max(0,i+j))];
                Array.Sort(window);
                stops[i]=window[2];
            }
            for(int i=1;i<stops.Length;i++)stops[i]=Math.Max(stops[i],stops[i-1]-.55);
            for(int i=stops.Length-2;i>=0;i--)stops[i]=Math.Max(stops[i],stops[i+1]-.55);
            return stops;
        }

        // A narrow guide can still overlap a wrist even on unprinted or dark
        // cloth. Follow a warm band into its shadow and stop before the cool
        // garment. A seam is credible only when it occurs on consecutive rows.
        private static double[] WaistContactStops(WriteableBitmap image,double[] edges,
            int first,int inward,int w,double radius,CancellationToken cancel)
        {
            if(radius<12||edges.Length<8)return null;
            int outer=(int)Math.Ceiling(.86*radius),inner=(int)Math.Ceiling(.25*radius);
            int stride=outer+inner+1;
            var row=new ushort[4*stride];
            var stops=new double[edges.Length];
            for(int i=0;i<edges.Length;i++){
                cancel.ThrowIfCancellationRequested();
                int x=(int)Math.Round(edges[i]);
                int start=x-inward*outer,finish=x+inward*inner;
                int left=Math.Min(start,finish);
                stops[i]=double.NegativeInfinity;
                if(left<0||left+stride>w)continue;
                image.CopyPixels(new Int32Rect(left,first+i,stride,1),row,stride*8,0);
                int run=0,strong=0;
                for(int u=0;u<stride;u++){
                    int pos=start+inward*u,k=4*(pos-left);
                    int r=row[k]/257,g=row[k+1]/257,b=row[k+2]/257;
                    if(r>44&&g>17&&r-g>=14&&r-g<92&&g-b>=4&&g-b<47){
                        run++;
                        if(r>90&&g>50&&g-b>=10&&r-g>28)strong++;
                        continue;
                    }
                    if(run>=.29*radius&&strong>=.14*radius&&u>=outer-.30*radius){
                        int cool=0;
                        for(int a=u;a<Math.Min(stride,u+inner);a++){
                            int l=k+4*inward*(a-u);
                            if(row[l+2]-row[l+1]>3*257)cool++;
                        }
                        if(cool>=inner*.21)stops[i]=pos*inward-Math.Max(1,.051*radius);
                    }
                    run=strong=0;
                }
            }
            var raw=(double[])stops.Clone();
            var samples=new double[7];
            bool any=false;
            for(int i=0;i<stops.Length;i++){
                for(int a=-3;a<=3;a++)samples[a+3]=raw[Math.Max(0,Math.Min(raw.Length-1,i+a))];
                Array.Sort(samples);
                stops[i]=samples[3];
                if(!double.IsNegativeInfinity(stops[i]))any=true;
            }
            if(!any)return null;
            for(int i=1;i<stops.Length;i++)stops[i]=Math.Max(stops[i],stops[i-1]-.44);
            for(int i=stops.Length-2;i>=0;i--)stops[i]=Math.Max(stops[i],stops[i+1]-.44);
            return stops;
        }

        // A pencil stroke selects one boundary, not necessarily its exact centre.
        // Score the colour step across the stroke at two scales. The path cost
        // is evaluated in offsets from the stroke, so a sloping seam stays valid.
        private static double[] TraceWaistEdge(WriteableBitmap image, LocalEdits.Mark[] path,
            int first,int last,int w,int h,double radius,int inward,double tight,CancellationToken cancel)
        {
            int n=last-first, reach=Math.Max(1, Math.Min(52,(int)Math.Round(radius*(.32+.13*tight))));
            int span=reach*2+1, step=Math.Max(1,(int)Math.Round(reach*(.16-.04*tight)));
            int pad=reach+step*4+1;
            var guide=new double[n];
            var track=new double[n];
            var back=new sbyte[n*span];
            var prior=new double[span];
            var current=new double[span];
            var data=new ushort[(pad*2+1)*4];
            int j=0, winner=0;
            for(int y=first;y<last;y++){
                cancel.ThrowIfCancellationRequested();
                int i=y-first;
                double v=(y+.5)/h;
                while(j+2<path.Length&&path[j+1].y<v)j++;
                double u=Math.Max(0,Math.Min(1,(v-path[j].y)/Math.Max(1e-8,path[j+1].y-path[j].y)));
                guide[i]=(path[j].x+(path[j+1].x-path[j].x)*u)*w-.5;
                int centre=(int)Math.Round(guide[i]);
                int lo=Math.Max(0,centre-pad),hi=Math.Min(w-1,centre+pad);
                image.CopyPixels(new Int32Rect(lo,y,hi-lo+1,1),data,data.Length*2,0);
                for(int k=0;k<span;k++){
                    int x=centre+k-reach;
                    double score=0;
                    if(x-2*step>=lo && x+2*step<=hi){
                        int p=4*(x-lo);
                        for(int c=p;c<p+3;c++){
                            double a=data[c+step*4]-data[c-step*4];
                            double b=data[c+step*8]-data[c-step*8];
                            if(a*b<=0)continue;
                            double strength=Math.Min(Math.Abs(a),Math.Abs(b)*1.4);
                            if(tight>0&&x-4*step>=lo&&x+4*step<=hi){
                                // Test both sides beyond the highlight. A narrow dark
                                // cuff can otherwise win over the sustained dress edge.
                                double far=.5*(data[c+step*12]+data[c+step*16]
                                    -data[c-step*12]-data[c-step*16]);
                                double stable=Math.Min(strength,Math.Max(0,Math.Sign(a)*far)*1.25);
                                strength+=.77*tight*(stable-strength);
                            }
                            score+=strength;
                        }
                    }
                    double offset=(k-reach)/(double)reach;
                    // Saturate strong edges. A distant metal glint or a dark stripe
                    // should not win over a sustained moderate garment boundary.
                    double relative=offset*inward-tight*.37;
                    double loss=relative*relative*(.42-.04*tight)-Math.Min(1,score/(3*257*(42-7*tight)));
                    int best=k;
                    double cost=prior[k];
                    for(int z=Math.Max(0,k-2);z<=Math.Min(span-1,k+2);z++){
                        double c=prior[z]+Math.Abs(k-z)*.52;
                        if(c<cost){cost=c;best=z;}
                    }
                    current[k]=cost+loss;
                    back[i*span+k]=(sbyte)(best-k);
                    if(k==0||current[k]<current[winner])winner=k;
                }
                var tmp=prior;prior=current;current=tmp;
            }
            for(int i=n-1;i>=0;i--){
                track[i]=winner-reach;
                winner+=back[i*span+winner];
            }
            int smooth=Math.Min(10,Math.Max(2,reach/3));
            for(int i=0;i<n;i++){
                double sum=0,total=0;
                for(int k=Math.Max(0,i-smooth);k<=Math.Min(n-1,i+smooth);k++){
                    int weight=smooth+1-Math.Abs(i-k);
                    sum+=weight*track[k];total+=weight;
                }
                guide[i]+=sum/total;
            }
            return guide;
        }
    }
}
#endif
