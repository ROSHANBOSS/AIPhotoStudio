#if !STABLE
using System;
using System.Windows;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        // Chin controls share the photographed tip as a pivot. A profile can project
        // the far-side jaw landmark straight onto it, so two independent translations
        // around landmarks 150 and 379 would also drag the tip sideways.
        private sealed class ChinShape
        {
            private readonly Point tip;
            private readonly Vector across,down;
            private readonly double breadth,gap,travel,scale,left,right;
            private double farSide;
            private readonly double raisedEdge;
            internal ChinShape(Frame frame,double width,double length)
            {
                tip=frame.P[152];across=frame.Axis;down=frame.Down;
                breadth=frame.Breadth;
                // Stop before the side of the jaw. On a turned head this
                // distance differs dramatically between the visible jaw and
                // a far-side drop which can emerge directly below the lips.
                left=Reach(-Vector.Multiply(frame.P[176]-tip,across));
                right=Reach(Vector.Multiply(frame.P[400]-tip,across));
                // On a roll a long earring continues vertically below its
                // attachment, not perpendicular to the facial axis. Return
                // before the projected raised jaw, even below the mesh.
                double roll=PortraitRegion.Ease((Math.Abs(across.Y)-.21)/.21);
                if(roll>0){
                    double sign=-Math.Sign(across.Y*across.X);
                    double endpoint=sign*(frame.P[sign<0?150:379].X-tip.X)/breadth;
                    double edge=Math.Max(.205,Math.Min(.35,endpoint+.012));
                    raisedEdge=sign*(roll*edge+(1-roll)*.55);
                }
                gap=Math.Max(1,Math.Min(.23*frame.Height,Vector.Multiply(tip-frame.P[17],down)));
                scale=1/(1+.207*width)-1;
                // Leave room for the compression above a shortened chin. The lip
                // and the tip both have a flat, fixed neighbourhood in this map.
                travel=Math.Min(.044*frame.Height,.27*gap)*length;
            }
            internal void LimitFarSide(PortraitAccessoryGuard guard,double turn)
            {
                // Test for a vertical attachment beneath the foreshortened
                // side of the chin, independently of the rolled facial axis.
                double sign=Math.Sign(turn*across.X);
                int hits=0;
                for(int i=0;i<9;i++){
                    int x=(int)(tip.X-sign*breadth*.116),y=(int)(tip.Y+(i-2)*.023*breadth);
                    if(guard.At(x,y)<.024*breadth)hits++;
                }
                if(hits>=6)farSide=sign;
            }
            private double Reach(double projected)
            {
                return Math.Min(.36,Math.Max(.085,1.95*projected/breadth+.015));
            }
            internal Vector Offset(Point p)
            {
                Vector delta=p-tip;
                double x=Vector.Multiply(delta,across);
                double reach=x<0?left:right;
                double side=PortraitRegion.Ease((1-Math.Abs(x)/(reach*breadth))/.54);
                if(side<=0)return new Vector();
                if(farSide!=0)side*=PortraitRegion.Ease((.062+farSide*delta.X/breadth)/.113);
                if(raisedEdge!=0)side*=PortraitRegion.Ease((Math.Abs(raisedEdge)-Math.Sign(raisedEdge)*delta.X/breadth)/.128);
                double y=Vector.Multiply(delta,down);
                double length=y<travel?PortraitRegion.Ease((y+.90*gap)/(.775*gap+travel)):
                    PortraitRegion.Ease((1.02*gap+travel-y)/(.895*gap));
                // Evaluate width at the donor height to compose the two operations
                // in a consistent order even when both controls are at the stops.
                double dy=-side*travel*length;
                double width=PortraitRegion.Ease((.93-Math.Abs(y+dy)/gap)/.695);
                double fromTip=x*PortraitRegion.Ease((Math.Abs(x)/breadth-.025)/.125);
                return side*width*scale*fromTip*across+dy*down;
            }
        }

        // Protect the full extent of the lips on a smile or profile. A circular
        // mask about the central seam misses the corners of a wide mouth.
        private sealed class JawMargin
        {
            private readonly Point center,tip,leftAla,rightAla;
            private readonly Vector across,down;
            private readonly double halfSpan,top,bottom,breadth;
            internal JawMargin(Frame f)
            {
                center=f.Mid(61,291);tip=f.P[152];breadth=f.Breadth;
                leftAla=f.P[98];rightAla=f.P[327];
                Vector span=f.P[291]-f.P[61];
                across=span.Length>1?span/span.Length:f.Axis;
                down=new Vector(-across.Y,across.X);
                if(Vector.Multiply(down,f.Down)<0)down=-down;
                double pad=Math.Max(5,.026*breadth);
                halfSpan=.5*span.Length+pad;
                top=Math.Min(0,Vector.Multiply(f.P[0]-center,down))-pad;
                bottom=Math.Max(0,Vector.Multiply(f.P[17]-center,down))+pad;
            }
            internal double Weight(Point p)
            {
                Vector delta=p-center;
                double x=Math.Max(0,Math.Abs(Vector.Multiply(delta,across))-halfSpan);
                double y=Vector.Multiply(delta,down);
                y=Math.Max(0,Math.Max(top-y,y-bottom));
                double lip=PortraitRegion.Ease(Math.Sqrt(x*x+y*y)/(.142*breadth));
                // The foreshortened jaw can project across the near nostril.
                double alar=Math.Min((p-leftAla).LengthSquared,(p-rightAla).LengthSquared);
                if(alar<.035*breadth*breadth)
                    lip*=PortraitRegion.Ease((Math.Sqrt(alar)/breadth-.039)/.148);
                return lip*PortraitRegion.Ease(((p-tip).Length/breadth-.032)/.135);
            }
        }
    }
}
#endif
