using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class BodyEdits
    {
        public const int MaxPeople = 16;
        internal static readonly string[] Keys = { "body_shoulders", "body_arms", "body_waist", "body_abdomen", "body_hips",
            "body_thighs", "body_calves", "body_legshape", "body_leglength", "body_proportion",
            "body_shoulder_slope", "body_posture", "body_left_arm", "body_right_arm", "body_left_thigh", "body_right_thigh",
            "body_hand_tone", "body_cloth_crease"
#if !STABLE
            , "body_profile_posture", "body_height"
#endif
        };
        private static readonly string[] Labels = { "收肩", "瘦手臂", "收腰", "收腹", "收臀", "瘦大腿", "瘦小腿", "调整腿型", "拉长双腿", "提高腰线",
            "肩线倾斜", "上身侧倾", "左臂围", "右臂围", "左大腿围", "右大腿围", "手背明暗", "衣物折痕减淡"
#if !STABLE
            , "侧身胸背舒展", "整体增高"
#endif
        };
        private static readonly string[,] PersonKeys = new string[MaxPeople, Keys.Length];
        private static readonly Dictionary<string, int> Indices = new Dictionary<string, int>(StringComparer.Ordinal);
        public static readonly ControlSpec[] Controls = MakeControls();

        public static string KeyFor(int index, string baseKey)
        {
            if (index < 0 || index >= MaxPeople) throw new ArgumentOutOfRangeException("index");
            int region;
            if (baseKey == null || !Indices.TryGetValue(baseKey, out region) || region >= Keys.Length)
                throw new ArgumentException("无效的人体美型部位。", "baseKey");
            return PersonKeys[index, region];
        }

        public static int PersonIndex(string actualKey)
        {
            int found;
            return actualKey != null && Indices.TryGetValue(actualKey, out found) ? found / Keys.Length : -1;
        }

        internal static int RegionIndex(string actualKey)
        {
            int found;
            return actualKey != null && Indices.TryGetValue(actualKey, out found) ? found % Keys.Length : -1;
        }

        internal static bool IsDev12Key(string key) { return RegionIndex(key) >= 10; }

        public static string BaseKey(string actualKey)
        {
            int region = RegionIndex(actualKey);
            return region >= 0 ? Keys[region] : null;
        }

        internal static bool Active(IDictionary<string, double> values)
        {
            if (values == null) return false;
            foreach (var pair in values)
                if (pair.Value != 0 && Indices.ContainsKey(pair.Key)) return true;
            return false;
        }

        private static ControlSpec[] MakeControls()
        {
            var controls = new List<ControlSpec>();
            for (int i = 0; i < 5; i++) controls.Add(new ControlSpec { key = "body_ref" + i, label = "人体资源 " + (i + 1),
                group = "人体资源", min = 0, max = i == 4 ? 281474976710655L : 4503599627370495L, step = 1, initial = 0 });
            for (int person = 0; person < MaxPeople; person++)
                for (int i = 0; i < Keys.Length; i++)
                {
                    string key = person == 0 ? Keys[i] : "body_p" + (person + 1).ToString(CultureInfo.InvariantCulture) + "_" + Keys[i].Substring(5);
                    PersonKeys[person, i] = key;
                    Indices.Add(key, person * Keys.Length + i);
                    controls.Add(new ControlSpec { key = key, label = person == 0 ? Labels[i] : "人物 " + (person + 1) + " · " + Labels[i],
                        group = "人体美型", min = i >= 17 ? 0 : -100, max = 100, step = 1, initial = 0 });
                }
            return controls.ToArray();
        }

        private struct V
        {
            internal double X, Y;
            internal V(double x, double y) { X = x; Y = y; }
            public static V operator +(V a, V b) { return new V(a.X + b.X, a.Y + b.Y); }
            public static V operator -(V a, V b) { return new V(a.X - b.X, a.Y - b.Y); }
            public static V operator *(V a, double s) { return new V(a.X * s, a.Y * s); }
            internal double Length { get { return Math.Sqrt(X * X + Y * Y); } }
            internal V Unit { get { double size = Length; return size < .000001 ? new V(0, 0) : this * (1 / size); } }
            internal V Normal { get { return new V(-Y, X); } }
            internal double Dot(V b) { return X * b.X + Y * b.Y; }
        }

#if !STABLE
        // A suspended accessory must not be stretched by opposite
        // thigh adjustments, or follow one knee more than the other.
        private sealed class CentralDrop
        {
            internal V Origin,Axis;
            internal double Span;
            internal double Weight(V point)
            {
                V delta=point-Origin;
                double depth=delta.Dot(Axis)/Span;
                double core=.21-.05*Smooth((depth-.46)/.33);
                double middle=1-Smooth((Math.Abs(delta.Dot(Axis.Normal))/Span-core)/.12);
                return 1-Smooth((depth-.11)/.26)*middle;
            }
        }

        // A hand can overlap either forearm, the belt or the upper thigh.
        // Keep the photographed palm and the inner cuff together.
        private sealed class PalmPin
        {
            internal V Wrist,Reach,Back;
            internal double Radius;
            internal double Weight(V position)
            {
                V d=position-Wrist;
                double t=Math.Max(0,Math.Min(1,d.Dot(Reach)/Math.Max(1,Reach.Dot(Reach))));
                double b=Math.Max(0,Math.Min(1,d.Dot(Back)/Math.Max(1,Back.Dot(Back))));
                return Smooth((Math.Min((d-Reach*t).Length,(d-Back*b).Length)/Radius-1)/.82);
            }
        }
#endif
        // Each local basis has continuous first derivatives at its compact support boundary.
        private sealed class Influence
        {
            internal V Centre, Along, Normal, Translate;
            internal double Radius, Length, Squeeze;
#if !STABLE
            internal double ShoulderBreadth, ShoulderCore, HeadDirection;
            internal double BoneEnd,BeltCore;
            internal double UpperJoint, LowerJoint;
            internal double RaiseSpan;
            internal CentralDrop Drop;
            internal LegSupport Support;
            internal V PairedStart, PairedAxis;
            internal double PairedLength, GapFeather, GapCore;
            internal V CollarCentre,CollarAxis;
            internal V SleeveOrigin,SleeveNormal;
            internal double SleeveStop,SleeveSlope;
            internal bool TorsoLean;
            internal bool JointStart, UnderHem;
            internal PalmPin LeftPalm,RightPalm;
            internal Rect FaceAnchor;
            internal V ChestOrigin,ChestDepth;
            internal double FaceFeather;
#endif
            internal V Delta(V position)
            {
                V offset = position - Centre;
                double lateral = offset.Dot(Normal), longitudinal = offset.Dot(Along);
#if !STABLE
                if (UnderHem)
                {
                    // A short opening needs independent longitudinal and
                    // lateral tapers. Pin the central seam of overlapping legs.
                    double u=Math.Abs(lateral)/Radius, depth=Math.Abs(longitudinal)/Length;
                    if (depth>=1 || u>=1.23) return new V();
                    double weight=Smooth((u-.22)/.63)*Smooth((1.23-u)/.28)*Smooth((1-depth)/.58);
                    return Normal*(lateral*Squeeze*weight);
                }
#endif
                double r = lateral * lateral / (Radius * Radius) + longitudinal * longitudinal / (Length * Length);
                if (r >= 1) return new V();
                double falloff = (1 - r) * (1 - r);
#if !STABLE
                // Lift the waist while leaving the upper torso anchored. The
                // original leg-axis ellipse extends above the shoulders when
                // the upper body is foreshortened or leaning towards the lens.
                if(ChestDepth.X!=0||ChestDepth.Y!=0)
                    falloff*=Smooth((position-ChestOrigin).Dot(ChestDepth));
                if(BeltCore>0)falloff*=Smooth((Math.Abs(lateral)-BeltCore)/(.83*BeltCore));
                // Keep an object hanging from an outstretched hand outside
                // the torso, even when it shares the foreground matte.
                if(RaiseSpan>0)falloff*=Smooth((.78-Math.Abs(lateral)/RaiseSpan)/.18);
                if(Drop!=null)falloff*=Drop.Weight(position);
                if(Support!=null)falloff*=Support.Weight(position);
                if(BoneEnd!=0){
                    double t=.53+.72*longitudinal/Length;
                    falloff*=Smooth((BoneEnd-t)/.235);
                    if(JointStart)falloff*=Smooth((t-.12)/.24);
                    if(UpperJoint>0)falloff*=Smooth((t-UpperJoint)/.20);
                    if(LowerJoint>0)falloff*=Smooth((LowerJoint-t)/.24);
                    if(GapFeather>0){
                        // Near a crossing the two supports overlap. Leave a
                        // protected strip about their bisector instead of
                        // applying two opposite pulls to the same seam.
                        V rel=position-PairedStart;
                        double depth=Math.Max(0,Math.Min(PairedLength,rel.Dot(PairedAxis)));
                        double separation=(rel-PairedAxis*depth).Length-Math.Abs(lateral);
                        falloff*=Smooth((separation-GapCore)/GapFeather);
                    }
                }
                // Correct the two shoulder ends independently. A tilted
                // shoulder line must not stretch the chain or shirt opening.
                if(CollarAxis.X!=0||CollarAxis.Y!=0)
                    falloff*=Smooth((Math.Abs((position-CollarCentre).Dot(CollarAxis))-.27)/.20);
                // A lateral posture shift carries the central collar and
                // face as one section. Ease off towards the fixed waist.
                if(TorsoLean)falloff=.5*(1-Smooth((r-.34)/.66))*(1-Smooth((longitudinal/Length-.29)/.46));
                if(LeftPalm!=null)falloff*=LeftPalm.Weight(position);
                if(RightPalm!=null)falloff*=RightPalm.Weight(position);
                // Shoulder width belongs to the two outer shoulder sections.
                // Anchor the neck and central chest, including a hand-held object
                // in front of them. Other adjustments keep their own supports.
                if(ShoulderBreadth>0)
                {
                    double neck=Smooth(HeadDirection*longitudinal/(.24*ShoulderBreadth));
                    double core=ShoulderCore+(.44-ShoulderCore)*neck;
                    falloff*=Smooth((Math.Abs(lateral)/ShoulderBreadth-core)/.20);
                }
                // Keep the centre of the shirt independent of the upper
                // arm silhouette, especially with chest lettering or pins.
                if(SleeveSlope!=0)falloff*=Smooth((position.X-SleeveStop)*SleeveSlope);
                if(SleeveNormal.X!=0||SleeveNormal.Y!=0)
                    falloff*=Smooth((Math.Abs((position-SleeveOrigin).Dot(SleeveNormal))-.415)/.149);
                if(ShoulderBreadth>0||CollarAxis.X!=0||CollarAxis.Y!=0||FaceFeather>0)
                {
                    // A forward-leaning face can project over one shoulder.
                    // Its actual ear/mouth position takes precedence over the
                    // assumed central neck position.
                    if(FaceFeather>0)
                    {
                        double dx=Math.Max(0,Math.Max(FaceAnchor.Left-position.X,position.X-FaceAnchor.Right));
                        double dy=Math.Max(0,Math.Max(FaceAnchor.Top-position.Y,position.Y-FaceAnchor.Bottom));
                        falloff*=Smooth(Math.Sqrt(dx*dx+dy*dy)/FaceFeather);
                    }
                }
#endif
                return (Normal * (Squeeze * lateral) + Translate) * falloff;
            }
        }

        private static double Smooth(double n)
        {
            n = Math.Max(0, Math.Min(1, n));
            return n * n * (3 - 2 * n);
        }

        // Trace each side separately, so the garment centre (buttons, zipper and print)
        // stays anchored even when the person leans or the two sides have different widths.
        private sealed class WaistContour
        {
            private const int Sections = 17;
            private readonly double[,] radii = new double[2, Sections];
            private readonly V top, along, normal;
            private readonly double length, strength, armRadius;
            private readonly bool foldedArms;
            private readonly LayeredWaist layers;
#if !STABLE
            private readonly GarmentDetails garment;
            internal bool HasOpening { get { return garment!=null&&garment.Panel!=null&&garment.Panel.HasOpening; } }
            internal double OpeningWeight(V q) { double direction;return garment.Panel.Opening(q,out direction); }
            internal ClosedHem LowerHem {get{return garment==null?null:garment.Hem;}}
#endif
            internal readonly bool[] ConcealedArm = new bool[2];
            private readonly List<V[]> arms = new List<V[]>();

            internal WaistContour(V shoulder, V spine, double breadth, double pelvis, double strength,
                V[] points, BodyGeometry pose, Func<V, V, double, double> extent, BitmapSource source)
            {
                top = shoulder; length = spine.Length; along = spine.Unit; normal = along.Normal;
                this.strength = strength; armRadius = breadth * .13;
#if !STABLE
                var photographed=GarmentDetails.Read(source,pose,points);
                // Behind a detected foreground panel, only a separately traced
                // closed hem supports widening. Keep the ordinary widening path
                // for other garments and never expose the panel as a donor.
                if(strength>0 || photographed.Hem!=null)garment=photographed;
                if(strength>0)layers=garment.Layers;
#else
                if(strength>0)layers=LayeredWaist.Detect(source,pose,points);
#endif
                // In a folded-arm pose the shirt is hidden at the usual waist anchor.
                // Follow the exposed lower shirt between the forearms and the hip joints.
                foldedArms = IsFoldedForearm(points, pose, 0, along, normal, breadth) &&
                    IsFoldedForearm(points, pose, 1, along, normal, breadth);
                for (int side = 0; side < 2; side++)
                {
                    int elbow = 13 + side, wrist = 15 + side;
                    V offset = points[elbow] - top;
                    double depth = offset.Dot(along), lateral = offset.Dot(normal);
                    // A concealed far arm may still have a complete pose. It should
                    // guard the outline only when its elbow actually meets the silhouette.
                    if (!pose.Legacy && depth > 0 && depth < length &&
                        pose.Points[elbow].Visibility < .85 && pose.Points[wrist].Visibility < .70)
                    {
                        V axis = normal * Math.Sign(lateral);
                        double edge = extent(top + along * depth, axis, breadth);
                        if (Math.Abs(lateral) + .085 * breadth < edge)
                        {
                            ConcealedArm[points[elbow].X < (top + along * depth).X ? 0 : 1] = true;
                            continue;
                        }
                    }
                    if (pose.HasBone(elbow - 2, elbow)) arms.Add(new[] { points[elbow - 2], points[elbow] });
                    if (pose.HasBone(elbow, wrist)) arms.Add(new[] { points[elbow], points[wrist] });
                }
                for (int side = 0; side < 2; side++)
                    for (int i = 0; i < Sections; i++)
                    {
                        double t = (double)i / (Sections - 1);
                        // Bound the trace by the torso landmarks when an arm touches the shirt.
                        double cap = .70 * (breadth * (1 - t) + pelvis * t) + .10 * breadth;
                        radii[side, i] = extent(top + spine * t, normal * (side == 0 ? -1 : 1), cap);
                    }
            }

            private static bool IsFoldedForearm(V[] p, BodyGeometry pose, int side, V down, V across, double breadth)
            {
                V arm = p[15 + side] - p[13 + side];
                return pose.HasBone(13 + side, 15 + side) && Math.Abs(arm.Dot(down)) < .55 * Math.Abs(arm.Dot(across)) &&
                    Math.Abs(arm.Dot(across)) > .32 * breadth &&
                    (p[15 + side] - p[13 + side]).Dot(p[12 - side] - p[11 + side]) > 0;
            }

            internal V Delta(V q)
            {
                V ordinary = OutlineDelta(q);
                V shift=layers==null?ordinary:layers.Adjust(q,ordinary,strength);
#if !STABLE
                if(garment!=null){
                    if(garment.Hem!=null)shift+=garment.Hem.Delta(q,strength);
                    if(garment.Panel!=null)shift=garment.Panel.Adjust(q,shift,strength);
                    shift=garment.PreservePatches(q,shift);
                }
#endif
                return shift;
            }

            internal bool CoversGridRow(double y, int width)
            {
                // The outline uses depth along the tilted spine. Check both ends
                // of the row; its projection is linear between those endpoints.
                double first = ((y - top.Y) * along.Y - top.X * along.X) / length;
                double last = first + (width - 1) * along.X / length;
#if !STABLE
                if(garment!=null&&garment.Hem!=null&&garment.Hem.Covers(y))return true;
                if(HasOpening && Math.Max(first,last)>=.09 && Math.Min(first,last)<=.60)return true;
#endif
                if (Math.Max(first,last) >= .20 && Math.Min(first,last) <= (foldedArms ? 1.08 : .86)) return true;
                if (layers == null) return false;
                double layerDepth = (y - top.Y) / (length * along.Y);
                return layerDepth >= .18 && layerDepth <= .87;
            }

            private V OutlineDelta(V q)
            {
                V offset = q - top;
                double t = offset.Dot(along) / length;
                double end = foldedArms ? 1.08 : .86;
                if (t <= .20 || t >= end) return new V();
                double s = Math.Min(1,t) * (Sections - 1);
                int i = Math.Min(Sections-2,(int)s);
                double lateral = offset.Dot(normal), direction = lateral < 0 ? -1 : 1;
                int side = lateral < 0 ? 0 : 1;
                double radius = radii[side, i] + (radii[side, i + 1] - radii[side, i]) * (s - i);
                if (radius < 1) return new V();
                double r = Math.Abs(lateral) / radius;
                if (r <= .21 || r >= 1.55) return new V();
                // Broaden the vertical falloff and distribute deformation through the garment.
                // This keeps the centre placket anchored and avoids a short notch at the waist.
                double weight = Smooth((t - .20) / .33) * Smooth((end - t) / (foldedArms ? .22 : .31)) *
                    Smooth((r - .21) / .69) * Smooth((1.55 - r) / .51);
                foreach (var arm in arms)
                {
                    V segment = arm[1] - arm[0], near = q - arm[0];
                    double u = Math.Max(0, Math.Min(1, near.Dot(segment) / segment.Dot(segment)));
                    double distance = (near - segment * u).Length;
                    // Where the arm touches the waist, the first segmentation transition
                    // can be the outside of the sleeve. Protect that side of the arm too.
                    double span = segment.Dot(along);
                    double at = Math.Abs(span) < .001 ? u : Math.Max(0, Math.Min(1, near.Dot(along) / span));
                    V onArm = arm[0] + segment * at;
                    double armSide = (onArm - top).Dot(normal) * direction;
                    if (armSide > 0)
                    {
                        double outside = Smooth((Math.Abs(lateral) - armSide + armRadius) / (2 * armRadius));
                        double longitudinal = Math.Abs((q - onArm).Dot(along));
                        distance += outside * (Math.Min(distance, longitudinal) - distance);
                    }
                    weight *= Smooth((distance - armRadius) / armRadius);
                }
                return normal * (direction * strength * radius * .245 * weight);
            }

            internal double ExteriorFeather(V point)
            {
                V offset = point - top;
                double section = Math.Max(0, Math.Min(Sections - 1, offset.Dot(along) / length * (Sections - 1)));
                int i = Math.Min(Sections - 2, (int)section);
                double lateral = offset.Dot(normal);
                int side = lateral < 0 ? 0 : 1;
                double radius = radii[side, i] + (radii[side, i + 1] - radii[side, i]) * (section - i);
                // Interpolate the segmented envelope along the torso. A per-row check pattern
                // can jump between threads and cannot be used to taper the background.
                return Smooth(1 + Math.Min(0, radius - Math.Abs(lateral)) / (1.1 * armRadius));
            }

            internal bool Row(int y, out double centre, out double reach)
            {
                centre = reach = 0;
                if (Math.Abs(along.Y) < .45) return false;
                double t = (y - top.Y) / (along.Y * length);
                if (t < .04 || t > (foldedArms ? 1.12 : 1.05)) return false;
                centre = top.X + t * length * along.X;
                reach = armRadius / .13 / Math.Abs(along.Y);
                return true;
            }
        }

        private sealed class Anatomy
        {
            private readonly int width, height;
            private readonly BodyGeometry pose;
            private readonly BitmapSource source;
            private readonly byte[] mask;
            private readonly V[] p;
            private readonly double[] amount;
            private readonly List<Influence> fields = new List<Influence>();
            internal WaistContour Waist;
            internal double WaistRange
            {
                get {
                    // Calibrate the fold limit against full strength. Otherwise a
                    // high-gradient mask boundary cancels the user's slider gain:
                    // a 45% and a 100% arm edit can produce identical pixels.
                    double advanced=0;
                    for(int i=10;i<=15;i++)advanced=Math.Max(advanced,Math.Abs(amount[i]));
#if !STABLE
                    // Keep full-slider fold calibration when another width
                    // control is added at a small nonzero strength.
                    // A knee correction is also linear. Its gradient
                    // limit must track the dial on a sharply bent leg.
                    if(!pose.Legacy&&amount[2]==0)
                        return amount.Max(v=>Math.Abs(v));
                    // The bilateral shoulder and arm tools use the same linear
                    // displacement bases as the single-limb tools. Scale their
                    // fold limit with the requested strength as well.
                    if(amount.Skip(2).Take(8).All(value=>value==0))
                        return Math.Max(advanced,Math.Max(Math.Abs(amount[0]),Math.Abs(amount[1])));
#endif
                    if(advanced>0 && amount.Take(10).All(value=>value==0))return advanced;
#if !STABLE
                    if(Waist!=null && Waist.LowerHem!=null && amount[2]<0 &&
                        amount.Where((value,index)=>index!=2).All(value=>value==0))return -amount[2];
#endif
                    if(Waist==null||amount[2]<=0)return 1;
                    double maximum=amount.Max(a=>Math.Abs(a));
                    return 1-(1-maximum)*amount[2]/maximum;
                }
            }
#if !STABLE
            internal double LiftLimit
            {
                get {return .022*(p[23]+p[24]-p[11]-p[12]).Length;}
            }
            internal double LiftRange
            {
                get {return pose.Legacy?0:Math.Max(Math.Abs(amount[8]),Math.Abs(amount[9]));}
            }
#endif
            internal bool UsesWaistGuard
            {
                get {
#if !STABLE
                    if(Waist!=null && Waist.LowerHem!=null)return true;
#endif
                    return Waist!=null && amount[2]>0;
                }
            }

            internal Anatomy(BodyGeometry pose, int width, int height, double[] amount, BitmapSource source)
            {
                this.width = width; this.height = height; this.pose = pose; this.mask = pose.Mask; this.amount = amount; this.source = source;
                p = pose.Points.Select(point => new V(point.X * width - .5, point.Y * height - .5)).ToArray();
            }

#if !STABLE
            // A mask may alternate between the two sides of an object
            // hanging between the legs. Only anchor this central section
            // when both hands come together near the waist and the mask
            // opens onto the background below them.
            private bool CentreOpening(V hips,double span)
            {
                if(span<12 || !pose.HasBone(23,25) || !pose.HasBone(24,26) ||
                    !pose.HasBone(13,15) || !pose.HasBone(14,16))return false;
                V knees=(p[25]+p[26])*.5,axis=knees-hips;
                if(axis.Y<.48*span||Math.Abs(axis.X)>.30*axis.Y||
                    Math.Abs(p[25].Y-p[26].Y)>.32*axis.Y)return false;
                if((p[15]-p[16]).Length>.82*span ||
                    ((p[15]+p[16])*.5-hips).Length>.33*span)return false;
                for(int side=0;side<2;side++){
                    if(Math.Min(pose.Points[17+side].Visibility,pose.Points[19+side].Visibility)<.62)
                        return false;
                    V fingers=(p[17+side]+p[19+side])*.5;
                    if((fingers-hips).Length>.41*span||
                        (fingers-hips).Length>(p[15+side]-hips).Length+.14*span)return false;
                }
                int open=0;
                for(int k=6;k<=10;k++){
                    V middle=hips+axis*(k*.1);
                    if(BodyAssets.Probability(mask,(middle.X+.5)/width,(middle.Y+.5)/height)<.38)open++;
                }
                return open>=3;
            }

            private LegSupport support;
            private CentralDrop drop;

            private PalmPin GuardPalm(int side,bool atBelt,bool armEdit=false)
            {
                // At a narrow wrist the segmentation may miss the centre
                // of a visible palm. A strongly placed wrist and fingertips
                // still protect the hand where it crosses the waist.
                if(!pose.HasPalm(side)&&(!pose.HasBone(13+side,15+side)||
                    Math.Min(pose.Points[17+side].Visibility,pose.Points[19+side].Visibility)<.82))return null;
                V wrist=p[15+side];
                V reach=(p[17+side]+p[19+side])*.5-wrist;
                double span=(p[11]-p[12]).Length;
                if(reach.Length>.54*span)return null;
                if(atBelt&&pose.Points[21+side].Visibility>.80){
                    // Fingers behind the belt are shortened in the hand
                    // estimate. Include the projecting thumb at the waist.
                    V fingers=(reach*2+p[21+side]-wrist)*(1.0/3);
                    if(fingers.Length<.45*span)reach=fingers*Math.Min(2.8,.42*span/Math.Max(1,fingers.Length));
                    return new PalmPin{Wrist=wrist,Reach=reach,Radius=.248*span};
                }
                V forearm=p[13+side]-wrist;
                bool crossed=(p[15].X-p[16].X)*(p[11].X-p[12].X)<0;
                if(armEdit&&!crossed)
                    return new PalmPin{Wrist=wrist,Reach=reach*1.32,Radius=.154*span};
                V back=forearm.Unit*Math.Min(.11*span,.16*forearm.Length);
                return new PalmPin{Wrist=wrist,Reach=reach*1.60,Back=back,Radius=.232*span};
            }
#endif
            private double Extent(V centre, V side, double limit)
            {
                double stride = Math.Max(1, limit / 20);
                for (double d = stride; d <= limit; d += stride)
                {
                    V sample = centre + side * d;
                    double x = (sample.X + .5) / width, y = (sample.Y + .5) / height;
                    if (BodyAssets.Probability(mask, x, y) < .46 || OccupiedByOther(pose, x, y)) return d;
                }
                return limit;
            }

            private void Add(int index, V centre, V axis, double radius, double length, double pinch, V move)
            {
                if (amount[index] == 0 || radius < 1 || length < 1 || axis.Length < .001) return;
                V along = axis.Unit;
                var influence=new Influence { Centre = centre, Along = along, Normal = along.Normal, Radius = radius,
                    Length = length, Squeeze = amount[index] * pinch, Translate = move * amount[index] };
#if !STABLE
                if((index>=5&&index<=8)||index==14||index==15){
                    influence.Support=support;
                    influence.Drop=drop;
                }
                if(!pose.Legacy&&(index==8||index==9))
                {
                    V shoulders=(p[11]+p[12])*.5,torso=(p[23]+p[24])*.5-shoulders;
                    if(torso.Length>1){
                        if(index==8)influence.Length*=.92;
                        // Carry hands resting over the hip with the same
                        // vertical movement. Anchoring them here would
                        // leave the pelvis fixed but pull the knees up.
                        influence.RaiseSpan=(p[11]-p[12]).Length;
                        influence.ChestOrigin=shoulders+torso*.265;
                        influence.ChestDepth=torso.Unit*(1/(torso.Length*(index==8?.56:.35)));
                    }
                }
                if(!pose.Legacy&&(index==1||index>=3&&index<=5||index>=12&&index<=15)){
                    bool atBelt=index==3||index==4;
                    if(atBelt)influence.BeltCore=.285*(p[11]-p[12]).Length;
                    bool arm=index==1||index==12||index==13;
                    influence.LeftPalm=GuardPalm(0,atBelt,arm);
                    influence.RightPalm=GuardPalm(1,atBelt,arm);
                }
                if(!pose.Legacy&&(index==0||index==10||index==11)){
                    influence.LeftPalm=GuardPalm(0,false);
                    influence.RightPalm=GuardPalm(1,false);
                    if(index==10){
                        V span=p[11]-p[12];
                        influence.CollarCentre=(p[11]+p[12])*.5;
                        influence.CollarAxis=span.Unit*(1/Math.Max(1,span.Length));
                    }
                    influence.TorsoLean=index==11;
                }
                if(index==0||(!pose.Legacy&&(index==10||index==1||index==12||index==13)))
                {
                    double breadth=(p[11]-p[12]).Length;
                    if(index==0)influence.ShoulderBreadth=breadth;
                    influence.HeadDirection=Math.Sign((p[0]-centre).Dot(along));
                    // Both returning forearms can conceal an object on the chest.
                    // Keep that central section anchored even below the neck.
                    bool raised=true;
                    for(int side=0;side<2;side++)
                        raised&=pose.Points[15+side].Visibility>=.40 &&
                            (p[15+side]-p[13+side]).Dot(along)*influence.HeadDirection>.10*breadth;
                    influence.ShoulderCore=raised?.44:.16;
                    if(!pose.Legacy && pose.Visible[0] && pose.Visible[7] && pose.Visible[8] && pose.Visible[9] && pose.Visible[10])
                    {
                        double ears=(p[7]-p[8]).Length;
                        if(ears>.07*breadth && ears<1.4*breadth)
                        {
                            V middle=(p[7]+p[8])*.5,mouth=(p[9]+p[10])*.5;
                            double turn=Math.Abs((p[0]-middle).Dot((p[7]-p[8]).Unit))/ears;
                            // Ear-to-ear distance foreshortens in a profile.
                            // Use the observed ear-to-mouth height as an extra
                            // measure of face size when the nose projects sideways.
                            double profile=Smooth((turn-.24)/.35);
                            double faceSize=ears+profile*Math.Max(0,1.55*(mouth-middle).Length-ears);
                            double left=Math.Min(p[7].X,p[8].X),right=Math.Max(p[7].X,p[8].X);
                            double crown=Math.Min(p[7].Y,p[8].Y)-1.2*faceSize;
                            double chin=Math.Max(p[9].Y,p[10].Y)+(.52+.15*profile)*faceSize;
                            double alongNose=p[0].X-middle.X;
                            double margin=(.25+.13*profile)*faceSize;
                            if(index==1||index==12||index==13)margin+=.17*faceSize;
                            left=Math.Min(left,Math.Min(p[9].X,p[10].X))-margin+Math.Min(0,alongNose)*profile;
                            right=Math.Max(right,Math.Max(p[9].X,p[10].X))+margin+Math.Max(0,alongNose)*profile;
                            if(chin>crown)
                            {
                                influence.FaceAnchor=new Rect(left,crown,right-left,chin-crown);
                                influence.FaceFeather=Math.Max(2,.14*breadth);
                            }
                        }
                    }
                }
#endif
                fields.Add(influence);
            }

            private void WidthChange(int index, V centre, V axis, double estimate, double cap, double length, double pinch)
            {
                if (amount[index] == 0) return;
                V side = axis.Unit.Normal;
                double across = (Extent(centre, side, cap) + Extent(centre, side * -1, cap)) * .5;
                double radius = Math.Max(estimate * .54, Math.Min(cap, across)) * 1.7;
                Add(index, centre, axis, radius, length, pinch, new V());
            }

#if !STABLE
            // A long, continuous patterned hem can hide both calf centres.
            // Only re-anchor when BOTH silhouettes close, the lower section
            // stays continuous, and the garment texture ends above the ankle.
            private bool ShapeBelowHem(double breadth)
            {
                if (amount[6] == 0 || pose.Legacy || breadth < 16 || source == null ||
                    width != source.PixelWidth || height != source.PixelHeight ||
                    !pose.HasBone(25, 27) || !pose.HasBone(26, 28)) return false;
                V knees = (p[25]+p[26])*.5, ankles = (p[27]+p[28])*.5, down = ankles-knees;
                if (down.Y < .55*breadth || Math.Abs(down.X) > .22*down.Y ||
                    Math.Abs(p[25].Y-p[26].Y) > .16*down.Y ||
                    Math.Abs(p[27].Y-p[28].Y) > .11*down.Y ||
                    Math.Abs(p[27].X-p[28].X) > .48*breadth ||
                    (p[27].X-p[28].X)*(p[25].X-p[26].X) <= 0) return false;
                double radius = 0, centre = 0, step = Math.Max(1, breadth/64);
                for (int direction = -1; direction <= 1; direction += 2)
                {
                    double upper = breadth*1.15, lower = 0, inner = upper;
                    foreach (double t in new[] { .38, .51, .83, .87 })
                    {
                        V mid = knees + down*t;
                        double d = 0;
                        for (; d < 1.15*breadth; d += step)
                        {
                            double x=(mid.X+direction*d+.5)/width, y=(mid.Y+.5)/height;
                            if (x<=0 || x>=1 || OccupiedByOther(pose,x,y)) return false;
                            if (BodyAssets.Probability(mask,x,y) < .52) break;
                        }
                        if (t < .6) upper = Math.Min(upper,d);
                        else { lower=Math.Max(lower,d); inner=Math.Min(inner,d); }
                    }
                    if (inner < .12*breadth || lower > .43*breadth || lower > inner*1.46 ||
                        upper < Math.Max(lower*1.85,.50*breadth)) return false;
                    radius += (lower+inner)*.25;
                    centre += direction*(lower+inner)*.25;
                }
                centre += knees.X + .84*down.X;
                int left = (int)Math.Floor(centre-1.35*radius), right=(int)Math.Ceiling(centre+1.35*radius);
                int inset=(int)Math.Round(.66*radius);
                int top = (int)Math.Ceiling(knees.Y+.41*down.Y), end=(int)Math.Floor(knees.Y+.88*down.Y);
                int stride = Math.Max(1,(int)Math.Round(.013*breadth)), w=right-left+1, h=end-top+1;
                if (left<0 || right>=width || top<0 || end>=height || h<12 || w<stride+4+2*inset) return false;
                BitmapSource image = source.Format == PixelFormats.Rgba64 ? source :
                    new FormatConvertedBitmap(source,PixelFormats.Rgba64,null,0);
                var pixels = new ushort[w*h*4];
                image.CopyPixels(new Int32Rect(left,top,w,h),pixels,w*8,0);
                double[] grain = new double[h];
                for (int row=0; row<h; row++)
                {
                    double sum=0;
                    for (int col=inset+stride; col<w-inset; col++)
                    {
                        int i=(row*w+col)*4;
                        sum += Math.Abs(Luma(pixels,i)-Luma(pixels,i-4*stride));
                    }
                    grain[row]=sum/(w-stride-2*inset);
                }
                int sample=Math.Max(2,h/10);
                double fabric=grain.Take(sample).Average(), exposed=grain.Skip(h-sample).Average();
                if (fabric < .028 || fabric < 4*exposed) return false;
                double threshold=Math.Max(.24*fabric,2.1*exposed+.004);
                int last=h-2;
                while (last>sample && (grain[last]<threshold || grain[last-1]<threshold)) last--;
                if (last<=sample || last>h-sample) return false;
                // Leave room for the interpolation cell on each side of the
                // opening. The joint and hem must stay clear of all donors.
                double cell=Math.Max(width,height)/319.0;
                double start=top+last + .83*cell, finish=ankles.Y-.15*down.Y;
                double length=finish-start;
                if (length < 1.65*cell || length > .39*down.Y) return false;
                // The 128 x 128 body mask can overshoot a calf by several
                // pixels. Confirm a coherent colour edge on both sides over
                // the exposed strip; don't drag nearby floor texture.
                double total=0, axis=0;
                int first=(int)Math.Ceiling(start)-top, stop=(int)Math.Floor(finish)-top;
                if (first<0 || stop>=h || stop-first<2) return false;
                for (int side=-1; side<=1; side+=2)
                {
                    int best=0;
                    double score=0;
                    for (int d=(int)Math.Ceiling(.57*radius); d<=1.17*radius; d++)
                    {
                        int x=(int)Math.Round(centre-left)+side*d;
                        if (x<stride || x>=w-stride) continue;
                        for (int channel=0; channel<3; channel++)
                        {
                            double contrast=0;
                            for (int y=first; y<=stop; y++)
                            {
                                int i=(y*w+x)*4+channel;
                                contrast+=pixels[i-stride*4]-pixels[i+stride*4];
                            }
                            double edge=Math.Abs(contrast);
                            if (edge>score) { score=edge; best=d; }
                        }
                    }
                    if (score < .033*65535*(stop-first+1)) return false;
                    total+=best*.5; axis+=side*best*.5;
                }
                // Include grid interpolation and the outermost donor. Skip
                // cropped apertures or a second person's mask in this band.
                double cx=centre+axis, pad=1.5*total+cell;
                if (total<1 || length<2 || cx-pad<0 || cx+pad>=width ||
                    start<cell || finish+cell>=height) return false;
                if (pose.OtherPeople!=null)
                {
                    int n=BodyAssets.MaskSide;
                    int x0=Math.Max(0,(int)((cx-pad)*n/width)-1), x1=Math.Min(n-1,(int)((cx+pad)*n/width)+1);
                    int y0=Math.Max(0,(int)((start-cell)*n/height)-1), y1=Math.Min(n-1,(int)((finish+cell)*n/height)+1);
                    for (int y=y0; y<=y1; y++)
                        for (int x=x0; x<=x1; x++)
                            if (pose.OtherPeople[y*n+x] >= 11) return false;
                }
                int index=fields.Count;
                double gain=Math.Min(.15,.163*length/total);
                Add(6,new V(cx,(start+finish)*.5),new V(0,1),total,length*.5,gain,new V());
                if (fields.Count!=index+1) return false;
                fields[index].UnderHem=true;
                return true;
            }
#endif

#if !STABLE
            // In a bulky pale sleeve the estimated forearm can land
            // against the shirt, and a rigid cuff can be far above the
            // wrist point. Locate the clear fabric between the projected
            // elbow and a measured colour change across the sleeve.
            private void FitPaleSleeve(Influence field,int a,int b)
            {
                V elbow=p[a],axis=p[b]-elbow,shoulder=(p[11]+p[12])*.5;
                double span=(p[11]-p[12]).Length;
                if(span<40||axis.Y<.34*span||Math.Abs(axis.X)>1.1*axis.Y)return;
                double side=Math.Sign(elbow.X-shoulder.X);
                if(side==0)return;
                int start=Math.Max(0,(int)Math.Round(elbow.Y));
                int end=Math.Min(height-1,(int)Math.Round(elbow.Y+axis.Y*.72));
                int l=Math.Max(0,(int)Math.Floor(elbow.X-.74*span));
                int r=Math.Min(width-1,(int)Math.Ceiling(elbow.X+.74*span));
                int width1=r-l+1;
                if(end-start<10||width1<10)return;
                var row=new ushort[width1*4];
                double low=0,high=0;
                int count=0,first=end;
                int stride=Math.Max(1,(end-start)/42);
                int delta=Math.Max(1,(int)Math.Round(.028*span));
                int previous=0;
                for(int y=start+stride;y<=end;y+=stride){
                    source.CopyPixels(new Int32Rect(l,y,width1,1),row,width1*8,0);
                    double t=(y-elbow.Y)/axis.Y;
                    int anchor=(int)Math.Round(elbow.X+axis.X*t);
                    int pale=0,run=0,best=0,tint=0;
                    int left=0,right=0;
                    for(int n=-3;n<=22;n++){
                        int x=anchor+(int)side*n*delta;
                        if(x<l||x>r){run=0;continue;}
                        int k=4*(x-l),red=row[k],green=row[k+1],blue=row[k+2];
                        int dark=Math.Min(red,Math.Min(green,blue));
                        int range=Math.Max(red,Math.Max(green,blue))-dark;
                        if(dark>126*257&&range<23*257){
                            pale++;run++;
                            if(run>best){
                                best=run;
                                left=x-(int)side*delta*(run-1);right=x;
                            }
                        }else{
                            run=0;
                            if(n<16&&range>=23*257&&dark>50*257)tint++;
                        }
                    }
                    if(tint>=2&&previous>=2){first=y-stride;break;}
                    previous=tint;
                    if(t<.23&&pale>=12&&best>=10){low+=left;high+=right;count++;}
                }
                if(count<2||first>=end)return;
                double cell=Math.Max(width,height)/319.0;
                double top=start,bottom=first-.86*cell;
                double room=bottom-top;
                if(room<2*cell)return;
                double radius=Math.Abs(high-low)/count*.86;
                if(radius<.20*span)return;
                // The unobserved part of a painted cuff remains fixed.
                // Bound the peak by the amount of clear cloth above it.
                field.Centre=new V((low+high)/(2*count),(top+bottom)*.5);
                field.Length=room*.5;
                field.Radius=radius;
                field.Along=new V(0,1);
                field.Normal=new V(-1,0);
                field.BoneEnd=0;
                field.SleeveStop=elbow.X;
                field.SleeveSlope=side/Math.Max(2,.062*span);
                field.Squeeze*=Math.Min(1,1.26*room/radius);
            }
            private bool shirtPanel;
            private bool HasShirtPanel()
            {
                if(source==null||source.Format!=PixelFormats.Rgba64||!pose.Torso)return false;
                // Folded forearms may cover the panel and contribute
                // warm skin colour to the chest samples.
                if(pose.HasBone(13,15)&&pose.HasBone(14,16)&&
                    (p[15].X-p[16].X)*(p[11].X-p[12].X)<0)return false;
                V origin=(p[11]+p[12])*.5,spine=(p[23]+p[24])*.5-origin;
                double span=(p[11]-p[12]).Length;
                if(span<10||spine.Length<.48*span)return false;
                int bright=0,ink=0;
                var sample=new ushort[4];
                for(int j=0;j<7;j++){
                    V mid=origin+spine*(.18+j/12.0);
                    for(int k=-4;k<=4;k++){
                        V q=mid+spine.Unit.Normal*(span*k*.07);
                        int x=(int)Math.Round(q.X),y=(int)Math.Round(q.Y);
                        if(x<0||x>=width||y<0||y>=height)continue;
                        source.CopyPixels(new Int32Rect(x,y,1,1),sample,8,0);
                        int lo=Math.Min(sample[0],Math.Min(sample[1],sample[2]));
                        int hi=Math.Max(sample[0],Math.Max(sample[1],sample[2]));
                        if(lo>174*257)bright++;
                        if(hi-lo>46*257&&lo<128*257)ink++;
                    }
                }
                return bright>=34||bright>=10&&ink>=5;
            }
            private bool CoveredForearm(int a,int b)
            {
                if(source==null||source.Format!=PixelFormats.Rgba64)return false;
                V axis=p[b]-p[a], normal=axis.Unit.Normal;
                double breadth=(p[11]-p[12]).Length;
                // Only protect a full-width, pale, continuous fabric band.
                // A bare forearm or a few bright watch highlights do not qualify.
                if(axis.Length<.18*breadth)return false;
                int pale=0;
                var sample=new ushort[4];
                for(int i=-1;i<=1;i++)for(int j=0;j<4;j++){
                    V q=p[a]+axis*(.13+.067*j)+normal*(.077*breadth*i);
                    int x=(int)Math.Round(q.X),y=(int)Math.Round(q.Y);
                    if(x<0||x>=width||y<0||y>=height)continue;
                    source.CopyPixels(new Int32Rect(x,y,1,1),sample,8,0);
                    int r=sample[0],g=sample[1],blue=sample[2];
                    if(g>135*257&&Math.Abs(r-g)<24*257&&Math.Abs(blue-g)<27*257)pale++;
                }
                return pale>=7;
            }
#endif
            private void Limb(int index, int a, int b, double approximateRadius, double cap, double pinch)
            {
                if (!pose.Legacy && !pose.HasBone(a, b)) return;
                V bone = p[b] - p[a];
#if !STABLE
                int before=fields.Count;
#endif
                WidthChange(index, p[a] + bone * .53, bone, approximateRadius, cap, bone.Length * .72, pinch);
#if !STABLE
                if(!pose.Legacy&&fields.Count>before){
                    var limb=fields[before];
                    // Keep the middle of each limb at full strength, then
                    // return to zero before a cuff, wrist, knee or shoe.
                    limb.BoneEnd=a>=25?.765:a>=23?.86:a>=13?.735:.84;
                    limb.JointStart=a>=25;
                    if(a>=23){
                        int other=a%2==1?a+1:a-1;
                        // A second leg can be occluded at its midpoint.
                        // Its two confident endpoints still bound the
                        // exposed limb when they face the same way.
                        bool inferred=!pose.HasBone(other,other+2);
                        if(!inferred||(Math.Min(pose.Points[other].Visibility,pose.Points[other+2].Visibility)>.55&&
                            (p[other+2]-p[other]).Unit.Dot(limb.Along)>.73)){
                            V axis=p[other+2]-p[other];
                            double span=(p[11]-p[12]).Length;
                            double entry=(p[other]-p[a]).Dot(limb.Normal);
                            double exit=(p[other+2]-p[b]).Dot(limb.Normal);
                            if(axis.Length>1 && (entry*exit<=0||Math.Min(Math.Abs(entry),Math.Abs(exit))<span*.74)){
                                limb.PairedStart=p[other];limb.PairedAxis=axis.Unit;
                                limb.PairedLength=axis.Length;
                                limb.GapFeather=.095*span;
                                // Include both taps of the interpolated warp
                                // grid when a small distant leg is only a
                                // few grid cells wide.
                                limb.GapCore=Math.Max(.068*span,Math.Max(width,height)/160.0+3);
                                if(entry*exit>0&&Math.Abs(exit)>Math.Abs(entry)){
                                    // When the legs diverge, the outer
                                    // contour need not lose travel at the knee.
                                    limb.GapFeather*=.75;
                                    limb.GapCore*=.67;
                                }
                            }
                        }
                    }
                    if(a==11||a==12){
                        V shoulders=(p[11]+p[12])*.5;
                        V spine=(p[23]+p[24])*.5-shoulders;
                        double span=(p[11]-p[12]).Length;
                        if(shirtPanel&&spine.Length>span*.48&&span>1){
                            limb.SleeveOrigin=shoulders;
                            limb.SleeveNormal=spine.Unit.Normal*(1/span);
                        }
                        if(pose.HasBone(b,b+2)&&CoveredForearm(b,b+2))limb.BoneEnd=.70;
                    }
                    if(a==13||a==14){
                        // Keep the line of a short sleeve stationary on
                        // both sides of the elbow. A wide opaque sleeve may
                        // include a rigid cuff well above the wrist joint.
                        limb.UpperJoint=.085;
                        if(shirtPanel){
                            V shoulders=(p[11]+p[12])*.5;
                            V torso=(p[23]+p[24])*.5-shoulders;
                            double span=(p[11]-p[12]).Length;
                            if(span>1&&torso.Length>.48*span&&bone.Unit.Dot(torso.Unit)>.88){
                                limb.SleeveOrigin=shoulders;
                                limb.SleeveNormal=torso.Unit.Normal*(1/span);
                            }
                        }
                        if(CoveredForearm(a,b)){
                            // With no visible gap between an opaque cuff
                            // and the elbow, keep this section anchored.
                            limb.LowerJoint=bone.Y<.25*bone.Length?.08:.265;
                            FitPaleSleeve(limb,a,b);
                        }
                    }
                }
#endif
            }

            internal List<Influence> Build()
            {
                V shoulder = (p[11] + p[12]) * .5, hip = (p[23] + p[24]) * .5;
                V spine = hip - shoulder, down = spine.Unit;
                double trunk = spine.Length, breadth = (p[11] - p[12]).Length;
                double pelvis = (p[23] - p[24]).Length;
                if (pose.Torso)
                    WidthChange(0, shoulder + spine * .05, spine, breadth * .52, breadth * .73, trunk * .45, .46);
                else
                    WidthChange(0, shoulder, (p[11] - p[12]).Normal, breadth * .52, breadth * .73, breadth * .39, .46);
                if (amount[2] != 0 && trunk > 1 && breadth > 1)
                    Waist = new WaistContour(shoulder, spine, breadth, pelvis, amount[2], p, pose, Extent, source);
                WidthChange(3, shoulder + spine * .81, spine, pelvis * .6, breadth * .72, trunk * .35, .48);
                WidthChange(4, hip + spine * .07, spine, pelvis * .67, breadth * .8, trunk * .45, .47);
#if !STABLE
                if(!pose.Legacy&&(amount[1]!=0||amount[12]!=0||amount[13]!=0))shirtPanel=HasShirtPanel();
                if(!pose.Legacy&&(amount[5]!=0||amount[6]!=0||amount[7]!=0||amount[8]!=0||amount[14]!=0||amount[15]!=0)){
                    support=FindLegSupport(source,pose,p);
                    if(CentreOpening(hip,breadth)){
                        V bottom=pose.HasBone(25,27)&&pose.HasBone(26,28)?
                            (p[27]+p[28])*.5:(p[25]+p[26])*.5;
                        V axis=(bottom-hip).Unit;
                        if(axis.Y>.86)drop=new CentralDrop{Origin=hip,Axis=axis,Span=breadth};
                    }
                }
                bool hemPair = ShapeBelowHem(breadth);
#endif
                for (int side = 0; side < 2; side++)
                {
                    double lift = p[11 + side].X >= shoulder.X ? 1 : -1;
                    Add(10, p[11 + side], (p[11]-p[12]).Normal, breadth*.41, breadth*.53,
                        0, new V(0,lift*breadth*.072));
                    Limb(1, 11 + side, 13 + side, breadth * .14, breadth * .25, .54);
                    Limb(1, 13 + side, 15 + side, breadth * .105, breadth * .18, .41);
                    Limb(12 + side, 11 + side, 13 + side, breadth * .14, breadth * .25, .56);
                    Limb(12 + side, 13 + side, 15 + side, breadth * .105, breadth * .18, .39);
                    Limb(5, 23 + side, 25 + side, pelvis * .26, breadth * .32, .55);
                    Limb(14 + side, 23 + side, 25 + side, pelvis * .26, breadth * .32, .55);
#if !STABLE
                    if (!hemPair)
#endif
                        Limb(6, 25 + side, 27 + side, pelvis * .17, breadth * .22, .56);
                    if (!pose.Legacy && !(pose.HasBone(23 + side, 25 + side) && pose.HasBone(25 + side, 27 + side))) continue;
                    V h = p[23 + side], knee = p[25 + side], ankle = p[27 + side];
                    V leg = ankle - h, axis = leg.Unit;
                    V aligned = h + axis * (knee - h).Dot(axis);
                    V correction = knee - aligned;
                    double distance = correction.Length, limit = leg.Length * .065;
                    if (distance > limit) correction = correction * (limit / distance);
                    Add(7, knee, leg, breadth * .42, leg.Length * .40, 0, correction * .72);
                }
                V feet = (p[27] + p[28]) * .5, legAxis = feet - hip;
                Add(8, hip, legAxis, Math.Max(breadth, pelvis) * 1.05, legAxis.Length * .96,
                    0, legAxis.Unit * (legAxis.Length * .075));
                Add(9, shoulder + spine * .66, spine, breadth * .90, trunk * .74, 0, down * (trunk * .09));
                Add(11, shoulder-spine*.12, spine, breadth*.95, trunk*1.10, 0, new V(-breadth*.085,0));
                return fields;
            }
        }

        private sealed class Field
        {
            internal readonly BodyGeometry Pose;
            internal int Nx, Ny;
            internal double Sx, Sy, ReachY;
            internal V[] Deltas, BaseDeltas;
            internal WaistContour NarrowWaist;
            internal readonly bool[] OccludedWaist = new bool[2];
            internal bool WaistOnly;
            internal int FirstMovingRow, EndMovingRow;
            internal int[] LeftMoving,RightMoving;
#if !STABLE
            // Limit distance locally near a hard silhouette
            // instead of capping the whole leg at its steepest boundary.
            private void TaperLift(V[] lift,double range)
            {
                double xStep=.23*range*Sx,yStep=.23*range*Sy;
                for(int direction=1;direction>=-1;direction-=2){
                    int start=direction>0?0:lift.Length-1;
                    for(int i=start;i>=0&&i<lift.Length;i+=direction){
                        double original=lift[i].Length,limit=original;
                        if(original<=0)continue;
                        if(direction>0?i%Nx>0:i%Nx<Nx-1)
                            limit=Math.Min(limit,lift[i-direction].Length+xStep);
                        if(direction>0?i>=Nx:i<lift.Length-Nx)
                            limit=Math.Min(limit,lift[i-direction*Nx].Length+yStep);
                        if(limit<original)lift[i]=lift[i]*(limit/original);
                    }
                }
            }
#endif
            internal Field(int width, int height, BodyGeometry pose, Anatomy anatomy, CancellationToken cancel)
            {
                Pose = pose;
                var bases = anatomy.Build();
                NarrowWaist = anatomy.UsesWaistGuard ? anatomy.Waist : null;
                WaistOnly = NarrowWaist != null && bases.Count == 0;
                int longest = Math.Max(width, height);
                Nx = Math.Max(2, (int)Math.Ceiling(320.0 * width / longest));
                Ny = Math.Max(2, (int)Math.Ceiling(320.0 * height / longest));
                Sx = (double)(width - 1) / (Nx - 1); Sy = (double)(height - 1) / (Ny - 1);
                Deltas = new V[Nx * Ny];
                if (NarrowWaist != null && !WaistOnly) BaseDeltas = new V[Deltas.Length];
                double range=anatomy.WaistRange;
                double limit = Math.Min(width, height) * .05 * range;
#if !STABLE
                double liftRange=anatomy.LiftRange;
                double liftLimit=Math.Min(Math.Min(width,height)*.05,anatomy.LiftLimit)*liftRange;
                var lift=liftRange>0?new V[Deltas.Length]:null;
                var lifts=lift==null?null:bases.Where(field=>field.ChestDepth.Length>0).ToArray();
                if(lift!=null)bases.RemoveAll(field=>field.ChestDepth.Length>0);
#endif
                int firstMoving=Ny, lastMoving=-1;
                if(WaistOnly){LeftMoving=Enumerable.Repeat(Nx,Ny).ToArray();RightMoving=Enumerable.Repeat(-1,Ny).ToArray();}
                for (int y = 0; y < Ny; y++)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (WaistOnly && !NarrowWaist.CoversGridRow(y * Sy,width)) continue;
                    for (int x = 0; x < Nx; x++)
                    {
                        V q = new V(x * Sx, y * Sy);
                        // The waist-only field never uses the segmentation weight at
                        // lattice nodes. The destination and donor are still verified.
                        double probability = WaistOnly ? 0 : BodyAssets.Probability(pose.Mask, (q.X + .5) / width, (q.Y + .5) / height);
                        if (anatomy.Waist == null && probability <= .042) continue;
                        if (probability > .042 && pose.OtherPeople != null)
                        {
                            double other = BodyAssets.Probability(pose.OtherPeople, (q.X + .5) / width, (q.Y + .5) / height);
                            probability *= 1 - Smooth(other / .042);
                        }
                        V shift = new V();
                        if (probability > .042)
                        {
#if !STABLE
                            // Keep the lift separate so adding a one-point arm
                            // edit cannot remove the leg-length taper.
                            if(lift!=null){
                                V delta=new V();
                                foreach(var field in lifts)delta+=field.Delta(q);
                                double length=delta.Length;
                                if(length>liftLimit)delta=delta*(liftLimit/length);
                                lift[y*Nx+x]=delta*Smooth((probability-.042)/.66);
                            }
#endif
                            foreach (Influence field in bases) shift = shift + field.Delta(q);
                            double originalMovement = shift.Length;
                            if (originalMovement > limit) shift = shift * (limit / originalMovement);
                            shift = shift * Smooth((probability - .042) / .66);
                        }
                        // The contour has its own smooth taper around the shirt. Clipping it to
                        // the coarse mask here would cap the entire mesh at a fraction of a pixel.
                        // Destination and donor ownership are checked at full resolution below.
                        if (BaseDeltas != null) BaseDeltas[y * Nx + x] = shift;
                        if (anatomy.Waist != null)
                        {
                            shift = shift + anatomy.Waist.Delta(q);
                            double movement = shift.Length;
                            if (movement > limit) shift = shift * (limit / movement);
                        }
                        Deltas[y * Nx + x] = shift;
                        if (WaistOnly && (shift.X!=0 || shift.Y!=0))
                        {
                            firstMoving=Math.Min(firstMoving,y);
                            lastMoving=y;
                            LeftMoving[y]=Math.Min(LeftMoving[y],x);RightMoving[y]=x;
                        }
                    }
                }
                FirstMovingRow=WaistOnly ? Math.Max(0,(int)Math.Floor((firstMoving-1)*Sy)-1) : 0;
                EndMovingRow=WaistOnly ? Math.Min(height,(int)Math.Ceiling((lastMoving+1)*Sy)+2) : height;
#if !STABLE
                if(lift!=null){
                    TaperLift(lift,liftRange);
                    for(int i=0;i<Deltas.Length;i++){
                        Deltas[i]+=lift[i];
                        double length=Deltas[i].Length;
                        if(length>limit)Deltas[i]=Deltas[i]*(limit/length);
                        if(BaseDeltas!=null)BaseDeltas[i]+=lift[i];
                    }
                }
#endif
                // Bound both gradient columns for each bilinear cell. The inverse map cannot fold the image.
                double gx = 0, gy = 0;
                int gradientStart=WaistOnly ? Math.Max(0,firstMoving-1) : 0;
                int gradientEnd=WaistOnly ? lastMoving+1 : Ny;
                for (int y = gradientStart; y < gradientEnd; y++)
                    for (int x = 0; x < Nx; x++)
                    {
                        int i = y * Nx + x;
                        if (x + 1 < Nx) gx = Math.Max(gx, (Deltas[i + 1] - Deltas[i]).Length / Sx);
                        if (y + 1 < Ny) gy = Math.Max(gy, (Deltas[i + Nx] - Deltas[i]).Length / Sy);
                    }
                double bound = Math.Sqrt(gx * gx + gy * gy), scale = bound > .78*range ? .78*range / bound : 1;
                for (int i = gradientStart*Nx; i < gradientEnd*Nx; i++)
                {
                    Deltas[i] = Deltas[i] * scale;
                    if (BaseDeltas != null) BaseDeltas[i] = BaseDeltas[i] * scale;
                    ReachY = Math.Max(ReachY, Math.Abs(Deltas[i].Y));
                }
            }
        }

        public static BitmapSource Apply(BitmapSource oriented, IDictionary<string, double> values, CancellationToken cancel,LocalEdits.Stroke[] draftMarks=null)
        {
            var masks=LocalEdits.ViewportMask(values);
            return Apply(oriented,values,cancel,draftMarks,masks==null?null:masks.areas);
        }
        internal static BitmapSource Apply(BitmapSource oriented, IDictionary<string, double> values, CancellationToken cancel,LocalEdits.Stroke[] draftMarks,LocalEdits.AreaMark[] areas)
        {
            var image=ApplyDetected(oriented,values,cancel,draftMarks,areas);
#if !STABLE
            if(areas!=null&&areas.Any(m=>m.WaistContour&&((LocalEdits.ContourMark)m).amount>0))
                image=ApplyDrawnWaist(image,areas,draftMarks??LocalEdits.Read(values),cancel);
            if(areas!=null&&areas.Any(m=>m.ShoulderLevel))image=ApplyDrawnShoulders(image,areas,draftMarks??LocalEdits.Read(values),cancel);
#endif
            return image;
        }
        private static BitmapSource ApplyDetected(BitmapSource oriented, IDictionary<string, double> values, CancellationToken cancel,LocalEdits.Stroke[] draftMarks,LocalEdits.AreaMark[] areas)
        {
            if (oriented == null) throw new ArgumentNullException("oriented");
            if (values == null || oriented.PixelWidth < 3 || oriented.PixelHeight < 3) return oriented;
            if (!Active(values)) return oriented;
            BodyScene scene = BodyAssets.ResolveScene(values);
            if (scene == null) throw new InvalidOperationException("请先识别这张照片中的人物。");
            BodyAssets.RequireAvailable(scene, values);
            int width = oriented.PixelWidth, height = oriented.PixelHeight;
            var fields = new List<Field>();
#if !STABLE
            var profiles = new List<ProfileExtension>();
            HeightEdit heightEdit=null;
#endif
            var surface = new List<SurfaceAdjustment>();
            var surfacePeople=new List<int>();
            for (int person = 0; person < scene.Subjects.Length; person++)
            {
                var amounts = new double[Keys.Length];
                for (int i = 0; i < Keys.Length; i++)
                {
                    double value;
                    if (values.TryGetValue(PersonKeys[person, i], out value)) amounts[i] = Math.Max(-1, Math.Min(1, value / 100));
                }
                if (amounts.All(value => value == 0)) continue;
                BodyGeometry pose = scene.Subjects[person];
#if !STABLE
                if (amounts[18] > 0) profiles.Add(new ProfileExtension(pose,width,height,amounts[18]));
                amounts[18] = 0;
                if (amounts[19] > 0) heightEdit=new HeightEdit(pose,height,amounts[19]);
                amounts[19] = 0;
#endif
                if (amounts[16] != 0 || amounts[17] != 0)
                {
                    surface.Add(new SurfaceAdjustment(pose,width,height,amounts[16],amounts[17]));
                    surfacePeople.Add(person);
                }
                amounts[16] = amounts[17] = 0;
                if (amounts.Any(value=>value!=0))
                    fields.Add(new Field(width, height, pose, new Anatomy(pose, width, height, amounts, oriented), cancel));
            }
            var marks = draftMarks??LocalEdits.Read(values);
            Func<int, int, double> protect = marks != null && marks.Any(mark => mark.kind == "protect") ?
                LocalEdits.RepairCoverage(width, height, marks, true, cancel) : null;
            BitmapSource source = oriented;
            if (source.Format != PixelFormats.Rgba64)
                source = new FormatConvertedBitmap(source, PixelFormats.Rgba64, null, 0);
            var guard=areas!=null&&areas.Any(m=>m.kind!="redactRect")?new BodyGuard(areas,width,height,protect,cancel):null;
            if (surface.Count>0)
            {
                var set=LocalEdits.ViewportMask(values);
                for(int i=0;i<surface.Count;i++)
                    surface[i].Prepare(source,LocalEdits.BodyClothCoverage(set,surfacePeople[i],width,height,cancel));
                source=ApplySurface(source,surface,protect,guard,cancel);
            }
#if !STABLE
            if (profiles.Count > 0) source = ApplyProfiles(source, profiles, protect, guard, cancel);
#endif
            if(fields.Count>0)source=Resample(source, fields, protect, guard, cancel);
#if !STABLE
            if(heightEdit!=null)source=ApplyHeight(source, heightEdit, protect, guard, cancel);
#endif
            return source;
        }

        private static bool OccupiedByOther(BodyGeometry pose, double x, double y)
        {
            return pose.OtherPeople != null && BodyAssets.Probability(pose.OtherPeople, x, y) >= .042;
        }

        private static bool OtherSample(BodyGeometry pose, double x, double y, int width, int height)
        {
            if (pose.OtherPeople == null) return false;
            int left = (int)x, top = (int)y;
            double u = (left + .5) / width, v = (top + .5) / height;
            if (OccupiedByOther(pose, u, v)) return true;
            bool right = x > left && left + 1 < width, down = y > top && top + 1 < height;
            return (right && OccupiedByOther(pose, u + 1.0 / width, v)) ||
                (down && OccupiedByOther(pose, u, v + 1.0 / height)) ||
                (right && down && OccupiedByOther(pose, u + 1.0 / width, v + 1.0 / height));
        }

        private static double Luma(ushort[] rows, int i)
        {
            return (rows[i] * .2126 + rows[i + 1] * .7152 + rows[i + 2] * .0722) / 65535;
        }

        // A single line of an exposed garment edge. End the texture strip at the next
        // foreground or strong colour boundary, e.g. an arm, door jamb or railing.
        private sealed class WaistEdge
        {
            internal int FirstOutside, CleanLength, Side;
            internal double Confidence;
            internal double SmoothOutside;

            // A bag carried on a bent forearm can be labelled as background. A narrow
            // strip of bag leather must never be reflected into newly exposed pixels.
            internal static void ProtectHeldObject(BitmapSource image, Field field, int arm)
            {
                BodyGeometry pose = field.Pose;
                if (!pose.HasBone(13 + arm, 15 + arm)) return;
                int w = image.PixelWidth, h = image.PixelHeight;
                Func<int, V> point = i => new V(pose.Points[i].X * w, pose.Points[i].Y * h);
                V shoulder = (point(11) + point(12)) * .5, hip = (point(23) + point(24)) * .5;
                V elbow = point(13 + arm), wrist = point(15 + arm), spine = hip - shoulder;
                double breadth = (point(11) - point(12)).Length;
                if (spine.Y < .65 * spine.Length || elbow.Y < shoulder.Y + .32 * spine.Y ||
                    wrist.Y > elbow.Y - .12 * spine.Y) return;
                int side = elbow.X < shoulder.X ? -1 : 1;
                var row = new ushort[w * 4];
                int votes = 0;
                foreach (double t in new[] { .48, .54, .60, .66, .72 })
                {
                    V centre = shoulder + spine * t;
                    int y = (int)centre.Y, x = (int)centre.X;
                    if (y < elbow.Y - breadth * .1 || y < 0 || y >= h) continue;
                    int d = 0;
                    for (; d < breadth && x >= 0 && x < w; d++, x += side)
                        if (BodyAssets.Probability(pose.Mask, (x + .5) / w, (y + .5) / h) < .46) break;
                    if (d >= breadth || x < 0 || x >= w) continue;
                    if (x < Math.Min(wrist.X, elbow.X) - .30 * breadth || x > Math.Max(wrist.X, elbow.X) + .30 * breadth) continue;
                    int near = x + side * (int)(breadth * .10), far = x + side * (int)(breadth * .82);
                    int radius = Math.Max(1, (int)(breadth * .025));
                    if (Math.Min(near, far) < radius || Math.Max(near, far) >= w - radius) continue;
                    image.CopyPixels(new Int32Rect(0, y, w, 1), row, w * 8, 0);
                    int lo = int.MaxValue, hi = int.MinValue;
                    for (int c = 0; c < 3; c++)
                    {
                        int delta = 0;
                        for (int k = -radius; k <= radius; k++)
                            delta += row[(near + k) * 4 + c] - row[(far + k) * 4 + c];
                        lo = Math.Min(lo, delta); hi = Math.Max(hi, delta);
                    }
                    // Chroma rejects lighting gradients on a single wall.
                    if ((hi - lo) / ((2 * radius + 1) * 65535.0) > .085) votes++;
                }
                if (votes >= 3) field.OccludedWaist[side < 0 ? 0 : 1] = true;
            }

            private static double ColourDistance(ushort[] input, int i, double[] sample)
            {
                double r = input[i] - sample[0], g = input[i + 1] - sample[1], b = input[i + 2] - sample[2];
                return (Math.Max(Math.Max(Math.Abs(r - g), Math.Abs(g - b)), Math.Abs(r - b)) +
                    .35 * Math.Max(Math.Max(Math.Abs(r), Math.Abs(g)), Math.Abs(b))) / 65535;
            }

            internal static WaistEdge Trace(BodyGeometry pose, ushort[] input, int w, int h, int first,
                int y, double centre, double reach, int side)
            {
                int start = (int)Math.Round(centre);
                if (start < 2 || start >= w - 2) return null;
                int limit = Math.Min((int)reach, side > 0 ? w - 3 - start : start - 2);
                double v = (y + .5) / h;
                int crossing = 0;
                for (int d = 1; d < limit; d++)
                    if (BodyAssets.Probability(pose.Mask, (start + side * d + .5) / w, v) < .46) { crossing = d; break; }
                if (crossing < 4) return null;
                int tolerance = Math.Max(3, (int)Math.Ceiling(w * 1.4 / BodyAssets.MaskSide));
                int row = (y - first) * w * 4, edge = start + crossing * side;
                // Use the local exterior colour to distinguish the real outline from
                // the much stronger internal transitions of a check or houndstooth.
                var background = new double[3];
                var samples = new ushort[5];
                for (int c = 0; c < 3; c++)
                {
                    for (int k = 0; k < samples.Length; k++)
                    {
                        int d = Math.Min(limit, crossing + tolerance + k - 2);
                        samples[k] = input[row + (start + side * d) * 4 + c];
                    }
                    Array.Sort(samples);
                    background[c] = samples[2];
                }
                double best = 0;
                for (int d = Math.Max(4, crossing - tolerance); d <= Math.Min(limit - 3, crossing + tolerance); d++)
                {
                    int x = start + side * d, i = row + x * 4;
                    // Compare two three-pixel means. This favours a sustained clothing/wall
                    // transition over a single bright thread or a narrow background line.
                    double score = 0;
                    for (int c = 0; c < 3; c++)
                    {
                        int delta = 0;
                        for (int k = 0; k < 3; k++)
                            delta += input[i + side * k * 4 + c] - input[i - side * (k + 1) * 4 + c];
                        score = Math.Max(score, Math.Abs(delta) / (3.0 * 65535));
                    }
                    double garment = 0, exterior = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        garment += ColourDistance(input, i - side * (k + 1) * 4, background);
                        exterior += ColourDistance(input, i + side * k * 4, background);
                    }
                    score = (.18 * score + Math.Max(0, garment - exterior) / 3) / (1 + 7 * exterior);
                    score /= 1 + .9 * Math.Abs(d - crossing) / tolerance;
                    if (score > best && score >= .006) { best = score; edge = x; }
                }
                int clean = 0, previous = row + edge * 4;
                double lowest = 1;
                int available = Math.Min((int)(reach * .25) + 4, side > 0 ? w - 1 - edge : edge);
                for (int d = 1; d <= available; d++)
                {
                    int x = edge + side * d, index = row + x * 4;
                    double probability = BodyAssets.Probability(pose.Mask, (x + .5) / w, v);
                    lowest = Math.Min(lowest, probability);
                    if (OccupiedByOther(pose, (x + .5) / w, v) || probability - lowest > .32) break;
                    if (d >= 3 && (Math.Abs(input[index] - input[previous]) > 5000 ||
                        Math.Abs(input[index + 1] - input[previous + 1]) > 5000 ||
                        Math.Abs(input[index + 2] - input[previous + 2]) > 5000)) break;
                    previous = index;
                    clean = d;
                }
                // Stay still as the shirt merges with an arm. The visible gap opens gradually
                // across rows, so its confidence also fades the deformation in gradually.
                double gap = .46;
                for (int d = crossing; d < Math.Min(limit, crossing + reach * .16); d++)
                {
                    double u = (start + d * side + .5) / w;
                    double p = BodyAssets.Probability(pose.Mask, u, v);
                    if (p - gap > .25 || OccupiedByOther(pose, u, v)) break;
                    gap = Math.Min(gap, p);
                }
                double separation = Smooth((.46 - gap) / .42);
                return new WaistEdge { FirstOutside = edge, CleanLength = clean, Side = side, Confidence = separation };
            }

            internal double TextureX(double donorDistance, double inside)
            {
                // Reflect into the immediately adjacent texture. Both ends of the revealed strip
                // meet the original background; no row of the wall is stretched into a flat line.
                double d = Math.Min(donorDistance, Math.Max(0, inside) + 1);
                if (CleanLength < 2) return FirstOutside;
                double span = CleanLength - 1, folded = Math.Max(0, d - 1) % (2 * span);
                return FirstOutside + Side * (1 + Math.Min(folded, 2 * span - folded));
            }
        }

        private static BitmapSource Resample(BitmapSource source, List<Field> fields, Func<int, int, double> protect, BodyGuard guard,
            CancellationToken cancel)
        {
            int w = source.PixelWidth, h = source.PixelHeight, stride = checked(w * 8);
            var output = new WriteableBitmap(w, h, source.DpiX > 0 ? source.DpiX : 96, source.DpiY > 0 ? source.DpiY : 96,
                PixelFormats.Rgba64, null);
            var gx = new int[w]; var fx = new double[w];
            Field layout = fields[0];
            for (int x = 0; x < w; x++)
            {
                double at = x / layout.Sx; gx[x] = Math.Min(layout.Nx - 2, (int)at); fx[x] = at - gx[x];
            }
            int edgeWindow=Math.Max(2,Math.Min(16,(int)Math.Ceiling(h/180.0)));
            int halo = (int)Math.Ceiling(fields.Max(field => field.ReachY)) + edgeWindow+1;
            foreach (Field field in fields)
            {
                if (field.NarrowWaist == null) continue;
                for (int arm = 0; arm < 2; arm++) WaistEdge.ProtectHeldObject(source, field, arm);
            }
            for (int top = 0; top < h; top += 80)
            {
                cancel.ThrowIfCancellationRequested();
                int first = Math.Max(0, top - halo), count = Math.Min(80, h - top), end = Math.Min(h, top + count + halo);
                var input = new ushort[checked((end - first) * w * 4)];
                source.CopyPixels(new Int32Rect(0, first, w, end - first), input, stride, 0);
                var rows = new ushort[checked(count * w * 4)];
                Array.Copy(input, (top - first) * w * 4, rows, 0, rows.Length);
                // Every subject samples the same original tile. Disjoint edits never cause a
                // second interpolation, and overlap is protected even if both people are edited.
                foreach (Field field in fields)
                {
                    if(top>=field.EndMovingRow||top+count<=field.FirstMovingRow)continue;
                    BodyGeometry pose = field.Pose;
                    var edges = field.NarrowWaist == null ? null : new WaistEdge[end - first, 2];
                    if (edges != null) for (int y = first; y < end; y++)
                    {
                        double centre, reach;
                        if (!field.NarrowWaist.Row(y, out centre, out reach)) continue;
                        for (int side = 0; side < 2; side++)
                            if (!field.OccludedWaist[side])
                                edges[y - first, side] = WaistEdge.Trace(pose, input, w, h, first, y, centre, reach, side == 0 ? -1 : 1);
                    }
                    if (edges!=null) for(int row=0;row<end-first;row++)for(int side=0;side<2;side++)
                    {
                        WaistEdge rim=edges[row,side];if(rim==null)continue;
                        double sum=0,weight=0;
                        for(int k=Math.Max(0,row-edgeWindow);k<=Math.Min(end-first-1,row+edgeWindow);k++)
                        {
                            var neighbor=edges[k,side];if(neighbor==null)continue;
                            double t=edgeWindow+1-Math.Abs(k-row);sum+=t*neighbor.FirstOutside;weight+=t;
                        }
                        rim.SmoothOutside=sum/weight;
                    }
                    int left = Math.Max(0, (int)(pose.Left * w)), right = Math.Min(w, (int)Math.Ceiling(pose.Right * w));
                    int y0 = Math.Max(top, (int)(pose.Top * h)), y1 = Math.Min(top + count, (int)Math.Ceiling(pose.Bottom * h));
                    for (int y = Math.Max(y0,field.FirstMovingRow); y < Math.Min(y1,field.EndMovingRow); y++)
                    {
                        if ((y & 7) == 0) cancel.ThrowIfCancellationRequested();
                        double at = y / field.Sy; int gy = Math.Min(field.Ny - 2, (int)at);
                        double fy = at - gy;
                        double waistCentre = 0, waistReach = 0;
                        bool traced = field.NarrowWaist != null && field.NarrowWaist.Row(y, out waistCentre, out waistReach);
                        int begin=left,finish=right;
                        // A bilinear sample reads two nodes on each of the two
                        // adjacent rows. Beyond this union its shift is exactly zero.
                        if(field.WaistOnly){
                            int lo=Math.Min(field.LeftMoving[gy],field.LeftMoving[gy+1]),hi=Math.Max(field.RightMoving[gy],field.RightMoving[gy+1]);
                            begin=Math.Max(left,(int)Math.Floor((lo-1)*field.Sx));
                            finish=Math.Min(right,(int)Math.Ceiling((hi+1)*field.Sx)+1);
                        }
                        for (int x = begin; x < finish; x++)
                        {
                            int grid = gy * field.Nx + gx[x];
                            V upper = field.Deltas[grid] * (1 - fx[x]) + field.Deltas[grid + 1] * fx[x];
                            V lower = field.Deltas[grid + field.Nx] * (1 - fx[x]) + field.Deltas[grid + field.Nx + 1] * fx[x];
                            V shift = upper * (1 - fy) + lower * fy;
                            if (Math.Abs(shift.X) + Math.Abs(shift.Y) < .012) continue;
                            double probability = BodyAssets.Probability(pose.Mask, (x + .5) / w, (y + .5) / h);
                            if (OccupiedByOther(pose, (x + .5) / w, (y + .5) / h)) continue;
                            int side = x < waistCentre ? 0 : 1;
                            WaistEdge rim = edges == null ? null : edges[y - first, side];
                            double inside = rim == null ? 0 : (rim.FirstOutside - x) * rim.Side;
                            // On the exposed side of a concealed arm there is no sleeve
                            // to clone across. Continue the inverse map into a narrow band
                            // outside the garment and let it meet the background smoothly.
                            bool openSide = rim != null && field.NarrowWaist.ConcealedArm[side];
                            double falloff = openSide ? field.NarrowWaist.ExteriorFeather(new V(x, y)) : 1;
                            if (openSide)
                            {
                                double outside=(x-rim.SmoothOutside)*rim.Side;
                                falloff *= Smooth(1 - Math.Max(0,outside)/Math.Max(7,.085*waistReach));
                            }
                            if (probability <= .042 && !(openSide && falloff > 0)) continue;
                            double waistWeight = !traced ? 1 : rim == null || (!openSide && inside < -1) ? 0 : rim.Confidence * falloff;
                            if (rim != null && inside >= -1)
                            {
                                // Lower confidence before a gap closes, on both sides of the
                                // last visible row. Keep the measured fabric boundary itself.
                                var above = edges[Math.Max(0, y - first - 3), side];
                                var below = edges[Math.Min(end - first - 1, y - first + 3), side];
                                waistWeight = Math.Min(waistWeight, .5 * waistWeight +
                                    .25 * ((above == null ? 0 : above.Confidence) + (below == null ? 0 : below.Confidence)));
                            }
#if !STABLE
                            if(waistWeight<1&&probability>.65&&field.NarrowWaist!=null&&field.NarrowWaist.HasOpening)
                                waistWeight=Math.Max(waistWeight,field.NarrowWaist.OpeningWeight(new V(x,y)));
                            if(field.NarrowWaist!=null&&field.NarrowWaist.LowerHem!=null&&field.NarrowWaist.LowerHem.Covers(y))
                                waistWeight*=field.NarrowWaist.LowerHem.ClothAt(x,y,input,((y-first)*w+x)*4);
#endif
                            if (waistWeight < 1)
                            {
                                V other = new V();
                                if (field.BaseDeltas != null)
                                {
                                    upper = field.BaseDeltas[grid] * (1 - fx[x]) + field.BaseDeltas[grid + 1] * fx[x];
                                    lower = field.BaseDeltas[grid + field.Nx] * (1 - fx[x]) + field.BaseDeltas[grid + field.Nx + 1] * fx[x];
                                    other = upper * (1 - fy) + lower * fy;
                                }
                                shift = shift * waistWeight + other * (1 - waistWeight);
                                if (Math.Abs(shift.X) + Math.Abs(shift.Y) < .012) continue;
                            }
                            if (rim != null && !field.WaistOnly && (waistWeight == 0 ||
                                field.NarrowWaist.Delta(new V(x, y)).Dot(shift) <= .01)) rim = null;
                            double weight = guard!=null?1-guard.At(x,y):protect==null?1:1-Math.Max(0,Math.Min(1,protect(x,y)));
                            if (rim == null && probability < .65 && x > 0 && x + 1 < w && y > 0 && y + 1 < h)
                            {
                                int i = ((y - first) * w + x) * 4;
                                double edge = Math.Max(Math.Abs(Luma(input, i + 4) - Luma(input, i - 4)),
                                    Math.Abs(Luma(input, i + w * 4) - Luma(input, i - w * 4)));
                                weight *= 1 - Smooth((edge - .095) / .20) * Smooth((.65 - probability) / .40);
                            }
                            if (weight <= 0) continue;
                            double sx = Math.Max(0, Math.Min(w - 1, x + shift.X * weight));
                            double sy = Math.Max(first, Math.Min(end - 1, y + shift.Y * weight));
                            if (rim != null && !openSide)
                            {
                                WaistEdge donor = edges[(int)Math.Round(sy) - first, side];
                                if (donor != null)
                                {
                                    double distance = (sx - donor.FirstOutside) * donor.Side;
                                    if (distance > 1) sx = donor.TextureX(distance, inside);
                                }
                            }
                            if(guard!=null)guard.LimitLine(x,y,ref sx,ref sy);
                            if (OtherSample(pose, sx, sy, w, h)||guard!=null&&guard.SamplesProtected(sx,sy)) continue;
                            int destination = ((y - top) * w + x) * 4;
                            Bilinear(input, w, sx, sy - first, end - first, rows, destination);
                        }
                    }
                }
                output.WritePixels(new Int32Rect(0, top, w, count), rows, stride, 0);
            }
            output.Freeze();
            return output;
        }

        private static void Bilinear(ushort[] input, int w, double x, double y, int rowCount, ushort[] target, int dest)
        {
            int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, w - 1), y1 = Math.Min(y0 + 1, rowCount - 1);
            double dx = x - x0, dy = y - y0, a = (1 - dx) * (1 - dy), b = dx * (1 - dy), c = (1 - dx) * dy, d = dx * dy;
            int i = (y0 * w + x0) * 4, j = (y0 * w + x1) * 4, k = (y1 * w + x0) * 4, l = (y1 * w + x1) * 4;
            double alpha = input[i + 3] * a + input[j + 3] * b + input[k + 3] * c + input[l + 3] * d;
            target[dest + 3] = (ushort)Math.Max(0, Math.Min(65535, alpha + .5));
            if (input[i + 3] != input[j + 3] || input[i + 3] != input[k + 3] || input[i + 3] != input[l + 3])
            {
                if (alpha <= .000001) return;
                a *= input[i + 3] / alpha; b *= input[j + 3] / alpha; c *= input[k + 3] / alpha; d *= input[l + 3] / alpha;
            }
            for (int channel = 0; channel < 3; channel++)
                target[dest + channel] = (ushort)Math.Max(0, Math.Min(65535, input[i + channel] * a +
                    input[j + channel] * b + input[k + channel] * c + input[l + channel] * d + .5));
        }
    }
}
