import React,{createContext,useContext,useEffect,useRef,useState} from 'react';
import {BodyPerson,NormalizedPoint,Snapshot,clamp,invoke,messageOf} from './model';
import {decodeBodyInput,detectBody} from './body-detector';
import {detectPortraits} from './portrait-detector';
import {usePeople} from './people';
import {faceAtPoint} from './face-point';

type Box=BodyPerson['box'];
export type OutlineItem={number:number;box:Box};
type OutlineReview={items:OutlineItem[];update:(box:Box)=>void;selected:number;choose:(item:OutlineItem)=>void;skip:()=>void};
type Candidate={person:number;face:boolean;body:boolean;changed:boolean;box:Box};
type Search={key:string;outline?:OutlineReview;phase:'draw'|'manualDraw'|'manualPreview'|'busy'|'preview'|'empty'|'saving';box?:Box;candidate?:Candidate;token?:string;message?:string;onOutlineSaved?:(revision:number)=>void};
export function usePersonSearch(id:string|undefined,revision:number,enabled:boolean,onSaved:(state:Snapshot,index:number)=>void,manual:()=>void){
  const key=id+'/'+revision;
  const [job,setJob]=useState<Search|null>(null);
  const order=useRef(0);
  const ticket=useRef<{id:string;token:string}|null>(null);
  const current=useRef({key,enabled});current.current={key,enabled};
  const active=job?.key===key&&enabled?job:null;
  function release(){
    if(ticket.current)void invoke('personRegionCancel',ticket.current).catch(()=>{});
    ticket.current=null;
  }
  useEffect(()=>{order.current++;setJob(null);return release;},[key,enabled]);
  const cancel=()=>{order.current++;release();setJob(null);};
  const begin=()=>{order.current++;release();setJob({key,phase:'draw'});};
  const beginManual=()=>{order.current++;release();setJob({key,phase:'manualDraw',outline:active?.outline,onOutlineSaved:active?.onOutlineSaved});};
  async function pointScan(point:NormalizedPoint){
    if(!id||!enabled)return;
    const seq=++order.current,live=()=>seq===order.current&&current.current.key===key&&current.current.enabled;
    const onOutlineSaved=active?.onOutlineSaved,outline=active?.outline;
    const area={x:clamp(point.x-.20,0,.60),y:clamp(point.y-.20,0,.60),w:.40,h:.40};
    setJob({key,phase:'busy',message:'正在点击位置附近拟合人脸框…'});
    try{
      const input=await invoke<{image:string;token:string;box:Box}>('personRegionInput',{id,revision,box:area,pointScan:true});
      void invoke('personRegionCancel',{id,token:input.token}).catch(()=>{});
      if(!live())return;
      const b=input.box,draft=await faceAtPoint(await decodeBodyInput(input.image),{x:(point.x-b.x)/b.w,y:(point.y-b.y)/b.h});
      if(!live())return;
      if(!draft){setJob({key,phase:'manualDraw',onOutlineSaved,outline,message:'点击位置的轮廓证据不足，请拖出人脸椭圆。'});return;}
      const box={x:b.x+draft.x*b.w,y:b.y+draft.y*b.h,w:draft.w*b.w,h:draft.h*b.h};
      outline?.update(box);
      setJob({key,phase:'manualPreview',onOutlineSaved,outline,box});
    }catch{if(live())setJob({key,phase:'manualDraw',onOutlineSaved,outline,message:'无法自动拟合此处的人脸，请拖出椭圆。'});}
  }
  async function confirmManual(){
    if(!id||active?.phase!=='manualPreview'||!active.box)return;
    const seq=++order.current;
    const b=active.box;
    setJob({...active,phase:'saving'});
    try{
      const result=await invoke<Snapshot&{maskSlot:number}>('maskManage',{id,revision,operation:'manualFace',
        geometry:{x:b.x+b.w/2,y:b.y+b.h/2,dx:b.w/2,dy:b.h/2,feather:.35,invert:false}});
      if(current.current.key!==key)return;
      const link=result.people?.find(p=>p.maskSlot===result.maskSlot);
      if(!link)throw Error('手选人脸已变化，请重新点选。');
      if(result.document)active.onOutlineSaved?.(result.document.revision);
      setJob(null);onSaved(result,link.index);
    }catch(e){if(seq===order.current)setJob({...active,message:messageOf(e)});}
  }
  async function search(box:Box){
    if(!id||!enabled)return;
    const seq=++order.current;
    const live=()=>seq===order.current&&current.current.key===key&&current.current.enabled;
    setJob({key,phase:'busy',box});
    try{
      const base={id,revision};
      const input=await invoke<{image:string;token:string}>('personRegionInput',{...base,box});
      if(!live()){void invoke('personRegionCancel',{id,token:input.token}).catch(()=>{});return;}
      ticket.current={id,token:input.token};
      const image=await decodeBodyInput(input.image);
      if(!live())return;
      // Run the two local graphs separately. A tight face-only or partly occluded crop
      // can legitimately yield one set of features without a reliable articulated body.
      const faces=await detectPortraits(image,true);
      if(!live())return;
      if(faces.meshes.length>1)throw Error('框内发现多张人脸，请缩小范围，只保留一位人物。');
      // A failed optional pose model must not discard a verified face from this crop.
      const pose=await detectBody(image).catch(e=>{if(!faces.meshes.length)throw e;return {people:0,subjects:[]};});
      if(!live())return;
      if(pose.people>1)throw Error('框内发现多个人体，请缩小范围，只保留一位人物。');
      if(!faces.meshes.length&&!pose.people)throw Error('框内未检测到可靠的人脸或人体。');
      const candidate=await invoke<Candidate>('personRegionPreview',{...base,token:input.token,mesh:faces.meshes[0],eyeVisibility:faces.eyeVisibility[0],pose:pose.subjects[0]});
      if(live())setJob({key,phase:'preview',box,candidate,token:input.token});
    }catch(e){if(live())setJob({key,phase:'empty',box,message:messageOf(e)});}
  }
  async function apply(){
    if(!id||active?.phase!=='preview')return;
    const seq=++order.current;
    setJob({...active,phase:'saving'});
    try{
      ticket.current=null;
      const result=await invoke<Snapshot&{targetPerson:number}>('personRegionSave',{id,revision,token:active.token});
      // The host may finish the confirmed write after the inspector has changed.
      // Adopt it while this photo and base revision are current, even if the overlay closed.
      if(current.current.key!==key)return;
      setJob(null);onSaved(result,result.targetPerson);
    }catch(e){if(seq===order.current)setJob({...active,phase:'empty',message:messageOf(e)});}
  }
  const suggest=(box:Box,onOutlineSaved:(revision:number)=>void,outline?:OutlineReview)=>{
    order.current++;release();setJob({key,phase:'manualPreview',box,onOutlineSaved,outline});
  };
  return {active,begin,beginManual,cancel,search,pointScan,apply,confirmManual,suggest,mark:(box:Box)=>{
    if(box.w<.004||box.h<.004){setJob({key,phase:'manualDraw',outline:active?.outline,onOutlineSaved:active?.onOutlineSaved,message:'请框住整张脸，再确认选区。'});return;}
    active?.outline?.update(box);
    setJob({key,phase:'manualPreview',box,onOutlineSaved:active?.onOutlineSaved,outline:active?.outline});
  },manual:()=>{cancel();manual();}};
}
type Controller=ReturnType<typeof usePersonSearch>;
export const PersonSearchContext=createContext<Controller|null>(null);
export function PersonSearchControls({disabled}:{disabled:boolean}){
  const search=useContext(PersonSearchContext)!;
  const job=search.active,candidate=job?.candidate;
  const people=usePeople();
  const box=job?.phase==='manualPreview'?job.box:undefined;
  const overlap=box&&people?.visible.some(p=>{
    const b=p.face?.box??p.manual?.box;
    if(!b)return false;
    const w=Math.max(0,Math.min(box.x+box.w,b.x+b.w)-Math.max(box.x,b.x)),h=Math.max(0,Math.min(box.y+box.h,b.y+b.h)-Math.max(box.y,b.y));
    return w*h>.15*Math.min(box.w*box.h,b.w*b.h);
  });
  if(!job)return <div className="segment-actions"><button type="button" className="secondary small" disabled={disabled} onClick={search.begin}>框选补检人物</button>
    <button type="button" className="secondary small" disabled={disabled} onClick={search.beginManual}>手动补选人脸</button></div>;
  return <div className="person-search-controls">
    {box&&<div className="segment-actions"><span>{overlap?'手选范围与已定位人脸重叠，请核对相邻人物。':'微调手选人脸范围'}</span>
      {(['←','→','↑','↓','缩小','放大'] as const).map((action,i)=><button key={action} type="button" disabled={disabled}
        aria-label={['左移人脸框','右移人脸框','上移人脸框','下移人脸框','缩小人脸框','放大人脸框'][i]} onClick={()=>{
          const scale=i===4?.90:i===5?1.1:1,w=clamp(box.w*scale,.004,1),h=clamp(box.h*scale,.004,1);
          search.mark({x:clamp(box.x+(box.w-w)/2+(i===0?-1:i===1?1:0)*box.w*.06,0,1-w),
            y:clamp(box.y+(box.h-h)/2+(i===2?-1:i===3?1:0)*box.h*.06,0,1-h),w,h});
        }}>{action}</button>)}</div>}
    <p role="status">{job.phase==='manualDraw'?job.message||'点一下漏检人脸的中心，或沿边缘拖出椭圆。':
      job.phase==='manualPreview'?job.message||(job.onOutlineSaved?'核对椭圆内的人脸。采用后可调局部光色，五官塑形需要完整的人脸关键点。':'确认椭圆内是要提亮的人脸。可在蒙版中继续修边。'):job.phase==='draw'?'在原片上拖出矩形，尽量框全目标人物的脸和双肩。':
      job.phase==='busy'?job.message||'正在本机检测框内的人脸和人体…':job.phase==='saving'?'正在保存人物…':
      job.phase==='empty'?job.message:
      '人物 '+(candidate!.person+1)+' · '+(candidate!.face&&candidate!.body?'已定位人脸和人体':candidate!.face?'仅定位到人脸':'仅定位到人体')+(candidate!.changed?'':'，照片里已有此人')+'。'}</p>
    <div className="segment-actions">
      {job.phase==='preview'&&<button className="primary small" disabled={disabled} onClick={()=>void search.apply()}>{candidate!.changed?'采用补检结果':'选中已有的人物'}</button>}
      {job.phase==='manualPreview'&&<button className="primary small" disabled={disabled} onClick={()=>void search.confirmManual()}>{job.onOutlineSaved?'采用侧脸范围':'保存手选人脸'}</button>}
      {job.phase==='manualPreview'&&job.outline&&<button type="button" className="secondary small" disabled={disabled} onClick={job.outline.skip}>跳过此范围</button>}
      {['manualPreview','empty'].includes(job.phase)&&<button className="secondary small" disabled={disabled} onClick={search.beginManual}>{job.phase==='empty'?'手动补选人脸':'重画人脸范围'}</button>}
      {['empty','preview'].includes(job.phase)&&<button className="secondary small" disabled={disabled} onClick={search.begin}>重新框选</button>}
      {job.phase==='empty'&&<button className="secondary small" disabled={disabled} onClick={search.manual}>改用手绘蒙版</button>}
      <button className="secondary small" disabled={disabled||job.phase==='saving'} onClick={search.cancel}>取消补检</button>
    </div>
  </div>;
}
function bounds(a:NormalizedPoint,b:NormalizedPoint):Box{
  return {x:Math.min(a.x,b.x),y:Math.min(a.y,b.y),w:Math.abs(a.x-b.x),h:Math.abs(a.y-b.y)};
}
export function PersonSearchOverlay(){
  const search=useContext(PersonSearchContext)!;
  const start=useRef<NormalizedPoint|null>(null);
  const [pending,setPending]=useState<Box|null>(null);
  const job=search.active;
  const drag=useRef<{x:number;y:number;box:Box;resize:boolean;pointer:number}|null>(null);
  const [adjust,setAdjust]=useState<Box|null>(null);
  const review=job?.phase==='manualPreview'?job.outline:undefined;
  useEffect(()=>{drag.current=null;setAdjust(null);start.current=null;setPending(null);},[review,job?.phase]);
  if(!job)return null;
  const position=(e:React.PointerEvent<HTMLDivElement>)=>{
    const rect=e.currentTarget.getBoundingClientRect();
    return {x:clamp((e.clientX-rect.left)/rect.width,0,1),y:clamp((e.clientY-rect.top)/rect.height,0,1)};
  };
  const manual=job.phase==='manualDraw'||job.phase==='manualPreview',drawing=job.phase==='draw'||job.phase==='manualDraw';
  const box=drawing?pending:adjust||job.candidate?.box||job.box;
  const adjusted=(e:React.PointerEvent<HTMLDivElement>)=>{
    const from=drag.current!;
    const p=position(e),dx=p.x-from.x,dy=p.y-from.y,b=from.box;
    if(from.resize)return {...b,w:clamp(b.w+dx,.004,1-b.x),h:clamp(b.h+dy,.004,1-b.y)};
    return {...b,x:clamp(b.x+dx,0,1-b.w),y:clamp(b.y+dy,0,1-b.h)};
  };
  return <div className="person-search-overlay" aria-label="框选补检区域" onPointerDown={e=>{
    e.stopPropagation();
    if(!e.isPrimary||e.button!==0)return;
    if(review&&box&&e.target instanceof HTMLElement&&e.target.closest('[data-drag-outline]')){
      e.preventDefault();e.currentTarget.setPointerCapture(e.pointerId);
      drag.current={...position(e),box,resize:!!e.target.closest('[data-resize-outline]'),pointer:e.pointerId};return;
    }
    if(!drawing)return;
    start.current=position(e);setPending(null);e.currentTarget.setPointerCapture(e.pointerId);
  }} onPointerMove={e=>{e.stopPropagation();if(drag.current?.pointer===e.pointerId)setAdjust(adjusted(e));else if(e.isPrimary&&start.current)setPending(bounds(start.current,position(e)));}}
    onPointerUp={e=>{
      e.stopPropagation();
      if(drag.current?.pointer===e.pointerId){
        const updated=adjusted(e);drag.current=null;setAdjust(null);search.mark(updated);return;
      }
      if(!e.isPrimary||!start.current)return;
      const rect=bounds(start.current,position(e));start.current=null;setPending(null);
      if(manual&&rect.w<.004&&rect.h<.004)void search.pointScan(position(e));else if(manual)search.mark(rect);else void search.search(rect);
    }} onPointerCancel={()=>{drag.current=null;setAdjust(null);start.current=null;setPending(null);}} onDoubleClick={e=>e.stopPropagation()}>
    {review&&review.items.map(item=>{
      const selected=item.number===review.selected;
      const b=selected&&box?box:item.box;
      const style={left:b.x*100+'%',top:b.y*100+'%',width:b.w*100+'%',height:b.h*100+'%'};
      return selected?<div key={item.number} data-drag-outline className="outline-choice is-current" style={style}>
        <b>{item.number}</b><i data-resize-outline title="拖动调整人脸范围"/></div>:
        <button type="button" key={item.number} className="outline-choice" style={style} onClick={()=>review.choose(item)}
          aria-label={'在原图核对侧脸 '+item.number}><b>{item.number}</b></button>;
    })}
    {box&&!review&&<div className="person-search-rect" style={{borderRadius:manual?'50%':undefined,left:100*box.x+'%',top:100*box.y+'%',width:100*box.w+'%',height:100*box.h+'%'}}/>}
  </div>;
}
