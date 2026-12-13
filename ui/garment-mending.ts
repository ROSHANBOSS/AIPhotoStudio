import type {BrushStroke, NormalizedPoint} from './model';

export const mending=[
  {tool:'warp',label:'理领角',radius:.045,flow:.55,hint:'沿折角轻推一小段，避开颈部、缝线和项链。可先画选区限制范围。'},
  {tool:'sampleRepair',label:'修线头',radius:.005,flow:1,hint:'先在旁边取同方向的干净布纹，再沿线头拖一笔。格纹请对齐同色交点。'},
  {tool:'sampleRepair',label:'去污点',radius:.01,flow:.85,hint:'先点同明暗、同织纹的干净布面，再点污迹。调小笔圈避开纽扣。'},
  {tool:'restore',label:'局部恢复',radius:.02,flow:1,hint:'涂回该处的修复、液化和手绘选区。只撤回最近一笔可用撤回。'}
] as const;
export type Mend=typeof mending[number];

// Use the sampled-spot format already tied to the original's fingerprint.
// Each overlapping dab shares one integer offset on the original pixel grid.
export function threadStrokes(path:BrushStroke, donor:NormalizedPoint, width:number,height:number) {
  const w=width-1,h=height-1,r=path.radius*Math.min(width,height);
  const step=Math.max(1,.68*r), result:BrushStroke[]=[];
  if(w<1||h<1||!path.points.length||!(r>0))return {error:'请放大照片并缩小笔圈。'};
  const targets:{x:number;y:number}[]=[];
  const add=(px:number,py:number)=>{
    const x=Math.round(px),y=Math.round(py);
    if(!targets.some(t=>t.x===x&&t.y===y))targets.push({x,y});
  };
  let a=path.points[0],next=step;
  add(a.x*w,a.y*h);
  for(let i=1;i<path.points.length;i++){
    const b=path.points[i],dx=(b.x-a.x)*w,dy=(b.y-a.y)*h,len=Math.hypot(dx,dy);
    while(next<=len){
      add(a.x*w+dx*next/len,a.y*h+dy*next/len);
      if(targets.length>48)return {error:'线头过长，请分段修整。'};
      next+=step;
    }
    next-=len;a=b;
  }
  add(a.x*w,a.y*h);
  if(targets.length>48)return {error:'线头过长，请分段修整。'};
  const ox=Math.round(donor.x*w)-targets[0].x,oy=Math.round(donor.y*h)-targets[0].y;
  for(const {x,y} of targets){
    const sx=x+ox,sy=y+oy;
    if(Math.min(sx,sy,w-sx,h-sy)<r)return {error:'取样路径超出照片，请重选干净布纹。'};
    if(targets.some(t=>Math.hypot(sx-t.x,sy-t.y)<2*r))
      return {error:'取样路径与线头重叠，请在旁边重新取样。'};
    result.push({...path,points:[{x:x/w,y:y/h},{x:sx/w,y:sy/h}]});
  }
  return {result};
}
