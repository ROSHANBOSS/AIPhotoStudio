using System;
using System.Collections.Generic;

namespace AIPhotoStudio
{
    public sealed partial class StudioWorkspace
    {
        private const string PrimaryOriginal="NOT EXISTS(SELECT 1 FROM photo_versions v WHERE v.photo_id=p.id AND v.original_id<>p.id)";
        private const string NeededOriginal="("+VisiblePhotos+" OR EXISTS(SELECT 1 FROM photo_versions v WHERE v.original_id=p.id AND v.photo_id NOT IN (SELECT photo_id FROM removed_photos)))";

        // This is a selective manual commit. Resolve both revisions again inside
        // the transaction. Never accept UI-supplied parameter values or resources.
        internal static bool VersionSetting(string key)
        {
            if(FrameGeometry.IsKey(key))return true;
            if(key.StartsWith("portrait_p",StringComparison.Ordinal)&&key.Length>10&&Char.IsDigit(key[10]))return true;
            return Imaging.VersionColor(key);
        }
        private void RestoreVersionSettings(Dictionary<string,object> args)
        {
            Fields(args,"id","revision","from","fromRevision","keys","requestId");
            State target=Editable(args);
            State other=Editable(new Dictionary<string,object>{{"id",TextArg(args,"from",100)},{"revision",IntegerArg(args,"fromRevision")}});
            Func<string,string> root=id=>(string)db.Scalar("SELECT original_id FROM photo_versions WHERE photo_id=?",id)??id;
            if(target.Id==other.Id||root(target.Id)!=root(other.Id)||!Equals(target.Id,db.Scalar("SELECT value FROM settings WHERE name='selected'")))
                throw new InvalidOperationException("请重新选择同一张原片的两个不同版本。");
            var chosen=Keys(Arg(args,"keys"));
            var patch=new Dictionary<string,object>();
            bool frame=false;
            foreach(string key in chosen){
                if(!VersionSetting(key))throw new ArgumentException("当前选项不能跨版本恢复。");
                if(key.StartsWith("portrait_p",StringComparison.Ordinal)&&
                    (PortraitAssets.Hash(target.Values)==null||PortraitAssets.Hash(target.Values)!=PortraitAssets.Hash(other.Values)))
                    throw new InvalidOperationException("两个版本的人脸定位不同，无法恢复五官设置。");
                if(FrameGeometry.IsKey(key))frame=true;
                if(V40Control(key)){
                    string pair=key.Substring(0,key.Length-1)+(key.EndsWith("_x")?"y":"x");
                    if(target.Locks.Contains(pair)||(target.Values[pair]!=other.Values[pair]&&!chosen.Contains(pair)))
                        throw new InvalidOperationException("请一起恢复同一节点的两个坐标。");
                }
                if(target.Values[key]!=other.Values[key])patch.Add(key,other.Values[key]);
            }
            if(frame)foreach(string key in FrameGeometry.Keys)
                if(target.Values[key]!=other.Values[key]&&!patch.ContainsKey(key))
                    throw new InvalidOperationException("请一起恢复构图设置。");
            if(patch.Count==0)throw new ArgumentException("两个版本的所选设置相同。");
            Commit(new Dictionary<string,object>{{"id",target.Id},{"revision",target.Revision},{"source","manual"},
                {"requestId",TextArg(args,"requestId",128)},{"label","恢复选中的版本设置"},{"values",patch}});
        }

        private void EditVersion(string method,Dictionary<string,object> args)
        {
            Fields(args,"id","revision","name");
            State source=Editable(args);
            string name=TextArg(args,"name",64).Trim();
            if(name.Length==0)throw new ArgumentException("请输入版本名称。");
            string root=(string)db.Scalar("SELECT original_id FROM photo_versions WHERE photo_id=?",source.Id)??source.Id;
            string existing=(string)db.Scalar("SELECT photo_id FROM photo_versions WHERE original_id=? AND name=? COLLATE NOCASE",root,name);
            if(existing!=null&&(method=="createVersion"||existing!=source.Id))throw new ArgumentException("这张照片已有同名版本。");
            if(method=="renameVersion")
            {
                db.Run("INSERT OR REPLACE INTO photo_versions(photo_id,original_id,name) VALUES(?,?,?)",source.Id,root,name);
                db.Run("UPDATE photos SET revision=revision+1 WHERE id=?",source.Id);
                return;
            }
            EnsureNoPrivacyDraft(source.Id);
            string id=NewId();
            db.Run("INSERT INTO photos(id,path,path_key,metadata,favorite,cursor,engine) SELECT ?,path,path_key,metadata,favorite,cursor,engine FROM photos WHERE id=?",id,source.Id);
            db.Run("INSERT INTO photo_versions VALUES(?,?,?)",id,root,name);
            db.Run("INSERT INTO photo_sources SELECT ?,sha256,bytes,stamp FROM photo_sources WHERE photo_id=?",id,source.Id);
            db.Run("INSERT INTO history SELECT ?,seq,lower(hex(randomblob(16))),label,origin,stamp,operation,parameters,locks,changes FROM history WHERE photo_id=? AND seq<=?",id,source.Id,source.Cursor);
            db.Run("INSERT INTO edited_frames SELECT ?,seq FROM edited_frames WHERE photo_id=? AND seq<=?",id,source.Id,source.Cursor);
            db.Run("INSERT INTO photo_notes SELECT ?,taken,caption FROM photo_notes WHERE photo_id=?",id,source.Id);
            db.Run("INSERT INTO project_photos SELECT project_id,? FROM project_photos WHERE photo_id=?",id,source.Id);
            foreach(string prefix in new[]{"face-source/","people/v1/"})
                db.Run("INSERT INTO settings SELECT ?,value FROM settings WHERE name=?",prefix+id,prefix+source.Id);
            SetSelected(id);
        }
    }
}
