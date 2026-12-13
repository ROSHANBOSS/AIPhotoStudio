using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class LocalEdits
    {
        internal static bool FrequencyBrush(string kind)
        {
#if STABLE
            return false;
#else
            return kind=="dodge"||kind=="burn"||kind=="detailSoften"||
                   kind=="detailEnhance"||kind=="detailWarm"||kind=="detailCool"||kind=="detailErase";
#endif
        }

        // Independent soft coverage planes. One pass of a brush
        // contributes at most its flow, irrespective of pointer frequency.
        // A later pass builds up and a later eraser takes the old paint back.
        private sealed class FrequencyField
        {
            private readonly DetailBrush gain,shade,soften,enhance,warm,cool,guard;
            internal readonly int X,Y,Width,Height;
            internal FrequencyField(Stroke[] input,int w,int h,CancellationToken token)
            {
                Func<string,DetailBrush> field=kind=>{
                    if(!input.Any(s=>s.kind==kind&&s.strength>0))return null;
                    var strokes=input.Where(s=>s.kind==kind||s.kind=="erase"||kind!="protect"&&s.kind=="detailErase")
                        .Select(s=>s.kind=="erase"?new Stroke{kind="maskErase",radius=s.radius,points=s.points,strength=s.strength}:s).ToArray();
                    return new DetailBrush(strokes,w,h,token);
                };
                gain=field("dodge");shade=field("burn");
                soften=field("detailSoften");enhance=field("detailEnhance");
                warm=field("detailWarm");cool=field("detailCool");
                guard=field("protect");
                double left=w,top=h,right=-1,bottom=-1;
                foreach(var s in input.Where(s=>FrequencyBrush(s.kind)&&s.kind!="detailErase"&&s.strength>0)){
                    double r=s.radius*Math.Min(w,h);
                    foreach(var p in s.points){
                        double x=p.x*(w-1),y=p.y*(h-1);
                        left=Math.Min(left,x-r);right=Math.Max(right,x+r);
                        top=Math.Min(top,y-r);bottom=Math.Max(bottom,y+r);
                    }
                }
                X=Math.Max(0,(int)Math.Floor(left));
                Y=Math.Max(0,(int)Math.Floor(top));
                Width=Math.Max(0,Math.Min(w,(int)Math.Ceiling(right)+1)-X);
                Height=Math.Max(0,Math.Min(h,(int)Math.Ceiling(bottom)+1)-Y);
            }
            private static double At(DetailBrush brush,int x,int y)
            {
                return brush==null?0:brush.At(x,y,0,true);
            }
            internal void Row(BitmapSource image,int y,FrequencyRow row)
            {
                image.CopyPixels(new Int32Rect(X,y,Width,1),row.Data,8*Width,0);
                for(int i=0;i<Width;i++){
                    int x=X+i,p=i*4;
                    double usable=row.Data[p+3]==0?0:1-At(guard,x,y);
                    row.Tone[i]=usable*(At(gain,x,y)-At(shade,x,y));
                    row.Tint[i]=usable*(At(warm,x,y)-At(cool,x,y));
                    row.Texture[i]=usable*(At(enhance,x,y)-At(soften,x,y));
                    row.Y[i]=.299*row.Data[p]+.587*row.Data[p+1]+.114*row.Data[p+2];
                }
            }
        }

        private sealed class FrequencyRow
        {
            internal readonly ushort[] Data;
            internal readonly double[] Tone,Texture,Tint,Y;
            internal FrequencyRow(int n)
            {
                Data=new ushort[n*4];Tone=new double[n];Texture=new double[n];Tint=new double[n];Y=new double[n];
            }
            // Each neighbouring pair receives an equal and opposite luminance
            // change. This keeps the detail-only change centred on zero, even
            // at a feathered brush boundary. Never borrow outside the mask.
            internal double Pair(int i,FrequencyRow b,int j)
            {
                double a=Texture[i],other=b.Texture[j];
                if(a*other<=0)return 0;
                double d=Y[i]-b.Y[j];
                double edge=1-PortraitRegion.Ease((Math.Abs(d)-2600)/6100);
                return d*edge*Math.Sign(a)*Math.Min(Math.Abs(a),Math.Abs(other));
            }
        }

        private static BitmapSource FrequencyPass(BitmapSource input,Stroke[] strokes,CancellationToken token)
        {
            if(!strokes.Any(s=>FrequencyBrush(s.kind)&&s.kind!="detailErase"&&s.strength>0))return input;
            int w=input.PixelWidth,h=input.PixelHeight;
            var field=new FrequencyField(strokes,w,h,token);
            int n=field.Width;
            if(n==0||field.Height==0)return input;
            BitmapSource source=input.Format==PixelFormats.Rgba64?input:new FormatConvertedBitmap(input,PixelFormats.Rgba64,null,0);
            var result=new WriteableBitmap(source);
            var previous=new FrequencyRow(n);
            var current=new FrequencyRow(n);
            var next=new FrequencyRow(n);
            var pixel=new ushort[n*4];
            field.Row(source,field.Y,current);
            for(int y=field.Y;y<field.Y+field.Height;y++){
                token.ThrowIfCancellationRequested();
                bool below=y+1<field.Y+field.Height;
                if(below)field.Row(source,y+1,next);
                Array.Copy(current.Data,pixel,pixel.Length);
                for(int x=0;x<n;x++){
                    double texture=0;
                    if(current.Texture[x]!=0){
                        if(x>0)texture+=current.Pair(x,current,x-1);
                        if(x+1<n)texture+=current.Pair(x,current,x+1);
                        if(y>field.Y)texture+=current.Pair(x,previous,x);
                        if(below)texture+=current.Pair(x,next,x);
                    }
                    // Neutral grey shifts all channels equally. Signed light
                    // strokes never rescale the source pore contrast.
                    int delta=(int)Math.Round(7196*current.Tone[x]+.15*texture);
                    if(delta==0&&current.Tint[x]==0)continue;
                    int p=x*4;
                    int low=Math.Min(pixel[p],Math.Min(pixel[p+1],pixel[p+2]));
                    int high=Math.Max(pixel[p],Math.Max(pixel[p+1],pixel[p+2]));
                    delta=Math.Max(-low,Math.Min(65535-high,delta));
                    for(int c=0;c<3;c++)pixel[p+c]=(ushort)(pixel[p+c]+delta);
                    if(current.Tint[x]!=0){
                        // Move along a warm/cool opponent axis. Reduce the
                        // shift near the gamut boundary before applying it,
                        // so a saturated channel cannot bias luminance.
                        int tint=(int)Math.Round(3084*current.Tint[x]);
                        int room=tint>0?Math.Min(65535-pixel[p],pixel[p+2]):Math.Min(pixel[p],65535-pixel[p+2]);
                        int green=tint>0?pixel[p+1]:65535-pixel[p+1];
                        tint=Math.Sign(tint)*Math.Min(Math.Abs(tint),Math.Min(room,green*587/185));
                        pixel[p]=(ushort)(pixel[p]+tint);
                        pixel[p+1]=(ushort)(pixel[p+1]-(int)Math.Round(tint*185.0/587));
                        pixel[p+2]=(ushort)(pixel[p+2]-tint);
                    }
                }
                result.WritePixels(new Int32Rect(field.X,y,n,1),pixel,n*8,0);
                var old=previous;previous=current;current=next;next=old;
            }
            result.Freeze();
            return result;
        }
    }
}
