using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace AIPhotoStudio
{
    internal sealed class LibraryLocation
    {
        public string root{get;set;} public string status{get;set;} public string channel{get;set;}
        public int photos{get;set;} public int drafts{get;set;} public long schema{get;set;}
        internal static LibraryLocation Inspect(string root)
        {
            var result=new LibraryLocation{root=Path.GetFullPath(root),status="offline",channel=Program.Channel};
            if(StudioWorkspace.IncompleteLibrary(result.root)){result.status="incomplete";return result;}
            string other=Program.Channel=="development"?"stable":"development";
            string leaf=Path.GetFileName(result.root);
            if((String.Equals(leaf,other,StringComparison.OrdinalIgnoreCase)||String.Equals(leaf,Program.Channel,StringComparison.OrdinalIgnoreCase))&&File.Exists(Path.Combine(result.root,"Projects","studio.sqlite3"))){
                result.channel=leaf.ToLowerInvariant();result.root=Path.GetDirectoryName(result.root);
            }
            string dbPath=Path.Combine(result.root,result.channel,"Projects","studio.sqlite3");
            if(!File.Exists(dbPath)&&File.Exists(Path.Combine(result.root,other,"Projects","studio.sqlite3"))){
                result.channel=other;dbPath=Path.Combine(result.root,other,"Projects","studio.sqlite3");
            }
            if(!File.Exists(dbPath))return result;
            result.status="incompatible";
            try{using(var db=new WorkspaceDb(dbPath,true)){
                db.Run("PRAGMA trusted_schema=OFF");
                if(!Equals(db.Scalar("PRAGMA application_id"),(long)0x41505354))return result;
                result.schema=(long)db.Scalar("PRAGMA user_version");
                if(result.schema<1||result.schema>StudioWorkspace.Schema)return result;
                string visible=result.schema>=6?" WHERE id NOT IN (SELECT photo_id FROM removed_photos)":"";
                result.photos=Convert.ToInt32(db.Scalar("SELECT count(*) FROM photos"+visible));
                result.drafts=Convert.ToInt32(db.Scalar("SELECT count(*) FROM photos WHERE id IN (SELECT substr(name,17,32) FROM settings WHERE name GLOB 'editing-draft/1/*')"+(result.schema>=6?" AND id NOT IN (SELECT photo_id FROM removed_photos)":"")));
                if(result.schema>=15&&(result.schema<StudioWorkspace.Schema||result.channel!=Program.Channel))
                    result.status="copy";
                else result.status=result.channel==Program.Channel&&result.schema==StudioWorkspace.Schema?"ready":"incompatible";
            }}catch(IOException){}catch(UnauthorizedAccessException){}catch(InvalidOperationException){}
            return result;
        }
    }
    internal sealed partial class StudioBridge
    {
        private readonly Dictionary<string,string> locationTickets=new Dictionary<string,string>();
        private string RegistryPath {get{return Path.Combine(StudioWorkspace.ChannelDirectory(Program.RegistryRoot??Path.GetDirectoryName(channelDirectory),Program.Channel),"recent-libraries.sqlite3");}}
        private WorkspaceDb RecentDb(){
            var db=new WorkspaceDb(RegistryPath,false);try{db.Run("CREATE TABLE IF NOT EXISTS recent(root TEXT COLLATE NOCASE PRIMARY KEY,seen TEXT NOT NULL)");return db;}catch{db.Dispose();throw;}
        }
        private void RememberLibrary(string root){
            using(var db=RecentDb()){
                db.Run("INSERT OR REPLACE INTO recent VALUES(?,?)",Path.GetFullPath(root),DateTime.UtcNow.ToString("o"));
                db.Run("DELETE FROM recent WHERE root NOT IN (SELECT root FROM recent ORDER BY seen DESC LIMIT 32)");
            }
        }
        private object OfferLibrary(string root){
            var item=LibraryLocation.Inspect(root);string ticket=Guid.NewGuid().ToString("N");lock(locationTickets)locationTickets[ticket]=root;
            return new{ticket,item};
        }
        private async Task<object> LocationAction(string method,Dictionary<string,object> args){
            string current=Path.GetDirectoryName(channelDirectory);
            if(method=="libraryLocations")return await Task.Run<object>(()=>{
                RememberLibrary(current);
                using(var db=RecentDb())return db.Rows("SELECT root FROM recent ORDER BY seen DESC").Select(r=>OfferLibrary((string)r[0])).ToArray();
            });
            if(method=="libraryChoose"){
                using(var pick=new FolderBrowserDialog{Description=L("选择已有图库的根目录或通道目录","Choose an existing library root or channel folder"),ShowNewFolderButton=false}){
                    if(pick.ShowDialog(owner)!=DialogResult.OK)return null;
                    string root=pick.SelectedPath;
                    return await Task.Run(()=>OfferLibrary(root));
                }
            }
            if(method=="libraryCreate"){
                using(var pick=new SaveFileDialog{Title=L("为新图库选择空闲目录名","Choose an unused folder name for the new library"),Filter=L("新图库目录|*.*","New library folder|*.*"),FileName="AIPhotoStudio-Library",AddExtension=false,OverwritePrompt=false}){
                    if(pick.ShowDialog(owner)!=DialogResult.OK)return null;
                    string root=pick.FileName;
                    if(Directory.Exists(root)||File.Exists(root))throw new IOException("恢复需要一个新的图库目录，已有目录不能覆盖。");
                    string parent=Path.GetDirectoryName(root),scratch=Path.Combine(parent,".aiphoto-"+Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(scratch);
                    try{using(var created=new StudioWorkspace(StudioWorkspace.ChannelDirectory(scratch,Program.Channel))){}Directory.Move(scratch,root);}
                    finally{if(Directory.Exists(scratch))Directory.Delete(scratch,true);}
                    RememberLibrary(root);return OfferLibrary(root);
                }
            }
            string selected=work.LastRestoredRoot();
            if(method=="libraryOpenChoice"){
                lock(locationTickets)if(!locationTickets.TryGetValue(TextOf(args,"ticket"),out selected))throw new ArgumentException("请重新选择图库。");
            }
            var chosen=String.IsNullOrEmpty(selected)?null:LibraryLocation.Inspect(selected);
            if(chosen==null||(chosen.status!="ready"&&chosen.status!="copy"))throw new IOException("图库已离线或格式不兼容。");
            selected=chosen.root;
            // RestoreLibrary has already made a new, independent copy in this
            // channel. Opening that copy performs the normal backed-up migration.
            bool restoredCopy=method=="libraryOpenRestored"&&chosen.channel==Program.Channel;
            if(chosen.status=="copy"&&!restoredCopy){
                using(var pick=new SaveFileDialog{Title=L("选择新目录以继续旧图库","Choose a new folder for the library copy"),Filter=L("新图库目录|*.*","New library folder|*.*"),FileName="AIPhotoStudio-Library",AddExtension=false,OverwritePrompt=false}){
                    if(pick.ShowDialog(owner)!=DialogResult.OK)return null;
                    selected=pick.FileName;
                    await Task.Run(()=>work.CopyOtherChannel(Path.Combine(chosen.root,chosen.channel),selected,closing.Token));
                    RememberLibrary(selected);
                    return OfferLibrary(selected);
                }
            }
            string anchor=Program.RegistryRoot??current;
            RememberLibrary(selected);
            Process.Start(new ProcessStartInfo{FileName=Application.ExecutablePath,Arguments="--data-root "+QuoteFolder(selected)+" --registry-root "+QuoteFolder(anchor),UseShellExecute=false});
            return true;
        }
        private static string QuoteFolder(string path){return "\""+path.TrimEnd('\\')+"\\.\"";}
    }
}
