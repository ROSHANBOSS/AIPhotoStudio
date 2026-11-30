import assert from 'node:assert/strict';
import {offlineInstruction,needsFaceTarget} from '../ui/english-commands.ts';

const cases=[
  ['Please tone down the highlights a little','稍微降低高光'],
  ['recover the highlights','降低高光'],
  ['tame bright areas by 13','高光降低13'],
  ['bring down the whites by 9 points','白色色阶降低9'],
  ['open up the shadows by 12','阴影增加12'],
  ['lift dark areas by 18','阴影增加18'],
  ['set white balance temperature to -5','色温设为-5'],
  ['warm the shot up a touch','稍微调暖色温'],
  ['cool this image down slightly','稍微调冷色温'],
  ['raise the exposure by .25 stops','曝光增加.25'],
  ['make it black and white','改成黑白风格'],
  ['apply the airy Japanese look','改成日系空气感'],
  ['pull back the highlights by 15, then lift the shadows by 10','高光降低15，阴影增加10'],
  ['make it black and white and reduce the contrast by 4','改成黑白风格，对比度降低4'],
  ['gently boost the vibrance and leave the saturation alone','稍微增加自然饱和度，保持饱和度不变'],
  ['could you lift her face a bit?','把选中人物的脸提亮一点'],
  ['make his face slightly brighter','把选中人物的脸提亮一点'],
  ["brighten person 2's face slightly",'人物 2 脸部提亮一点'],
  ['lighten the face of person 3','人物 3 脸部提亮一点'],
  ['halve the last edit','把刚才这组调色减半'],
];
for(const [phrase,expected] of cases)assert.equal(offlineInstruction(phrase),expected,phrase);
for(const phrase of ['set exposure by 2','increase saturation by 3 stops','reduce contrast by -7',
  'tone down highlights then recolor her dress','brighten all seven faces','export the photo']){
  assert.equal(offlineInstruction(phrase),phrase,phrase);
}
for(const request of ['把她的脸提亮一点','brighten her face slightly',"brighten person 2's face slightly"])assert.ok(needsFaceTarget(request));
assert.equal(needsFaceTarget('lift the shadows'),false);
console.log('20 translated commands, 6 unsupported requests preserved, 4 targeting decisions passed');
