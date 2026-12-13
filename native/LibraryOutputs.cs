#if !STABLE
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Linq;
using System.Globalization;

namespace AIPhotoStudio
{
    // The catalog is keyed by photo id, never by the base file name. The last write
    // per photo and preset is checked on demand, without opening or hashing originals.
    internal sealed class OutputRecord
    {
        public string path,recipe,options;
        public long bytes,stamp;
        public int width,height;
    }
    public sealed partial class StudioWorkspace
    {
        private const string OutputPrefix="output-check/v1/";
        private static string Signature(StudioBridge.ExportSettings settings)
        {
            return String.Join("|",settings.Record().OrderBy(p=>p.Key,StringComparer.Ordinal)
                .Select(p=>p.Key+"="+Convert.ToString(p.Value,CultureInfo.InvariantCulture)));
        }
        internal void TrackOutput(string id, IDictionary<string,double> values,string path,ExportMeasure info,
            StudioBridge.ExportSettings settings,string profile)
        {
            string recipe=ShareRecipeKey(values);
            var item=new OutputRecord{path=path,recipe=recipe,width=info.width,height=info.height,bytes=info.bytes,
                options=Signature(settings),stamp=File.GetLastWriteTimeUtc(path).Ticks};
            lock(gate){
                string encoded=json.Serialize(item);
                db.Transaction<object>(true,delegate{
                    if(!String.IsNullOrEmpty(profile))PutSetting(OutputPrefix+id+"/"+profile,encoded);
                    PutSetting(OutputPrefix+id+"/",encoded);
                    return null;
                });
            }
        }
        private static string CheckLocalOutput(OutputRecord item)
        {
            // Check local files only. A disconnected share is not evidence of deletion.
            if(String.IsNullOrWhiteSpace(item.path)||item.path.StartsWith(@"\\")||!Path.IsPathRooted(item.path))return "offline";
            try{
                var drive=new DriveInfo(Path.GetPathRoot(item.path));
                if(drive.DriveType==DriveType.Network||!drive.IsReady)return "offline";
                var info=new FileInfo(item.path);
                if(!info.Exists)return "missing";
                if(info.Length!=item.bytes||info.LastWriteTimeUtc.Ticks!=item.stamp)return "replaced";
                return "current";
            }catch(IOException){return "offline";}catch(UnauthorizedAccessException){return "offline";}
        }
        private object CheckOneOutput(string id,string profile)
        {
            OutputRecord item;string recipe,options=null;
            lock(gate){
                string raw=SettingText(OutputPrefix+id+"/"+profile);
                if(raw==null&&profile.Length==0)raw=SettingText("single-export/v1/"+id);
                if(raw==null)return new {id,status="none"};
                item=json.Deserialize<OutputRecord>(raw);
                recipe=ShareRecipeKey(ValuesFor(id));
                if(profile.Length>0){
                    var spec=ShareProfiles(id).FirstOrDefault(r=>r.id==profile);
                    if(spec==null)throw new ArgumentException("找不到这个分享规格。");
                    options=Signature(StudioBridge.ExportSettings.Read(spec.options));
                }
            }
            string status=CheckLocalOutput(item);
            bool changed=recipe!=item.recipe||options!=null&&options!=item.options;
            if(status=="current"&&changed)status="stale";
            return new { id,status,changed,item.path,item.width,item.height,item.bytes };
        }
        internal object[] CheckLibraryOutputs(string[] ids,string profile,CancellationToken token)
        {
            if(ids==null||ids.Length>40||ids.Any(id=>String.IsNullOrEmpty(id)||id.Length>100||id.IndexOfAny(new[]{'/','\\'})>=0)
                ||profile.Length>100||profile.IndexOfAny(new[]{'/','\\'})>=0)throw new ArgumentException("成品检查范围无效。");
            var result=new List<object>();
            foreach(var id in ids.Distinct(StringComparer.Ordinal)){
                token.ThrowIfCancellationRequested();
                try{result.Add(CheckOneOutput(id,profile));}
                catch(OperationCanceledException){throw;}
                catch(Exception){result.Add(new{id,status="unknown"});}
            }
            return result.ToArray();
        }
    }
}
#endif
