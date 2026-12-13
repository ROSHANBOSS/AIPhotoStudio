using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        private sealed class Warp
        {
            internal Point Center;
            internal double Rx,Ry,MoveX,MoveY,ScaleX,ScaleY;
#if !STABLE
            internal LidMargin Eye,OppositeEye;
            internal JawMargin LowerAnchor;
            internal double LobeY;
#endif
        }
        private sealed class JawSide
        {
            private readonly double start,peak,end,center,inner,mouthX,mouthY,mouthTaper,outer,move;
            private readonly int sign;
            internal JawSide(Frame frame,int side,double amount)
            {
                sign=side==0?-1:1;
                Func<int,Point> project=i=>{
                    Vector d=frame.P[i]-frame.P[152];
                    return new Point(sign*Vector.Multiply(d,frame.Axis),Vector.Multiply(d,frame.Down));
                };
                Point ear=project(side==0?132:361),angle=project(side==0?172:397);
                Point lower=project(side==0?136:365),lip=project(side==0?61:291);
                start=ear.Y;peak=lower.Y;
                // Continue the same field through the exposed jaw/neck junction, easing to rest on the upper neck.
                end=Math.Max(peak+.24*frame.Height,.22*frame.Height);
                center=.30*angle.X+.70*lower.X;
                inner=Math.Max(.065*frame.Breadth,lip.X-.11*frame.Breadth);
                mouthX=lip.X+.025*frame.Breadth;mouthY=lip.Y;mouthTaper=.18*frame.Height;
                outer=Math.Max(project(side==0?93:323).X+.065*frame.Breadth,center+.20*frame.Breadth);
                // On a turned face the chin projects away from the ear midpoint. The broad
                // frontal neck feather can then cross behind the neck or into a hanging earring.
                Vector earCenter=frame.Mid(234,454)-frame.P[152];
                double turn=PortraitRegion.Ease((Math.Abs(Vector.Multiply(earCenter,frame.Axis))/frame.Breadth-.18)/.23);
                inner+=turn*Math.Max(0,project(side==0?150:379).X-.02*frame.Breadth-inner);
                outer-=turn*Math.Max(0,outer-Math.Max(center,Math.Min(ear.X,angle.X+.19*frame.Breadth)));
                end-=turn*Math.Max(0,end-Math.Max(peak+.10*frame.Height,.045*frame.Height));
                move=amount*(1.20-.20*amount)*Math.Min(.078*frame.Breadth,.42*Math.Max(0,center-inner));
            }
            internal double Offset(double localX,double y)
            {
                double x=sign*localX;
                if(move==0||x<=inner||x>=outer||y<=start||y>=end||peak<=start)return 0;
                double fixedX=Math.Max(inner,mouthX+(inner-mouthX)*PortraitRegion.Ease((y-mouthY)/mouthTaper));
                if(x<=fixedX||center<=fixedX)return 0;
                double along=y<peak?(y-start)/(peak-start):(end-y)/(end-peak);
                double shift=Math.Min(move,.48*(center-fixedX))*PortraitRegion.Ease(along);
                double destination=center-shift;
                double across=x<=destination?(x-fixedX)/(destination-fixedX):(outer-x)/(outer-destination);
                return sign*shift*PortraitRegion.Ease(across);
            }
        }
