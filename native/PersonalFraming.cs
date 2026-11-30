using System;
using System.Collections.Generic;
using System.IO;

namespace AIPhotoStudio
{
    public sealed partial class StudioWorkspace
    {
        private const string LastOutputKey="export-defaults/v1";
        private string SettingText(string name){return (string)db.Scalar("SELECT value FROM settings WHERE name=?",name);}
        private void PutSetting(string name,string value){db.Run("INSERT OR REPLACE INTO settings(name,value) VALUES(?,?)",name,value);}
        internal ShareProfile EffectiveProfile(ShareProfile profile,string photo)
        {
            if(String.IsNullOrEmpty(photo)||!profile.options.ContainsKey("layout"))return profile;
            lock(gate){
                string saved=SettingText("photo-framing/v1/"+photo+"/"+profile.id);
                if(saved!=null){
                    var point=json.Deserialize<double[]>(saved);
                    profile.options["positionX"]=point[0];profile.options["positionY"]=point[1];
                }
                return profile;
            }
        }
        internal ShareProfile SavePhotoFraming(Dictionary<string,object> args)
        {
            lock(gate)return db.Transaction<ShareProfile>(true,delegate{
                string photo=StudioBridge.TextOf(args,"id");
                VerifyPreviewRevision(photo,Convert.ToInt64(args["revision"]));
                var profile=ReadShareProfile(StudioBridge.Map(args["profile"]));
                if(!profile.options.ContainsKey("layout"))throw new ArgumentException("请选择指定宽高的分享规格。");
                string key="photo-framing/v1/"+photo+"/"+profile.id;
                if(args.ContainsKey("reset")&&Object.Equals(args["reset"],true))db.Run("DELETE FROM settings WHERE name=?",key);
                else PutSetting(key,json.Serialize(new[]{ExportCanvas.Fraction(args,"positionX"),ExportCanvas.Fraction(args,"positionY")}));
                return EffectiveProfile(profile,photo);
            });
        }
        internal sealed class RecentOutput
        {
            public string photo,directory,profileId;
            public Dictionary<string,object> options;
        }
        internal void RememberOutput(string id,string target,StudioBridge.ExportSettings settings)
        {
            lock(gate)PutSetting(LastOutputKey,json.Serialize(new RecentOutput{photo=id,directory=Path.GetDirectoryName(target),
                profileId=settings.ProfileId,options=settings.Record()}));
        }
        internal RecentOutput ExportDefaults(string id)
        {
            lock(gate){
                string text=SettingText(LastOutputKey);
                if(text==null)return null;
                var recent=json.Deserialize<RecentOutput>(text);
                if(recent.options.ContainsKey("layout")){
                    if(recent.photo!=id){recent.options["positionX"]=.5;recent.options["positionY"]=.5;}
                    string baseProfile=String.IsNullOrEmpty(recent.profileId)?null:SettingText(ShareProfilePrefix+recent.profileId);
                    if(baseProfile!=null&&(recent.photo!=id||SettingText("photo-framing/v1/"+id+"/"+recent.profileId)!=null)){
                        var profile=EffectiveProfile(json.Deserialize<ShareProfile>(baseProfile),id);
                        foreach(string axis in new[]{"positionX","positionY"})
                            if(profile.options.ContainsKey(axis))recent.options[axis]=profile.options[axis];
                    }
                }
                return recent;
            }
        }
        internal string LastOutputDirectory()
        {
            lock(gate){
                string text=SettingText(LastOutputKey);
                string dir=text==null?null:json.Deserialize<RecentOutput>(text).directory;
                return Directory.Exists(dir)?dir:"";
            }
        }
    }
}
