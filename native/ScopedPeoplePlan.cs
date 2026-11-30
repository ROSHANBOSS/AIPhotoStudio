using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace AIPhotoStudio
{
    internal static class ScopedPeoplePlan
    {
        private const string Target=@"(?:(?:最?[左右][侧边](?:的)?(?:这个|那位|这位)?(?:人物|人|脸))|(?:选中|这位|那个|这个)(?:的)?(?:人物|人脸|人)|[他她](?:的)?(?:脸部?|面部))";
        private const string Protected=@"(?:窗外|背景|其他人|其它人|别人|邻人|旁人|其余人物|其他地方|其他区域|其他部分|全局曝光|整体曝光|[左右][侧边]的?(?:人物|人|脸))";
        private const string Keep=@"(?:不要|不能|别|不)(?:再)?(?:改动|改变|变动|影响|提亮|调整|改|变|动|碰)|(?:保持|保留)(?:原样|不变)";
        private static bool ProtectedClause(string clause)
        {
            return Regex.IsMatch(clause,"^(?:"+Protected+")(?:"+Keep+")$|^(?:"+Keep+")(?:"+Protected+")$|^保持"+Protected+"(?:原样|不变)$");
        }
        private static void VerifySide(string side,int index,PhotoPerson[] people,BodySubjectInfo[] faces,BodySubjectInfo[] bodies,bool protecting)
        {
            if(side.Length==0)return;
            var boxes=people.Select(p=>p.manualBox??(p.faceIndex.HasValue?faces[p.faceIndex.Value].box:p.bodyIndex.HasValue?bodies[p.bodyIndex.Value].box:null)).ToArray();
            var active=boxes[index];
            if(active==null||boxes.Length<2)
                throw new InvalidOperationException("方向不足以确认人物。请点选目标后输入“提亮选中人物”。");
            double x=active.x+active.w/2;
            bool left=side=="左";
            var others=boxes.Where((b,i)=>i!=index&&b!=null).ToArray();
            bool definitelySide=others.All(b=>(left?1:-1)*(b.x+b.w/2-x)>Math.Min(active.w,b.w)*.30);
            bool anotherOnSide=others.Any(b=>(left?1:-1)*(x-b.x-b.w/2)>Math.Min(active.w,b.w)*.30);
            if(protecting?!anotherOnSide:!definitelySide)
                throw new InvalidOperationException("所选人脸与方向不一致或位置太近。请重新点人并确认范围。");
        }
        internal static Dictionary<string,object> Try(string text,string scope,Dictionary<string,double> values,string[] locks,Dictionary<string,object> analysis,string[] history)
        {
            bool follow=Regex.IsMatch(text.Trim(),@"^(?:请)?再少一点[。！]?$");
            string previous=(history??new string[0]).LastOrDefault()??"";
            var step=Regex.Match(previous,@"^(?<key>portrait_p\d+_light|local_m\d+_exposure)=(?<a>[-+0-9.eE]+)->(?<b>[-+0-9.eE]+)$");
            var clauses=Regex.Split(text.Trim(),@"[，,。；;！!?？\r\n]+|并且|然后").Select(s=>s.Trim()).Where(s=>s.Length>0).ToArray();
            bool spatial=Regex.IsMatch(text,"[左右][边侧]的?人|选中人物(?:的脸)?$|(?:不要|别)(?:提亮|调亮)|(?:脸|面部)(?:不要|别)提亮")&&Regex.IsMatch(text,"提亮|亮一|变亮")||
                Regex.IsMatch(text,Protected)&&Regex.IsMatch(text,Keep)||Regex.IsMatch(text,"只动这里|那里别动");
            if(!(follow&&step.Success)&&!spatial)return null;
            var faceList=PortraitAssets.Describe(values);var bodyList=BodyAssets.Describe(values);
            var people=PhotoPeople.Describe(values,bodyList,faceList);
            if(follow&&!step.Value.StartsWith("portrait_")&&!people.Any(p=>p.maskSlot.HasValue&&step.Groups["key"].Value==LocalEdits.ToneKey(p.maskSlot.Value,"exposure")))return null;
            object n;
            int index=analysis.TryGetValue("subjectNumber",out n)?Convert.ToInt32(n)-1:-1;
            if(index<0||index>=people.Length)throw new InvalidOperationException("先点选要提亮的人脸，再发送这条指令。");
            var person=people[index];bool manual=person.maskSlot.HasValue;
            if(!manual&&!person.faceIndex.HasValue)throw new InvalidOperationException("先点选要提亮的人脸，再发送这条指令。");
            if(!String.IsNullOrEmpty(scope)&&scope!="all"&&scope!=(manual?"独立蒙版":"人像"))throw new InvalidOperationException("这条人脸调整超出了选定模块。");
            string key=manual?LocalEdits.ToneKey(person.maskSlot.Value,"exposure"):PortraitControls.Key(person.faceIndex.Value,"light");
            if(locks.Contains(key))throw new InvalidOperationException("所选人脸的这项调整已锁定或要求保留。");
            if(!manual&&!PortraitAssets.CanAdjust(values,key))throw new InvalidOperationException("这张脸的相应部位无法可靠定位。");
            var spec=Imaging.Controls.First(s=>s.key==key);
            double before=values[key],next;
            if(follow){
                if(step.Groups["key"].Value!=key)throw new InvalidOperationException("上一步调整了另一张脸，请先选中对应的人脸。");
                double a=Double.Parse(step.Groups["a"].Value,CultureInfo.InvariantCulture),b=Double.Parse(step.Groups["b"].Value,CultureInfo.InvariantCulture);
                if(Math.Abs(b-before)>.000001)throw new InvalidOperationException("上次调整的数值已经变化，请重新指定目标。");
                next=Math.Round((a+b)/2/spec.step,MidpointRounding.AwayFromZero)*spec.step;
            }else{
                int actions=0;
                foreach(string clause in clauses){
                    string side=Regex.Match(clause,"([左右])[边侧]").Groups[1].Value;
                    if(ProtectedClause(clause)){VerifySide(side,index,people,faceList,bodyList,true);continue;}
                    string target="(?:"+Target+"(?:的)?(?:脸部?|面部)?|选中人物|脸部?|人脸|面部)";
                    string bright="(?:稍微|轻微|略微)?(?:提亮|变亮|亮一些|亮一点)(?:一些|一点点?)?";
                    if(!Regex.IsMatch(clause,"^(?:请)?(?:只|仅)?(?:把|让)?(?:"+target+"(?:只|仅)?"+bright+"|"+bright+target+"(?:一点点?|一些)?)$"))
                        throw new InvalidOperationException("请点选一张脸并单独说明提亮范围。当前指令未生成提案。");
                    VerifySide(side,index,people,faceList,bodyList,false);actions++;
                }
                if(actions!=1)throw new InvalidOperationException("请点选一张脸并单独说明提亮范围。当前指令未生成提案。");
                next=Math.Min(spec.max,before+(manual?.25:6));
            }
            next=Math.Round(next,5);
            if(Math.Abs(next-before)<.000001)throw new InvalidOperationException("此次没有需要改变的人脸参数。");
            return new Dictionary<string,object>{{"label","人脸 "+(index+1)+" · 局部提亮"},{"message","仅调整所选人脸范围。请在预览中核对邻人及背景。"},{"values",new Dictionary<string,double>{{key,next}}}};
        }
    }
}
