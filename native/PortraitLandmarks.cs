#if !STABLE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;

namespace AIPhotoStudio
{
    // The detector points and the visibility flags are immutable. Corrections
    // adjust the local deformation frame, never the face axis or detector masks.
    internal static partial class PortraitAssets
    {
        // Two eye corners + pupil per side, alar roots, mouth corners.
        private static readonly int[] Handles={33,133,468,263,362,473,98,327,61,291};
        private const int LandmarkExtra=2+6*10*PortraitControls.MaxFaces;
        private static double Radius(FaceMesh face,int index)
        {
            int start=index<3?0:index<6?3:index<8?6:8;
            int side=start/3;
            if(start<6){
                if(!face.EyeVisible(side)||!face.Available("eye_width"))return 0;
                if(index==start+2&&!(side==0?face.LeftOpen:face.RightOpen))return 0;
            }else if(!face.Available(start==6?"nose_width":"mouth_width"))return 0;
            var v=face.Points[Handles[start]]-face.Points[Handles[start+1]];
            v.X*=face.Aspect;
            return v.Length*(start==8?.12:start==6?.16:index==start+2?.13:.18);
        }
        private static void ValidateHandle(FaceMesh face,int i,Point target)
        {
            if(i<0||i>=Handles.Length||!(target.X>=0&&target.X<=1&&target.Y>=0&&target.Y<=1))
                throw new InvalidDataException("请在原片中修正已显示的定位点。");
            double radius=Radius(face,i);
            if(radius<=0)throw new InvalidDataException("该部位不可用，请先核对可见范围。");
            var delta=target-face.Points[Handles[i]];delta.X*=face.Aspect;
            if(delta.Length>radius+.8*Math.Max(1,face.Aspect)/65535)
                throw new InvalidDataException("修正距离过大。请在圆内微调，或框选补检人物。");
        }

        // PSL9/VSL9 preserve the entire original record, followed by one
        // sorted, bounded table and the original version. Removing the last
        // correction restores the exact automatic asset including all spots.
        private static byte[] AutomaticRecord(byte[] bytes)
        {
            if(bytes[3]!=(byte)'9')return bytes;
            int count=bytes[bytes.Length-2],length=bytes.Length-2-6*count;
            byte version=bytes[bytes.Length-1];
            if(count==0||count>Handles.Length*PortraitControls.MaxFaces||
                length<HeaderBytes+MeshBytes||version<'1'||version>'8')
                throw new InvalidDataException("人脸定位修正记录不完整。");
            byte[] original=new byte[length];
            Buffer.BlockCopy(bytes,0,original,0,length);
            original[3]=version;
            return original;
        }
        private static PortraitScene ReadHandles(byte[] bytes)
        {
            var inner=AutomaticRecord(bytes);
            var scene=Decode(inner,Digest(inner));
            int previous=-1;
            for(int at=inner.Length;at<bytes.Length-2;at+=6){
                int face=bytes[at],i=bytes[at+1],key=face*Handles.Length+i;
                if(face>=scene.Faces.Length||i>=Handles.Length||key<=previous)
                    throw new InvalidDataException("人脸定位修正顺序或数量无效。");
                previous=key;
                var target=new Point(BitConverter.ToUInt16(bytes,at+2)/65535d,BitConverter.ToUInt16(bytes,at+4)/65535d);
                var mesh=scene.Faces[face];
                ValidateHandle(mesh,i,target);
                if(target==mesh.Points[Handles[i]])throw new InvalidDataException("重复的人脸自动定位。");
                if(mesh.Corrections==null)mesh.Corrections=new Dictionary<int,Point>();
                mesh.Corrections.Add(Handles[i],target);
            }
            return scene;
        }
        private static byte[] WriteHandles(byte[] original,PortraitScene scene,int replace=-1,Dictionary<int,Point> revised=null)
        {
            if(replace<0&&!scene.Faces.Any(f=>f.Corrections!=null))return original;
            using(var ms=new MemoryStream())
            using(var writer=new BinaryWriter(ms)){
                writer.Write(original);
                int count=0;
                for(int face=0;face<scene.Faces.Length;face++){
                    var mesh=scene.Faces[face];
                    var points=face==replace?revised:mesh.Corrections;
                    if(points==null)continue;
                    for(int i=0;i<Handles.Length;i++){
                        Point target;
                        if(!points.TryGetValue(Handles[i],out target))continue;
                        ValidateHandle(mesh,i,target);
                        int x=(int)Math.Round(target.X*65535),y=(int)Math.Round(target.Y*65535);
                        if(new Point(x/65535d,y/65535d)==mesh.Points[Handles[i]])continue;
                        writer.Write((byte)face);writer.Write((byte)i);
                        writer.Write((ushort)x);writer.Write((ushort)y);count++;
                    }
                }
                if(count==0)return original;
                writer.Write((byte)count);writer.Write(original[3]);
                var result=ms.ToArray();result[3]=(byte)'9';
                return result;
            }
        }

