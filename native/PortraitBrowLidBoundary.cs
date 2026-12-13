#if !STABLE
using System;
using System.Windows;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        // A one-sided envelope in the photographed head frame. The far
        // eyebrow or eyelid can be severely foreshortened on a turned head.
        // Project every segment instead of assuming monotonically ordered x.
        private sealed class BrowLidBoundary
        {
            private const int Samples=128;
            private readonly double[] edge=new double[Samples+1];
            private readonly Vector across,normal,bridge;
            private readonly Point origin,root;
            private readonly double pad,strength,bridgeLength,rootRadius;
            private readonly bool movingBrow,heightOnly,protectRoot;

            internal BrowLidBoundary(Frame frame,int side,bool brow,double amount,bool height=false)
            {
                movingBrow=brow;strength=amount;
                Point[] p=frame.P;
                int outer=side==0?33:263,inner=side==0?133:362;
                double width=Math.Max(1,(p[outer]-p[inner]).Length);
                origin=frame.Mid(inner,outer);
                across=frame.Axis/width;
                normal=(brow?-frame.Down:frame.Down)/width;
                int[] rim=brow?(side==0?FaceMesh.LeftEye:FaceMesh.RightEye):
                    (side==0?FaceMesh.LeftBrow:FaceMesh.RightBrow);
                heightOnly=height;
                pad=height?.022+.68/width:.031+1.25/width;
                rootRadius=height?Math.Max(.074,4.96/width):Math.Max(.10+pad,5.1/width);
                for(int i=0;i<=Samples;i++){
                    double u=i*4d/Samples-2,high=Double.NegativeInfinity;
                    for(int j=0;j<rim.Length;j++){
                        Vector a=p[rim[j]]-origin,b=p[rim[(j+1)%rim.Length]]-origin;
                        double x=Vector.Multiply(a,across),dx=Vector.Multiply(b-a,across);
                        double t=Math.Abs(dx)<1e-7?0:Math.Min(1,Math.Max(0,(u-x)/dx));
                        high=Math.Max(high,Vector.Multiply(a+t*(b-a),normal)-.91*Math.Abs(u-x-dx*t));
                    }
                    edge[i]=high;
                }
                root=p[168];bridge=p[6]-root;
                bridgeLength=Math.Max(1,bridge.LengthSquared);
                // A profile can project its near canthus onto the bridge.
                // Do not run a second guard through the photographed eyelid.
                Point canthus=p[inner];
                double along=Math.Max(0,Math.Min(1,Vector.Multiply(canthus-root,bridge)/bridgeLength));
                protectRoot=!height||(canthus-root-along*bridge).Length>width*(rootRadius+.22);
            }
            internal double Weight(Point point)
            {
                Vector d=point-origin;
                double x=Math.Max(0,Math.Min(Samples,(Vector.Multiply(d,across)+2)*(Samples/4)));
                int i=Math.Min(Samples-1,(int)x);
                double gap=Vector.Multiply(d,normal)-edge[i]-(x-i)*(edge[i+1]-edge[i])-pad;
                double clear=PortraitRegion.Ease(gap/(movingBrow?.34:heightOnly?.14:.24));
                if(!movingBrow&&protectRoot&&clear>0){
                    Vector delta=point-root;
                    double t=Math.Max(0,Math.Min(1,Vector.Multiply(delta,bridge)/bridgeLength));
                    double distance2=(delta-t*bridge).LengthSquared*across.LengthSquared;
                    double fade=heightOnly?.22:.30;
                    if(distance2<(rootRadius+fade)*(rootRadius+fade))clear*=PortraitRegion.Ease((Math.Sqrt(distance2)-rootRadius)/fade);
                }
                return 1-strength*(1-clear);
            }
        }
    }
}
#endif
