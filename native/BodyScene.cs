using System;
using System.IO;
using System.Linq;

namespace AIPhotoStudio
{
    public sealed class BodyBox
    {
        public double x { get; internal set; }
        public double y { get; internal set; }
        public double w { get; internal set; }
        public double h { get; internal set; }
    }

    public sealed class BodySubjectInfo
    {
        public int index { get; internal set; }
        public BodyBox box { get; internal set; }
        public string[] available { get; internal set; }
        public string waistAccess { get; internal set; }
        public bool croppedForehead { get; internal set; }
        public bool croppedCheek { get; internal set; }
        public double[][] imagePupils { get; internal set; }
#if !STABLE
        public double[][] protectedSpots { get; internal set; }
#endif
    }

    internal sealed class BodyPoint
    {
        internal double X, Y, Visibility;
    }

    internal sealed class BodyScene
    {
        internal string SourceHash;
        #if !STABLE
        internal string[] FaceKeys;
#endif
        internal volatile bool SleevesChecked;
        internal BodyGeometry[] Subjects;

        internal void Prepare()
        {
            // Masks remain in the original coordinate space. A bystander's confident or soft
            // silhouette protects its pixels even when that person's own sliders are all at zero.
            if (Subjects.Length > 1)
                foreach (BodyGeometry subject in Subjects)
                {
                    subject.OtherPeople = new byte[subject.Mask.Length];
                    foreach (BodyGeometry other in Subjects)
                    {
                        if (other == subject) continue;
                        for (int i = 0; i < other.Mask.Length; i++)
                            if (other.Mask[i] > subject.OtherPeople[i]) subject.OtherPeople[i] = other.Mask[i];
                    }
                }
            foreach (BodyGeometry subject in Subjects)
            {
                subject.Measure();
                subject.WaistGuide=subject.WaistAccess();
#if !STABLE
                subject.SeatedWaistOccluded=subject.Available[2] && (subject.SeatedWithoutWaistEdge() || subject.OverlappingProfile());
                if(subject.SeatedWaistOccluded)subject.WaistGuide="seatedOcclusion";
                else if(subject.SleevesAcrossGroupWaist())subject.WaistGuide="sleeveOcclusion";
#endif
            }
            if (!Subjects.Any(s => s.Available.Any(available => available)))
                throw new InvalidDataException("未找到能与人物轮廓对应的可见肩部或躯干。");
        }
    }

    internal sealed partial class BodyGeometry
    {
        internal BodyPoint[] Points;
        internal byte[] Mask, OtherPeople;
        internal bool Legacy, Torso;
        internal string WaistGuide;
        internal bool SeatedWaistOccluded;
        internal bool WaistOccluded {get{return SeatedWaistOccluded || WaistGuide=="sleeveOcclusion";}}
        internal readonly bool[] Visible = new bool[33];
        internal readonly bool[] Available = new bool[BodyEdits.Keys.Length];
        internal BodyBox Box;
        internal double Left, Top, Right, Bottom;

        internal static double Distance(BodyPoint a, BodyPoint b)
        {
            double x = a.X - b.X, y = a.Y - b.Y;
            return Math.Sqrt(x * x + y * y);
        }

        private double Along(int a, int b, double t)
        {
            return BodyAssets.Probability(Mask, Points[a].X * (1 - t) + Points[b].X * t,
                Points[a].Y * (1 - t) + Points[b].Y * t);
        }

        internal bool HasBone(int a, int b)
        {
            return Visible[a] && Visible[b] && Distance(Points[a], Points[b]) > .011 && Along(a, b, .5) >= .22;
        }