        // Compare the serialized positions, including an explicit return to
        // automatic. Group bits follow the detector's sides, not image order.
        internal static int ChangedFeatures(FaceMesh before,FaceMesh after)
        {
            int changed=0;
            if(before.Corrections==null&&after.Corrections==null)return changed;
            for(int i=0;i<Handles.Length;i++){
                Point a=new Point(),b=new Point();
                bool hasA=before.Corrections!=null&&before.Corrections.TryGetValue(Handles[i],out a);
                bool hasB=after.Corrections!=null&&after.Corrections.TryGetValue(Handles[i],out b);
                if(hasA!=hasB||(hasA&&a!=b))changed|=i<3?1:i<6?2:i<8?4:8;
            }
            return changed;
        }

        // Locks on an individual feature protect its sampling frame. Shared
        // face/contour locks and unknown controls retain the full guard.
        private static bool MovesLockedFeature(FaceMesh before,FaceMesh after,string suffix,bool sameMesh)
        {
            int delta=ChangedFeatures(before,after);
            if(delta==0)return false;
            if(!sameMesh)return true;
            int left=before.Points[468].X<=before.Points[473].X?1:2;
            switch(suffix){
                case "left_eye_size":case "left_eye_height":case "left_eye_width":
                case "left_eye_tilt":case "left_iris_size":case "match_right_eye":
                    return (delta&left)!=0;
                case "right_eye_size":case "right_eye_height":case "right_eye_width":
                case "right_eye_tilt":case "right_iris_size":case "match_left_eye":
                    return (delta&(3-left))!=0;
                case "eye_width":case "eye_height":case "eye_size":case "eye_spacing":
                case "eye_size_natural":case "eye_detail":case "eye_light":case "sclera":
                    return (delta&3)!=0;
                case "nose_bridge":case "nose_tip":case "nose_length":case "nose_tip_width":
                case "nose_size":case "nose_width":
                    return (delta&4)!=0;
                case "mouth_width":case "mouth_size":case "lips":case "upper_lip":case "lower_lip":
                case "upper_lip_fullness_position":case "lower_lip_fullness_position":case "lip_peak":
                case "left_mouth_corner":case "right_mouth_corner":case "philtrum":case "smile":
                case "teeth":case "teeth_even":case "teeth_yellow":case "gum_show":
                    return (delta&8)!=0;
                default:return true;
            }
        }
        internal static bool HasCorrections(IDictionary<string,double> values)
        {
            var scene=Resolve(values);
            return scene!=null&&scene.Faces.Any(f=>f.Corrections!=null);
        }
        internal static object[] LandmarkPositions(FaceMesh face)
        {
            var result=new List<object>();
            for(int i=0;i<Handles.Length;i++){
                double radius=Radius(face,i);if(radius<=0)continue;
                int key=Handles[i];Point auto=face.Points[key],p;
                if(face.Corrections==null||!face.Corrections.TryGetValue(key,out p))p=auto;
                result.Add(new{index=i,x=p.X,y=p.Y,autoX=auto.X,autoY=auto.Y,rx=radius/face.Aspect,ry=radius});
            }
            return result.ToArray();
        }
        internal static Dictionary<string,double> CorrectLandmarks(IDictionary<string,double> values,int face,
            Dictionary<int,Point> selected,IEnumerable<string> locks,PersonDetectionDraft draft)
        {
            var scene=Resolve(values);
            if(scene==null||face<0||face>=scene.Faces.Length)throw new InvalidOperationException("请重新选择要修正的人脸。");
            var mesh=scene.Faces[face];
            var revised=new Dictionary<int,Point>();
            foreach(var item in selected){
                ValidateHandle(mesh,item.Key,item.Value);
                revised.Add(Handles[item.Key],item.Value);
            }
            var bytes=WriteHandles(AutomaticRecord(Read(values)),scene,face,revised);
            var hash=Digest(bytes);
            if(hash==Hash(values))return BodyAssets.Patch(hash,"portrait_ref");
            var updated=new Lazy<FaceMesh>(()=>Decode(bytes,hash).Faces[face]);
            if(locks.Any(key=>key.StartsWith("portrait_ref",StringComparison.Ordinal)||
                PortraitControls.Index(key)==face&&MovesLockedFeature(mesh,updated.Value,PortraitControls.Suffix(key),true)))
                throw new InvalidOperationException("所选人物有锁定的参数。请先核对锁定状态。");
            return Store(bytes,hash,draft);
        }
    }

