import React,{useEffect,useState} from 'react';
import {BrushStroke,invoke,messageOf} from './model';
import {sceneCandidates} from './scene-candidates';
import {decodeBodyInput,loadBodyModel} from './body-detector';
import {detectMask} from './mask-detector';
import {DustPoint,clearOfStrokes,dustPoints} from './background-dust';

type Scan={width:number;height:number;points:(DustPoint&{kind?:string;blocked?:boolean})[];crops:string[]};
async function scan(id:string,revision:number,objects:boolean):Promise<Scan>{
  const input=await invoke<{image:string}>('brushEdgeInput',{id,revision});
  const image=await decodeBodyInput(input.image);
  const mask=atob(await detectMask(input.image,'backdrop'));
  const canvas=document.createElement('canvas'),ratio=Math.min(1,800/Math.max(image.naturalWidth,image.naturalHeight));
  // Keep four-pixel row alignment when the pose runtime reads its float mask.
  const width=canvas.width=objects?Math.max(4,4*Math.round(image.naturalWidth*ratio/4)):Math.max(1,Math.round(image.naturalWidth*ratio));
  const height=canvas.height=Math.max(1,Math.round(image.naturalHeight*ratio));
  const context=canvas.getContext('2d');
  if(!context)throw new Error('无法读取原片轮廓。');
  context.drawImage(image,0,0,width,height);
  const pixels=context.getImageData(0,0,width,height).data,bg=Uint8Array.from(mask,ch=>ch.charCodeAt(0));
  let points:Scan['points']=[];
  if(objects){
    const detector=await loadBodyModel();
    try{detector.detect(canvas,result=>{points=sceneCandidates(pixels,width,height,bg,result.landmarks);});}
    catch{throw new Error('未能核对人物位置，已保留原图。可重试或手动点修。');}
  }else points=dustPoints(pixels,width,height,bg);
  const crops=points.map(p=>{
    const tile=document.createElement('canvas');tile.width=tile.height=100;
    const c=tile.getContext('2d')!,r=p.radius*Math.min(width,height),side=10*r;
    c.fillStyle="#25282b";c.fillRect(0,0,100,100);
    c.drawImage(canvas,p.x*width-side/2,p.y*height-side/2,side,side,0,0,100,100);
    c.strokeStyle='#082326';c.lineWidth=3;c.beginPath();c.arc(50,50,10,0,2*Math.PI);c.stroke();
    c.lineWidth=1.5;c.strokeStyle='#8df3dc';c.stroke();return tile.toDataURL();
  });
  return {points,crops,width,height};
}

export function BackgroundDust({id,revision,locked,strokes,onAdd}:{id:string;revision:number;locked:boolean;
  strokes:BrushStroke[];onAdd:(p:DustPoint[])=>boolean}){
  const [state,setState]=useState<Scan|string|null>(null),[picked,setPicked]=useState<number[]>([]);
  const [objects,setObjects]=useState(false);
  const [pending,setPending]=useState(false);
  useEffect(()=>{setState(null);setPicked([]);setPending(false);},[id,revision]);
  useEffect(()=>{
    if(!pending)return;
    let live=true;
    void scan(id,revision,objects).then(v=>{if(live)setState(v);},e=>{if(live)setState(messageOf(e));})
      .finally(()=>{if(live)setPending(false);});
    return ()=>{live=false;};
  },[pending,id,revision,objects]);
  const found=state&&typeof state!=='string'?state:null;
  const rows=found?found.points.map((p,i)=>({p,i})).filter(({p})=>clearOfStrokes(p,strokes,found.width,found.height)):[];
  const chosen=rows.filter(({p,i})=>!p.blocked&&picked.includes(i)).map(({p})=>p);
  return <div className="dust-picks">
    <button className="secondary small" type="button" disabled={locked||pending}
      onClick={()=>{setObjects(false);setPicked([]);setState(null);setPending(true);}}>{pending&&!objects?'正在检查背景…':found&&!objects?'重新检查背景':'查找背景小污点'}</button>
    <button className="secondary small" type="button" disabled={locked||pending}
      onClick={()=>{setObjects(true);setPicked([]);setState(null);setPending(true);}}>{pending&&objects?'正在检查背景…':found&&objects?'重新检查杂物':'查找杂物与远处人物'}</button>
    {pending?null:typeof state==='string'?<p role="alert">{state}</p>:found&&<>
      {rows.length?<><p>{objects?'只建议周围平坦的孤立小物。请核对同伴、动物和文字，人物不完整或附近有遮挡时仅提示。':'仅检查原片的平坦背景。逐个勾选圈内污点，避开文字和有意保留的细节。'}</p>
        <div style={{display:'grid',gridTemplateColumns:'repeat(3,minmax(0,1fr))',gap:6}}>
        {rows.map(({p,i})=><label key={i} style={{display:'block',cursor:'pointer'}}>
          <img alt="" src={found.crops[i]} style={{display:'block',width:'100%',borderRadius:4}}/>
          <input type="checkbox" aria-label={(p.blocked?'保留人物':p.kind==='figure'?'复核远处人物':objects?'复核杂物':'复核污点')+' '+(i+1)} checked={picked.includes(i)} disabled={locked||p.blocked}
            onChange={e=>setPicked(e.target.checked?[...picked,i]:picked.filter(k=>k!==i))}/>
          {objects&&<small>{p.blocked?'保留人物':p.kind==='figure'?'疑似远处人物':'疑似杂物'}<br/></small>}{Math.round(p.x*100)}% · {Math.round(p.y*100)}%
        </label>)}</div>
        <button type="button" className="secondary small" disabled={locked||!chosen.length}
          onClick={()=>{if(onAdd(chosen)){setPicked([]);setState(null);}}}>加入修复草稿</button>
        <p>按当前画笔强度添加，可一次撤销。检查预览后再保存笔迹。</p></>:<p role="status">{objects?'没有适合单点修复的孤立物体。':'没有可安全建议的小污点。可在原片手动点修。'}</p>}
      <button type="button" className="text-button" disabled={locked} onClick={()=>{setState(null);setPicked([]);}}>收起检查结果</button>
    </>}
  </div>;
}
