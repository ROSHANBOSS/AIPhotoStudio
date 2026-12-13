#if !STABLE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static class PortraitSkinControls
    {
        internal static readonly string[] Keys = {
            "acne_red","acne_relief","eye_circle_color","eye_bag_shadow","forehead_lines","smile_lines",
            "skin_shine","skin_relief","skin_texture_keep","selfie_fill","skin_neck_match","skin_arm_match",
            "skin_reference_neck","neck_lines","skin_joint_shadow","mixed_light_cast","selfie_chroma_noise","skin_yellow_cast","skin_arm_local",
            "pigment_focus","skin_knee_shadow","skin_finger_detail","skin_crow_feet"
        };
        internal static readonly string[] Labels = {
            "红痘印与连片泛红","凸痘亮边与暗影","黑眼圈颜色","眼袋阴影","抬头纹","法令纹阴影",
            "额鼻油光","局部凹凸","毛孔与细纹保留","自拍阴影补光","面颈耳肤色协调","手臂与手部肤色协调",
            "颈部参考占比","颈纹阴影","肘腕与指根暗沉","混合光偏色","夜拍彩噪","局部偏黄","分区匹配手臂肤色",
            "顽固痘斑局部加强","膝部暗沉","指节纹理减淡","鱼尾纹阴影"
        };
        internal static bool BodyKey(string suffix){
            return suffix=="skin_arm_match"||suffix=="skin_joint_shadow"||suffix=="skin_arm_local"||
                suffix=="skin_knee_shadow"||suffix=="skin_finger_detail";
        }
        internal static bool RequiresBody(double[] v){return v[11]>0||v[14]>0||v[18]>0||v[20]>0||v[21]>0;}
        internal static bool HasKnee(BodyGeometry body,int side){
            if(!body.HasBone(23+side,25+side)||!body.HasBone(25+side,27+side)||
                body.Points[25+side].Visibility<.76)return false;
            // Bent forearms near the waist are sometimes reported as
            // folded legs. Do not offer a knee on an elbow projection.
            var knee=body.Points[25+side];var hip=body.Points[23+side];
            var shoulder=body.Points[11+side];
            double tx=hip.X-shoulder.X,ty=hip.Y-shoulder.Y;
            if((knee.X-hip.X)*tx+(knee.Y-hip.Y)*ty<.18*(tx*tx+ty*ty))return false;
            for(int arm=13;arm<=16;arm++){
                if(!body.Visible[arm])continue;
                var joint=body.Points[arm];
                double x=knee.X-joint.X,y=knee.Y-joint.Y;
                double u=hip.X-knee.X,v=hip.Y-knee.Y;
                if(x*x+y*y<.32*(u*u+v*v))return false;
            }
            return true;
        }
        internal static BodyGeometry MatchedBody(IDictionary<string,double> values,PortraitScene scene,int index,PersonDetectionDraft draft=null)
        {
            var body=BodyAssets.ResolveScene(values,draft);
            if(body==null)return null;
            var person=PhotoPeople.Describe(body,scene).FirstOrDefault(p=>p.faceIndex==index&&p.bodyIndex.HasValue);
            return person==null?null:body.Subjects[person.bodyIndex.Value];
        }
        internal static bool Available(IDictionary<string,double> values,PortraitScene scene,int faceIndex,string suffix,PersonDetectionDraft draft=null)
        {
            if(suffix=="skin_crow_feet")return scene.Faces[faceIndex].ClosedLids||scene.Faces[faceIndex].EyeVisible(0)||scene.Faces[faceIndex].EyeVisible(1);
            if(!BodyKey(suffix))return true;
            var body=MatchedBody(values,scene,faceIndex,draft);
            if(body==null)return false;
            if(suffix=="skin_knee_shadow")return HasKnee(body,0)||HasKnee(body,1);
            if(suffix=="skin_finger_detail")return body.HasPalm(0)||body.HasPalm(1);
            return body.HasBone(11,13)||body.HasBone(12,14)||body.HasBone(13,15)||body.HasBone(14,16);
        }
        internal static double[] Amounts(IDictionary<string,double> values,int face)
        {
            return Keys.Select(k=>{double v;return values.TryGetValue(PortraitControls.Key(face,k),out v)?v*.01:0;}).ToArray();
        }
    }

    // All frequencies are measured relative to the photographed face. The output stores
    // additive changes in luminance and two opponent colour channels, never donor pixels.
    internal sealed class PortraitSkinTone
    {
        private struct Tone
        {
            internal double Y,R,B;
            internal Tone(double y,double r,double b){Y=y;R=r;B=b;}
            internal static Tone Read(ushort[] data,int i)
            {
                double r=data[i]/65535.0,g=data[i+1]/65535.0,b=data[i+2]/65535.0;
                return new Tone(.299*r+.587*g+.114*b,r-g,b-g);
            }
            internal Tone Normalized(){return new Tone(Y,R/(Y+.15),B/(Y+.15));}
        }
        private sealed class Samples
        {
            readonly List<double> y=new List<double>(),r=new List<double>(),b=new List<double>();
            internal int Count{get{return y.Count;}}
            internal void Add(Tone t){t=t.Normalized();y.Add(t.Y);r.Add(t.R);b.Add(t.B);}
            internal Tone Reference()
            {
                y.Sort();r.Sort();b.Sort();
                return new Tone(y[y.Count/2],r[r.Count/2],b[b.Count/2]);
            }
        }
        private sealed class Plane
        {
            internal int Left,Top,W,H;
            internal double ScaleX,ScaleY;
            internal ushort[] Data;
            internal float[] Deltas;
            private readonly double[][] sums;
            internal Plane(BitmapSource source,Int32Rect rect,double scale)
            {
                Left=rect.X;Top=rect.Y;
                var crop=new CroppedBitmap(source,rect);
                BitmapSource small=scale<.998?(BitmapSource)new TransformedBitmap(crop,new ScaleTransform(scale,scale)):crop;
                if(small.Format!=PixelFormats.Rgba64)small=new FormatConvertedBitmap(small,PixelFormats.Rgba64,null,0);
                W=small.PixelWidth;H=small.PixelHeight;ScaleX=(double)W/rect.Width;ScaleY=(double)H/rect.Height;
                Data=new ushort[checked(W*H*4)];small.CopyPixels(Data,W*8,0);
                Deltas=new float[W*H*3];sums=new double[4][];
                for(int i=0;i<sums.Length;i++)sums[i]=new double[(W+1)*(H+1)];
            }
            internal Point ToSource(int x,int y){return new Point(Left+(x+.5)/ScaleX,Top+(y+.5)/ScaleY);}
            internal Tone At(int x,int y){return Tone.Read(Data,4*(Math.Max(0,Math.Min(H-1,y))*W+Math.Max(0,Math.Min(W-1,x))));}
            internal void Integrate(float[] mask,CancellationToken token)
            {
                int stride=W+1;
                for(int y=0;y<H;y++){
                    token.ThrowIfCancellationRequested();
                    double sw=0,sy=0,sr=0,sb=0;
                    for(int x=0;x<W;x++){
                        int i=y*W+x,j=(y+1)*stride+x+1;
                        Tone t=Tone.Read(Data,i*4);double w=mask[i];
                        sw+=w;sy+=w*t.Y;sr+=w*t.R;sb+=w*t.B;
                        sums[0][j]=sw+sums[0][j-stride];sums[1][j]=sy+sums[1][j-stride];
                        sums[2][j]=sr+sums[2][j-stride];sums[3][j]=sb+sums[3][j-stride];
                    }
                }
            }
            internal Tone Mean(int x,int y,int rad,Tone fallback)
            {
                int stride=W+1,left=Math.Max(0,x-rad),right=Math.Min(W,x+rad+1);
                int a=Math.Max(0,y-rad)*stride+left,b=a+right-left,c=Math.Min(H,y+rad+1)*stride+left,d=c+right-left;
                var w=sums[0];double mass=w[d]-w[b]-w[c]+w[a];
                if(mass<Math.Max(.01,.16*(right-left)*(d-b)/stride))return fallback;
                var yy=sums[1];var rr=sums[2];var bb=sums[3];
                return new Tone((yy[d]-yy[b]-yy[c]+yy[a])/mass,(rr[d]-rr[b]-rr[c]+rr[a])/mass,(bb[d]-bb[b]-bb[c]+bb[a])/mass);
            }
            internal void Store(int at,double dy,double dr,double db,double weight)
            {
                double dg=dy-.299*dr-.114*db;
                Deltas[3*at]=(float)((dg+dr)*weight);Deltas[3*at+1]=(float)(dg*weight);Deltas[3*at+2]=(float)((dg+db)*weight);
            }
            internal void Paint(BitmapSource source,WriteableBitmap output,Int32Rect rect,FaceMesh face,FaceMesh[] others,PortraitKeep.Field keep,
                FaceWarpGuard brush,Tone reference,CancellationToken token,bool arms,bool darkFace=false,bool limitLights=false,bool limitShadows=false,bool noiseFloor=false)
            {
                int w=source.PixelWidth,h=source.PixelHeight,stride=rect.Width*4;
                var row=new ushort[stride];var original=new ushort[stride];
                // The low-light pass deliberately fills a broader area than
                // spot removal. Exclude the photographed lip and brow contours
                // again at output resolution, including interpolation support.
                PortraitRegion lip=null,leftBrow=null,rightBrow=null;
                if(darkFace&&!arms){
                    lip=new PortraitRegion(face,new[]{61,185,40,39,37,0,267,269,270,409,291,375,321,405,314,17,84,181,91,146},5,6);
                    leftBrow=new PortraitRegion(face,FaceMesh.LeftBrow,5,6);
                    rightBrow=new PortraitRegion(face,FaceMesh.RightBrow,5,6);
                }
                for(int py=rect.Y;py<rect.Y+rect.Height;py++){
                    if((py&15)==0)token.ThrowIfCancellationRequested();
                    double sy=(py+.5-Top)*ScaleY-.5;
                    int iy=Math.Max(0,Math.Min(H-2,(int)Math.Floor(sy)));double ay=Clamp(sy-iy,0,1);
                    var strip=new Int32Rect(rect.X,py,rect.Width,1);
                    output.CopyPixels(strip,row,stride*2,0);source.CopyPixels(strip,original,stride*2,0);
                    bool changed=false;
                    for(int px=rect.X;px<rect.X+rect.Width;px++){
                        double sx=(px+.5-Left)*ScaleX-.5;int ix=Math.Max(0,Math.Min(W-2,(int)Math.Floor(sx)));
                        int i=(iy*W+ix)*3; // interpolation on the measured change field
                        double ax=Clamp(sx-ix,0,1);
                        if(Deltas[i]==0&&Deltas[i+1]==0&&Deltas[i+2]==0&&Deltas[i+3]==0&&Deltas[i+4]==0&&Deltas[i+5]==0&&
                           Deltas[i+3*W]==0&&Deltas[i+3*W+1]==0&&Deltas[i+3*W+2]==0&&
                           Deltas[i+3*W+3]==0&&Deltas[i+3*W+4]==0&&Deltas[i+3*W+5]==0)continue;
                        int o=(px-rect.X)*4;if(original[o+3]==0)continue;
                        double nx=(px+.5)/w,ny=(py+.5)/h;
                        bool overlap=false;
                        foreach(var other in others)if(other.Regions.Value.Guard.At(nx,ny)>.01){overlap=true;break;}
                        if(overlap)continue;
                        double weight=keep==null?1:keep.SkinWeight(nx,ny);
                        if(brush!=null){double dx=1,dy=0;brush.Limit(px,py,ref dx,ref dy);weight*=dx;}
                        var color=Tone.Read(original,o);
                        // Deep shadows have noisy individual RGB samples. Their confidence is
                        // already measured over a neighborhood in the change field.
                        if(!darkFace)weight*=Skin(color,reference,arms);
                        if(!arms){
                            var m=face.Regions.Value;
                            if(lip!=null)weight*=1-Math.Max(lip.At(nx,ny),Math.Max(leftBrow.At(nx,ny),rightBrow.At(nx,ny)));
                            weight*=1-Math.Max(Math.Max(m.LeftEye.At(nx,ny),m.RightEye.At(nx,ny)),Math.Max(m.Lips.At(nx,ny),Math.Max(m.LeftBrow.At(nx,ny),m.RightBrow.At(nx,ny))));
                        }
                        if(weight<=0)continue;
                        double neutral=0,ceiling=1;
                        if(limitLights||limitShadows){
                            const double room=180;
                            // Restrict the RGB correction as a vector. Independently clipping
                            // the top channel would turn coloured stage lighting chalky.
                            double gain=1;
                            for(int c=0;c<3;c++){
                                int j=i+c;
                                double d=((1-ax)*Deltas[j]+ax*Deltas[j+3])*(1-ay)+((1-ax)*Deltas[j+3*W]+ax*Deltas[j+3*W+3])*ay;
                                double step=d*weight*65535;
                                gain=Math.Min(gain,StudioFinish.HighlightGain(row[o+c],step));
                                if(noiseFloor)ceiling=Math.Min(ceiling,(65279-row[o+c]-room)/Math.Max(1,step));
                                if(noiseFloor&&step<0){
                                    // Keep a dark channel from dropping to black without
                                    // discarding the opposing colour corrections. A neutral
                                    // offset smaller than one output code preserves hue.
                                    double available=Math.Max(0,row[o+c]-512);
                                    neutral=Math.Max(neutral,Math.Min(room,-step-available));
                                    gain=Math.Min(gain,(available+room)/-step);
                                }
                                // A chroma edit can push the least exposed channel
                                // to zero. Scale the whole colour vector together.
                                if(limitShadows&&step<0)
                                    gain=Math.Min(gain,Math.Max(0,(row[o+c]-512)*.9/-step));
                            }
                            if(neutral>0)gain=Math.Min(gain,ceiling);
                            if(gain<=0)continue;
                            weight*=gain;
                        }
                        for(int c=0;c<3;c++){
                            int j=i+c;
                            double d=((1-ax)*Deltas[j]+ax*Deltas[j+3])*(1-ay)+((1-ax)*Deltas[j+3*W]+ax*Deltas[j+3*W+3])*ay;
                            int encoded=(int)Math.Round(Clamp(row[o+c]+d*weight*65535+neutral,0,65535));
                            if(encoded!=row[o+c]){row[o+c]=(ushort)encoded;changed=true;}
                        }
                    }
                    if(changed)output.WritePixels(strip,row,stride*2,0);
                }
            }
        }
        private readonly BitmapSource source;
        private readonly FaceMesh face;
        private readonly BodyGeometry body;
        private readonly BodyGeometry[] bystanders;
        private readonly Point[] p;
        private readonly Vector axis,down;
        private readonly int width,height;
        private readonly double fw,fh;
        private readonly double[] v;
        private readonly CancellationToken token;
        private Tone reference,neck,leftCheek,rightCheek,armReference;
        private bool hasNeck;
        private static double Ease(double t){return PortraitRegion.Ease(t);}
        private static double Clamp(double x,double lo,double hi){return Math.Max(lo,Math.Min(hi,x));}
        private bool RecoverShadows{get{return (v[9]>0||v[16]>0)&&reference.Y<.14;}}
        private static double Skin(Tone t,Tone reference,bool strict,bool darkFace=false)
        {
            var n=t.Normalized();
            double distance=Math.Abs(n.R-reference.R)+.75*Math.Abs(n.B-reference.B);
            double low=darkFace?Math.Max(.003,reference.Y*.12):Math.Max(.024,reference.Y*(strict?.29:.19));
            double shoulder=darkFace?Math.Max(.009,.31*reference.Y):.085;
            double weight=Ease((t.Y-low)/shoulder)*Ease((1.04-t.Y)/.10)*Ease(((strict?.50:.78)-distance)/(strict?.25:.38));
            double energy=reference.R*reference.R+reference.B*reference.B;
            if(strict&&energy>.015){
                // A pale shirt or a bright red sleeve can have a similar luminance but lacks
                // the direction and proportion of this person's two skin colour differences.
                double projection=(n.R*reference.R+n.B*reference.B)/energy;
                weight*=Ease((projection-.29)/.24)*Ease((2.22-projection)/.55);
            }
            return weight;
        }
        private double Ellipse(Point q,Point center,double rx,double ry)
        {
            Vector d=q-center;
            double u=Vector.Multiply(d,axis)/Math.Max(.01,rx),vv=Vector.Multiply(d,down)/Math.Max(.01,ry);
            return Ease((1-u*u-vv*vv)*2);
        }
        private static double Segment(Point q,Point a,Point b,double radius)
        {
            var d=b-a;
            double t=Clamp(Vector.Multiply(q-a,d)/Math.Max(.001,d.LengthSquared),0,1);
            return Ease((1-(q-a-t*d).LengthSquared/(radius*radius))*1.8);
        }
        private static Tone Blend(Tone a,Tone b,double v)
        {
            return new Tone(a.Y+(b.Y-a.Y)*v,a.R+(b.R-a.R)*v,a.B+(b.B-a.B)*v);
        }
        internal PortraitSkinTone(BitmapSource source,FaceMesh face,BodyGeometry body,BodyGeometry[] bystanders,double[] values,CancellationToken token)
        {
            this.source=source;this.face=face;this.body=body;this.bystanders=bystanders;this.token=token;v=values;
            width=source.PixelWidth;height=source.PixelHeight;
            p=face.Points.Select(n=>new Point(n.X*width,n.Y*height)).ToArray();
            axis=p[263]-p[33];axis.Normalize();down=new Vector(-axis.Y,axis.X);
            if(Vector.Multiply(p[152]-p[10],down)<0)down=-down;
            fw=(p[454]-p[234]).Length;fh=(p[152]-p[10]).Length;
        }
        private Int32Rect Clip(Rect rect)
        {
            rect.Intersect(new Rect(0,0,width,height));
            if(rect.IsEmpty)return Int32Rect.Empty;
            int x=(int)Math.Floor(rect.Left),y=(int)Math.Floor(rect.Top);
            return new Int32Rect(x,y,(int)Math.Ceiling(rect.Right)-x,(int)Math.Ceiling(rect.Bottom)-y);
        }
        private Point Mid(int a,int b){return p[a]+.5*(p[b]-p[a]);}
        private double Cheek(Point q,int side)
        {
            return Ellipse(q,Mid(side==0?123:352,side==0?207:427),.125*fw,.125*fh);
        }
        private bool profileNeck;
        private double NeckSupport(Point q)
        {
            if(!profileNeck)return Neck(q);
            Vector d=q-p[152]-neckOffset*axis-.175*fh*down;
            double tx=Vector.Multiply(d,axis)/(.325*fw),ty=Vector.Multiply(d,down)/(.303*fh);
            return Ease(1.25*(1-tx*tx-ty*ty));
        }
        private double neckOffset;
        // With a strong turn the point below the chin can be hair or background.
        // Project behind the jaw, only when the nose and chin confirm the turn.
        private double ProfileOffset()
        {
            if((v[10]<=0&&v[13]<=0)||fw<12)return 0;
            Point middle=Mid(234,454);
            double side=Vector.Multiply(middle-p[152],axis)/fw;
            double nose=Vector.Multiply(middle-p[1],axis)/fw;
            if(side*nose<=0)return 0;
            return fw*Clamp(1.24*side,-.92,.92)*Ease((Math.Abs(side)-.35)/.24)*Ease((Math.Abs(nose)-.43)/.21);
        }
        private double Neck(Point q){return Ellipse(q,p[152]+neckOffset*axis+.155*fh*down,.215*fw,.237*fh);}
        private double Ears(Point q)
        {
            return Math.Max(Ellipse(q,p[234]-.025*fw*axis+.05*fh*down,.075*fw,.12*fh),
                Ellipse(q,p[454]+.025*fw*axis+.05*fh*down,.075*fw,.12*fh));
        }
        private double Under(Point q,int side,bool bag)
        {
            if(!face.EyeVisible(side))return 0;
            int lid=side==0?145:374,outer=side==0?33:263,inner=side==0?133:362;
            double span=(p[inner]-p[outer]).Length;
            double below=Vector.Multiply(q-p[lid],down)/Math.Max(1,span);
            return Ellipse(q,p[lid]+(bag?.37:.28)*span*down,.67*span,(bag?.26:.29)*span)*Ease((below-.08)/.13);
        }
        // Check thin lines fanning away from the visible outer canthus.
        // A crease needs lighter banks in several adjacent cross-sections.
        private double LateralCrease(Plane plane,Point q,int x,int y,int radius,Tone fine)
        {
            if(fw<110)return 0;
            int side=Vector.Multiply(q-p[1],axis)<0?0:1;
            if(!face.ClosedLids&&!face.EyeVisible(side))return 0;
            Point outer=p[side==0?33:263],inner=p[side==0?133:362];
            Vector outwards=side==0?-axis:axis;
            double span=(outer-inner).Length;
            if(span<13)return 0;
            Vector d=q-outer;
            double u=Vector.Multiply(d,outwards)/span,v0=Vector.Multiply(d,down)/span;
            double support=Ease((u-.035)/.10)*Ease((.63-u)/.27)*
                Ease((v0+.14)/.12)*Ease((.51-v0)/.20);
            if(support<=0)return 0;
            Vector tangent=outwards+Clamp(v0/Math.Max(u,.12),-.52,1.2)*down;
            tangent.Normalize();
            int dx=(int)Math.Round(-radius*tangent.Y),dy=(int)Math.Round(radius*tangent.X);
            double count=0,depth=0;
            for(int t=-1;t<=1;t++){
                int xx=x+(int)Math.Round(.68*t*dy),yy=y-(int)Math.Round(.68*t*dx);
                Tone a=plane.At(xx+dx,yy+dy),b=plane.At(xx-dx,yy-dy);
                double gap=Math.Min(a.Y,b.Y)-(t==0?fine.Y:plane.At(xx,yy).Y);
                if(t==0)depth=gap;
                count+=Ease((gap-.003)/.019)*Ease((.20-Math.Abs(a.Y-b.Y))/.11)*Math.Min(Skin(a,reference,true),Skin(b,reference,true));
            }
            return support*Ease((count-1.05)/1.35)*Ease((.145-depth)/.075)*Clamp(.65*(depth-.003),0,.051);
        }
        private double LowLightSupport(Point q,double x,double y)
        {
            // Very dark images need a continuous soft exposure across the nose. The hard
            // nostril exclusion used by blemish removal would create a dark hole here.
            double weight=face.Regions.Value.Outline.At(x,y);
            double lip=Ellipse(q,Mid(13,14),.60*(p[291]-p[61]).Length,.08*fh);
            double eyes=Math.Max(Ellipse(q,Mid(33,133),.70*(p[33]-p[133]).Length,.10*fh),
                Ellipse(q,Mid(263,362),.70*(p[263]-p[362]).Length,.10*fh));
            return weight*(1-lip)*(1-eyes);
        }
        private bool Measure(Plane plane)
        {
            var a=new Samples();var b=new Samples();var n=new Samples();
            var aCore=v[18]>0?new Samples():null;
            var bCore=v[18]>0?new Samples():null;
            for(int y=1;y<plane.H-1;y+=2)for(int x=1;x<plane.W-1;x+=2){
                int pos=4*(y*plane.W+x);if(plane.Data[pos+3]<58000)continue;
                Point q=plane.ToSource(x,y);Tone t=Tone.Read(plane.Data,pos);
                if(t.Y<(v[9]>0||v[16]>0?.014:.045)||t.Y>.96)continue;
                double nx=q.X/width,ny=q.Y/height;
                if(face.SpotArea.Value.PigmentWeight(nx,ny)<.85)continue;
                if(Cheek(q,0)>.4)a.Add(t);
                if(Cheek(q,1)>.4)b.Add(t);
                if(aCore!=null){
                    // Take a second reading away from the hairline and jaw.
                    if(Ellipse(q,Mid(123,207),.063*fw,.053*fh)>.27)aCore.Add(t);
                    if(Ellipse(q,Mid(352,427),.063*fw,.053*fh)>.27)bCore.Add(t);
                }
            }
            if(a.Count+b.Count<3)return false;
            leftCheek=a.Count>=2?a.Reference():b.Reference();rightCheek=b.Count>=2?b.Reference():leftCheek;
            reference=Blend(leftCheek,rightCheek,.5);
            armReference=reference;
            if(aCore!=null&&aCore.Count>=5&&bCore.Count>=5){
                Tone local=Blend(aCore.Reference(),bCore.Reference(),.5);
                double shift=Math.Abs(local.R-reference.R)+Math.Abs(local.B-reference.B);
                armReference=Blend(reference,local,.86*Ease((.21-shift)/.12));
            }
            if(v[10]>0||v[12]>0||v[13]>0){
                ReadNeck(plane,n);
                // On a turned face the chin projects past the throat. Try the
                // photographed jaw midpoint only when the first sample lacks skin.
                double sideways=Vector.Multiply(Mid(234,454)-p[152],axis);
                if(neckOffset==0&&n.Count<5&&Math.Abs(sideways)>.20*fw){
                    neckOffset=Clamp(.78*sideways,-.44*fw,.44*fw);
                    n=new Samples();ReadNeck(plane,n);
                    if(n.Count<5)neckOffset=0;
                }
            }
            hasNeck=n.Count>=5;neck=hasNeck?n.Reference():reference;
            return true;
        }
        private void ReadNeck(Plane plane,Samples samples)
        {
            for(int y=1;y<plane.H-1;y+=2)for(int x=1;x<plane.W-1;x+=2){
                Point q=plane.ToSource(x,y);
                if(Neck(q)<.7||face.Regions.Value.Guard.At(q.X/width,q.Y/height)>.01)continue;
                int pos=4*(y*plane.W+x);Tone t=Tone.Read(plane.Data,pos);
                if(plane.Data[pos+3]>=58000&&Skin(t,reference,true)>.70)samples.Add(t);
            }
        }
        private double Evidence(Plane plane,int x,int y,int rad,Tone fine, bool horizontal)
        {
            double dx=horizontal?down.X:axis.X,dy=horizontal?down.Y:axis.Y;
            int ix=(int)Math.Round(dx*rad),iy=(int)Math.Round(dy*rad);
            return Math.Max(0,Math.Min(plane.At(x+ix,y+iy).Y,plane.At(x-ix,y-iy).Y)-fine.Y-.003);
        }
        // Estimate the footprint separately from the correction. A bright and
        // a dark bank on either side of a shadow are not an isolated mark.
        private float[] FocusField(Plane plane,float[] skin,int pore,int narrow,int mid,int broad)
        {
            int w=plane.W,h=plane.H,margin=mid+1;
            var scores=new float[w*h];
            for(int y=margin;y<h-margin;y++){
                token.ThrowIfCancellationRequested();
                for(int x=margin;x<w-margin;x++){
                    int i=y*w+x;
                    if(skin[i]<.48)continue;
                    var fine=plane.Mean(x,y,pore,plane.At(x,y));
                    var near=plane.Mean(x,y,narrow,fine);
                    var middle=plane.Mean(x,y,mid,near);
                    double depth=middle.Y-fine.Y,red=fine.R-middle.R;
                    if(depth<=.023||red<=.012)continue;
                    var wide=plane.Mean(x,y,broad,middle);
                    double isolated=Ease((depth-.023)/.053)*Ease((near.Y-fine.Y-.002)/.024)*
                        Ease((wide.Y-fine.Y-.008)/.045);
                    double crimson=Ease((red-.046)/.043)*Ease((fine.B-middle.B+.013)/.021);
                    double pigment=.12*Ease((depth-.067)/.053)*Ease((red-.024)/.038);
                    double warm=Math.Max(crimson,pigment);
                    if(isolated*warm<=.01)continue;
                    double banks=0;
                    for(int j=0;j<4;j++){
                        int dx=j==1?0:j==0?mid:(int)Math.Round(mid*.707);
                        int dy=j==0?0:j==1?mid:j==2?dx:-dx;
                        var a=plane.Mean(x+dx,y+dy,narrow,fine);
                        var b=plane.Mean(x-dx,y-dy,narrow,fine);
                        banks+=Ease((Math.Min(a.Y,b.Y)-fine.Y-.006)/.043);
                    }
                    scores[i]=(float)(isolated*warm*Ease((banks-1.35)/1.85));
                }
            }
            // Feather the confidence around each peak. Taking a maximum avoids
            // stacking corrections in a field of nearby freckles.
            var field=new float[w*h];
            // Brow hairs casting a shadow into the lid can look like small
            // dark red peaks. Mask the feathered footprint, not just its seed.
            var leftBrow=new PortraitRegion(face,FaceMesh.LeftBrow,4,16);
            var rightBrow=new PortraitRegion(face,FaceMesh.RightBrow,4,16);
            int radius=Math.Min(mid,Math.Max(2,narrow*3));
            // Include the red shoulder only for a confident, compact mark.
            int shoulderRadius=(int)Math.Round(1.36*radius);
            for(int y=margin;y<h-margin;y++){
                token.ThrowIfCancellationRequested();
                for(int x=margin;x<w-margin;x++){
                    int i=y*w+x;
                    double peak=scores[i];
                    if(peak<=0||peak<=scores[i-1]||peak<scores[i+1]||peak<=scores[i-w]||peak<scores[i+w])continue;
                    int reach=peak>=.45?shoulderRadius:radius;
                    if(x<reach||y<reach||x+reach>=w||y+reach>=h)reach=radius;
                    for(int dy=-reach;dy<=reach;dy++)for(int dx=-reach;dx<=reach;dx++){
                        double r=(double)(dx*dx+dy*dy)/(reach*reach);
                        if(r>=1)continue;
                        int p=i+dx+dy*w;
                        Point point=plane.ToSource(x+dx,y+dy);
                        double nx=point.X/width,ny=point.Y/height;
                        double allowed=1-Math.Max(leftBrow.At(nx,ny),rightBrow.At(nx,ny));
                        field[p]=Math.Max(field[p],(float)(peak*allowed*Ease((1-r)/.77)));
                    }
                }
            }
            return field;
        }
        // Broad red-violet patches often have a flat centre. Measure the
        // shoulders on a larger ring and require opposing sides to agree.
        // A smooth gradient towards the ear usually has only one bright side.
        private double PatchLift(Plane plane,int x,int y,int narrow,int mid,Tone near,Tone middle,Tone wide)
        {
            double depth=middle.Y-near.Y,outer=wide.Y-near.Y;
            double violet=near.B-wide.B,red=near.R-wide.R;
            if(depth<=.006||outer<=.02||violet<=.009||red<=.002)return 0;
            int reach=mid+narrow;
            if(x<reach||y<reach||x>=plane.W-reach||y>=plane.H-reach)return 0;
            double confidence=Ease((depth-.006)/.021)*Ease((outer-.02)/.046)*
                Ease((violet-.009)/.019)*Ease((red-.002)/.014);
            if(confidence<=.001)return 0;
            double support=0;
            for(int j=0;j<4;j++){
                int dx=j==1?0:j==0?reach:(int)Math.Round(.707*reach);
                int dy=j==0?0:j==1?reach:j==2?dx:-dx;
                var a=plane.Mean(x+dx,y+dy,narrow,near);
                var b=plane.Mean(x-dx,y-dy,narrow,near);
                support+=Ease((Math.Min(a.Y,b.Y)-near.Y-.004)/.029);
            }
            return confidence*Ease((support-1.25)/1.8)*Math.Min(.090,.54*depth+.42*outer);
        }
        // A sharp red cast shadow along the side of a finger can also
        // supply a local redness peak. Require a dark trough at five
        // cross-sections spread over a much longer distance than a spot.
        // The small lateral search allows for a curved fingertip.
        private float[] CreaseMask(Plane plane,double span)
        {
            if(span<96)return null;
            int w=plane.W,h=plane.H;
            int bank=(int)Math.Round(.026*span),reach=(int)Math.Round(.019*span);
            int shift=Math.Max(1,(int)Math.Round(.005*span)),margin=2*reach+bank+shift+2;
            if(w<=margin*2||h<=margin*2)return null;
            int radius=(int)Math.Round(.076*span);
            var light=new float[w*h];
            float[] mask=null;
            for(int i=0;i<w*h;i++)light[i]=(float)Tone.Read(plane.Data,4*i).Y;
            int[] along=new int[8],side=new int[8],slide=new int[8];
            for(int k=0;k<8;k++){
                int u=Angles[k,0],v=Angles[k,1];
                double norm=1/Math.Sqrt(u*u+v*v);
                along[k]=(int)Math.Round(norm*u*reach)+w*(int)Math.Round(norm*v*reach);
                side[k]=(int)Math.Round(-norm*v*bank)+w*(int)Math.Round(norm*u*bank);
                slide[k]=(int)Math.Round(-norm*v*shift)+w*(int)Math.Round(norm*u*shift);
            }
            for(int y=margin;y<h-margin;y+=shift){
                token.ThrowIfCancellationRequested();
                for(int x=margin;x<w-margin;x+=shift){
                    int i=y*w+x;
                    double score=0;
                    for(int k=0;k<8;k++){
                        int a=side[k],s=slide[k];
                        double depth=Math.Min(light[i-a],light[i+a])-light[i];
                        if(depth<=.068)continue;
                        for(int t=-2;t<=2;t++){
                            if(t==0)continue;
                            int p=i+along[k]*t;
                            double floor=Math.Min(light[p],Math.Min(light[p-s],light[p+s]));
                            depth=Math.Min(depth,Math.Min(light[p-a],light[p+a])-floor);
                            if(depth<=.068)break;
                        }
                        score=Math.Max(score,depth);
                    }
                    if(score<=.068)continue;
                    double strength=Ease((score-.068)/.045);
                    if(mask==null)mask=new float[w*h];
                    for(int dy=Math.Max(-radius,-y);dy<=Math.Min(radius,h-1-y);dy++)
                    for(int dx=Math.Max(-radius,-x);dx<=Math.Min(radius,w-1-x);dx++){
                        double d=(double)(dx*dx+dy*dy)/(radius*radius);
                        if(d>=1)continue;
                        int p=i+dy*w+dx;
                        mask[p]=Math.Max(mask[p],(float)(strength*Ease((1-d)/.59)));
                    }
                }
            }
            return mask;
        }
        private static readonly int[,] Angles={{1,0},{0,1},{1,1},{1,-1},{2,1},{1,2},{2,-1},{1,-2}};
        // During a broad smile the crease bows out from the mouth. Only
        // extend the existing segment laterally, away from the lip corner.
        private double FoldArc(Point q)
        {
            double width=Ease(((p[291]-p[61]).Length/fw-.36)/.14);
            if(width==0)return 0;
            bool right=Vector.Multiply(q-p[1],axis)>0;
            Vector side=right?axis:-axis;
            Point root=p[right?327:98]+.022*fw*side,tip=p[right?291:61]+.045*fh*down;
            double t=Vector.Multiply(q-root,down)/Math.Max(1,Vector.Multiply(tip-root,down));
            if(t<=0||t>=1)return 0;
            double arc=4*t*(1-t);
            Point center=root+t*(tip-root)+width*arc*.064*fw*side;
            return width*arc*Ellipse(q,center,.065*fw,.075*fw);
        }
        // The top mesh landmark can stop just below a forehead furrow.
        // Require a sustained dark trough with lighter skin on BOTH sides.
        private void ForeheadMargin(WriteableBitmap output,FaceMesh[] others,PortraitKeep.Field keep,FaceWarpGuard brush)
        {
            if(v[4]<=0||fw<120||face.Limited)return;
            Rect support=new Rect(p[10],new Size());
            foreach(int i in new[]{-1,1})foreach(int j in new[]{-1,1})
                support.Union(p[10]+i*.40*fw*axis+j*.135*fh*down);
            var rect=Clip(support);if(rect.Width<8||rect.Height<8)return;
            var plane=new Plane(source,rect,Math.Min(1,520/fw));
            int r=Math.Max(2,(int)Math.Round(.014*fw*plane.ScaleX));
            int dx=(int)Math.Round(r*down.X),dy=(int)Math.Round(r*down.Y);
            double strength=v[4]*(1-.67*v[8]);
            double mass=0;
            for(int y=r;y<plane.H-r;y++){
                token.ThrowIfCancellationRequested();
                for(int x=r;x<plane.W-r;x++){
                    Point sample=plane.ToSource(x,y);Vector delta=sample-p[10];
                    double u=Vector.Multiply(delta,axis)/fw,w=Vector.Multiply(delta,down)/fh;
                    double cover=Ease((.34-Math.Abs(u))/.10)*Ease((.09-Math.Abs(w))/.045);
                    if(cover<=0)continue;
                    cover*=1-face.SpotArea.Value.PigmentWeight(sample.X/width,sample.Y/height);
                    if(cover<=0)continue;
                    Tone t=plane.At(x,y);
                    cover*=Skin(t,reference,true)*Ease((t.Y-.46*reference.Y)/.11);
                    if(cover<=0)continue;
                    double low=0,center=0;
                    for(int k=-2;k<=2;k++){
                        int a=x+k*dy,b=y-k*dx;
                        Tone over=plane.At(a+dx,b+dy),under=plane.At(a-dx,b-dy);
                        double valley=Math.Min(over.Y,under.Y)-plane.At(a,b).Y;
                        if(k==0)center=valley;
                        low+=Clamp(valley,-.016,.08)*Skin(over,reference,true)*Skin(under,reference,true);
                    }
                    double lift=strength*cover*Ease((low/5-.012)/.028)*Clamp(.46*(center-.007),0,.05);
                    if(lift<=0)continue;
                    plane.Store(y*plane.W+x,lift,0,0,1);
                    mass+=Math.Min(1,lift/(strength*.026));
                }
            }
            // Sparse isolated responses at the hairline are usually strands.
            double supportDensity=Ease((mass/(fw*fw*plane.ScaleX*plane.ScaleY)-.0009)/.0017);
            if(supportDensity<=0)return;
            if(supportDensity<1)for(int i=0;i<plane.Deltas.Length;i++)plane.Deltas[i]*=(float)supportDensity;
            plane.Paint(source,output,rect,face,others,keep,brush,reference,token,false,false,true);
        }
        // A coloured reflection can include nearly neutral silhouettes.
        // Classify the material over both lenses before selecting skin;
        // a blue iris, eyelid make-up or a single dark shadow is too small.
        private bool ReflectiveLens(Plane plane,Point center,double span,bool dark)
        {
            int covered=0,above=0,below=0;
            for(int j=-6;j<=6;j++)for(int i=-6;i<=6;i++){
                Point q=center+axis*(i*span/8)+down*(j*span/9);
                int x=(int)Math.Floor((q.X-plane.Left)*plane.ScaleX);
                int y=(int)Math.Floor((q.Y-plane.Top)*plane.ScaleY);
                if(x<0||x>=plane.W||y<0||y>=plane.H)continue;
                Tone t=plane.At(x,y);
                if(dark?t.Y>Math.Min(.248,.52*reference.Y):t.B-t.R<Math.Max(.072,.31*t.Y))continue;
                covered++;
                if(j<-2)above++;
                if(j>2)below++;
            }
            return dark?covered>=89&&above>=19&&below>=15:covered>=66&&above>=14&&below>=14;
        }
        // Trace the observed cool material, not a fixed eye ellipse.
        // Close gaps inside each reflection independently, so a reflected
        // dark object is not mistaken for a patch of editable skin.
        private float[] LensDistance(Plane plane,Point left,Point right,double a,double b,bool dark)
        {
            int w=plane.W,h=plane.H;
            var distance=new float[w*h];
            int step=Math.Max(1,(int)Math.Round(.006*fw*plane.ScaleX));
            for(int y=0;y<h;y++){
                token.ThrowIfCancellationRequested();
                for(int x=0;x<w;x++){
                    int i=y*w+x;distance[i]=9999;
                    Tone t=plane.At(x,y);
                    if(dark?t.Y>Math.Min(.30,.60*reference.Y):t.B-t.R<Math.Max(.058,.23*t.Y))continue;
                    Point q=plane.ToSource(x,y);
                    if((q-left).LengthSquared>2.75*a*a&&(q-right).LengthSquared>2.75*b*b)continue;
                    int votes=0;
                    for(int v=-1;v<=1;v++)for(int u=-1;u<=1;u++){
                        Tone z=plane.At(x+u*step,y+v*step);
                        if(dark?z.Y<Math.Min(.32,.62*reference.Y):z.B-z.R>Math.Max(.055,.21*z.Y))votes++;
                    }
                    if(votes>=5)distance[i]=0;
                }
            }
            // Only join pixels with a short, continuous supporting bank
            // on both sides. A bare nose is not a gap between reflections.
            if(Math.Abs(axis.X)>.70){
                int reach=Math.Max(2,(int)Math.Round(.13*fw*plane.ScaleX));
                for(int y=0;y<h;y++){
                    int end=-1;
                    for(int x=0;x<w;x++){
                        int i=y*w+x;
                        if(distance[i]!=0)continue;
                        if(end>=0&&x-end<=reach&&
                           Vector.Multiply(plane.ToSource(x,y)-p[168],axis)*
                           Vector.Multiply(plane.ToSource(end,y)-p[168],axis)>0){
                            for(int col=end+1;col<x;col++)distance[y*w+col]=0;
                        }
                        end=x;
                    }
                }
            }
            for(int pass=0;pass<2;pass++){
                int inc=pass==0?1:-1;
                for(int y=pass==0?1:h-2;y>=0&&y<h;y+=inc){
                    token.ThrowIfCancellationRequested();
                    for(int x=pass==0?1:w-2;x>=1&&x<w-1;x+=inc){
                        int i=y*w+x,j=i-inc*w;
                        float axial=1+Math.Min(distance[i-inc],distance[j]);
                        float diagonal=1.4142f+Math.Min(distance[j-1],distance[j+1]);
                        distance[i]=Math.Min(distance[i],Math.Min(axial,diagonal));
                    }
                }
            }
            return distance;
        }
        private void FaceField(Plane plane)
        {
            var faceArea=new float[plane.W*plane.H];var surface=new float[faceArea.Length];
            Point leftLens=Mid(33,133),rightLens=Mid(263,362);
            double spanLeft=(p[133]-p[33]).Length,spanRight=(p[263]-p[362]).Length;
            bool inspect=(v[9]>0||v[15]>0||v[16]>0||v[17]>0)&&
                Math.Min(spanLeft,spanRight)*plane.ScaleX>9;
            bool blueGlass=inspect&&reference.R-reference.B>-.01&&
                ReflectiveLens(plane,leftLens,spanLeft,false)&&ReflectiveLens(plane,rightLens,spanRight,false);
            bool darkGlass=inspect&&!blueGlass&&reference.Y>.23&&
                ReflectiveLens(plane,leftLens,spanLeft,true)&&ReflectiveLens(plane,rightLens,spanRight,true);
            bool glasses=blueGlass||darkGlass;
            var lensDistance=glasses?LensDistance(plane,leftLens,rightLens,spanLeft,spanRight,darkGlass):null;
            for(int y=0;y<plane.H;y++){
                token.ThrowIfCancellationRequested();
                for(int x=0;x<plane.W;x++){
                    int i=y*plane.W+x;Point q=plane.ToSource(x,y);
                    double nx=q.X/width,ny=q.Y/height;
                    double head=face.SpotArea.Value.PigmentWeight(nx,ny);
                    if(RecoverShadows)head=LowLightSupport(q,nx,ny)*face.SpotArea.Value.VisibleSkin(nx,ny);
                    if(glasses&&head>0){
                    double lenses=Ease((lensDistance[i]/plane.ScaleX-.016*fw)/(.025*fw));
                    // A bridge can have a second bar across the brows. Keep
                    // the narrow span between the inner lens rims intact.
                    double lateral=Math.Abs(Vector.Multiply(q-p[168],axis))/fw;
                    double vertical=Vector.Multiply(q-p[168],down)/fh;
                    double bridge=Ease((.23-lateral)/.06)*Ease((.035-vertical)/.035)*Ease((vertical+.16)/.05);
                    head*=lenses*(1-bridge);
                }
                double collar=hasNeck?Math.Max(NeckSupport(q),Ears(q))*(1-face.Regions.Value.Guard.At(nx,ny)):0;
                    Tone t=Tone.Read(plane.Data,4*i);
                    if(collar>0){
                        Tone n=t.Normalized();
                        double distance=Math.Abs(n.R-neck.R)+.80*Math.Abs(n.B-neck.B);
                        int step=Math.Max(1,(int)Math.Round(.014*fw*plane.ScaleX));
                        double across=Math.Abs(plane.At(x-step,y).Y-plane.At(x+step,y).Y);
                        double along=Math.Abs(plane.At(x,y-step).Y-plane.At(x,y+step).Y);
                        if(profileNeck){
                            // A thin earring can be much brighter than *both*
                            // opposite samples. Check the centre against each side.
                            double contrast=0;
                            for(int k=-1;k<=1;k++)for(int j=-1;j<=1;j++){
                                if(k==0&&j==0)continue;
                                contrast=Math.Max(contrast,Math.Abs(t.Y-plane.At(x+j*step,y+k*step).Y));
                                if(step>1)contrast=Math.Max(contrast,Math.Abs(t.Y-plane.At(x+j,y+k).Y));
                                if(step>3)contrast=Math.Max(contrast,Math.Abs(t.Y-plane.At(x+2*j,y+2*k).Y));
                            }
                            collar*=Ease((.215-contrast)/.135)*Ease((.20-distance)/.11);
                        }
                        // Reject warm, low-luminance hair, even when its hue is close to the neck.
                        collar*=Ease((.33-distance)/.19)*Ease((t.Y-.48*neck.Y)/.10)*Ease((.24-Math.Max(across,along))/.13);
                    }
                    double confidence=Skin(t,reference,false,RecoverShadows)*plane.Data[4*i+3]/65535.0;
                    if(RecoverShadows){
                        double warm=0,light=0;
                        int step=Math.Max(1,(int)Math.Round(.007*fw*plane.ScaleX));
                        for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++){
                            Tone neighbor=plane.At(x+ox*step,y+oy*step);
                            warm+=neighbor.R-neighbor.B;light+=neighbor.Y;
                        }
                        confidence=Ease((light/9-.002)/.017)*Ease((warm/9+.007)/.024)*plane.Data[4*i+3]/65535.0;
                    }
                    faceArea[i]=(float)(confidence*head);
                    surface[i]=(float)(confidence*Math.Max(head,collar*Skin(t,reference,true)));
                }
            }
            plane.Integrate(surface,token);
            double span=fw*plane.ScaleX;
            int pore=Math.Max(1,(int)Math.Round(.003*span)),narrow=Math.Max(pore+1,(int)Math.Round(.014*span));
            int mid=Math.Max(narrow+1,(int)Math.Round(.039*span)),broad=Math.Max(mid+1,(int)Math.Round(.085*span));
            double focus=v.Length>19?v[19]:0;
            var zones=focus>0?FocusField(plane,faceArea,pore,narrow,mid,broad):null;
            var creases=focus>0?CreaseMask(plane,span):null;
            var frames=v[22]>0&&face.UnobstructedEyes?PortraitGuardCache.Get(source,face,token,true,false):null;
            Tone target=Blend(reference,neck,v[12]);
            double castConfidence=0,castBoost=0,lightSignal=0;
            if(v[15]>0){
                // A projected far cheek or a very low signal gives no reliable cast direction.
                double yaw=Math.Abs(Vector.Multiply(Mid(234,454)-p[1],axis))/Math.Max(1,fw);
                lightSignal=Ease((reference.Y-.115)/.10);
                castConfidence=lightSignal*Ease((.36-yaw)/.20);
                double r=leftCheek.R-rightCheek.R,b=leftCheek.B-rightCheek.B;
                castBoost=castConfidence*Ease((Math.Sqrt(r*r+b*b)-.075)/.11);
            }
            for(int y=0;y<plane.H;y++){
                token.ThrowIfCancellationRequested();
                for(int x=0;x<plane.W;x++){
                    int i=y*plane.W+x;if(surface[i]<=.001)continue;
                    Point q=plane.ToSource(x,y);
                    Tone t=plane.At(x,y),fine=plane.Mean(x,y,pore,t),near=plane.Mean(x,y,narrow,fine);
                    Tone middle=plane.Mean(x,y,mid,near),wide=plane.Mean(x,y,broad,middle);
                    double detail=near.Y-fine.Y,medium=middle.Y-near.Y;
                    double dy=0,dr=0,db=0,redRoom=0;
                    double faceWeight=faceArea[i]/surface[i],outer=1-faceWeight;
                    if(faceWeight>0){
                        Tone cheek=Vector.Multiply(q-p[1],axis)<0?leftCheek:rightCheek;
                        Tone norm=fine.Normalized();
                        double chromaScale=fine.Y+.15;
                        if((v[0]>0||v[1]>0)&&(zones==null||focus<.5)){
                            // Red-violet lesions differ from the surrounding olive/warm skin even when R-G is already high.
                            double refRed=.70*cheek.R+.30*reference.R,redSignal=norm.R-refRed+.32*(norm.B-cheek.B);
                            double lesion=Math.Max(0,.72*(fine.R-middle.R)+.28*redSignal*chromaScale-.002);
                            double flush=Math.Max(0,(redSignal-.022)*chromaScale);
                            // At full strength the lesion must still approach the photographed
                            // surrounding skin from the red side rather than crossing into cyan.
                            double localRed=.70*middle.Normalized().R+.30*cheek.R;
                            double limit=.85*Math.Max(0,norm.R-Math.Max(refRed,localRed))*chromaScale;
                            double red=v[0]*Math.Min(Clamp(.77*lesion+.68*flush,0,.185),limit);
                            dr-=red;db-=Math.Min(red*.65,Math.Max(0,(norm.B-cheek.B)*chromaScale))*.70;
                            // A compact raised spot has opposite-signed lobes in the same small neighborhood.
                            int rr=Math.Max(2,narrow);
                            double lo=1,hi=0;
                            if(v[1]>0){
                                foreach(var offset in Cross){
                                    double sample=plane.At(x+rr*offset[0],y+rr*offset[1]).Y;
                                    lo=Math.Min(lo,sample);hi=Math.Max(hi,sample);
                                }
                                double paired=Ease((Math.Min(hi-middle.Y,middle.Y-lo)-.009)/.045);
                                double evidence=Math.Max(paired,Ease(lesion/.045));
                                dy+=v[1]*evidence*Clamp((detail+.57*medium)*.85,-.095,.115);
                            }
                        }
                        double focusedLift=0;
                        if(zones!=null){
                            double localize=Ease(focus/.5);
                            // Cross-fade the two broad acne corrections into the
                            // selected mark, instead of applying a second pass.
                            dy*=1-localize;dr*=1-localize;db*=1-localize;
                            if(zones[i]>0){
                                Tone surround=Blend(middle,wide,.45);
                                double depth=Clamp(surround.Y-fine.Y-.003,0,.24);
                                double redness=Clamp(fine.R-surround.R,0,.19);
                                double crimson=Ease((zones[i]-.18)/.46);
                                double broadMark=crimson*Ease((wide.Y-middle.Y+.005)/.020);
                                double support=zones[i]*Ease((redness-.010+.007*crimson)/(.035-.009*crimson));
                                // Extra correction belongs to the dark trough
                                // only, not the light ridge separating freckles.
                                double core=Ease((near.Y-fine.Y-.028)/.055)*Ease((middle.Y-fine.Y-.035)/.053);
                                double dark=core*Ease((fine.R-near.R-.015)/.037)*(1-crimson)*Ease(zones[i]/.04);
                                // Restore additional depth only where a cool,
                                // sharp core stands out from the local redness.
                                double warm=Ease((near.R-.15)/.072)*Ease((wide.R-.118)/.06);
                                double extra=Math.Min(.31,1.7*core*support*(1-crimson)+.20*dark);
                                // For red marks, recover more of the broad shoulder than
                                // the already-corrected centre at high settings.
                                double shoulder=crimson*Ease((.105-depth)/.06);
                                // Prematurely dropping broad correction can make the
                                // 80 setting barely touch a red patch. Ease the transition
                                // only when the peak and its surrounding redness agree.
                                double marked=crimson*Ease(support/.43);
                                double liftPower=focus+(.46+.29*crimson+.14*marked)*v[1]*(1-focus)*localize;
                                double colour=focus+(.46+.29*crimson+.14*marked)*v[0]*(1-focus)*localize;
                                // The regional pass already lifts brown pigment.
                                // On the shoulder of a dark spot correct more
                                // colour than light to avoid a pale ring.
                                focusedLift=depth*(support+extra*(1-warm))*liftPower*(.69+.442*crimson+.187*shoulder+.064*marked+.135*shoulder*broadMark);
                                // A broad colour shoulder is often visible just past the
                                // deepest deficit. Keep the lift very small there.
                                double edge=shoulder*support*Ease((.065-depth)/.038);
                                // Fade the last low-redness pixels into intact skin.
                                // Cap by the unspent support so the two bands cannot stack.
                                double fringe=crimson*(zones[i]-support)*Ease((redness-.001)/.008)*
                                    Ease((.046-depth)/.020)*Ease((wide.Y-fine.Y+.003)/.016);
                                focusedLift+=liftPower*fringe*(.013+.90*depth);
                                focusedLift+=liftPower*edge*.014*(1-.62*broadMark);
                                redRoom=marked*Ease((depth-.135)/.050)*.019;
                                dy+=focusedLift;
                                double tint=support+extra*(.85-.5*warm)+.90*fringe;
                                dr-=redness*tint*colour*(1.58-.45*crimson+.095*shoulder+(.045+.022*broadMark)*marked+.071*shoulder*broadMark+.135*edge);
                                db+=Clamp(surround.B-fine.B,-.085,.085)*tint*colour*.83;
                            }
                            double patch=focus*(1+.15*focus)*PatchLift(plane,x,y,narrow,mid,near,middle,wide);
                            if(patch>focusedLift){
                                double add=patch-focusedLift;
                                dy+=add;focusedLift=patch;
                                dr-=.16*add;db-=.30*add;
                            }
                            if(creases!=null&&creases[i]>0){
                                double retainShadow=1-creases[i]*localize;
                                focusedLift*=retainShadow;
                                dy*=retainShadow;dr*=retainShadow;db*=retainShadow;
                            }
                        }
                        if(v[2]>0||v[3]>0){
                            double under=Math.Max(Under(q,0,false),Under(q,1,false));
                            double bag=Math.Max(Under(q,0,true),Under(q,1,true));
                            double darkness=Math.Max(0,Math.Max(wide.Y-fine.Y,.58*(cheek.Y-fine.Y))-.01);
                            double blue=(cheek.B-norm.B)*chromaScale,redTint=(cheek.R-norm.R)*chromaScale;
                            dr+=v[2]*under*Clamp(redTint,-.09,.09)*.80;
                            db+=v[2]*under*Clamp(blue,-.09,.09)*.80;
                            // Broad bag colour can be lifted without filling in
                            // the thin shadow directly under the lower eyelid.
                            double orbital=Ease((middle.Y-fine.Y-.030)/.060);
                            // Retain the ridge while attenuating broad, consistent
                            // shadows. A lateral lighting gradient is not a bag.
                            double gradient=Ease((Math.Abs(near.Y-wide.Y)-.055)/.090);
                            double bagLift=Clamp(darkness,0,.135)*.74*(1-.48*orbital);
                            dy+=v[3]*bag*bagLift*(1-.30*gradient);
                        }
                        double forehead=v[4]>0||v[6]>0?Ellipse(q,Mid(10,9),.40*fw,.19*fh):0;
                        double smile=v[5]>0?Math.Max(Segment(q,p[98]+.022*fw*(-axis),p[61]+.045*fh*down,.075*fw),
                            Segment(q,p[327]+.022*fw*axis,p[291]+.045*fh*down,.075*fw)):0;
                        double retain=1-.67*v[8];
                        if(v[22]>0){
                            double fold=LateralCrease(plane,q,x,y,narrow,fine);
                            if(fold>0&&frames!=null&&frames.HasLensBridge){
                                double distance=frames.PigmentClearance((int)Math.Round(q.X),(int)Math.Round(q.Y));
                                fold*=Ease((distance-.004*fw)/Math.Max(1,.012*fw));
                            }
                            dy+=v[22]*retain*fold;
                        }
                        if(v[4]>0&&forehead>0)dy+=v[4]*forehead*retain*Math.Min(.105,Evidence(plane,x,y,narrow,fine,true)*.72);
                        if(v[5]>0){
                            double arc=FoldArc(q);
                            double corner=Math.Max(Ellipse(q,p[61],.080*fw,.060*fh),
                                                   Ellipse(q,p[291],.080*fw,.060*fh));
                            // A dark lip corner and the nasolabial fold meet
                            // at the same landmark, but are not the same mark.
                            double extra=.77*Math.Max(0,arc-smile)*(1-Ease(corner/.12));
                            dy+=v[5]*(smile+extra)*retain*(1-.90*corner)*(1-.24*Ease((detail-.070)/.070))*
                                Math.Min(.110,Math.Max(0,detail+.63*medium-.003)*.76);
                        }
                        double oil=v[6]>0?Math.Max(forehead,Ellipse(q,Mid(168,4),.155*fw,.24*fh)):0;
                        if(v[6]>0){
                            // On the cheekbones only compact, sustained
                            // highlights count. Retain the broader modelling.
                            double cheekbone=Math.Max(Ellipse(q,p[50],.155*fw,.093*fh),
                                                      Ellipse(q,p[280],.155*fw,.093*fh));
                            double localized=Ease((fine.Y-near.Y-.014)/.046)*Ease((near.Y-middle.Y-.008)/.038);
                            oil=Math.Max(oil,.56*cheekbone*localized);
                            oil*=1-.64*Ease((t.Y-near.Y-.071)/.078)*Ease((t.Y-.76)/.15);
                        }
                        if(v[6]>0&&oil>0){
                            double excess=Math.Max(0,Math.Max(fine.Y-wide.Y,fine.Y-reference.Y-.15)-.012);
                            // Keep curvature in the lightest portion of a broad
                            // highlight. Only the narrow, strongly specular
                            // part calls for a larger reduction.
                            double specular=Ease((fine.Y-near.Y-.026)/.068);
                            // A broad, matte forehead can be brighter than the cheeks.
                            // Attenuate diffuse light less than compact shine.
                            Tone broadTone=wide.Normalized();
                            double neutral=Ease((.22-Math.Max(Math.Abs(broadTone.R),Math.Abs(broadTone.B)))/.10);
                            double diffuse=forehead*neutral*Ease((.068-(fine.Y-wide.Y))/.053)*(1-specular);
                            dy-=v[6]*oil*Clamp(excess,0,.16)*(.49+.16*specular)*(1-.43*diffuse);
                        }
                        double textureArea=v[7]>0||v[9]>0&&!RecoverShadows?
                            face.SpotArea.Value.TextureWeight(q.X/width,q.Y/height):1;
                        // Pigment focus already works on local troughs.
                        // Keep the fill broad when the two controls overlap.
                        double relief=Clamp(.46*detail+.35*medium,-.075,.085);
                        dy+=v[7]*textureArea*retain*(1-.93*focus)*relief;
                        // Reuse this photo's fine luminance residual on the requested
                        // skin texture pass. Do not reinforce deep spots or edges.
                        if(v[7]>0&&v[8]>0){
                            double grain=t.Y-fine.Y;
                            double amount=(.12+.30*focus)*v[7]*v[8]*textureArea*
                                Ease((.033-Math.Abs(grain))/.021)*Ease((.035-Math.Abs(dy))/.02);
                            dy+=amount*grain;
                        }
                        double fill=RecoverShadows?Math.Min(.069,.68*wide.Y):Clamp(reference.Y+.095-wide.Y,0,.36)*.46;
                        double fillLight=v[9]*(RecoverShadows?1:textureArea)*fill*Ease((.86-wide.Y)/.37)*(1-.65*focus);
                        dy+=fillLight;
                        if(v[15]>0){
                            Tone broadTone=wide.Normalized();
                            Tone detailTone=Blend(middle.Normalized(),near.Normalized(),.28);
                            double u=detailTone.R-broadTone.R,w=detailTone.B-broadTone.B;
                            // Suppress fine colour estimates across a steep hue change
                            // unless both cheeks confirm a broad lighting imbalance.
                            double support=1-.82*Ease((u*u+w*w-.002)/.007)*(1-castBoost);
                            Tone local=Blend(broadTone,detailTone,castConfidence*support);
                            double light=v[15]*(.68+.20*castBoost);
                            // Preserve the tint of deep shadows around the
                            // hairline. The cheek estimate is unstable here.
                            light*=1-.67*Ease((.29-near.Y)/.16)*Ease((reference.Y-.22)/.18);
                            // Keep desaturated specular light above the brow. Warming a
                            // pale highlight to cheek chroma can show the face-mask edge.
                            if(lightSignal>0){
                                double head=Ease((Vector.Multiply(p[9]-q,down)/Math.Max(1,fh)+.072)/.118);
                                double energy=reference.R*reference.R+reference.B*reference.B;
                                double ratio=(local.R*local.R+local.B*local.B)/Math.Max(.002,energy);
                                double pale=Ease((middle.Y-.42)/.23)*Ease((.87-ratio)/.49);
                                // The far cheek may be hidden. For a profile use only
                                // a bright, low-chroma patch on the visible forehead.
                                double clear=Ease((middle.Y-.49)/.22)*Ease((.105-local.R*local.R-local.B*local.B)/.065);
                                double preserve=head*(.855*castConfidence*pale+.94*(lightSignal-castConfidence)*clear);
                                if(lightSignal>castConfidence&&reference.Y>.38){
                                    // A warm lid below the brow can differ from the near cheek.
                                    double lid=Math.Max(Ellipse(q,Mid(159,105),1.10*(p[33]-p[133]).Length,.144*fh),
                                        Ellipse(q,Mid(386,334),1.10*(p[263]-p[362]).Length,.144*fh));
                                    double upper=Ease((.22-Vector.Multiply(q-p[9],down)/Math.Max(1,fh))/.08);
                                    preserve=Math.Max(preserve,.94*lid*upper*(lightSignal-castConfidence)*Ease((reference.Y-.38)/.15));
                                }
                                light*=1-preserve;
                            }
                            dr+=light*Clamp((reference.R-local.R)*chromaScale,-.095,.095);
                            db+=light*Clamp((reference.B-local.B)*chromaScale,-.095,.095);
                        }
                        // Chroma-only shadow denoising preserves the original luminance noise and pores.
                        // Use a neighbourhood exposure for colour noise control.
                        // A single noisy pixel must not modulate its own gain.
                        double noise=v[16]*Ease((.68-near.Y)/.42)*.72;
                        dr+=noise*Clamp(fine.R-t.R,-.065,.065);
                        db+=noise*Clamp(fine.B-t.B,-.065,.065);
                        db+=v[17]*.70*Clamp((cheek.B-norm.B-.018)*chromaScale,0,.10);
                        if((v[15]>0||v[17]>0)&&!RecoverShadows){
                            // Bound the projection along the local, low-passed
                            // skin hue. Blended shadows keep some of their cast,
                            // and sparse colour noise cannot define a new hue.
                            double energy=near.R*near.R+near.B*near.B;
                            double projected=(near.R*dr+near.B*db)/Math.Max(.0005,energy);
                            double confidence=Ease((energy-.001)/.004);
                            double loss=Ease((.54-near.Y)/.27);
                            double cap=.29-.15*loss-.064*v[9]*(1-castBoost)*Ease((.62-near.Y)/.31);
                            double satCap=.32-.075*v[9]*(1-castBoost);
                            if(projected>satCap){
                                double excess=(projected-satCap)*confidence;
                                dr-=near.R*excess;db-=near.B*excess;
                            }
                            if(projected< -cap){
                                double keep=(-cap-projected)*confidence;
                                dr+=near.R*keep;db+=near.B*keep;
                            }
                            double edge=Ease((Math.Abs(near.Y-middle.Y)-.030)/.075);
                            double pale=Ease((near.Y-.60)/.23)*Ease((.018-energy)/.016);
                            double green=near.Y-.299*near.R-.114*near.B;
                            double peak=green+Math.Max(0,Math.Max(near.R,near.B));
                            // A specular patch can alternate between clipped
                            // and unclipped samples. Taper the whole local field
                            // before reaching the per-pixel gamut boundary.
                            double highlight=Ease((peak-.805)/.157);
                            double preserve=(1-.67*edge*loss)*(1-.77*pale)*(1-.97*highlight);
                            dr*=preserve;db*=preserve;
                        }
                        dr+=v[10]*v[12]*.74*Clamp((neck.R-reference.R)*chromaScale,-.12,.12);
                        db+=v[10]*v[12]*.74*Clamp((neck.B-reference.B)*chromaScale,-.12,.12);
                        // Lifting the shadow of a bump must not dilute its skin hue.
                        double reliefLight=v[1]+v[7]>0?(dy-focusedLift)*Clamp(v[1]+v[7],0,1):0;
                        dr+=norm.R*reliefLight;db+=norm.B*reliefLight;
                        // Neutral fill should not turn the shadow side grey.
                        // Keep the smoothed local hue and avoid amplifying noise
                        // or duplicating the colour correction already in relief.
                        if(fillLight>0){
                            double tint=fillLight*(1-Clamp(v[1]+v[7],0,1))*
                                Ease((.59-near.Y)/.27)*Ease((near.Y-.011)/.060)*.80/(near.Y+.15);
                            dr+=near.R*tint;db+=near.B*tint;
                        }
                        dy*=faceWeight;dr*=faceWeight;db*=faceWeight;
                    }
                    if(outer>0){
                        double amount=v[10]*outer*(profileNeck?.66:.74);
                        dr+=amount*Clamp((target.R-neck.R)*(fine.Y+.15),-.14,.14);
                        db+=amount*Clamp((target.B-neck.B)*(fine.Y+.15),-.14,.14);
                        if(v[13]>0){
                            // A white collar beside a dark neck is not a wrinkle.
                            int dx=(int)Math.Round(down.X*narrow),dy0=(int)Math.Round(down.Y*narrow);
                            Tone a=plane.At(x+dx,y+dy0),b=plane.At(x-dx,y-dy0);
                            double valid=Math.Min(Skin(a,neck,true),Skin(b,neck,true))*Ease((.32-Math.Abs(a.Y-b.Y))/.17);
                            // A collar boundary can be oblique to the neck axis.
                            // Check a full ring before filling its thin dark edge.
                            if(valid>0){
                                double extent=0,minimum=1;
                                foreach(var d in Cross){
                                    Tone side=plane.At(x+d[0]*(narrow+1),y+d[1]*(narrow+1));
                                    minimum=Math.Min(minimum,Skin(side,neck,true));
                                    extent=Math.Max(extent,Math.Abs(side.Y-fine.Y));
                                }
                                valid*=Ease(minimum/.52)*Ease((.18-extent)/.105);
                            }
                            dy+=v[13]*outer*Neck(q)*valid*Math.Min(.076,Evidence(plane,x,y,narrow,fine,true)*.75);
                        }
                    }
                    plane.Store(i,Clamp(dy,-.17,.20+redRoom),Clamp(dr,-.21,.21),Clamp(db,-.17,.17),surface[i]);
                }
            }
            if(v[6]>0)NoseShine(plane,pore,narrow,mid);
        }
        // The pigment path deliberately excludes the nose tip. Treat its
        // specular light separately so enabling shine cannot open this
        // region to red-mark, wrinkle or general complexion corrections.
        private void NoseShine(Plane plane,int pore,int narrow,int mid)
        {
            for(int y=0;y<plane.H;y++){
                token.ThrowIfCancellationRequested();
                for(int x=0;x<plane.W;x++){
                    Point q=plane.ToSource(x,y);
                    double tip=Ellipse(q,p[4],.10*fw,.12*fh);
                    if(tip<=0)continue;
                    double nx=q.X/width,ny=q.Y/height;
                    var area=face.SpotArea.Value;
                    double mix=tip*(1-area.PigmentWeight(nx,ny))*area.TextureWeight(nx,ny);
                    if(mix<=0)continue;
                    Tone t=plane.At(x,y);
                    double confidence=Skin(t,reference,false);
                    double fine=0,broad=0;
                    foreach(var d in Cross){
                        fine+=plane.At(x+d[0]*pore,y+d[1]*pore).Y;
                        broad+=plane.At(x+d[0]*mid,y+d[1]*mid).Y;
                    }
                    fine/=8;broad/=8;
                    double excess=Math.Min(fine-reference.Y-.045,fine-broad-.012);
                    if(excess<=0)continue;
                    // A pin-point glint may be a stud. Suppress only
                    // highlights supported on the surrounding skin too.
                    double spread=0;
                    foreach(var d in Cross)spread+=plane.At(x+d[0]*narrow,y+d[1]*narrow).Y;
                    double support=Ease((spread/8-reference.Y-.016)/.067);
                    double highlight=1-Ease((Math.Abs(t.Y-fine)-.035)/.075);
                    float cut=(float)(v[6]*mix*confidence*support*highlight*Math.Min(.052,.40*excess));
                    int i=3*(y*plane.W+x);
                    plane.Deltas[i]-=cut;plane.Deltas[i+1]-=cut;plane.Deltas[i+2]-=cut;
                }
            }
        }
        private static readonly int[][] Cross={new[]{1,0},new[]{-1,0},new[]{0,1},new[]{0,-1},new[]{1,1},new[]{-1,-1},new[]{1,-1},new[]{-1,1}};
        private Point Joint(int id){return new Point(body.Points[id].X*width,body.Points[id].Y*height);}
        private sealed class Limb
        {
            internal Point A,B;internal double Radius;internal bool Joint,Hand,Elbow;internal double Confidence=1;
        }
        private List<Limb> ArmSegments(double mono)
        {
            var result=new List<Limb>();
            // With monochrome edits there is no colour cue separating a sleeve
            // from skin. Look for a tracked, exposed hand on this side.
            for(int side=0;side<2;side++){
                int shoulder=11+side,elbow=13+side,wrist=15+side;
                double palmSupport=Math.Min(body.Points[wrist].Visibility,
                    Math.Max(body.Points[17+side].Visibility,body.Points[19+side].Visibility));
                double confidence=1-mono*(1-Ease((palmSupport-.76)/.14));
                if(body.HasBone(shoulder,elbow))result.Add(new Limb{A=Joint(shoulder),B=Joint(elbow),Radius=.17*fw});
                if(body.HasBone(elbow,wrist))result.Add(new Limb{A=Joint(elbow),B=Joint(wrist),Radius=.135*fw});
                if(body.Visible[elbow]){
                    double forearm=Math.Min(body.Points[elbow].Visibility,body.Points[wrist].Visibility);
                    result.Add(new Limb{A=Joint(elbow),B=Joint(elbow),Radius=.13*fw,Joint=true,
                        Elbow=true,Confidence=1-mono*(1-Ease((forearm-.65)/.18))});
                }
                if(body.Visible[wrist])result.Add(new Limb{A=Joint(wrist),B=Joint(wrist),Radius=.11*fw,Joint=true,Confidence=confidence});
                foreach(int hand in new[]{17+side,19+side,21+side})if(body.HasBone(wrist,hand)){
                    Point palm=Joint(wrist),tip=Joint(hand);
                    bool confident=body.Points[wrist].Visibility>.69&&body.Points[hand].Visibility>.65;
                    result.Add(new Limb{A=palm,B=tip,Radius=.12*fw,Hand=confident});
                    if(confident){
                        Point knuckle=palm+.64*(tip-palm);
                        result.Add(new Limb{A=knuckle,B=knuckle,Radius=.09*fw,Joint=true,Confidence=confidence});
                    }
                }
            }
            return result;
        }
        // When fingers curl into the hand, the projected wrist can
        // lie under the thumbnail. Use palm reach relative to both
        // forearm and face, retaining adjustment on the knuckle side.
        private List<Limb> FoldedHands()
        {
            var result=new List<Limb>();
            for(int side=0;side<2;side++){
                // Use landmark confidence even if a bent elbow falls outside
                // the segmented subject. This can only reduce an existing mask.
                double visible=Math.Min(Math.Min(body.Points[13+side].Visibility,body.Points[15+side].Visibility),
                    Math.Min(body.Points[17+side].Visibility,body.Points[19+side].Visibility));
                if(visible<.65)continue;
                Point wrist=Joint(15+side),outer=Joint(17+side);
                Point tip=outer+.5*(Joint(19+side)-outer);
                double reach=(tip-wrist).Length;
                double forearm=(Joint(13+side)-wrist).Length;
                if(reach<5||forearm<1)continue;
                double confidence=Ease((visible-.65)/.15)*Ease((.39-reach/fw)/.089)*Ease((.36-reach/forearm)/.085);
                if(confidence>0)result.Add(new Limb{A=wrist,B=tip,Radius=.18*fw,Confidence=confidence});
            }
            return result;
        }
        private double PalmSkin(Point q,List<Limb> hands)
        {
            double allowed=1;
            foreach(var hand in hands){
                Vector d=q-hand.A,axis=hand.B-hand.A;
                if(d.LengthSquared>=hand.Radius*hand.Radius)continue;
                double projection=Vector.Multiply(d,axis)/Math.Max(1,axis.Length);
                double guard=Ease((hand.Radius-d.Length)/(.35*hand.Radius))*
                    Ease((.094*fw-projection)/(.05*fw));
                allowed*=1-guard*hand.Confidence;
            }
            return allowed;
        }
        private bool OtherLimbNear(Point q)
        {
            foreach(var other in bystanders){
                for(int side=0;side<2;side++){
                    foreach(int end in new[]{13+side,15+side,17+side,19+side,21+side}){
                        int start=end<=16?end-2:15+side;
                        if(!other.HasBone(start,end))continue;
                        var a=other.Points[start];var b=other.Points[end];
                        if(Segment(q,new Point(a.X*width,a.Y*height),new Point(b.X*width,b.Y*height),.32*fw)>0)return true;
                    }
                }
            }
            return false;
        }
        // A hidden wrist may be projected onto a warm check or a brown cuff.
        // Require a patch of skin around the joint rather than a single red stripe.
        private double JointSkin(Plane plane,int x,int y,bool wide)
        {
            double support=0,r=0,b=0,rr=0,bb=0;
            int step=Math.Max(1,(int)Math.Round((wide?.022:.017)*fw*plane.ScaleX));
            int extent=wide?3:2;double count=wide?49:25;
            for(int row=-extent;row<=extent;row++)for(int col=-extent;col<=extent;col++){
                Tone s=plane.At(x+col*step,y+row*step);
                if(!wide)support+=Skin(s,reference,true);
                Tone c=s.Normalized();
                r+=c.R;b+=c.B;rr+=c.R*c.R;bb+=c.B*c.B;
            }
            double variance=(rr+bb-(r*r+b*b)/count)/count;
            if(wide)return Ease((.010-variance)/.006);
            return Ease((support/25-.57)/.28)*Ease((.009-variance)/.0065);
        }
        private void Arms(WriteableBitmap output,FaceMesh[] others,PortraitKeep.Field keep,FaceWarpGuard brush)
        {
            double mono=Ease((.004-reference.R*reference.R-reference.B*reference.B)/.0036);
            var segments=ArmSegments(mono);
            var folded=FoldedHands();
            if(segments.Count==0)return;
            Rect bounds=Rect.Empty;foreach(var s in segments){var b=new Rect(s.A,s.B);b.Inflate(s.Radius,s.Radius);bounds.Union(b);}
            var rect=Clip(bounds);if(rect.Width<3||rect.Height<3)return;
            var plane=new Plane(source,rect,Math.Min(1,Math.Min(380/fw,780.0/Math.Max(rect.Width,rect.Height))));
            if(plane.W<2||plane.H<2)return;
            // For an exposed elbow a smooth patch can support a conservative
            // lift when the nearby wrist is only partially visible.
            if(v[14]>0&&mono>0)foreach(var e in segments)if(e.Elbow){
                int cx=(int)((e.A.X-plane.Left)*plane.ScaleX),cy=(int)((e.A.Y-plane.Top)*plane.ScaleY);
                int step=Math.Max(1,(int)Math.Round(.022*fw*plane.ScaleX));
                double m=0,sq=0;
                for(int row=-3;row<=3;row++)for(int col=-3;col<=3;col++){
                    double a=plane.At(cx+col*step,cy+row*step).Y;
                    m+=a;sq+=a*a;
                }
                double spread=Math.Sqrt(Math.Max(0,(sq-m*m/49)/49));
                e.Confidence*=1-mono*(1-.66*Ease((.032-spread)/.017));
            }
            var mask=new float[plane.W*plane.H];var joints=new float[mask.Length];var samples=new Samples();
            double tiny=1-Ease((.017*fw*plane.ScaleX-1)/.7);
            var handConfidence=v[14]>0&&tiny>0?new float[mask.Length]:null;
            for(int y=0;y<plane.H;y++){
                token.ThrowIfCancellationRequested();
                for(int x=0;x<plane.W;x++){
                    var q=plane.ToSource(x,y);double nx=q.X/width,ny=q.Y/height;
                    double owner=BodyAssets.Probability(body.Mask,nx,ny);
                    if(face.Regions.Value.Guard.At(nx,ny)>.01||owner<.65)continue;
                    double overlap=body.OtherPeople==null?0:BodyAssets.Probability(body.OtherPeople,nx,ny);
                    double bone=0,joint=0,hand=0,exposed=0;
                    foreach(var s in segments){
                        double w=Segment(q,s.A,s.B,s.Radius);
                        if(s.Joint){joint=Math.Max(joint,w);exposed=Math.Max(exposed,w*s.Confidence);}
                        else bone=Math.Max(bone,w);
                        if(s.Hand)hand=Math.Max(hand,w);
                    }
                    if(folded.Count>0&&bone>0)bone*=PalmSkin(q,folded);
                    if(bone==0)continue;
                    if((overlap>.20||owner-overlap<.60)&&(hand<.62||owner<.87||OtherLimbNear(q)))continue;
                    int i=y*plane.W+x;Tone t=plane.At(x,y);
                    mask[i]=(float)(bone*Skin(t,reference,true)*plane.Data[i*4+3]/65535.0);joints[i]=(float)exposed;
                    if(handConfidence!=null)handConfidence[i]=(float)hand;
                    // A rolled cuff can leave the hand as the only exposed skin. Sample its
                    // back as well as the arm and omit just the centre of the joint shadow.
                    if((v[11]>0||v[18]>0)&&mask[i]>0){
                        // Do not let a warm plaid or a cuff take part in
                        // either the colour reference or the output.
                        double support=JointSkin(plane,x,y,false);
                        if(support>0)support*=JointSkin(plane,x,y,true);
                        if(tiny>0)support=Math.Max(support,.66*tiny*hand*Skin(t,reference,true));
                        mask[i]*=(float)Ease((support-.18)/.62);
                    }
                    if(mask[i]>.52&&joint<.85&&(x&1)==0&&(y&1)==0)samples.Add(t);
                }
            }
            if(samples.Count<6)return;
            Tone arm=samples.Reference(),target=Blend(armReference,neck,v[12]);
            plane.Integrate(mask,token);int radius=Math.Max(2,(int)Math.Round(.15*fw*plane.ScaleX));
            for(int y=0;y<plane.H;y++)for(int x=0;x<plane.W;x++){
                int i=y*plane.W+x;if(mask[i]<=0)continue;
                Tone t=plane.At(x,y),near=plane.Mean(x,y,radius,t);
                double dr=Clamp((target.R-arm.R)*(t.Y+.15),-.14,.14)*v[11]*.72;
                double db=Clamp((target.B-arm.B)*(t.Y+.15),-.14,.14)*v[11]*.72;
                if(v[18]>0){
                    // Match each patch of exposed skin separately. A tinted sleeve or a
                    // differently lit forearm must not shift a hand already near the face.
                    Tone patch=plane.Mean(x,y,Math.Max(2,radius/3),near).Normalized();
                    double red=target.R-patch.R,blue=target.B-patch.B;
                    double difference=Math.Sqrt(red*red+blue*blue);
                    double mix=Ease((difference-.004)/.026)*v[18]*.72;
                    // Fade the shared arm cast out when local matching is active.
                    // An already matched hand must not receive the global cast.
                    dr=dr*(1-v[18])+mix*Clamp(red*(t.Y+.15),-.14,.14);
                    db=db*(1-v[18])+mix*Clamp(blue*(t.Y+.15),-.14,.14);
                }
                double dy=Clamp(Math.Max(.45*(arm.Y-t.Y),near.Y-t.Y)-.008,0,.105)*v[14]*joints[i]*.74;
                if(dy>0){
                    double fine=plane.Mean(x,y,1,t).Y-t.Y;
                    double support=JointSkin(plane,x,y,false);
                    if(support>0)support*=JointSkin(plane,x,y,true);
                    // A small hand can be narrower than the test area. Keep a
                    // conservative response where tracked fingertips confirm it.
                    if(handConfidence!=null)support=Math.Max(support,.65*tiny*handConfidence[i]);
                    // Avoid colour lifts on individual dark hairs crossing a joint.
                    support=Math.Min(support,Ease((support-.14)/.72))*Ease((t.Y-.49*arm.Y)/.09);
                    dy=Math.Max(0,dy-.46*Math.Max(0,fine)*v[14]*joints[i])*support;
                }
                plane.Store(i,dy,dr,db,mask[i]);
            }
            plane.Paint(source,output,rect,face,others,keep,brush,reference,token,true);
        }
        // A pose identifies a possible joint, not a patch of bare skin.
        // Confirm an exposed neighbourhood; keep the garment, nails, jewellery
        // and outline out of the local average. Use one field per side so a
        // full-length portrait does not require a frame-sized analysis buffer.
        private void LimbDetail(WriteableBitmap output,FaceMesh[] others,PortraitKeep.Field keep,
                                FaceWarpGuard brush,bool fingers,double strength)
        {
            double energy=reference.R*reference.R+reference.B*reference.B;
            bool mono=energy<.005;
            if(mono&&fingers)return;
            for(int side=0;side<2;side++){
                if(fingers?!body.HasPalm(side):!PortraitSkinControls.HasKnee(body,side))continue;
                var center=Joint((fingers?15:25)+side);
                double radius=fingers?.072*fw:.255*fw;
                var segments=new List<Limb>();
                if(fingers){
                    foreach(int id in new[]{17+side,19+side,21+side}){
                        if(!body.HasBone(15+side,id)||body.Points[id].Visibility<.65)continue;
                        var direction=Joint(id)-center;
                        if(direction.Length<6)continue;
                        segments.Add(new Limb{A=center+.43*direction,B=center+.89*direction,
                            Radius=Math.Min(radius,.16*direction.Length)});
                    }
                }else{
                    // A projected knee can be in the crook of a seated arm.
                    // Exclude either person's hand in this pose.
                    segments.Add(new Limb{A=center,B=center,Radius=radius});
                }
                if(segments.Count==0)continue;
                Rect bounds=Rect.Empty;
                foreach(var s in segments){var b=new Rect(s.A,s.B);b.Inflate(s.Radius,s.Radius);bounds.Union(b);}
                bounds.Inflate(3,3);
                var rect=Clip(bounds);if(rect.Width<8||rect.Height<8)continue;
                var plane=new Plane(source,rect,Math.Min(1,170.0/Math.Max(rect.Width,rect.Height)));
                int w=plane.W,h=plane.H;
                var mask=new float[w*h];
                int count=0;
                for(int y=1;y<h-1;y++){
                    token.ThrowIfCancellationRequested();
                    for(int x=1;x<w-1;x++){
                        Point q=plane.ToSource(x,y);
                        double weight=0;
                        foreach(var s in segments)weight=Math.Max(weight,Segment(q,s.A,s.B,s.Radius));
                        if(weight<=0)continue;
                        double nx=q.X/width,ny=q.Y/height;
                        if(BodyAssets.Probability(body.Mask,nx,ny)<.80||
                            face.Regions.Value.Guard.At(nx,ny)>.01||
                            body.OtherPeople!=null&&BodyAssets.Probability(body.OtherPeople,nx,ny)>.08)continue;
                        if(!fingers){
                            for(int a=0;a<2;a++)
                                if(body.Visible[15+a]&&(q-Joint(15+a)).Length<.42*fw)weight=0;
                        }
                        if(weight==0)continue;
                        Tone t=plane.At(x,y),n=t.Normalized();
                        double projection=(n.R*reference.R+n.B*reference.B)/Math.Max(.005,energy);
                        double offAxis=Math.Abs(n.R*reference.B-n.B*reference.R)/Math.Sqrt(Math.Max(.005,energy));
                        if(mono){
                            // A monochrome photograph provides no hue evidence.
                            // Only use fully tracked, well exposed, smooth limbs.
                            if(body.Points[25+side].Visibility<.92||body.Points[27+side].Visibility<.90)continue;
                            weight*=Ease((t.Y-.69*reference.Y)/.14)*Ease((.32-Math.Abs(t.Y-reference.Y))/.16);
                        }else weight*=Skin(t,reference,true)*Ease((projection-.34)/.30)*Ease((.125-offAxis)/.074);
                        weight*=plane.Data[(y*w+x)*4+3]/65535.0;
                        mask[y*w+x]=(float)weight;
                        if(weight>.55)count++;
                    }
                }
                if(count<12||count<(fingers?.018:.14)*w*h)continue;
                plane.Integrate(mask,token);
                int r=Math.Max(2,(int)Math.Round(radius*plane.ScaleX*(fingers?.42:.48)));
                int sample=Math.Max(1,(int)Math.Round(.40*r));
                for(int y=sample;y<h-sample;y++){
                    token.ThrowIfCancellationRequested();
                    for(int x=sample;x<w-sample;x++){
                        int i=y*w+x;
                        if(mask[i]<=.01)continue;
                        Tone t=plane.At(x,y),near=plane.Mean(x,y,1,t),mid=plane.Mean(x,y,r,t);
                        double depth=mid.Y-near.Y,peaks=0,support=0;
                        if(depth<.004)continue;
                        foreach(var d in Cross){
                            int u=x+sample*d[0],v0=y+sample*d[1];
                            peaks=Math.Max(peaks,Math.Abs(plane.At(u,v0).Y-near.Y));
                            support+=mask[v0*w+u];
                        }
                        // Leave bone curvature, threadlike edges and deep gaps
                        // between fingers alone. The original grain is untouched.
                        double confidence=Ease((support-3.2)/3.0)*Ease((.18-peaks)/.095);
                        double lift=strength*confidence*Math.Min(fingers?.045:.062,(fingers?.64:.82)*(depth-.004));
                        plane.Store(i,lift,0,0,mask[i]);
                    }
                }
                plane.Paint(source,output,rect,face,others,keep,brush,reference,token,true,false,true);
            }
        }
        internal void Apply(WriteableBitmap output,FaceMesh[] others,PortraitKeep.Field keep,LocalEdits.AreaMark[] guards)
        {
            bool extended=v[10]>0||v[12]>0||v[13]>0;
            var box=face.Box;
            var bounds=new Rect(box.x*width,box.y*height,box.w*width,box.h*height);
            neckOffset=ProfileOffset();
            profileNeck=neckOffset!=0;
            if(extended){var collar=new Rect(p[152]+neckOffset*axis+.19*fh*down,new Size());collar.Inflate(.41*fw,.37*fh);bounds.Union(collar);bounds.Inflate(.09*fw,.02*fh);}
            var rect=Clip(bounds);if(rect.Width<3||rect.Height<3)return;
            var scale=Math.Min(1,Math.Min(400/Math.Max(1,fw),700.0/Math.Max(rect.Width,rect.Height)));
            var plane=new Plane(source,rect,scale);
            if(plane.W<3||plane.H<3||!Measure(plane))return;
            var brush=guards!=null&&guards.Length>0?new FaceWarpGuard(guards,width,height,.5,token):null;
            if(v.Where((n,k)=>k!=8&&k!=11&&k!=12&&k!=14&&k!=18&&k!=20&&k!=21).Any(n=>n>0)){
                FaceField(plane);plane.Paint(source,output,rect,face,others,keep,brush,reference,token,false,RecoverShadows,v[9]>0||v[15]>0||v[16]>0,profileNeck||v[15]>0,v[16]>0&&!profileNeck&&v[15]==0);
            }
            if(v[4]>0)ForeheadMargin(output,others,keep,brush);
            if(body!=null&&(v[11]>0||v[14]>0||v[18]>0))Arms(output,others,keep,brush);
            if(body!=null){
                if(v[20]>0)LimbDetail(output,others,keep,brush,false,v[20]);
                if(v[21]>0)LimbDetail(output,others,keep,brush,true,v[21]);
            }
        }
    }
}
#endif

