#if !STABLE
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace AIPhotoStudio
{
    // Pairing is a new immutable body asset, never a reorder of face slots or
    // body sliders. The fingerprint ignores spot edits and detector ordering.
    public static partial class BodyAssets
    {
        private static readonly byte[] LinkedHeader=Encoding.ASCII.GetBytes("BPL3");
        internal const int LinkedMaxBytes=MaxBytes+32*BodyEdits.MaxPeople;
        private static readonly string Automatic=new String('0',64);
        private static readonly string Unlinked=new String('f',64);

        internal static string MeshKey(FaceMesh face)
        {
            using(var data=new MemoryStream())
            using(var w=new BinaryWriter(data))
            using(var sha=SHA256.Create()){
                foreach(var p in face.Points){
                    w.Write((ushort)Math.Round(p.X*65535));
                    w.Write((ushort)Math.Round(p.Y*65535));
                }
                return Hex(sha.ComputeHash(data.ToArray()));
            }
        }
        private static void ReadPairs(BinaryReader reader,BodyScene scene)
        {
            var keys=scene.FaceKeys=new string[scene.Subjects.Length];
            var unique=new HashSet<string>(StringComparer.Ordinal);
            for(int i=0;i<keys.Length;i++){
                string key=Hex(reader.ReadBytes(32));
                if(key==Automatic)continue;
                if(key!=Unlinked&&!unique.Add(key))throw new InvalidDataException("同一张脸不能配给多个人体。");
                keys[i]=key;
            }
            if(keys.All(k=>k==null))throw new InvalidDataException("缺少手动配对信息。");
        }
        private static void WritePairs(BinaryWriter w,string[] keys,int count)
        {
            for(int i=0;i<count;i++)w.Write(HashBytes((i<keys.Length?keys[i]:null)??Automatic));
        }
        internal static bool PlausibleHead(BodyGeometry body,FaceMesh face)
        {
            var box=body.Box;var f=face.Box;
            if(box==null||f==null)return false;
            double x=f.x+.5*f.w,y=f.y+.5*f.h;
            // A loose check accommodates seated subjects and missing head masks.
            // A face on the opposite side of the photograph is not a correction.
            if(x<box.x-.7*f.w||x>box.x+box.w+.7*f.w||y<box.y-1.25*f.h||y>box.y+box.h+.4*f.h)return false;
            if(body.Visible[0]){
                var p=body.Points[0];
                if(Math.Abs(x-p.X)>Math.Max(.035,1.1*f.w)||Math.Abs(y-p.Y)>Math.Max(.035,1.1*f.h))return false;
            }
            return true;
        }
        internal static PhotoPerson[] WithPairs(BodyScene scene,FaceMesh[] faces,PhotoPerson[] automatic)
        {
            if(scene==null||scene.FaceKeys==null)return automatic;
            var ids=faces.Select(MeshKey).ToArray();
            var used=new HashSet<int>();
            var people=automatic.Take(scene.Subjects.Length).ToList();
            for(int b=0;b<people.Count;b++){
                string key=scene.FaceKeys[b];
                if(key==null)continue;
                var person=people[b];person.faceIndex=null;person.manualPair=true;
                if(key==Unlinked)continue;
                int f=Array.IndexOf(ids,key);
                if(f<0||Array.LastIndexOf(ids,key)!=f||!PlausibleHead(scene.Subjects[b],faces[f])){
                    person.pairMissing=true;continue;
                }
                person.faceIndex=f;
                used.Add(f);
            }
            foreach(var person in people)
                if(!person.manualPair&&person.faceIndex.HasValue&&!used.Add(person.faceIndex.Value))person.faceIndex=null;
            for(int f=0;f<faces.Length;f++)if(!used.Contains(f))people.Add(new PhotoPerson{index=people.Count,faceIndex=f});
            return people.ToArray();
        }

        internal static Dictionary<string,double> Pair(IDictionary<string,double> values,int body,int face,PersonDetectionDraft draft)
        {
            BodyScene scene=ResolveScene(values);
            PortraitScene faces=PortraitAssets.Resolve(values);
            if(scene==null||faces==null||scene.SourceHash!=Hex(Convert.FromBase64String(faces.SourceHash)))
                throw new InvalidOperationException("请在同一张原片上先识别人脸和身体。");
            if(scene.Subjects[0].Legacy)throw new InvalidOperationException("旧版人体定位须重新识别后才能配对。");
            int count=scene.Subjects.Length;
            if(body<0||body>=count||face< -2||face>=faces.Faces.Length)
                throw new ArgumentException("配对目标已改变，请重新选择。");
            var keys=scene.FaceKeys==null?new string[count]:(string[])scene.FaceKeys.Clone();
            if(face==-2)Array.Clear(keys,0,count);
            else if(face==-1)keys[body]=Unlinked;
            else{
                var mesh=faces.Faces[face];string key=MeshKey(mesh);
                if(!PlausibleHead(scene.Subjects[body],mesh)||faces.Faces.Count(f=>MeshKey(f)==key)!=1)
                    throw new InvalidOperationException("人脸离身体太远或定位重复，请检查画面编号。");
                // Never silently assign the previous face to a displaced body.
                foreach(var p in PhotoPeople.Describe(scene,faces))
                    if(p.bodyIndex.HasValue&&p.bodyIndex.Value!=body&&(p.faceIndex==face||keys[p.bodyIndex.Value]==key))
                        keys[p.bodyIndex.Value]=Unlinked;
                keys[body]=key;
            }
            var raw=Read(values);
            using(var buffer=new MemoryStream())
            using(var writer=new BinaryWriter(buffer)){
                bool manual=keys.Any(k=>k!=null);
                writer.Write(manual?LinkedHeader:Header);
                writer.Write(raw,4,36+count*SubjectBytes);
                if(manual)WritePairs(writer,keys,count);
                var bytes=buffer.ToArray();
                using(var sha=SHA256.Create())return Store(bytes,Hex(sha.ComputeHash(bytes)),draft);
            }
        }
    }
    internal sealed partial class StudioBridge
    {
        private object PairPerson(Dictionary<string,object> args)
        {
            var document=Selected(args);
            string id=TextOf(args,"id");
            object body,face;
            if(!args.TryGetValue("bodyIndex",out body)||!(body is int)||!args.TryGetValue("faceIndex",out face)||!(face is int))
                throw new ArgumentException("请指定要配对的人脸和人体。");
            var values=work.ValuesFor(id);
            if(!BodyAssets.MatchesSource(values,work.OriginalHash(id)))throw new InvalidOperationException("原片已更改，请重新识别。");
            var draft=new PersonDetectionDraft();
            var patch=BodyAssets.Pair(values,(int)body,(int)face,draft);
            if(BodyAssets.ResourceHash(values)==BodyAssets.ResourceHash(patch))return Snapshot();
            var merged=new Dictionary<string,double>(values);
            foreach(var p in patch)merged[p.Key]=p.Value;
            var locks=Strings(document["locks"]);
            if(!PortraitAssets.CanReplace(values,merged,locks,draft))
                throw new InvalidOperationException("已有手臂肤色调整或锁定依赖当前配对。请先复位或解锁对应项目。");
            draft.StoreSelected(patch);
            return CommitPatch(args,patch,(int)face==-2?"恢复全部自动配对":(int)face==-1?"分开人脸和身体":"修正人脸和身体配对");
        }
    }
}
#endif
