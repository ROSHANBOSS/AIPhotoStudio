import React,{useEffect,useMemo,useState} from 'react';
import {invoke} from './model';
import {decodeBodyInput} from './body-detector';
import type {LocalEditor} from './local';
import type {MaskCoverage} from './maskCoverage';

// The user identifies the lens. Predict attenuation ranges only inside the surviving mask,
// never infer the position of the pupil from a bright spot. These are source-preview units.
export function lensBand(r:number,g:number,b:number,span:number){
  const l=.2126*r+.7152*g+.0722*b,lo=Math.min(r,g,b);
  if(lo>=245||l>=242&&span<8)return 3;
  if(l>=194&&lo>=145||l>=175&&span<12&&lo>=145)return 2;
  if(l>=76&&lo>=45&&span<48)return 1;
  return 0;
}
const colors=[[130,133,143],[28,220,198],[255,175,47],[245,77,128]];
function inspect(im:HTMLImageElement,g:MaskCoverage){
  const w=im.naturalWidth,h=im.naturalHeight;
  let x0=w,y0=h,x1=0,y1=0;
  const sx=g.step*w/g.imageWidth,sy=g.step*h/g.imageHeight;
  for(let i=0;i<g.paint.length;i++){
    if(g.paint[i]*(1-g.protect[i])<.04)continue;
    const x=i%g.width*sx,y=Math.floor(i/g.width)*sy;
    x0=Math.min(x0,x);x1=Math.max(x1,x);y0=Math.min(y0,y);y1=Math.max(y1,y);
  }
  if(x0>x1||y0>y1)return;
  const margin=Math.max(9,Math.max(sx,sy)*2,(x1-x0)*.18,(y1-y0)*.18);
  x0=Math.max(0,Math.floor(x0-margin));y0=Math.max(0,Math.floor(y0-margin));
  x1=Math.min(w,Math.ceil(x1+margin));y1=Math.min(h,Math.ceil(y1+margin));
  const c=document.createElement('canvas'),scale=Math.min(1,460/Math.max(x1-x0,y1-y0));
  const cw=c.width=Math.ceil((x1-x0)*scale),ch=c.height=Math.ceil((y1-y0)*scale);
  const ctx=c.getContext('2d');if(!ctx||cw<3||ch<3)return;
  ctx.drawImage(im,x0,y0,x1-x0,y1-y0,0,0,cw,ch);
  const raw=ctx.getImageData(0,0,cw,ch);
  const l=new Float32Array(cw*ch),a=raw.data;
  for(let i=0;i<l.length;i++)l[i]=.2126*a[i*4]+.7152*a[i*4+1]+.0722*a[i*4+2];
  const counts=[0,0,0,0];
  for(let i=0;i<l.length;i++){
    const x=i%cw,y=Math.floor(i/cw),j=i*4;
    const gx=Math.round(((x+.5)*(x1-x0)/cw+x0-.5)/sx);
    const gy=Math.round(((y+.5)*(y1-y0)/ch+y0-.5)/sy);
    const k=gx+gy*g.width;
    if(a[j+3]<245||gx<0||gy<0||gx>=g.width||gy>=g.height||g.paint[k]*(1-g.protect[k])<.04)continue;
    const around=[l[i],l[x?i-1:i],l[x<cw-1?i+1:i],l[y?i-cw:i],l[y<ch-1?i+cw:i]];
    const b=lensBand(a[j],a[j+1],a[j+2],Math.max(...around)-Math.min(...around));
    counts[b]++;
    for(let t=0;t<3;t++)a[j+t]=a[j+t]*.47+colors[b][t]*.53;
  }
  const total=counts.reduce((a,b)=>a+b);
  if(!total)return;
  ctx.putImageData(raw,0,0);
  return {map:c.toDataURL(),counts,total};
}
export function LensCheck({local,busy}:{local:LocalEditor;busy:boolean}){
  const {photoKey,coverage}=local;
  const [sample,load]=useState<{key:string;im?:HTMLImageElement}>();
  useEffect(()=>{
    let live=true;
    if(!photoKey)return;
    const [id,rev]=photoKey.split('@');
    void invoke<{image:string}>('brushEdgeInput',{id,revision:Number(rev)})
      .then(reply=>live?decodeBodyInput(reply.image):undefined)
      .then(im=>{if(live)load({key:photoKey,im});})
      .catch(()=>{if(live)load({key:photoKey});});
    return ()=>{live=false;};
  },[photoKey]);
  const im=sample?.key===photoKey?sample.im:undefined;
  const result=useMemo(()=>{try{return im&&coverage?.hasPaint?inspect(im,coverage):undefined;}catch{return undefined;}},[im,coverage]);
  const choose=(strength:number,size:number)=>{
    local.setTool(strength?'paint':'erase');
    local.setRadius(size);local.setStrength(strength||1);local.setVisible(true);
  };
  return <section className="lens-check" aria-label="镜片分区检查">
    <strong>镜片分区检查</strong>
    <p>按原片估算涂过的区域。青色可能有浅反光，橙色偏强，粉色接近全白，灰色请核对边缘。无法识别遮挡背后的眼睛。</p>
    {result?<><img alt="镜片亮度分区" src={result.map} style={{width:'100%',maxHeight:124,objectFit:'contain'}}/>
      <div role="status" style={{display:'flex',gap:'4px 10px',flexWrap:'wrap'}}>
        {['浅反光','强反光','疑似遮挡','待核对'].map((label,i)=>{
          const n=(i+1)%4,c=result.counts[n];
          return <span key={label}><span style={{color:'rgb('+colors[n].join(',')+')'}}>● </span>{label} {c&&c*100/result.total<1?'<1':Math.round(c*100/result.total)}%</span>;
        })}
      </div>
      {result.counts[3]>0&&<p className="set-area-warning">近白区域可能完全遮挡。请擦出无细节区，无法还原瞳孔。</p>}
    </>:<p role="status">{!coverage?.hasPaint?'只沿镜片内可见的反光涂一笔。':sample?.key!==photoKey?'正在检查原片…':'区域过小或原片不可用，请放大核对。'}</p>}
    <div className="segment-actions" style={{flexWrap:'wrap'}}>
      <button className="secondary small" disabled={busy} onClick={()=>choose(.65,.018)}>浅反光笔</button>
      <button className="secondary small" disabled={busy} onClick={()=>choose(.9,.009)}>强反光细笔</button>
      <button className="secondary small" disabled={busy} onClick={()=>choose(0,.009)}>擦出遮挡</button>
    </div>
    <p>仅切换下一笔。保存后用「淡化镜片反光」控制整层，分开调节可另建镜片层。</p>
  </section>;
}
