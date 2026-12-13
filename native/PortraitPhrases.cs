#if !STABLE
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace AIPhotoStudio
{
    public static partial class Planner
    {
        // Interpret whole clauses. A partial English match must not discard a
        // condition such as "except", "not", a second target or a person number.
        private static readonly Dictionary<string,string> FacePhrases=new Dictionary<string,string>{
            {"jaw","收下颌线"},{"jawline","收下颌线"},{"chin width","下巴宽度"},{"chin length","下巴长度"},
            {"mouth width","嘴巴宽度"},{"nose width","鼻翼宽度"},{"eye spacing","眼距"},
            {"left eye","画面左眼大小"},{"right eye","画面右眼大小"},{"eyes","眼睛大小"},
            {"left eye width","画面左眼宽度"},{"right eye width","画面右眼宽度"},
            {"left eye height","画面左眼高度"},{"right eye height","画面右眼高度"},
            {"eye height","眼睛高度"},{"eye width","眼睛宽度"},{"upper lip","上唇厚度"},{"lower lip","下唇厚度"},
            {"skin smoothing","保留纹理磨皮"},{"dark circles","淡化黑眼圈"},{"redness","减淡泛红"},
            {"teeth whitening","牙齿美白"},{"freckles","密集斑点保纹淡化"},{"skin brightness","皮肤提亮"}
        };
        private static string PlainFaceClause(string original)
        {
            string s=Regex.Replace(original.Trim().ToLowerInvariant(),@"\s+"," ");
            if(Regex.IsMatch(s,@"^(?:a little|slightly) (?:less|weaker)$"))return "再少一点";
            if(Regex.IsMatch(s,@"^(?:a little|slightly) (?:more|stronger)$"))return "再多一点";
            s=Regex.Replace(s,@"^please ","");
            var m=Regex.Match(s,@"^(?:set )?(?<part>[a-z ]+?) *(?:to|=|设为|调到|改成) *(?<n>[+-]?\d+)$");
            string label;
            if(m.Success&&FacePhrases.TryGetValue(m.Groups["part"].Value.Trim(),out label))return label+"设为"+m.Groups["n"].Value;
            m=Regex.Match(s,@"^(?<cmd>undo|reset|keep|leave|don't change|do not change|increase|decrease) (?:the )?(?<part>[a-z ]+?)(?: (?<degree>unchanged|slightly|a little|by \d+))?$");
            if(m.Success&&FacePhrases.TryGetValue(m.Groups["part"].Value.Trim(),out label)){
                string command=m.Groups["cmd"].Value,degree=m.Groups["degree"].Value;
                if(command=="decrease"||command=="increase"){
                    if(degree=="unchanged")throw new ArgumentException("请明确要保留还是修改该部位。");
                    return label+(command=="increase"?"增加":"减弱")+(degree.StartsWith("by ")?degree.Substring(3):degree==""?"":"一点");
                }
                if(command=="undo"||command=="reset"){
                    if(degree!="")throw new ArgumentException("请单独说明要回退的部位。");
                    return label+(command=="undo"?"撤销上次":"重置");
                }
                if(m.Groups["part"].Value=="left eye")return "左眼保持原样";
                if(m.Groups["part"].Value=="right eye")return "右眼保持原样";
                return label+"保持不变";
            }
            m=Regex.Match(s,@"^(?<cmd>smooth skin|soften dark circles|whiten teeth|slim jawline|fade freckles|reduce redness)(?: (?<degree>slightly|a little|by \d+))?$");
            if(m.Success){
                string name=new Dictionary<string,string>{{"smooth skin","磨皮"},{"soften dark circles","淡化黑眼圈"},
                    {"whiten teeth","牙齿美白"},{"slim jawline","收下颌线"},{"fade freckles","密集斑点保纹淡化"},{"reduce redness","减淡泛红"}}[m.Groups["cmd"].Value];
                string amount=m.Groups["degree"].Value;
                return name+"增加"+(amount.StartsWith("by ")?amount.Substring(3):amount==""?"":"一点");
            }
            // No unanchored replacement of foreign words. In particular reject
            // negative bilingual instructions instead of executing the positive half.
            if(Regex.IsMatch(s,@"\b(?:not|never|except|without|no|don't|dont|avoid|exclude|keep)\b")
                &&Regex.IsMatch(s,@"磨皮|下颌|嘴|眼|皮肤|下巴|额头|鼻翼|鼻梁|脸|祛红|唇|牙齿|淡斑"))
                throw new ArgumentException("请明确要保留的部位，并与调整指令分开。");
            return original;
        }
        private static string NormalizeFacePhrases(string text)
        {
            if(Regex.IsMatch(text,@"(?:不要|别|不能|无需|不必).{0,10}(?:不要|别|不能|无需|不必)")&&!Regex.IsMatch(text,"[,，；;。]"))
                throw new ArgumentException("多个保留要求请分开说明。");
            string normalized=Regex.Replace(text,@"\s+and\s+","，",Ignore);
            normalized=Regex.Replace(normalized,@"[^，,。；;！!?？\r\n]+",m=>PlainFaceClause(m.Value));
            normalized=Regex.Replace(normalized,"(?:一丢丢|一点点|一丁点|稍稍|稍微|一小点)","一点");
            normalized=Regex.Replace(normalized,"下巴颏","下巴");
            normalized=Regex.Replace(normalized,@"(?:别|不用|不许|不要|不能|不想|无需|不必|莫)(?:再)?(?:碰|改动?|调整|动|处理)(?:我的|这个|一下)?","不要动");
            normalized=Regex.Replace(normalized,@"(?:不许|不能|不想|不用|无需|不必|别再|先别|别(?!动))","不要");
            normalized=Regex.Replace(normalized,@"(?:还原|撤回|退回|撤掉|撤掉了)(?:刚才|上次|上一步)的?","撤销上次");
            normalized=Regex.Replace(normalized,@"(?:磨皮|皮肤磨皮)(?:太多了?|太重了?|过头了?|太狠了?)","磨皮减弱一点");
            normalized=Regex.Replace(normalized,@"(?:下颌线|下颚线|下颌|下颚)(?:往里|向内)?收(?:一收|一丢丢|点儿?)","收下颌线一点");
            normalized=Regex.Replace(normalized,@"(?:黑眼圈|眼下暗沉)(?:去一去|淡一点|淡点儿?|淡些)","淡化黑眼圈一点");
            return normalized;
        }
    }
}
#endif
