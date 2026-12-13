#if !STABLE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        private static BitmapSource ApplyMatureDetail(BitmapSource source,PortraitScene scene,IDictionary<string,double> values,
            LocalEdits.AreaMark[] marks,CancellationToken cancel)
        {
            int w=source.PixelWidth,h=source.PixelHeight;
            for(int index=0;index<scene.Faces.Length;index++){
                double amount=Amount(values,PortraitControls.Key(index,"skin_mature_detail"));
                if(amount<=0)continue;
                var face=scene.Faces[index];
                var f=new Frame(face,w,h,new double[PortraitControls.Keys.Length]);
                var peers=scene.Faces.Where(o=>o!=face).ToArray();
                var saved=scene.KeepMarks.Where(m=>m.face==index).ToArray();
                var keep=saved.Length==0?null:new PortraitKeep.Field(saved,(double)w/h);
                var brush=marks==null||marks.Length==0?null:new FaceWarpGuard(marks,w,h,.5,cancel);
                Point forehead=f.Mid(10,9)-.07*f.Height*f.Down;
                Point leftCheek=f.Mid(116,205),rightCheek=f.Mid(345,425);
                Point leftEye=f.Mid(33,133),rightEye=f.Mid(263,362);
                double leftSpan=(f.P[33]-f.P[133]).Length,rightSpan=(f.P[263]-f.P[362]).Length;
                var box=face.Box;
                int left=Math.Max(0,(int)Math.Floor((box.x-.09*box.w)*w)),top=Math.Max(0,(int)Math.Floor((box.y-.22*box.h)*h));
                int right=Math.Min(w,(int)Math.Ceiling((box.x+1.09*box.w)*w)),bottom=Math.Min(h,(int)Math.Ceiling((box.y+box.h)*h));
                if(right-left<8||bottom-top<8)continue;
                var bounds=new Int32Rect(left,top,right-left,bottom-top);
                var cropped=new CroppedBitmap(source,bounds);cropped.Freeze();
                var regions=face.Regions.Value;
                Func<int,int,double> coverage=(x,y)=>{
                    int px=x+left,py=y+top;
                    Point p=new Point(px+.5,py+.5);
                    double brow=Oval(p,forehead,f.Axis,f.Down,.40*f.Breadth,.22*f.Height);
                    double cheek=Math.Max(Oval(p,leftCheek,f.Axis,f.Down,.21*f.Breadth,.17*f.Height),
                        Oval(p,rightCheek,f.Axis,f.Down,.21*f.Breadth,.17*f.Height));
                    double a=Math.Max(brow,cheek);
                    if(a<=0)return 0;
                    double nx=p.X/w,ny=p.Y/h;
                    double eye=Math.Max(Oval(p,leftEye,f.Axis,f.Down,.67*leftSpan,.33*leftSpan),
                        Oval(p,rightEye,f.Axis,f.Down,.67*rightSpan,.33*rightSpan));
                    double protectedParts=Math.Max(eye,Math.Max(regions.Lips.At(nx,ny),Math.Max(regions.LeftBrow.At(nx,ny),regions.RightBrow.At(nx,ny))));
                    a*=Fade(1-3.5*protectedParts);
                    if(a<=0)return 0;
                    foreach(var other in peers)if(other.Regions.Value.Guard.At(nx,ny)>.01)return 0;
                    if(keep!=null)a*=keep.SkinWeight(nx,ny);
                    if(brush!=null){double dx=1,dy=0;brush.Limit(px,py,ref dx,ref dy);a*=dx;}
                    return a;
                };
                var repaired=StudioFinish.Apply(cropped,"matureSkin",100*amount,coverage,null,cancel,Math.Min(w,h));
                var output=new WriteableBitmap(source);
                int stride=bounds.Width*8;
                for(int y=0;y<bounds.Height;y+=32){
                    cancel.ThrowIfCancellationRequested();
                    int n=Math.Min(32,bounds.Height-y);
                    var data=new ushort[checked(n*bounds.Width*4)];
                    repaired.CopyPixels(new Int32Rect(0,y,bounds.Width,n),data,stride,0);
                    output.WritePixels(new Int32Rect(left,top+y,bounds.Width,n),data,stride,0);
                }
                output.Freeze();source=output;
            }
            return source;
        }
    }
}
#endif
