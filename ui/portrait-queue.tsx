import React,{useEffect,useMemo,useState} from 'react';
import {invoke,messageOf,Photo} from './model';
import {Modal} from './widgets';

type Face={index:number;partial:boolean;eyes:number;density:number;keep:boolean;extreme:string[]};
type Result={id:string;faces?:Face[];status:string;anchor?:string};
type Check={photo:Photo;face?:Face;anchor?:string;warnings:string[]};
const filters=['需复查','未检测','人数不足','眼部遮挡','局部补笔','高强度','全部'];
function warnings(face:Face,photo:Photo){
  const notes=[];
  if(face.partial)notes.push('局部补笔 · 脸部不完整');
  if(face.eyes!==2)notes.push('眼部遮挡或定位不足 · '+face.eyes+'/2');
  if(face.density*Math.min(photo.width,photo.height)<110)notes.push('局部补笔 · 脸部像素偏少');
  if(face.extreme.length)notes.push('高强度 · '+face.extreme.join('、'));
  if(face.keep)notes.push('局部补笔 · 复核保留点');
  return notes;
}
export function PortraitQueue({photos,choose,close}:{photos:Photo[];choose:(photo:Photo,index?:number,anchor?:string)=>void;close:()=>void}){
  const [records,store]=useState<Record<string,Result>>({}),[minimum,min]=useState(1),[scope,setScope]=useState(0);
  const [cap,expand]=useState(50),[job,start]=useState(photos),[busy,setBusy]=useState(true),[error,fail]=useState('');
  useEffect(()=>{
    let live=true;setBusy(true);fail('');
    void (async()=>{
      for(let i=0;live&&i<job.length;i+=12){
        const batch=await invoke<Result[]>('portraitQueue',{ids:job.slice(i,i+12).map(p=>p.id)});
        if(live)store(m=>({...m,...Object.fromEntries(batch.map(r=>[r.id,r]))}));
      }
    })().catch(e=>{if(live)fail(messageOf(e));}).finally(()=>{if(live)setBusy(false);});
    return ()=>{live=false;};
  },[job]);
  const all=useMemo(()=>photos.flatMap((photo):Check[]=>{
    const r=records[photo.id];if(!r)return [];
    if(!r.faces?.length)return [{photo,warnings:[r.status==='none'?'未检测 · 尚无人脸记录':'定位记录不可用，请重新检测']}];
    const few=r.faces.length<minimum?['人数不足 · '+r.faces.length+' / '+minimum]:[];
    return r.faces.map(face=>({photo,face,anchor:r.anchor,warnings:[...few,...warnings(face,photo)]}));
  }),[records,minimum,photos]);
  const subset=(i:number)=>i===6?all:all.filter(r=>i?r.warnings.some(s=>s.startsWith(filters[i])):r.warnings.length);
  const rows=subset(scope),flagged=new Set(rows.filter(r=>r.warnings.length).map(r=>r.photo.id));
  return <Modal title="人像复查" className="output-review" close={close}>
    <div className="review-controls">
      <label>每张至少 <select aria-label="最少人脸数" value={minimum} onChange={e=>min(+e.target.value)}>
        {Array.from({length:16},(_,i)=><option key={i} value={i+1}>{i+1} 人</option>)}</select></label>
      <button className="secondary small" disabled={busy||!flagged.size} onClick={()=>start(photos.filter(p=>flagged.has(p.id)))}>只复查问题图 {flagged.size}</button>
      <span role="status">{busy?'检查中':'已检查'} {Object.keys(records).length} / {photos.length} 张</span>
    </div>
    <p className="review-tip">按已保存的人脸、保护点和参数筛选。单项达到 85 或同区累计达到 135 时提示复核。点选人物可回到编辑器。仅重新读取记录，不运行检测或修改照片。</p>
    <div className="review-tabs">{filters.map((label,i)=><button type="button" key={i} aria-pressed={scope===i} onClick={()=>{setScope(i);expand(50);}}>{label} {subset(i).length}</button>)}</div>
    {error&&<p role="alert">{error}</p>}
    <section className="output-list queue-list">{rows.slice(0,cap).map(({photo,face,anchor,warnings})=>
      <button key={photo.id+'/'+face?.index} type="button" data-index={face?.index} onClick={()=>choose(photo,face?.index,anchor)}>
        <span><strong translate="no">{photo.name}</strong><small translate="no" title={photo.path}>{photo.path}</small></span>
        <span>{face?'人脸 '+(face.index+1):'打开检测'}</span>
        <b>{warnings.join(' · ')||'未触发提示'}</b>
      </button>)}</section>
    {!busy&&!rows.length&&<p>没有符合条件的记录。</p>}
    {rows.length>cap&&<button className="secondary small" onClick={()=>expand(cap+50)}>显示更多</button>}
  </Modal>;
}
