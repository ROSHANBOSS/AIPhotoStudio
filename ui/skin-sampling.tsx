import React,{useEffect,useMemo,useState} from 'react';
import {NormalizedPoint,invoke} from './model';
import {decodeBodyInput} from './body-detector';

type Sample=NormalizedPoint&{rx?:number;ry?:number};
const median=(values:number[])=>values.sort((a,b)=>a-b)[Math.floor(values.length/2)];

// Screening only. The native render samples in its own colour space and at export resolution.
// A dark complexion alone is never grounds to exclude a sample.
function checkSample(image:HTMLImageElement,area:Sample){
  const w=image.naturalWidth,h=image.naturalHeight;
  const fallback='请放大核对参考区，当前无法检查颜色。';
  if(!w||!h)return fallback;
  const radius=Math.max(2,Math.round(Math.min(w,h)*.004));
  const rx=area.rx?Math.max(1,area.rx*w):radius,ry=area.ry?Math.max(1,area.ry*h):radius;
  const x=area.x*(w-1),y=area.y*(h-1);
  const canvas=document.createElement('canvas');
  canvas.width=canvas.height=49;
  const ctx=canvas.getContext('2d');
  if(!ctx)return fallback;
  // One small patch with a surrounding ring. This remains bounded for a large manual ellipse.
  ctx.drawImage(image,x+.5-rx*3.5,y+.5-ry*3.5,7*rx,7*ry,0,0,49,49);
  const pixels=ctx.getImageData(0,0,49,49).data;
  const light:number[]=[],red:number[]=[],blue:number[]=[],around:number[]=[],nearRed:number[]=[];
  let transparent=0,clipped=0,neutral=0;
  for(let i=0;i<pixels.length;i+=4){
    const d=Math.hypot((i/4)%49-24,Math.floor(i/196)-24)/7;
    const r=pixels[i],g=pixels[i+1],b=pixels[i+2];
    if(pixels[i+3]<245){if(d<=1)transparent++;continue;}
    const l=.2126*r+.7152*g+.0722*b,warm=(r-g)/(l+50);
    if(d<=1){
      light.push(l);red.push(warm);blue.push((b-g)/(l+50));
      if(l>237||r>=253&&g>218)clipped++;
      if(Math.max(r,g,b)-Math.min(r,g,b)<6)neutral++;
    }else if(d>=2&&d<=3.4){around.push(l);nearRed.push(warm);}
  }
  const n=light.length;
  if(!n||transparent>n*.2)return '取样区接近透明处或照片边缘，请往里移。';
  const mid=median(light),warm=median(red),cool=median(blue);
  const high=light[Math.floor(.90*n)],low=light[Math.floor(.1*n)];
  const adjacent=around.length?median(around):mid;
  // A glossy patch can fill the entire inner ring. Compare it to a wider neighbourhood
  // on detailed portraits, but avoid neighbouring faces in a tiny group portrait.
  let sheen=false;
  if(!area.rx){
    const side=Math.min(w,h)*.082;
    ctx.clearRect(0,0,49,49);
    ctx.drawImage(image,x+.5-side/2,y+.5-side/2,side,side,0,0,29,29);
    const patch=ctx.getImageData(0,0,29,29).data,outer:number[]=[],outerRed:number[]=[];
    for(let i=0;i<patch.length;i+=4){
      const d=Math.hypot(i/4%29-14,Math.floor(i/116)-14);
      if(d<7||d>14||patch[i+3]<245)continue;
      const l=.2126*patch[i]+.7152*patch[i+1]+.0722*patch[i+2];
      outer.push(l);outerRed.push((patch[i]-patch[i+1])/(l+50));
    }
    if(outer.length>100){
      const base=median(outer);
      sheen=mid>base+34&&mid>base*1.3&&warm<median(outerRed)-.08;
    }
  }
  if(sheen||clipped>n*.12||mid>201&&mid>adjacent+31)return '偏亮或有反光，请避开高光和镜片。';
  if(high-low>52||Math.abs(mid-adjacent)>39)return '明暗交界明显，请避开发丝、镜框和阴影边缘。';
  if(mid<14||mid<50&&warm<.22||mid<adjacent*.52&&mid<75)return '取样区较暗，请核对是否落入头发或深阴影。';
  if(neutral>n*.8)return '颜色信息少，请核对是否为灰色区域或黑白照片。';
  if(cool>.09||warm<-.055)return '颜色偏冷或偏绿，请避开镜片和环境反光。';
  if(warm>.25&&cool>-.045||warm>.45&&warm+cool*2.6>.21||warm>.16&&nearRed.length&&warm>median(nearRed)+.12)
    return '颜色偏红，请核对是否有腮红、唇色或红印。';
  return '';
}

export function SkinSampleCheck({image,area,label}:{image:HTMLImageElement;area:Sample;label:string}){
  const issue=useMemo(()=>{
    try{return checkSample(image,area);}catch{return '请放大核对，当前无法检查颜色。';}
  },[image,area.x,area.y,area.rx,area.ry]);
  return <div role="status" aria-label={label+'肤色检查'} className={issue?'set-area-warning':'dialog-note'}>
    {issue||'未发现明显异常，请核对是否取到皮肤。'}</div>;
}

export function LocalSampleCheck({photoKey,area}:{photoKey:string;area:NormalizedPoint}){
  const [result,setResult]=useState<{key:string;image?:HTMLImageElement}>();
  useEffect(()=>{
    let current=true;
    const [id,rev]=photoKey.split('@');
    void invoke<{image:string}>('brushEdgeInput',{id,revision:Number(rev)}).then(reply=>decodeBodyInput(reply.image))
      .then(image=>{if(current)setResult({key:photoKey,image});})
      .catch(()=>{if(current)setResult({key:photoKey});});
    return ()=>{current=false;};
  },[photoKey]);
  if(result?.key!==photoKey)return <span>正在检查原图参考点…</span>;
  if(!result.image)return <span>无法读取取样图，请手动核对。</span>;
  return <SkinSampleCheck image={result.image} area={area} label="第一笔"/>;
}
