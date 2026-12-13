#if !STABLE
using System;
using System.Windows;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        // Margins for the bridge, tip and length controls only. Keep the
        // existing alar and whole-nose maps independently calibrated.
        private sealed class NasalMargin
        {
            private readonly LidMargin left,right;
            private readonly Point root;
            private readonly Vector axis,down;
            private readonly double tipDepth,lipLine,transition,gap,tilt;
            internal bool Lens;
            internal NasalMargin(Frame frame){
                var p=frame.P;
                left=new LidMargin(p[33],p[133]);right=new LidMargin(p[263],p[362]);
                root=p[168];axis=frame.Axis;down=frame.Down;
                gap=Math.Max(1,(p[133]-p[362]).Length);
                tipDepth=Math.Max(1,Vector.Multiply(p[1]-root,down));
                tilt=Vector.Multiply(p[1]-root,axis)/tipDepth;
                lipLine=Double.MaxValue;
                foreach(int i in new[]{61,40,37,0,267,270,291})
                    lipLine=Math.Min(lipLine,Vector.Multiply(p[i]-root,down));
                lipLine-=Math.Max(1,.009*frame.Breadth);
                transition=Math.Max(2,.34*tipDepth);
            }
            internal double At(Point p){
                double y=Vector.Multiply(p-root,down);
                double weight=Fade((lipLine-y)/transition)*left.Weight(p)*right.Weight(p);
                if(weight<=0||!Lens)return weight;
                double t=y/tipDepth;
                double side=Math.Abs(Vector.Multiply(p-root,axis)-tilt*y)/gap;
                return weight*Fade((t-.19)/.23)*(1-Fade((side-.105)/.17)*Fade((1.05-t)/.31));
            }
        }
        // Return to the alar roots gradually on both sides of the upper lip.
        // An oblique mouth can project a lifted smile directly onto the near nostril.
        private sealed class AlarMargin
        {
            private readonly Point a,b;
            private readonly double inner,outer,strength;
            internal AlarMargin(Point left,Point right,double width,double minimum=2,double blend=1){
                a=left;b=right;strength=blend;
                inner=Math.Max(minimum,.09*width);
                outer=inner+Math.Max(1,.17*width);
            }
            internal double At(Point p){
                double d=Math.Min((p-a).LengthSquared,(p-b).LengthSquared);
                if(d>=outer*outer)return 1;
                double clear=d<=inner*inner?0:PortraitRegion.Ease((Math.Sqrt(d)-inner)/(outer-inner));
                return strength==1?clear:1-strength*(1-clear);
            }
        }
        // Work in a mouth-aligned frame. At every column the photographed inner and outer
        // contours move together through one continuous inverse map, even with a tilted smile.
        private sealed class UpperLipBand
        {
            private readonly Point[] outer,inner;
            private readonly double reference,halfGap,clearance,gain,span;
            internal readonly bool Valid;
            internal readonly double Share;
            internal UpperLipBand(Point[] points,Point origin,Vector across,Vector down,double width,double gap,double room,double expansion,double[] v)
            {
                Func<int,Point> project=i=>{
                    Vector p=points[i]-origin;
                    return new Point(Vector.Multiply(p,across),Vector.Multiply(p,down));
                };
                outer=Array.ConvertAll(new[]{61,40,37,0,267,270,291},i=>project(i));
                inner=Array.ConvertAll(new[]{61,80,82,13,312,310,291},i=>project(i));
                span=width;halfGap=gap;clearance=room;
                reference=(inner[2].Y-outer[2].Y+inner[4].Y-outer[4].Y)*.5;
                // A separately sculpted rim no longer follows the photographed centreline.
                // Hand its share back to the seam-anchored scale as the requested handles move.
                Func<string,double> get=k=>PortraitDetailControls.Amount(v,k);
                double smile=.075*get("smile");
                double corner=width*Math.Max(Math.Abs(.107*get("left_mouth_corner")+smile),Math.Abs(.107*get("right_mouth_corner")+smile));
                double height=Math.Max(.12*width,Math.Abs(Vector.Multiply(points[17]-points[0],down)));
                double peak=.16*height*Math.Abs(get("lip_peak"));
                double middle=.24*(points[0]-points[13]).Length*Math.Abs(get("upper_lip_fullness_position"));
                Share=1-PortraitRegion.Ease(Math.Max(corner,Math.Max(peak,middle))/Math.Max(1,.16*reference));
                gain=expansion*Share;
                Valid=reference>1&&room>1;
                for(int i=1;i<outer.Length;i++)
                    if(outer[i].X<=outer[i-1].X||inner[i].X<=inner[i-1].X)Valid=false;
            }
            private static double HeightAt(Point[] edge,double x)
            {
                int i=1;
                while(i<edge.Length-1&&x>edge[i].X)i++;
                Point a=edge[i-1],b=edge[i];
                return a.Y+(b.Y-a.Y)*(x-a.X)/(b.X-a.X);
            }
            internal double Offset(double x,double y)
            {
                double reach=Math.Min(x-outer[0].X,outer[outer.Length-1].X-x);
                if(reach<=0)return 0;
                double top=HeightAt(outer,x),bottom=HeightAt(inner,x),thickness=bottom-top;
                if(thickness<=0)return 0;
                double endFade=PortraitRegion.Ease(reach/(.26*span));
                double lift=gain*reference*endFade*PortraitRegion.Ease(thickness/(.78*reference));
                // Allocate a small share of expansion to the inside only when a real gap
                // is present; a closed smile keeps its contact line.
                double rim=Math.Min(.38*halfGap,.14*thickness)*gain*endFade;
                double targetTop=top-lift,targetBottom=bottom+rim;
                if(y<targetTop){
                    double room=Math.Min(1.7*reference,clearance+targetTop);
                    return room<=0?0:lift*PortraitRegion.Ease(1-(targetTop-y)/room);
                }
                if(y>targetBottom){
                    if(rim<=0)return 0;
                    return -rim*PortraitRegion.Ease(1-(y-targetBottom)/Math.Max(1,halfGap-rim));
                }
                return lift-(lift+rim)*(y-targetTop)/(targetBottom-targetTop);
            }
        }
        private sealed partial class Frame
        {
            // A translation with a short constant-displacement core keeps hairs and edges together.
            // Coordinates and displacement follow the photographed local axis, including head roll.
            private FeatureWarp DetailMove(Point origin,Vector axis,Vector down,double rx,double ry,double across,double vertical,
                bool cheek=false,bool noseMotion=false,AlarMargin alar=null)
            {
                if((across==0&&vertical==0)||rx<1||ry<1)return null;
                Vector move=axis*across+down*vertical;
                return new FeatureWarp{Center=origin+move,Across=axis,Down=down,CoreX=.12*rx,EdgeX=rx,
                    CoreY=.13*ry,EdgeY=ry,TranslateX=-across,TranslateY=-vertical,RespectOutline=cheek,NoseMargin=noseMotion?Nasal:null,Alar=alar};
            }
            private void MoveDetail(Point origin,Vector axis,Vector down,double rx,double ry,double across,double vertical,bool cheek=false,bool band=false,bool noseMotion=false,AlarMargin alar=null)
            {
                var warp=DetailMove(origin,axis,down,rx,ry,across,vertical,cheek,noseMotion,alar);
                if(warp==null)return;
                if(band){
                    HasCheekBands=true;
                    warp.LeftLid=new LidMargin(P[33],P[133]);
                    warp.RightLid=new LidMargin(P[263],P[362]);
                    warp.CheekMargin=new JawMargin(this);
                    // Only the broad, visible cheek has room for a longer roll-off.
                    // Preserve the steeper return on the foreshortened side.
                    double side=Vector.Multiply(Mid(234,454)-P[152],Axis);
                    warp.SoftCheek=Math.Abs(side)>.22*Breadth&&side*Vector.Multiply(origin-Mid(234,454),Axis)>0;
                    int jaw=(origin-P[132]).LengthSquared<(origin-P[361]).LengthSquared?132:361;
                    warp.LobeY=LobeStart(jaw);
                }
                Feature(warp);
            }
            // Match each landmark pair halfway, using the photographed facial midline.
            // Limiting displacement keeps a small bilateral fit from changing identity.
            private void FitIdPair(Point a,Point b,Point center,Vector cross,Vector down,double rx,double ry,double amount)
            {
                double dx=Vector.Multiply(center-Midpoint(a,b),cross);
                double dy=.5*Vector.Multiply(b-a,down);
                dx=Math.Max(-.017*Breadth,Math.Min(.017*Breadth,dx))*amount;
                dy=Math.Max(-.013*Height,Math.Min(.013*Height,dy))*amount;
                // A planar correction should not erase characteristic
                // differences in a smile or in natural resting brow height.
                // Limit the closing motion in either dimension independently.
                double reach=Math.Sqrt(dx*dx/(rx*rx)+dy*dy/(ry*ry));
                double keep=.86/Math.Sqrt(1+reach*reach/.20);
                var first=DetailMove(a,cross,down,rx,ry,dx*keep,dy*keep);
                var next=DetailMove(b,cross,down,rx,ry,dx*keep,-dy*keep);
                if(first!=null){first.Alignment=true;Feature(first);}
                if(next!=null){next.Alignment=true;Feature(next);}
            }
            private static Point Midpoint(Point a,Point b){return a+.5*(b-a);}
            private FeatureWarp[] DetailEyes(FaceMesh mesh,int side,double tilt,double match,Point[] position)
            {
                var result=new FeatureWarp[2];
                Point outer=position[side==0?33:263],inner=position[side==0?133:362];
                double eye=(outer-inner).Length;
                if(mesh.EyeVisible(side)&&tilt!=0){
                    HasEyeGeometry=true;
                    result[0]=DetailMove(outer,Axis,Down,.48*eye,.37*eye,0,-.14*eye*tilt);
                }
                if(match>0&&mesh.LeftOpen&&mesh.RightOpen&&eye>1){
                    double other=(P[side==0?263:33]-P[side==0?362:133]).Length;
                    double rise=(P[side==0?159:386]-P[side==0?145:374]).Length;
                    double opposite=(P[side==0?386:159]-P[side==0?374:145]).Length;
                    // Compare opening relative to eye width; projected widths differ with head yaw.
                    double ratio=(opposite/Math.Max(1,other))/(rise/eye);
                    double scale=Math.Max(-.19,Math.Min(.22,ratio-1))*match;
                    if(Math.Abs(scale)>.002){
                        HasEyeGeometry=true;
                        result[1]=new FeatureWarp{Center=P[side==0?468:473],Across=Axis,Down=Down,
                            CoreX=.48*eye,EdgeX=1.05*eye,CoreY=.5*rise,EdgeY=Math.Max(1.52*rise,.32*eye),ScaleY=1/(1+scale)-1};
                    }
                }
                return result;
            }
            private void BuildDetails(double[] v,FaceMesh mesh)
            {
                Func<string,double> get=k=>PortraitDetailControls.Amount(v,k);
                double symmetry=get("id_face_symmetry");
                if(symmetry>0&&mesh.Available("id_face_symmetry")){
                    Vector midline=P[152]-P[168];midline.Normalize();
                    Vector perpendicular=new Vector(midline.Y,-midline.X);
                    Point center=P[168];HasEyeGeometry=true;
                    FitIdPair(P[468],P[473],center,perpendicular,midline,.155*Breadth,.069*Height,symmetry);
                    FitIdPair(Mid(105,52),Mid(334,282),center,perpendicular,midline,.15*Breadth,.047*Height,symmetry);
                    FitIdPair(P[61],P[291],center,perpendicular,midline,.095*Breadth,.058*Height,symmetry);
                }
                double smile=get("smile");
                bool regular=!mesh.Limited;
                Vector lip=adjusted[291]-adjusted[61];
                double mouth=lip.Length;
                if(mouth<=1){lip=Axis;regular=false;}else lip.Normalize();
                Vector lipDown=new Vector(-lip.Y,lip.X);
                if(Vector.Multiply(lipDown,Down)<0)lipDown=-lipDown;
                double lipHeight=Math.Max(.12*mouth,Math.Abs(Vector.Multiply(P[17]-P[0],lipDown)));
                double nose=(adjusted[327]-adjusted[98]).Length;
                // Place the peaks in the translated lip frame. The open mouth should
                // follow a change in philtrum length as a single rigid patch.
                Point opening=Mid(13,14);
                double lipRoom=Math.Max(1,Vector.Multiply(opening-P[2],lipDown)-.014*mouth);
                double centreRoom=lipRoom-Vector.Multiply(opening-P[0],lipDown);
                double lipShift=regular?Math.Min(.072*mouth,.22*Math.Max(0,centreRoom))*get("philtrum"):0;
                double peak=get("lip_peak");
                AlarMargin alae=(lipShift!=0||peak!=0||smile!=0||get("left_mouth_corner")!=0||get("right_mouth_corner")!=0)?
                    new AlarMargin(P[98],P[327],mouth):null;
                int left=P[468].X<=P[473].X?0:1;
                for(int side=0;side<2;side++){
                    string name=side==left?"left_":"right_";
                    int sign=side==0?-1:1;
                    double tilt=get(name+"eye_tilt"),match=regular?get(side==left?"match_right_eye":"match_left_eye"):0;
                    if(tilt!=0||match>0){
                        var eye=DetailEyes(mesh,side,tilt,match,adjusted);
                        var prior=EyeChanged(side)?DetailEyes(mesh,side,tilt,match,P):null;
                        EyeFeatures(side,eye,prior);
                    }
                    if(!regular)continue;
                    Point browTail=Mid(side==0?70:300,side==0?46:276);
                    Point browHead=Mid(side==0?107:336,side==0?55:285);
                    Point arch=Mid(side==0?105:334,side==0?52:282);
                    Point mid=browTail+.5*(browHead-browTail);
                    double length=(browTail-browHead).Length;
                    Vector along=browHead-browTail;
                    if(length>1){
                        along.Normalize();Vector normal=new Vector(-along.Y,along.X);
                        if(Vector.Multiply(normal,Down)<0)normal=-normal;
                        int firstBrow=features.Count;
                        double height=get(name+"brow_height"),gap=get("brow_spacing");
                        if(height!=0||gap!=0){
                            double rise=-height*.14*length,spread=gap*sign*.10*length;
                            Feature(new FeatureWarp{Center=mid+rise*normal+spread*Axis,Across=Axis,Down=Down,
                                CoreX=.48*length,EdgeX=.85*length,CoreY=.08*length,EdgeY=.45*length,
                                TranslateX=-spread-rise*Vector.Multiply(normal,Axis),TranslateY=-rise*Vector.Multiply(normal,Down)});
                        }
                        MoveDetail(arch,along,normal,.43*length,.33*length,0,-.12*length*get(name+"brow_arch"));
                        MoveDetail(browTail,along,normal,.39*length,.34*length,0,-.16*length*get(name+"brow_tail"));
                        MoveDetail(browTail,along,normal,.49*length,.33*length,-.16*length*get(name+"brow_tail_length"),0);
                        double thickness=get(name+"brow_thickness");
                        if(thickness!=0){
                            // Follow the arch in three sections. Each local scale pivots on the visible hair band.
                            int[] upper=side==0?new[]{63,105,66}:new[]{293,334,296};
                            int[] lower=side==0?new[]{53,52,65}:new[]{283,282,295};
                            for(int i=0;i<upper.Length;i++){
                                double band=Math.Max(.055*length,(P[upper[i]]-P[lower[i]]).Length);
                                Feature(new FeatureWarp{Center=Mid(upper[i],lower[i]),Across=along,Down=normal,
                                    CoreX=.076*length,EdgeX=.30*length,CoreY=.5*band,EdgeY=1.8*band,
                                    ScaleY=InverseScale(thickness,.27)});
                            }
                        }
                        if(features.Count>firstBrow){
                            var boundary=new BrowLidBoundary(this,side,true,1);
                            for(int n=firstBrow;n<features.Count;n++)features[n].EyeSocket=boundary;
                        }
                    }
                    double corner=get(name+"mouth_corner");
                    if((corner!=0||smile!=0)&&mouth>1){
                        Point edge=adjusted[side==0?61:291];
                        // The seam can sit only a few pixels from the far corner
                        // in profile. Use that side's actual span, keeping the
                        // central teeth and the opposite side stationary.
                        double room=Math.Max(1,sign*Vector.Multiply(edge-Mid(13,14),lip));
                        double gap=Math.Abs(Vector.Multiply(P[14]-P[13],lipDown));
                        // Retain the full lip-band transition for small, balanced
                        // openings. Narrow it smoothly when a tooth row is exposed
                        // or the nearer corner is foreshortened in profile.
                        double risk=Math.Max(PortraitRegion.Ease((gap/mouth-.08)/.10),
                            PortraitRegion.Ease((.42-Math.Min(room,mouth-room)/mouth)/.17));
                        double fullX=sign*.052*mouth*smile;
                        double fullY=-mouth*(.107*corner+.075*smile);
                        if(risk==0){
                            MoveDetail(edge,lip,lipDown,.34*mouth,.40*mouth,fullX,fullY,alar:alae);
                        }else{
                            double open=PortraitRegion.Ease((gap/mouth-.045)/.16);
                            double dy=-mouth*(1-.57*open)*(.107*corner+.075*smile);
                            double lift=Math.Min(.13*mouth,.48*room);
                            double dx=sign*Math.Min((.052-.022*open)*mouth,.19*room)*smile;
                            dy=Math.Max(-lift,Math.Min(lift,dy));
                            double noseGap=Vector.Multiply(edge-P[side==0?98:327],lipDown);
                            double upward=noseGap>.29*mouth?Math.Min(.40*mouth,.91*noseGap+dy):.40*mouth;
                            // With teeth visible, keep more of the inner arc fixed.
                            // Most travel belongs to the commissure, not to the molars.
                            double innerLimit=(.58-.30*open)*room+sign*dx;
                            double legacy=1-risk;
                            dx=legacy*fullX+risk*dx;
                            dy=legacy*fullY+risk*dy;
                            Feature(new FeatureWarp{Center=edge+dx*lip+dy*lipDown,Across=lip,Down=lipDown,
                                CoreX=(legacy*.12*.34+risk*.042)*mouth,EdgeX=.34*mouth,
                                InnerEdge=-sign*(legacy*.34*mouth+risk*innerLimit),
                                CoreY=(legacy*.13*.40+risk*.05)*mouth,EdgeY=.40*mouth,
                                UpperEdge=legacy*.40*mouth+risk*upward,Alar=alae,TranslateX=-dx,TranslateY=-dy});
                        }
                    }
                    if(peak!=0&&mouth>1){
                        // Preserve fine peak adjustments on closed lips. Fade into
                        // the seam-aware map as the opening, peak travel or change in
                        // philtrum length grows, before the dental margin is reached.
                        double gap=Math.Abs(Vector.Multiply(P[14]-P[13],lipDown));
                        double blend=Math.Max(PortraitRegion.Ease((gap/mouth-.08)/.10),
                            Math.Max(PortraitRegion.Ease((Math.Abs(peak)-.10)/.25),
                                PortraitRegion.Ease(Math.Abs(lipShift)/(.014*mouth))));
                        Point bow=P[side==0?37:267];
                        if(blend<1)
                            MoveDetail(bow,lip,lipDown,.13*mouth,.43*lipHeight,0,-.16*lipHeight*peak*(1-blend));
                        double thickness=Vector.Multiply(P[side==0?82:312]-bow,lipDown);
                        double clearance=lipRoom-Vector.Multiply(opening-bow,lipDown)+lipShift;
                        if(blend>0&&thickness>1&&clearance>1){
                            // Apply only to the photographed lip. Leave room for the
                            // joint return of the two handles below the nostrils.
                            double lift=-Math.Min(Math.Min(.16*lipHeight,.033*mouth),Math.Min(.36*thickness,.32*clearance))*peak*blend;
                            Feature(new FeatureWarp{Center=bow+(lipShift+lift)*lipDown,Across=lip,Down=lipDown,
                                CoreX=.012*mouth,EdgeX=.19*mouth,CoreY=.06*thickness,
                                UpperEdge=Math.Min(.43*lipHeight,clearance+lift),
                                EdgeY=Math.Min(.43*lipHeight,.83*thickness-lift),Alar=alae,TranslateY=-lift});
                        }
                    }
                    Point cheek=P[side==0?205:425];
                    MoveDetail(cheek,Axis,Down,.185*Breadth,.115*Height,0,-.014*Height*smile,true,alar:alae);
                    MoveDetail(Mid(side==0?116:345,side==0?123:352),Axis,Down,.19*Breadth,.12*Height,0,-.009*Height*smile,true,alar:alae);
                    MoveDetail(P[side==0?127:356],Axis,Down,.17*Breadth,.17*Height,sign*.045*Breadth*get(name+"temple"),0,true,true);
                    MoveDetail(Mid(side==0?234:454,side==0?93:323),Axis,Down,.235*Breadth,.145*Height,
                        sign*.049*Breadth*get(name+"cheekbone"),0,true,true);
                    MoveDetail(Mid(side==0?132:361,side==0?58:288),Axis,Down,.24*Breadth,.17*Height,
                        sign*.054*Breadth*get(name+"cheek_width"),0,true,true);
                    MoveDetail(Mid(side==0?58:288,side==0?205:425),Axis,Down,.22*Breadth,.17*Height,
                        sign*.012*Breadth*get(name+"cheek_lift"),-.036*Height*get(name+"cheek_lift"),true,true);
                }
                if(!regular)return;
                double perspective=get("selfie_perspective");
                if(perspective>0){
                    // Approximate the near-camera enlargement of the projecting central face with
                    // a compact radial inverse map. The face outline, shoulders and frame stay fixed.
                    Vector delta=P[1]-Mid(234,454);
                    double turn=1-.70*PortraitRegion.Ease((Math.Abs(Vector.Multiply(delta,Axis))/Breadth-.13)/.32);
                    Point fulcrum=Mid(1,4);
                    double baseDepth=Vector.Multiply(P[2]-fulcrum,Down);
                    double lipDepth=Vector.Multiply(Mid(61,291)-fulcrum,Down);
                    Feature(new FeatureWarp{Center=fulcrum,Across=Axis,Down=Down,
                        PerspectiveBase=baseDepth,PerspectiveLip=Math.Max(lipDepth,baseDepth+.095*Height),
                        CoreX=0,CoreY=0,EdgeX=.44*Breadth,EdgeY=.405*Height,ScaleX=.17*perspective*turn,
                        ScaleY=.145*perspective*turn,Radial=true,RespectOutline=true});
                }
                Vector ridge=P[2]-P[168];
                double lengthN=ridge.Length;
                if(lengthN>1&&nose>1){
                    ridge.Normalize();Vector cross=new Vector(ridge.Y,-ridge.X);
                    if(Vector.Multiply(cross,Axis)<0)cross=-cross;
                    double tipMotion=-.12*nose*get("nose_tip");
                    double lengthMotion=.091*lengthN*get("nose_length");
                    if(Nasal!=null&&tipMotion*lengthMotion>0){
                        // Both controls move the tip. Share the coincident
                        // component instead of translating the same peak twice.
                        double share=.38*Math.Min(Math.Abs(tipMotion),Math.Abs(lengthMotion));
                        tipMotion-=Math.Sign(tipMotion)*share;
                        lengthMotion-=Math.Sign(lengthMotion)*share;
                    }
                    MoveDetail(P[1],cross,ridge,.47*nose,.41*nose,0,tipMotion,false,false,true);
                    double tipWidth=get("nose_tip_width");
                    if(tipWidth!=0)Feature(new FeatureWarp{Center=P[4],Across=cross,Down=ridge,CoreX=.15*nose,
                        EdgeX=.54*nose,CoreY=.09*nose,EdgeY=.47*nose,ScaleX=InverseScale(tipWidth,.28),NoseMargin=Nasal});
                    MoveDetail(Mid(1,2),cross,ridge,.89*nose,.60*lengthN,0,lengthMotion,false,false,true);
                    double size=get("nose_size");
                    if(size!=0){
                        Point noseCenter=P[168]+.63*(P[2]-P[168]);
                        double scale=InverseScale(size,.23);
                        double clearance=Math.Min(Vector.Multiply(P[0]-noseCenter,ridge),Math.Min(
                            Vector.Multiply(P[37]-noseCenter,ridge),Vector.Multiply(P[267]-noseCenter,ridge)));
                        double lower=Math.Max(1,Math.Min(.79*lengthN,.92*clearance));
                        // Shorten the bridge while sharing strong tip travel across the underside
                        // of the nose. Only a small shift needs to return across the philtrum.
                        double baseY=Vector.Multiply(P[2]-noseCenter,ridge);
                        double roomBelow=Math.Max(0,clearance-baseY);
                        double tipY=Math.Max(1,Math.Min(baseY-1,Vector.Multiply(P[1]-noseCenter,ridge)));
                        double strong=size<0&&baseY>tipY?PortraitRegion.Ease((-size-.32)/.38):0;
                        double baseTravel=Math.Max(0,Math.Min(scale*baseY,.065*roomBelow));
                        double tipLimit=(baseTravel+.34*(baseY-tipY))/tipY;
                        double verticalScale=scale+strong*(Math.Min(scale,tipLimit)-scale);
                        double belowEyes=.85*lengthN;
                        foreach(int lid in new[]{133,145,153,154,155,362,374,380,381,382})
                            belowEyes=Math.Min(belowEyes,Vector.Multiply(noseCenter-P[lid],ridge)-.085*nose);
                        // Measure projection from the midpoint of the photographed alar roots.
                        // This ratio follows head roll and is symmetric for either facing direction.
                        double eccentricity=Math.Abs(Vector.Multiply(P[1]-AdjustedMid(98,327),Axis))/nose;
                        double profileShare=size<0?PortraitRegion.Ease((eccentricity-.20)/.35):0;
                        Feature(new FeatureWarp{Center=noseCenter,Across=cross,Down=ridge,CoreX=.51*nose,EdgeX=1.23*nose,
                            CoreY=Math.Min(.39*lengthN,.59*lower),EdgeY=lower,UpperEdge=Math.Max(1,belowEyes),
                            ScaleX=scale,ScaleY=verticalScale,NoseTipY=tipY,NoseBaseY=baseY,NoseBaseTravel=baseTravel,NoseBlend=strong,
                            ProfileShare=profileShare});
                    }
                }
                double mouthSize=get("mouth_size");
                if(mouthSize!=0){
                    double scale=InverseScale(mouthSize,.23);
                    Point centre=AdjustedMid(61,291);
                    // Keep the shortened or enlarged upper lip below both
                    // alar roots, even if the head is rolled in the image.
                    double nasalFloor=Math.Min(Vector.Multiply(centre-P[2],lipDown),
                        Math.Min(Vector.Multiply(centre-P[98],lipDown),Vector.Multiply(centre-P[327],lipDown)));
                    double gap=Math.Abs(Vector.Multiply(P[14]-P[13],lipDown));
                    double projection=Math.Abs(Vector.Multiply(opening-centre,lip))/mouth;
                    double oblique=PortraitRegion.Ease((projection-.20)/.14);
                    double open=Math.Max(oblique,PortraitRegion.Ease((gap/mouth-.10)/.042));
                    double upper=Math.Min(1.45*lipHeight,Math.Max(.09*mouth,.88*nasalFloor));
                    Feature(new FeatureWarp{Center=centre,Across=lip,Down=lipDown,CoreX=.51*mouth,EdgeX=1.05*mouth,
                        MouthScaling=true,UpperEdge=1.45*lipHeight+open*(upper-1.45*lipHeight),
                        Alar=oblique>0?new AlarMargin(P[98],P[327],mouth,Math.Min(6.5,.16*mouth),oblique):null,
                        CoreY=.57*lipHeight,EdgeY=1.45*lipHeight,ScaleX=scale,ScaleY=scale});
                }
                for(int row=0;row<2;row++){
                    double position=get(row==0?"upper_lip_fullness_position":"lower_lip_fullness_position");
                    if(position==0)continue;
                    int mid=row==0?0:17,inner=row==0?13:14;double sign=row==0?-1:1;
                    double band=Math.Max(1,(P[mid]-P[inner]).Length);
                    MoveDetail(P[mid],lip,lipDown,.21*mouth,.88*band,0,sign*.24*band*position);
                    foreach(int i in row==0?new[]{40,270}:new[]{91,321}){
                        MoveDetail(P[i],lip,lipDown,.15*mouth,.81*band,0,-sign*.18*band*position);
                    }
                }
                // Translate both lips together for philtrum length; the mouth opening travels with them.
                if(lipShift!=0){
                    Point middle=opening+Vector.Multiply(AdjustedMid(61,291)-opening,lip)*lip;
                    Feature(new FeatureWarp{Center=middle+lipShift*lipDown,Across=lip,Down=lipDown,Alar=alae,
                        CoreX=.51*mouth,EdgeX=.80*mouth,CoreY=.51*lipHeight,EdgeY=1.18*lipHeight,
                        UpperEdge=Math.Min(1.18*lipHeight,lipRoom+lipShift),TranslateY=-lipShift});
                }
            }
        }
    }
}
#endif
