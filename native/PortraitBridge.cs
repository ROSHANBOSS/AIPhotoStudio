using System;
using System.Collections.Generic;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private const string DetectFacesLabel="识别照片中的人脸关键点";

        private static bool CanDiscardRejectedFaces(Dictionary<string,object> doc,Dictionary<string,object> result,
            string sourceHash,PortraitScene previous,PortraitScene detected)
        {
            object evidence;
            if(previous==null||detected==null||previous.SourceHash!=detected.SourceHash||
                previous.Spots.Length!=0||previous.KeepMarks.Length!=0||Strings(doc["locks"]).Length!=0||
                !result.TryGetValue("rejectedMeshes",out evidence)||!(evidence is IEnumerable)||evidence is string)return false;
            // A manual crop, edit, imported recipe or redo branch can refer to an
            // existing slot. Only the original import and its first whole-image
            // detection may be replaced as a single undoable action.
            var history=((IEnumerable)doc["history"]).Cast<Dictionary<string,object>>().ToArray();
            if(history.Length!=2||Convert.ToInt64(doc["cursor"])!=1||!Object.Equals(history[0]["operation"],"initial")||
                !Object.Equals(history[1]["operation"],"edit")||!Object.Equals(history[1]["label"],DetectFacesLabel))return false;
            var rejected=((IEnumerable)evidence).Cast<object>().Take(PortraitControls.MaxFaces+1).ToArray();
            if(rejected.Length==0||rejected.Length>PortraitControls.MaxFaces)return false;
            var isolated=new PersonDetectionDraft();
            var packet=new Dictionary<string,object>{{"width",result["width"]},{"height",result["height"]},{"meshes",rejected}};
            PortraitScene excluded;
            try{excluded=PortraitAssets.Resolve(PortraitAssets.Save(sourceHash,packet,isolated),isolated);}
            catch(InvalidDataException){return false;}
            catch(FormatException){return false;}
            var all=detected.Faces.Concat(excluded.Faces).ToArray();
            bool removed=false;
            foreach(var old in previous.Faces){
                var matches=all.Where(f=>f.SamePosition(old)&&old.SamePosition(f)).ToArray();
                if(matches.Length!=1||previous.Faces.Count(f=>f.SamePosition(matches[0]))!=1)return false;
                removed|=excluded.Faces.Contains(matches[0]);
            }
            return removed;
        }

        private async Task<BitmapSource> CropGuardInput(string id,long revision,Dictionary<string,object> result)
        {
            object flags;
            if(!result.TryGetValue("eyeVisibility",out flags)||!(flags is IEnumerable))return null;
            bool review=false;
#if !STABLE
            object request;
            review=result.TryGetValue("lensReview",out request)&&Object.Equals(request,true);
#endif
            if(!review&&!((IEnumerable)flags).Cast<object>().Any(v=>v is int&&(int)v>=9&&(int)v<=11))return null;
            string path=work.PathFor(id);
            return await Render(path,work.NeutralFor(id,path,revision),1200);
        }
        private async Task<object> PortraitSave(Dictionary<string,object> args)
        {
            Selected(args);
            string id=TextOf(args,"id");
            BodyInputTicket ticket;
            lock(bodyTicketLock){
                ticket=bodyTicket;
                if(ticket==null||!ticket.Portrait||ticket.PhotoId!=id||ticket.Token!=TextOf(args,"token")||ticket.Revision!=Convert.ToInt64(args["revision"]))
                    throw new InvalidOperationException("人脸识别已过期，请重新检测。");
                bodyTicket=null;
            }
            var result=Map(args["result"]);
            if(!Object.Equals(result["width"],ticket.Width)||!Object.Equals(result["height"],ticket.Height))
                throw new ArgumentException("人脸关键点不能用于其他尺寸的照片。");
            var guardInput=await CropGuardInput(id,ticket.Revision,result);
            string hash=await Task.Run(()=>work.OriginalHash(id));
            var doc=Selected(args);
            if(hash!=ticket.SourceHash)throw new InvalidOperationException("原片在检测期间发生了变化，请重新识别。");
            var draft=new PersonDetectionDraft();
            var before=work.ValuesFor(id);
            Dictionary<string,double> patch;
            try{patch=PortraitAssets.Save(hash,result,draft,guardInput);}
            catch(InvalidDataException error){
                if(!PortraitAssets.HasKeepMarks(before))throw;
                throw new InvalidOperationException("请核对原有人脸和保留位置，本次检测未写入。"+error.Message);
            }
            var previous=PortraitAssets.Resolve(before);
            var detected=PortraitAssets.Resolve(patch,draft);
            PortraitAssets.ConfirmKeptFaces(previous,detected);
            if(!CanDiscardRejectedFaces(doc,result,hash,previous,detected)||
                !String.IsNullOrEmpty(work.PeopleSetting(id))||
                Object.Equals(args.ContainsKey("preserveSelection")?args["preserveSelection"]:null,true)){
                int[] slots;
                patch=PortraitAssets.Merge(before,patch,out slots,draft);
            }
            if(PortraitAssets.Hash(before)==PortraitAssets.Hash(patch))return Snapshot();
            if(!PortraitAssets.CanReplace(before,patch,Strings(doc["locks"]),draft))
                throw new InvalidOperationException("本次识别与已有调整或锁定的人脸不一致，已保留原先的关键点。");
            draft.StoreSelected(patch);
            return CommitPatch(args,patch,DetectFacesLabel);
        }
        private static int PortraitIndex(Dictionary<string,object> args,IDictionary<string,double> values)
        {
            var people=PortraitAssets.Describe(values);
            object raw;
            if(!args.TryGetValue("faceIndex",out raw)||raw==null)return people.Length==1?0:-1;
            if(!(raw is int) || (int)raw<0 || (int)raw>=people.Length)throw new ArgumentException("所选人脸已改变，请重新点选。");
            return (int)raw;
        }
    }
}