        internal double AutoConfidence(int a,int b)
        {
            var first=Points[a];var second=Points[b];
            double visibility=Math.Min(first.Visibility,second.Visibility);
            // Check local segmentation support and a bystander's silhouette around this body part.
            // The normal renderer continues protecting donor pixels for every slider position.
            double risk=0,maxSpan=Math.Max(.018,Distance(first,second)*.22);
            foreach(var t in new[]{0.0,.5,1.0}){
                double cx=first.X+(second.X-first.X)*t,cy=first.Y+(second.Y-first.Y)*t;
                if(BodyAssets.Probability(Mask,cx,cy)<.65)risk=Math.Max(risk,.6);
                foreach(var offset in new[]{-1.0,0,1.0})
                    if(OtherPeople!=null&&BodyAssets.Probability(OtherPeople,cx+offset*maxSpan,cy)>.12)risk=Math.Max(risk,.75);
            }
            if(visibility<.80)risk=Math.Max(risk,.55);
            return visibility*(1-risk);
        }

        private static int TrimEdge(int[] counts, int discard, bool fromEnd)
        {
            int at = fromEnd ? counts.Length - 1 : 0, step = fromEnd ? -1 : 1;
            while (discard >= counts[at]) { discard -= counts[at]; at += step; }
            return at;
        }

        private int MeasureMask()
        {
            int side = BodyAssets.MaskSide, left = side, top = side, right = -1, bottom = -1, strong = 0, exclusive = 0;
            var columns = new int[side];
            var rows = new int[side];
            for (int y = 0; y < side; y++) for (int x = 0; x < side; x++)
            {
                byte p = Mask[y * side + x];
                if (p >= 11)
                {
                    left = Math.Min(left, x); right = Math.Max(right, x);
                    top = Math.Min(top, y); bottom = Math.Max(bottom, y);
                }
                if (p >= 153)
                {
                    columns[x]++; rows[y]++; strong++;
                    if (OtherPeople == null || OtherPeople[y * side + x] < 11) exclusive++;
                }
            }
            if (strong < (Legacy ? 120 : 52) || strong > Mask.Length * (Legacy ? .87 : .98))
                throw new InvalidDataException("人物分割的可见面积不足，或无法区分人物与背景。");
            // Include the full support of bilinear probability sampling during rendering. For
            // the selection box only, trim isolated high-probability pixels far from the person.
            Left = Math.Max(0, (left - .5) / side); Right = Math.Min(1, (right + 1.5) / side);
            Top = Math.Max(0, (top - .5) / side); Bottom = Math.Min(1, (bottom + 1.5) / side);
            int trim = strong / 320;
            left = TrimEdge(columns, trim, false); right = TrimEdge(columns, trim, true);
            top = TrimEdge(rows, trim, false); bottom = TrimEdge(rows, trim, true);
            Box = new BodyBox { x = (double)left / side, y = (double)top / side,
                w = (double)(right - left + 1) / side, h = (double)(bottom - top + 1) / side };
            return exclusive;
        }

        private bool HasWaistInterior()
        {
            if (!HasBone(23, 24) || Math.Min(Points[23].Visibility, Points[24].Visibility) < .90) return false;
            // A curved waist can lie inside the straight shoulder-to-hip chord.
            // Confirm its interior independently before offering just the waist control.
            foreach (double t in new[] { .46, .62 })
            {
                double ax = Points[11].X * (1 - t) + Points[23].X * t, ay = Points[11].Y * (1 - t) + Points[23].Y * t;
                double bx = Points[12].X * (1 - t) + Points[24].X * t, by = Points[12].Y * (1 - t) + Points[24].Y * t;
                foreach (double u in new[] { .2, .5, .8 })
                {
                    double x = ax + (bx - ax) * u, y = ay + (by - ay) * u;
                    if (BodyAssets.Probability(Mask, x, y) < .8 ||
                        (OtherPeople != null && BodyAssets.Probability(OtherPeople, x, y) >= .042)) return false;
                }
            }
            return true;
        }

