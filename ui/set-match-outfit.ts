import type {MatchPerson} from './set-match-suggestions';

type Shirt={number:number;color:number[]};
export type OutfitResult=number|'missing'|'ambiguous'|'changed';
type Anchor=Pick<MatchPerson,'number'|'box'|'uncertain'>;

// A face rectangle only locates the upper torso. No face pixels or facial features
// enter the comparison. Discard shared shoulder areas rather than guessing ownership.
export function shirtColors(pixels:Uint8ClampedArray,clothes:Float32Array,w:number,h:number,people:Anchor[]):Shirt[]{
  if(!people.length||w*h!==clothes.length||pixels.length!==4*w*h)return [];
  const shirts:Shirt[]=[];
  for(const person of people){
    const b=person.box;
    if(person.uncertain||b.w*w<12||b.h*h<12)return [];
    const cx=b.x+b.w/2,cy=b.y+b.h;
    const all=[[],[],[]] as number[][],vibrant=[[],[],[]] as number[][],sides=[0,0],coloredSides=[0,0];
    for(let y=Math.max(0,Math.floor(h*(cy+.38*b.h)));y<Math.min(h,h*(cy+1.63*b.h));y++){
      for(let x=Math.max(0,Math.floor(w*(cx-.70*b.w)));x<Math.min(w,w*(cx+.70*b.w));x++){
        const k=y*w+x,u=(x+.5)/w,v=(y+.5)/h;
        if(!(clothes[k]>.72)||people.some(p=>{
          const r=p.box;
          return p!==person&&Math.abs(u-r.x-r.w/2)<r.w*.82&&v>r.y-.2*r.h&&v<r.y+r.h*2.63;
        }))continue;
        const j=k*4,sum=pixels[j]+pixels[j+1]+pixels[j+2];
        if(sum<72||sum>715||pixels[j+3]<250)continue;
        const side=Number(u>cx);
        const colored=(Math.max(pixels[j],pixels[j+1],pixels[j+2])-Math.min(pixels[j],pixels[j+1],pixels[j+2]))/sum>.14;
        for(let c=0;c<3;c++){
          const value=pixels[j+c]/sum;
          all[c].push(value);
          if(colored)vibrant[c].push(value);
        }
        sides[side]++;
        if(colored)coloredSides[side]++;
      }
    }
    const total=all[0].length;
    if(total<Math.max(40,w*h*b.w*b.h*.21)||Math.min(...sides)<total*.14)return [];
    // Ignore neutral trim, zippers and white logos only when most of the
    // garment is colored and its color is visible on both sides.
    const bands=vibrant[0].length>total*.50?vibrant:all,n=bands[0].length;
    if(bands===vibrant&&(n<40||Math.min(...coloredSides)<n*.14))return [];
    const color=bands.map(values=>values.sort((a,b)=>a-b)[Math.floor(n/2)]);
    // A multicoloured print with no stable dominant shade is too ambiguous.
    if(bands.some(values=>values[Math.floor(.8*n)]-values[Math.floor(.2*n)]>.17))return [];
    shirts.push({number:person.number,color});
  }
  return shirts;
}

const distance=(a:Shirt,b:Shirt)=>Math.hypot(...a.color.map((v,i)=>v-b.color[i]));
const vivid=(a:Shirt)=>Math.max(...a.color)-Math.min(...a.color)>.10;
export function matchShirts(source:Shirt[],target:Shirt[],selected:number):OutfitResult{
  if(!source.length||source.length!==target.length||!source.some(p=>p.number===selected))return 'missing';
  for(const group of [source,target]){
    if(new Set(group.map(p=>p.number)).size!==group.length)return 'ambiguous';
    if(group.some((p,i)=>group.slice(i+1).some(q=>distance(p,q)<.14)))return 'ambiguous';
  }
  // Require the entire cast to agree in both directions, including unselected
  // and already bound people. Never infer a match by elimination.
  let choice:OutfitResult='missing';
  for(const p of source){
    const matches=target.filter(q=>distance(p,q)<.065);
    if(!matches.length)return 'changed';
    const next=matches[0];
    if(matches.length!==1||target.some(q=>q!==next&&distance(p,q)<.13)||
      source.some(q=>q!==p&&distance(q,next)<.13))return 'ambiguous';
    if(p.number===selected)choice=vivid(p)&&vivid(next)?next.number:'ambiguous';
  }
  return choice;
}
