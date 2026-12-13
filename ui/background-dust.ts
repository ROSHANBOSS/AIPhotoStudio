import type {BrushStroke} from './model';

export type DustPoint={x:number;y:number;radius:number;score:number};
// Work on the orientation-corrected source used for manual dab locations.
// Only isolated, compact, single-polarity spots surrounded by a flat ring qualify.
export function dustPoints(data:Uint8ClampedArray,w:number,h:number,bg:Uint8Array):DustPoint[]{
  if(!Number.isInteger(w)||!Number.isInteger(h)||Math.min(w,h)<96||w*h>1024*1024||
    data.length!==w*h*4||bg.length!==256*256)return [];
  const short=Math.min(w,h),r=Math.max(4,Math.min(11,Math.round(short*.014)));
  const grey=new Uint8Array(w*h),flag=new Uint8Array(w*h);
  for(let i=0;i<grey.length;i++)grey[i]=(77*data[4*i]+150*data[4*i+1]+29*data[4*i+2]+128)>>8;
  const guard=3*r;
  for(let y=guard;y<h-guard;y++)for(let x=guard;x<w-guard;x++){
    const i=y*w+x,p=grey[i],a=grey[i-r]-p,b=grey[i+r]-p,c=grey[i-r*w]-p,d=grey[i+r*w]-p;
    if(Math.min(a,b,c,d)>14||Math.max(a,b,c,d)<-14)flag[i]=1;
  }
  const ranked:DustPoint[]=[],queue:number[]=[];
  for(let i=0;i<flag.length;i++){
    if(!flag[i])continue;
    queue.length=0;queue.push(i);flag[i]=0;
    let left=w,top=h,right=0,bottom=0;
    for(let k=0;k<queue.length;k++){
      const at=queue[k],x=at%w,y=Math.floor(at/w);
      left=Math.min(x,left);right=Math.max(x,right);top=Math.min(y,top);bottom=Math.max(y,bottom);
      for(let yy=at-w;yy<=at+w;yy+=w)for(let n=yy-1;n<=yy+1;n++){
        if(flag[n]){queue.push(n);flag[n]=0;}
      }
    }
    const width=right-left+1,height=bottom-top+1,diam=Math.max(width,height);
    if(diam>r||Math.min(width,height)<diam*.52||queue.length<Math.max(3,.45*width*height))continue;
    const cx=Math.round((left+right)/2),cy=Math.round((top+bottom)/2);
    const rad=Math.max(Math.ceil(short*.005),Math.ceil(diam*.76+1));
    if(rad>short*.026)continue;
    let count=0,sum=0,low=255,high=0,exclude=false;
    const sample=4*((cy-r)*w+cx);
    // Also test the wider source ring used by the native healer. Nearby text,
    // seams, transparent edges and uncertain hair or clothing veto a suggestion.
    const outer=Math.max(r*2,Math.ceil(rad*2.5));
    for(let y=cy-outer;y<=cy+outer&&!exclude;y++)for(let x=cx-outer;x<=cx+outer;x++){
      const j=y*w+x;
      if(data[j*4+3]<254||bg[Math.floor((y+.5)*256/h)*256+Math.floor((x+.5)*256/w)]<246){exclude=true;break;}
      if((x-cx)**2+(y-cy)**2<rad*rad)continue;
      if(Math.max(Math.abs(data[j*4]-data[sample]),Math.abs(data[j*4+1]-data[sample+1]),Math.abs(data[j*4+2]-data[sample+2]))>21){exclude=true;break;}
      sum+=grey[j];count++;low=Math.min(low,grey[j]);high=Math.max(high,grey[j]);
      if(high-low>17){exclude=true;break;}
    }
    if(exclude||!count)continue;
    const center=grey[cy*w+cx],delta=center-sum/count;
    if(Math.abs(delta)<20||queue.some(j=>(grey[j]-sum/count)*delta<=0))continue;
    ranked.push({x:(cx+.5)/w,y:(cy+.5)/h,radius:rad/short,score:Math.abs(delta)-(high-low)*.6});
  }
  const output:DustPoint[]=[];
  for(const point of ranked.sort((a,b)=>b.score-a.score)){
    if(!output.some(p=>Math.hypot((p.x-point.x)*w,(p.y-point.y)*h)<4*short*(point.radius+p.radius)))output.push(point);
    if(output.length===12)break;
  }
  return output;
}

// Avoid crossing an existing hand-painted region, including the segment between dabs.
export function clearOfStrokes(point:DustPoint,strokes:BrushStroke[],w:number,h:number){
  const short=Math.min(w,h);
  return !strokes.some(stroke=>stroke.points.some((a,i)=>{
    const b=stroke.points[i+1]||a;
    const dx=(b.x-a.x)*w,dy=(b.y-a.y)*h,x=(point.x-a.x)*w,y=(point.y-a.y)*h;
    const t=Math.max(0,Math.min(1,(x*dx+y*dy)/(dx*dx+dy*dy||1)));
    return Math.hypot(x-dx*t,y-dy*t)<=short*(point.radius*2.5+stroke.radius);
  }));
}
