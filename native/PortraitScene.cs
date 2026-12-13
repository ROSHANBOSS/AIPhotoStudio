using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace AIPhotoStudio
{
    internal sealed class PortraitScene
    {
        internal string SourceHash;
        internal FaceMesh[] Faces;
        internal string GeometryHash;
        internal PortraitSpot[] Spots=new PortraitSpot[0];
        internal PortraitSpot[] KeepMarks=new PortraitSpot[0];
    }

    internal sealed class FaceMesh
    {
        internal static readonly int[] Oval = {10,338,297,332,284,251,389,356,454,323,361,288,397,365,379,378,400,377,152,148,176,149,150,136,172,58,132,93,234,127,162,21,54,103,67,109};
        internal static readonly int[] LeftEye = {33,7,163,144,145,153,154,155,133,173,157,158,159,160,161,246};
        internal static readonly int[] RightEye = {263,249,390,373,374,380,381,382,362,398,384,385,386,387,388,466};
        internal static readonly int[] LeftBrow = {70,63,105,66,107,55,65,52,53,46};
        internal static readonly int[] RightBrow = {300,293,334,296,336,285,295,282,283,276};
        internal static readonly int[] Lips = {61,40,37,0,267,270,291,321,314,17,84,91};
        internal static readonly int[] Mouth = {78,191,80,81,82,13,312,311,310,415,308,324,318,402,317,14,87,178,88,95};
        internal Point[] Points;
#if !STABLE
        internal Dictionary<int,Point> Corrections;
        internal Point LocalPoint(int i){Point p;return Corrections!=null&&Corrections.TryGetValue(i,out p)?p:Points[i];}
#endif
        internal BodyBox Box;
        internal double Aspect;
        internal Lazy<PortraitRegions> Regions;
        internal Lazy<PortraitSpotArea> SpotArea;
        internal byte EyeBits=255; // 255 identifies older geometry without photographic validation.
        // VSL preserves 5/6 for historical records. Only a new (128) verified
        // single-eye fit may also carry independent nose (32) and mouth (64) bits.
        internal static bool LimitedFit(int bits)
        {
            return bits==5 || bits==6 || (bits & ~96)==133 || (bits & ~96)==134;
        }
        internal bool VerifiedParts {get{return Limited && (EyeBits&128)!=0;}}
        internal bool Limited { get {return LimitedFit(EyeBits);} }
        internal bool CroppedForehead {get{return EyeBits==64;}}
        internal bool ClosedLids {get{return EyeBits==32;}}
#if !STABLE
        internal const byte OpaquePair=20;
        internal bool CoveredLenses {get{return EyeBits==OpaquePair;}}
#else
        internal bool CoveredLenses {get{return false;}}
#endif
        internal bool UnobstructedEyes {get{return ClosedLids||(EyeBits&3)==3;}}
        internal bool CroppedTemple {get{return EyeBits>=13&&EyeBits<=15;}}
        internal bool RevisedCropGuard {get{return CroppedTemple||EyeBits>=17&&EyeBits<=19;}}
        internal bool CroppedCheek {get{return EyeBits>=9&&EyeBits<=11||RevisedCropGuard;}}
        internal int CroppedJawSide=-1;
        internal bool EyeVisible(int side){return (EyeBits&(1<<side))!=0;}
        internal bool LeftOpen, RightOpen, MouthOpen;
        internal void Measure(int width,int height)
        {
            Aspect=(double)width/height;
            Func<int,int,double> span=(a,b)=>{
                double x=(Points[a].X-Points[b].X)*width,y=(Points[a].Y-Points[b].Y)*height;
                return Math.Sqrt(x*x+y*y);
            };
            double left=Oval.Min(i=>Points[i].X),right=Oval.Max(i=>Points[i].X);
            double top=Oval.Min(i=>Points[i].Y),bottom=Oval.Max(i=>Points[i].Y);
            Box=new BodyBox{x=left,y=top,w=right-left,h=bottom-top};
            double eyeSpan=span(33,263),faceHeight=span(10,152),faceWidth=span(234,454);
            double eye1=span(33,133),eye2=span(263,362),mouth=span(78,308);
            if(ClosedLids){
                // Allow for quantization of the JS fit when loading the saved mesh.
                Func<int,int,int,int,double> gap=(a,b,topLid,bottomLid)=>{
                    var axis=new Vector((Points[b].X-Points[a].X)*width,(Points[b].Y-Points[a].Y)*height);
                    var lids=new Vector((Points[bottomLid].X-Points[topLid].X)*width,(Points[bottomLid].Y-Points[topLid].Y)*height);
                    return Math.Abs(Vector.CrossProduct(axis,lids))/Math.Max(1,axis.LengthSquared);
                };
                if(Math.Max(Math.Max(gap(33,133,160,144),gap(33,133,158,153)),
                    Math.Max(gap(263,362,387,373),gap(263,362,385,380)))>.18)
                    throw new InvalidDataException("闭睑标记与眼部轮廓不符。");
            }
            var horizontal=new Vector((Points[263].X-Points[33].X)*width,(Points[263].Y-Points[33].Y)*height);
            var vertical=new Vector((Points[152].X-Points[10].X)*width,(Points[152].Y-Points[10].Y)*height);
            bool partial=Limited;
            if(partial && (EyeBits & 96)!=0){
                // Check the saved coordinates too: clipped or collapsed landmarks
                // must not silently enable lower-face adjustments on recipe import.
                Func<int,bool> inside=i=>Points[i].X>.001 && Points[i].X<.999 &&
                    Points[i].Y>.001 && Points[i].Y<.999;
                if((EyeBits&32)!=0 && (new[]{1,2,98,327,129,358,4}.Any(i=>!inside(i)) ||
                   span(98,327)<8 || span(129,358)<8 || span(4,2)<1.5))
                    throw new InvalidDataException("鼻翼关键点不完整。");
                if((EyeBits&64)!=0 && (new[]{0,17,61,291,78,308,13,14}.Any(i=>!inside(i)) ||
                   span(61,291)<12 || mouth<8 || span(0,17)<2))
                    throw new InvalidDataException("嘴唇关键点不完整。");
            }
            if(CroppedForehead){
                if(Oval.Count(i=>Math.Abs(Points[i].Y-top)<1.5/65535)<3 ||
                    new[]{1,13,14,61,291,152}.Any(i=>Points[i].Y<=top+.06*Box.h) ||
                    mouth<18 || span(13,14)<Math.Max(2,.065*mouth) || span(1,152)<.65*mouth)
                    throw new InvalidDataException("缺额头近景的可见口腔定位不足。");
            }
            if(CroppedCheek){
                // Region detection can map the photographed boundary to the interior
                // of the original. Its contour vertices still share the same x.
                Func<int,bool> onEdge=i=>Math.Min(Math.Abs(Points[i].X-left),Math.Abs(Points[i].X-right))<1.5/65535;
                int a=new[]{234,93,132,58,172,136}.Count(onEdge);
                int b=new[]{454,323,361,288,397,365}.Count(onEdge);
                if(CroppedTemple){
                    // Only adjacent oval points collapsed onto the same physical crop edge
                    // establish a missing temple. The far side and both lid rims must be inside.
                    Func<int[],int> run=indices=>{
                        int longest=0,current=0;
                        for(int j=0;j<indices.Length;j++){
                            int i=indices[j];
                            if(!onEdge(i))current=0;
                            else if(j>0&&Math.Abs(Points[i].X-Points[indices[j-1]].X)<1.5/65535)current++;
                            else current=1;
                            longest=Math.Max(longest,current);
                        }
                        return longest;
                    };
                    a=run(new[]{109,67,103,54,21,162,127});
                    b=run(new[]{338,297,332,284,251,389,356});
                    if(LeftEye.Concat(RightEye).Any(onEdge))
                        throw new InvalidDataException("画边人脸的可见轮廓不足。");
                }
                if(Math.Max(a,b)<2 || Math.Min(a,b)>1 ||
                    new[]{10,152,33,133,263,362,468,473,1,168,61,291,13,14}.Any(i=>onEdge(i)) ||
                    Points.Count(p=>Math.Min(Math.Abs(p.X-left),Math.Abs(p.X-right))<1.5/65535)>50)
                    throw new InvalidDataException("画边人脸的可见轮廓不足。");
                CroppedJawSide=a>b?0:1;
            }
            if(partial&&(faceWidth<12||eyeSpan<6||faceHeight<18||Box.w<=0||Box.h<=0||
                (EyeVisible(0)?eye1:eye2)<4||faceHeight>8*faceWidth||Math.Abs(Vector.CrossProduct(horizontal,vertical))<.35*eyeSpan*faceHeight))
                throw new InvalidDataException("可见半脸的眼部范围过小。");
            if(!partial&&(eyeSpan<10 || Math.Min(eye1,eye2)<Math.Max(2.2,eyeSpan*.10) || eyeSpan<.36*faceWidth ||
                eyeSpan>1.12*faceWidth || faceHeight<.77*eyeSpan || faceHeight>3.9*eyeSpan ||
                Box.w<=0||Box.h<=0||Math.Abs(Vector.CrossProduct(horizontal,vertical))<.48*eyeSpan*faceHeight||
                Points.Any(p=>p.X<left-.15*Box.w||p.X>right+.15*Box.w||p.Y<top-.15*Box.h||p.Y>bottom+.15*Box.h)||
                mouth<.17*eyeSpan || span(1,152)<.18*faceHeight || span(168,1)<.075*faceHeight ||
                Oval.Any(i=>(!CroppedCheek&&(Points[i].X<.00001 || Points[i].X>.99999)) || (!CroppedForehead&&Points[i].Y<.00001) || Points[i].Y>.99999)))
                throw new InvalidDataException("有一张脸的轮廓或眼鼻定位不可靠。");
            LeftOpen=EyeVisible(0)&&span(159,145)>Math.Max(1.15,.105*eye1);
            RightOpen=EyeVisible(1)&&span(386,374)>Math.Max(1.15,.105*eye2);
            MouthOpen=span(13,14)>Math.Max(1.4,.065*mouth);
            Regions=new Lazy<PortraitRegions>(()=>new PortraitRegions(this),true);
            SpotArea=new Lazy<PortraitSpotArea>(()=>new PortraitSpotArea(this),true);
        }
        internal bool SamePosition(FaceMesh other)
        {
            foreach(int i in new[]{33,263,1,152})
                if(Math.Abs(Points[i].X-other.Points[i].X)>.16*Box.w ||
                   Math.Abs(Points[i].Y-other.Points[i].Y)>.14*Box.h)return false;
            return true;
        }
        internal bool Available(string suffix)
        {
            if(VerifiedParts && suffix=="jaw_profile")return false;
            if(CroppedForehead)return MouthOpen&&(suffix=="teeth"||suffix=="teeth_yellow"||suffix=="teeth_even");
            if(EyeBits==0)return false;
            if(suffix=="jaw_hair_guard"&&EyeBits==255)return false;
            if(ClosedLids&&(suffix=="eye_circle_color"||suffix=="eye_bag_shadow"))return false;
#if !STABLE
            if(CoveredLenses&&(suffix.Contains("eye")||suffix.Contains("iris")||suffix.Contains("brow")||
                suffix=="sclera"||suffix=="skin_crow_feet"||suffix=="shadow_makeup_fade"||suffix=="mascara_fade"))return false;
#endif
            int left=Points[468].X<=Points[473].X?0:1;
            if(CroppedCheek){
                string near=CroppedJawSide==left?"right":"left";
                if(CroppedTemple&&suffix.Contains("brow")&&!suffix.StartsWith(near+"_brow_"))return false;
                if(CroppedTemple&&suffix=="under_eye"&&!(EyeVisible(0)&&EyeVisible(1)))return false;
                bool central=suffix.Contains("iris")||suffix.Contains("eye")||suffix.Contains("brow")||suffix.Contains("nose")||
                    suffix.Contains("lip")||suffix.Contains("mouth")||suffix.Contains("teeth")||
                    suffix=="sclera"||suffix=="philtrum"||suffix=="gum_show";
                if(!central && suffix!="jaw" && suffix!="jaw_neck" && suffix!="jaw_hair_guard" && suffix!="pigment_"+near &&
                    suffix!=near+"_cheek_width"&&suffix!=near+"_cheek_lift")return false;
            }
            if(suffix=="left_iris_size"||suffix=="right_iris_size"){
                int side=suffix=="left_iris_size"?left:1-left;
                return side==0?LeftOpen:RightOpen;
            }
            if(suffix=="id_face_symmetry"){
                if(CroppedCheek||!LeftOpen||!RightOpen)return false;
                Vector line=new Vector((Points[263].X-Points[33].X)*Aspect,Points[263].Y-Points[33].Y);
                Vector nose=new Vector((Points[1].X-Points[33].X)*Aspect,Points[1].Y-Points[33].Y);
                return Math.Abs(Vector.Multiply(nose,line)/line.LengthSquared-.5)<.12;
            }
            if(suffix=="jaw_profile"){
                Vector ear=Points[454]-Points[234],toCenter=Points[234]+.5*ear-Points[152];
                ear.X*=Aspect;toCenter.X*=Aspect;
                return EyeBits!=255&&Math.Abs(Vector.Multiply(toCenter,ear))>.14*ear.LengthSquared;
            }
            if(suffix=="shadow_makeup_fade"||suffix=="eyeliner_fade"||suffix=="mascara_fade")return (EyeVisible(0)&&LeftOpen)||(EyeVisible(1)&&RightOpen);
#if !STABLE
            // A verified one-eye fit can tint its photographed brow alone.
            // Do not extend this to a historical unverified partial fit.
            if(VerifiedParts&&suffix=="brow_color"){
                int[] ring=EyeVisible(0)?LeftBrow:RightBrow;
                return ring.All(i=>Points[i].X>.001&&Points[i].X<.999&&Points[i].Y>.001&&Points[i].Y<.999);
            }
#endif
            if(suffix=="eye_size_natural")return (EyeBits&3)!=0;
            if(suffix.StartsWith("left_eye_"))return EyeVisible(left);
            if(suffix.StartsWith("right_eye_"))return EyeVisible(1-left);
            if(suffix=="match_left_eye"||suffix=="match_right_eye")return LeftOpen&&RightOpen;
            if(suffix=="eye_size"||suffix=="eye_width"||suffix=="eye_height"||suffix=="eye_spacing"||suffix=="under_eye")return (EyeBits&3)!=0;
            if(Limited && suffix!="eye_light" && suffix!="eye_detail" && suffix!="sclera"){
                if((EyeBits&32)!=0 && suffix=="nose_width")return true;
                if((EyeBits&64)==0)return false;
                if(suffix=="teeth"||suffix=="teeth_yellow"||suffix=="teeth_even")return MouthOpen;
                return suffix=="mouth_width"||suffix=="lips"||suffix=="upper_lip"||suffix=="lower_lip"||
                    suffix=="lip_color"||suffix=="lip_lightness"||suffix=="lip_saturation"||suffix=="lip_relief"||suffix=="lip_swatch";
            }
            if(suffix=="teeth"||suffix=="teeth_yellow"||suffix=="teeth_even"||suffix=="gum_show")return MouthOpen;
            if(suffix=="eye_light" || suffix=="eye_detail" || suffix=="sclera")return LeftOpen||RightOpen;
            return true;
        }
    }

    internal static class PortraitControls
    {
        internal const int MaxFaces=16;
        internal const string ResourceGroup="人脸关键点";
        internal static readonly string[] Keys=new[]{"light","smooth","redness","even","under_eye","eye_light","eye_detail","sclera","teeth",
            "slim","jaw","chin_length","chin_width","forehead","eye_size","eye_spacing","nose_bridge","nose_width","lips",
#if !STABLE
            "eye_width","eye_height","mouth_width","upper_lip","lower_lip",
            "left_eye_size","left_eye_width","left_eye_height","right_eye_size","right_eye_width","right_eye_height",
            "pigment_left","pigment_nose","pigment_right","jaw_neck","jaw_hair_guard","pigment_dense"
#endif
        }
#if !STABLE
        .Concat(PortraitSkinControls.Keys).Concat(PortraitDetailControls.Keys).ToArray()
#endif
        ;
        internal static readonly string[] Labels=new[]{"皮肤提亮","保留纹理磨皮","减淡泛红","均匀肤色","淡化黑眼圈","眼睛提亮","眼睛清晰度","眼白调整","牙齿美白",
            "瘦脸","收下颌线","下巴长度","下巴宽度","额头比例","眼睛大小","眼距","鼻梁宽度","鼻翼宽度","嘴唇厚度",
#if !STABLE
            "眼睛宽度","眼睛高度","嘴巴宽度","上唇厚度","下唇厚度",
            "画面左眼大小","画面左眼宽度","画面左眼高度","画面右眼大小","画面右眼宽度","画面右眼高度",
            "左颊淡斑","鼻梁淡斑","右颊淡斑","耳下至颈侧收紧","收颌时保护贴脸发丝","密集斑点保纹淡化"
#endif
        }
#if !STABLE
        .Concat(PortraitSkinControls.Labels).Concat(PortraitDetailControls.Labels).ToArray()
#endif
        ;
        internal static bool IsDev12Key(string key)
        {
            string suffix=Suffix(key);
            return suffix!=null && Array.IndexOf(Keys,suffix)>=36;
        }
        internal static int Minimum(int index)
        {
#if !STABLE
            if(index>=34)return Array.IndexOf(PortraitDetailControls.Keys,Keys[index])>=0?PortraitDetailControls.Minimum(Keys[index]):0;
#endif
            return index<9||index>=30?0:-100;
        }
        private static readonly Dictionary<string,int> Indices=new Dictionary<string,int>(StringComparer.Ordinal);
        internal static readonly ControlSpec[] Controls=MakeControls();
        internal static string Key(int face,string suffix){return "portrait_p"+(face+1)+"_"+suffix;}
        internal static int Index(string key)
        {
            int index;
            return key!=null && Indices.TryGetValue(key,out index)?index:-1;
        }
        internal static string Suffix(string key){return Index(key)>=0?key.Substring(key.IndexOf('_',10)+1):null;}
        internal static bool Bound(string key){return Index(key)>=0 || key.StartsWith("portrait_ref",StringComparison.Ordinal);}
        internal static bool Active(IDictionary<string,double> values)
        {
            return values!=null && values.Any(p=>p.Value!=0&&Index(p.Key)>=0);
        }
        private static ControlSpec[] MakeControls()
        {
            var list=new List<ControlSpec>();
            for(int i=0;i<5;i++)list.Add(new ControlSpec{key="portrait_ref"+i,group=ResourceGroup,label="人脸关键点指纹",
                min=0,max=i==4?281474976710655d:4503599627370495d,step=1,initial=0});
            for(int i=0;i<MaxFaces;i++)for(int k=0;k<Keys.Length;k++)
            {
                string key=Key(i,Keys[k]); Indices.Add(key,i);
                list.Add(new ControlSpec{key=key,group="人像",label="人脸 "+(i+1)+" · "+Labels[k],
                    min=Minimum(k),max=Keys[k]=="lip_swatch"?50331648:100,step=1,initial=0});
            }
            return list.ToArray();
        }
    }
}
