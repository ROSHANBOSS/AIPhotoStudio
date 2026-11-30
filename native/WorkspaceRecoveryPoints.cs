using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace AIPhotoStudio
{
    public sealed partial class StudioWorkspace
    {
        private const string PointManifest="recovery-point.json";
        private const string PointFormat="AIPhotoStudio.recovery-point";
        private const string PointPolicyKey="recovery-point/v1/policy";
        private readonly object recoveryGate=new object();
        private string LiveChannel {get{return Path.GetDirectoryName(Path.GetDirectoryName(databasePath));}}
        internal static bool IncompleteLibrary(string path)
        {
            for(var dir=new DirectoryInfo(Path.GetFullPath(path));dir!=null;dir=dir.Parent)
                if(Regex.IsMatch(dir.Name,@"\AAIPhotoStudio-incomplete-[a-f0-9]{32}\z",RegexOptions.IgnoreCase))return true;
            return false;
        }
        internal sealed class PointResult
        {
            public string path{get;set;}
            public int photos{get;set;}
            public int missing{get;set;}
            public int linked{get;set;}
            public List<string> names{get;set;}
            internal string fingerprint;
        }
        internal sealed class PointOriginal
        {
            public string path{get;set;} public string volume{get;set;} public bool available{get;set;}
        }
        internal List<PointOriginal> LastPointOriginals()
        {
            var policy=ReadPointPolicy();
            if(policy.points.Count==0)return new List<PointOriginal>();
            return ReadPoint(policy.points[0]).originals??new List<PointOriginal>();
        }
        private static void PlainPath(string path)
        {
            for(var item=new DirectoryInfo(Path.GetFullPath(path));item!=null;item=item.Parent)PlainEntry(item.FullName);
        }
        private static bool Inside(string path,string parent)
        {
            path=Path.GetFullPath(path).TrimEnd('\\');parent=Path.GetFullPath(parent).TrimEnd('\\');
            return path.Equals(parent,StringComparison.OrdinalIgnoreCase)||path.StartsWith(parent+"\\",StringComparison.OrdinalIgnoreCase);
        }
        private static string VerifiedHash(string path,CancellationToken token)
        {
            PlainEntry(path);
            using(var file=File.OpenRead(path))return CopyDigest(file,Stream.Null,file.Length,token);
        }
        private static bool PointKey(string key)
        {
            return key==LibraryDbEntry||ArchiveAsset(key)>=0||Regex.IsMatch(key,AssetPattern);
        }
        private static LibraryManifest ReadPoint(string root)
        {
            PlainPath(root);
            string path=Path.Combine(root,PointManifest);PlainEntry(path);
            if(new FileInfo(path).Length>32L*1024*1024)throw new InvalidDataException("恢复点清单无效。");
            var info=StudioBridge.Json().Deserialize<LibraryManifest>(File.ReadAllText(path,Encoding.UTF8));
            if(info==null||info.format!=PointFormat||info.version!=1||info.files==null||!info.files.ContainsKey(LibraryDbEntry)
                ||info.files.Count>150000||info.files.Any(p=>!PointKey(p.Key)||p.Value==null||!Regex.IsMatch(p.Value,"^[a-f0-9]{64}\\z")
                    ||p.Key!=LibraryDbEntry&&Path.GetFileNameWithoutExtension(p.Key)!=p.Value))
                throw new InvalidDataException("恢复点清单无效。");
            return info;
        }
        private static IEnumerable<string> MemberKeys(string source,WorkspaceDb snapshot)
        {
            foreach(string folder in AssetFolders){
                string dir=Path.Combine(source,folder);
                if(!Directory.Exists(dir))continue;
                PlainPath(dir);
                foreach(string file in Directory.EnumerateFiles(dir)){
                    string key=folder+"/"+Path.GetFileName(file);
                    if(ArchiveAsset(key)>=0)yield return key;
                }
            }
            if((long)snapshot.Scalar("PRAGMA user_version")>=17)
                foreach(var row in snapshot.Rows("SELECT DISTINCT asset FROM managed_originals")){
                    string key=row[0] as string;
                    if(key==null||!Regex.IsMatch(key,AssetPattern))throw new InvalidDataException("图库内的原片副本校验失败。");
                    yield return key;
                }
        }
        // A point contains a closed catalog and only allow-listed data files. A ready
        // library is published by one same-volume rename after validation and migration.
        private PointResult CopyLibraryDirectory(string source,string destination,bool point,LibraryManifest manifest,CancellationToken token)
        {
            source=Path.GetFullPath(source);destination=Path.GetFullPath(destination);
            if(Directory.Exists(destination)||File.Exists(destination)||Inside(destination,Path.GetDirectoryName(source))||IncompleteLibrary(destination))
                throw new IOException("恢复需要一个新的图库目录，已有目录不能覆盖。");
            string parent=Path.GetDirectoryName(destination);
            PlainPath(parent);PlainPath(source);
            string provisional=Path.Combine(parent,"AIPhotoStudio-incomplete-"+NewId());
            string channel=Path.Combine(provisional,point?"Contents":Program.Channel);
            var hashes=new Dictionary<string,string>(StringComparer.Ordinal);
            var result=new PointResult{path=destination,names=new List<string>()};
            string[] expected;lock(gate)expected=SchemaObjects(db);
            long bytes=0;
            try{
                token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.Combine(channel,"Projects"));
                Action<string,string> copy=(key,expectedHash)=>{
                    token.ThrowIfCancellationRequested();
                    string from=Path.Combine(source,key),to=Path.Combine(channel,key);
                    PlainPath(Path.GetDirectoryName(from));PlainEntry(from);
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    string digest;
                    using(var input=File.OpenRead(from))using(var output=new FileStream(to,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        bytes=checked(bytes+input.Length);
                        if(bytes>ArchiveLimit||hashes.Count>=150000||key!=LibraryDbEntry&&input.Length>(Regex.IsMatch(key,AssetPattern)?IngestLimit:64L*1024*1024))
                            throw new IOException("图库包或其中的资源过大。");
                        digest=CopyDigest(input,output,input.Length,token);
                        output.Flush(true);
                    }
                    if(digest!=expectedHash||VerifiedHash(to,token)!=digest)throw new InvalidDataException("图库包文件校验失败："+key);
                    hashes.Add(key,digest);
                };
                string database=Path.Combine(channel,LibraryDbEntry);
                if(manifest==null){
                    string from=Path.Combine(source,LibraryDbEntry);PlainPath(Path.GetDirectoryName(from));PlainEntry(from);
                    WorkspaceDb.Backup(from,database);
                    bytes=new FileInfo(database).Length;
                    if(bytes>ArchiveLimit)throw new IOException("图库包或其中的资源过大。");
                    using(var snapshot=new WorkspaceDb(database,true)){
                        snapshot.Run("PRAGMA trusted_schema=OFF");
                        foreach(string key in MemberKeys(source,snapshot))copy(key,Path.GetFileNameWithoutExtension(key));
                    }
                }else foreach(var item in manifest.files)copy(item.Key,item.Value);
                int count,missing;
                var linkedOriginals=point?new List<PointOriginal>():null;
                using(var snapshot=new WorkspaceDb(database,false)){
                    ValidateAndRelocate(snapshot,expected,new HashSet<string>(hashes.Keys),channel,destination,token,out count,out missing,result.names,linkedOriginals);
                    long version=(long)snapshot.Scalar("PRAGMA user_version");
                    result.linked=Convert.ToInt32(snapshot.Scalar("SELECT count(*) FROM photos p WHERE "+(version>=17?
                        PrimaryOriginal+" AND "+NeededOriginal+" AND p.id NOT IN(SELECT photo_id FROM managed_originals)":VisiblePhotos)));
                    if(point)result.fingerprint=EditingFingerprint(snapshot);
                }
                result.photos=count;result.missing=missing;
                if(point){
                    hashes[LibraryDbEntry]=VerifiedHash(database,token);
                    var header=new LibraryManifest{format=PointFormat,version=1,files=hashes,originals=linkedOriginals};
                    string file=Path.Combine(provisional,PointManifest);
                    using(var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        byte[] content=Encoding.UTF8.GetBytes(StudioBridge.Json().Serialize(header));
                        stream.Write(content,0,content.Length);stream.Flush(true);
                    }
                    var persisted=ReadPoint(provisional);
                    if(hashes.Count!=persisted.files.Count||hashes.Any(entry=>!persisted.files.ContainsKey(entry.Key)||persisted.files[entry.Key]!=entry.Value))
                        throw new InvalidDataException("恢复点清单无效。");
                }else using(var upgraded=new StudioWorkspace(channel)){}
                token.ThrowIfCancellationRequested();Directory.Move(provisional,destination);
                if(!point)lock(gate)db.Run("INSERT OR REPLACE INTO settings VALUES(?,?)",LastRestoreKey,destination);
                return result;
            }finally{RemoveTransferScratch(provisional);}
        }
        internal PointResult RestorePoint(string root,string destination,CancellationToken token)
        {
            return CopyLibraryDirectory(Path.Combine(root,"Contents"),destination,false,ReadPoint(root),token);
        }
        // Photo revisions cover adjustments, undo/redo, and mask saves. Drafts
        // are independent of revisions and can change without another commit.
        private static string EditingFingerprint(WorkspaceDb catalog)
        {
            using(var sha=SHA256.Create())using(var output=new CryptoStream(Stream.Null,sha,CryptoStreamMode.Write))
            using(var writer=new BinaryWriter(output,Encoding.UTF8)){
                foreach(var query in new[]{"SELECT id,revision,favorite FROM photos ORDER BY id",
                    "SELECT name,value FROM settings WHERE name GLOB 'editing-draft/1/*' ORDER BY name",
                    "SELECT name_key,parameters FROM presets ORDER BY name_key"}){
                    foreach(var row in catalog.Rows(query))foreach(var cell in row)writer.Write(Convert.ToString(cell,System.Globalization.CultureInfo.InvariantCulture));
                }
                writer.Flush();output.FlushFinalBlock();return HexDigest(sha.Hash);
            }
        }
        internal sealed class PointPolicy
        {
            public string folder{get;set;} public bool enabled{get;set;}
            public int days{get;set;} public int keep{get;set;}
            public string last{get;set;} public string fingerprint{get;set;}
            public int linked{get;set;} public string error{get;set;}
            public List<string> points{get;set;}
        }
        internal PointPolicy ReadPointPolicy()
        {
            lock(gate){
                string raw=(string)db.Scalar("SELECT value FROM settings WHERE name=?",PointPolicyKey);
                return raw==null?new PointPolicy{days=1,keep=3,points=new List<string>()}:json.Deserialize<PointPolicy>(raw);
            }
        }
        private void SavePointPolicy(PointPolicy policy)
        {
            lock(gate)db.Run("INSERT OR REPLACE INTO settings VALUES(?,?)",PointPolicyKey,json.Serialize(policy));
        }
        internal PointPolicy ConfigurePoints(string folder,bool enabled,int days,int keep)
        {
            lock(recoveryGate){
                var p=ReadPointPolicy();
                if(days<1||days>30||keep<1||keep>20)throw new ArgumentException("恢复点设置无效。");
                if(folder!=null){
                    folder=Path.GetFullPath(folder);PlainPath(folder);
                    if(Inside(folder,Path.GetDirectoryName(LiveChannel)))throw new IOException("请选择当前图库以外的备份目录。");
                    if(!String.Equals(folder,p.folder,StringComparison.OrdinalIgnoreCase)){
                        p.folder=folder;p.last=null;p.fingerprint=null;p.linked=0;p.points.Clear();
                    }
                }
                if(enabled&&String.IsNullOrEmpty(p.folder))throw new IOException("请先选择备份目录。");
                p.enabled=enabled;p.days=days;p.keep=keep;p.error=null;SavePointPolicy(p);return p;
            }
        }
        // Only remove files explicitly recorded by us. Unrelated files or folders
        // that a person adds beside a point are never recursively deleted.
        private static void RetirePoint(string path,CancellationToken token)
        {
            var manifest=ReadPoint(path);
            string content=Path.Combine(path,"Contents");
            foreach(var row in manifest.files){
                string file=Path.Combine(content,row.Key);PlainPath(Path.GetDirectoryName(file));
                if(VerifiedHash(file,token)!=row.Value)throw new IOException("旧恢复点已被更改，已保留。");
            }
            foreach(var row in manifest.files)File.Delete(Path.Combine(content,row.Key));
            var dirs=manifest.files.Keys.Select(key=>Path.GetDirectoryName(Path.Combine(content,key))).Distinct().OrderByDescending(d=>d.Length).ToArray();
            foreach(string dir in dirs.Concat(new[]{Path.Combine(content,"Presets"),Path.Combine(content,"Projects"),content}).Distinct())
                if(Directory.Exists(dir)&&!Directory.EnumerateFileSystemEntries(dir).Any())Directory.Delete(dir);
            File.Delete(Path.Combine(path,PointManifest));
            if(!Directory.EnumerateFileSystemEntries(path).Any())Directory.Delete(path);
        }
        internal PointPolicy RunPoint(bool force,CancellationToken token)
        {
            lock(recoveryGate){
                var p=ReadPointPolicy();DateTime last;
                if(!p.enabled||(!force&&DateTime.TryParse(p.last,null,System.Globalization.DateTimeStyles.RoundtripKind,out last)&&DateTime.UtcNow<last.ToUniversalTime().AddDays(p.days)))return p;
                try{
                    if(!force){string signature;lock(gate)signature=db.Transaction(false,()=>EditingFingerprint(db));if(p.fingerprint==signature)return p;}
                    if(!Directory.Exists(p.folder))throw new DirectoryNotFoundException("备份目录离线。");
                    var path=Path.Combine(p.folder,"AIPhotoStudio-"+DateTime.UtcNow.ToString("yyyyMMdd-HHmmss")+"-"+NewId());
                    var result=CopyLibraryDirectory(LiveChannel,path,true,null,token);
                    p.points.Insert(0,path);p.last=Now();p.fingerprint=result.fingerprint;p.linked=result.linked;p.error=null;SavePointPolicy(p);
                    while(p.points.Count>p.keep){
                        string old=p.points[p.points.Count-1];
                        if(!String.Equals(Path.GetDirectoryName(Path.GetFullPath(old)),Path.GetFullPath(p.folder),StringComparison.OrdinalIgnoreCase)
                           ||!Regex.IsMatch(Path.GetFileName(old),@"\AAIPhotoStudio-\d{8}-\d{6}-[a-f0-9]{32}\z"))throw new IOException("恢复点清单无效。");
                        if(Directory.Exists(old))RetirePoint(old,token);
                        p.points.RemoveAt(p.points.Count-1);SavePointPolicy(p);
                    }
                }catch(OperationCanceledException){throw;}
                catch(Exception e){
                    string reason=e.GetBaseException().Message;
                    if(p.error!=reason){p.error=reason;SavePointPolicy(p);}
                    if(force)throw;
                }
                return p;
            }
        }
    }
}
