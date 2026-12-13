using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace AIPhotoStudio
{
    public static partial class Planner
    {
        private static readonly string[] PortraitWords={
            "亮肤|(?:皮肤|肤色|脸部?).{0,4}(?:提亮|亮一|明亮)|提亮.{0,4}(?:肤色|皮肤|脸部?)",
            "磨皮|皮肤.{0,6}(?:细腻|光滑|有点假)|恢复.{0,4}纹理","泛红|祛红|去红","均匀.{0,4}肤色|肤色.{0,4}均匀",
            "黑眼圈|眼下暗沉","眼睛.{0,4}(?:提亮|明亮|亮一)|提亮.{0,3}眼睛","眼睛.{0,4}(?:清晰|清楚|锐化)","眼白","牙齿|美白牙",
            "瘦脸|脸部宽度|脸.{0,2}瘦","下颌|下颚","下巴.{0,3}(?:长|短)","下巴.{0,3}(?:宽|窄|尖)","额头",
            "眼睛.{0,4}(?:大|小)|放大.{0,3}眼睛|缩小.{0,3}眼睛|大眼","眼距","鼻梁","鼻翼","嘴唇|唇厚|唇.{0,3}(?:厚|薄)",
            "眼宽|眼睛.{0,3}(?:宽|窄)|(?:加宽|收窄)眼睛","眼高|眼睛.{0,3}(?:高|矮)|眼裂高度","嘴宽|嘴巴.{0,3}(?:宽|窄)|嘴角间距|嘴.{0,2}(?:加宽|收窄)",
            "上嘴?唇","下嘴?唇",
            "(?!)","(?!)","(?!)","(?!)","(?!)","(?!)",
            "左颊淡斑|左脸颊淡斑","鼻梁淡斑","右颊淡斑|右脸颊淡斑","耳下过渡|颈侧过渡"
        };
        private static readonly string[] ChineseSubjectNumbers={"一","二","三","四","五","六","七","八","九","十","十一","十二","十三","十四","十五","十六"};
#if !STABLE
        // Resolve directions only as constraints on the selected face. Never
        // silently switch people. Face indices need not follow image order.
        private static readonly Regex ImagePerson=new Regex(
            @"(?:画面|照片|图中)?(?<outer>最)?(?<side>左|右)(?:侧|边|方)?的?(?:那|这)?(?:一?[个位张])?(?:人脸|人物|人|脸(?!颊|淡斑)|男生|女生|男士|女士|小孩|孩子|模特)");
        private static readonly Regex KeepMakeup=new Regex(
            @"^(?:请)?(?:保留|保持|不动|别动|不要动|不改|不要改)(?:原有的?|原来的?|原)?(?:妆容|妆面|妆)(?:不动|不变)?$");
        private static bool ShapeOnly(string key)
        {
            return Regex.IsMatch(PortraitControls.Suffix(key),@"^(?:slim|jaw|jaw_neck|chin_length|chin_width|forehead|(?:left_|right_)?eye_(?:size|height|width)|eye_spacing|nose_(?:bridge|width|size)|lips|mouth_(?:size|width)|upper_lip|lower_lip)$");
        }
        private static void CheckPosition(string text,BodySubjectInfo[] people,int index)
        {
            if(Regex.IsMatch(text,@"(?:(?:中间|前排|后排|前面|后面|旁边|另一|其他|左起|右起|左数|右数|左边第二|右边第二).{0,4}(?:人|脸|位|个|男|女|孩)|(?:左|右)(?:边|侧|方)(?!的?(?:这只|那只|一只)?眼)|(?:左|右)边的?眼前|(?:left|right)(?:most)?\s+(?:person|face|one))",RegexOptions.IgnoreCase)
                && !ImagePerson.IsMatch(text))
                throw new InvalidOperationException("人物位置不明确，请点选人脸后用编号指定。");
            var matches=ImagePerson.Matches(text);
            if(matches.Count==0)return;
            var m=matches[0];
            if(matches.Count!=1 || people.Length<2 || (people.Length>2&&!m.Groups["outer"].Success) ||
                Regex.IsMatch(text,@"(?:不要|别|除|不改|保留|不动|其余|其他|中间|前排|后排|旁边).{0,8}(?:左|右)|(?:男生|女生|男士|女士|小孩|孩子)"))
                throw new InvalidOperationException("人物位置不明确，请点选人脸后用编号指定。");
            var target=people[index].box;
            int sign=m.Groups["side"].Value=="左"?-1:1;
            for(int i=0;i<people.Length;i++){
                if(i==index)continue;
                var other=people[i].box;
                double distance=sign*((target.x+target.w*.5)-(other.x+other.w*.5));
                if(!(distance>.35*Math.Max(target.w,other.w)))
                    throw new InvalidOperationException("所选人脸与指令位置不符或人物重叠，请核对人脸编号。");
            }
        }
        private static readonly Regex ImageEye=new Regex(@"(?:画面|照片)?(?<side>左|右)(?:侧|边)?的?(?:那只|这只|一只)?眼(?:睛)?");
#endif
        internal static int SubjectNumber(string text)
        {
            int number;
            return Int32.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out number)?number:
                Array.IndexOf(ChineseSubjectNumbers,text.Replace("两","二"))+1;
        }
        private static bool TryPortraitPlan(string text,string scope,Dictionary<string,double> values,string[] locked,
            Dictionary<string,object> analysis,string[] history,out Dictionary<string,object> proposal)
        {
            proposal=null;
#if !STABLE
            if(PortraitAssets.Hash(values)!=null)text=NormalizeFacePhrases(text);
#endif
            bool namedDetail=PortraitControls.Labels.Skip(34).Any(text.Contains);
            if(PortraitAssets.Hash(values)==null){
#if !STABLE
                if(ImageEye.IsMatch(text)||ImagePerson.IsMatch(text))throw new InvalidOperationException("请先在「人像」面板中点选要精修的人脸。");
#endif
                return false;
            }
            if(!namedDetail&&Regex.IsMatch(text,"[去祛]痘|[去祛]斑|痘印|皮肤小点|小瑕疵"))
                throw new InvalidOperationException("请在「人像」中点「查找小瑕疵」，勾选想修复的位置后预览。");
            text=Regex.Replace(text,"(?:脸|下巴)(?:不要|别)(?:那么|太)尖","下巴宽一点");
            var people=PortraitAssets.Describe(values);
            object raw;
            int index=analysis!=null&&analysis.TryGetValue("faceIndex",out raw)?Convert.ToInt32(raw):people.Length==1?0:-1;
            int numberShown=analysis!=null&&analysis.TryGetValue("subjectNumber",out raw)?Convert.ToInt32(raw):index+1;
            bool follow=Regex.IsMatch(text,@"^(?:请)?(?:再多一点|再强一点|再来一点|再少一点|撤销刚才的调整|恢复上一步)[。！]?$");
            Match last=HistoryPair.Match(history==null?"":history.LastOrDefault()??"");
            var lastKey=last.Groups["key"].Value;
            if(follow&&PortraitControls.Index(lastKey)>=0){
                if(PortraitControls.Index(lastKey)!=index)throw new InvalidOperationException("上一步调整了另一张脸，请先选中对应的人脸。");
                double before,after;
                if(!TryDouble(last.Groups["a"].Value,out before)||!TryDouble(last.Groups["b"].Value,out after))return false;
#if !STABLE
                if(!values.ContainsKey(lastKey)||values[lastKey]!=after)throw new InvalidOperationException("参数已变化，请指定要调整的部位。");
#endif
                int keyIndex=Array.IndexOf(PortraitControls.Keys,PortraitControls.Suffix(lastKey));
                double delta=after-before;
                text=PortraitControls.Labels[keyIndex]+"设为"+(Regex.IsMatch(text,"撤销|恢复")?before:values[lastKey]+(text.Contains("少")?-delta:delta)).ToString(CultureInfo.InvariantCulture);
            }
#if !STABLE
            text=Regex.Replace(text,@"(?:左右眼|双眼|两只眼睛?|两眼)(?:的)?间距","眼距");
            text=Regex.Replace(text,@"左右眼|双眼|两只眼睛?|两眼","眼睛");
#endif
            bool portraitIntent=PortraitWords.Take(PortraitControls.Keys.Length).Any(pattern=>Regex.IsMatch(text,pattern));
#if !STABLE
            portraitIntent|=ImageEye.IsMatch(text);
#endif
            if(!portraitIntent&&!namedDetail)return false;
            if(index<0||index>=people.Length)throw new InvalidOperationException("请先在「人像」面板中点选要精修的人脸。");
#if !STABLE
            CheckPosition(text,people,index);
            bool preserveMakeup=false;
            text=Regex.Replace(text,@"^(?:请)?(?:只)?(?:调整|改|处理|修|给|把|对)?("+ImagePerson.ToString()+@")(?:的|进行)?(?:，|,)?","");
#endif
            if(!String.IsNullOrEmpty(scope)&&scope!="all"&&scope!="人像")throw new InvalidOperationException("这条人脸调整超出了选定模块。");
            const string numeral=@"([0-9]+|[零一二两三四五六七八九十百]+)";
            const string numberPattern=@"(?:人脸|人物)\s*"+numeral+@"|第\s*"+numeral+@"\s*(?:位|张|个)(?:人脸|脸|人物|人)";
            foreach(Match subject in Regex.Matches(text,numberPattern)){
                string n=subject.Groups[1].Success?subject.Groups[1].Value:subject.Groups[2].Value;
                int person=SubjectNumber(n);
                if(person!=numberShown)throw new InvalidOperationException("指令的人脸编号和当前选择不同，请先点选对应的人脸。");
            }
            text=Regex.Replace(text,numberPattern,"");
            if(Regex.IsMatch(text,"所有|全部|每个人|每张脸|背景|衣服|整体曝光|蒙版|祛痘|祛斑")||!namedDetail&&text.Contains("头发"))
                throw new InvalidOperationException("请单独说明所选人脸的肤质或五官调整。");
            var patch=new Dictionary<string,double>();
            var protectedKeys=new HashSet<string>(locked??new string[0]);
            foreach(string rawClause in Regex.Split(text,@"[，,。；;！!?？\r\n]+|同时|并且|然后")){
                string clause=Regex.Replace(rawClause,@"(?:但|并)?(?:请)?保留(?:皮肤)?(?:纹理|毛孔)|(?:不要|别)改变(?:原来|原有)?的?五官(?:特征)?","").Trim();
                if(clause.Length==0)continue;
#if !STABLE
                if(KeepMakeup.IsMatch(clause)){preserveMakeup=true;continue;}
                var namedIndices=Enumerable.Range(34,Math.Max(0,PortraitControls.Keys.Length-34)).Where(k=>clause.Contains(PortraitControls.Labels[k])).ToArray();
                var eye=ImageEye.Match(namedIndices.Length==0?clause:"");
                if(eye.Success){
                    string rest=clause.Remove(eye.Index,eye.Length).Trim();
                    if(eye.NextMatch().Success||rest.Contains("眼睛"))
                        throw new ArgumentException("请为每个部位单独写出方向或数值，可用逗号分开。");
                    if(Regex.IsMatch(rest,@"^(?:请|让|把|将|先|暂时|也|但|\s)*(?:保持(?:不变|原样|原状)|不变|不动|不要(?:动|改|调整)|别(?:动|改)|保留原样)$")){
                        string prefix=eye.Groups["side"].Value=="左"?"left_eye_":"right_eye_";
                        foreach(string axis in new[]{"size","width","height"})
                            protectedKeys.Add(PortraitControls.Key(index,prefix+axis));
                        foreach(string shared in new[]{"eye_size","eye_width","eye_height","eye_spacing"})
                            protectedKeys.Add(PortraitControls.Key(index,shared));
                        continue;
                    }
                    clause=ImageEye.Replace(clause,"眼睛");
                }
#endif
                int[] matches=Enumerable.Range(0,Math.Min(PortraitWords.Length,PortraitControls.Keys.Length)).Where(k=>Regex.IsMatch(clause,PortraitWords[k])||clause.Contains(PortraitControls.Labels[k])).ToArray();
#if !STABLE
                if(namedIndices.Length>0)matches=namedIndices;
                else if(matches.Contains(31)&&clause.Contains("鼻梁淡斑"))matches=matches.Where(k=>k!=16).ToArray();
#endif
                // “眼睛宽度调大” names an axis explicitly. Keep other named controls ambiguous.
                if((matches.Contains(19)||matches.Contains(20))&&!clause.Contains("眼睛大小"))
                    matches=matches.Where(k=>k!=14).ToArray();
                if(matches.Contains(22)||matches.Contains(23))matches=matches.Where(k=>k!=18).ToArray();
                if(matches.Length!=1)throw new ArgumentException("请为每个部位单独写出方向或数值，可用逗号分开。");
                int number=matches[0];
#if !STABLE
                if(eye.Success){
                    int axis=Array.IndexOf(new[]{14,19,20},number);
                    if(axis<0)throw new ArgumentException("单眼支持大小、宽度和高度，请指定其中一项。");
                    number=(eye.Groups["side"].Value=="左"?24:27)+axis;
                }
#endif
                string key=PortraitControls.Key(index,PortraitControls.Keys[number]);
                if(Regex.IsMatch(clause.Replace(PortraitControls.Labels[number],""),"不要|别动|保持|不变|保留|不动|不调整|不改|不加|不减|不需要")){protectedKeys.Add(key);continue;}
                if(PortraitControls.Keys[number]=="lip_swatch")throw new ArgumentException("请在唇妆色号中选色，再用自然唇色调整强度。");
                if(!PortraitAssets.CanAdjust(values,key))throw new InvalidOperationException("这张脸的相应部位无法可靠定位。");
                if(Regex.IsMatch(clause,"(?:恢复|撤销|还原)(?:一下)?(?:刚才|上次|之前|上一)")){
                    var previous=(history??new string[0]).Reverse().SelectMany(row=>row.Split(';')).Select(item=>HistoryPair.Match(item))
                        .FirstOrDefault(pair=>pair.Success&&pair.Groups["key"].Value==key);
                    double before,after;
                    if(previous==null||!TryDouble(previous.Groups["a"].Value,out before)||!TryDouble(previous.Groups["b"].Value,out after)||after!=values[key])
                        throw new InvalidOperationException("没有找到这张脸该参数的对应前值。");
                    if(before!=values[key])patch[key]=before;
                    continue;
                }
                if(Regex.Matches(clause,Numeric).Count>1)throw new ArgumentException("每个部位请只指定一个数值。");
                Match numeric=Regex.Match(clause,Numeric);
                bool absolute=Regex.IsMatch(clause,"设为|设到|设置为|调到|调至|改为|[=:]");
                bool reset=Regex.IsMatch(clause,"还原|重置|恢复原");
                bool decrease=Regex.IsMatch(clause,"减弱|减少|降低|调低|变矮|矮一|变短|缩短|短一|小一|缩小|调小|变小|变窄|调窄|窄一|收窄|收小|变薄|薄一|有点假|恢复.{0,4}纹理");
                if(number==9||number==10)decrease=Regex.IsMatch(clause,"放宽|加宽|宽一|减少|减弱");
                bool directed=decrease||Regex.IsMatch(clause,"增|提高|调高|拉高|高一|拉长|长一|加宽|调宽|宽一|加厚|厚一|变大|调大|大一|放大|瘦|收|亮|细腻|光滑|清晰|美白|均匀|淡化|减淡|祛红|去红|磨皮");
                if(absolute&&!numeric.Success || (!directed&&!numeric.Success&&!reset))throw new ArgumentException("请说明目标，例如「眼距设为 12」或「下巴缩短一点」。");
                double amount=numeric.Success?Double.Parse(numeric.Value,CultureInfo.InvariantCulture):Regex.IsMatch(clause,"稍|轻微|一点")?6:12;
                double next=reset?0:absolute?amount:values[key]+(decrease?-Math.Abs(amount):amount);
                if(next!=Math.Truncate(next)||next<PortraitControls.Minimum(number)||next>100)throw new ArgumentException("这项人脸调整超出了滑块范围。");
#if !STABLE
                if(patch.ContainsKey(key)&&patch[key]!=next)throw new ArgumentException("同一部位有多个目标值，请保留一个。");
#endif
                if(next!=values[key])patch[key]=next;
            }
#if !STABLE
            if(preserveMakeup&&patch.Keys.Any(k=>!ShapeOnly(k)))
                throw new InvalidOperationException("保留原妆时，请单独指定五官或轮廓。肤色与妆面调整需要另行核对。");
#endif
            if(patch.Keys.Any(protectedKeys.Contains))throw new InvalidOperationException("所选人脸的这项调整已锁定或要求保留。");
            if(patch.Count==0)throw new InvalidOperationException("此次没有需要改变的人脸参数。");
            proposal=new Dictionary<string,object>{{"values",patch},{"label","人脸 "+numberShown+" · 人像精修"},{"message","已按所选人脸生成预览，确认后写入历史。"}};
            return true;
        }
    }
}
