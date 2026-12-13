using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;

namespace AIPhotoStudio
{
    internal static class PortraitDetailHair
    {
        internal static bool Active(IDictionary<string,double> values){
            return values!=null&&values.Any(p=>p.Value!=0&&p.Key.StartsWith("portrait_p",StringComparison.Ordinal)&&
                p.Key.IndexOf("_hair",StringComparison.Ordinal)>0);
        }
        // Saved immutable mask/mesh pairs can be reused across slider ticks. Unsaved mask drafts may change in place.
        private static readonly ConditionalWeakTable<LocalEdits.MaskSet,Dictionary<FaceMesh,SetMatchHair>> cache=
            new ConditionalWeakTable<LocalEdits.MaskSet,Dictionary<FaceMesh,SetMatchHair>>();
        private static readonly ConditionalWeakTable<LocalEdits.MaskSet,Dictionary<FaceMesh,SetMatchHair>> looseCache=
            new ConditionalWeakTable<LocalEdits.MaskSet,Dictionary<FaceMesh,SetMatchHair>>();
        internal static SetMatchHair Locate(LocalEdits.MaskSet set,PortraitScene scene,int index,bool loose=false)
        {
            if(set==null||scene==null||index<0||index>=scene.Faces.Length||set.sourceHash!=scene.SourceHash||!set.layers.Any(l=>l.kind=="hair"))return null;
            var face=scene.Faces[index];
            if(set.CachedPath==null)return Compute(set,scene,face,loose);
            var found=(loose?looseCache:cache).GetOrCreateValue(set);
            lock(found){SetMatchHair result;if(!found.TryGetValue(face,out result))found[face]=result=Compute(set,scene,face,loose);return result;}
        }
        private static SetMatchHair Compute(LocalEdits.MaskSet set,PortraitScene scene,FaceMesh face,bool loose){
            int w=(int)Math.Max(1,1000*Math.Min(1,face.Aspect)),h=(int)Math.Max(1,1000*Math.Min(1,1/face.Aspect));
            var category=LocalEdits.PortraitHairCoverage(set,w,h);
            return SetMatchHair.Locate(face,scene.Faces,category,"portrait-detail",w,h,loose);
        }
        internal static bool Available(IDictionary<string,double> values,PortraitScene scene,int index){
            return Locate(LocalEdits.ViewportMask(values),scene,index)!=null;
        }
    }
    public static partial class LocalEdits
    {
        internal static byte[] PortraitHairCoverage(MaskSet set,int width,int height)
        {
            var result=new byte[PredictionSide*PredictionSide];
            foreach(var layer in set.layers.Where(l=>l.kind=="hair"&&l.alpha!=null)){
                var g=CoverageGrid(set,layer.slot,width,height,CancellationToken.None,false);
                for(int j=0;j<PredictionSide;j++)for(int i=0;i<PredictionSide;i++){
                    double x=(i+.5)*width/PredictionSide-.5,y=(j+.5)*height/PredictionSide-.5;
                    int at=j*PredictionSide+i;
                    result[at]=Math.Max(result[at],(byte)Math.Round(255*g.At(g.Mask,x,y)*(1-g.At(g.Protect,x,y))));
                }
            }
            return result;
        }
    }
}