#if !STABLE
        private sealed class JawCurve
        {
            internal bool Photographed,RoundExterior;
            private readonly Point[] points;
            private readonly Vector[] shift,profileShift;
            private readonly double radius,outerPenalty,neckRadius,breadth,protectExterior;
            private readonly Vector neckMove;
            private readonly Point neck;
            private readonly Rect contourBounds;
            private readonly Rect[] segmentBounds;
            private readonly Vector[] segments,normals;
            private readonly double[] lengthsSquared;
            internal JawCurve(Frame f,int side,double jaw,double transition,bool cropped,double edgeProtection,double profile)
            {
                int[] indices=side==0?new[]{234,93,132,58,172,136,150,149,176,148,152}:
                    new[]{454,323,361,288,397,365,379,378,400,377,152};
                points=indices.Select(i=>f.P[i]).ToArray();shift=new Vector[indices.Length];
                var weights=new[]{0,.10,.34,.67,.96,1,.85,.59,.32,.10,0};
                double sign=side==0?-1:1;
                breadth=f.Breadth;protectExterior=edgeProtection;
                // The projected ear span selects the exposed side of the jaw.
                double turn=sign*Vector.Multiply(f.Mid(234,454)-f.P[152],f.P[454]-f.P[234])/(breadth*breadth);
                double strength=profile*PortraitRegion.Ease((turn-.11)/.23);
                if(strength>0)profileShift=new Vector[indices.Length];
                double[] curve={0,0,.02,.21,.69,.98,1,.80,.48,.06,0};
                radius=.27*f.Breadth;
                // A very short return on a frontal portrait compresses long
                // strands against the fixed background at strong settings. Keep
                // the shorter exterior on profiles where it borders the neck.
                double front=1-PortraitRegion.Ease((Math.Abs(turn)-.08)/.19);
                double outerRadius=(cropped?.25:.16+.06*front)*f.Breadth;
                // Shorten the exterior support before it reaches the shoulder or neckline.
                // The inner cheek retains the broad radius required to transport skin texture.
                outerPenalty=1/(outerRadius*outerRadius)-1/(radius*radius);
                var bounds=Rect.Empty;
                segmentBounds=new Rect[points.Length];
                segments=new Vector[points.Length];normals=new Vector[points.Length];
                lengthsSquared=new double[points.Length];
                for(int i=1;i<points.Length;i++){
                    segments[i]=points[i]-points[i-1];
                    lengthsSquared[i]=segments[i].LengthSquared;
                    var normal=new Vector(segments[i].Y,-segments[i].X);
                    if(normal.LengthSquared>.001)normal.Normalize();
                    if(Vector.Multiply(normal,points[i]-f.Mid(168,13))<0)normal=-normal;
                    normals[i]=normal;
                    var area=new Rect(points[i-1],points[i]);
                    area.Inflate(radius,radius);
                    segmentBounds[i]=area;
                    bounds.Union(area);
                }
                contourBounds=bounds;
                for(int i=1;i<points.Length-1;i++){
                    Vector tangent=points[i+1]-points[i-1];
                    if(tangent.Length<.01)continue;
                    tangent.Normalize();
                    Vector outward=new Vector(tangent.Y,-tangent.X);
                    if(Vector.Multiply(outward,points[i]-f.Mid(168,13))<0)outward=-outward;
                    // The lower photographed edge turns towards horizontal on a profile.
                    // Follow that normal while tapering both components to zero at the chin tip.
                    if(profileShift!=null)profileShift[i]=outward*(strength*curve[i]*.038*breadth);
                    shift[i]=jaw*weights[i]*(cropped?.030:.080)*f.Breadth*(.72*outward+.28*sign*f.Axis);
                }
                // On a profile the jaw angle lies above the photographed neck.
                // Keep the compact support on the far side but span the
                // angular bend on the exposed side between ear and throat.
                double exposed=PortraitRegion.Ease((turn-.20)/.28);
                neck=points[4]+(.10-.021*exposed)*f.Height*f.Down;
                neckRadius=(.24+.028*exposed)*f.Breadth;
                // The far angle projects onto the chin on a profile. Its
                // apparent neck centre can actually be above the lower lip.
                double visible=1-PortraitRegion.Ease((-turn-.15)/.23);
                neckMove=sign*f.Axis*(visible*transition*(.046+.006*exposed)*f.Breadth);
            }
            internal void FollowBackdrop()
            {
                // A rigid vertical ridge close to a textured jaw makes the
                // vertical component drag fine hairs through neighbouring rows.
                // Constrain the lift locally, retaining horizontal narrowing.
                for(int i=1;i<shift.Length-1;i++){
                    var s=shift[i];
                    double breadthMove=Math.Min(1.18*Math.Abs(s.X),Math.Sqrt(s.X*s.X+.7*s.Y*s.Y));
                    shift[i]=new Vector(Math.Sign(s.X)*breadthMove,.17*s.Y);
                }
            }
            internal Vector Offset(Point p)
            {
                double nearest=radius*radius,outside=0,sideDistance=0;
                Vector move=new Vector(),profile=new Vector();
                if(contourBounds.Contains(p))for(int i=1;i<points.Length;i++){
                    if(!segmentBounds[i].Contains(p))continue;
                    Vector edge=segments[i],v=p-points[i-1];
                    double len=lengthsSquared[i];
                    if(len<.001)continue;
                    double t=Math.Max(0,Math.Min(1,Vector.Multiply(v,edge)/len));
                    double dist=(v-t*edge).LengthSquared;
                    if(dist>=nearest)continue;
                    nearest=dist;sideDistance=Vector.Multiply(v,normals[i]);outside=Math.Max(0,sideDistance);
                    move=shift[i-1]+(shift[i]-shift[i-1])*t;
                    if(profileShift!=null)profile=profileShift[i-1]+(profileShift[i]-profileShift[i-1])*t;
                }
                // At a convex vertex either neighbouring segment can be
                // nearest. The Euclidean distance agrees on their shared end.
                double outsideSquared=RoundExterior&&outside>0?nearest:outside*outside;
                double weight=Math.Max(0,1-nearest/(radius*radius)-outsideSquared*outerPenalty);
                double nw=Math.Max(0,1-(p-neck).LengthSquared/(neckRadius*neckRadius));
                var offset=(Photographed?new Vector():move*(weight*weight))+neckMove*(nw*nw);
                if(protectExterior>0&&offset.LengthSquared>0){
                    // Inverse warp. Keep the skin side moving, taper the field before
                    // it can pull a second contour through a nearby lock of hair.
                    double signed=sideDistance<0?-Math.Sqrt(nearest):Math.Sqrt(nearest);
                    double room=Math.Max(0,.055*breadth-signed);
                    double limit=.46*room*room/(room+.009*breadth);
                    double mobile=limit/Math.Sqrt(limit*limit+offset.LengthSquared);
                    offset*=1-protectExterior*(1-mobile);
                }
                if(profile.LengthSquared>0){
                    // Broaden the return across the neck. Accessory and brush guards
                    // still constrain the combined field before the donor is sampled.
                    double g=Math.Max(0,1-nearest/(radius*radius)-.08*outsideSquared*outerPenalty);
                    offset+=profile*(g*g);
                }
                return offset;
            }
        }
        // A tilted head turns the lower eyelids toward the nasal sidewalls.
        // Use the canthi, not the pupil, which can move independently of the lid.
        private sealed class LidMargin
        {
            private readonly Point center;
            private readonly Vector axis;
            internal LidMargin(Point a,Point b)
            {
                Vector span=b-a;
                center=a+.5*span;
                axis=span/Math.Max(1,span.LengthSquared);
            }
            internal double Weight(Point p)
            {
                if(axis.LengthSquared==0)return 1;
                Vector d=p-center;
                double vertical=Vector.CrossProduct(axis,d)/.53;
                if(Math.Abs(vertical)>=1.68)return 1;
                double along=Vector.Multiply(axis,d)/.77;
                double d2=along*along+vertical*vertical;
                return d2<=1?0:d2>=1.68*1.68?1:PortraitRegion.Ease((Math.Sqrt(d2)-1)/.68);
            }
        }
        // Large, blue-green mirror lenses sometimes hide the entire eyelid.
        // Follow both lower rims in head coordinates so the bridge stays put
        // without pinning the nose tip or distorting a tilted frame.
        internal static bool ConfirmedOpaquePair(BitmapSource source,FaceMesh face)
        {
            if(face.EyeBits!=3||source==null)return false;
            var frame=new Frame(face,source.PixelWidth,source.PixelHeight,new double[PortraitControls.Keys.Length]);
            var rims=MirrorRims.Find(source,frame,CancellationToken.None);
            return rims!=null&&rims.Opaque;
        }
        private sealed class MirrorRims
        {
            private readonly double[] edge=new double[121];
            internal bool Opaque { get; private set; }
            private readonly Point center;
            private readonly Vector across,down;
            private MirrorRims(Frame frame)
            {
                center=frame.Mid(468,473);
                across=frame.Axis*(100/frame.Breadth);
                down=frame.Down*(100/frame.Breadth);
            }
            internal double Weight(Point p)
            {
                Vector r=p-center;
                double u=Math.Max(0,Math.Min(120,60+Vector.Multiply(r,across)));
                int i=Math.Min(119,(int)u);
                double bottom=edge[i]+(u-i)*(edge[i+1]-edge[i]);
                return PortraitRegion.Ease((Vector.Multiply(r,down)-bottom)/11);
            }
            private sealed class Entry
            {
                internal Point left,right;
                internal Vector axis,down;
                internal double breadth;
                internal MirrorRims value;
            }
            private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource,Entry> cache=
                new System.Runtime.CompilerServices.ConditionalWeakTable<BitmapSource,Entry>();
            internal static MirrorRims Find(BitmapSource source,Frame frame,CancellationToken cancel)
            {
                cancel.ThrowIfCancellationRequested();
                if(frame.Breadth<64)return null;
                if(!source.IsFrozen)return Measure(source,frame,cancel);
                // The lookup reads only these original detector coordinates.
                // Slider edits and adjusted nasal pivots leave them unchanged.
                var entry=cache.GetOrCreateValue(source);
                lock(entry){
                    if(entry.breadth==frame.Breadth&&entry.left==frame.P[468]&&
                        entry.right==frame.P[473]&&entry.axis==frame.Axis&&entry.down==frame.Down)return entry.value;
                }
                var value=Measure(source,frame,cancel);
                lock(entry){
                    entry.left=frame.P[468];entry.right=frame.P[473];
                    entry.axis=frame.Axis;entry.down=frame.Down;entry.breadth=frame.Breadth;entry.value=value;
                }
                return value;
            }
            private static MirrorRims Measure(BitmapSource source,Frame frame,CancellationToken cancel)
            {
                var rims=new MirrorRims(frame);
                double radius=.63*frame.Breadth;
                int x=Math.Max(0,(int)(rims.center.X-radius)),y=Math.Max(0,(int)(rims.center.Y-radius));
                int w=Math.Min(source.PixelWidth,(int)Math.Ceiling(rims.center.X+radius))-x;
                int h=Math.Min(source.PixelHeight,(int)Math.Ceiling(rims.center.Y+radius))-y;
                if(w<32||h<32)return null;
                double scale=Math.Min(1,144/frame.Breadth);
                var part=new CroppedBitmap(source,new Int32Rect(x,y,w,h));
                var small=new TransformedBitmap(part,new ScaleTransform(scale,scale));
                var pixels=new FormatConvertedBitmap(small,PixelFormats.Bgra32,null,0);
                int sw=pixels.PixelWidth,sh=pixels.PixelHeight;
                var rgb=new byte[sw*sh*4];
                pixels.CopyPixels(rgb,sw*4,0);
                var total=new int[2];var color=new int[2];var below=new int[2];
                var shade=new int[2];var black=new int[2];var open=new int[2];var skin=new int[2];
                var darkEdge=new double[rims.edge.Length];
                var dark=new bool[rims.edge.Length*25];
                double pupil=Math.Abs(Vector.Multiply(frame.P[473]-rims.center,rims.across));
                for(int j=0;j<sh;j++){
                    cancel.ThrowIfCancellationRequested();
                    for(int i=0;i<sw;i++){
                        Vector delta=new Point(x+(i+.5)*w/sw,y+(j+.5)*h/sh)-rims.center;
                        double v=Vector.Multiply(delta,rims.down);
                        if(v< -7||v>30)continue;
                        double u=Vector.Multiply(delta,rims.across);
                        if(Math.Abs(u)>58)continue;
                        int side=u<0?0:1,index=4*(j*sw+i);
                        bool lens=rgb[index]>60&&rgb[index]>rgb[index+2]+32&&rgb[index+1]>rgb[index+2]+12;
                        // Two opaque lenses can be nearly achromatic. Look
                        // for deep coverage on both eyes against the exposed
                        // skin below, never for a single dark iris or shadow.
                        int luma=(rgb[index]*29+rgb[index+1]*150+rgb[index+2]*77)>>8;
                        if(Math.Abs(Math.Abs(u)-pupil)<11&&v>=17){
                            open[side]++;
                            if(luma>=98)skin[side]++;
                        }
                        if(Math.Abs(Math.Abs(u)-pupil)<11&&v<14){
                            if(luma<76)shade[side]++;
                            if(luma<45)black[side]++;
                            total[side]++;
                            if(lens){color[side]++;if(v>8)below[side]++;}
                        }
                        if(luma<74&&v<24){
                            int col=60+(int)Math.Round(u);
                            dark[col*25+Math.Max(0,(int)Math.Round(v))]=true;
                        }
                        if(lens){
                            int col=60+(int)Math.Round(u);
                            rims.edge[col]=Math.Max(rims.edge[col],v);
                        }
                    }
                }
                // Reject irises, eyeshadow and isolated reflections. There must
                // also be broad coverage well below both eyes.
                bool mirror=true,opaque=true;
                for(int side=0;side<2;side++){
                    if(total[side]<100)return null;
                    mirror&=color[side]>=.57*total[side]&&below[side]>=.12*total[side];
                    opaque&=shade[side]>=.58*total[side]&&black[side]>=.46*total[side]&&open[side]>0&&skin[side]>=.46*open[side];
                }
                if(!mirror&&!opaque)return null;
                if(!mirror){
                    rims.Opaque=true;
                    // Start from the lens and stop at the first strip of
                    // exposed skin. A separate dark nostril has no support.
                    for(int i=0;i<rims.edge.Length;i++){
                        int bottom=6;
                        for(int j=1;j<25&&j<=bottom+4;j++)
                            if(dark[i*25+j])bottom=Math.Max(bottom,j);
                        darkEdge[i]=bottom;
                    }
                    Array.Copy(darkEdge,rims.edge,rims.edge.Length);
                }
                var support=(double[])rims.edge.Clone();
                for(int i=0;i<rims.edge.Length;i++){
                    double margin=9;
                    for(int j=0;j<support.Length;j++)
                        margin=Math.Max(margin,support[j]+3.75-.95*Math.Abs(i-j));
                    rims.edge[i]=margin;
                }
                var smooth=(double[])rims.edge.Clone();
                for(int i=2;i<rims.edge.Length-2;i++)
                    rims.edge[i]=(smooth[i-2]+4*smooth[i-1]+6*smooth[i]+4*smooth[i+1]+smooth[i+2])/16;
                return rims;
            }
        }
        // Limit only the difference introduced by the manual eye landmarks.
        // Use original destination coordinates. Prior edits can change the source
        // sample, but must not drag this boundary across the nasal root.
        private sealed class EyeMargin
        {
            private readonly Point root;
            private readonly Vector inward,down;
            private readonly double drift,reach,pad,fade,limit;
            internal EyeMargin(Point[] p,Vector axis,Vector vertical,int side)
            {
                root=p[168];inward=side==0?axis:-axis;down=vertical;
                var pupil=p[side==0?468:473];
                double width=Math.Max(1,(p[side==0?33:263]-p[side==0?133:362]).Length);
                // On a profile the bridge is oblique. Follow the 168–6 segment
                // instead of clipping one entire eye on a straight midline.
                var slope=p[6]-root;
                reach=Math.Max(.18*width,Vector.Multiply(slope,down));
                drift=Vector.Multiply(slope,inward);
                pad=.27*width;fade=.38*width;
                limit=Math.Min(Vector.Multiply(pupil-root,inward)+1.00*width,
                    Vector.Multiply(p[side==0?362:133]-root,inward)-.15*width);
            }
            internal double Weight(double x,double y)
            {
                var d=new Vector(x-root.X,y-root.Y);
                double t=Math.Min(1,Math.Max(0,Vector.Multiply(d,down)/reach));
                double room=Math.Min(limit,drift*t-pad)-Vector.Multiply(d,inward);
                return PortraitRegion.Ease(room/fade);
            }
        }
        private sealed class FeatureWarp
        {
            internal EyeMargin EyeBoundary;
            internal BrowLidBoundary EyeSocket,HeightSocket;
            internal FeatureWarp PriorEye;
            internal int Region;
            internal bool OnlyPrior;
            internal Vector CorrectedEyeOffset(Point p,double x,double y)
            {
                double t=EyeBoundary.Weight(x,y);
                Vector a=t>=1||PriorEye==null?new Vector():PriorEye.Offset(p);
                if(t<=0)return a;
                Vector b=OnlyPrior?new Vector():Offset(p);
                return t>=1?b:a+t*(b-a);
            }
            internal Point Center;
            internal Vector Across,Down;
            internal bool RespectOutline,Radial,BlendMouthCorners,ClearUpperCheek,EyeContraction;
            internal double TeethRelief,InvMouthWidth,ExposedRow;
            internal bool MouthScaling,Forehead,Alignment,SoftCheek;
            internal double PerspectiveBase,PerspectiveLip;
            internal UpperLipBand UpperLip;
            internal NasalMargin NoseMargin;
            internal AlarMargin Alar;
            internal PortraitRegion Aperture,Cheek;
            internal LidMargin LeftLid,RightLid;
            internal JawMargin CheekMargin;
            internal double LobeY;
            internal double ImageX,ImageY;
            internal double CoreX,CoreY,EdgeX,EdgeY,TranslateX,TranslateY,ScaleX,ScaleY,Shear;
            // Signed extent toward the missing eye, measured from this feature's center.
            internal double InnerEdge;
            internal double MouthHalfGap,SeamLeft,SeamRight,UpperEdge,UpperScaleDelta;
            internal double NoseTipY,NoseBaseY,NoseBaseTravel,NoseBlend,ProfileShare;
            internal double AlarBreadth,CheekReturn,AlarClearance;
            internal bool ProtectLens;
            internal MirrorRims Mirrors;
            internal FaceWarpGuard RestoreRim;
            internal double RestoreFeather;
            internal Rect Bounds
            {
                get{
                    double ex=EdgeX+Math.Abs(Shear)*EdgeY;
                    double ey=Math.Max(CheekReturn,Math.Max(EdgeY,UpperEdge))+Math.Max(Math.Abs(SeamLeft),Math.Abs(SeamRight))*ex;
                    var r=new Vector(Math.Abs(Across.X)*ex+Math.Abs(Down.X)*ey,Math.Abs(Across.Y)*ex+Math.Abs(Down.Y)*ey);
                    return new Rect(Center-r,Center+r);
                }
            }
            private static double Weight(double value,double core,double edge)
            {
                return value<=core?1:1-PortraitRegion.Ease((value-core)/(edge-core));
            }
            // The middle of an ease-in/ease-out curve can change 1.5
            // times faster than a linear fade. A short quadratic shoulder
            // on each side keeps both joins smooth while reducing peak
            // compression through hair, lips and asymmetric brows.
            private static double Shoulder(double value,double core,double edge)
            {
                if(value<=core)return 1;
                if(value>=edge)return 0;
                double t=(value-core)/(edge-core);
                const double s=.18;
                if(t<s)return 1-t*t/(2*s*(1-s));
                if(t>1-s)return (1-t)*(1-t)/(2*s*(1-s));
                return (1-.5*s-t)/(1-s);
            }
            internal Vector Offset(Point point)
            {
                Vector d=point-Center;
                double x=Vector.Multiply(d,Across),y=Vector.Multiply(d,Down);
                if(UpperLip!=null)return UpperLip.Offset(x,y)*Down;
                x-=Shear*y;
                y-=(x<0?SeamLeft:SeamRight)*x;
                double verticalEdge=y<0&&UpperEdge>0?UpperEdge:EdgeY;
                if(ClearUpperCheek&&y<0){
                    // The philtrum limits the middle of the lip, not the cheeks.
                    // Give the smile fold more room to move and return to zero.
                    double side=AlarClearance>0?
                        PortraitRegion.Ease((Math.Abs(x)-AlarClearance)/(.58*CoreX)):
                        PortraitRegion.Ease((Math.Abs(x)/CoreX-.45)/.52);
                    double cheekEdge=AlarClearance>0?Math.Min(EdgeY,1.45*UpperEdge):EdgeY;
                    verticalEdge+=(cheekEdge-verticalEdge)*side;
                }
                // On a broad smile the centre of the upper lip is much closer
                // to the nose than either corner. Returning to zero at that
                // centre line everywhere kinks the nasolabial fold.
                if(CheekReturn>0&&y>0)
                    verticalEdge+=(CheekReturn-verticalEdge)*PortraitRegion.Ease((Math.Abs(x)/AlarBreadth-.27)/.42);
                if(Math.Abs(x)>=EdgeX||Math.Abs(y)>=verticalEdge)return new Vector();
                double verticalCore=Math.Min(CoreY,(BlendMouthCorners?.27:.65)*verticalEdge);
                if(CheekReturn>0&&y>0)verticalCore=Math.Min(verticalCore,.18*verticalEdge);
                if(y<0&&ProfileShare>0){
                    // The short brow-to-tip projection on a profile needs the full bridge
                    // to return to the fixed lower lid. A narrow return band stretches pores.
                    verticalCore*=1-.75*ProfileShare;
                }
                double feather=EdgeX,core=CoreX;
                if(x*InnerEdge>0){
                    feather=Math.Min(feather,Math.Abs(InnerEdge));
                    if(Math.Abs(x)>=feather)return new Vector();
                    core=Math.Min(core,.62*feather);
                }
                bool shoulder=Forehead||Alignment||SoftCheek||MouthScaling&&ScaleX>0&&ScaleY!=0;
                double weight=shoulder?Shoulder(Math.Abs(x),core,feather)*Shoulder(Math.Abs(y),verticalCore,verticalEdge):
                    Weight(Math.Abs(x),core,feather)*Weight(Math.Abs(y),verticalCore,verticalEdge);
                // Attenuate this warp only. A simultaneous edit of the eye
                // itself must keep its independent transform.
                if(ProtectLens&&y<.07*AlarBreadth){
                    // The lower lens and nostril can be separated by only a
                    // fraction of an eye width. A fade ending at the tip would
                    // pinch their junction. Let the rise pass the alar centre.
                    double side=PortraitRegion.Ease((Math.Abs(x)/AlarBreadth-.03)/.24);
                    double lift=PortraitRegion.Ease((y/AlarBreadth+.17)/.24);
                    weight*=1-side*(1-lift);
                }
                if(NoseMargin!=null)weight*=NoseMargin.At(point);
                if(Alar!=null)weight*=Alar.At(point);
                if(EyeSocket!=null)weight*=EyeSocket.Weight(point);
                if(HeightSocket!=null)weight*=HeightSocket.Weight(point);
                if(LeftLid!=null)weight*=LeftLid.Weight(point);
                if(RightLid!=null)weight*=RightLid.Weight(point);
                if(CheekMargin!=null)weight*=CheekMargin.Weight(point);
                if(Cheek!=null)weight*=Cheek.At(point.X*ImageX,point.Y*ImageY);
                if(Aperture!=null){
                    // Keep interpolation inside the lid rim, including high-contrast eyeliner.
                    double open=Aperture.At(point.X*ImageX,point.Y*ImageY);
                    weight*=PortraitRegion.Ease((open-.57)/.43);
                }
                if(Radial){
                    weight=PortraitRegion.Ease(1-x*x/(EdgeX*EdgeX)-y*y/(verticalEdge*verticalEdge));
                }
                if(Mirrors!=null){
                    double free=Mirrors.Weight(point);
                    if(free<1&&RestoreRim!=null)
                        free+=(1-free)*RestoreRim.BrushCoverage((int)point.X,(int)point.Y,RestoreFeather);
                    weight*=free;
                }
                double lipDistance=Math.Sign(y)*Math.Max(0,Math.Abs(y)-MouthHalfGap);
                double verticalScale=y<0?ScaleY+UpperScaleDelta:ScaleY;
                double travel=verticalScale*lipDistance;
                if(NoseBlend>0&&y>NoseTipY)
                    travel+=(NoseBaseTravel-travel)*NoseBlend*PortraitRegion.Ease((y-NoseTipY)/(NoseBaseY-NoseTipY));
                // The outer folds should not travel farther than the nostrils.
                // Saturate smoothly beyond the alar root before the cheek fade.
                if(ProtectLens&&Math.Abs(x)>CoreX){
                    double outside=Math.Abs(x)-CoreX;
                    x=Math.Sign(x)*(CoreX+outside/(1+outside/(.16*AlarBreadth)));
                }
                if(TeethRelief>0){
                    double u=Math.Abs(x)*InvMouthWidth,v=Math.Abs(y)*InvMouthWidth;
                    // Make room for the lateral incisors, not only the central pair.
                    // The gradual return meets the smile crease at the corners.
                    double lateral=1-PortraitRegion.Ease((u-.19)/.33);
                    double broad=1-PortraitRegion.Ease((u-.318)/.104);
                    double band=1-PortraitRegion.Ease((v-.08)/.165);
                    double small=.29+.57*lateral*band;
                    weight*=1-TeethRelief*(small+ExposedRow*(.400+.421*broad*band-small));
                }
                double transverse=TranslateX+ScaleX*x;
                if(MouthScaling&&ScaleX>0&&ScaleY!=0){
                    // The upper return is shorter on a tilted, partially
                    // visible mouth. Bound its vertical travel by the actual
                    // clearance to the nose, not by the width of the mouth.
                    double room=Math.Max(0,verticalEdge-Math.Abs(y));
                    double limit=.60*room;
                    if(travel!=0)travel*=limit/Math.Sqrt(limit*limit+travel*travel);
                }
                // A projected profile has its own short return on one
                // side. Do not add a second taper to that transition.
                if(MouthScaling&&ScaleX>0&&(ScaleY!=0||InnerEdge==0)&&Math.Abs(x)>CoreX){
                    double outer=Math.Abs(x)-CoreX;
                    transverse=ScaleX*Math.Sign(x)*(CoreX+outer/(1+outer/(.47*CoreX)));
                }
                if(AlarBreadth>0&&ScaleX>0){
                    // Saturate the wide outer cheek independently of the
                    // projected tip. Keep the central nostril map linear.
                    double edge=.49*AlarBreadth*ScaleX;
                    double outer=Math.Abs(transverse)-edge;
                    if(outer>0)transverse=Math.Sign(transverse)*(edge+outer/(1+outer/(.34*AlarBreadth*ScaleX)));
                }
                if(PerspectiveLip>PerspectiveBase){
                    // The nose projects towards the camera. Retain the spacing
                    // of the flatter mouth plane below the nasal base. Return
                    // the vertical component over a longer span to avoid a kink.
                    double drop=(y-PerspectiveBase)/(PerspectiveLip-PerspectiveBase);
                    transverse*=1-.85*PortraitRegion.Ease(drop);
                    travel*=1-.56*PortraitRegion.Ease(.65*drop);
                }
                if(ProfileShare>0){
                    // A turned tip projects forward of the alar roots. Return its displacement
                    // on the underside of the nose, blending into the cheek farther out.
                    double profileTravel=ScaleX*y;
                    if(y>0){
                        double edge=NoseBaseY+Math.Min(.42*NoseBaseY,.38*Math.Abs(x));
                        double widthReturn=PortraitRegion.Ease((edge-y)/(.70*NoseBaseY));
                        transverse*=1-ProfileShare*(1-widthReturn);
                        profileTravel*=PortraitRegion.Ease((NoseBaseY-y)/(.73*NoseBaseY));
                    }
                    travel+=ProfileShare*(profileTravel-travel);
                }
                if(x*InnerEdge>0&&x*transverse>0){
                    // Limit inverse sampling to the visible side while shrinking.
                    double room=.72*(feather-Math.Abs(x)),move=transverse*weight;
                    return (move*room/Math.Sqrt(room*room+move*move))*Across+weight*(TranslateY+travel)*Down;
                }
                return weight*(transverse*Across+(TranslateY+travel)*Down);
            }
        }
