using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace AIPhotoStudio
{
    // Signed distance on the unwarped output grid. Ordered unions and cuts keep
    // thin islands and erased openings without allocating a full-resolution mask.
    internal sealed class FaceWarpGuard
    {
        private sealed class Segment
        {
            internal double X,Y,Dx,Dy,Length2,Left,Top,Right,Bottom;
        }
        private sealed class Shape
        {
            internal double Left,Top,Right,Bottom,Radius;
            internal bool Erase;
            internal List<Segment> Segments;
        }
        private readonly List<Shape> shapes=new List<Shape>();
        private readonly double[] distance,stroke,shortDistance;
        private readonly double band;
        // A profile follows the jaw normal through the neck and can graze
        // the faint outside edge of a drop. Apply the extra clearance only
        // to the automatic estimate so a hand-erased opening still wins.
        internal double FixedEdgePadding=0;
        private readonly bool contourTransition;
        private readonly bool shortDropOnly;
#if !STABLE
        private readonly bool limitBackdrop;
#endif
        private readonly PortraitAccessoryGuard automatic;
        private readonly FaceWarpGuard manual;
        private readonly FaceWarpGuard solidRails;
        private readonly bool railFalloff;
        private readonly double slide;
        internal bool HasPhotoJaw{get{return slide>0&&automatic.PhotoJaw!=null;}}
        private readonly CancellationToken cancel;
        private int cachedY=-1;

        internal FaceWarpGuard(LocalEdits.AreaMark[] marks,int width,int height,double maximumMove,CancellationToken token,PortraitAccessoryGuard accessory=null,bool contourTransition=false,double jawSlide=0,bool railFalloff=false)
        {
            automatic=accessory;this.contourTransition=contourTransition;
            this.railFalloff=railFalloff;
            if(!railFalloff&&marks.Any(m=>m.kind=="guardRail")){
                solidRails=new FaceWarpGuard(marks.Where(m=>m.kind=="guardRail").ToArray(),width,height,maximumMove,token,null,false,0,true);
                marks=marks.Where(m=>m.kind!="guardRail").ToArray();
            }
#if !STABLE
            limitBackdrop=jawSlide>0&&contourTransition&&marks.Length==0&&automatic!=null&&automatic.HasBackdropLine;
#endif
            shortDropOnly=jawSlide<0&&automatic!=null&&automatic.HasShadowSegment&&!automatic.HasWideningJaw;
            if(automatic!=null&&automatic.HasShadowSegment)shortDistance=new double[width];
            if(automatic!=null&&((automatic.HasHangingJaw||automatic.PhotoJaw!=null)&&jawSlide>0||automatic.HasWideningJaw&&jawSlide<0)){
                slide=jawSlide;
                if(marks.Length>0)manual=new FaceWarpGuard(marks,width,height,maximumMove,token,null,true);
            }
            band=2+(contourTransition?2.55:2)*maximumMove;cancel=token;
            distance=new double[width];stroke=new double[width];
            foreach(var mark in marks){
                if(mark.kind=="railShadow"||mark.kind=="railShadowFit")continue;
                var first=mark.points[0];
                double ax=first.x*width-.5,ay=first.y*height-.5;
                var s=new Shape{Left=ax,Right=ax,Top=ay,Bottom=ay,Erase=mark.kind=="guardErase"};
                if(mark.kind!="protectRect"){
                    s.Radius=mark.radius.Value*Math.Min(width,height);
#if !STABLE
                    // The rail covers pixel centres. Keep the antialiased
                    // edge and its first bilinear sampling footprint rigid.
                    // Narrow strokes need proportionally less clearance.
                    if(railFalloff)s.Radius+=Math.Min(5.8,.45*s.Radius);
                    // At a door jamb the detector frequently ends one
                    // line-width short of the true intersection. Extend
                    // only an unambiguous long, straight segment.
                    if(mark.kind=="guardLine"&&mark.points.Length==2){
                        s.Radius+=.55;
                        double vx=(mark.points[1].x-first.x)*width,vy=(mark.points[1].y-first.y)*height;
                        double length=Math.Sqrt(vx*vx+vy*vy);
                        if(length>12*s.Radius){
                            double end=Math.Min(.085,3.8*s.Radius/length);
                            double x=ax-end*vx,y=ay-end*vy,b=ax+(1+end)*vx,c=ay+(1+end)*vy;
                            s.Segments=new List<Segment>{new Segment{X=x,Y=y,Dx=b-x,Dy=c-y,
                                Length2=(b-x)*(b-x)+(c-y)*(c-y),Left=Math.Min(x,b),Right=Math.Max(x,b),
                                Top=Math.Min(y,c),Bottom=Math.Max(y,c)}};
                            s.Left=s.Segments[0].Left;s.Right=s.Segments[0].Right;
                            s.Top=s.Segments[0].Top;s.Bottom=s.Segments[0].Bottom;
                            shapes.Add(s);continue;
                        }
                    }
#endif
                    s.Segments=new List<Segment>();
                }
                foreach(var p in mark.points){
                    double bx=p.x*width-.5,by=p.y*height-.5,dx=bx-ax,dy=by-ay;
                    s.Left=Math.Min(s.Left,bx);s.Right=Math.Max(s.Right,bx);
                    s.Top=Math.Min(s.Top,by);s.Bottom=Math.Max(s.Bottom,by);
                    if(s.Segments!=null)s.Segments.Add(new Segment{X=ax,Y=ay,Dx=dx,Dy=dy,Length2=dx*dx+dy*dy,
                        Left=Math.Min(ax,bx),Right=Math.Max(ax,bx),Top=Math.Min(ay,by),Bottom=Math.Max(ay,by)});
                    ax=bx;ay=by;
                }
                shapes.Add(s);
            }
        }
        private static double RectDistance(Shape s,int x,int y)
        {
            double dx=Math.Max(s.Left-x,x-s.Right),dy=Math.Max(s.Top-y,y-s.Bottom);
            if(dx<=0||dy<=0)return Math.Max(dx,dy);
            return Math.Sqrt(dx*dx+dy*dy);
        }
        private void Row(int y)
        {
            for(int i=0;i<distance.Length;i++)distance[i]=automatic==null||shortDropOnly?band:Math.Min(band,automatic.At(i,y)-FixedEdgePadding);
            if(shortDistance!=null)for(int i=0;i<distance.Length;i++)shortDistance[i]=automatic.ShadowDistance(i,y);
            foreach(var s in shapes){
                double reach=band+s.Radius;
                if(y<s.Top-reach||y>s.Bottom+reach)continue;
                int first=Math.Max(0,(int)Math.Ceiling(s.Left-reach)),last=Math.Min(distance.Length-1,(int)Math.Floor(s.Right+reach));
                if(s.Segments==null){
                    for(int x=first;x<=last;x++)distance[x]=Math.Min(distance[x],RectDistance(s,x,y));
                    continue;
                }
                for(int x=first;x<=last;x++)stroke[x]=band;
                foreach(var seg in s.Segments){
                    cancel.ThrowIfCancellationRequested();
                    if(y<seg.Top-reach||y>seg.Bottom+reach)continue;
                    int left=Math.Max(first,(int)Math.Ceiling(seg.Left-reach)),right=Math.Min(last,(int)Math.Floor(seg.Right+reach));
                    for(int x=left;x<=right;x++){
                        double px=x-seg.X,py=y-seg.Y;
                        double t=seg.Length2==0?0:Math.Max(0,Math.Min(1,(px*seg.Dx+py*seg.Dy)/seg.Length2));
                        px-=t*seg.Dx;py-=t*seg.Dy;
                        stroke[x]=Math.Min(stroke[x],Math.Sqrt(px*px+py*py)-s.Radius);
                    }
                }
                for(int x=first;x<=last;x++)
                    distance[x]=s.Erase?Math.Max(distance[x],-stroke[x]):Math.Min(distance[x],stroke[x]);
                if(s.Erase&&shortDistance!=null)for(int x=first;x<=last;x++)
                    shortDistance[x]=Math.Max(shortDistance[x],-stroke[x]);
            }
            cachedY=y;
        }
        internal double BrushCoverage(int x,int y,double feather)
        {
            if(cachedY!=y)Row(y);
            return PortraitRegion.Ease(-distance[x]/Math.Max(1,feather));
        }
#if !STABLE
        internal void LimitEye(int x,int y,ref double dx,ref double dy,double contraction2)
        {
            LimitField(x,y,ref dx,ref dy,contraction2);
        }
#endif
        internal void Limit(int x,int y,ref double dx,ref double dy)
        {
            if(solidRails==null){LimitField(x,y,ref dx,ref dy);return;}
            if(automatic!=null||shapes.Count>0)LimitField(x,y,ref dx,ref dy);
            solidRails.LimitField(x,y,ref dx,ref dy);
        }
        private void LimitField(int x,int y,ref double dx,ref double dy,double contraction2=0)
        {
            if(cachedY!=y)Row(y);
            double d=distance[x],raw=dx;
            if(d>=band&&!HasPhotoJaw&&slide>=0){LimitShortDrop(x,y,ref dx,ref dy);return;}
#if !STABLE
            if(!limitBackdrop&&slide==0&&d<=0){dx=dy=0;return;}
#else
            if(slide==0&&d<=0){dx=dy=0;return;}
#endif
            
            // Leave a sampling footprint along the rigid edge. Only offsets large
            // enough to approach that edge need a correspondingly wide transition.
            // The face outline must ease towards rigid jewelry over the same
            // anatomical distance at every strength; otherwise a moving notch grows at its tip.
            double transition=contourTransition?band:2+(slide<0&&automatic.HasWideningReturn(dx)?1.3:2)*Math.Sqrt(dx*dx+dy*dy);
            // The rail's entire visible width is already rigid. Ease only
            // across the local donor footprint outside it. The 1.7 factor
            // bounds the steepest cubic ramp (1.5) below a pixel fold.
            if(railFalloff)transition=1.5+1.7*Math.Sqrt(dx*dx+dy*dy);
            double t=Math.Max(0,Math.Min(1,d/transition));
            double weight=t*t*(3-2*t);
#if !STABLE
            // A moving guard band grows with requested travel. Below t=.75
            // the cubic's product with that travel turns backwards. Use its
            // tangent through the origin there to keep eye contraction monotone.
            if(contraction2>0&&t<.75){
                // Do not change the guard for a second, independently enlarged
                // eye. Blend by the contribution of shrinking features at this pixel.
                double share=Math.Min(1,contraction2/Math.Max(1e-12,dx*dx+dy*dy));
                weight+=(1.125*t-weight)*share;
            }
            if(limitBackdrop)weight=automatic.JawLineWeight(x,y,weight);
#endif
            dx*=weight;dy*=weight;
            if(slide!=0){
                double sx=0,sy=0;
                if(HasPhotoJaw)sx=automatic.PhotoOffset(x,y,slide);
                else{
                    double rigid=1-weight;
                    if(manual!=null)rigid=1-PortraitRegion.Ease(automatic.At(x,y)/band);
                    if(rigid>0)automatic.Transport(x,y,Math.Abs(slide)*rigid,slide<0,ref sx,ref sy);
                    // Widening covers the free strand with skin. Keep the
                    // transverse motion, without running its highlight upwards
                    // through the fixed attachment.
                    if(slide<0){sx=-sx;sy=0;}
                }
                if(manual!=null&&(sx!=0||sy!=0))manual.Limit(x,y,ref sx,ref sy);
                dx+=sx;dy+=sy;
                if(slide<0){
                    double target=dx,adjustY=0;
                    automatic.SmoothWideningContact(x,y,-slide,raw,ref target);
                    target-=dx;
                    if(manual!=null&&target!=0)manual.Limit(x,y,ref target,ref adjustY);
                    dx+=target;
                }
            }
            LimitShortDrop(x,y,ref dx,ref dy);
        }
        private void LimitShortDrop(int x,int y,ref double dx,ref double dy)
        {
            if(shortDistance==null)return;
            // The shadowed fragment is separated from the cheek by hair. Fade
            // over the local displacement, leaving the adjacent jaw mobile.
            double d=shortDistance[x];
            if(d<=0){dx=dy=0;return;}
            double speed=Math.Sqrt(dx*dx+dy*dy),reach=2+1.8*speed;
            if(d>=reach)return;
            if(automatic.ShadowDistance(x+dx,y+dy)>=d)reach=2+speed;
            double weight=PortraitRegion.Ease(d/reach);
            dx*=weight;dy*=weight;
        }
    }
}