        private bool HasWaistContour()
        {
            BodyPoint leftHip = Points[23], rightHip = Points[24];
            if (new[] { leftHip, rightHip }.Any(p => p.Visibility < .90 || p.X <= .005 || p.X >= .995 ||
                p.Y <= .005 || p.Y >= .995)) return false;
            double shoulders = Distance(Points[11], Points[12]), hips = Distance(leftHip, rightHip);
            double alignment = (Points[12].X - Points[11].X) * (rightHip.X - leftHip.X) +
                (Points[12].Y - Points[11].Y) * (rightHip.Y - leftHip.Y);
            if (hips < shoulders * .32 || hips > shoulders * 1.5 || alignment < .65 * shoulders * hips) return false;
            int rows = 0;
            // Light trousers can disappear from a person's mask despite reliable hip landmarks.
            // Require a connected shirt cross-section and a visible gap on BOTH sides of the waist.
            foreach (double t in new[] { .46, .55, .64 })
            {
                double ax = Points[11].X * (1 - t) + leftHip.X * t, ay = Points[11].Y * (1 - t) + leftHip.Y * t;
                double bx = Points[12].X * (1 - t) + rightHip.X * t, by = Points[12].Y * (1 - t) + rightHip.Y * t;
                Func<double, double> confidence = u =>
                {
                    double x = ax + (bx - ax) * u, y = ay + (by - ay) * u;
                    if (x <= 0 || x >= 1 || y <= 0 || y >= 1 ||
                        (OtherPeople != null && BodyAssets.Probability(OtherPeople, x, y) >= .042)) return Double.NaN;
                    return BodyAssets.Probability(Mask, x, y);
                };
                bool interior = true;
                for (int i = 0; i <= 8; i++) if (!(confidence(i / 8.0) >= .72)) { interior = false; break; }
                if (!interior) continue;
                bool leftEdge = false, rightEdge = false;
                for (int i = 1; i <= 7; i++)
                {
                    leftEdge |= confidence(-i * .075) < .22;
                    rightEdge |= confidence(1 + i * .075) < .22;
                }
                if (leftEdge && rightEdge) rows++;
            }
            return rows >= 2;
        }

        internal void Measure()
        {
            int exclusive = MeasureMask();
            if (Legacy)
            {
                Torso = true;
                for (int i = 0; i < 10; i++) Available[i] = true;
            }
            for (int i = 0; i < Points.Length; i++)
            {
                BodyPoint p = Points[i];
                double threshold = i >= 13 && i <= 16 ? .44 : .53;
                Visible[i] = p.Visibility >= threshold && p.X > .005 && p.X < .995 && p.Y > .005 && p.Y < .995 &&
                    BodyAssets.Probability(Mask, p.X, p.Y) >= .30;
            }
            if (Legacy || exclusive < 36) return;
#if !STABLE
            Available[18] = ProfileVisible();
#endif
            bool shoulders = HasBone(11, 12) && Distance(Points[11], Points[12]) >= .017;
            if (!shoulders) return;
            Available[0] = true;
            Available[1] = HasBone(11, 13) || HasBone(12, 14) || HasBone(13, 15) || HasBone(14, 16);
            Available[10] = true;
            for (int side = 0; side < 2; side++)
            {
                Available[12 + side] = HasBone(11 + side,13 + side) || HasBone(13 + side,15 + side);
                Available[16] |= HasPalm(side);
            }
            double shoulderX = (Points[11].X + Points[12].X) / 2, hipX = (Points[23].X + Points[24].X) / 2;
            double shoulderY = (Points[11].Y + Points[12].Y) / 2, hipY = (Points[23].Y + Points[24].Y) / 2;
            double spineX = hipX - shoulderX, spineY = hipY - shoulderY;
            bool trunkGeometry = spineX * spineX + spineY * spineY >= .055 * .055 &&
                Distance(Points[11], Points[23]) + Distance(Points[12], Points[24]) >= .13;
            bool sides = Along(11, 23, .54) >= .22 && Along(12, 24, .54) >= .22;
            Torso = HasBone(23, 24) && trunkGeometry && sides;
            if (!Torso)
            {
                Available[2] = trunkGeometry && (HasWaistInterior() || (sides && HasWaistContour()));
                return;
            }
            Func<double, bool> trunkAt = t => BodyAssets.Probability(Mask, shoulderX + (hipX - shoulderX) * t,
                shoulderY + (hipY - shoulderY) * t) >= .30;
            Available[2] = trunkAt(.54);
            Available[3] = trunkAt(.81);
            Available[4] = trunkAt(1);
            bool leftThigh = HasBone(23, 25), rightThigh = HasBone(24, 26);
            bool leftCalf = HasBone(25, 27), rightCalf = HasBone(26, 28);
            Available[5] = leftThigh || rightThigh;
            Available[11] = trunkAt(.30);
            Available[14] = leftThigh;
            Available[15] = rightThigh;
            Available[17] = trunkAt(.45);
            Available[6] = leftCalf || rightCalf;
            Available[7] = (leftThigh && leftCalf) || (rightThigh && rightCalf);
            Available[8] = leftThigh && leftCalf && rightThigh && rightCalf;
            Available[9] = trunkAt(.66);
#if !STABLE
            // A seated or crossed-up estimate must not stretch a neighbour.
            // Only offer height with two visible, predominantly descending legs.
            Available[19] = OtherPeople==null && Available[8] && spineY > .10 && Visible[0] &&
                Points[25].Y > Points[23].Y + .05 && Points[26].Y > Points[24].Y + .05 &&
                Points[27].Y > Points[25].Y + .05 && Points[28].Y > Points[26].Y + .05 &&
                Math.Abs(Points[27].Y-Points[28].Y)<.12;
#endif
        }

