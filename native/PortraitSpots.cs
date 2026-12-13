using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed class PortraitSpot
    {
        public int face {get;set;}
        public double x {get;set;}
        public double y {get;set;}
        public double radius {get;set;}
        internal double Score;
        internal double SearchRadius;
        internal int Strength=100;
        internal bool Deep,Edge,TextureRepair,AdaptiveRepair;
        internal bool EdgeBlend,PreserveDetail;
        internal bool LipMargin;
        public bool closeToLip {get{return LipMargin;}}
        internal PortraitSpot DeepFit;
        internal PortraitSpot Adjusted(int strength,bool deep)
        {
            deep|=LipMargin;
            var copy=(PortraitSpot)(deep&&DeepFit!=null?DeepFit:this).MemberwiseClone();
            copy.Strength=strength;copy.Deep=deep;copy.TextureRepair=deep;copy.AdaptiveRepair=deep;return copy;
        }
        internal LocalEdits.Stroke Stroke()
        {
            return new LocalEdits.Stroke{kind="heal",strength=Strength/100d,radius=radius,points=new[]{new LocalEdits.Mark{x=x,y=y}}};
        }
    }

    internal sealed class PortraitSpotArea
    {
        private readonly FaceMesh mesh;
        private readonly PortraitRegion[] protectedFeatures;
        // Search also excludes the space between the brow and the infraorbital
        // rim. Eyelid creases, mascara and lashes extend outside the eye ring.
        // Keep this separate from the historical saved-repair and pigment masks.
        private readonly Lazy<PortraitRegion[]> searchOrbits;
        private readonly Lazy<PortraitRegion> forehead;
        private readonly Lazy<PortraitRegion> lipInterior;
        private readonly Point nose;
        private readonly Vector across,down;
        private readonly double noseWidth;
        internal PortraitSpotArea(FaceMesh face)
        {
            mesh=face;
            protectedFeatures=new[]{FaceMesh.LeftBrow,FaceMesh.RightBrow,FaceMesh.LeftEye,FaceMesh.RightEye,FaceMesh.Lips}
                .Select(ring=>new PortraitRegion(face,ring,3,7)).ToArray();
            searchOrbits=new Lazy<PortraitRegion[]>(()=>new[]{
                new PortraitRegion(face,new[]{70,63,105,66,107,244,233,232,231,230,229,228,31,35},2,2),
                new PortraitRegion(face,new[]{300,293,334,296,336,464,453,452,451,450,449,448,261,265},2,2)});
            forehead=new Lazy<PortraitRegion>(()=>new PortraitRegion(face,
                new[]{67,109,10,338,297,332,296,336,9,107,66},1.5,4.5));
            lipInterior=new Lazy<PortraitRegion>(()=>new PortraitRegion(face,FaceMesh.Lips,1,-1.1));
            across=new Vector((face.Points[327].X-face.Points[98].X)*face.Aspect,face.Points[327].Y-face.Points[98].Y);
            noseWidth=across.Length;across.Normalize();down=new Vector(-across.Y,across.X);
            nose=new Point((face.Points[1].X+face.Points[2].X)*face.Aspect/2,(face.Points[1].Y+face.Points[2].Y)/2);
        }
        internal double PigmentWeight(double x,double y,bool bridge=false)
        {
            double weight=mesh.Regions.Value.Outline.At(x,y);
            foreach(var feature in protectedFeatures)weight*=1-feature.At(x,y);
            Vector offset=new Point(x*mesh.Aspect,y)-nose;
            double a=Vector.Multiply(offset,across)/Math.Max(.00001,.72*noseWidth);
            double b=Vector.Multiply(offset,down)/Math.Max(.00001,.55*noseWidth);
            // The upper bridge is above the nostrils. Reduce only the upper
            // part of the exclusion ellipse, retaining the nostril and tip guard.
            if(bridge&&b<0)b*=1.34;
#if !STABLE
            if(!mesh.UnobstructedEyes)weight*=VisibleSkin(x,y);
#endif
            return weight*PortraitRegion.Ease((Math.Sqrt(a*a+b*b)-.88)/.47);
        }
        internal bool Forehead(double x,double y){return forehead.Value.At(x,y)>.985;}
        internal bool DrawnForehead(double x,double y)
        {
            // Extrapolate the brow-to-hairline direction only for a user-drawn selection.
            var v=mesh.Points[9]-mesh.Points[10];
            return forehead.Value.At(x+.54*v.X,y+.54*v.Y)>.985;
        }
        internal bool LipMarginAt(double x,double y)
        {
            return protectedFeatures[protectedFeatures.Length-1].At(x,y)>.01&&mesh.Regions.Value.Lips.At(x,y)<.15;
        }
        internal bool Contains(double x,double y,bool allowBridge=false,bool allowForehead=false,bool drawn=false,bool closeLip=false)
        {
            if(mesh.Regions.Value.Outline.At(x,y)<.985 && !(allowForehead&&Forehead(x,y)) && !(drawn&&DrawnForehead(x,y)))return false;
            for(int i=0;i<protectedFeatures.Length;i++){
                var feature=closeLip&&i==protectedFeatures.Length-1?lipInterior.Value:protectedFeatures[i];
                if(feature.At(x,y)>.015)return false;
            }
            Vector offset=new Point(x*mesh.Aspect,y)-nose;
            double a=Vector.Multiply(offset,across)/Math.Max(.00001,.72*noseWidth);
            double b=Vector.Multiply(offset,down)/Math.Max(.00001,.55*noseWidth);
            if(a*a+b*b>1)return true;
            if(!allowBridge)return false;
            Point tip=mesh.Points[4],root=mesh.Points[168];
            Vector bridge=new Vector((root.X-tip.X)*mesh.Aspect,root.Y-tip.Y);
            if(bridge.Length<.35*noseWidth)return false;
            bridge.Normalize();
            Vector fromTip=new Vector((x-tip.X)*mesh.Aspect,y-tip.Y);
            return fromTip*bridge>0 && Math.Abs(Vector.CrossProduct(fromTip,bridge))<.26*noseWidth;
        }
#if !STABLE
        // Feathered protection for general skin controls. The dedicated
        // under-eye tools continue to use their own eyelid support.
        internal double TextureWeight(double x,double y)
        {
            var rings=searchOrbits.Value;
            // A foreshortened eye can project beyond the broad orbital
            // polygon. Respect the traced eyelids independently on each side.
            double eyes=Math.Max(protectedFeatures[2].At(x,y),protectedFeatures[3].At(x,y));
            double orbit=Math.Max(rings[0].At(x,y),rings[1].At(x,y));
            return VisibleSkin(x,y)*(1-Math.Max(protectedFeatures[4].At(x,y),Math.Max(eyes,orbit)));
        }
#endif
        internal bool OutsideOrbits(double x,double y)
        {
            var rings=searchOrbits.Value;
            return rings[0].At(x,y)<.015 && rings[1].At(x,y)<.015;
        }
        internal bool NearSmileFold(double x,double y,double end=1)
        {
            Point point=new Point(x*mesh.Aspect,y);
            return NearCheekLine(point,203,57,end)||NearCheekLine(point,423,287,end);
        }
        internal bool AtNoseContour(double x,double y,double brush)
        {
            Point point=new Point(x*mesh.Aspect,y);
            double width=.11*noseWidth+brush;
            return NearCheekLine(point,188,198,1,width)||NearCheekLine(point,198,49,1,width)||
                NearCheekLine(point,412,420,1,width)||NearCheekLine(point,420,279,1,width);
        }
        // A landmark on an eye that failed photographic validation may describe
        // the hand in front of it. Do not use that area as a skin repair source.
        internal bool NearHiddenEye(double x,double y,double brush)
        {
            return HiddenEyeDistanceSquared(x,y,brush)<=1;
        }
#if !STABLE
        internal double VisibleSkin(double x,double y)
        {
            // Keep a soft transition across the covered side. Both generic
            // smoothing and the pigment plane consume this same protection.
            return mesh.UnobstructedEyes?1:PortraitRegion.Ease((HiddenEyeDistanceSquared(x,y,0,true)-.78)/.42);
        }
#endif
        private double HiddenEyeDistanceSquared(double x,double y,double brush,bool skin=false)
        {
            if(mesh.UnobstructedEyes)return Double.PositiveInfinity;
            double distance=Double.PositiveInfinity;
            Point a=mesh.Points[468],b=mesh.Points[473];
            Vector axis=new Vector((b.X-a.X)*mesh.Aspect,b.Y-a.Y);
            double span=axis.Length;
            if(span<.0001)return distance;
            axis/=span;
            for(int side=0;side<2;side++){
                if(mesh.EyeVisible(side))continue;
                Point p=side==0?a:b;
                Vector q=new Vector((x-p.X)*mesh.Aspect,y-p.Y);
                // Beyond the saddle of the nose the opposite cheek is often
                // visible even when the hand covers the brow and lower lid.
                double u=(q*axis)/(.58*span+brush);
                double v=Vector.CrossProduct(axis,q)/(.77*span+brush);
                // A hand crossing the lid usually ends above the lower cheek.
                // Fade back to ordinary skin coverage below the orbit without
                // relaxing the historical point-repair exclusion.
                double region=u*u+v*v;
                if(skin)region=Math.Max(region,.78+2.15*(v-.56));
                distance=Math.Min(distance,region);
            }
            return distance;
        }
        private bool NearCheekLine(Point point,int nasalCheek,int mouthCheek,double end,double width=-1)
        {
            Point a=mesh.Points[nasalCheek],b=mesh.Points[mouthCheek];
            Vector line=new Vector((b.X-a.X)*mesh.Aspect,b.Y-a.Y);
            Vector offset=point-new Point(a.X*mesh.Aspect,a.Y);
            double t=Math.Max(0,Math.Min(end,(offset*line)/Math.Max(1e-10,line.LengthSquared)));
            return (offset-t*line).LengthSquared<(width<0?.10*noseWidth*noseWidth:width*width);
        }
    }

    internal static partial class PortraitSpots
    {
        internal const int Limit=96;
        private const int Directions=12;
        private static readonly double[] U=Enumerable.Range(0,Directions).Select(i=>Math.Cos(i*2*Math.PI/Directions)).ToArray();
        private static readonly double[] V=Enumerable.Range(0,Directions).Select(i=>Math.Sin(i*2*Math.PI/Directions)).ToArray();
        private static double Q(double value){return Math.Round(value*65535)/65535;}
        internal static bool Safe(PortraitScene scene,PortraitSpot spot,int width,int height)
        {
            return SafeFootprint(scene,spot,width,height,true,true);
        }
        private static bool SafeFootprint(PortraitScene scene,PortraitSpot spot,int width,int height,bool allowBridge,bool allowForehead=false)
        {
            if(spot.face<0||spot.face>=scene.Faces.Length||spot.radius<.0004||spot.radius>.07)return false;
            var face=scene.Faces[spot.face];double r=spot.radius*Math.Min(width,height);
            double breadth=Math.Min(face.Box.w*width,face.Box.h*height);
            bool closeLip=spot.AdaptiveRepair&&r<=.025*breadth&&face.Regions.Value.Lips.At(spot.x,spot.y)<.15;
            if(r>.068*breadth||!face.SpotArea.Value.Contains(spot.x,spot.y,allowBridge,allowForehead,spot.Edge,closeLip))return false;
            for(int i=0;i<Directions;i++){
                double x=spot.x+r*U[i]/width,y=spot.y+r*V[i]/height;
                if(!face.SpotArea.Value.Contains(x,y,allowBridge,allowForehead,spot.Edge,closeLip))return false;
                foreach(var other in scene.Faces)
                    if(other!=face&&other.Regions.Value.Guard.At(x,y)>.01)return false;
            }
            return scene.Faces.All(other=>other==face||other.Regions.Value.Guard.At(spot.x,spot.y)<.01);
        }
        internal static BitmapSource Apply(BitmapSource image,PortraitScene scene,PortraitSpot[] draft,CancellationToken cancel)
        {
            if(scene==null || scene.Spots.Length==0 && (draft==null||draft.Length==0))return image;
            var points=scene.Spots.Concat(draft??new PortraitSpot[0]).Where(s=>!PortraitKeep.Overlaps(scene,s)).ToArray();
            if(points.Length==0)return image;
            var strokes=points.Select(s=>s.Stroke()).ToArray();
            var deep=new HashSet<LocalEdits.Stroke>(strokes.Where((s,i)=>points[i].Deep));
            var textured=new HashSet<LocalEdits.Stroke>(strokes.Where((s,i)=>points[i].TextureRepair));
            var adaptive=new HashSet<LocalEdits.Stroke>(strokes.Where((s,i)=>points[i].AdaptiveRepair));
            var preserveDetail=new Dictionary<LocalEdits.Stroke,bool>();
            var contours=new Dictionary<LocalEdits.Stroke,Func<int,int,bool>>();
            int w=image.PixelWidth,h=image.PixelHeight;
            for(int i=0;i<points.Length;i++){
                var point=points[i];if(!point.EdgeBlend)continue;
                var face=scene.Faces[point.face];
                if(point.PreserveDetail){
                    var area=face.SpotArea.Value;
                    double r=point.radius*Math.Min(w,h);
                    r+=SpotHealing.ContourMargin(r);
                    preserveDetail[strokes[i]]=area.LipMarginAt(point.x,point.y)||Enumerable.Range(0,Directions)
                        .Any(k=>area.LipMarginAt(point.x+r*U[k]/w,point.y+r*V[k]/h));
                }
                var keep=new PortraitKeep.Field(scene.KeepMarks.Where(p=>p.face==point.face).ToArray(),face.Aspect);
                var others=scene.Faces.Where(other=>other!=face).ToArray();
                contours[strokes[i]]=(px,py)=>{
                    double x=(px+.5)/w,y=(py+.5)/h;
                    return face.SpotArea.Value.Contains(x,y,true,true,point.Edge,true)&&face.SpotArea.Value.OutsideOrbits(x,y)&&keep.SkinWeight(x,y)>=1&&
                        !others.Any(other=>other.Regions.Value.Guard.At(x,y)>.01);
                };
            }
            return SpotHealing.Apply(image,strokes,cancel,portraitHealing:true,deep:deep,textured:textured,adaptive:adaptive,contours:contours,preserveDetail:preserveDetail);
        }
        private sealed class Plane
        {
            internal int W,H,X,Y;
            internal byte[] Bytes;
            internal int At(int x,int y){return ((Math.Max(0,Math.Min(H-1,y-Y))*W)+Math.Max(0,Math.Min(W-1,x-X)))*4;}
            internal double Lum(int at){return (.299*Bytes[at+2]+.587*Bytes[at+1]+.114*Bytes[at])/255;}
            internal double Red(int at){return (Bytes[at+2]-.6*Bytes[at+1]-.4*Bytes[at])/255;}
        }
        // A spot must contrast against most directions of its skin neighborhood. A hard lighting edge
        // changes only half the ring. Check both luminance and excess redness at several face-relative sizes.
        private static double Score(Plane p,int x,int y,double radius,double[] luma,double[] red)
        {
            int at=p.At(x,y);
            if(p.Bytes[at+3]<238)return 0;
            double center=p.Lum(at),color=p.Red(at);
            int inner=Math.Max(1,(int)Math.Round(.24*radius));
            double ll=0,rr=0;
            for(int i=0;i<4;i++){
                int n=p.At(x+(i==0?inner:i==1?-inner:0),y+(i==2?inner:i==3?-inner:0));ll+=p.Lum(n);rr+=p.Red(n);
            }
            center=.58*center+.105*ll;color=.58*color+.105*rr;
            for(int i=0;i<Directions;i++){
                int n=p.At(x+(int)Math.Round(U[i]*radius),y+(int)Math.Round(V[i]*radius));
                if(p.Bytes[n+3]<238)return 0;
                luma[i]=p.Lum(n);red[i]=p.Red(n);
            }
            Array.Sort(luma);Array.Sort(red);
            // Use the inner half of the ring distribution to tolerate a few neighboring
            // freckles. A lighting boundary still fails the lower-quartile contrast check.
            double dark=luma[3]-center,redness=color-red[8];
            double brightnessNoise=luma[8]-luma[3],colorNoise=red[8]-red[3];
            double darkSignal=dark-.028-.85*brightnessNoise;
            double redSignal=redness-.030-.85*colorNoise;
            double signal=Math.Max(darkSignal,redSignal)+Math.Max(0,Math.Min(darkSignal,redSignal))*.36;
            if(signal<=.014)return signal;
            // Shadows alongside the bridge can be darker than the entire inner
            // ring. A wider ring reveals the continuing shade. Brown/red pigment
            // gains chroma against its own surrounding skin, even when luminance
            // alone is ambiguous. Neutral marks still qualify on monochrome skin.
            for(int i=0;i<Directions;i++){
                int n=p.At(x+(int)Math.Round(1.75*U[i]*radius),y+(int)Math.Round(1.75*V[i]*radius));
                luma[i]=p.Lum(n);red[i]=p.Red(n);
            }
            Array.Sort(luma);Array.Sort(red);
            double wideRed=color-red[6];
            double openShade=Math.Max(0,(luma[8]-luma[1])*.5-(luma[5]-center)*.3);
            return signal+Math.Max(-.025,Math.Min(.06,wideRed*.75))-
                Math.Max(0,openShade-Math.Max(0,wideRed));
        }
        private static double RepairRadius(Plane plane,int x,int y,double searchRadius,double[] widths)
        {
            int origin=plane.At(x,y);
            double center=plane.Lum(origin),red=plane.Red(origin);
            for(int i=0;i<Directions;i++){
                int edge=plane.At(x+(int)Math.Round(U[i]*searchRadius),y+(int)Math.Round(V[i]*searchRadius));
                double darkDifference=plane.Lum(edge)-center,redDifference=red-plane.Red(edge);
                bool dark=darkDifference>=redDifference;
                double threshold=.78*Math.Max(darkDifference,redDifference);
                widths[i]=searchRadius;
                if(threshold<.018)continue;
                for(int distance=1;distance<searchRadius;distance++){
                    int k=plane.At(x+(int)Math.Round(U[i]*distance),y+(int)Math.Round(V[i]*distance));
                    double recovered=dark?plane.Lum(k)-center:red-plane.Red(k);
                    if(recovered>=threshold){widths[i]=distance;break;}
                }
            }
            Array.Sort(widths);
            // The brush is opaque over its central area and feathered outside it.
            return Math.Max(2.15,1.38*widths[7]);
        }
        // A dark, elongated mark can peak at one end. Trace its connected pigment
        // against the surrounding skin before centering a feathered repair on it.
        private static void FitPigment(Plane p,PortraitSpot spot,int width,int height,double breadth)
        {
            int shortEdge=Math.Min(width,height);
            double initial=spot.radius*shortEdge;
            int cx=(int)Math.Round(spot.x*(width-1)),cy=(int)Math.Round(spot.y*(height-1));
            double ring=Math.Max(initial*1.65,Math.Max(4.5,spot.SearchRadius*1.3));
            var skin=new double[Directions];
            for(int i=0;i<Directions;i++)skin[i]=p.Lum(p.At(cx+(int)Math.Round(ring*U[i]),cy+(int)Math.Round(ring*V[i])));
            Array.Sort(skin);
            double background=(skin[5]+skin[6])*.5;
            double contrast=background-p.Lum(p.At(cx,cy));
            if(contrast<.060)return;
            double threshold=Math.Max(.024,Math.Max(.24*contrast,.8*(skin[8]-skin[3])));
            // An off-center seed may lie close to a pointed end. Follow the long
            // axis beyond the sampling ring, up to the face's accepted repair size.
            int edge=(int)Math.Ceiling(Math.Max(ring,.085*breadth));
            int side=2*edge+1;
            var seen=new bool[side*side];var queue=new int[side*side];
            int start=edge*side+edge,head=0,count=1;
            queue[0]=start;seen[start]=true;
            double sum=0,sumX=0,sumY=0;
            while(head<count){
                int pos=queue[head++],x=pos%side,y=pos/side;
                if(x==0||y==0||x==side-1||y==side-1)return; // Connected lighting edge.
                double weight=background-p.Lum(p.At(cx+x-edge,cy+y-edge));
                sum+=weight;sumX+=(x-edge)*weight;sumY+=(y-edge)*weight;
                for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){
                    int next=pos+dy*side+dx;
                    if(seen[next])continue;
                    seen[next]=true;
                    if(background-p.Lum(p.At(cx+x-edge+dx,cy+y-edge+dy))>=threshold)queue[count++]=next;
                }
            }
            if(count<9)return;
            double ox=sumX/sum,oy=sumY/sum;
            var distances=new double[count];
            for(int i=0;i<count;i++){
                double dx=queue[i]%side-edge-ox,dy=queue[i]/side-edge-oy;
                distances[i]=Math.Sqrt(dx*dx+dy*dy);
            }
            Array.Sort(distances);
            double reach=distances[(int)(.98*(count-1))]+.55;
            if(reach<2.3||count<.28*Math.PI*reach*reach)return;
            double fitted=Math.Max(initial,1.64*reach);
            if(fitted>.068*breadth)return;
            spot.x=Q((cx+ox)/(width-1d));spot.y=Q((cy+oy)/(height-1d));
            spot.radius=Q(fitted/shortEdge);
        }
        private static bool Overlap(PortraitSpot a,PortraitSpot b,int width,int height)
        {
            double dx=(a.x-b.x)*(width-1),dy=(a.y-b.y)*(height-1);
            double gap=(a.radius+b.radius)*Math.Min(width,height);
            return dx*dx+dy*dy<gap*gap;
        }
        // Wide brushes on a curved cast shadow sometimes find a bright ring on
        // three sides. Reject a continuous dark channel out through the fourth.
        private static bool OpenShadow(Plane p,PortraitSpot spot,int width,int height,double breadth)
        {
            double radius=spot.radius*Math.Min(width,height);
            if(radius<.030*breadth)return false;
            int cx=(int)Math.Round(spot.x*(width-1)),cy=(int)Math.Round(spot.y*(height-1));
            double center=p.Lum(p.At(cx,cy));
            bool previousDark=false;
            for(int i=0;i<=Directions;i++){
                int ray=i%Directions;
                int outer=p.At(cx+(int)Math.Round(radius*2*U[ray]),cy+(int)Math.Round(radius*2*V[ray]));
                bool dark=p.Lum(outer)<center-.025;
                // Two neighboring outer samples share an exit from the ring;
                // the inner part of the channel can bend around the nose.
                if(previousDark&&dark)for(int j=-2;j<=1;j++){
                    int k=(i+j+Directions)%Directions;
                    int inner=p.At(cx+(int)Math.Round(radius*.85*U[k]),cy+(int)Math.Round(radius*.85*V[k]));
                    if(p.Lum(inner)<=center+.025)return true;
                }
                previousDark=dark;
            }
            return false;
        }
        // A smile crease can be dark relative to a surrounding ring even where the
        // central pixel is the darkest part. A fold may taper on one side of
        // the candidate. Follow its darker end past the edge of the brush.
        private static bool FollowsCrease(Plane plane,PortraitSpot spot,int width,int height)
        {
            double r=spot.radius*Math.Min(width,height);
            double x=spot.x*(width-1),y=spot.y*(height-1);
            for(int axis=0;axis<24;axis++){
                double angle=axis*Math.PI/12,dx=Math.Cos(angle)*r,dy=Math.Sin(angle)*r;
                double coreFloor;
                double core=TroughContrast(plane,x,y,-dy,dx,out coreFloor);
                if(core<.045)continue;
                double threshold=Math.Max(.045,.25*core);
                int continuous=0;
                for(int step=0;step<4;step++){
                    double t=.65+.48*step,floor;
                    double depth=TroughContrast(plane,x+t*dx,y+t*dy,-dy,dx,out floor);
                    // A lit crease can grow brighter along its length while
                    // retaining a large fraction of the original cross-contrast.
                    if(depth>=threshold && floor<coreFloor+Math.Max(.07,.55*core))continuous++;
                }
                if(continuous>=3)return true;
            }
            return false;
        }
        private static double TroughContrast(Plane plane,double x,double y,double nx,double ny,out double floor)
        {
            floor=plane.Lum(plane.At((int)Math.Round(x),(int)Math.Round(y)));
            double offset=0;
            for(int lane=-2;lane<=2;lane++){
                double shift=.22*lane;
                double value=plane.Lum(plane.At((int)Math.Round(x+shift*nx),(int)Math.Round(y+shift*ny)));
                if(value<floor){floor=value;offset=shift;}
            }
            // Check both banks about the detected floor, even on a curved crease.
            double left=plane.Lum(plane.At((int)Math.Round(x+(offset-.83)*nx),(int)Math.Round(y+(offset-.83)*ny)));
            double right=plane.Lum(plane.At((int)Math.Round(x+(offset+.83)*nx),(int)Math.Round(y+(offset+.83)*ny)));
            return Math.Min(left,right)-floor;
        }
        // Stop a circular brush at the light ridge between two dark marks. A large
        // sampling ring can otherwise treat several freckles as one patch of pigment.
        private static bool FitBetweenFreckles(Plane p,PortraitSpot spot,int width,int height)
        {
            int shortEdge=Math.Min(width,height);
            double radius=spot.radius*shortEdge;
            if(radius<8)return true; // Too few samples to distinguish two peaks from a single edge.
            int cx=(int)Math.Round(spot.x*(width-1)),cy=(int)Math.Round(spot.y*(height-1));
            const int rays=24;
            var limits=new double[rays];
            double center=p.Lum(p.At(cx,cy));
            for(int i=0;i<rays;i++){
                double angle=2*Math.PI*i/rays,dx=Math.Cos(angle),dy=Math.Sin(angle);
                double peak=center;
                int ridge=0;
                limits[i]=radius;
                for(int d=1;d<=Math.Ceiling(radius);d++){
                    int x=cx+(int)Math.Round(dx*d),y=cy+(int)Math.Round(dy*d);
                    double luminance=p.Lum(p.At(x,y));
                    if(luminance>peak){peak=luminance;ridge=d;}
                    if(ridge>=2 && d-ridge>=Math.Max(2,radius*.14) && peak-center>.05 && peak-luminance>.05){
                        limits[i]=ridge;break;
                    }
                }
            }
            double bound=radius;
            for(int i=0;i<rays;i++)
                bound=Math.Min(bound,Math.Max(limits[i],limits[(i+1)%rays]));
            // A seed halfway across a ridge would leave a small circular hole in a
            // larger mark. Skip it so another, independently centered hit can qualify.
            if(bound<.5*radius)return false;
            if(bound<radius)spot.radius=Q(bound/shortEdge);
            return true;
        }
        internal static PortraitSpot[] Find(BitmapSource image,PortraitScene scene,int index,CancellationToken cancel)
        {
            return FindRegion(image,scene,index,"all",cancel);
        }
        internal static PortraitSpot[] FindRegion(BitmapSource image,PortraitScene scene,int index,string region,CancellationToken cancel)
        {
            var face=scene.Faces[index];var b=face.Box;
            int width=image.PixelWidth,height=image.PixelHeight;double breadth=Math.Min(b.w*width,b.h*height);
            if(region!="all"&&region!="left"&&region!="nose"&&region!="right")throw new ArgumentException("请选择人脸的查找范围。");
            Func<int,int,bool> inRegion=null;
            Func<int,int,bool> outerCheek=null;
            if(region!="all"){
                Func<int,Point> landmark=i=>new Point(face.Points[i].X*(width-1),face.Points[i].Y*(height-1));
                Point nose=landmark(4),eyes=landmark(33)+(landmark(263)-landmark(33))*.5;
                Vector across=landmark(263)-landmark(33);
                if(across.Length<1)return new PortraitSpot[0];
                across.Normalize();
                if(across.X<0)across=-across;
                Vector down=new Vector(-across.Y,across.X);
                if(Vector.Multiply(down,landmark(152)-eyes)<0)down=-down;
                double span=(landmark(454)-landmark(234)).Length;
                double length=(landmark(152)-eyes).Length;
                if(region=="left"||region=="right"){
                    double direction=region=="right"?1:-1;
                    double reach=Math.Max(direction*((landmark(454)-nose)*across),direction*((landmark(234)-nose)*across));
                    // A turned face projects the nose toward the far cheek. Measure the
                    // exposed cheek to its own outline instead of assuming facial symmetry.
                    // Use the midpoints of the eye corners; the subject's gaze is independent
                    // of head yaw. A broad cheek alone also occurs under hair on a frontal pose.
                    Point eyeA=landmark(33)+.5*(landmark(133)-landmark(33));
                    Point eyeB=landmark(263)+.5*(landmark(362)-landmark(263));
                    bool beyondEyes=direction*((eyeA-nose)*across)>0 && direction*((eyeB-nose)*across)>0;
                    if(beyondEyes && reach>.66*span)outerCheek=(x,y)=>{
                        var p=new Point(x,y);
                        double row=(p-eyes)*down,col=direction*((p-nose)*across);
                        return row>.03*length && row<.70*length && col>.46*span && col<.94*reach;
                    };
                }
                inRegion=(x,y)=>{
                    var p=new Point(x,y);
                    double row=Vector.Multiply(p-eyes,down),col=Vector.Multiply(p-nose,across);
                    if(row<-.05*length||row>.83*length)return false;
                    // Overlap the bridge and cheek searches along the side of the nose.
                    if(region=="nose")return Math.Abs(col)<=.18*span;
                    // Exclude the ear/temple strip. Raised frames reach past the cheekbone here.
                    if(Math.Abs(col)>.46*span)return false;
                    return region=="left"?col<-.09*span:col>.09*span;
                };
            }
            if(breadth<52)return new PortraitSpot[0];
            int x0=Math.Max(0,(int)(b.x*width)),y0=Math.Max(0,(int)(b.y*height));
            int x1=Math.Min(width,(int)Math.Ceiling((b.x+b.w)*width)),y1=Math.Min(height,(int)Math.Ceiling((b.y+b.h)*height));
            var plane=new Plane{W=x1-x0,H=y1-y0,X=x0,Y=y0};
            plane.Bytes=new byte[checked(plane.W*plane.H*4)];
            var converted=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
            converted.CopyPixels(new Int32Rect(x0,y0,plane.W,plane.H),plane.Bytes,plane.W*4,0);
            int step=Math.Max(1,(int)(breadth/360));
            var radii=new[]{Math.Max(2,breadth*.006),Math.Max(2.8,breadth*.012),Math.Max(3.5,breadth*.022),Math.Max(4.2,breadth*.037)};
            var hits=new List<PortraitSpot>();var luma=new double[Directions];var red=new double[Directions];var widths=new double[Directions];
            for(int y=y0;y<y1;y+=step){
                cancel.ThrowIfCancellationRequested();
                for(int x=x0;x<x1;x+=step){
                    if(inRegion!=null&&!inRegion(x,y))continue;
                    double nx=x/(width-1d),ny=y/(height-1d);
                    if(!face.SpotArea.Value.Contains(nx,ny)||!face.SpotArea.Value.OutsideOrbits(nx,ny))continue;
                    double best=.014,r=0;
                    foreach(double s in radii){
                        double score=Score(plane,x,y,s,luma,red);
                        if(score>best+.004){best=score;r=s;}
                    }
                    if(r==0)continue;
                    double repair=RepairRadius(plane,x,y,r,widths);
                    var spot=new PortraitSpot{face=index,x=Q(nx),y=Q(ny),radius=Q(repair/Math.Min(width,height)),Score=best,SearchRadius=r};
                    if(SafeFootprint(scene,spot,width,height,false)&&!PortraitKeep.Overlaps(scene,spot))hits.Add(spot);
                }
            }
            var result=new List<PortraitSpot>();
            foreach(var s in hits.OrderByDescending(h=>h.Score)){
                if(scene.Spots.Any(other=>Overlap(s,other,width,height))||result.Any(other=>Overlap(s,other,width,height)))continue;
                FitPigment(plane,s,width,height,breadth);
                if(!FitBetweenFreckles(plane,s,width,height)||OpenShadow(plane,s,width,height,breadth)||
                    (face.SpotArea.Value.NearSmileFold(s.x,s.y)&&FollowsCrease(plane,s,width,height))||
                    !SafeFootprint(scene,s,width,height,false)||PortraitKeep.Overlaps(scene,s)||
                    scene.Spots.Any(other=>Overlap(s,other,width,height))||result.Any(other=>Overlap(s,other,width,height)))continue;
                double radius=s.radius*Math.Min(width,height);
                if(!face.SpotArea.Value.OutsideOrbits(s.x,s.y) || Enumerable.Range(0,Directions).Any(i=>
                    !face.SpotArea.Value.OutsideOrbits(s.x+radius*U[i]/width,s.y+radius*V[i]/height)))continue;
                result.Add(s);
                if(result.Count==24)break;
            }
            var pigment=new List<PortraitSpot>();
            if(region!="all" && breadth>=180){
                var sums=new SkinSums(plane,outerCheek!=null);
                pigment=FindBrownMarks(plane,sums,scene,index,width,height,breadth,inRegion,result,cancel);
                if(outerCheek!=null)
                    pigment.AddRange(FindCheekRelief(plane,sums,scene,index,width,height,breadth,outerCheek,result.Concat(pigment).ToArray(),cancel));
            }
            if(region=="all" && breadth>=150)
                pigment=FindForeheadMargin(converted,scene,index,breadth,result,cancel);
            result.AddRange(pigment);
            if(result.Count==0)return result.ToArray();
            // The same texture matcher used for the final repair can abstain. Remove suggestions
            // that did not produce a measurable repair on the analyzed image.
            var healed=SpotHealing.Apply(image,result.Select(s=>s.Stroke()).ToArray(),cancel,portraitHealing:true);
            var checkedImage=new FormatConvertedBitmap(healed,PixelFormats.Bgra32,null,0);
            var checkedBytes=new byte[plane.Bytes.Length];
            checkedImage.CopyPixels(new Int32Rect(x0,y0,plane.W,plane.H),checkedBytes,plane.W*4,0);
            var verified=result.Where(s=>{
                int cx=(int)Math.Round(s.x*(width-1)),cy=(int)Math.Round(s.y*(height-1)),extent=(int)Math.Ceiling(s.radius*Math.Min(width,height));
                double radius=s.radius*Math.Min(width,height);
                int changed=0;
                for(int y=cy-extent;y<=cy+extent;y++)for(int x=cx-extent;x<=cx+extent;x++){
                    if((x-cx)*(x-cx)+(y-cy)*(y-cy)>radius*radius)continue;
                    int k=plane.At(x,y);
                    if(Math.Max(Math.Abs(plane.Bytes[k]-checkedBytes[k]),Math.Max(Math.Abs(plane.Bytes[k+1]-checkedBytes[k+1]),Math.Abs(plane.Bytes[k+2]-checkedBytes[k+2])))>=3)changed++;
                }
                return changed>=3;
            });
            // Prefer the more visible footprint when two verified candidates have
            // similar contrast. Small high-contrast freckles can still rank first.
            var checkedSpots=verified.ToArray();
            var ranked=checkedSpots.Except(pigment).OrderByDescending(s=>s.Score*Math.Pow(s.radius,.15)).Take(12)
                .Concat(checkedSpots.Intersect(pigment)).ToArray();
            if(ranked.Length==0)return ranked;
            var guard=face.UnobstructedEyes?PortraitGuardCache.Get(image,face,cancel,true,false):null;
            var fringe=PortraitFringe.Find(image,face,cancel);
            // Apply obstruction review to the recommended set. A rejected lens
            // edge does not increase confidence in the next low-ranked chin pore.
            return ranked.Where(s=>{
                double radius=s.radius*Math.Min(width,height);
                if(ContinuousStrand(plane,s,width,height))return false;
                if(fringe!=null){
                    if(fringe.At(s.x*(width-1),s.y*(height-1))>.25)return false;
                }else if(face.SpotArea.Value.NearHiddenEye(s.x,s.y,radius/height))return false;
                if(guard!=null&&guard.HasLensBridge&&
                    guard.At((int)Math.Round(s.x*(width-1)),(int)Math.Round(s.y*(height-1)))<radius)return false;
                // The primary fold already passed the trough test during fitting.
                var area=face.SpotArea.Value;
                return area.NearSmileFold(s.x,s.y)||!area.NearSmileFold(s.x,s.y,1.55)||
                    !FollowsCrease(plane,s,width,height);
            }).OrderBy(s=>s.y).ThenBy(s=>s.x).ToArray();
        }
    }
}
