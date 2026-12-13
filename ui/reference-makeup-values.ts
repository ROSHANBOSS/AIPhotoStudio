import type {BodyPerson,PhotoDocument,Values} from './model';

export type MakeupSample={color:number|null;strength:number|null;depth:number|null;tint:number|null};
type Transfer={keys:string[];amount:number;reason:string};
export function makeupOptions(source:MakeupSample,target:MakeupSample,doc:PhotoDocument,person:BodyPerson,keep:boolean):Transfer[]{
  const prefix='portrait_p'+(person.index+1)+'_';
  const recommend=(suffixes:string[],value:number|null)=>{
    const keys=suffixes.map(s=>prefix+s);
    const amount=value==null?0:Math.round(Math.min(100,Math.max(0,value)));
    const reason=keys.some(k=>!person.available.includes(k))?'当前人脸不可调':
      keys.some(k=>doc.locks.includes(k))?'已锁定':
      keep&&keys.some(k=>!!doc.parameters[k])?'保留已有调整':
      value==null?'取样不足':amount<3?'无需增加':'';
    return {keys,amount,reason};
  };
  // Existing brow and blush controls only add depth or warmth. Do not
  // approximate a reverse transfer with global exposure or skin colour.
  return [
    recommend(['lip_color','lip_swatch'],source.color!=null&&target.color!=null?source.strength:null),
    recommend(['brow_color'],source.depth!=null&&target.depth!=null?Math.min(85,(source.depth-target.depth)*300):null),
    recommend(['blush'],source.tint!=null&&target.tint!=null?Math.min(80,(source.tint-target.tint)*500):null),
  ];
}

export function referencePatch(source:MakeupSample,rows:Transfer[],enabled:boolean[],strength:number,doc:PhotoDocument):Values{
  const values:Values={};
  if(!(strength>0&&strength<=100))return values;
  rows.forEach(({keys,amount,reason},i)=>{
    if(reason||!enabled[i])return;
    const [key,swatch]=keys;
    const before=doc.parameters[key]||0;
    const after=Math.round(before+(amount-before)*strength/100);
    if(!after)return;
    if(swatch&&source.color!=null){
      // A saved swatch stores a renderer version above its RGB bytes.
      // With manual override enabled, blend the channels independently so
      // that moving the strength from 0 to 1 does not replace an existing hue.
      const prior=doc.parameters[swatch]||0;
      let choice=0x1000001+source.color;
      if(before>0&&prior>0&&strength<100){
        const amountMix=amount*strength/(before*(100-strength)+amount*strength);
        const mix=(shift:number)=>{
          const a=((prior-1)>>>shift)&255,b=(source.color!>>>shift)&255;
          return Math.round(a+amountMix*(b-a))<<shift;
        };
        choice=1+((prior-1)&0x3000000)+mix(16)+mix(8)+mix(0);
      }
      if(choice!==prior)values[swatch]=choice;
    }
    if(after!==before)values[key]=after;
  });
  return values;
}

