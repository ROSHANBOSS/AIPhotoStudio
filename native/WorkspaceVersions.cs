using System;
using System.Collections.Generic;

namespace AIPhotoStudio
{
    public sealed partial class StudioWorkspace
    {
        private const string PrimaryOriginal="NOT EXISTS(SELECT 1 FROM photo_versions v WHERE v.photo_id=p.id AND v.original_id<>p.id)";
        private const string NeededOriginal="("+VisiblePhotos+" OR EXISTS(SELECT 1 FROM photo_versions v WHERE v.original_id=p.id AND v.photo_id NOT IN (SELECT photo_id FROM removed_photos)))";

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
