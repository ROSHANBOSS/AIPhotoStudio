#if !STABLE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    public static partial class BodyAssets
    {
        internal static void CheckSleeveCoverage(IDictionary<string,double> values,string path)
        {
            double part;
            if(!values.TryGetValue("body_ref0",out part))return;
            if(part==0 && values["body_ref1"]==0 && values["body_ref2"]==0 && values["body_ref3"]==0 && values["body_ref4"]==0)return;
            BodyScene scene=TryResolveScene(values);
            if(scene==null || scene.SleevesChecked)return;
            string extension=Path.GetExtension(path).ToLowerInvariant();
            if(extension!=".png" && extension!=".jpg" && extension!=".jpeg")return;
            lock(scene)
            {
                if(scene.SleevesChecked)return;
                var candidates=scene.Subjects.Where(p=>p.HasHangingSleeveOutlines()).ToArray();
                if(candidates.Length>0)
                {
                    try
                    {
                        // Bind the colour observation to the original named in the pose asset.
                        // Only lengths of cloth with no contrasting waist edge qualify.
                        if(SourceDigest(path)!=scene.SourceHash)return;
                        var image=Imaging.Render(path,new Dictionary<string,double>(),480);
                        var rgb=new FormatConvertedBitmap(image,PixelFormats.Bgra32,null,0);
                        var pixels=new byte[rgb.PixelWidth*rgb.PixelHeight*4];
                        rgb.CopyPixels(pixels,rgb.PixelWidth*4,0);
                        foreach(var person in candidates)
                            if(person.PlainFabricAcrossArms(pixels,rgb.PixelWidth,rgb.PixelHeight))
                                person.WaistGuide="sleeveOcclusion";
                    }
                    catch(IOException){return;}
                    catch(UnauthorizedAccessException){return;}
                    catch(NotSupportedException){return;}
                    catch(System.IO.FileFormatException){return;}
                }
                scene.SleevesChecked=true;
            }
        }
    }

    internal sealed partial class BodyGeometry
    {
        private static readonly double[] SleeveDepths={.38,.48,.58,.68,.78};

        private double SleeveAxis(int shoulder,double y)
        {
            int start=y<Points[shoulder+2].Y?shoulder:shoulder+2;
            var a=Points[start];var b=Points[start+2];
            return a.X+(b.X-a.X)*(y-a.Y)/(b.Y-a.Y);
        }

        internal bool HasHangingSleeveOutlines()
        {
            if(Legacy || !Torso || !Available[2] || SeatedWaistOccluded)return false;
            double top=(Points[11].Y+Points[12].Y)*.5,hip=(Points[23].Y+Points[24].Y)*.5;
            double breadth=Math.Abs(Points[11].X-Points[12].X),height=hip-top;
            if(height<=0 || breadth<.04)return false;
            for(int sh=11;sh<=12;sh++)
            {
                var upper=Points[sh];var elbow=Points[sh+2];var wrist=Points[sh+4];
                int side=upper.X>Points[23-sh].X?1:-1;
                if(upper.Visibility<.75 || elbow.Visibility<.50 || wrist.Visibility<.36 ||
                    elbow.Y<top+.35*height || wrist.Y<hip || wrist.Y<=elbow.Y+.15*height ||
                    (wrist.X-elbow.X)*side<-.10*breadth)return false;
                int continuousRows=0;
                foreach(double t in SleeveDepths)
                {
                    double y=top+t*height,cx=WaistCentreX(t),arm=SleeveAxis(sh,y);
                    if((arm-cx)*side<.43*breadth)continue;
                    // A gap between the trunk and the arm leaves a visible waist
                    // edge. The first silhouette crossing must be beyond the elbow.
                    double x=cx;int i=0;
                    while(i<48 && BodyAssets.Probability(Mask,x,y)>=.55)
                        x=cx+side*breadth*(++i)/32;
                    double outside=(x-arm)*side/breadth;
                    if(i<48 && outside>.05 && outside<.38)continuousRows++;
                }
                if(continuousRows<4)return false;
            }
            return true;
        }

        private double WaistCentreX(double depth)
        {
            return ((1-depth)*(Points[11].X+Points[12].X)+depth*(Points[23].X+Points[24].X))*.5;
        }

        internal bool PlainFabricAcrossArms(byte[] pixels,int width,int height)
        {
            double breadth=Math.Abs(Points[11].X-Points[12].X);
            // Small or indistinct thumbnails do not establish continuity of the cloth.
            if(breadth*width<42)return false;
            double top=(Points[11].Y+Points[12].Y)*.5,hip=(Points[23].Y+Points[24].Y)*.5;
            for(int sh=11;sh<=12;sh++)
            {
                int side=Points[sh].X>Points[23-sh].X?1:-1;
                int supported=0;
                foreach(double t in SleeveDepths)
                {
                    double y=(1-t)*top+t*hip,start=WaistCentreX(t)+side*.22*breadth;
                    double finish=SleeveAxis(sh,y)+side*.06*breadth;
                    int row=(int)(y*height);
                    if(row<1 || row+1>=height)continue;
                    bool plain=true;
                    for(int c=0;c<3 && plain;c++)
                    {
                        int low=255,high=0;
                        for(int s=0;s<=18;s++)
                        {
                            int col=(int)(width*(start+(finish-start)*s/18));
                            if(col<1 || col+1>=width){plain=false;break;}
                            int sum=0;
                            for(int j=row-1;j<=row+1;j++)
                                for(int i=col-1;i<=col+1;i++)sum+=pixels[4*(j*width+i)+c];
                            int value=sum/9;
                            low=Math.Min(low,value);high=Math.Max(high,value);
                        }
                        if(high>64 || high-low>28)plain=false;
                    }
                    if(plain)supported++;
                }
                if(supported<4)return false;
            }
            return true;
        }
    }
}
#endif
