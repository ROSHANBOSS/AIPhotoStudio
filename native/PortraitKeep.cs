using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static class PortraitKeep
    {
        internal const int Limit=96;
#if !STABLE
        // In this stationary combination the acne pass feeds a second colour
        // estimate. Applying the keep twice would alter that estimate outside
        // the painted circle. Geometry and other workflows retain their masks
        // in source coordinates at the appropriate stage instead.
        internal static PortraitSpot[] AtFinish(PortraitScene scene,IDictionary<string,double> values)
        {
            if(scene.Faces.Length!=1||scene.KeepMarks.Length==0)return null;
            double focus,soft,guard;
            if(!values.TryGetValue("portrait_p1_pigment_focus",out focus)||focus<=0||
               !values.TryGetValue("portrait_p1_pigment_soft",out soft)||soft<=0||
               !values.TryGetValue("portrait_p1_pigment_guard",out guard)||guard<=0)return null;
            foreach(var item in values){
                if(item.Value==0)continue;
                string suffix=PortraitControls.Suffix(item.Key);
                if(suffix==null||suffix.StartsWith("pigment_",StringComparison.Ordinal))continue;
                switch(suffix){
                    case "acne_red":case "acne_relief":case "smooth":case "skin_texture_keep":
                    case "selfie_fill":case "light":case "redness":case "even":case "skin_relief":break;
                    default:return null;
                }
            }
            return scene.KeepMarks;
        }
        internal static void Restore(PortraitSpot[] marks,BitmapSource original,WriteableBitmap output,CancellationToken token,double feather)
        {
            int w=output.PixelWidth,h=output.PixelHeight;
            var field=new Field(marks,(double)w/h,feather);
            var left=Enumerable.Repeat(w,h).ToArray();
            var right=new int[h];
            // Unite row extents so intersecting marks feather only once.
            foreach(var mark in marks){
                double radius=mark.radius*Math.Min(w,h)*field.Extent;
                int x0=Math.Max(0,(int)Math.Floor(mark.x*w-radius));
                int x1=Math.Min(w,(int)Math.Ceiling(mark.x*w+radius));
                int y0=Math.Max(0,(int)Math.Floor(mark.y*h-radius));
                int y1=Math.Min(h,(int)Math.Ceiling(mark.y*h+radius));
                for(int y=y0;y<y1;y++){
                    left[y]=Math.Min(left[y],x0);right[y]=Math.Max(right[y],x1);
                }
            }
            var src=new ushort[4*w];var dst=new ushort[4*w];
            for(int y=0;y<h;y++){
                if(right[y]<=left[y])continue;
                token.ThrowIfCancellationRequested();
                var row=new Int32Rect(left[y],y,right[y]-left[y],1);
                original.CopyPixels(row,src,row.Width*8,0);
                output.CopyPixels(row,dst,row.Width*8,0);
                for(int k=0;k<row.Width;k++){
                    double amount=field.SkinWeight((row.X+k+.5)/w,(y+.5)/h);
                    if(amount>=1)continue;
                if(feather>0&&amount>0){
                    // The gain and the feather may both rise along the same
                    // edge. Taper large lifts in the middle of the band only.
                    int i=4*k;
                    double gain=(.299*(dst[i]-src[i])+.587*(dst[i+1]-src[i+1])+.114*(dst[i+2]-src[i+2]))/65535;
                    double strong=PortraitRegion.Ease((gain-.027)/.056)*PortraitRegion.Ease((feather-.55)/.30);
                    amount*=1-1.35*strong*amount*(1-amount);
                }
                    for(int c=0;c<3;c++){
                        int i=k*4+c;
                        dst[i]=(ushort)Math.Round(src[i]+(dst[i]-src[i])*amount);
                    }
                }
                output.WritePixels(row,dst,row.Width*8,0);
            }
        }
#endif
        internal static bool Safe(PortraitScene scene,PortraitSpot mark)
        {
            if(mark==null||mark.face<0||mark.face>=scene.Faces.Length||!(mark.x>=0&&mark.x<=1&&mark.y>=0&&mark.y<=1&&mark.radius>0))return false;
            var face=scene.Faces[mark.face];
            double aspect=face.Aspect,r=mark.radius*Math.Min(1,aspect);
            double faceSize=Math.Min(face.Box.w*aspect,face.Box.h);
            double outline=face.Regions.Value.Outline.At(mark.x,mark.y);
            if(r<.008*faceSize||r>.13*faceSize||
                (outline<.70&&(outline<.12||!face.SpotArea.Value.Forehead(mark.x,mark.y))&&!face.SpotArea.Value.DrawnForehead(mark.x,mark.y)))return false;
            foreach(var other in scene.Faces.Where(f=>f!=face))
            {
                var b=other.Box;
                if(mark.x+r/aspect<b.x||mark.x-r/aspect>b.x+b.w||mark.y+r<b.y||mark.y-r>b.y+b.h)continue;
                // The box is conservative for overlapping people. An uncertain mark stays editable in the draft.
                return false;
            }
            return true;
        }
        internal static bool Overlaps(PortraitScene scene,PortraitSpot repair)
        {
            double aspect=scene.Faces[repair.face].Aspect;
            foreach(var mark in scene.KeepMarks){
                if(mark.face!=repair.face)continue;
                double dx=(mark.x-repair.x)*aspect,dy=mark.y-repair.y,r=(mark.radius+repair.radius)*Math.Min(aspect,1);
                if(dx*dx+dy*dy<r*r)return true;
            }
            return false;
        }

        // Bucket the saved circles so skin rendering normally inspects none, even on a large portrait.
        internal sealed class Field
        {
            private const int Side=32;
            private readonly List<PortraitSpot>[] cells=new List<PortraitSpot>[Side*Side];
            private readonly double aspect,shortEdge;
            // Maintain the full original protected core. Only the extra
            // feather option changes the reach of the transition outside it.
            internal readonly double Extent;
            internal Field(PortraitSpot[] marks,double aspect,double feather=0)
            {
                Extent=1+Math.Min(1,Math.Max(0,feather))*1.2;
                this.aspect=aspect;shortEdge=Math.Min(aspect,1);
                foreach(var p in marks){
                    double r=p.radius*shortEdge*Extent;
                    int right=Cell(p.x+r/aspect),bottom=Cell(p.y+r);
                    for(int row=Cell(p.y-r);row<=bottom;row++)for(int col=Cell(p.x-r/aspect);col<=right;col++){
                        int index=row*Side+col;
                        if(cells[index]==null)cells[index]=new List<PortraitSpot>();
                        cells[index].Add(p);
                    }
                }
            }
            private static int Cell(double t){return Math.Max(0,Math.Min(Side-1,(int)Math.Floor(t*Side)));}
            internal double SkinWeight(double x,double y)
            {
                var candidates=cells[Cell(y)*Side+Cell(x)];if(candidates==null)return 1;
                double weight=1;
                foreach(var p in candidates){
                    double dx=(x-p.x)*aspect,dy=y-p.y,r=p.radius*shortEdge;
                    double distance=(dx*dx+dy*dy)/(r*r);
                    if(distance<=.64)return 0;
                    if(distance<Extent*Extent)weight=Math.Min(weight,PortraitRegion.Ease((Math.Sqrt(distance)-.8)*(Extent==1?5:1/(Extent-.8))));
                }
                return weight;
            }
        }
    }
}
