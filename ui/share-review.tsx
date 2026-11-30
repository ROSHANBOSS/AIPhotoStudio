import React,{useEffect,useId,useState} from 'react';
import type {ExportSettings} from './export-settings';
import {invoke,messageOf,Preview} from './model';
import {outputFrame} from './share-tools';
import {MatteFilter} from './transparency';
import {Modal} from './widgets';

export function useShareReview(id:string,revision:number){
  const [image,setImage]=useState(''),[marks,setMarks]=useState<number>(),[error,setError]=useState('');
  const [attempt,retry]=useState(0);
  useEffect(()=>{
    let live=true;setImage('');setMarks(undefined);setError('');
    Promise.all([invoke<Preview>('preview',{id,revision,maxEdge:640}),invoke<unknown[]>('areaData',{id,revision,areaTool:'privacy'})])
      .then(([preview,areas])=>{if(live){setImage(preview.image);setMarks(areas.length);}})
      .catch(e=>{if(live)setError(messageOf(e));});
    return()=>{live=false;};
  },[id,revision,attempt]);
  return {image,marks,error,retry:()=>retry(v=>v+1)};
}
type Review=ReturnType<typeof useShareReview>;
type Guide='off'|'circle'|'banner'|'registration';
export function outputDimensions(value:ExportSettings,w:number,h:number){
  if(value.layout)return [value.outputWidth!,value.outputHeight!];
  const scale=value.longEdge?Math.min(1,value.longEdge/Math.max(w,h)):1;
  return [Math.max(1,Math.round(w*scale)),Math.max(1,Math.round(h*scale))];
}
export function OutputPicture({image,value,width,height,guide='off',margin=10,head=8,eyes=40}:{image:string;value:ExportSettings;width:number;height:number;guide?:Guide;margin?:number;head?:number;eyes?:number}){
  const [w,h]=outputDimensions(value,width,height),box=outputFrame(value,width,height);
  const clip=useId().replace(/:/g,''),filter='proof-paper-'+clip;
  const pad=value.layout==='pad';
  const paper=pad&&value.background&&value.background!=='transparent'?value.background:value.format==='jpeg'?(value.matte||'#ffffff'):'';
  const bounds=pad?box:{x:-box.x/box.w,y:-box.y/box.h,w:1/box.w,h:1/box.h};
  const radius=Math.min(w,h)/2,bw=Math.min(w,3*h),bh=bw/3;
  const inset=margin/100;
  return <div className="review-picture" style={{aspectRatio:w+'/'+h,width:'min(100%, '+(165*w/h)+'px)',backgroundColor:paper||undefined}}>
    {paper&&<MatteFilter id={filter} color={paper}/>}
    <img src={image} alt="分享成品预览" style={{left:bounds.x*100+'%',top:bounds.y*100+'%',width:bounds.w*100+'%',height:bounds.h*100+'%',filter:paper?'url(#'+filter+')':undefined}}/>
    {guide==='registration'&&<svg className="share-safe-guide" aria-label="报名照构图参考线" viewBox={'0 0 '+w+' '+h} preserveAspectRatio="none">
      {[head,eyes].map((p,i)=><line key={i} x1={0} x2={w} y1={p*h/100} y2={p*h/100} stroke={i?'#56eaff':'#ffe96a'} strokeDasharray={i?'6 3':'3 2'} strokeWidth={2} vectorEffect="non-scaling-stroke"/>)}
    </svg>}
    {(guide==='circle'||guide==='banner')&&<svg className="share-safe-guide" aria-label="安全区参考线" viewBox={'0 0 '+w+' '+h} preserveAspectRatio="none">
      <defs><mask id={clip} maskUnits="userSpaceOnUse" x={0} y={0} width={w} height={h}><rect width={w} height={h} fill="white"/>
        {guide==='circle'?<circle cx={w/2} cy={h/2} r={radius} fill="black"/>:<rect x={(w-bw)/2} y={(h-bh)/2} width={bw} height={bh} fill="black"/>}</mask></defs>
      <rect width={w} height={h} opacity=".68" mask={'url(#'+clip+')'}/>
      {guide==='circle'?<circle cx={w/2} cy={h/2} r={radius*(1-2*inset)} fill="none" stroke="#fff" strokeDasharray="4 3" vectorEffect="non-scaling-stroke"/>:
      <rect x={(w-bw)/2+bw*inset} y={(h-bh)/2+bh*inset} width={bw*(1-2*inset)} height={bh*(1-2*inset)} fill="none" stroke="#fff" strokeDasharray="4 3" vectorEffect="non-scaling-stroke"/>}
    </svg>}
  </div>;
}

