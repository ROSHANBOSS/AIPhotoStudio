import type {Control, Values} from './model';

// An explicit recipe for one person. Leave their regional ceilings, marks,
// retouch masks and all other portrait adjustments exactly as they were.
const deepSpots = {
  pigment_soft:80, acne_red:80, acne_relief:80, pigment_focus:80,
  pigment_guard:100, pigment_feather:85,
};

export function deepSpotRecipe(person:string, controls:Pick<Control,'key'>[], values:Values, locks:string[]) {
  if(!/^portrait_p\d+_$/.test(person))return null;
  const patch:Values={};
  let locked=false, applied=true;
  for(const [suffix,value] of Object.entries(deepSpots)){
    const key=person+suffix;
    if(!controls.some(c=>c.key===key))return null;
    if(locks.includes(key))locked=true;
    if(values[key]!==value)applied=false;
    patch[key]=value;
  }
  return {patch, locked, applied};
}
