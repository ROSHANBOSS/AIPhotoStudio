import type {DustPoint} from './background-dust';

type Joint={x:number;y:number;visibility:number};
type Candidate=DustPoint&{kind:'object'|'figure';blocked?:boolean};

// Use the outside of the proposed repair, including the donor ring, to veto
// clutter. A pose overlapping that area can never fall back to a generic item.
export function sceneCandidates(data:Uint8ClampedArray,w:number,h:number,bg:Uint8Array,poses:Joint[][]):Candidate[]{
  const short=Math.min(w,h);
  if(short<120||!Number.isInteger(w)||!Number.isInteger(h)||w*h>1024**2||data.length!==w*h*4||bg.length!==65536)return [];
  const flags=new Uint8Array(w*h);
  const contrast=(a:number,b:number)=>Math.max(...[0,1,2].map(k=>Math.abs(data[4*a+k]-data[4*b+k])));
  const delta=(a:number,b:number)=>{
    for(let k=0;k<3;k++)if(Math.abs(data[4*a+k]-data[4*b+k])>23)return true;
    return false;
  };
  // A partial pose may supply only one or two confident landmarks. These
  // are enough to veto a repair but never enough to propose a person.
  const partial=poses.flatMap(pose=>{
    const points=pose.filter(p=>p.visibility>=.38&&Number.isFinite(p.x+p.y));
    return points.length<3?points:[];
  });
  const bodies=poses.flatMap(pose=>{
    const v=pose.filter(p=>p.visibility>=.38&&Number.isFinite(p.x+p.y));
    if(v.length<3)return [];
    const xx=v.map(p=>p.x*w),yy=v.map(p=>p.y*h);
    const l=Math.min(...xx),t=Math.min(...yy),r=Math.max(...xx),b=Math.max(...yy);
    const radius=Math.max(6,.76*Math.hypot(r-l,b-t));
    return [{x:(l+r)/2,y:(t+b)/2,radius,complete:[0,11,12,23,24,27,28].every(i=>pose[i]?.visibility>.5)}];
  }).sort((a,b)=>b.radius-a.radius);
  const choices:Candidate[]=[];
  function clear(cx:number,cy:number,r:number,body:boolean){
    const outer=Math.ceil(2.6*r),ref=(cy-outer)*w+cx;
    if(cx<outer||cy<outer||cx+outer>=w||cy+outer>=h)return false;
    // A gentle gradient is safe. A seam or a second object is not.
    const tl=ref-outer,tr=ref+outer,bl=tl+2*outer*w,br=tr+2*outer*w;
    if([tr,bl,br].some(i=>contrast(i,tl)>32))return false;
    let total=0,ink=0,peak=0;
    for(let y=cy-outer;y<=cy+outer;y++)for(let x=cx-outer;x<=cx+outer;x++){
      const i=y*w+x,d=(x-cx)**2+(y-cy)**2;
      if(data[4*i+3]<254)return false;
      // An object may slightly lower backdrop confidence inside its contour.
      // Retain the high-confidence test across the full donor ring.
      const confidence=bg[Math.floor((y+.5)*256/h)*256+Math.floor((x+.5)*256/w)];
      if(d>(r*.72)**2?confidence<246:!body&&confidence<216)return false;
      const u=.5+(x-cx)/(2*outer),v=.5+(y-cy)/(2*outer);
      let diff=0;
      for(let k=0;k<3;k++){
        const top=data[4*tl+k]*(1-u)+data[4*tr+k]*u;
        const base=data[4*bl+k]*(1-u)+data[4*br+k]*u;
        diff=Math.max(diff,Math.abs(data[4*i+k]-((1-v)*top+v*base)));
      }
      if(d>=(r*.78)**2){if(diff>17)return false;}
      else{total++;if(diff>30)ink++;peak=Math.max(peak,diff);}
    }
    return peak>42&&ink>total*(body?.064:.18);
  }
  for(const [i,b]of bodies.entries()){
    const {radius:r,x,y}=b;
    if(r>short*.18||x<0||y<0||x>=w||y>=h)continue;
    const blocked=!i||!b.complete||r>short*.056||r<short*.012||
      r>bodies[0].radius*.27||Math.abs(x/w-.5)<.2||
      bodies.some(other=>other!==b&&Math.hypot(other.x-x,other.y-y)<other.radius+3*r)||
      !clear(Math.round(x),Math.round(y),r,true);
    choices.push({x:x/w,y:y/h,radius:r/short,kind:'figure',blocked,score:blocked?0:2});
  }
  for(let y=3;y<h-3;y++)for(let x=3;x<w-3;x++){
    const i=y*w+x;
    if(delta(i-1,i+1)||delta(i-w,i+w))flags[i]=1;
  }
  const queue:number[]=[];
  for(let i=0;i<flags.length;i++){
    if(!flags[i])continue;
    flags[i]=0;queue.length=0;queue.push(i);
    let l=w,t=h,r=0,b=0;
    for(let k=0;k<queue.length;k++){
      const j=queue[k],x=j%w,y=Math.floor(j/w);
      l=Math.min(l,x);t=Math.min(t,y);r=Math.max(r,x);b=Math.max(b,y);
      for(let a=j-2*w;a<=j+2*w;a+=w)for(let n=a-2;n<=a+2;n++)if(flags[n]){flags[n]=0;queue.push(n);}
    }
    const dx=r-l+1,dy=b-t+1,side=Math.max(dx,dy);
    if(side<Math.max(7,short*.015)||side>short*.054||Math.min(dx,dy)<.42*side||queue.length<2*side)continue;
    const x=Math.round((l+r)/2),y=Math.round((t+b)/2),rad=Math.ceil(.66*Math.hypot(dx,dy));
    if(bodies.some(p=>p.radius<short*.23&&Math.hypot(p.x-x,p.y-y)<p.radius+3*rad)||!clear(x,y,rad,false))continue;
    choices.push({x:(x+.5)/w,y:(y+.5)/h,radius:rad/short,score:side/short,kind:'object'});
  }
  // Repeated compact strokes on a common baseline are often signage,
  // fasteners or decorative trim. A clear sampling ring alone can miss them.
  const similar=new Set<Candidate>();
  const items=choices.filter(c=>c.kind==='object');
  for(let i=0;i<items.length;i++)for(let j=i+1;j<items.length;j++){
    const a=items[i],b=items[j],scale=short*Math.max(a.radius,b.radius);
    if(Math.min(a.radius,b.radius)<.66*Math.max(a.radius,b.radius))continue;
    const dx=Math.abs(a.x-b.x)*w,dy=Math.abs(a.y-b.y)*h;
    if(Math.min(dx,dy)<.47*scale&&Math.max(dx,dy)<8*scale){
      similar.add(a);similar.add(b);
    }
  }
  const output:Candidate[]=[];
  for(const p of choices.sort((a,b)=>b.score-a.score)){
    if(similar.has(p)||partial.some(j=>Math.hypot((p.x-j.x)*w,(p.y-j.y)*h)<short*(3*p.radius+.016)))continue;
    if(!output.some(q=>Math.hypot((p.x-q.x)*w,(p.y-q.y)*h)<3*short*(p.radius+q.radius)))output.push(p);
    if(output.length>=12)break;
  }
  return output;
}