    internal sealed partial class StudioBridge
    {
        private async Task<object> PortraitLandmarks(Dictionary<string,object> args)
        {
            Selected(args);
            string id=TextOf(args,"id"),path=work.PathFor(id);
            var values=work.ValuesFor(id);int index=PortraitIndex(args,values);
            var scene=PortraitAssets.Resolve(values);
            if(scene==null||index<0)throw new InvalidOperationException("请先选择要修正的人脸。");
            long revision=Convert.ToInt64(args["revision"]);
            await Task.Run(()=>PortraitAssets.ValidateFile(path,values,true),closing.Token);
            var image=await Render(path,work.NeutralFor(id,path,revision),1600);
            var frame=Map(await EncodePreview(image));
            Selected(args);
            var face=scene.Faces[index];
            return new {image=frame["image"],width=image.PixelWidth,height=image.PixelHeight,mesh=PortraitAssets.Hash(values),
                leftFirst=face.Points[468].X<=face.Points[473].X,box=face.Box,points=PortraitAssets.LandmarkPositions(face)};
        }
        private object SavePortraitLandmarks(Dictionary<string,object> args)
        {
            var doc=Selected(args);string id=TextOf(args,"id");
            var values=work.ValuesFor(id);int index=PortraitIndex(args,values);
            if(index<0||TextOf(args,"mesh")!=PortraitAssets.Hash(values))
                throw new InvalidOperationException("人脸已改变，请重新修正定位。");
            object input;
            if(!args.TryGetValue("points",out input)||!(input is IEnumerable)||input is string)
                throw new ArgumentException("请选择有效的五官定位点。");
            var points=new Dictionary<int,Point>();
            foreach(var item in (IEnumerable)input){
                var row=item as IDictionary<string,object>;
                if(row==null||row.Count!=3||!row.ContainsKey("index")||!(row["index"] is int)||
                    !row.ContainsKey("x")||!row.ContainsKey("y")||points.ContainsKey((int)row["index"])||points.Count>=10)
                    throw new ArgumentException("请勿重复指定同一定位点。");
                points.Add((int)row["index"],new Point(StudioWorkspace.Number(row["x"]),StudioWorkspace.Number(row["y"])));
            }
            var draft=new PersonDetectionDraft();
            var patch=PortraitAssets.CorrectLandmarks(values,index,points,Strings(doc["locks"]),draft);
            if(PortraitAssets.Hash(values)==PortraitAssets.Hash(patch))return Snapshot();
            PortraitAssets.ValidateFile(work.PathFor(id),values,true);
            Selected(args);
            draft.StoreSelected(patch);
            return CommitPatch(args,patch,"人脸 "+(index+1)+" · 修正五官定位");
        }
    }
}
#endif