        internal bool HasPalm(int side)
        {
            int wrist=15+side,index=19+side,pinky=17+side;
            return HasBone(wrist,index) && Visible[pinky] && Points[index].Visibility >= .55 &&
                Points[pinky].Visibility >= .55 && Distance(Points[wrist],Points[index]) <
                .58 * Distance(Points[11],Points[12]);
        }

#if !STABLE
        // A cropped group portrait can lose both knees while keeping very
        // reliable elbow and wrist positions. Do not infer a seated pose.
        // Check for a usable outside edge across the actual waist band.
        private bool GroupWaistGap(double cx,double y,int side,double breadth,out bool neighbour)
        {
            neighbour=false;
            // The automatic outline searches up to one shoulder span.
            // A neighbour at the first crossing never supplies its background.
            for(int i=1;i<=64;i++){
                double x=cx+side*breadth*(i/64.0);
                if(x<=0||x>=1)return true;
                if(BodyAssets.Probability(OtherPeople,x,y)>=.042){neighbour=true;return false;}
                if(BodyAssets.Probability(Mask,x,y)<.41)return true;
            }
            return false;
        }

        internal bool SleevesAcrossGroupWaist()
        {
            if(Legacy||OtherPeople==null||!Torso||!Available[2]||WaistGuide=="belowArms")return false;
            double top=(Points[11].Y+Points[12].Y)*.5;
            double height=(Points[23].Y+Points[24].Y)*.5-top;
            double mid=(Points[11].X+Points[12].X)*.5,width=Math.Abs(Points[11].X-Points[12].X);
            double lower=(Points[23].X+Points[24].X)*.5;
            if(width<.04||height<=.08||Math.Abs(mid-lower)>.15*width||
                Math.Abs(Points[11].Y-Points[12].Y)>.12*height)return false;
            for(int i=0;i<2;i++){
                var elbow=Points[13+i];var wrist=Points[15+i];
                if(!HasBone(11+i,13+i)||!HasBone(13+i,15+i)||Math.Min(elbow.Visibility,wrist.Visibility)<.80||
                   elbow.Y<top+.35*height||elbow.Y>top+.82*height||wrist.Y<top+.83*height||
                   wrist.Y<elbow.Y+.20*height||(elbow.X-mid)*Math.Sign(Points[11+i].X-mid)<.43*width)return false;
            }
            int touches=0;
            for(int row=0;row<=24;row++){
                double t=.28+.02*row,y=top+t*height,cx=mid+t*(lower-mid);
                bool a,b;
                if(GroupWaistGap(cx,y,-1,width,out a)||GroupWaistGap(cx,y,1,width,out b))return false;
                if(a||b)touches++;
            }
            return touches>=8;
        }
#endif
        internal bool HandsBesideWaist()
        {
            if(Legacy||!Available[2])return false;
            double breadth=Math.Abs(Points[11].X-Points[12].X);
            double sy=(Points[11].Y+Points[12].Y)*.5,hy=(Points[23].Y+Points[24].Y)*.5;
            double cx=(Points[11].X+Points[12].X+Points[23].X+Points[24].X)*.25;
            if(breadth<.015 || hy<=sy)return false;
            for(int i=0;i<2;i++)
            {
                if(!HasBone(11+i,13+i)||!HasBone(13+i,15+i))return false;
                var shoulder=Points[11+i];var elbow=Points[13+i];var wrist=Points[15+i];
                int side=Math.Sign(shoulder.X-cx);
                double elbowSide=(elbow.X-cx)*side/breadth,wristSide=(wrist.X-cx)*side/breadth;
                if(elbowSide<.45||elbowSide>.96||wristSide<.32||wristSide>.86||
                    elbow.Y<sy+.30*(hy-sy)||wrist.Y<elbow.Y+.12*(hy-sy))return false;
            }
            return true;
        }