export function ShareReview({review,value,width,height,framed,copy=false,registration=false}:{review:Review;value:ExportSettings;width:number;height:number;framed:boolean;copy?:boolean;registration?:boolean}){
  const [guide,setGuide]=useState<Guide>(registration?'registration':'off'),[margin,setMargin]=useState(10);
  const [head,setHead]=useState(8),[eyes,setEyes]=useState(40);
  useEffect(()=>{setGuide(registration?'registration':'off');},[registration]);
  const [w,h]=outputDimensions(value,width,height);
  return <section className="share-review" aria-label="分享前检查">
    <strong>分享前检查</strong>
    {review.image&&<OutputPicture image={review.image} value={value} width={width} height={height} guide={guide} margin={margin} head={head} eyes={eyes}/>}
    {review.error?<div role="alert">{review.error} <button className="secondary small" onClick={review.retry}>重新读取预览</button></div>:review.marks===undefined?<small role="status">正在读取分享预览…</small>:
    <small>已应用的隐私框数 <b>{review.marks}</b></small>}
    <small>{framed?'已采用保存的构图':'保留原片构图'} · {value.layout==='crop'?'按规格裁切填满':value.layout==='pad'?'按规格保留整图并加边':'沿用当前画面边界'} · {w} × {h} px</small>
    <small>{copy?'剪贴板只包含成图像素，拍摄位置和相机信息均已移除。':'成品移除 GPS 位置和拍摄信息，保留 sRGB 色彩配置。'}</small>
    {!copy&&<label>平台遮挡预览 <select aria-label="平台遮挡预览" value={guide} onChange={e=>setGuide(e.target.value as Guide)}>
      <option value="off">关闭参考线</option><option value="circle">圆形头像</option><option value="banner">横幅 3:1</option><option value="registration">报名照构图</option></select></label>}
    {!copy&&guide==='registration'&&<><small>按本次报名要求调整。从成品上边缘量起，黄线对准头顶，蓝线对准双眼。参考线仅用于预览。</small>
      <label>头顶留白<input aria-label="头顶留白" type="range" min={0} max={eyes-1} value={head} onChange={e=>setHead(e.target.valueAsNumber)}/> {head}%</label>
      <label>眼睛高度<input aria-label="眼睛高度" type="range" min={head+1} max={98} value={eyes} onChange={e=>setEyes(e.target.valueAsNumber)}/> {eyes}%</label>
      <small>{w} × {h} px · {value.measuredBytes?value.measuredBytes.toLocaleString()+' B':value.maxBytes?'请试算文件体积':'未设体积上限'}</small></>}
    {!copy&&(guide==='circle'||guide==='banner')&&<><label>安全区内缩 <input aria-label="安全区内缩" type="range" min={0} max={35} value={margin} onChange={e=>setMargin(e.target.valueAsNumber)}/> {margin}%</label>
      <small>暗区模拟平台遮挡，虚线和暗区只在预览中显示。</small></>}
  </section>;
}

export function CopyReview({id,revision,width,height,framed,busy,close,copy}:{id:string;revision:number;width:number;height:number;framed:boolean;busy:boolean;close:()=>void;copy:()=>void}){
  const review=useShareReview(id,revision);
  return <Modal title="复制前检查" close={busy?()=>{}:close}><ShareReview review={review} value={{format:'png',quality:95,longEdge:0}} width={width} height={height} framed={framed} copy/>
    <div className="dialog-actions"><button className="secondary" disabled={busy} onClick={close}>取消</button>
      <button className="primary" disabled={busy||!review.image} onClick={copy}>确认复制成图</button></div></Modal>;
}