#endif
        private sealed partial class Frame
        {
            internal Point[] P;
            internal bool HasEyeGeometry { get; private set; }
            internal Vector Axis,Down;
            internal double Breadth,Height;
            internal readonly List<Warp> Warps=new List<Warp>();
            private readonly JawSide[] jaw;
#if !STABLE
            internal bool SoftChainLeft,SoftChainRight;
            // Manual landmarks only affect the matching feature. Keep P for
            // the shared roll, jaw, occlusion guards and all automatic masks.
            private readonly Point[] adjusted;
            private Point AdjustedMid(int a,int b){return new Point((adjusted[a].X+adjusted[b].X)/2,(adjusted[a].Y+adjusted[b].Y)/2);}
            private readonly JawCurve[] contour;
            private readonly JawMargin jawMargin;
            private readonly ChinShape chin;
            internal bool CentralChinOnly {get{return chin!=null&&contour==null&&jaw==null;}}
            internal bool PreserveLowDrop(PortraitAccessoryGuard guard)
            {
                // A rolled chin can overlap an earring even on a frontal
                // face. In that case use the full jewellery distance field.
                double turn=Vector.Multiply(Mid(234,454)-P[152],Axis)/Breadth;
                if(Math.Abs(turn)<.21)return Math.Abs(Axis.Y)>.23;
                chin.LimitFarSide(guard,turn);
                return false;
            }
            internal void UseBackdrop(){
                if(contour!=null)foreach(var side in contour)if(side!=null)side.FollowBackdrop();
            }
            internal void UsePhotographedJaw(){
                if(contour!=null)foreach(var side in contour)if(side!=null)side.Photographed=true;
            }
            internal void UseShadowJaw(PortraitAccessoryGuard accessory){
                if(contour!=null)for(int side=0;side<contour.Length;side++)
                    if(contour[side]!=null)contour[side].RoundExterior=accessory.HasShadowOnSide(side);
            }
#endif
            internal bool HasJaw{get{
#if !STABLE
                if(contour!=null||chin!=null)return true;
#endif
                return jaw!=null;}}
            internal bool HasFeatures{get{
#if !STABLE
                return features.Count>0;
#else
                return false;
#endif
            }}
            internal bool HasGeometry{get{return HasJaw||Warps.Count>0||HasFeatures;}}
            internal Point Mid(int a,int b){return new Point((P[a].X+P[b].X)/2,(P[a].Y+P[b].Y)/2);}
            internal void Add(Point center,double rx,double ry,double moveX,double moveY,double scaleX,double scaleY)
            {
                if(moveX==0&&moveY==0&&scaleX==0&&scaleY==0)return;
                Warps.Add(new Warp{Center=center,Rx=rx*Breadth,Ry=ry*Height,MoveX=moveX*Breadth,MoveY=moveY*Height,ScaleX=scaleX,ScaleY=scaleY});
            }
#if !STABLE
            private readonly List<FeatureWarp> features=new List<FeatureWarp>();
            internal bool HasCheekBands,CheckMouthWire;
            private double mouthLeft,mouthRight,mouthSpan;
            private Point mouthPivot;
            private Vector mouthAxis;
            internal FaceWarpGuard RestoreAccessory;
            internal void TraceMouthWire()
            {
                // Project the nearest sustained wire onto the lip axis. Its
                // smooth return avoids following tiny gaps and specular
                // reflections in the individual cheek pixels.
                var center=AdjustedMid(61,291);
                Vector axis=adjusted[291]-adjusted[61];
                double span=axis.Length;
                if(span<4)return;
                axis/=span;
                Vector down=new Vector(-axis.Y,axis.X);
                mouthAxis=axis;mouthSpan=span;mouthPivot=center;
                for(int side=0;side<2;side++){
                    int sign=side==0?-1:1;
                    var rows=new List<double>();
                    for(int j=-7;j<=7;j++)for(int i=58;i<=134;i+=2){
                        Point p=center+span*(.01*i*sign*axis+.063*j*down);
                        if(CheekWire.At((int)p.X,(int)p.Y)>.018*Breadth)continue;
                        rows.Add(.01*i);break;
                    }
                    if(rows.Count<9)continue;
                    rows.Sort();
                    double edge=Math.Max(.70,rows[rows.Count/2]-.025);
                    if(side==0)mouthLeft=edge;else mouthRight=edge;
                }
            }
            private readonly LidMargin jawEyeLeft,jawEyeRight;
            internal void GuardMirrors(BitmapSource source,CancellationToken cancel)
            {
                var rims=MirrorRims.Find(source,this,cancel);
                foreach(var warp in features)
                    if(warp.Radial||rims!=null&&rims.Opaque&&(warp.NoseMargin!=null||warp.NoseBaseY>0||warp.AlarBreadth>0)){
                        warp.Mirrors=rims;
                        warp.RestoreRim=RestoreAccessory;
                        warp.RestoreFeather=Math.Max(2,.04*Breadth);
                    }
            }
            internal PortraitAccessoryGuard CheekWire;
            private double LobeStart(int jaw)
            {
                double turn=Math.Abs(Vector.Multiply(Mid(234,454)-P[152],Axis))/Breadth;
                return P[jaw].Y-.07*PortraitRegion.Ease((turn-.13)/.28)*Breadth;
            }
            private double CheekClearance(double x,double y,double lobe,double travel)
            {
                // Jewellery hangs down the image. A ridge above the lobe
                // may be hair, so attenuate only below the attachment.
                if(CheekWire==null||y<=lobe)return 1;
                double contact=PortraitRegion.Ease((y-lobe)/(.11*Breadth));
                double free=PortraitRegion.Ease((CheekWire.At((int)x,(int)y)-.012*Breadth)/(.031*Breadth+1.7*travel));
                return 1-contact*(1-free);
            }
            internal Rect FeatureBounds=Rect.Empty;
            internal bool FeatureUsesOutline { get; private set; }
            internal bool HasCustomLipBand { get; private set; }
            private Vector alarAxis;
            private bool separateLowerNose,lensOverNose;
            internal readonly NasalMargin Nasal;
            internal bool SeparateLowerNose(bool behindLens=false)
            {
                // The error-prone, high-contrast candidates are the nostrils.
                // Leave the eye and bridge band completely under the rim guard.
                Vector toBase=Mid(98,327)-P[168];
                if(toBase.LengthSquared<16)return false;
                alarAxis=toBase/toBase.LengthSquared;
                separateLowerNose=true;
                lensOverNose=behindLens;
                return true;
            }
            internal void ProtectLowerLens()
            {
                foreach(var warp in features){
                    if(warp.AlarBreadth<=0)continue;
                    double breadth=warp.AlarBreadth;
                    // A profile may project across an eye. Keep its existing
                    // tip-centred warp rather than extrapolate a second rim.
                    if(Math.Abs(Vector.Multiply(P[1]-warp.Center,warp.Across))>.30*breadth)continue;
                    warp.ProtectLens=true;
                    warp.CoreX=.48*breadth;
                    warp.EdgeX=1.18*breadth;
                    warp.CoreY=.055*breadth;
                    // Keep the lower fade clear of the smile corners. Otherwise
                    // an isolated nose edit also narrows a short upper lip.
                    double corners=Math.Min(Vector.Multiply(P[61]-warp.Center,warp.Down),
                        Vector.Multiply(P[291]-warp.Center,warp.Down));
                    warp.CheekReturn=Math.Max(warp.EdgeY,Math.Min(.68*breadth,1.1*corners));
                    FeatureBounds.Union(warp.Bounds);
                }
            }
            private void Feature(FeatureWarp warp)
            {
                if(warp.EdgeX<=warp.CoreX||warp.EdgeY<=warp.CoreY)return;
                // Mouth-width and mouth-size compression share this pivot.
                // Preserve central incisor spacing on a broad, open smile,
                // returning motion smoothly toward the lips and corners.
                if(warp.MouthScaling){
                    double span=(P[291]-P[61]).Length;
                    double gap=Math.Abs(Vector.Multiply(P[14]-P[13],warp.Down));
                    if(span>1&&gap>.10*span)
                        warp.Alar=new AlarMargin(P[98],P[327],span,Math.Min(6.5,.16*span),PortraitRegion.Ease((gap/span-.10)/.042));
                    if(warp.ScaleX>0&&span>1&&gap>.12*span){
                        warp.TeethRelief=PortraitRegion.Ease((gap/span-.12)/.10);
                        warp.InvMouthWidth=1/span;
                        warp.ExposedRow=PortraitRegion.Ease((gap/span-.22)/.06);
                    }
                }
                if(warp.MouthScaling||activeRegion==8)
                    CheckMouthWire|=Math.Abs(Vector.Multiply(Mid(234,454)-P[152],Axis))>.20*Breadth||
                        warp.MouthScaling&&warp.ScaleY!=0&&Math.Abs(Axis.Y)>.22;
                warp.Region=activeRegion;
                features.Add(warp);FeatureBounds.Union(warp.Bounds);
                FeatureUsesOutline|=warp.RespectOutline;
                HasCustomLipBand|=warp.UpperLip!=null;
            }
            private static double InverseScale(double amount,double maximum)
            {
                return 1/(1+amount*maximum)-1;
            }
            private static double EyeScale(double size,double dimension)
            {
                // Dedicated dimensions add to general size with a soft limit when both point the same way.
                return .23*(size+dimension)-.14*(Math.Sign(size)==Math.Sign(dimension)?size*Math.Abs(dimension):0);
            }
            private static double CombineEye(double both,double individual)
            {
                // Opposite adjustments cancel. Same-direction sliders share the original safe range.
                return both+individual-(both*individual>0?both*Math.Abs(individual):0);
            }
            private static double LipScale(double overall,double layer,double expansion)
            {
                double baseChange=.265*overall,layerChange=(layer<0?.26:expansion)*layer;
                if(baseChange*layerChange<=0)return baseChange+layerChange;
                // Let the layer add less as the combined control approaches the safe deformation range.
                double limit=overall<0?.295:.48;
                return baseChange+layerChange-baseChange*Math.Abs(layerChange)/limit;
            }
            // In profile, projected lips or nostrils can sit beyond the fitted
            // face oval. It is unsafe to mask a feature with its own silhouette
            // when that silhouette doesn't even enclose the control points.
            private static PortraitRegion FeatureCheek(FaceMesh mesh,params int[] anchors)
            {
                if(mesh.VerifiedParts)return mesh.Regions.Value.InnerCheek;
                if(mesh.EyeBits==255)return null;
                PortraitRegion margin=mesh.Regions.Value.FeatureMargin.Value;
                foreach(int i in anchors){
                    var p=mesh.Points[i];
                    if(margin.At(p.X,p.Y)<.99)return null;
                }
                return margin;
            }

            private bool EyeChanged(int side)
            {
                return adjusted!=P&&(side==0
                    ? adjusted[33]!=P[33]||adjusted[133]!=P[133]||adjusted[468]!=P[468]
                    : adjusted[263]!=P[263]||adjusted[362]!=P[362]||adjusted[473]!=P[473]);
            }
            private void EyeFeatures(int side,FeatureWarp[] current,FeatureWarp[] original)
            {
                if(current==null&&original==null)return;
                var margin=original==null?null:new EyeMargin(P,Axis,Down,side);
                for(int i=0;i<(current??original).Length;i++){
                    FeatureWarp revised=current==null?null:current[i],prior=original==null?null:original[i];
                    var warp=revised??prior;
                    if(warp==null)continue;
                    if(margin!=null){
                        warp.EyeBoundary=margin;warp.PriorEye=prior;warp.OnlyPrior=revised==null;
                        if(prior!=null)FeatureBounds.Union(prior.Bounds);
                    }
                    Feature(warp);
                }
            }
            private FeatureWarp[] EyeTransforms(double[] v,FaceMesh mesh,int imageWidth,int imageHeight,int side,
                int imageLeft,double natural,double spacing,Point[] position)
            {
                if(!mesh.EyeVisible(side))return null;
                int offset=side==imageLeft?24:27;
                double size=CombineEye(v[14],v[offset]),width=CombineEye(v[19],v[offset+1]),height=CombineEye(v[20],v[offset+2]);
                double iris=PortraitDetailControls.Amount(v,side==imageLeft?"left_iris_size":"right_iris_size");
                if(size==0&&width==0&&height==0&&v[15]==0&&natural==0&&iris==0)return null;
                HasEyeGeometry=true;
                var result=new FeatureWarp[3];
                Point pupil=position[side==0?468:473];
                int outer=side==0?33:263,corner=side==0?133:362;
                Vector along=position[corner]-position[outer],eyeAxis=Axis,eyeDown=Down;
                double eye=along.Length;
                if((position[corner]!=P[corner]||position[outer]!=P[outer])&&eye>1){
                    Vector detected=P[corner]-P[outer];
                    if(detected.Length>1){
                        detected.Normalize();along.Normalize();
                        double cos=Vector.Multiply(detected,along),sin=Vector.CrossProduct(detected,along);
                        eyeAxis=new Vector(cos*Axis.X-sin*Axis.Y,sin*Axis.X+cos*Axis.Y);
                        eyeDown=new Vector(cos*Down.X-sin*Down.Y,sin*Down.X+cos*Down.Y);
                    }
                }
                double lid=(P[side==0?159:386]-P[side==0?145:374]).Length;
                double rise=Math.Max(.24*eye,lid);
                double inner=mesh.VerifiedParts?(side==0?1:-1)*Math.Min(.70*eye,.54*spacing):0;
                // Strong simultaneous enlargement, spacing and iris edits act on
                // the same eyelid. Share the excess travel progressively while
                // retaining the exact single-slider and ordinary combined maps.
                double resize=Math.Abs(width)+Math.Abs(height)+Math.Abs(size)+Math.Abs(natural);
                double both=PortraitRegion.Ease(Math.Min(Math.Abs(width),Math.Abs(height))/.27);
                double load=resize+Math.Abs(iris)+Math.Abs(v[15]);
                double shared=both*PortraitRegion.Ease(Math.Abs(iris)/.22);
                double excess=Math.Max(0,load-1.18);
                double coupling=shared*PortraitRegion.Ease(excess/.54);
                // A saturating travel curve remains monotone as the four
                // sliders rise together, including the transition at 1.18.
                double ratio=1-shared*excess*excess/(Math.Max(1,load)*(1.16+excess));
                width*=ratio;height*=ratio;iris*=ratio;
                double shift=(side==0?-1:1)*Math.Min(.067*spacing,.18*eye)*v[15]*ratio;
                double isolation=1-PortraitRegion.Ease((resize+Math.Abs(iris))/.34);
                double protection=Math.Max(coupling,shift!=0?isolation:0);
                if(shift!=0&&mesh.EyeBits!=255){
                    // A nasal root is shared by both eye edits. End each map
                    // before it reaches the bridge, including joint resizing.
                    double sign=side==0?1:-1;
                    double room=sign*Vector.Multiply(P[168]-pupil,Axis)-.115*eye;
                    if(room>.32*eye){
                        inner=sign*Math.Min(room,inner==0?1.12*eye:Math.Abs(inner));
                        if(shift*sign>0)shift=sign*Math.Min(Math.Abs(shift),.17*Math.Abs(inner));
                    }
                }
                // Translate before resizing. Keeping these inverse maps separate also preserves
                // orientation when an eye is both moved and shrunk at full strength.
                if(shift!=0)result[0]=new FeatureWarp{Center=pupil+shift*Axis,Across=Axis,Down=Down,
                    CoreX=.52*eye,EdgeX=1.07*eye,CoreY=.50*rise,EdgeY=1.52*rise,TranslateX=-shift,InnerEdge=inner==0?0:inner-shift};
                if(iris!=0&&(side==0?mesh.LeftOpen:mesh.RightOpen)){
                    int center=side==0?468:473;
                    double radius=Math.Min(.34*eye,.25*((P[center+1]-P[center+3]).Length+(P[center+2]-P[center+4]).Length));
                    if(radius>=1){
                        double scale=InverseScale(iris,.26);
                        result[1]=new FeatureWarp{Center=pupil,Across=Axis,Down=Down,CoreX=1.02*radius,CoreY=1.02*radius,
                            EdgeX=1.75*radius,EdgeY=1.75*radius,ScaleX=scale,ScaleY=scale,
                            Aperture=side==0?mesh.Regions.Value.LeftEye:mesh.Regions.Value.RightEye,ImageX=1d/imageWidth,ImageY=1d/imageHeight};
                    }
                }
                if(size!=0||width!=0||height!=0||natural!=0)result[2]=new FeatureWarp{Center=pupil,Across=eyeAxis,Down=eyeDown,
                    CoreX=.48*eye,EdgeX=1.12*eye,CoreY=.50*rise,EdgeY=1.52*rise,InnerEdge=inner,
                    EyeContraction=size<=0&&natural<=0&&width<=0&&height<=0,
                    ScaleX=InverseScale(EyeScale(CombineEye(size,natural),width),1),
                    ScaleY=InverseScale(EyeScale(CombineEye(size*.85,natural*.714),height),1)};
                // The additional shoulder should not switch on abruptly
                // when another adjustment crosses zero. Fade it into the
                // existing joint transform and leave an isolated lift intact.
                if(height>0&&result[2]!=null){
                    double joint=Math.Abs(size)+Math.Abs(width)+Math.Abs(natural)+Math.Abs(iris)+Math.Abs(v[15]);
                    double amount=(1-PortraitRegion.Ease(joint/.28))*PortraitRegion.Ease(height/(height+joint));
                    if(amount>0)result[2].HeightSocket=new BrowLidBoundary(this,side,false,amount,true);
                }
                if(protection>0){
                    var boundary=new BrowLidBoundary(this,side,false,protection);
                    foreach(var map in result)if(map!=null)map.EyeSocket=boundary;
                }
                return result;
            }
            private void BuildFeatures(double[] v,FaceMesh mesh,int imageWidth,int imageHeight)
            {
                double spacing=(P[473]-P[468]).Length;
                int imageLeft=P[468].X<=P[473].X?0:1;
                double natural=PortraitDetailControls.Amount(v,"eye_size_natural");
                for(int side=0;side<2;side++){
                    var eye=EyeTransforms(v,mesh,imageWidth,imageHeight,side,imageLeft,natural,spacing,adjusted);
                    var prior=eye!=null&&EyeChanged(side)?EyeTransforms(v,mesh,imageWidth,imageHeight,side,imageLeft,natural,spacing,P):null;
                    activeRegion=1<<side;
                    EyeFeatures(side,eye,prior);
                }
                activeRegion=4;
                if(v[16]!=0){
                    Point bridge=Mid(196,419);
                    Vector ridge=Mid(3,248)-Mid(122,351);
                    double run=Vector.Multiply(ridge,Down);
                    double span=(P[196]-P[419]).Length,reach=Math.Abs(Vector.Multiply(P[4]-P[168],Down));
                    Feature(new FeatureWarp{Center=bridge,Across=Axis,Down=Down,Shear=run>1?Math.Max(-1.5,Math.Min(1.5,Vector.Multiply(ridge,Axis)/run)):0,
                        CoreX=.54*span,EdgeX=1.60*span,CoreY=.13*reach,EdgeY=.40*reach,ScaleX=InverseScale(v[16],.30),NoseMargin=Nasal});
                }
                if(v[17]!=0){
                    Vector across=adjusted[327]-adjusted[98];double span=across.Length;
                    if(span>1){
                        across.Normalize();Vector down=new Vector(-across.Y,across.X);
                        if(Vector.Multiply(down,P[152]-P[10])<0)down=-down;
                        // The 98/327 pair lies below the visible alar crease. In a turned face the
                        // crease can also project far to one side of the tip. Give the crease and
                        // nostrils the same local scale, with the tip as their lateral pivot.
                        Point baseCenter=AdjustedMid(98,327),crease=Mid(129,358);
                        Point center=baseCenter+.55*(crease-baseCenter);
                        double breadth=Math.Max(span,Math.Abs(Vector.Multiply(P[358]-P[129],across)));
                        double upper=Math.Abs(Vector.Multiply(Mid(196,419)-center,down));
                        double lower=Math.Abs(Vector.Multiply(P[0]-center,down));
                        double inverse=InverseScale(v[17],.24);
                        double corner=Math.Min(Vector.Multiply(P[61]-center,down),Vector.Multiply(P[291]-center,down));
                        double floor=Math.Min(.72*breadth,.93*corner);
                        bool smile=mesh.EyeBits!=255&&floor>1.18*lower;
                        Feature(new FeatureWarp{Center=center,Across=across,Down=down,
                            Cheek=FeatureCheek(mesh,98,327,1,129,358),
                            ImageX=1d/imageWidth,ImageY=1d/imageHeight,
                            LeftLid=mesh.EyeBits!=255?new LidMargin(P[33],P[133]):null,
                            RightLid=mesh.EyeBits!=255?new LidMargin(P[263],P[362]):null,
                            AlarBreadth=breadth,CheekReturn=smile?floor:0,
                            CoreX=(smile?.48:.64)*breadth,EdgeX=(smile?1.29:1.55)*breadth,CoreY=.28*breadth,
                            EdgeY=Math.Min(.90*breadth,.96*lower),UpperEdge=Math.Min(.98*breadth,.96*upper),
                            ScaleX=inverse,TranslateX=-inverse*Vector.Multiply(P[1]-center,across)});
                    }
                }
                activeRegion=8;
                if(v[18]!=0||v[21]!=0||v[22]!=0||v[23]!=0){
                    Vector across=adjusted[291]-adjusted[61];double span=across.Length;
                    if(span<=1)return;
                    across.Normalize();Vector down=new Vector(-across.Y,across.X);
                    if(Vector.Multiply(down,P[17]-P[0])<0)down=-down;
                    Point center=Mid(13,14);
                    Vector left=adjusted[61]-center,right=adjusted[291]-center;
                    double thickness=Math.Abs(Vector.Multiply(P[17]-P[0],down));
                    double halfGap=Math.Abs(Vector.Multiply(P[14]-P[13],down))*.5;
                    double leftSlope=Vector.Multiply(left,down)/Math.Min(-1,Vector.Multiply(left,across));
                    double rightSlope=Vector.Multiply(right,down)/Math.Max(1,Vector.Multiply(right,across));
                    Func<int,double> fromSeam=i=>{
                        Vector offset=P[i]-center;double x=Vector.Multiply(offset,across);
                        return Vector.Multiply(offset,down)-x*(x<0?leftSlope:rightSlope);
                    };
                    double upper=Math.Max(1,-Math.Max(fromSeam(2),Math.Max(fromSeam(98),fromSeam(327))));
                    if(v[21]!=0){
                        // Center horizontal scaling on the two actual corners, including foreshortened mouths.
                        Point middle=AdjustedMid(61,291);
                        double clearance=Math.Max(1,-Vector.Multiply(P[2]-middle,down));
                        // In profile the projected seam may sit beside the
                        // far corner. Bias the width pivot towards the seam.
                        double projection=Vector.Multiply(center-middle,across);
                        double profile=mesh.EyeBits==255||mesh.VerifiedParts?0:
                            PortraitRegion.Ease((Math.Abs(projection)/span-.14)/.18);
                        bool broadSmile=!mesh.VerifiedParts&&mesh.EyeBits!=255&&mesh.UnobstructedEyes&&thickness>.34*span;
                        double noseHalf=Math.Max(Math.Abs(Vector.Multiply(P[98]-middle,across)),
                            Math.Abs(Vector.Multiply(P[327]-middle,across)));
                        Feature(new FeatureWarp{Center=middle,Across=across,Down=down,
                            MouthScaling=true,CoreX=.52*span,EdgeX=(1.25+.15*profile)*span,CoreY=.36*thickness,EdgeY=mesh.VerifiedParts?Math.Max(1.35*thickness,.54*span):1.35*thickness,
                            // The cheek between a lip corner and the silhouette
                            // is the only reliable donor on a turned head.
                            Cheek=FeatureCheek(mesh,61,291,78,308,0,17),
                            ImageX=1d/imageWidth,ImageY=1d/imageHeight,
                            BlendMouthCorners=mesh.VerifiedParts||broadSmile,
                            AlarClearance=broadSmile?1.10*noseHalf:0,
                            LeftLid=broadSmile?new LidMargin(P[33],P[133]):null,
                            RightLid=broadSmile?new LidMargin(P[263],P[362]):null,
                            // A mouth-only grant may border an occluding hand.
                            ClearUpperCheek=mesh.VerifiedParts?(mesh.EyeBits&32)!=0:broadSmile,
                            UpperEdge=Math.Min(1.35*thickness,.91*clearance),ScaleX=InverseScale(v[21],.23),
                            InnerEdge=profile>0?Math.Sign(projection)*(1.25-.55*profile)*span:0,
                            TranslateX=-.80*profile*projection*InverseScale(v[21],.23)});
                    }
                    if(v[18]==0&&v[22]==0&&v[23]==0)return;
                    double upperScale=InverseScale(LipScale(v[18],v[22],.34),1);
                    double lowerScale=InverseScale(LipScale(v[18],v[23],.43),1);
                    if(v[22]>0){
                        double baseChange=LipScale(v[18],0,.34);
                        double extra=LipScale(v[18],v[22],.34)-baseChange;
                        var band=new UpperLipBand(P,center,across,down,span,halfGap,upper,extra/(1+baseChange),v);
                        if(band.Valid&&band.Share>0){
                            Feature(new FeatureWarp{Center=center,Across=across,Down=down,EdgeX=span,EdgeY=upper+thickness,UpperLip=band});
                            upperScale=InverseScale(baseChange+extra*(1-band.Share),1);
                        }
                    }
                    // Follow the curved mouth seam independently on each side of the central opening.
                    // The opening and corners stay anchored while the colored lip expands on either side.
                    if(lowerScale!=0||upperScale!=0)Feature(new FeatureWarp{Center=center,Across=across,Down=down,CoreX=.29*span,EdgeX=.95*span,
                        CoreY=.48*thickness,EdgeY=Math.Min(1.45*thickness,Math.Max(1,.97*fromSeam(152))),
                        UpperEdge=Math.Min(1.45*thickness,.96*upper),MouthHalfGap=halfGap,
                        SeamLeft=leftSlope,SeamRight=rightSlope,ScaleY=lowerScale,UpperScaleDelta=upperScale-lowerScale});
                }
            }
#endif
            internal Frame(FaceMesh mesh,int width,int height,double[] v):this(mesh,width,height,v,null){}
            internal Frame(FaceMesh mesh,int width,int height,double[] v,FaceMesh detector)
            {
                P=mesh.Points.Select(p=>new Point(p.X*width,p.Y*height)).ToArray();
                Axis=P[263]-P[33];Axis.Normalize();
                Down=new Vector(-Axis.Y,Axis.X);
                if(Vector.Multiply(Down,P[152]-P[10])<0)Down=-Down;
                Breadth=(P[454]-P[234]).Length;Height=(P[152]-P[10]).Length;
#if !STABLE
                if(mesh.EyeBits!=255&&(v[16]!=0||PortraitDetailControls.Amount(v,"nose_tip")!=0||
                    PortraitDetailControls.Amount(v,"nose_tip_width")!=0||PortraitDetailControls.Amount(v,"nose_length")!=0))
                    Nasal=new NasalMargin(this);
                adjusted=P;
                if(mesh.Corrections!=null){
                    adjusted=(Point[])P.Clone();
                    foreach(var item in mesh.Corrections)
                        adjusted[item.Key]=new Point(item.Value.X*width,item.Value.Y*height);
                }
                // Landmark edits retain detector masks. Reuse those immutable
                // regions with the current local pivots during a preview.
                BuildFeatures(v,detector??mesh,width,height);
                activeRegion=0;
                BuildDetails(v,mesh);
                if(mesh.EyeBits!=255&&(v[11]!=0||v[12]!=0))chin=new ChinShape(this,v[12],v[11]);
                double profileJaw=PortraitDetailControls.Amount(v,"jaw_profile");
                if(mesh.EyeBits!=255&&(profileJaw>0||v[10]>0||v.Length>33&&v[33]>0)){
                    jawMargin=new JawMargin(this);
                    jawEyeLeft=new LidMargin(P[33],P[133]);
                    jawEyeRight=new LidMargin(P[263],P[362]);
                    double neck=v.Length>33?v[33]:0,protect=v.Length>34?v[34]:0;
                    contour=new[]{mesh.CroppedJawSide==0?null:new JawCurve(this,0,Math.Max(0,v[10]),neck,mesh.CroppedCheek,protect,profileJaw),
                        mesh.CroppedJawSide==1?null:new JawCurve(this,1,Math.Max(0,v[10]),neck,mesh.CroppedCheek,protect,profileJaw)};
                }else if(v[10]>0)jaw=new[]{new JawSide(this,0,v[10]),new JawSide(this,1,v[10])};
#endif
                for(int side=0;side<2;side++){
                    int sign=side==0?-1:1;
                    Add(P[side==0?93:323],.32,.28,sign*.054*v[9],0,0,0);
#if !STABLE
                    if(v[9]!=0&&mesh.EyeBits!=255){
                        var slim=Warps[Warps.Count-1];
                        slim.Eye=new LidMargin(P[33],P[133]);
                        slim.OppositeEye=new LidMargin(P[263],P[362]);
                        slim.LowerAnchor=new JawMargin(this);
                        slim.LobeY=LobeStart(side==0?132:361);
                        HasCheekBands=true;
                    }
#endif
                    if(side!=mesh.CroppedJawSide&&(!HasJaw||v[10]<0))Add(P[side==0?172:397],.28,.23,sign*.052*v[10],-.009*v[10],0,0);
                    if(mesh.EyeBits==255)Add(P[side==0?149:378],.20,.16,-sign*.042*v[12],0,0,0);
#if STABLE
                    else Add(P[side==0?150:379],.22,.155,-sign*.062*v[12],0,0,0);
#endif
#if STABLE
                    Point eye=side==0?Mid(33,133):Mid(263,362);
                    Add(eye,.24,.14,-sign*.028*v[15],0,-.22*v[14],-.20*v[14]);
                    Add(P[side==0?98:327],.16,.12,-sign*.025*v[17],0,0,0);
#endif
                }
#if !STABLE
                if(chin==null)
#endif
                    Add(P[152],.31,.20,0,-.046*v[11],0,0);
#if !STABLE
                if(v[13]!=0&&mesh.EyeBits!=255){
                    // The generic face mask fades across the upper forehead.
                    // Carry the hairline with a smooth compact map, keeping the
                    // brow envelope fixed even on a rolled or short forehead.
                    double floor=Double.PositiveInfinity;
                    foreach(int k in new[]{70,63,105,66,107,300,293,334,296,336})
                        floor=Math.Min(floor,Vector.Multiply(P[k]-P[10],Down));
                    double extent=Math.Min(.21*Height,floor-.023*Breadth);
                    if(extent>2){
                        double core=.09*extent;
                        double top=Math.Min(.165*Height,.22*Breadth);
                        double amount=Math.Min(.041*Height,.40*Math.Min(extent-core,top-core));
                        if(amount>0)Feature(new FeatureWarp{Center=P[10],Across=Axis,Down=Down,
                            CoreX=.045*Breadth,EdgeX=.385*Breadth,CoreY=core,EdgeY=extent,UpperEdge=top,
                            TranslateY=amount*v[13],Forehead=true});
                    }
                }else
#endif
                    Add(Mid(10,151),.43,.23,0,.041*v[13],0,0);
#if STABLE
                Add(Mid(168,4),.16,.22,0,0,-.29*v[16],0);
                Add(Mid(13,14),.30,.13,0,0,0,-.25*v[18]);
#endif
            }
            internal double Offset(double x,double y,double guard,out double dx,out double dy,FaceWarpGuard separateContour=null,FaceWarpGuard separateFeatures=null)
            {
                double hx=0,vy=0,contraction2=0;
                foreach(var w in Warps){
                    double px=x-w.Center.X,py=y-w.Center.Y,localX=px*Axis.X+py*Axis.Y,localY=px*Down.X+py*Down.Y;
                    double a=localX/w.Rx,b=localY/w.Ry,r2=a*a+b*b;
                    if(r2>=1)continue;
                    double weight=(1-r2)*(1-r2);
#if !STABLE
                    if(w.Eye!=null){
                        // The far cheek can project across the visible eye and
                        // mouth. Constrain each width map before composing edits.
                        var p=new Point(x,y);
                        weight*=w.Eye.Weight(p)*w.OppositeEye.Weight(p)*w.LowerAnchor.Weight(p);
                        weight*=CheekClearance(x,y,w.LobeY,Math.Abs(w.MoveX));
                        if(CheekWire!=null&&CheekWire.HasBackdropLine)
                            weight*=CheekWire.CheekLineWeight(x,y,Math.Abs(w.MoveX));
                    }
#endif
                    hx+=weight*(w.MoveX+w.ScaleX*localX);vy+=weight*(w.MoveY+w.ScaleY*localY);
                }
                double jx=0;
                if(jaw!=null){
                    Vector d=new Point(x,y)-P[152];
                    double localX=Vector.Multiply(d,Axis),localY=Vector.Multiply(d,Down);
                    jx=jaw[localX<0?0:1].Offset(localX,localY);
                }
                dx=hx*Axis.X+vy*Down.X;dy=hx*Axis.Y+vy*Down.Y;
                double cap=.073*Math.Max(Breadth,Height),dist=dx*dx+dy*dy;
                if(dist>cap*cap){double t=cap/Math.Sqrt(dist);dx*=t;dy*=t;}
                dx=guard*dx+jx*Axis.X;dy=guard*dy+jx*Axis.Y;
#if !STABLE
                if(contour!=null){
                    var p=new Point(x,y);
                    // The midline and central lips stay anchored. At a grazing angle only
                    // the nearest visible curve contributes to a pixel.
                    Vector a=contour[0]==null?new Vector():contour[0].Offset(p),b=contour[1]==null?new Vector():contour[1].Offset(p);
                    Vector c=a.LengthSquared>b.LengthSquared?a:b;
                    if(c.X!=0 || c.Y!=0){
                        double anchor=jawMargin.Weight(p)*jawEyeLeft.Weight(p)*jawEyeRight.Weight(p);
                        // A highlight following a metal chain can have a steep
                        // vertical gradient. Move skin across the head
                        // here to avoid importing a different row of highlights.
                        if(a.LengthSquared>b.LengthSquared?SoftChainLeft:SoftChainRight)
                            c=Vector.Multiply(c,Axis)*Axis;
                        dx+=anchor*c.X;dy+=anchor*c.Y;
                    }
                }
                if(chin!=null){
                    Vector d=chin.Offset(new Point(x+dx,y+dy));
                    dx+=d.X;dy+=d.Y;
                }
                // Compose feature maps, including on a profile where projected eyes, nose and lips
                // can extend beyond the ear-to-chin oval. Each map already has compact support.
                if(separateContour!=null)separateContour.Limit((int)x,(int)y,ref dx,ref dy);
                double baseX=dx,baseY=dy;
                foreach(var feature in features){
                    var sample=new Point(x+dx,y+dy);
                    Vector change=feature.EyeBoundary==null?feature.Offset(sample):feature.CorrectedEyeOffset(sample,x,y);
                    if(feature.EyeContraction)contraction2+=change.LengthSquared;
                    if(feature.RespectOutline)change*=guard;
                    if(feature.CheekMargin!=null&&change.LengthSquared>0)
                        change*=CheekClearance(x,y,feature.LobeY,Math.Max(Math.Abs(feature.TranslateX),Math.Abs(feature.TranslateY)));
                    if((feature.MouthScaling||feature.Region==8)&&mouthSpan>0&&change.LengthSquared>0){
                        // On a profile an earring can run between lip and ear.
                        // Keep the photographed lip corners mobile, then stop
                        // the support before the donor reaches a hanging wire.
                        var d=new Point(x,y)-mouthPivot;
                        double u=Vector.Multiply(d,mouthAxis)/(.52*mouthSpan);
                        double v=Vector.CrossProduct(mouthAxis,d)/(.35*mouthSpan);
                        double lipRoom=mouthSpan*(.80-Math.Sqrt(.2704*u*u+.205*v*v));
                        double weight=1;
                        double edge=u<0?mouthLeft:mouthRight;
                        if(edge>0){
                            // Limit the travel according to the room on the
                            // cheek. The derivative of this smooth limiter
                            // remains below .40 even at the rigid boundary.
                            double room=Math.Max(0,edge-.52*Math.Abs(u))*(.39*mouthSpan);
                            weight=room/Math.Sqrt(room*room+change.LengthSquared);
                        }
                        // Combine clearances before computing the motion.
                        // Blending a large displacement through a short
                        // contact ramp can reverse the local sampling order.
                        double distance=CheekWire.At((int)x,(int)y)-.024*Breadth;
                        double clearance=Math.Max(0,Math.Max(distance,lipRoom));
                        double free=.46*clearance;
                        weight=Math.Min(weight,free/Math.Sqrt(free*free+change.LengthSquared));
                        if(RestoreAccessory!=null&&weight<1)
                            weight+=(1-weight)*RestoreAccessory.BrushCoverage((int)x,(int)y,Math.Max(2,.04*Breadth));
                        // A downturned smile can put the edge of the
                        // support on the photographed chin tip. Ease back
                        // to the tip without changing other chin controls.
                        if(feature.MouthScaling&&feature.ScaleY!=0){
                            double tip=(new Point(x,y)-P[152]).Length;
                            weight*=PortraitRegion.Ease((tip-.018*Breadth)/(.16*Breadth));
                        }
                        change*=weight;
                    }
                    if(separateLowerNose&&(feature.AlarBreadth>0||feature.NoseBaseY>0)&&
                        (change.X!=0||change.Y!=0)){
                        double t=Vector.Multiply(new Point(x,y)-P[168],alarAxis);
                        double share=PortraitRegion.Ease((t-.56)/.27);
                        if(lensOverNose){
                            // A validated lower rim overlaps the upper nose. The
                            // width map already protects it. Fade whole-nose
                            // motion into the exposed tip below the lens.
                            if(feature.NoseBaseY>0){
                                change*=PortraitRegion.Ease((t-.74)/.25);
                                share=1;
                            }else share=feature.ProtectLens?1:0;
                        }
                        baseX+=share*change.X;baseY+=share*change.Y;
                    }
                    dx+=change.X;dy+=change.Y;
                }
                if(separateFeatures!=null){
                    double fx=dx-baseX,fy=dy-baseY;
                    if(!separateLowerNose||fx!=0||fy!=0)
                        separateFeatures.Limit((int)x,(int)y,ref fx,ref fy);
                    dx=baseX+fx;dy=baseY+fy;
                }
#endif
                if(HasJaw||HasFeatures){
                    dist=dx*dx+dy*dy;
                    if(dist>cap*cap){double t=cap/Math.Sqrt(dist);dx*=t;dy*=t;}
                }
                return contraction2;
            }
            internal double UnderEye(double x,double y,int eye)
            {
                Point a=P[eye==0?33:263],b=P[eye==0?133:362],lid=P[eye==0?145:374];
                double span=(a-b).Length;
                Point center=lid+.20*span*Down;
                Vector delta=new Point(x,y)-center;
                double u=Vector.Multiply(delta,Axis)/(.64*span),v=Vector.Multiply(delta,Down)/(.33*span);
                return PortraitRegion.Ease(1-u*u-v*v);
            }
        }
        private sealed class Strip
        {
            internal int X,Y,Width,Height;
            internal ushort[] Data;
            internal double Value(double x,double y,int channel)
            {
                x=Math.Max(0,Math.Min(Width-1,x-X));y=Math.Max(0,Math.Min(Height-1,y-Y));
                int ix=(int)x,iy=(int)y,ix1=Math.Min(ix+1,Width-1),iy1=Math.Min(iy+1,Height-1);
                double a=x-ix,b=y-iy;
                int top=iy*Width*4+channel,bottom=iy1*Width*4+channel;
                return ((Data[top+ix*4]*(1-a)+Data[top+ix1*4]*a)*(1-b)+(Data[bottom+ix*4]*(1-a)+Data[bottom+ix1*4]*a)*b)/65535;
            }
            internal double Lum(double x,double y){return .299*Value(x,y,0)+.587*Value(x,y,1)+.114*Value(x,y,2);}
            internal double ShadeMean(double x,double y,double d)
            {
                return (.4*Lum(x,y)+.15*(Lum(x-d,y)+Lum(x+d,y)+Lum(x,y-d)+Lum(x,y+d)));
            }
            internal double Color(double x,double y,int channel,double alpha)
            {
                if(alpha>=1 || (x==Math.Truncate(x)&&y==Math.Truncate(y)))return Value(x,y,channel);
                if(alpha<=0)return 0;
                x=Math.Max(0,Math.Min(Width-1,x-X));y=Math.Max(0,Math.Min(Height-1,y-Y));
                int ix=(int)x,iy=(int)y,ix1=Math.Min(ix+1,Width-1),iy1=Math.Min(iy+1,Height-1);
                double a=x-ix,b=y-iy;
                int tl=(iy*Width+ix)*4,tr=(iy*Width+ix1)*4,bl=(iy1*Width+ix)*4,br=(iy1*Width+ix1)*4;
                double top=Data[tl+channel]*(double)Data[tl+3]*(1-a)+Data[tr+channel]*(double)Data[tr+3]*a;
                double bottom=Data[bl+channel]*(double)Data[bl+3]*(1-a)+Data[br+channel]*(double)Data[br+3]*a;
                return (top*(1-b)+bottom*b)/(65535d*65535*alpha);
            }
            internal double Neighbors(double x,double y,int radius,double lum)
            {
                double sum=0,weights=0;
                for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++){
                    double l=Lum(x+i*radius,y+j*radius);
                    double w=PortraitRegion.Ease(1-Math.Abs(l-lum)/.13)*(i!=0&&j!=0?.6:1)*Value(x+i*radius,y+j*radius,3);
                    sum+=l*w;weights+=w;
                }
                return sum/Math.Max(.001,weights);
            }
            private static double Cubic(double p0,double p1,double p2,double p3,double t)
            {
                return p1+.5*t*((p2-p0)+t*((2*p0-5*p1+4*p2-p3)+t*(3*p1-3*p2+p3-p0)));
            }
            private double PixelLuma(int at)
            {
                return (.299*Data[at]+.587*Data[at+1]+.114*Data[at+2])/65535;
            }
            // Separate the original sensor grain from its local colour. The
            // source and donor must both be opaque, similarly shaded hair.
            private bool GrainMean(int x,int y,int reach,out double r,out double g,out double b)
            {
                r=g=b=0;
                x-=X;y-=Y;
                if(x<2*reach||x>=Width-2*reach||y<2*reach||y>=Height-2*reach)return false;
                for(int j=-2;j<=2;j++){
                    int at=((y+j*reach)*Width+x-2*reach)*4,wy=3-Math.Abs(j);
                    for(int i=-2;i<=2;i++,at+=4*reach){
                        if(Data[at+3]!=65535)return false;
                        int w=wy*(3-Math.Abs(i));
                        r+=w*Data[at];g+=w*Data[at+1];b+=w*Data[at+2];
                    }
                }
                double scale=1/(81d*65535);r*=scale;g*=scale;b*=scale;return true;
            }
            internal void RestoreShadowGrain(double sx,double sy,int tx,int ty,int reach,double weight,
                ref double r,ref double g,ref double b)
            {
                double sr,sg,sb,dr,dg,db;
                if(!GrainMean((int)Math.Round(sx),(int)Math.Round(sy),reach,out sr,out sg,out sb)||
                   !GrainMean(tx,ty,reach,out dr,out dg,out db))return;
                double source=(sr+sg+sb)/3,donor=(dr+dg+db)/3;
                weight*=PortraitRegion.Ease((.39-Math.Max(source,donor))/.14)*
                        PortraitRegion.Ease((.20-Math.Abs(source-donor))/.12);
                if(weight<=0)return;
                int at=((ty-Y)*Width+tx-X)*4;
                r+=weight*(sr+Data[at]/65535d-dr-r);
                g+=weight*(sg+Data[at+1]/65535d-dg-g);
                b+=weight*(sb+Data[at+2]/65535d-db-b);
            }
            internal void PreserveJawTexture(double x,double y,double weight,ref double r,ref double g,ref double b)
            {
                x-=X;y-=Y;int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y);
                if(ix<1||iy<1||ix+2>=Width||iy+2>=Height)return;
                double u=x-ix,v=y-iy;
                double nearMin=1,nearMax=0,row0=0,row1=0,row2=0,row3=0;
                for(int row=0;row<4;row++){
                    int at=((iy-1+row)*Width+ix-1)*4;
                    if(Data[at+3]!=65535||Data[at+7]!=65535||Data[at+11]!=65535||Data[at+15]!=65535)return;
                    double left=PixelLuma(at+4),right=PixelLuma(at+8);
                    double value=Cubic(PixelLuma(at),left,right,PixelLuma(at+12),u);
                    row0=row1;row1=row2;row2=row3;row3=value;
                    if(row==1||row==2){
                        nearMin=Math.Min(nearMin,Math.Min(left,right));nearMax=Math.Max(nearMax,Math.Max(left,right));
                    }
                }
                // Bound the reconstructed luminance by the source cell. Leave
                // both colour differences and any transparent footprint alone.
                double lum=Math.Max(nearMin,Math.Min(nearMax,Cubic(row0,row1,row2,row3,v)));
                double delta=weight*(lum-(.299*r+.587*g+.114*b));
                delta=Math.Max(-Math.Min(r,Math.Min(g,b)),Math.Min(1-Math.Max(r,Math.Max(g,b)),delta));
                r+=delta;g+=delta;b+=delta;
            }
        }
        private static ushort Encode(double x){return (ushort)Math.Round(Math.Max(0,Math.Min(1,x))*65535);}
        private static double Amount(IDictionary<string,double> values,string key){double v;return values.TryGetValue(key,out v)?v/100:0;}
        internal static BitmapSource Apply(BitmapSource source,IDictionary<string,double> values,CancellationToken cancel,LocalEdits.AreaMark[] faceGuards=null,LocalEdits.MaskSet detailMasks=null,bool preview=false)
        {
            if(!PortraitControls.Active(values))return source;
            var scene=PortraitAssets.Resolve(values);
            if(scene==null)throw new InvalidOperationException("请先识别当前照片中的人脸。");
            foreach(var pair in values.Where(p=>p.Value!=0&&PortraitControls.Index(p.Key)>=0))
                if(!PortraitAssets.CanAdjust(values,pair.Key))throw new InvalidOperationException("当前照片中没有可用于此调整的人脸部位。");
            if(source.Format!=PixelFormats.Rgba64){var c=new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);c.Freeze();source=c;}
