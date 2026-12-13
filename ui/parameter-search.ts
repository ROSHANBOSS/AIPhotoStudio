import {localize} from './locale';
import type {Control} from './model';
import {groupName} from './model';

const everyday: Record<string, string[]> = {
  temperature: ['tooyellow','toowarm','toocold','tooblue','toocool','whitebalance','偏黄','太黄','发黄','偏蓝','太蓝','发蓝','太冷','太暖','冷一点','暖一点','白平衡'],
  tint: ['toogreen','toopink','toopurple','偏绿','发绿','偏紫','发紫','偏粉'],
  exposure: ['toodark','toobright','underexposed','overexposed','太暗','太黑','太亮','曝光不足','曝光过度','亮一点','暗一点','提亮','压暗'],
  highlights: ['brightsky','blownhighlights','过曝','白成一片','天空太亮','亮部太亮','高光太亮'],
  shadows: ['darkshadows','shadowsaretoodark','暗部','阴影太黑','黑成一片','逆光太暗','看不清暗处'],
  contrast: ['flat','washedout','发灰','太灰','灰蒙蒙','没层次','反差大','反差小'],
  dehaze: ['发灰','太灰','灰蒙蒙','有雾','雾蒙蒙','去雾气'],
  saturation: ['太艳','太鲜艳','颜色太浓','颜色太淡','掉色','鲜艳一点'],
  vibrance: ['颜色太淡','没气色','不够鲜艳'],
  sharpness: ['不够清楚','有点糊','太糊','不清晰'],
  noise: ['noisy','grainy','噪点','颗粒太多','画面很脏','噪声'],
  noise_chroma: ['彩噪','红绿杂点','夜景彩斑','色度噪点'],
  noise_luma: ['灰色颗粒','明暗噪点','亮度噪点','夜景颗粒'],
};

const normalize = (value: string) => value.normalize('NFKC').toLowerCase().replace(/[\s，。！？、,.!?]+/g, '');

const portraitTerms:[RegExp,RegExp][]=[
  [/侧脸|侧颌|侧面下巴|profilejaw/,/^jaw_profile$/],
  [/眼线|卸眼妆|eyeliner/,/^eyeliner_fade$/],
  [/睫毛|卸眼妆|mascara/,/^mascara_fade$/],
  [/保护头发|护发|护耳环|发丝保护|protecthair/,/^jaw_hair_guard$/],
  [/密斑|深斑|深色斑|祛斑|去斑|淡雀斑|淡化雀斑|freckles|darkspots/,/^pigment_/],
  [/痘印|祛痘|去痘|acne/,/^acne_/],
  [/口红|唇膏|lipstick/,/^lip_(swatch|color|saturation|lightness|relief)/],
  [/瘦脸|小脸|收脸|收颌|下颚|jawline/,/^(slim|jaw|chin_width)/],
  [/大眼|放大眼|bigeyes/,/eye_(size|width|height)/],
  [/祛眼袋|去眼袋|熊猫眼|darkcircles/,/^(under_eye|eye_bag|eye_circle)/],
  [/肤色统一|统一肤色|手臂色差|手部色差|skintone/,/^(skin_arm|skin_neck|mixed_light)/],
  [/膝盖|膝部|膝关节|knee/,/^skin_knee_shadow$/],
  [/眼尾纹|鱼尾纹|眼角纹|crowsfeet/,/^skin_crow_feet$/],
  [/手纹|指纹|指节|手指|knuckle|finger/,/^skin_finger_detail$/],
  [/鼻子|缩鼻|瘦鼻/,/^nose_/],
];

export function parameterSearch(query: string) {
  const term = normalize(query);
  const aliases=portraitTerms.filter(([word])=>word.test(term)).map(([,suffix])=>suffix);
  const faceLight = /darkface|faceistoodark|brightenface/.test(term)||/(?:脸|人像|皮肤|肤色|人脸|脸部|面部)(?:看起来|显得|有点|太|很|有些|偏)?(?:暗|黑)|(?:提亮|调亮)(?:一下|一点)?(?:人脸|脸|肤色)|(?:人脸|脸部|皮肤|肤色)提亮/.test(term);
  const keys = new Set(Object.keys(everyday).filter(key => everyday[key].some(word => term.includes(word))));
  return {
    faceLight,
    matches: (c: Control, group: string) => !term ||
      normalize(c.label+' '+c.key+' '+groupName(group)+' '+localize(c.label)+' '+localize(groupName(group))).includes(term) || normalize(c.group).includes(term) ||
      !faceLight && keys.has(c.key) ||
      c.key.startsWith('portrait_p')&&aliases.some(regex=>regex.test(c.key.replace(/^portrait_p\d+_/,''))),
  };
}