        // A side-on sitter can have one hidden knee. Require the two forearms
        // to project together over a markedly wider silhouette than the torso.
        // A folded-arm standing portrait has opposing wrists and stays editable.
        internal bool OverlappingProfile()
        {
            if(Legacy||OtherPeople==null)return false;
            double shoulder=.5*(Points[11].X+Points[12].X),hip=.5*(Points[23].X+Points[24].X);
            double width=Math.Abs(Points[11].X-Points[12].X);
            double top=.5*(Points[11].Y+Points[12].Y),rise=.5*(Points[23].Y+Points[24].Y)-top;
            if(width<.012||rise<.055||Math.Abs(shoulder-hip)<.5*width)return false;
            int sign=Math.Sign(shoulder-hip);
            for(int i=0;i<2;i++){
                BodyPoint e=Points[13+i],w=Points[15+i];
                if(Math.Min(e.Visibility,w.Visibility)<.72||(w.X-shoulder)*sign<.82*width||
                    (w.X-e.X)*sign<.32*width||w.Y<top+.22*rise||w.Y>top+.9*rise)return false;
            }
            int joined=0;
            foreach(double t in new[]{.4,.5,.6,.7}){
                double y=top+t*rise,x=shoulder+(hip-shoulder)*t;
                bool continuous=true;
                for(int i=-5;i<=5;i++){
                    if(BodyAssets.Probability(Mask,x+i*.21*width,y)<.43){continuous=false;break;}
                }
                if(continuous)joined++;
            }
            return joined>=3;
        }

        internal bool SeatedWithoutWaistEdge()
        {
            if(Legacy || OtherPeople==null)return false;
            double top=(Points[11].Y+Points[12].Y)*.5,hip=(Points[23].Y+Points[24].Y)*.5;
            double height=hip-top,width=Math.Abs(Points[11].X-Points[12].X);
            if(height<=0 || width<.017)return false;
            // The thighs must actually run across the lap. Ordinary portrait crops
            // often have high-confidence extrapolated hips but no visible knees.
            for(int side=0;side<2;side++)
            {
                var pelvis=Points[23+side];var knee=Points[25+side];
                if(!HasBone(23+side,25+side)||knee.Visibility<.8||
                   Math.Abs(knee.Y-pelvis.Y)>.28*height||Math.Abs(knee.X-pelvis.X)<.35*width)return false;
            }
            for(int side=-1;side<=1;side+=2)
            {
                int occupied=0;
                foreach(double depth in new[]{.38,.48,.58,.68})
                {
                    double y=top+depth*height,centre=((1-depth)*(Points[11].X+Points[12].X)+depth*(Points[23].X+Points[24].X))*.5;
                    double edge=centre;int step=0;
                    while(step<36&&BodyAssets.Probability(Mask,edge,y)>=.46)edge=centre+side*width*(++step)/32;
                    // An untraced side cannot confirm who owns its outline.
                    if(step==0||step==36)continue;
                    double sleeveRadius=.235*width+.5/BodyAssets.MaskSide;
                    if(BodyAssets.Probability(OtherPeople,edge,y)>.12 || ArmAtEdge(edge,y,sleeveRadius))occupied++;
                }
                if(occupied<3)return false;
            }
            return true;
        }

