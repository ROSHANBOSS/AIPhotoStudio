using System;
using System.Collections.Generic;
using System.Linq;

namespace AIPhotoStudio
{
    public sealed partial class StudioWorkspace
    {
        internal sealed class PersonalLook
        {
            public string name;
            public Dictionary<string,double> values;
        }
        private const string PersonalLooksKey="portrait-looks/v1";
        private List<PersonalLook> ReadPersonalLooks()
        {
            string text=SettingText(PersonalLooksKey);
            return text==null?new List<PersonalLook>():json.Deserialize<List<PersonalLook>>(text);
        }
        internal object LipPalette(Dictionary<string,object> args,bool change)
        {
            const string key="portrait-lip-palette/v1";
            lock(gate){
                Func<List<int>> read=()=>json.Deserialize<List<int>>(SettingText(key)??"[]");
                if(!change)return read();
                return db.Transaction<object>(true,delegate{
                    Fields(args,"color","remove");
                    long raw=IntegerArg(args,"color");
                    if(raw<0||raw>0xffffff)throw new ArgumentOutOfRangeException("color");
                    object remove=Arg(args,"remove");
                    if(!(remove is bool))throw new ArgumentException("remove");
                    int color=(int)raw;
                    var colors=read();colors.Remove(color);
                    if(!(bool)remove){
                        if(colors.Count>=12)throw new InvalidOperationException("最多收藏 12 个色号，请先移除一个。");
                        colors.Insert(0,color);
                    }
                    PutSetting(key,json.Serialize(colors));return colors;
                });
            }
        }
        internal object PersonalLooks(Dictionary<string,object> args,bool save)
        {
            lock(gate){
                if(!save)return ReadPersonalLooks();
                return db.Transaction<object>(true,delegate{
                    Fields(args,"id","revision","keys","name");
                    State state=Editable(args);
                    string name=TextArg(args,"name",60).Trim();
                    if(name.Length==0)throw new ArgumentException("请输入预设名称。");
                    var looks=ReadPersonalLooks();
                    if(looks.Any(l=>String.Equals(l.name,name,StringComparison.OrdinalIgnoreCase)))
                        throw new ArgumentException("这个名称已有预设，请换一个名称。");
                    var keys=Keys(Arg(args,"keys"));
                    var people=keys.Select(PortraitControls.Index).Distinct().ToArray();
                    if(people.Length!=1||people[0]<0)throw new ArgumentException("请选择同一个人的调整。");
                    var values=keys.Where(k=>state.Values[k]!=0).ToDictionary(PortraitControls.Suffix,k=>state.Values[k]);
                    if(values.Count==0)throw new InvalidOperationException("所选部位还没有调整。");
                    looks.Add(new PersonalLook{name=name,values=values});
                    PutSetting(PersonalLooksKey,json.Serialize(looks));
                    return looks;
                });
            }
        }
    }
}