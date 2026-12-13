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
        private sealed class Appearance
        {
            internal CrownProfile Crown;
            internal double Brow,Lip,Blush,Yellow,Even,Gum,Fold,Shadow,Part,Smooth,Volume,Hairline,Temple,Flyaway;
            internal bool Makeup,Teeth,Chin,Hair,Active;
            internal double EyeShadowFade,Liner,Mascara;
            internal EyeShadowColour LeftShadow,RightShadow;
            internal BrowTint LeftBrow,RightBrow;
            internal PortraitFringe Fringe;
            internal double LightFlyaway,LipLight,LipSat,LipRelief,OriginalFade;
            internal ColorSample Skin;
            internal ColorSample? LipTarget;
            internal LipColourGate LipEdges;
            internal bool FitLip,FillLip;
            internal FittedLipColour FittedLip;
            internal Appearance(double[] values){
                Func<string,double> get=k=>PortraitDetailControls.Amount(values,k);
                LipRelief=get("lip_relief");LipLight=get("lip_lightness");LipSat=get("lip_saturation");OriginalFade=get("makeup_fade");
                EyeShadowFade=get("shadow_makeup_fade");Liner=get("eyeliner_fade");Mascara=get("mascara_fade");
                Brow=get("brow_color");Lip=get("lip_color");Blush=get("blush");Yellow=get("teeth_yellow");Even=get("teeth_even");
                // RGB is stored as one integer plus one. Zero preserves legacy lip recipes.
                int swatch=(int)Math.Round(get("lip_swatch")*100)-1;
                FitLip=swatch>=0x1000000;FillLip=swatch>=0x2000000;
                if(FitLip)swatch&=0xffffff;
                if(swatch>=0)LipTarget=new ColorSample((swatch>>16)/255d,((swatch>>8)&255)/255d,(swatch&255)/255d);
                Gum=get("gum_show");Fold=get("double_chin");Shadow=get("chin_shadow");
                Part=get("hair_part");Smooth=get("hair_smooth");Volume=get("hair_volume");Hairline=get("hairline");
                Temple=get("hair_temple");Flyaway=get("hair_flyaway");
                Makeup=Liner>0||Mascara>0||EyeShadowFade!=0||Brow!=0||Lip!=0||Blush!=0||LipLight!=0||LipSat!=0||LipRelief!=0||OriginalFade!=0;Teeth=Even!=0||Yellow!=0||Gum!=0;Chin=Fold!=0||Shadow!=0;
                Hair=Part!=0||Smooth!=0||Volume!=0||Hairline!=0||Temple!=0||Flyaway!=0;Active=Makeup||Teeth||Chin||Hair;
            }
        }
        private struct ColorSample
        {
            internal double R,G,B;
            internal double Y{get{return .299*R+.587*G+.114*B;}}
            internal ColorSample(double r,double g,double b){R=r;G=g;B=b;}
            internal void Mix(ColorSample c,double t){R+=t*(c.R-R);G+=t*(c.G-G);B+=t*(c.B-B);}
            internal void Light(double t){R+=t;G+=t;B+=t;}
        }
        // Only the independently verified eye is usable on a partial face.
        // The polygon is a search band, not a uniform layer of makeup. Sample
        // across the arch on both sides and retain the local hair contrast.
        private sealed class BrowTint
        {
            private readonly PortraitRegion band;
            private readonly Point head;
            private readonly Vector axis,offset;
            private readonly double length;
            private readonly bool partial;
            internal BrowTint(FaceMesh face,Frame f,bool left)
            {
                partial=face.VerifiedParts;
                band=left?face.Regions.Value.LeftBrow:face.Regions.Value.RightBrow;
                head=left?f.Mid(107,55):f.Mid(336,285);
                Point tail=left?f.Mid(70,46):f.Mid(300,276);
                length=(tail-head).Length;
                axis=(tail-head)/Math.Max(1,length);
                offset=Math.Min(.145*length,.047*Math.Max(f.Height,f.Breadth))*f.Down;
            }
            internal double Weight(Strip tile,Point p,double x,double y,double light,PortraitFringe fringe)
            {
                double support=band.At(x,y);
                if(support<=0||length<9)return 0;
                double t=Vector.Multiply(p-head,axis)/length;
                if(partial){
                    support*=Fade((t-.045)/.110);
                    // A connected dark fringe can include the brow itself.
                    // Restrict the temple end only; the visible arch still
                    // requires photographed contrast against the forehead.
                    if(fringe!=null&&t>.46)support*=1-Fade((t-.46)/.17)*fringe.At(p.X-.5,p.Y-.5);
                }
                if(support<=0)return 0;
                Point v=new Point(p.X-.5,p.Y-.5);
                Point above=v-offset,below=v+offset;
                double d=Math.Max(1,.13*offset.Length);
                double a=tile.ShadeMean(above.X,above.Y,d),b=tile.ShadeMean(below.X,below.Y,d);
                double local=.57*Math.Max(a,b)+.43*Math.Min(a,b);
                double contrast=(local-light)/Math.Max(.065,local);
                return support*Fade((contrast-.09)/.265)*Fade((.78-light)/.37);
            }
        }
        private sealed class LipColourGate
        {
            private readonly double skinR,skinB,axisR,axisB,distance;
            private readonly PortraitRegion opening;
            private static double Red(ColorSample c){return (c.R-c.G)/(.22+c.Y);}
            private static double Blue(ColorSample c){return (c.B-c.G)/(.22+c.Y);}

            internal LipColourGate(BitmapSource source,FaceMesh face,Frame f)
            {
                if(face.MouthOpen)opening=new PortraitRegion(face,FaceMesh.Mouth,2.5,1.8);
                int[] outer={37,0,267,84,17,314},inner={82,13,312,87,14,317};
                double lipR=0,lipB=0,baseR=0,baseB=0;
                for(int i=0;i<outer.Length;i++){
                    Point edge=f.P[outer[i]];
                    Vector band=edge-f.P[inner[i]];
                    var lip=ReadPoint(source,edge-.52*band);
                    var skin=ReadPoint(source,edge+.85*band);
                    lipR+=Red(lip);lipB+=Blue(lip);baseR+=Red(skin);baseB+=Blue(skin);
                }
                skinR=baseR/outer.Length;skinB=baseB/outer.Length;
                axisR=lipR/outer.Length-skinR;axisB=lipB/outer.Length-skinB;
                distance=axisR*axisR+axisB*axisB;
            }

            internal double Weight(ColorSample c,double x,double y){
                double weight=opening==null?1:1-opening.At(x,y);
                if(distance<.004||weight<=0)return weight;
                double u=((Red(c)-skinR)*axisR+(Blue(c)-skinB)*axisB)/distance;
                return weight*Fade((u+.12)/.76);
            }
        }
        private static ColorSample Sample(Strip strip,double x,double y){
            return new ColorSample(strip.Value(x,y,0),strip.Value(x,y,1),strip.Value(x,y,2));
        }
        private static ColorSample ReadPoint(BitmapSource src,Point p)
        {
            var v=new ushort[4];
            src.CopyPixels(new Int32Rect(Math.Min(src.PixelWidth-1,Math.Max(0,(int)p.X)),Math.Min(src.PixelHeight-1,Math.Max(0,(int)p.Y)),1,1),v,8,0);
            return new ColorSample(v[0]/65535d,v[1]/65535d,v[2]/65535d);
        }
        private static double Fade(double x){return PortraitRegion.Ease(x);}
        private static double Oval(Point p,Point c,Vector ax,Vector ay,double rx,double ry){
            var d=p-c;double u=Vector.Multiply(d,ax)/rx,v=Vector.Multiply(d,ay)/ry;
            return Fade(1-u*u-v*v);
        }
        private sealed class MouthAppearance
        {
            internal Point Center;internal Vector Axis,Down;
            internal double Width,Gap,ToothYellow;
            private readonly double[] gum=new double[25];
            private readonly double upperReach;
            internal MouthAppearance(Frame f,BitmapSource src,FaceMesh face)
            {
                Axis=f.P[308]-f.P[78];Width=Axis.Length;Axis.Normalize();Down=new Vector(-Axis.Y,Axis.X);
                if(Vector.Multiply(Down,f.Down)<0)Down=-Down;
                Center=f.P[13];Gap=Math.Max(1,Vector.Multiply(f.P[14]-Center,Down));
                var yellows=new List<double>();
                for(int i=0;i<gum.Length;i++){
                    double u=(i+0.5)/gum.Length-.5;Point start=Center+u*Width*Axis;
                    Point corner=f.P[i<gum.Length/2?78:308];start+=Vector.Multiply(corner-Center,Down)*2*Math.Abs(u)*Down;
                    int reds=0;
                    for(int j=0;j<15;j++){
                        Point p=start+Gap*j/14*Down;
                        if(face.Regions.Value.Mouth.At(p.X/src.PixelWidth,p.Y/src.PixelHeight)<.6)continue;
                        var c=ReadPoint(src,p);
                        if(Tooth(c)>.45){yellows.Add((c.R+c.G)*.5-c.B);if(reds>=2&&gum[i]==0)gum[i]=Math.Min(.17*Gap,reds*Gap/18);reds=0;}
                        else if(c.R>c.G+.065&&c.R>1.13*c.G&&c.G>.43*c.R&&c.Y>.20)reds++;
                        else reds=0;
                    }
                }
                // Individual tooth peaks leave discontinuous photographic samples. Moving each bin
                // independently would scallop the lipstick edge. The upper lip moves as one arc.
                var tissue=gum.Where(g=>g>0).OrderBy(g=>g).ToArray();
                double shift=tissue.Length>=4?tissue[tissue.Length/2]*Math.Min(1,tissue.Length/9d):0;
                // Bound the displacement gradient across the upper lip. A large opening
                // can otherwise sample one row of lip texture into a visible vertical streak.
                double lipReach=.91*(f.P[13]-f.P[0]).Length;
                // Allow subpixel fitting differences in small faces.
                double limit=.44*lipReach+.75;
                upperReach=lipReach+Math.Min(.45*lipReach,2*Math.Max(0,shift-limit));
                shift=Math.Min(shift,limit);
                for(int i=0;i<gum.Length;i++){
                    double u=2*(i+.5)/gum.Length-1;
                    gum[i]=shift*Fade((1-u*u)/.74);
                }
                yellows.Sort();if(yellows.Count>0)ToothYellow=yellows[yellows.Count/2];
            }
            internal static double Tooth(ColorSample c){
                return Fade((c.Y-.26)/.30)*Fade((.29-Math.Abs(c.R-c.G))/.15)*Fade((.32-Math.Abs(c.G-c.B))/.19)*
                    Fade((.28-(c.R-c.G)/Math.Max(.15,c.Y))/.17);
            }
            internal void Apply(Strip strip,Frame f,Point p,double mouth,Appearance a,ref ColorSample c){
                if(a.Gum>0){
                    Vector d=p-Center;double u=Vector.Multiply(d,Axis)/Width;
                    if(Math.Abs(u)<.49){
                        double bin=Math.Max(0,Math.Min(gum.Length-1,(u+.5)*gum.Length-.5));
                        int i=(int)bin;double g=gum[i]+(gum[Math.Min(gum.Length-1,i+1)]-gum[i])*(bin-i);
                        double sy=Vector.Multiply(d,Down)-2*Math.Abs(u)*Vector.Multiply(f.P[u<0?78:308]-Center,Down);
                        double shift=a.Gum*g*Fade(1-Math.Abs(sy)/Math.Max(1,sy<0?upperReach:.54*Gap));
                        if(shift>.01){var src=Sample(strip,p.X-.5-shift*Down.X,p.Y-.5-shift*Down.Y);c.Mix(src,1);}
                    }
                }
                if(mouth<=0)return;
                double tooth=Tooth(c);
                if(f.Dental!=null)tooth=f.Dental.Tone(p.X,p.Y,c.R,c.G,c.B,tooth);
                tooth*=mouth;
                double yellow=.5*(c.R+c.G)-c.B;
                double change=tooth*(.63*a.Yellow*Math.Max(0,yellow)+.58*a.Even*(yellow-ToothYellow));
                // Cancel blue/yellow error at constant luminance, retaining enamel edges and specular reflections.
                c.R-=.114*change;c.G-=.114*change;c.B+=.886*change;
            }
        }
        private static BitmapSource ApplyDetailAppearance(BitmapSource source,PortraitScene scene,IDictionary<string,double> values,
            LocalEdits.MaskSet masks,CancellationToken cancel)
        {
            WriteableBitmap output=null;
            for(int index=0;index<scene.Faces.Length;index++){
                var amounts=PortraitControls.Keys.Select(key=>Amount(values,PortraitControls.Key(index,key))).ToArray();
                var a=new Appearance(amounts);if(!a.Active)continue;
                if(output==null)output=new WriteableBitmap(source);
                PaintDetail(source,output,scene,index,amounts,a,masks,cancel);
            }
            if(output==null)return source;
            output.Freeze();return output;
        }
        private static void PaintDetail(BitmapSource source,WriteableBitmap output,PortraitScene scene,int index,double[] v,
            Appearance a,LocalEdits.MaskSet masks,CancellationToken cancel)
        {
            var face=scene.Faces[index];var b=face.Box;
            int w=source.PixelWidth,h=source.PixelHeight;
            bool lipOnly=(a.Lip>0||a.LipRelief!=0||a.LipLight!=0||a.LipSat!=0)&&a.Brow==0&&a.Blush==0&&a.OriginalFade==0&&a.EyeShadowFade==0&&a.Liner==0&&a.Mascara==0&&!a.Teeth&&!a.Hair&&!a.Chin;
            bool needsFrame=!lipOnly||a.Lip>0&&a.LipTarget.HasValue&&!a.FitLip;
            var f=needsFrame?new Frame(face,w,h,v):null;var regions=face.Regions.Value;
            if(a.LipRelief!=0||a.LipLight!=0||a.LipSat!=0||a.OriginalFade>0||a.Lip>0&&a.FitLip)
                a.FittedLip=FittedLipColour.For(source,face,a.OriginalFade>0);
            if(a.Lip>0&&a.LipTarget.HasValue&&!a.FitLip)a.LipEdges=new LipColourGate(source,face,f);
            if(a.EyeShadowFade>0||a.Liner>0||a.Mascara>0){
                if(face.EyeVisible(0)&&face.LeftOpen)a.LeftShadow=new EyeShadowColour(source,face,f,true);
                if(face.EyeVisible(1)&&face.RightOpen)a.RightShadow=new EyeShadowColour(source,face,f,false);
            }
            if(a.OriginalFade>0){
                // Paired lateral lower cheeks supply the photographed skin undertone at this exposure.
                a.Skin=ReadPoint(source,f.Mid(147,172));a.Skin.Mix(ReadPoint(source,f.Mid(376,397)),.5);
            }
            var hair=a.Hair?PortraitDetailHair.Locate(masks,scene,index):null;
            if(a.Hair&&hair==null)throw new InvalidOperationException("请先为此人物创建头发选区。");
            var hairAt=hair==null?null:LocalEdits.MatchPrediction(hair.Alpha,w,h);
            var outer=a.Flyaway>0?PortraitDetailHair.Locate(masks,scene,index,true):null;
            var outerAt=outer==null?null:LocalEdits.MatchPrediction(outer.Alpha,w,h);
            if(a.Volume!=0&&hairAt!=null)a.Crown=new CrownProfile(f,hairAt);
            if(outerAt!=null)a.LightFlyaway=a.Flyaway*LightStrandSupport(source,f,hairAt);
            var corrected=outer!=null&&masks.layers.Any(layer=>layer.kind=="hair"&&
                (layer.guard!=null||layer.strokes!=null&&layer.strokes.Any(stroke=>stroke.kind=="erase"||stroke.kind=="maskErase"||stroke.kind=="protect")));
            var outerAllowance=corrected?LocalEdits.MatchPrediction(LocalEdits.PortraitHairCoverage(masks,w,h),w,h):null;
            var mouth=a.Teeth?new MouthAppearance(f,source,face):null;
            if(a.Yellow>0||a.Even>0)f.Dental=DentalGuards.Find(source,f);
            var chin=a.Chin?ReadPoint(source,f.Mid(152,17)):new ColorSample();
            var chinWire=a.Chin&&face.EyeBits!=255?PortraitGuardCache.Get(source,face,cancel,false,true):null;
            double sideReach=a.Flyaway>0?1.40:a.Hair?.50:.06;
            int x0=Math.Max(0,(int)Math.Floor((b.x-sideReach*b.w)*w)),x1=Math.Min(w,(int)Math.Ceiling((b.x+(1+sideReach)*b.w)*w));
            int y0=Math.Max(0,(int)Math.Floor((b.y-(a.Hair?.75:.045)*b.h)*h)),y1=Math.Min(h,(int)Math.Ceiling((b.y+(a.Chin?1.30:1.06)*b.h)*h));
            if(a.Teeth&&a.Gum==0&&!a.Makeup&&!a.Hair&&!a.Chin){
                regions.Mouth.IntersectPixels(w,h,ref x0,ref y0,ref x1,ref y1);
                if(x0>=x1||y0>=y1)return;
            }
            if(lipOnly){
                if(a.FittedLip!=null){var box=a.FittedLip.Bounds;x0=box.X;y0=box.Y;x1=x0+box.Width;y1=y0+box.Height;}
                else regions.Lips.IntersectPixels(w,h,ref x0,ref y0,ref x1,ref y1);
                if(x0>=x1||y0>=y1)return;
            }
            bool ink=a.Liner>0||a.Mascara>0;
            bool inkOnly=ink&&!a.Teeth&&!a.Hair&&!a.Chin&&a.Lip==0&&a.LipRelief==0&&a.LipLight==0&&a.LipSat==0&&a.Brow==0&&a.Blush==0&&a.OriginalFade==0&&a.EyeShadowFade==0;
            if(a.Brow>0&&!ink&&!a.Teeth&&!a.Hair&&!a.Chin&&a.Lip==0&&a.LipRelief==0&&a.LipLight==0&&a.LipSat==0&&a.Blush==0&&a.OriginalFade==0&&a.EyeShadowFade==0){
                int l=x0,t=y0,r=x1,bottom=y1;
                regions.LeftBrow.IntersectPixels(w,h,ref l,ref t,ref r,ref bottom);
                regions.RightBrow.IntersectPixels(w,h,ref x0,ref y0,ref x1,ref y1);
                if(!face.VerifiedParts||face.EyeVisible(0)){
                    if(face.VerifiedParts){x0=l;x1=r;y0=t;y1=bottom;}
                    else{x0=Math.Min(x0,l);x1=Math.Max(x1,r);y0=Math.Min(y0,t);y1=Math.Max(y1,bottom);}
                }
                if(x0>=x1||y0>=y1)return;
            }
            if(inkOnly){
                int l=w,t=h,r=0,bottom=0;
                if(a.LeftShadow!=null)a.LeftShadow.IncludeBand(w,h,ref l,ref t,ref r,ref bottom);
                if(a.RightShadow!=null)a.RightShadow.IncludeBand(w,h,ref l,ref t,ref r,ref bottom);
                x0=Math.Max(x0,l);y0=Math.Max(y0,t);x1=Math.Min(x1,r);y1=Math.Min(y1,bottom);
                if(x0>=x1||y0>=y1)return;
            }
            if(a.Brow>0){
                if(!face.VerifiedParts||face.EyeVisible(0))a.LeftBrow=new BrowTint(face,f,true);
                if(!face.VerifiedParts||face.EyeVisible(1))a.RightBrow=new BrowTint(face,f,false);
                if(face.VerifiedParts)a.Fringe=PortraitFringe.Find(source,face,cancel);
            }
            bool croppedBridge=face.VerifiedParts&&(face.Points[168].X<=.001||face.Points[168].X>=.999);
            var glasses=((ink||a.EyeShadowFade>0||a.Brow>0)&&(face.UnobstructedEyes||croppedBridge)||a.Blush>0)
                ?PortraitGuardCache.Get(source,face,cancel,true,false):null;
            int pad=lipOnly?0:(int)Math.Ceiling(3+(ink?.085:.067)*Math.Max(f.Breadth,f.Height)),left=Math.Max(0,x0-pad),right=Math.Min(w,x1+pad);
            var others=scene.Faces.Where(other=>other!=face).ToArray();
            var keep=scene.KeepMarks.Where(k=>k.face==index).ToArray();var keepField=keep.Length>0?new PortraitKeep.Field(keep,(double)w/h):null;
            var guards=masks!=null&&masks.HasFaceGuards?new FaceWarpGuard(masks.faceGuards,w,h,3,cancel):null;
            for(int y=y0;y<y1;){
                cancel.ThrowIfCancellationRequested();
                int rows=Math.Min(Math.Max(1,Math.Min(80,1024*1024/Math.Max(8,8*(right-left)))),y1-y);
                int first=Math.Max(0,y-pad),last=Math.Min(h,y+rows+pad);
                var rect=new Int32Rect(x0,y,x1-x0,rows);
                var tile=new Strip{X=left,Y=first,Width=right-left,Height=last-first,Data=new ushort[checked((right-left)*(last-first)*4)]};
                source.CopyPixels(new Int32Rect(left,first,tile.Width,tile.Height),tile.Data,tile.Width*8,0);
                var dest=lipOnly&&others.Length==0?tile.Data:new ushort[checked(rect.Width*rows*4)];
                if(dest!=tile.Data)output.CopyPixels(rect,dest,rect.Width*8,0);
                for(int py=y;py<y+rows;py++)for(int px=x0;px<x1;px++){
                    var p=new Point(px+.5,py+.5);double nx=p.X/w,ny=p.Y/h;
                    bool otherPerson=false,otherHair=false;
                    foreach(var other in others){
                        var ob=other.Box;
                        if(nx>=ob.x&&nx<=ob.x+ob.w&&ny>=ob.y&&ny<=ob.y+ob.h&&other.Regions.Value.Guard.At(nx,ny)>.02){otherPerson=true;break;}
                        if(a.Hair){
                            double headX=(nx-ob.x)/ob.w-.5,headY=(ny-ob.y)/ob.h-.19;
                            if(headX*headX/1.06+headY*headY/.97<1)otherHair=true;
                        }
                    }
                    if(otherPerson)continue;
                    int at=((py-y)*rect.Width+px-x0)*4;if(dest[at+3]!=65535)continue;
                    double coverage=a.FittedLip==null?0:a.FittedLip.At(p,false,a.FillLip);
                    if(lipOnly&&a.FittedLip!=null&&coverage==0&&!(a.Lip>0&&!a.FitLip))continue;
                    int pixel=((py-first)*tile.Width+px-left)*4;
                    var original=new ColorSample(tile.Data[pixel]/65535d,tile.Data[pixel+1]/65535d,tile.Data[pixel+2]/65535d);var c=original;
                    if(!inkOnly&&a.Makeup&&(coverage>0||regions.Guard.At(nx,ny)>0))Makeup(f,regions,p,nx,ny,a,coverage,tile,glasses,ref c);
                    if(ink){
                        if(a.LeftShadow!=null)a.LeftShadow.FadeInk(tile,p,nx,ny,a.Liner,a.Mascara,glasses,ref c);
                        if(a.RightShadow!=null)a.RightShadow.FadeInk(tile,p,nx,ny,a.Liner,a.Mascara,glasses,ref c);
                    }
                    if(a.Teeth)mouth.Apply(tile,f,p,regions.Mouth.At(nx,ny),a,ref c);
                    if(a.Chin)ChinDetail(tile,f,p,chin,a,chinWire,ref c);
                    if(a.Hair&&!otherHair)HairDetail(tile,f,p,hairAt,outerAt,outerAllowance,a,ref c);
                    if(c.R==original.R&&c.G==original.G&&c.B==original.B)continue;
                    double protect=keepField==null?1:keepField.SkinWeight(nx,ny);
                    if(guards!=null){double dx=1,dy=0;guards.Limit(px,py,ref dx,ref dy);protect*=dx;}
                    original.Mix(c,protect);
                    dest[at]=Encode(original.R);dest[at+1]=Encode(original.G);dest[at+2]=Encode(original.B);
                }
                output.WritePixels(rect,dest,rect.Width*8,0);y+=rows;
            }
        }
        private static void Makeup(Frame f,PortraitRegions m,Point p,double x,double y,Appearance a,double coverage,Strip tile,PortraitAccessoryGuard glasses,ref ColorSample c)
        {
            if(a.OriginalFade>0){
                double cheeks=Math.Max(Oval(p,f.Mid(116,205),f.Axis,f.Down,.19*f.Breadth,.10*f.Height),
                    Oval(p,f.Mid(345,425),f.Axis,f.Down,.19*f.Breadth,.10*f.Height))*m.Outline.At(x,y);
                // Attenuate local lip and cheek pigment while leaving original shading and pores in place.
                double scale=Math.Min(1.5,c.Y/Math.Max(.02,a.Skin.Y));
                var undertone=new ColorSample(c.Y+scale*(a.Skin.R-a.Skin.Y),c.Y+scale*(a.Skin.G-a.Skin.Y),c.Y+scale*(a.Skin.B-a.Skin.Y));
                c.Mix(undertone,a.OriginalFade*Math.Max(.77*a.FittedLip.At(p,true),.55*cheeks));
            }
            if(a.EyeShadowFade>0){
                if(a.LeftShadow!=null)a.LeftShadow.FadeAt(p,x,y,a.EyeShadowFade,glasses,ref c);
                if(a.RightShadow!=null)a.RightShadow.FadeAt(p,x,y,a.EyeShadowFade,glasses,ref c);
            }
            if(a.Brow>0){
                double left=a.LeftBrow==null?0:a.LeftBrow.Weight(tile,p,x,y,c.Y,a.Fringe);
                double right=a.RightBrow==null?0:a.RightBrow.Weight(tile,p,x,y,c.Y,a.Fringe);
                double weight=Math.Max(left,right);
                if(weight>0&&glasses!=null&&(glasses.HasLensBridge||glasses.PartialBridge))
                    weight*=Fade((glasses.PigmentClearance((int)p.X,(int)p.Y)-.001*f.Breadth)/Math.Max(1,.004*f.Breadth));
                c.Light(-a.Brow*weight*.33*c.Y);
            }
            if(a.Lip>0){
                double amount=m.Lips.At(x,y)*(1-m.Mouth.At(x,y))*a.Lip;
                if(a.LipTarget.HasValue){
                    var shade=a.LipTarget.Value;
                    amount=a.FitLip?coverage*a.Lip:amount*a.LipEdges.Weight(c,x,y);
                    // Preserve local luminance contrast and keep the colour inside the display gamut.
                    if(a.FillLip)amount=a.FittedLip.Preserve(amount,x,y,c);
                    double light=a.FillLip?c.Y+.085*(shade.Y-c.Y)*Fade(c.Y/.26)*(1-Fade((c.Y-.49)/.26)):.83*c.Y+.17*shade.Y;
                    double r=shade.R-shade.Y,g=shade.G-shade.Y,b=shade.B-shade.Y;
                    double high=Math.Max(.00001,Math.Max(r,Math.Max(g,b)));
                    double low=Math.Max(.00001,-Math.Min(r,Math.Min(g,b)));
                    double scale=Math.Min(1,Math.Min((1-light)/high,light/low));
                    c.Mix(new ColorSample(light+scale*r,light+scale*g,light+scale*b),amount);
                }else{
                    double mid=.35+.65*(1-Math.Abs(2*c.Y-1));
                    c.R+=amount*.13*(1-c.R)*mid;c.G-=amount*.095*c.G*mid;c.B-=amount*.028*c.B*mid;
                }
            }
            if(coverage>0&&(a.LipSat!=0||a.LipLight!=0)){
                double light=c.Y, sat=1+coverage*(a.LipSat<0?.84:.65)*a.LipSat;
                double high=Math.Max(.00001,Math.Max(c.R,Math.Max(c.G,c.B))-light);
                double low=Math.Max(.00001,light-Math.Min(c.R,Math.Min(c.G,c.B)));
                sat=Math.Min(sat,Math.Min((1-light)/high,light/low));
                c=new ColorSample(light+(c.R-light)*sat,light+(c.G-light)*sat,light+(c.B-light)*sat);
                double room=a.LipLight<0?Math.Min(c.R,Math.Min(c.G,c.B)):1-Math.Max(c.R,Math.Max(c.G,c.B));
                c.Light(.40*a.LipLight*coverage*Math.Max(0,room));
            }
            if(coverage>0&&a.LipRelief!=0){
                // Strengthen or soften the photographed lip highlight without inventing a new light direction.
                double relief=Math.Max(-.13,Math.Min(.13,c.Y-a.FittedLip.MedianLight))*.68*a.LipRelief*coverage;
                c.Light(Math.Max(-Math.Min(c.R,Math.Min(c.G,c.B)),Math.Min(1-Math.Max(c.R,Math.Max(c.G,c.B)),relief)));
            }
            if(a.Blush>0){
                double cheeks=Math.Max(Oval(p,f.Mid(116,205),f.Axis,f.Down,.16*f.Breadth,.095*f.Height),
                    Oval(p,f.Mid(345,425),f.Axis,f.Down,.16*f.Breadth,.095*f.Height));
                double amount=cheeks*m.Outline.At(x,y)*a.Blush;
                if(amount>0&&glasses!=null&&(glasses.HasLensBridge||glasses.PartialBridge))
                {
                    // Geometry clearance includes travel, which would suppress
                    // the entire cheek. Check both sides of the local rim instead.
                    double r=Math.Max(2,Math.Min(7,.009*f.Breadth));
                    double cx=p.X-.5,cy=p.Y-.5;
                    double hi=tile.Lum(cx+r*f.Down.X,cy+r*f.Down.Y);
                    double lo=tile.Lum(cx-r*f.Down.X,cy-r*f.Down.Y);
                    double outer=Math.Max(4,r*1.5);
                    double top=tile.Lum(cx+outer*f.Down.X,cy+outer*f.Down.Y);
                    double bottom=tile.Lum(cx-outer*f.Down.X,cy-outer*f.Down.Y);
                    double ridge=Math.Max(Math.Min(hi,lo),Math.Min(top,bottom))-c.Y;
                    double line=Fade((ridge-.026)/.064);
                    double dist=glasses.PigmentClearance((int)p.X,(int)p.Y);
                    double wire=1-Fade((dist+.8)/Math.Max(1,.003*f.Breadth));
                    double edge=Fade((Math.Max(Math.Abs(hi-c.Y),Math.Abs(lo-c.Y))-.046)/.098);
                    amount*=(1-line)*(1-wire*edge);
                }
                // A red cast or an existing blush consumes the available
                // cheek chroma. Avoid stacking a second patch of saturated pink.
                amount*=1-.45*Fade(((c.R-c.G)-.45*Math.Max(0,c.G-c.B)-.16)/.165);
                amount*=Fade((c.Y-.028)/.15)*Fade((.987-c.Y)/.13);
                c.R+=amount*.10*(1-c.R);c.G-=amount*.057*c.G;c.B+=amount*.017*(1-c.B);
            }
        }
        // Only the confidence used to choose displacement is low-passed.
        // Moving the sample location separately at every pore tears a hard
        // cast shadow into isolated speckles. Keep actual colour unfiltered.
        private static ColorSample ChinGuide(Strip tile,double x,double y,int radius)
        {
            int cx=(int)Math.Round(x)-tile.X, cy=(int)Math.Round(y)-tile.Y;
            int x0=Math.Max(0,cx-radius), x1=Math.Min(tile.Width-1,cx+radius);
            int y0=Math.Max(0,cy-radius), y1=Math.Min(tile.Height-1,cy+radius);
            int r=0,g=0,b=0,count=0;
            for (int row=y0;row<=y1;row++)
                for (int col=x0;col<=x1;col++) {
                    int i=(row*tile.Width+col)*4;
                    if(tile.Data[i+3]!=65535) continue;
                    r+=tile.Data[i];g+=tile.Data[i+1];b+=tile.Data[i+2];count++;
                }
            if(count==0)return Sample(tile,x,y);
            double norm=1.0/(count*65535.0);
            return new ColorSample(r*norm,g*norm,b*norm);
        }
        private static void ChinDetail(Strip tile,Frame f,Point p,ColorSample skin,Appearance a,PortraitAccessoryGuard wire,ref ColorSample c)
        {
            var center=f.P[152]+.072*f.Height*f.Down;
            double w=Oval(p,center,f.Axis,f.Down,.32*f.Breadth,.14*f.Height);
            if(w<=0)return;
            double u=Vector.Multiply(p-f.P[152],f.Down)/f.Height;
            // Both the local lift and the lighting correction should start
            // beneath the tip, returning to zero before a hanging earring.
            w*=Fade((u-.022)/.036)*Fade((.187-u)/.038);
            if(wire!=null)w*=Fade((wire.At((int)p.X,(int)p.Y)-.012*f.Breadth)/(.07*f.Breadth));
            if(w<=0)return;
            double beforeY=c.Y;
            int radius=Math.Min(8,(int)Math.Round(.005*f.Height));
            var guide=radius>0?ChinGuide(tile,p.X-.5,p.Y-.5,radius):c;
            double rr=(guide.R-guide.G)/Math.Max(.13,guide.Y),rg=(skin.R-skin.G)/Math.Max(.13,skin.Y);
            double bb=(guide.G-guide.B)/Math.Max(.13,guide.Y),bg=(skin.G-skin.B)/Math.Max(.13,skin.Y);
            w*=Fade((.31-Math.Abs(rr-rg))/.20)*Fade((.31-Math.Abs(bb-bg))/.20)*Fade((guide.Y-.18*skin.Y)/Math.Max(.02,.32*skin.Y));
            if(w<=0)return;
            if(a.Fold>0){
                double shift=.034*f.Height*a.Fold*w;
                var match=Sample(tile,p.X-.5+shift*f.Down.X,p.Y-.5+shift*f.Down.Y);
                double delta=Math.Abs(match.R-match.G-c.R+c.G)+Math.Abs(match.G-match.B-c.G+c.B);
                if(radius>0 && delta>.05 && delta<.244){
                    var donor=ChinGuide(tile,p.X-.5+shift*f.Down.X,p.Y-.5+shift*f.Down.Y,radius);
                    double band=Math.Abs(donor.R-donor.G-guide.R+guide.G)+Math.Abs(donor.G-donor.B-guide.G+guide.B);
                    delta=Math.Min(delta,Math.Max(delta*.74,band));
                }
                c.Mix(match,Fade((.18-delta)/.13));
            }
            if(a.Shadow>0)c.Light(a.Shadow*w*.42*Math.Max(0,.87*skin.Y-(guide.Y+c.Y-beforeY)));
        }
    }
}
#endif
