import {loadPortraitModel} from './portrait-detector';
import {NormalizedPoint} from './model';

type Box={x:number;y:number;w:number;h:number};
const oval=[10,338,297,332,284,251,389,356,454,323,361,288,397,365,379,378,400,377,152,148,176,149,150,136,172,58,132,93,234,127,162,21,54,103,67,109];
function overlap(a:Box,b:Box){
  const w=Math.max(0,Math.min(a.x+a.w,b.x+b.w)-Math.max(a.x,b.x)),h=Math.max(0,Math.min(a.y+a.h,b.y+b.h)-Math.max(a.y,b.y));
  return w*h/(a.w*a.h+b.w*b.h-w*h);
}
// Fit a draft ellipse at the user's click. These outline observations never become
// stored landmarks, and cannot enable eye, nose, body or automatic retouch sliders.
export async function faceAtPoint(image:HTMLImageElement,point:NormalizedPoint):Promise<Box|undefined>{
  const model=await loadPortraitModel(),w=image.naturalWidth,h=image.naturalHeight;
  const cx=point.x*w,cy=point.y*h,limit=Math.min(w,h);
  const canvas=document.createElement('canvas');canvas.width=canvas.height=384;
  const ctx=canvas.getContext('2d')!,groups:{boxes:Box[];scales:Set<number>}[]=[];
  for(const side of [...new Set([90,145,205,285,335,470,660,900,limit].filter(n=>n<=limit*1.15))]){
    await new Promise<void>(resolve=>setTimeout(resolve,0));
    const scale=330/side;
    for(const angle of [0,-15,15,30,-30])for(const mirror of [false,true]){
      const a=angle*Math.PI/180,cos=Math.cos(a),sin=Math.sin(a);
      ctx.resetTransform();ctx.fillStyle='#909090';ctx.fillRect(0,0,384,384);ctx.save();
      ctx.translate(192,192);ctx.rotate(a);ctx.scale((mirror?-1:1)*scale,scale);
      ctx.beginPath();ctx.rect(-side/2,-side/2,side,side);ctx.clip();ctx.drawImage(image,-cx,-cy);ctx.restore();
      for(const mesh of model.detect(canvas).faceLandmarks){
        if(mesh.length!==478)continue;
        const rim=oval.map(i=>{
          const x=(mesh[i].x-.5)*384,y=(mesh[i].y-.5)*384;
          return {x:(cx+(mirror?-1:1)*(x*cos+y*sin)/scale)/w,y:(cy+(-x*sin+y*cos)/scale)/h};
        });
        const x=Math.min(...rim.map(p=>p.x)),y=Math.min(...rim.map(p=>p.y));
        const b={x,y,w:Math.max(...rim.map(p=>p.x))-x,h:Math.max(...rim.map(p=>p.y))-y};
        if(![x,y,b.w,b.h].every(Number.isFinite)||x<0||y<0||x+b.w>1||y+b.h>1||b.w*w<13||b.h*h<15||
          Math.abs(point.x-x-b.w/2)>b.w*.63||Math.abs(point.y-y-b.h/2)>b.h*.63)continue;
        const group=groups.find(g=>overlap(g.boxes[0],b)>.57);
        if(group){group.boxes.push(b);group.scales.add(side);}else groups.push({boxes:[b],scales:new Set([side])});
      }
    }
  }
  const confident=groups.filter(g=>g.scales.size>=2).sort((a,b)=>b.scales.size-a.scales.size||b.boxes.length-a.boxes.length);
  if(!confident.length)return;
  const first=confident[0].boxes[0];
  // A side profile can yield nested outlines around the same click. Competing
  // outlines with distinct centers instead require the user to draw the ellipse.
  if(confident.slice(1).some(g=>{
    const b=g.boxes[0];
    return Math.abs(first.x+first.w/2-b.x-b.w/2)>(first.w+b.w)*.28||
      Math.abs(first.y+first.h/2-b.y-b.h/2)>(first.h+b.h)*.28||overlap(first,b)<.22;
  }))return;
  const boxes=confident.flatMap(g=>g.boxes),mid=(key:keyof Box)=>boxes.map(b=>b[key]).sort((a,b)=>a-b)[Math.floor(boxes.length/2)];
  return {x:mid('x'),y:mid('y'),w:mid('w'),h:mid('h')};
}
