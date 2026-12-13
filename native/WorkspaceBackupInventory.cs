using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace AIPhotoStudio
{
    public sealed partial class StudioWorkspace
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr security,uint disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        private static extern bool DeviceIoControl(SafeFileHandle handle,uint control,byte[] input,int inputSize,byte[] output,int size,out int used,IntPtr overlapped);
        private static string VolumeKind(string root)
        {
            if(root==null||root.StartsWith(@"\\"))return "network";
            var drive=new DriveInfo(root);
            if(drive.DriveType==DriveType.Removable)return "external";
            if(drive.DriveType==DriveType.Network)return "network";
            if(drive.DriveType!=DriveType.Fixed)return "unknown";
            using(var volume=CreateFile(@"\\.\"+root.Substring(0,2),0,3,IntPtr.Zero,3,0,IntPtr.Zero)){
                var info=new byte[1024];int count;
                if(!volume.IsInvalid&&DeviceIoControl(volume,0x2d1400,new byte[12],12,info,info.Length,out count,IntPtr.Zero)&&count>=32)
                {
                    int bus=BitConverter.ToInt32(info,28);
                    if(new[]{4,7,12,13}.Contains(bus))return "external";
                }
            }
            return "fixed";
        }
        private const string CarryQuery="SELECT DISTINCT pp.project_id,COALESCE(v.original_id,pp.photo_id) FROM project_photos pp "+
            "LEFT JOIN photo_versions v ON v.photo_id=pp.photo_id WHERE pp.photo_id NOT IN (SELECT photo_id FROM removed_photos) ORDER BY 1,2";
        private static string CarryAsset(OriginalRecord item)
        {
            if(String.IsNullOrEmpty(item.Hash)||String.IsNullOrEmpty(item.Path))return null;
            string key="Originals/"+HexDigest(Convert.FromBase64String(item.Hash))+Path.GetExtension(item.Path).ToLowerInvariant();
            return System.Text.RegularExpressions.Regex.IsMatch(key,AssetPattern)?key:null;
        }
        private static string CarryStamp(IEnumerable<OriginalRecord> records)
        {
            var data=String.Join("\n",records.OrderBy(r=>r.Id,StringComparer.Ordinal).Select(r=>r.Id+"|"+r.Hash+"|"+r.Path));
            using(var sha=System.Security.Cryptography.SHA256.Create())
                return HexDigest(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(data)));
        }

        // Only the disposable database copy changes ownership. This remains
        // a full library backup, not an album-only export or a share package.
        private static Dictionary<string,string> CarryOriginals(WorkspaceDb copy,string project,string stamp,CancellationToken token)
        {
            var media=new Dictionary<string,string>(StringComparer.Ordinal);
            if(String.IsNullOrEmpty(project))return media;
            var ids=new HashSet<string>(copy.Rows(CarryQuery).Where(r=>Equals(r[0],project)).Select(r=>(string)r[1]));
            var originals=copy.Rows(SourceColumns+" WHERE "+PrimaryOriginal+" AND "+NeededOriginal)
                .Select(SourceFrom).Where(r=>ids.Contains(r.Id)).ToList();
            if(ids.Count==0||ids.Count!=originals.Count||stamp!=CarryStamp(originals))
                throw new InvalidDataException("相册内容已变，请重新核对原片清单。");
            foreach(var r in originals){
                token.ThrowIfCancellationRequested();
                if(copy.Scalar("SELECT asset FROM managed_originals WHERE photo_id=?",r.Id)!=null)continue;
                var asset=CarryAsset(r);
                if(asset==null||!LocalOriginalAvailable(r,token)||copy.Scalar("SELECT sha256 FROM photo_sources WHERE photo_id=?",r.Id) as string != r.Hash)
                    throw new InvalidDataException("选中相册有离线或未核验的原片，请先找回原片。");
                PlainPath(Path.GetDirectoryName(r.Path));PlainEntry(r.Path);
                media[asset]=r.Path;
                copy.Run("INSERT INTO managed_originals(photo_id,asset,name) VALUES(?,?,?)",r.Id,asset,Path.GetFileName(r.Path));
            }
            return media;
        }
        internal object BackupOriginals(CancellationToken token)
        {
            List<object[]> records,links;HashSet<string> owned;
            lock(gate){
                links=db.Rows(CarryQuery);
                records=db.Rows(SourceColumns+" WHERE "+PrimaryOriginal+" AND "+NeededOriginal+" ORDER BY p.path");
                owned=new HashSet<string>(db.Rows("SELECT photo_id FROM managed_originals").Select(r=>(string)r[0]));
            }
            int carried=0,external=0,offline=0;
            var drives=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var rows=new List<object>();
            var sources=new Dictionary<string,OriginalRecord>();var ready=new HashSet<string>();
            foreach(var item in records){
                token.ThrowIfCancellationRequested();var r=SourceFrom(item);string root=Path.GetPathRoot(r.Path)??"";
                string kind;if(!drives.TryGetValue(root,out kind))drives[root]=kind=VolumeKind(root);
                bool inPackage=owned.Contains(r.Id),available=LocalOriginalAvailable(r,token);
                if(inPackage)carried++;else if(kind=="external")external++;
                if(!available)offline++;
                sources[r.Id]=r;
                if(available&&(inPackage||CarryAsset(r)!=null))ready.Add(r.Id);
                rows.Add(new{id=r.Id,path=r.Path,volume=kind,available,inPackage});
            }
            var albums=links.GroupBy(row=>(string)row[0]).Select(g=>{
                string[] ids=g.Select(row=>(string)row[1]).ToArray();
                var list=ids.Where(sources.ContainsKey).Select(id=>sources[id]).ToList();
                var extra=list.Where(r=>!owned.Contains(r.Id)).ToList();
                return new{id=g.Key,ids,more=extra.Count,bytes=extra.Sum(r=>r.KnownBytes??0),
                    unknown=extra.Count(r=>!r.KnownBytes.HasValue),missing=ids.Count(id=>!ready.Contains(id)),stamp=CarryStamp(list)};
            }).ToArray();
            return new{total=rows.Count,carried,external,offline,rows,albums};
        }
    }
}
