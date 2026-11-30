const prompts:Record<string,string>={
  'lower the highlights':'压低高光','brighten exposure slightly':'稍微提亮曝光','apply the airy japanese look':'改成日系空气感',
  'make it warmer':'稍微调暖色温','make it cooler':'稍微调冷色温','make it brighter':'稍微提亮曝光','make it darker':'稍微压低曝光',
  'lift the shadows':'提亮阴影','reduce contrast':'降低对比度','make it black and white':'改成黑白风格','black and white':'改成黑白风格',
  'halve the last adjustment':'把刚才这组调色减半','halve the last adjustments':'把刚才这组调色减半','halve the last edit':'把刚才这组调色减半',
};
const parameters:Record<string,string>={exposure:'曝光',temperature:'色温',warmth:'色温','white balance temperature':'色温',tint:'色调',
  highlights:'高光','bright areas':'高光',shadows:'阴影','dark areas':'阴影',contrast:'对比度',whites:'白色色阶',blacks:'黑色色阶',
  saturation:'饱和度',vibrance:'自然饱和度',clarity:'清晰度',sharpness:'锐化',sharpening:'锐化',dehaze:'去雾'};
const soft='(?:a little|a bit|slightly|gently|a touch)';
const owner="(?:(?:her|his|their|the|this|that|the selected person['’]s|the selected) )?";
const face=new RegExp('^(?:brighten|lighten|lift|illuminate) '+owner+'face(?: '+soft+')?$|^make '+owner+'face (?:'+soft+' )?(?:lighter|brighter)$');
const direction:Record<string,string>={set:'设为',increase:'增加',raise:'增加',brighten:'增加',boost:'增加',lift:'增加','open up':'增加',add:'增加',
  decrease:'降低',lower:'降低',reduce:'降低',darken:'降低',cut:'降低',recover:'降低',tame:'降低','tone down':'降低','pull back':'降低','bring down':'降低'};
function englishClause(raw:string):string|undefined{
  const clause=raw.trim().replace(/^(?:please\s+|could you\s+|can you\s+)+/,'').trim();
  if(prompts[clause])return prompts[clause];
  if(/^(?:a little less|a bit less|slightly less)$/.test(clause))return '再少一点';
  const side=/^(?:only )?(?:brighten|lighten) (?:only )?the (?:person|face) on the (left|right)(?: a little| slightly)?$/.exec(clause);
  if(side)return '只提亮'+(side[1]==='left'?'左':'右')+'边的人';
  const protectedArea=/^(?:(?:leave|keep) (?:the )?(background|view outside|window view|others|other people) (?:alone|unchanged|as is)|(?:do not|don['’]t) (?:change|touch|affect) (?:the )?(background|view outside|window view|others|other people))$/.exec(clause);
  if(protectedArea){const area=protectedArea[1]||protectedArea[2];return (area==='background'?'背景':area.includes('view')?'窗外':'其他人')+'别变';}
  if(face.test(clause))return '把选中人物的脸提亮一点';
  const ordinal=/^(?:brighten|lighten) (?:the face of person (\d+)|person (\d+)['’]s face)(?: a little| slightly)?$/.exec(clause);
  if(ordinal)return '人物 '+(ordinal[1]||ordinal[2])+' 脸部提亮一点';
  const look=new RegExp('^(?:warm|cool|brighten|darken) (?:it|(?:the|this) (?:shot|photo|image))(?: up| down)?(?: '+soft+')?$').exec(clause);
  if(look)return {warm:'稍微调暖色温',cool:'稍微调冷色温',brighten:'稍微提亮曝光',darken:'稍微压低曝光'}[clause.split(' ')[0]];
  const keep=/^(?:keep|leave) (?:the )?(.+?) (?:unchanged|alone|as is)$/.exec(clause);
  if(keep&&parameters[keep[1]])return '保持'+parameters[keep[1]]+'不变';
  const words=clause.replace(/^(slightly|gently) /,'').replace(new RegExp(' '+soft+'$'),'');
  for(const [verb,dir] of Object.entries(direction)){
    if(!words.startsWith(verb+' '))continue;
    const target=words.slice(verb.length+1).replace(/^the /,'');
    if(parameters[target]&&verb!=='set')return (words===clause?'':'稍微')+dir+parameters[target];
    const number=/^(.+?)\s+(?:(to|by)\s+)?([+-]?(?:\d+(?:\.\d+)?|\.\d+))(?:\s*(ev|stops?|%|points?|degrees?))?$/.exec(target);
    if(!number||!parameters[number[1]]||verb==='set'&&number[2]==='by')return;
    const absolute=verb==='set'||number[2]==='to';
    if(!absolute&&Number(number[3])<0)return;
    if(number[4]&&/^(ev|stop)/.test(number[4])&&number[1]!=='exposure')return;
    return parameters[number[1]]+(absolute?'设为':dir)+number[3];
  }
}
export function offlineInstruction(input:string):string{
  const normalized=input.trim().replace(/[.!?]+$/,'').toLowerCase().replace(/\s+/g,' ');
  // Preserve the style's internal conjunction when parsing a multi-operation request.
  const chunks=normalized.replace(/\bblack and white\b/g,'black & white').split(/\s*(?:[,;]\s*(?:and\s+)?(?:then\s+)?|\band then\b|\band\b|\bthen\b|\bplus\b)\s*/);
  const result=chunks.map(chunk=>englishClause(chunk.replace(/black & white/g,'black and white')));
  return result.every(Boolean)?result.join('，'):input;
}
export function needsFaceTarget(input:string){
  return /(?:脸|面部|肤色|皮肤|[左右][边侧]的?人|选中人物).{0,8}(?:提亮|亮一|变亮)|提亮.{0,8}(?:脸|面部|肤色|皮肤|[左右][边侧]的?人|选中人物)|亮肤/.test(offlineInstruction(input));
}