#if !STABLE
            // Keep the sample used for colour estimation independent of the
            // user's exclusion circles. The original scene may be shared by
            // a cancelled preview and must never be changed in place.
            var beforeFocus=source;
            var finalKeep=PortraitKeep.AtFinish(scene,values);
            if(finalKeep!=null)scene=new PortraitScene{Faces=scene.Faces,Spots=scene.Spots,
                SourceHash=scene.SourceHash,GeometryHash=scene.GeometryHash};
            WriteableBitmap skinOutput=null;
            for(int i=0;i<scene.Faces.Length;i++){
                var detail=PortraitSkinControls.Amounts(values,i);
                if(!detail.Where((n,k)=>k!=8&&k!=12).Any(n=>n>0))continue;
                if(skinOutput==null)skinOutput=new WriteableBitmap(source);
                var face=scene.Faces[i];
                var body=PortraitSkinControls.RequiresBody(detail)?PortraitSkinControls.MatchedBody(values,scene,i):null;
                var bystanders=body==null?new BodyGeometry[0]:BodyAssets.ResolveScene(values).Subjects.Where(b=>b!=body).ToArray();
                var marks=scene.KeepMarks.Where(m=>m.face==i).ToArray();
                var keep=marks.Length>0?new PortraitKeep.Field(marks,(double)source.PixelWidth/source.PixelHeight,Amount(values,PortraitControls.Key(i,"pigment_feather"))):null;
                new PortraitSkinTone(source,face,body,bystanders,detail,cancel).Apply(skinOutput,scene.Faces.Where(f=>f!=face).ToArray(),keep,faceGuards);
            }
            if(skinOutput!=null){skinOutput.Freeze();source=skinOutput;}
            source=ApplyMatureDetail(source,scene,values,faceGuards,cancel);
            source=ApplyDetailAppearance(source,scene,values,detailMasks,cancel);
