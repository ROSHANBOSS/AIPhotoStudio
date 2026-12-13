#if !STABLE
using System;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using System.Windows;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        private sealed class EyeShadowColour
        {
            // Upper lid and the lower rim of its eyebrow, in anatomical order.
            private static readonly int[] leftBand={33,160,159,158,133,55,65,52,53,46};
            private static readonly int[] rightBand={263,387,386,385,362,285,295,282,283,276};
            private sealed class Geometry
            {
                internal readonly PortraitRegion Band,Eye,Brow,InkEye;
                internal Geometry(FaceMesh face,bool left){
                    Band=new PortraitRegion(face,left?leftBand:rightBand,5,-.8);
                    Eye=new PortraitRegion(face,left?FaceMesh.LeftEye:FaceMesh.RightEye,2,2);
                    InkEye=new PortraitRegion(face,left?FaceMesh.LeftEye:FaceMesh.RightEye,1.2,.55);
                    Brow=left?face.Regions.Value.LeftBrow:face.Regions.Value.RightBrow;
                }
            }
            private static readonly ConditionalWeakTable<FaceMesh,Geometry> leftMasks=new ConditionalWeakTable<FaceMesh,Geometry>();
            private static readonly ConditionalWeakTable<FaceMesh,Geometry> rightMasks=new ConditionalWeakTable<FaceMesh,Geometry>();
            private readonly Geometry geometry;
            private readonly ColorSample skin;
            private readonly bool partial;
            private readonly Point[] lash=new Point[9];
            private readonly double span;
            private readonly Vector axis,up;

            internal EyeShadowColour(BitmapSource source,FaceMesh face,Frame frame,bool left)
            {
                partial=face.VerifiedParts;
                geometry=(left?leftMasks:rightMasks).GetValue(face,f=>new Geometry(f,left));
                int[] eye=left?FaceMesh.LeftEye:FaceMesh.RightEye;
                lash[0]=frame.P[eye[0]];
                for(int i=1;i<lash.Length;i++)lash[i]=frame.P[eye[eye.Length-i]];
                span=(lash[8]-lash[0]).Length;
                axis=(lash[8]-lash[0])/Math.Max(1,span);
                up=new Vector(-axis.Y,axis.X);
                if(Vector.Multiply(up,frame.Down)>0)up=-up;
                skin=ReadPoint(source,left?frame.Mid(116,123):frame.Mid(345,352));
            }

            internal void IncludeBand(int w,int h,ref int x0,ref int y0,ref int x1,ref int y1)
            {
                int l=0,t=0,r=w,b=h;
                geometry.Band.IntersectPixels(w,h,ref l,ref t,ref r,ref b);
                if(l>=r||t>=b)return;
                x0=Math.Min(x0,l);y0=Math.Min(y0,t);x1=Math.Max(x1,r);y1=Math.Max(y1,b);
            }

            internal void FadeInk(Strip tile,Point p,double x,double y,double liner,double mascara,PortraitAccessoryGuard glasses,ref ColorSample colour)
            {
                if(span<14||geometry.Band.At(x,y)<=0||geometry.InkEye.At(x,y)>.001||geometry.Brow.At(x,y)>.001)return;
                double t=Vector.Multiply(p-lash[0],axis)/span;
                if(t<=.015||t>=.985)return;
                double d2=span*span;
                Vector away=new Vector();
                for(int j=1;j<lash.Length;j++){
                    Vector v=lash[j]-lash[j-1],q=p-lash[j-1];
                    double u=Math.Max(0,Math.Min(1,Vector.Multiply(q,v)/Math.Max(1,v.LengthSquared)));
                    Vector delta=q-u*v;
                    if(delta.LengthSquared<d2){d2=delta.LengthSquared;away=delta;}
                }
                double d=Math.Sqrt(d2);
                if(d>.32*span||d<1.3||Vector.Multiply(away,up)<=0)return;
                double safety=1;
                if(glasses!=null&&(glasses.HasLensBridge||glasses.PartialBridge)){
                    // Colour stays in place. Test the jewellery contour, excluding
                    // the extra clearance used to move the eye under a lens.
                    double edge=glasses.PigmentClearance((int)p.X,(int)p.Y);
                    safety=Fade((edge-.011*span)/Math.Max(1.6,.057*span));
                    if(safety<=0)return;
                }
                double r=Math.Max(1,.03*span);
                var center=new Point(p.X-.5,p.Y-.5);
                Point a=center+r*axis,b=center-r*axis,c=center+2.2*r*up;
                double low=colour.Y;
                double left=tile.Lum(a.X,a.Y),right=tile.Lum(b.X,b.Y);
                double along=.5*(left+right);
                double above=tile.ShadeMean(c.X,c.Y,.65*r),distance=d/span;
                // Dense roots can occupy the first two samples. Use a small bank of
                // points above the lid and trim isolated sparkle or a white stripe.
                var far=center+4.8*r*up;
                Point f1=far+1.3*r*axis,f2=far-1.3*r*axis;
                double u0=tile.ShadeMean(far.X,far.Y,.58*r),u1=tile.Lum(f1.X,f1.Y),u2=tile.Lum(f2.X,f2.Y);
                double median=u0+u1+u2-Math.Max(u0,Math.Max(u1,u2))-Math.Min(u0,Math.Min(u1,u2));
                // The cheek point can lie on the shadowed edge of a turned face.
                // Let a well-supported lighter lid set the upper bound in that case.
                double limit=Math.Max(1.10*skin.Y,Math.Min(.38,Math.Max(.12,median)));
                double surround=Math.Min(limit,.44*median+.34*above+.22*u0);
                // Contrast scales with local exposure, especially for low-key B&W
                // portraits. A dark unbroken base is liner, isolated ridges are lashes.
                double light=Math.Max(.075,Math.Min(.45,Math.Max(surround,along)));
                double ridge=Fade((along-low-.025*light)/(.22*light))*
                    (.35+.65*Fade((Math.Min(left,right)-low)/(.16*light)));
                double supported=Fade((surround-low-.022*light)/(.32*light));
                double near=Fade((.159-distance)/.078)*supported*(1-.74*ridge);
                double strand=Fade((distance-.025)/.056)*Fade((.32-distance)/.127)*
                    Math.Max(ridge,.70*supported*Fade((.67*light-low)/(.48*light)));
                double local=Math.Max(surround,Math.Min(limit,along));
                double strength=safety*Math.Max(liner*near,mascara*strand)*Fade((local-low-.03*light)/(.34*light))*Fade((.62-low)/.30);
                strength*=Fade((t-.015)/.105)*Fade((.985-t)/.105)*Fade((d-1.3)/Math.Max(1,.015*span));
                if(strength<=0)return;
                // A painted root continues along the lid. Isolated thin
                // lashes have brighter gaps beside them at both scales.
                var farLeft=center+2.2*r*axis;var farRight=center-2.2*r*axis;
                double second=.5*(tile.Lum(farLeft.X,farLeft.Y)+tile.Lum(farRight.X,farRight.Y));
                double dense=Fade((surround-.62*along-.38*second-.035*light)/(.24*light));
                double isolated=ridge*(1-dense)*Fade((Math.Min(left,right)-low-.03*light)/(.18*light));
                strength*=1-.84*isolated;
                double core=dense*Fade((.17-distance)/.08);
                double lift=strength*Math.Min(.22+.033*core,(.69+.17*core)*(local-low));
                // Take the local hue from the lid instead of tinting every brightened
                // strand grey. Bound chroma on dark, low-signal cheek samples.
                var hue=new ColorSample(tile.Value(far.X,far.Y,0),tile.Value(far.X,far.Y,1),tile.Value(far.X,far.Y,2));
                hue.Mix(skin,.45);
                double chroma=Math.Min(.34,lift/Math.Max(.18,hue.Y));
                double rDiff=hue.R-hue.G,bDiff=hue.B-hue.G;
                chroma/=Math.Sqrt(1+chroma*chroma*(rDiff*rDiff+bDiff*bDiff)/(.043*.043));
                colour.R+=lift+chroma*(hue.R-hue.Y);
                colour.G+=lift+chroma*(hue.G-hue.Y);
                colour.B+=lift+chroma*(hue.B-hue.Y);
            }

            internal void FadeAt(Point p,double x,double y,double strength,PortraitAccessoryGuard glasses,ref ColorSample colour)
            {
                double coverage=geometry.Band.At(x,y);
                if(coverage<=0)return;
                double guard=Math.Max(geometry.Eye.At(x,y),geometry.Brow.At(x,y));
                if(guard>=.025)return;
                coverage*=Fade(1-guard/.025);
                // A rim crossing the lid and a fingertip beside the inner
                // corner are not original eyeshadow, even when strongly tinted.
                if(partial){
                    double t=Vector.Multiply(p-lash[0],axis)/Math.Max(1,span);
                    coverage*=Fade((1.04-t)/.10)*Fade((t+.04)/.10);
                }
                if(glasses!=null&&(glasses.HasLensBridge||glasses.PartialBridge))
                    coverage*=Fade((glasses.PigmentClearance((int)p.X,(int)p.Y)-.011*span)/Math.Max(1.6,.057*span));
                if(coverage<=0)return;
                double light=colour.Y;
                double scale=Math.Min(1.6,light/Math.Max(.04,skin.Y));
                var target=new ColorSample(light+scale*(skin.R-skin.Y),light+scale*(skin.G-skin.Y),light+scale*(skin.B-skin.Y));
                double chroma=Math.Max(Math.Abs(target.R-colour.R),Math.Abs(target.B-colour.B));
                double weight=strength*coverage*.86*Fade((chroma-.032)/.105)*Fade((light-.025)/.13);
                // Removing makeup must not import a stronger colour cast from
                // a backlit cheek, a highlight or hair across a turned face.
                double cr=colour.R-colour.G, cb=colour.B-colour.G;
                double tr=target.R-target.G, tb=target.B-target.G;
                double local=Math.Sqrt(cr*cr+cb*cb), reference=Math.Sqrt(tr*tr+tb*tb);
                double budget=local*.94;
                if(reference>budget)
                    target.Mix(new ColorSample(light,light,light),1-budget/reference);
                double dr=(target.R-target.G)-cr, db=(target.B-target.G)-cb;
                double excursion=weight*Math.Sqrt(dr*dr+db*db);
                // Smooth shoulder in chroma, keeping the original lid luminance.
                weight/=Math.Sqrt(1+excursion*excursion/(.049*.049));
                colour.Mix(target,weight);
            }
        }
    }
}
#endif
