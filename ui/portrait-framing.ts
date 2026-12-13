import {frameChanges,frameLayout} from './framing';
import {BodyPerson,Values,clamp} from './model';

export const portraitCrops=[
  {label:'方形头像',ratio:4,faceHeight:.51,faceCentre:.49},
  {label:'半身职业照',ratio:3,faceHeight:.34,faceCentre:.37},
  {label:'报名照 7:9',ratio:5,faceHeight:.53,faceCentre:.47},
] as const;

export function portraitCrop(width:number,height:number,box:BodyPerson['box'],values:Values,
  preset:typeof portraitCrops[number],locks:string[]):Values|null{
  const next={...values,frame_ratio:preset.ratio,frame_trim_x:0,frame_trim_y:values.frame_trim_y,
    frame_pan_x:0,frame_pan_y:0};
  const full=frameLayout(width,height,next);
  const corners=[box.x,box.x+box.w].flatMap(x=>[box.y,box.y+box.h].map(y=>full.toOutput(x,y)));
  const xs=corners.map(p=>p.x),ys=corners.map(p=>p.y);
  const visualHeight=(Math.max(...ys)-Math.min(...ys))*full.height;
  const visualWidth=(Math.max(...xs)-Math.min(...xs))*full.width;
  if(!Number.isFinite(visualHeight)||visualHeight<4||visualWidth<4)return null;
  // Leave room for both temples on a broad or tilted head.
  const scale=Math.max(visualHeight/(full.height*preset.faceHeight),visualWidth/(full.width*.77));
  next.frame_trim_x=clamp(Math.round(100*(1-scale)),0,94);
  const sized=frameLayout(width,height,next);
  const cx=(Math.max(...xs)+Math.min(...xs))*.5;
  const cy=(Math.max(...ys)+Math.min(...ys))*.5+(0.5-preset.faceCentre)*sized.height/full.height;
  const point=full.toSource(cx,cy),plane=full.toPlane(point.x,point.y);
  const pan=(centre:number,total:number,travel:number)=>travel<1?0:clamp(Math.round((2*centre*total-total)*100/travel),-100,100);
  next.frame_pan_x=pan(plane.x,full.planeW,sized.travelX);
  next.frame_pan_y=pan(plane.y,full.planeH,sized.travelY);
  return Object.keys(frameChanges(next,values)).some(k=>locks.includes(k))?null:next;
}
// Keep every supplied face inside the proposed rectangle, including after rotation.
// A fit is a proposal only. With too little room on the original, offer no crop.
export function composition(width:number,height:number,faces:BodyPerson[],values:Values,locks:string[],
                            direction:-1|0|1){
  if(!faces.length)return null;
  const corners=faces.flatMap(({box:b})=>[b.x,b.x+b.w].flatMap(x=>[b.y,b.y+b.h].map(y=>({x,y}))));
  const proposal:Values={...values,frame_ratio:0,frame_trim_x:0,frame_trim_y:0,frame_pan_x:0,frame_pan_y:0};
  const full=frameLayout(width,height,proposal);
  const points=corners.map(p=>full.toOutput(p.x,p.y));
  const xs=points.map(p=>p.x),ys=points.map(p=>p.y);
  const l=Math.min(...xs),r=Math.max(...xs),t=Math.min(...ys),b=Math.max(...ys);
  if(!(r>l&&b>t&&r-l<=1&&b-t<=1))return null;
  // Preserve extra space over hair. Let the gaze side have twice as much space.
  const w=r-l,h=b-t;
  const targetW=Math.min(1,w/(faces.length===1?.42:.78)),targetH=Math.min(1,h/(faces.length===1?.38:.58));
  const pan=(centre:number,total:number,travel:number)=>travel<1?0:clamp(Math.round((2*centre-1)*total*1000/travel)/10,-100,100);
  for(const extra of [0,.05,.12,.22,.38,.65,1]){
    const next={...proposal,frame_trim_x:clamp(Math.floor(1000*(1-targetW-extra))/10,0,93),
      frame_trim_y:clamp(Math.floor(1000*(1-targetH-extra))/10,0,93)};
    const sized=frameLayout(width,height,next);
    const cx=(l+r)/2+direction*(sized.width/full.width-w)/6,cy=(t+b)/2+(sized.height/full.height-h)*.24;
    const src=full.toSource(cx,cy),plane=full.toPlane(src.x,src.y);
    const result:Values={...next,frame_pan_x:pan(plane.x,full.planeW,sized.travelX),frame_pan_y:pan(plane.y,full.planeH,sized.travelY)};
    const final=frameLayout(width,height,result),out=corners.map(p=>final.toOutput(p.x,p.y));
    if(out.some(({x,y})=>!(x>=.005&&x<=.995&&y>=.018&&y<=.99)))continue;
    const diff=Object.keys(frameChanges(result,values));
    if(!diff.length||diff.some(k=>locks.includes(k)))return null;
    if(direction&&direction*(1-Math.min(...out.map(v=>v.x))-Math.max(...out.map(v=>v.x)))<.05)return null;
    return result;
  }
  return null;
}
export function suggestedSide(width:number,height:number,person:BodyPerson,values:Values){
  // Eye midpoint can hint at head direction, never infer gaze from a single eye.
  const eyes=person.imagePupils;
  if(!eyes||eyes.length!==2||!eyes[0]?.length||!eyes[1]?.length)return 0;
  const f=frameLayout(width,height,values),a=f.toOutput(eyes[0][0],eyes[0][1]),b=f.toOutput(eyes[1][0],eyes[1][1]);
  if(Math.abs(a.x-b.x)*f.width<Math.abs(a.y-b.y)*f.height*1.25)return 0;
  const box=person.box,c=f.toOutput(box.x+box.w/2,box.y+box.h/2);
  const bias=((a.x+b.x)/2-c.x)/Math.max(1e-5,Math.abs(a.x-b.x));
  return Math.abs(bias)>=.105&&Math.abs(bias)<.75?Math.sign(bias):0;
}