#endif
            WriteableBitmap output=null;
            for(int i=0;i<scene.Faces.Length;i++){
                var amount=PortraitControls.Keys.Select(key=>Amount(values,PortraitControls.Key(i,key))).ToArray();
#if !STABLE
                if(amount[1]>0){
                    amount[1]*=1-Amount(values,PortraitControls.Key(i,"skin_texture_keep"));
                    // The previous pass has already softened relief and the
                    // local pigment background. Avoid flattening pores twice.
                    double focus=Amount(values,PortraitControls.Key(i,"pigment_focus"));
                    double relief=Amount(values,PortraitControls.Key(i,"skin_relief"));
                    amount[1]*=(1-.32*focus)*(1-.30*relief);
                }
                for(int j=0;j<amount.Length;j++)if(PortraitDetailControls.AppearanceKeys.Contains(PortraitControls.Keys[j])||
                    Array.IndexOf(PortraitSkinControls.Keys,PortraitControls.Keys[j])>=0)amount[j]=0;
#endif
                if(amount.Any(v=>v!=0)){
#if !STABLE
                    if(preview&&scene.Faces.Length==1&&finalKeep==null&&(faceGuards==null||faceGuards.Length==0)){
                        var recent=LandmarkPreview.Render(source,scene,amount,cancel);
                        if(recent!=null)return recent;
                    }
#endif
                    if(output==null)output=new WriteableBitmap(source);
                    ApplyFace(source,output,scene,scene.Faces[i],amount,cancel,faceGuards,preview,
                        Amount(values,PortraitControls.Key(i,"pigment_focus")));
                }
            }
            if(output==null)return source;
