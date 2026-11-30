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
        internal object BackupOriginals(CancellationToken token)
        {
            List<object[]> records;HashSet<string> owned;
            lock(gate){
                records=db.Rows(SourceColumns+" WHERE "+PrimaryOriginal+" AND "+NeededOriginal+" ORDER BY p.path");
                owned=new HashSet<string>(db.Rows("SELECT photo_id FROM managed_originals").Select(r=>(string)r[0]));
            }
            int carried=0,external=0,offline=0;
            var drives=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var rows=new List<object>();
            foreach(var item in records){
                token.ThrowIfCancellationRequested();var r=SourceFrom(item);string root=Path.GetPathRoot(r.Path)??"";
                string kind;if(!drives.TryGetValue(root,out kind))drives[root]=kind=VolumeKind(root);
                bool inPackage=owned.Contains(r.Id),available=LocalOriginalAvailable(r,token);
                if(inPackage)carried++;else if(kind=="external")external++;
                if(!available)offline++;
                rows.Add(new{path=r.Path,volume=kind,available,inPackage});
            }
            return new{total=rows.Count,carried,external,offline,rows};
        }
    }
}