        private bool ArmAtEdge(double edge,double y,double radius)
        {
            for(int side=0;side<2;side++)for(int joint=11+side;joint<=13+side;joint+=2)
            {
                if(!HasBone(joint,joint+2)||Math.Min(Points[joint].Visibility,Points[joint+2].Visibility)<.75)continue;
                var a=Points[joint];var b=Points[joint+2];
                if(Math.Abs(b.Y-a.Y)<.001)continue;
                double u=(y-a.Y)/(b.Y-a.Y);
                if(u>=0 && u<=1 && Math.Abs(a.X+u*(b.X-a.X)-edge)<radius)return true;
            }
            return false;
        }

        internal string WaistAccess()
        {
            if(Legacy||!Available[2])return null;
            double width=Distance(Points[11],Points[12]);
            bool folded=true;
            for(int side=0;side<2;side++)
            {
                var elbow=Points[13+side];var wrist=Points[15+side];
                double dx=wrist.X-elbow.X,dy=wrist.Y-elbow.Y;
                folded&=HasBone(13+side,15+side)&&Math.Abs(dx)>.32*width&&
                    Math.Abs(dy)<.6*Math.Abs(dx)&&dx*(Points[12-side].X-Points[11+side].X)>0;
            }
            if(folded)return "belowArms";
            if(HandsBesideWaist())return "covered";
            int covered=0;
            for(int imageSide=0;imageSide<2;imageSide++)
            {
                int votes=0,sign=imageSide==0?-1:1;
                foreach(double t in new[]{.45,.55,.65,.75})
                {
                    double cx=((1-t)*(Points[11].X+Points[12].X)+t*(Points[23].X+Points[24].X))*.5;
                    double y=((1-t)*(Points[11].Y+Points[12].Y)+t*(Points[23].Y+Points[24].Y))*.5;
                    double edge=cx;
                    for(int i=1;i<=32;i++)
                    {
                        edge=cx+sign*i*width/32;
                        if(BodyAssets.Probability(Mask,edge,y)<.46)break;
                    }
                    if(ArmAtEdge(edge,y,.235*width))votes++;
                }
                if(votes>=3)covered|=1<<imageSide;
            }
            return covered==3?"covered":covered==1?"right":covered==2?"left":null;
        }

        internal bool SamePerson(BodyGeometry other)
        {
            // Re-detection has the same original bytes. Both the silhouette and anatomical
            // anchors must still agree before an edited person's slot can be reused.
            int common = 0, either = 0;
            for (int i = 0; i < Mask.Length; i++)
            {
                bool a = Mask[i] >= 128, b = other.Mask[i] >= 128;
                if (a || b) either++;
                if (a && b) common++;
            }
            if (either == 0 || common < either * .58) return false;
            double breadth = Math.Min(Distance(Points[11], Points[12]), Distance(other.Points[11], other.Points[12]));
            double tolerance = Math.Max(.010, Math.Min(.055, breadth * .28));
            int anchors = 0;
            foreach (int i in new[] { 11, 12, 23, 24 })
            {
                if (!Visible[i] || !other.Visible[i]) continue;
                if (Distance(Points[i], other.Points[i]) > tolerance) return false;
                anchors++;
            }
            foreach (int i in new[] { 0, 7, 8 })
                if (Visible[i] && other.Visible[i] && Distance(Points[i], other.Points[i]) > tolerance) return false;
            return anchors >= 2;
        }
    }
}