#if !STABLE
            if(finalKeep!=null)PortraitKeep.Restore(finalKeep,beforeFocus,output,cancel,Amount(values,"portrait_p1_pigment_feather"));
#endif
            output.Freeze();return output;
        }
        // A photographed edge is a hard donor boundary. For close crops, the
        // inverse field must taper before the strip sampler clamps a whole row
        // to its first (or last) pixel. Both axes share a scale to preserve slope.
        private static double CropLimit(double coordinate,double extent,double travel)
        {
            double margin=Math.Max(1,.012*extent);
            double room=Math.Min(coordinate,extent-1-coordinate)-margin;
            if(room<=0)return 0;
            double scale=PortraitRegion.Ease(room/(.10*extent));
            double toward=coordinate<.5*extent?-travel:travel;
            if(toward<=0)return scale;
            double ratio=toward*scale/(.60*room);
            return scale/Math.Sqrt(1+ratio*ratio);
        }
        private static void ApplyFace(BitmapSource source,WriteableBitmap output,PortraitScene scene,FaceMesh face,double[] v,CancellationToken cancel,LocalEdits.AreaMark[] faceGuards,bool preview,double focus,Rect? changedArea=null,Frame prepared=null)
        {
            int width=source.PixelWidth,height=source.PixelHeight;
            var frame=prepared??new Frame(face,width,height,v);
#if !STABLE
            bool checkRim=face.EyeBits!=255&&(frame.Nasal!=null||v[17]!=0||PortraitDetailControls.Amount(v,"nose_size")!=0||
                PortraitDetailControls.Amount(v,"selfie_perspective")>0);
            if((frame.CheckMouthWire||checkRim)&&faceGuards!=null&&faceGuards.Any(m=>m.kind=="guardErase")){
                var erased=faceGuards.Where(m=>m.kind=="guardErase").Select(m=>new LocalEdits.AreaMark{
                    kind="guardPaint",points=m.points,radius=m.radius}).ToArray();
                frame.RestoreAccessory=new FaceWarpGuard(erased,width,height,.04*frame.Breadth,cancel);
            }
            if(checkRim)frame.GuardMirrors(source,cancel);
            if(face.EyeBits!=255&&(frame.CheckMouthWire||frame.HasCheekBands&&(faceGuards==null||faceGuards.Length==0)))
                frame.CheekWire=PortraitGuardCache.Get(source,face,cancel,false,true);
            if(frame.CheckMouthWire&&frame.CheekWire!=null)frame.TraceMouthWire();
            // A validated spectacle bridge is evidence for two rims. The full
            // eye guard also has nostril and hair candidates, so restrict this
            // adjustment to the nose-width map, never the whole face.
            if(frame.Nasal!=null&&face.UnobstructedEyes)
                frame.Nasal.Lens=PortraitGuardCache.Get(source,face,cancel,true,false).HasLensBridge;
            if(v[17]!=0&&face.EyeBits!=255&&face.UnobstructedEyes&&
                PortraitGuardCache.Get(source,face,cancel,true,false).HasLensBridge)
                frame.ProtectLowerLens();
            if(face.EyeBits!=255&&face.UnobstructedEyes&&PortraitDetailControls.Amount(v,"nose_size")!=0&&
                (faceGuards==null||faceGuards.Length==0)&&!frame.HasJaw&&frame.Warps.Count==0&&
                PortraitGuardCache.Get(source,face,cancel,true,false).HasLensBridge)
                frame.SeparateLowerNose(true);
#endif
            bool guardJaw=frame.HasJaw||v[12]!=0;
            // Eye-rim candidates include high-contrast nostril edges on a profile.
            // Limit the automatic guard to the anatomy the user is moving.
            bool checkJaw=guardJaw||v[10]<0;
            bool layered=face.EyeBits!=255&&checkJaw&&frame.HasFeatures;
            var automatic=face.EyeBits!=255&&(frame.HasEyeGeometry||checkJaw)
                ?PortraitGuardCache.Get(source,face,cancel,frame.HasEyeGeometry&&!layered,checkJaw):null;
            if(!guardJaw&&v[10]<0&&automatic!=null){
                if(automatic.HasWideningJaw||automatic.HasShadowSegment)guardJaw=true;
                else automatic=frame.HasEyeGeometry?PortraitGuardCache.Get(source,face,cancel,true,false):null;
                layered=guardJaw&&frame.HasFeatures;
            }
#if !STABLE
            // A jaw-wide transition would freeze a central chin on a
            // textured neck or short collar. Constrain a profile against a
            // hanging drop separately. Keep manual and combined jaw guards.
            if(frame.CentralChinOnly&&v[10]==0&&automatic!=null&&!frame.PreserveLowDrop(automatic))automatic=null;
#endif
            double hangingTexture=automatic!=null&&(v[10]>0?automatic.HasHangingJaw:automatic.HasWideningJaw)?PortraitRegion.Ease(4*Math.Abs(v[10])):0;
            var marks=faceGuards??new LocalEdits.AreaMark[0];
            FaceWarpGuard railShade=null,trackedShade=null;
#if !STABLE
            if(v[10]!=0&&marks.Any(m=>m.kind=="railShadow")){
                var brushes=marks.Where(m=>m.kind=="railShadow").Select(m=>new LocalEdits.AreaMark{kind="guardPaint",points=m.points,radius=m.radius}).ToArray();
                railShade=new FaceWarpGuard(brushes,width,height,1,cancel);
            }
            if(v[10]!=0&&marks.Any(m=>m.kind=="railShadowFit")){
                var brushes=marks.Where(m=>m.kind=="railShadowFit").Select(m=>new LocalEdits.AreaMark{kind="guardPaint",points=m.points,radius=m.radius}).ToArray();
                trackedShade=new FaceWarpGuard(brushes,width,height,1,cancel);
            }
#endif
            double maxMove=Math.Max(frame.Breadth,frame.Height)*.073;
            var warpGuard=frame.HasGeometry&&(automatic!=null||marks.Length>0)
                ?new FaceWarpGuard(marks,width,height,maxMove,cancel,automatic,guardJaw&&automatic!=null&&v[10]>=0,v[10]):null;
            #if !STABLE
            if(warpGuard!=null&&automatic!=null){
                double turn=Math.Abs(Vector.Multiply(frame.Mid(234,454)-frame.P[152],frame.Axis))/frame.Breadth;
                if(v[10]==0&&PortraitDetailControls.Amount(v,"jaw_profile")>0)
                    warpGuard.FixedEdgePadding=.036*frame.Breadth;
                else if(v[10]>0&&!automatic.HasHangingJaw)
                    warpGuard.FixedEdgePadding=.044*frame.Breadth*PortraitRegion.Ease((turn-.32)/.22);
            }
            if(warpGuard!=null&&warpGuard.HasPhotoJaw)frame.UsePhotographedJaw();
            else if(v[10]>0&&automatic!=null&&automatic.HasBackdropLine&&marks.Length==0)frame.UseBackdrop();
            if(automatic!=null&&automatic.HasShadowSegment)frame.UseShadowJaw(automatic);
            if(automatic!=null){
                frame.SoftChainLeft=automatic.SoftChainLeft;
                frame.SoftChainRight=automatic.SoftChainRight;
            }
#endif
            FaceWarpGuard featureGuard=null;
            if(layered){
                var eyeGuard=frame.HasEyeGeometry?PortraitGuardCache.Get(source,face,cancel,true,false):null;
                featureGuard=new FaceWarpGuard(marks,width,height,maxMove,cancel,eyeGuard);
            }
#if !STABLE
            // Retain manual and contour guards. For verified glasses, split
            // the nose only if its own dedicated lens protection is active.
            else if(warpGuard!=null&&frame.HasEyeGeometry&&!checkJaw&&marks.Length==0&&
                frame.Warps.Count==0&&automatic!=null&&(!automatic.HasLensBridge||face.UnobstructedEyes)&&
                (v[17]!=0||PortraitDetailControls.Amount(v,"nose_size")!=0)&&
                frame.SeparateLowerNose(automatic.HasLensBridge)){
                featureGuard=warpGuard;
                warpGuard=null;
            }
#endif
            var others=scene.Faces.Where(m=>m!=face).ToArray();
            var box=face.Box;
            // A narrow feather beyond the cheek contour lets the boundary move without displacing more distant background.
            double bottom=frame.HasJaw?.32:.085;
            double lateral=.085;
#if !STABLE
            if(frame.HasJaw)lateral=.24;
#endif
            int x0=Math.Max(0,(int)Math.Floor((box.x-lateral*box.w)*width)),x1=Math.Min(width,(int)Math.Ceiling((box.x+(1+lateral)*box.w)*width));
            int y0=Math.Max(0,(int)Math.Floor((box.y-.085*box.h)*height)),y1=Math.Min(height,(int)Math.Ceiling((box.y+(1+bottom)*box.h)*height));
            RegionalPigment pigment=null;
            if(v.Skip(30).Take(3).Any(a=>a>0)||v.Length>35&&v[35]>0
#if !STABLE
                ||PortraitDetailControls.Amount(v,"pigment_soft")>0
#endif
            ){
#if !STABLE
                if(preview&&scene.Faces.Length==1)pigment=PortraitPigmentPreview.Measure(source,face,v,cancel);
                else
#endif
                    pigment=new RegionalPigment(source,face,v,cancel);
                if(focus>0)pigment=pigment.WithFocus(focus);
            }
            bool hasToneControls=v.Take(9).Any(a=>a!=0);
#if !STABLE
            if(v[8]>0&&face.MouthOpen)frame.Dental=DentalGuards.Find(source,frame);
#endif
            bool tone=hasToneControls||pigment!=null;
            bool needsOutline=true;
#if !STABLE
            needsOutline=tone||frame.Warps.Count!=0||frame.FeatureUsesOutline||!frame.HasGeometry;
            if(frame.HasFeatures){
                Rect bounds=frame.FeatureBounds;
                // With only compact feature maps, no input pixel outside their union
                // can move into the first map. Preserve the full appearance and contour paths.
                if(!tone&&!frame.HasJaw&&frame.Warps.Count==0&&!frame.HasCustomLipBand){
                    x0=Math.Max(0,(int)Math.Floor(bounds.Left));x1=Math.Min(width,(int)Math.Ceiling(bounds.Right));
                    y0=Math.Max(0,(int)Math.Floor(bounds.Top));y1=Math.Min(height,(int)Math.Ceiling(bounds.Bottom));
                    if(x0>=x1||y0>=y1)return;
                }else{
                    x0=Math.Min(x0,Math.Max(0,(int)Math.Floor(bounds.Left)));x1=Math.Max(x1,Math.Min(width,(int)Math.Ceiling(bounds.Right)));
                    y0=Math.Min(y0,Math.Max(0,(int)Math.Floor(bounds.Top)));y1=Math.Max(y1,Math.Min(height,(int)Math.Ceiling(bounds.Bottom)));
                }
            }
#endif
            var regions=needsOutline?face.Regions.Value:null;
            var keep=scene.KeepMarks.Where(p=>scene.Faces[p.face]==face).ToArray();
            var keepField=keep.Length>0&&tone?new PortraitKeep.Field(keep,(double)width/height,PortraitDetailControls.Amount(v,"pigment_feather")):null;
#if !STABLE
            if(v[8]>0&&!v.Take(8).Any(a=>a!=0)&&pigment==null&&!frame.HasGeometry){
                regions.Mouth.IntersectPixels(width,height,ref x0,ref y0,ref x1,ref y1);
                if(x0>=x1||y0>=y1)return;
            }
            // A pigment-only pass on a single face samples the original integer
            // pixel. Restrict writes to the support of its correction plane.
            // A single-face output starts with an exact copy of the source. When a
            // contour leaves a sample in place and no separate tone pass is active,
            // its integer RGBA and the pigment plane are all that is needed.
            bool stationaryPigment=preview&&pigment!=null&&!hasToneControls&&frame.HasJaw&&scene.Faces.Length==1;
            bool compactPigment=preview&&frame.HasFeatures&&!frame.HasJaw&&frame.Warps.Count==0&&!frame.HasCustomLipBand;
            if(pigment!=null&&!hasToneControls&&(!frame.HasGeometry||compactPigment)&&scene.Faces.Length==1){
                pigment.ApplyTo(output,regions,keepField,cancel);
                if(!frame.HasGeometry)return;
                // Beyond the compact feature maps each pixel samples its original
                // integer position. Inside, use the original donor and the same
                // subpixel pigment, alpha and obstruction evaluation as export.
                Rect feature=frame.FeatureBounds;
                x0=Math.Max(0,(int)Math.Floor(feature.Left));x1=Math.Min(width,(int)Math.Ceiling(feature.Right));
                y0=Math.Max(0,(int)Math.Floor(feature.Top));y1=Math.Min(height,(int)Math.Ceiling(feature.Bottom));
            }
#endif
            if(changedArea.HasValue){
                Rect changed=changedArea.Value;
                x0=Math.Max(0,(int)Math.Floor(changed.Left));x1=Math.Min(width,(int)Math.Ceiling(changed.Right));
                y0=Math.Max(0,(int)Math.Floor(changed.Top));y1=Math.Min(height,(int)Math.Ceiling(changed.Bottom));
            }
            bool shadowGrain=v[10]>0&&automatic!=null&&automatic.HasShadowSegment;
            int donorOffset=(int)Math.Round(.032*frame.Breadth),grainRadius=Math.Max(1,Math.Min(3,(int)Math.Round(frame.Breadth/235)));
            int previousX=-2,previousY=-2;double previousDx=0,previousDy=0;
            int radius=Math.Max(1,(int)Math.Round(Math.Min(14,frame.Breadth/110)));
            int padding=(int)Math.Ceiling((frame.HasGeometry?.073*Math.Max(frame.Breadth,frame.Height):0)+radius+2);
            int left=Math.Max(0,x0-padding),right=Math.Min(width,x1+padding),patchWidth=x1-x0;
            int chunk=Math.Max(1,Math.Min(96,1024*1024/(8*Math.Max(1,right-left))));
            if(x1<=x0||y1<=y0)return;
            int maxRows=Math.Min(y1-y0,chunk);
            bool reuseDonors=false;
#if !STABLE
            PortraitContourPreview.Map ready=null,pending=null;
            if(stationaryPigment)
                ready=PortraitContourPreview.Find(source,face,v,marks,checked(patchWidth*(y1-y0)),out pending);
            reuseDonors=ready!=null&&ready.HasDonors;
            int donorIndex=0;
#endif
            var strip=new Strip{X=left,Width=right-left,
                Data=reuseDonors?null:new ushort[checked((right-left)*Math.Min(height,maxRows+2*padding)*4)]};
            var patch=new ushort[checked(patchWidth*maxRows*4)];
            for(int y=y0;y<y1;y+=chunk){
                cancel.ThrowIfCancellationRequested();
                int rows=Math.Min(chunk,y1-y),first=Math.Max(0,y-padding),last=Math.Min(height,y+rows+padding);
                strip.Y=first;strip.Height=last-first;
                if(!reuseDonors)source.CopyPixels(new Int32Rect(left,first,strip.Width,strip.Height),strip.Data,strip.Width*8,0);
                var rect=new Int32Rect(x0,y,patchWidth,rows);
                // Restore every previously moved pixel in the old support,
                // including samples that no longer move in the new frame.
                (changedArea.HasValue?source:output).CopyPixels(rect,patch,patchWidth*8,0);
                bool touched=changedArea.HasValue;
                for(int py=y;py<y+rows;py++)for(int px=x0;px<x1;px++){
                    double nx=(px+.5)/width,ny=(py+.5)/height,guard,dx,dy;
#if !STABLE
                    int offset=(py-y0)*patchWidth+px-x0;
                    if(ready!=null){
                        dx=ready.X[offset];dy=ready.Y[offset];guard=ready.Inside[offset]?1:0;
                    }else
#endif
                    {
                        guard=needsOutline?regions.Guard.At(nx,ny):1;
                        if(guard<=0&&!frame.HasJaw&&!frame.HasFeatures)continue;
                        bool protectedFace=false;
                        foreach(var other in others){
                            var b=other.Box;
                            if(nx>=b.x&&nx<=b.x+b.w&&ny>=b.y&&ny<=b.y+b.h&&other.Regions.Value.Guard.At(nx,ny)>.02){protectedFace=true;break;}
                        }
                        if(protectedFace)continue;
                        double contraction2=frame.Offset(px+.5,py+.5,guard,out dx,out dy,layered?warpGuard:null,featureGuard);
                        if(!layered&&warpGuard!=null&&(dx!=0||dy!=0||warpGuard.HasPhotoJaw)){
#if !STABLE
                            if(contraction2>0&&marks.Length==0&&!checkJaw)
                                warpGuard.LimitEye(px,py,ref dx,ref dy,contraction2);
                            else
#endif
                                warpGuard.Limit(px,py,ref dx,ref dy);
                        }
#if !STABLE
                        if(face.VerifiedParts&&(dx!=0||dy!=0)){
                            double fade=Math.Min(CropLimit(px,width,dx),CropLimit(py,height,dy));
                            dx*=fade;dy*=fade;
                        }
                        if(pending!=null){pending.X[offset]=dx;pending.Y[offset]=dy;pending.Inside[offset]=guard>0;}
#endif
                    }
                    double sx=px+dx,sy=py+dy,grainWeight=0;int grainSide=0;
                    if(shadowGrain&&!reuseDonors){
                        double movement2=dx*dx+dy*dy;
                        if(previousX==px-1&&previousY==py&&movement2>1){
                            double strideX=1+dx-previousDx,strideY=dy-previousDy;
                            double step=Math.Sqrt(strideX*strideX+strideY*strideY);
                            if(step<.99){
                                grainSide=automatic.ShadowGrainDirection(px,py,frame.Breadth,out grainWeight);
                                grainWeight*=PortraitRegion.Ease((1-step)/.48)*PortraitRegion.Ease((movement2-1)/3);
                            }
                        }
                        previousX=px;previousY=py;previousDx=dx;previousDy=dy;
                    }
                    if((!tone||guard<=0) && sx==px && sy==py)continue;
#if !STABLE
                    if(stationaryPigment&&sx==px&&sy==py){
                        if(!pigment.Supports(px,py))continue;
                        int idx=((py-y)*patchWidth+px-x0)*4;
                        if(patch[idx+3]==0)continue;
                        double cr=patch[idx]/65535d,cg=patch[idx+1]/65535d,cb=patch[idx+2]/65535d;
                        pigment.Apply(px,py,keepField==null?1:keepField.SkinWeight(nx,ny),ref cr,ref cg,ref cb);
                        patch[idx]=Encode(cr);patch[idx+1]=Encode(cg);patch[idx+2]=Encode(cb);
                        touched=true;continue;
                    }
                    if(reuseDonors){
                        var sample=ready.At(donorIndex++);
                        if(sample.Alpha>0){
                            double keepWeight=keepField==null?1:keepField.SkinWeight((sx+.5)/width,(sy+.5)/height);
                            pigment.Apply(sx,sy,keepWeight,ref sample.Red,ref sample.Green,ref sample.Blue);
                        }
                        int idx=((py-y)*patchWidth+px-x0)*4;
                        patch[idx]=Encode(sample.Red);patch[idx+1]=Encode(sample.Green);
                        patch[idx+2]=Encode(sample.Blue);patch[idx+3]=Encode(sample.Alpha);
                        touched=true;continue;
                    }
#endif
                    double alpha=strip.Value(sx,sy,3);
                    if(alpha==0&&sx==px&&sy==py)continue;
                    double r=strip.Color(sx,sy,0,alpha),g=strip.Color(sx,sy,1,alpha),b0=strip.Color(sx,sy,2,alpha);
                    if((railShade!=null||trackedShade!=null)&&alpha==1&&(sx!=px||sy!=py)){
                        double feather=.004*Math.Min(width,height);
                        double cover=railShade==null?0:.76*railShade.BrushCoverage(px,py,feather);
                        if(trackedShade!=null)cover=Math.Max(cover,trackedShade.BrushCoverage(px,py,feather));
                        if(cover>0){
                            // Keep the low-frequency shadow's photographed width
                            // while the warped sample carries the cheek texture.
                            double reach=Math.Max(.7,.0015*Math.Min(width,height));
                            double lift=cover*Math.Max(0,strip.ShadeMean(px,py,reach)-strip.ShadeMean(sx,sy,reach));
                            lift=Math.Min(lift,1-Math.Max(r,Math.Max(g,b0)));
                            r+=lift;g+=lift;b0+=lift;
                        }
                    }
                    if(grainWeight>0&&alpha==1){
                        int donorX=px+grainSide*donorOffset;
                        // Move the donor beyond the highlight if its footprint
                        // overlaps metal. Blend two stationary translations so
                        // its photographed grain keeps its original direction.
                        double near=1-PortraitRegion.Ease(automatic.ShadowDistance(donorX,py)/(2*grainRadius+2));
                        if(near>0){
                            double r2=r,g2=g,b2=b0;
                            int otherX=donorX+grainSide*(2*donorOffset);
                            if(automatic.ShadowDistance(otherX,py)>2*grainRadius)
                                strip.RestoreShadowGrain(sx,sy,otherX,py,grainRadius,grainWeight,ref r2,ref g2,ref b2);
                            if(near<1)strip.RestoreShadowGrain(sx,sy,donorX,py,grainRadius,grainWeight,ref r,ref g,ref b0);
                            r+=near*(r2-r);g+=near*(g2-g);b0+=near*(b2-b0);
                        }else strip.RestoreShadowGrain(sx,sy,donorX,py,grainRadius,grainWeight,ref r,ref g,ref b0);
                    }
                    if(hangingTexture>0&&(sx!=Math.Floor(sx)||sy!=Math.Floor(sy))){
                        double weight=hangingTexture*automatic.HangingCheekWeight(sx,sy);
                        if(weight>0)strip.PreserveJawTexture(sx,sy,weight,ref r,ref g,ref b0);
                    }
#if !STABLE
                    if(pending!=null)pending.Append(r,g,b0,alpha);
#endif
                    if(pigment!=null&&alpha>0){
                        double protect=keepField==null?1:keepField.SkinWeight((sx+.5)/width,(sy+.5)/height);
                        pigment.Apply(sx,sy,protect,ref r,ref g,ref b0);
                    }
                    if(hasToneControls&&alpha>0)Tone(strip,face,frame,regions,keepField,v,(sx+.5)/width,(sy+.5)/height,sx,sy,radius,ref r,ref g,ref b0);
                    int at=((py-y)*patchWidth+px-x0)*4;
                    patch[at]=Encode(r);patch[at+1]=Encode(g);patch[at+2]=Encode(b0);
                    if(sx!=px||sy!=py)patch[at+3]=Encode(alpha);
                    touched=true;
                }
                if(touched)output.WritePixels(rect,patch,patchWidth*8,0);
            }
#if !STABLE
            if(pending!=null){
                cancel.ThrowIfCancellationRequested();
                PortraitContourPreview.Publish(source,face,v,marks,pending);
            }
#endif
        }
        private static void Tone(Strip src,FaceMesh face,Frame f,PortraitRegions m,PortraitKeep.Field keep,double[] v,double x,double y,
            double sx,double sy,int radius,ref double r,ref double g,ref double b)
        {
            double left=m.LeftEye.At(x,y),right=m.RightEye.At(x,y);
            double eye=Math.Max(face.LeftOpen?left:0,face.RightOpen?right:0);
            double lum=.299*r+.587*g+.114*b;
            // Geometry anchors skin protection even in monochrome. Chroma attenuates strongly saturated non-skin pixels.
            double exclude=Math.Max(Math.Max(left,right),Math.Max(m.Lips.At(x,y),Math.Max(m.LeftBrow.At(x,y),m.RightBrow.At(x,y))));
            double saturation=Math.Max(r,Math.Max(g,b))-Math.Min(r,Math.Min(g,b));
            double skin=m.Outline.At(x,y)*(1-exclude)*PortraitRegion.Ease((.86-saturation)/.35);
            if(keep!=null&&skin>0)skin*=keep.SkinWeight(x,y);
            double delta=0;
            if(skin>0){
                if(v[1]>0){
                    double blend=.42*v[1]*skin;
#if !STABLE
                    blend*=face.SpotArea.Value.TextureWeight(x,y)*(1-PortraitRegion.Ease(exclude/.24));
#endif
                    if(blend>0)delta+=blend*(src.Neighbors(sx,sy,radius,lum)-lum);
                }
                double red=Math.Max(0,r-g-.033)*.42*v[2]*skin;
                delta+=(1-lum)*.13*v[0]*skin;
                r-=red;g+=red*.32;b+=red*.13;
                double even=.24*v[3]*skin;
                if(even>0){
                    double rr=src.Value(sx-radius,sy,0)+src.Value(sx+radius,sy,0)+src.Value(sx,sy-radius,0)+src.Value(sx,sy+radius,0);
                    double gg=src.Value(sx-radius,sy,1)+src.Value(sx+radius,sy,1)+src.Value(sx,sy-radius,1)+src.Value(sx,sy+radius,1);
                    double bb=src.Value(sx-radius,sy,2)+src.Value(sx+radius,sy,2)+src.Value(sx,sy-radius,2)+src.Value(sx,sy+radius,2);
                    double baseLum=(.299*rr+.587*gg+.114*bb)/4;
                    r+=even*((rr/4-baseLum)-(r-lum));g+=even*((gg/4-baseLum)-(g-lum));b+=even*((bb/4-baseLum)-(b-lum));
                }
                if(v[4]>0)delta+=v[4]*skin*.10*(1-lum)*Math.Max(face.EyeVisible(0)?f.UnderEye(sx+.5,sy+.5,0):0,face.EyeVisible(1)?f.UnderEye(sx+.5,sy+.5,1):0);
            }
            if(eye>0){
#if !STABLE
                // Preserve the dark centre and existing corneal highlights. Restrict
                // this shoulder to eye tone, leaving skin and geometry independent.
                double specular=1-PortraitRegion.Ease((lum-.67)/.15);
                double eyeDelta=.10*eye*v[5]*(1-lum)*(.035+.965*PortraitRegion.Ease((lum-.12)/.42));
                if(v[6]>0)eyeDelta+=.65*eye*v[6]*(lum-src.Neighbors(sx,sy,radius,lum));
#else
                delta+=.10*eye*v[5]*(1-lum);
                if(v[6]>0)delta+=.65*eye*v[6]*(lum-src.Neighbors(sx,sy,radius,lum));
#endif
                double sclera=eye*v[7]*PortraitRegion.Ease((lum-.20)/.33)*PortraitRegion.Ease((.43-saturation)/.27);
                // The pupil and iris have their own landmarks. Keep them out of the sclera correction.
                if(sclera>0){
                    int center=left>right?468:473;
                    double ir=(f.P[center+1]-f.P[center+3]).Length*.5;
                    double d=(new Point(sx+.5,sy+.5)-f.P[center]).Length;
                    sclera*=PortraitRegion.Ease((d/Math.Max(1,ir)-1)/.22);
#if !STABLE
                    double tint=sclera*specular*(.34-.19*PortraitRegion.Ease((r-g-.025)/.09));
                    // Keep a similar lift across midtones instead of filling the
                    // darker side of a spherical eye more than the lit side.
                    double whiteLift=.039+.036*PortraitRegion.Ease((lum-.435)/.22);
                    r+=(lum-r)*tint;g+=(lum-g)*tint;b+=(lum-b)*tint;eyeDelta+=whiteLift*sclera;
#else
                    double tint=sclera*.37;
                    r+=(lum-r)*tint;g+=(lum-g)*tint;b+=(lum-b)*tint;delta+=.17*sclera*(1-lum);
#endif
                }
#if !STABLE
                double room=eyeDelta>=0?1-Math.Max(r,Math.Max(g,b)):Math.Min(r,Math.Min(g,b));
                double safe=.84*Math.Max(0,room-.006);
                delta+=Math.Max(-safe,Math.Min(safe,eyeDelta*specular));
#endif
            }
            if(v[8]>0&&face.MouthOpen){
                double mouth=m.Mouth.At(x,y);
                double tooth=mouth*PortraitRegion.Ease((lum-.34)/.31)*PortraitRegion.Ease((.36-saturation)/.24)*
                    PortraitRegion.Ease((.25-(r-g))/.14)*v[8];
#if !STABLE
                if(mouth>0&&f.Dental!=null){
                    double amount=mouth*v[8];
                    tooth=amount*f.Dental.Tone(sx+.5,sy+.5,r,g,b,tooth/amount);
                }
#endif
                double neutral=.45*tooth;
                r+=(lum-r)*neutral;g+=(lum-g)*neutral;b+=(lum-b)*neutral;delta+=.24*tooth*(1-lum);
            }
            r+=delta;g+=delta;b+=delta;
        }
    }
}
