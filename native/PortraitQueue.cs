#if !STABLE
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
namespace AIPhotoStudio {
    public sealed partial class StudioWorkspace {
        // A saved-state review never calls the detector or opens the photo file.
        private static readonly Dictionary<string,string[]> RiskFamilies=new Dictionary<string,string[]>{
            {"皮肤",new[]{"smooth","pigment_dense","pigment_soft","acne_relief","skin_shine"}},
            {"眼睛",new[]{"eye_size","eye_width","eye_spacing","eye_height","eye_size_natural"}},
            {"下颌",new[]{"jaw","jaw_profile","jaw_neck","chin_width","chin_length","double_chin","slim"}},
            {"鼻唇",new[]{"nose_size","nose_width","mouth_width","mouth_size","upper_lip","lower_lip"}},
            {"光线",new[]{"light","selfie_fill","mixed_light_cast"}}
        };
        internal object[] ReviewPortraitRows(string[] ids,CancellationToken token){
            if(ids==null||ids.Length>12||ids.Any(id=>String.IsNullOrEmpty(id)||id.Length>100))throw new ArgumentException("请分组复查照片。");
            var rows=new List<object>();
            foreach(var id in ids.Distinct()){
                token.ThrowIfCancellationRequested();
                try{
                    var values=ValuesFor(id);
                    if(PortraitAssets.Hash(values)==null){rows.Add(new{id,status="none"});continue;}
                    var scene=PortraitAssets.Resolve(values);
                    var faces=scene.Faces.Select((f,i)=>{
                        var risk=RiskFamilies.Where(group=>{
                            var levels=group.Value.Select(s=>{
                                double n;
                                return values.TryGetValue("portrait_p"+(i+1)+"_"+s,out n)?Math.Abs(n):0;
                            }).ToArray();
                            return levels.Max()>=85||levels.Sum()>=135;
                        }).Select(group=>group.Key).ToArray();
                        return new{index=i,partial=f.CroppedCheek||f.CroppedForehead,
                            eyes=(f.EyeVisible(0)?1:0)+(f.EyeVisible(1)?1:0),density=Math.Min(f.Box.w,f.Box.h),
                            keep=scene.KeepMarks!=null&&scene.KeepMarks.Any(p=>p.face==i),extreme=risk};
                    }).ToArray();
                    rows.Add(new{id,status="ok",anchor=scene.GeometryHash,faces});
                }catch(OperationCanceledException){throw;}
                catch(Exception){rows.Add(new{id,status="error"});}
            }
            return rows.ToArray();
        }
    }
}
#endif
