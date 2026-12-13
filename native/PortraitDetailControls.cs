using System;
using System.Collections.Generic;
using System.Linq;

namespace AIPhotoStudio
{
    internal static class PortraitDetailControls
    {
        internal static readonly string[] Keys={
            "left_eye_tilt","right_eye_tilt","left_brow_height","right_brow_height","brow_spacing",
            "left_brow_arch","right_brow_arch","left_brow_tail","right_brow_tail",
            "nose_tip","nose_tip_width","nose_length","philtrum","lip_peak","left_mouth_corner","right_mouth_corner",
            "left_temple","right_temple","left_cheekbone","right_cheekbone","left_cheek_width","right_cheek_width",
            "left_cheek_lift","right_cheek_lift","double_chin","chin_shadow","smile","teeth_yellow","teeth_even",
            "gum_show","brow_color","lip_color","blush","hair_part","hair_smooth","hair_volume","hairline","hair_temple","hair_flyaway",
            "selfie_perspective","left_brow_thickness","right_brow_thickness","left_brow_tail_length","right_brow_tail_length",
            "nose_size","mouth_size","upper_lip_fullness_position","lower_lip_fullness_position","match_left_eye","match_right_eye","lip_swatch","eye_size_natural","left_iris_size","right_iris_size","lip_lightness","lip_saturation","makeup_fade","id_face_symmetry","skin_mature_detail","lip_relief","shadow_makeup_fade","jaw_profile","pigment_soft","eyeliner_fade","mascara_fade",
            "pigment_guard","pigment_feather"
        };
        internal static readonly string[] Labels={
            "画面左眼眼尾倾斜","画面右眼眼尾倾斜","画面左眉高度","画面右眉高度","眉间距",
            "画面左眉眉峰","画面右眉眉峰","画面左眉眉尾高度","画面右眉眉尾高度",
            "鼻尖上翘","鼻头宽度","鼻长","人中长度","唇峰高度","画面左嘴角高度","画面右嘴角高度",
            "画面左侧太阳穴饱满度","画面右侧太阳穴饱满度","画面左侧颧弓宽度","画面右侧颧弓宽度","画面左颊宽度","画面右颊宽度",
            "画面左颊提拉","画面右颊提拉","收紧颌下软组织","减淡颌下阴影","自然微笑","牙齿减黄","齿色均匀",
            "减少露龈","眉色加深","自然唇色","轻腮红","减淡发缝露白","局部顺发","头顶蓬松","发际线微调","鬓角浓度","减淡发缘杂丝",
            "近拍脸部透视校正","画面左眉粗细","画面右眉粗细","画面左眉眉尾长度","画面右眉眉尾长度",
            "整鼻大小","整嘴大小","上唇丰满位置（两侧至中央）","下唇丰满位置（两侧至中央）","向画面左眼看齐","向画面右眼看齐","唇妆色号","整眼大小（自然比例）","画面左眼虹膜大小","画面右眼虹膜大小","唇妆明度","唇妆饱和度","减淡原唇妆与腮红","证件照五官对称","成熟肤质细纹","唇妆立体度","淡化眼影颜色","侧脸颌缘提收","深斑柔和净化","减淡上眼线","减淡睫毛膏",
            "斑缘与皮纹保护","保留点外沿过渡"
        };
        internal static readonly HashSet<string> Dev24Keys=new HashSet<string>(StringComparer.Ordinal){
            "eye_size_natural","left_iris_size","right_iris_size","lip_lightness","lip_saturation","makeup_fade","id_face_symmetry","skin_mature_detail","lip_relief"
        };
        internal static int Minimum(string suffix){
            if(Dev24Keys.Contains(suffix))return suffix=="makeup_fade"||suffix=="id_face_symmetry"||suffix=="skin_mature_detail"?0:-100;
            int i=Array.IndexOf(Keys,suffix);
            return i>=0&&i<Array.IndexOf(Keys,"double_chin")||suffix=="hairline"||
                i>=Array.IndexOf(Keys,"left_brow_thickness")&&i<=Array.IndexOf(Keys,"lower_lip_fullness_position")?-100:0;
        }
        internal static readonly HashSet<string> AppearanceKeys=new HashSet<string>(StringComparer.Ordinal){
            "double_chin","chin_shadow","teeth_yellow","teeth_even","gum_show","brow_color","lip_color","lip_swatch","lip_lightness","lip_saturation","makeup_fade","lip_relief","blush","skin_mature_detail","shadow_makeup_fade","eyeliner_fade","mascara_fade",
            "hair_part","hair_smooth","hair_volume","hairline","hair_temple","hair_flyaway"
        };
        // Resolve the actual catalog order once. Other development-only sets can append their own controls.
        private static readonly Lazy<Dictionary<string,int>> catalog=new Lazy<Dictionary<string,int>>(()=>
            PortraitControls.Keys.Select((k,i)=>new {k,i}).ToDictionary(p=>p.k,p=>p.i,StringComparer.Ordinal));
        internal static double Amount(double[] values,string suffix){
            int i;return catalog.Value.TryGetValue(suffix,out i)&&i<values.Length?values[i]:0;
        }
    }
}
