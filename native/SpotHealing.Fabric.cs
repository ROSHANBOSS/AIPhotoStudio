#if !STABLE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace AIPhotoStudio
{
    internal static partial class SpotHealing
    {
        // Match two separated patches on the *original* surface. Plane removal
        // accounts for a lighting gradient. Refine pixel phase on woven surfaces.
        private static void RepairTexture(Surface s,Spot spot,Spot[] marked,Func<int,int,double> protect,CancellationToken cancel)
        {
            // An identifiable continuous edge has priority. Transplanting
            // fabric across a door seam can otherwise break the seam.
            if(TryLinearRepair(s,spot,protect,cancel))return;
            var ring=Ring(s,spot,marked,false);
            if(ring==null||ring.Taps.Length<40||spot.Radius<2||
                ring.Target.X.Energy+ring.Target.Y.Energy>.038)return;
            double r=spot.Radius;
            var colors=new Color3[ring.Taps.Length];
            var visited=new HashSet<long>();
            var choices=new List<Match>();
            Func<int,int,Match> test=(dx,dy)=>{
                if(!visited.Add(((long)dx<<32)|(uint)dy))return null;
                int cx=spot.X+dx,cy=spot.Y+dy;
                if(cx<r||cx+r>=s.W||cy<r||cy+r>=s.H||
                    Occupied(cx,cy,r,marked)||(protect!=null&&protect(cx,cy)>.1))return null;
                double alpha;
                for(int j=0;j<colors.Length;j++){
                    var t=ring.Taps[j];
                    if(!s.OriginalAt(t.X+dx,t.Y+dy,out colors[j],out alpha)||alpha<.98)return null;
                }
                var plane=Fit(ring,colors);
                double jump=Math.Sqrt((ring.Target.Center-plane.Center).Energy);
                double tilt=Math.Sqrt((ring.Target.X-plane.X).Energy+(ring.Target.Y-plane.Y).Energy);
                if(jump>.17||tilt>.14)return null;
                double diff=0,energy=0;
                for(int j=0;j<colors.Length;j++){
                    var t=ring.Taps[j];
                    var pattern=colors[j]-plane.At(t.U,t.V);
                    diff+=Math.Min(.085,(pattern-(t.Target-ring.Target.At(t.U,t.V))).Energy);
                    energy+=pattern.Energy;
                }
                double rms=Math.Sqrt(energy/colors.Length),loss=Math.Sqrt(diff/colors.Length);
                if(loss>.029+1.64*ring.Variation||rms>1.75*ring.Variation+.012||rms<.48*ring.Variation-.003)return null;
                double inside=0;
                for(int ix=-2;ix<=2;ix++)for(int iy=-2;iy<=2;iy++){
                    if(ix*ix+iy*iy>5)continue;
                    int x=cx+(int)Math.Round(.34*r*ix),y=cy+(int)Math.Round(.34*r*iy);
                    Color3 c;
                    if(!s.OriginalAt(x,y,out c,out alpha)||alpha<.98||(protect!=null&&protect(x,y)>.1))return null;
                    double e=(c-plane.At((x-cx)/r,(y-cy)/r)).Energy;
                    if(Math.Sqrt(e)>3.65*ring.Variation+.035)return null;
                    inside+=e;
                }
                double core=Math.Sqrt(inside/21);
                double cost=loss+.17*jump+.15*tilt+.25*Math.Abs(rms-ring.Variation)+
                    .29*Math.Abs(core-ring.Variation)+.00045*Math.Sqrt(dx*dx+dy*dy)/r;
                var match=new Match{Dx=dx,Dy=dy,Source=plane,Cost=cost,
                    TextureScale=Clamp((ring.Variation+.003)/(.55*rms+.45*core+.003),.60,1.34)};
                choices.Add(match);
                return match;
            };
            for(int i=0;i<96;i++){
                if((i&7)==0)cancel.ThrowIfCancellationRequested();
                double a=2.39996322972865*i,d=r*(2.16+3.2*i/95);
                test((int)Math.Round(d*Math.Cos(a)),(int)Math.Round(d*Math.Sin(a)));
            }
            foreach(var c in choices.OrderBy(m=>m.Cost).Take(5).ToArray()){
                cancel.ThrowIfCancellationRequested();
                for(int x=-2;x<=2;x++)for(int y=-2;y<=2;y++)test(c.Dx+x,c.Dy+y);
            }
            var best=choices.OrderBy(m=>m.Cost).FirstOrDefault();
            if(best==null)return;
            var next=choices.Where(m=>(m.Dx-best.Dx)*(m.Dx-best.Dx)+(m.Dy-best.Dy)*(m.Dy-best.Dy)>=4*r*r)
                .OrderBy(m=>m.Cost).FirstOrDefault();
            if(next==null)return;
            // Normalize variance only for uncorrelated grain. If the two donors
            // repeat the same weave, a direct blend already has the right energy.
            double baseEnergy=0,mixed=0;
            var bounds=spot.Bounds;
            double limit=.022+3.45*ring.Variation;
            for(int pass=0;pass<2;pass++){
                double adjust=pass==0?1:Clamp(Math.Sqrt((baseEnergy+.0001)/(mixed+.0001)),.89,1.39);
                int step=pass==0?Math.Max(1,(int)(r/14)):1;
                for(int y=bounds.Y;y<bounds.Y+bounds.Height;y+=step){
                    cancel.ThrowIfCancellationRequested();
                    for(int x=bounds.X;x<bounds.X+bounds.Width;x+=step){
                        double u=(x-spot.X)/r,v=(y-spot.Y)/r,d=u*u+v*v;
                        if(d>=1)continue;
                        Color3 a,b,original;double alpha;
                        if(!s.OriginalAt(x,y,out original,out alpha)||alpha<.98||
                            !s.OriginalAt(x+best.Dx,y+best.Dy,out a,out alpha)||alpha<.98||
                            !s.OriginalAt(x+next.Dx,y+next.Dy,out b,out alpha)||alpha<.98)continue;
                        if(protect!=null&&(protect(x+best.Dx,y+best.Dy)>.5||protect(x+next.Dx,y+next.Dy)>.5))continue;
                        a=(a-best.Source.At(u,v)).Limit(limit)*best.TextureScale;
                        b=(b-next.Source.At(u,v)).Limit(limit)*next.TextureScale;
                        double k=.57+.15*u-.11*v;
                        Color3 noise=a*k+b*(1-k);
                        if(pass==0){baseEnergy+=.5*(a.Energy+b.Energy);mixed+=noise.Energy;continue;}
                        var amount=Falloff(Math.Sqrt(d))*spot.Strength;
                        if(protect!=null)amount*=1-protect(x,y);
                        s.Blend(x,y,ring.Target.At(u,v)+(noise*adjust).Limit(limit),amount);
                    }
                }
            }
        }
    }
}
#endif
