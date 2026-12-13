using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed class ShareProfile
    {
        public string id,name;
        public int revision;
        public Dictionary<string,object> options;
    }

    public sealed partial class StudioWorkspace
    {
        private const string ShareProfilePrefix="share-profile/v1/";

        internal ShareProfile[] ShareProfiles(string photo=null)
        {
            lock(gate)return db.Rows("SELECT value FROM settings WHERE name GLOB ? ORDER BY rowid",ShareProfilePrefix+"*")
                .Select(r=>EffectiveProfile(json.Deserialize<ShareProfile>((string)r[0]),photo)).ToArray();
        }

        internal ShareProfile ReadShareProfile(Dictionary<string,object> args)
        {
            string id=StudioBridge.TextOf(args,"id");
            lock(gate){
                string data=(string)db.Scalar("SELECT value FROM settings WHERE name=?",ShareProfilePrefix+id);
                var item=data==null?null:json.Deserialize<ShareProfile>(data);
                if(item==null||item.revision!=StudioBridge.ExportSettings.ReadInteger(args,"revision",0,1,Int32.MaxValue))
                    throw new InvalidOperationException("分享规格已改变，请重新打开导出设置。");
                return item;
            }
        }

        internal ShareProfile SaveShareProfile(Dictionary<string,object> args)
        {
            string name=StudioBridge.TextOf(args,"name").Trim();
            DeliveryVariant.CheckName(name,64);
            var s=StudioBridge.ExportSettings.Read(StudioBridge.Map(args["options"]));
            if(s.Format==null)throw new ArgumentException("请选择 JPEG、PNG 或 TIFF。");
            var options=s.Record();
            lock(gate)return db.Transaction<ShareProfile>(true,delegate{
                bool create=String.IsNullOrEmpty(StudioBridge.TextOf(args,"id"));
                if(create&&Convert.ToInt32(db.Scalar("SELECT count(*) FROM settings WHERE name GLOB ?",ShareProfilePrefix+"*"))>=128)
                    throw new InvalidOperationException("最多可保存 128 个分享规格。");
                var item=create?new ShareProfile{id=NewId()}:ReadShareProfile(args);
                item.revision++;item.name=name;item.options=options;
                db.Run("INSERT OR REPLACE INTO settings(name,value) VALUES(?,?)",ShareProfilePrefix+item.id,json.Serialize(item));
                return item;
            });
        }

        internal bool RemoveShareProfile(Dictionary<string,object> args)
        {
            lock(gate)return db.Transaction<bool>(true,delegate{
                var item=ReadShareProfile(args);db.Run("DELETE FROM settings WHERE name=?",ShareProfilePrefix+item.id);
                db.Run("DELETE FROM settings WHERE name GLOB ?","photo-framing/v1/*/"+item.id);
                return true;
            });
        }
    }

    internal sealed partial class StudioBridge
    {
        private async Task<object> ExportShareProfiles(Dictionary<string,object> args)
        {
            Selected(args);
            string id=TextOf(args,"id");long revision=Convert.ToInt64(args["revision"]);
            work.EnsureNoPrivacyDraft(id);
            var list=args["profiles"] as IList;
            if(list==null||list.Count<1||list.Count>128)throw new ArgumentException("请选择至少一个分享规格。");
            var profiles=list.Cast<object>().Select(p=>work.EffectiveProfile(work.ReadShareProfile(Map(p)),id)).ToArray();
            if(profiles.Select(p=>p.id).Distinct().Count()!=profiles.Length)throw new ArgumentException("请勿重复选择同一规格。");
            var batch=BeginBatch(new[]{id},profiles.Length,TextOf(args,"batchToken")??"");
            try{
                using(var dialog=new FolderBrowserDialog{Description=L("选择成品文件夹，已有文件将保留","Choose an output folder. Existing files will be kept."),ShowNewFolderButton=true}){
                    if(dialog.ShowDialog(owner)!=DialogResult.OK)return new {cancelled=true};
                    string folder=dialog.SelectedPath;
                    return await Task.Run(()=>WriteProfileBatch(id,revision,profiles,folder,batch.Stop.Token,batch));
                }
            }finally{EndBatch(batch);}
        }

        internal object WriteShareProfiles(string id,long revision,ShareProfile[] profiles,string folder,CancellationToken token,
            Func<string,FileAccess,FileStream> openStage=null)
        {
            return WriteProfileBatch(id,revision,profiles,folder,token,null,openStage);
        }

        internal object WriteProfileBatch(string id,long revision,ShareProfile[] profiles,string folder,CancellationToken token,
            BatchRun batch,Func<string,FileAccess,FileStream> openStage=null)
        {
            work.EnsureNoPrivacyDraft(id);
            string source=work.PathFor(id),stem=Path.GetFileNameWithoutExtension(source);
            var values=work.PreviewValues(id,revision,null,true);
            var image=new Lazy<BitmapSource>(()=>Imaging.Render(source,values,0,token));
            var files=new List<object>();var errors=new List<object>();var warnings=new List<object>();
            bool interrupted=false;
            if(batch!=null)lock(batchGate)batch.Started=true;
            foreach(var profile in profiles){
                if(batch!=null)lock(batchGate)batch.File=profile.name;
                try{
                    token.ThrowIfCancellationRequested();
                    work.VerifyPreviewRevision(id,revision);work.EnsureNoPrivacyDraft(id);
                    var s=ExportSettings.Read(profile.options);
                    int length=Math.Min(stem.Length,234-profile.name.Length);
                    if(length<stem.Length&&Char.IsHighSurrogate(stem[length-1]))length--;
                    string path=ChooseNewName(folder,stem.Substring(0,length)+"-"+profile.name,s.Extension);
                    var info=Imaging.WriteOutput(source,path,()=>s.Canvas==null?image.Value:s.Canvas.Apply(image.Value,token),
                        token,s.Canvas==null?s.LongEdge:0,s.Quality,null,"srgb",null,f=>{
                            work.VerifyPreviewRevision(id,revision);work.EnsureNoPrivacyDraft(id);
                        },s.MaxBytes,0,s.Matte,0,openStage);
                    files.Add(new {id=profile.id,name=profile.name,path=path,width=info.width,height=info.height,bytes=info.bytes,format=s.Format});
#if !STABLE
                    try{work.TrackOutput(id,values,path,info,s,profile.id);}
                    catch(Exception){warnings.Add(new {id=profile.id,name=profile.name,message="成品已写入，未能记录导出状态。"});}
#endif
                }catch(OperationCanceledException){
                    if(batch==null||!token.IsCancellationRequested)throw;
                    interrupted=true;
                    errors.Add(new {id=profile.id,name=profile.name,message=L("已停止，尚未写入。","Stopped before writing this file.")});
                }catch(Exception ex){errors.Add(new {id=profile.id,name=profile.name,message=ExportError(ex)});}
                if(batch!=null)lock(batchGate){batch.Written=files.Count;batch.Failed=errors.Count;}
            }
            // A missing catalogue receipt is a warning. Never ask the caller
            // to write a second copy of a successfully committed output.
            return new {files=files,errors=errors,warnings=warnings,interrupted=interrupted};
        }

        private string ExportError(Exception error)
        {
            var cause=error.GetBaseException();
            int code=cause.HResult&65535;
            if(code==112||code==39||code==1816)
                return L("目标磁盘空间或配额不足。","The destination is out of space or over quota.");
            if(cause is DirectoryNotFoundException||cause is DriveNotFoundException||code==53||code==64||code==67||code==21)
                return L("无法访问目标位置。","The destination could not be reached.");
            if(cause is UnauthorizedAccessException)
                return L("目标位置没有写入权限。","You do not have write access to the destination.");
            return LocalMessage(cause.Message,"export");
        }
    }
}
