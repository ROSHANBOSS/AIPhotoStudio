import React,{useEffect,useRef,useState} from 'react';
import {clamp,invoke,messageOf,Photo,Preview} from './model';

type Overview=Preview&{fullWidth:number;fullHeight:number;geometry:string};
type Center={x:number;y:number};
function useOverview(photo:Photo){
  const [result,setResult]=useState<{key:string;frame?:Overview;error?:string}>();
  const key=photo.id+'@'+photo.revision;
  useEffect(()=>{let live=true;
    invoke<Overview>('versionOverview',{id:photo.id,revision:photo.revision??0}).then(frame=>{
      if(live)setResult({key,frame});
    }).catch(e=>{if(live)setResult({key,error:messageOf(e)});});
    return ()=>{live=false;};
  },[key]);
  return result?.key===key?result:undefined;
}
function Pane({photo,frame,detail,center,move,side}:{photo:Photo;frame:Overview;detail:boolean;center:Center;move:(p:Center)=>void;side:string}){
  const box=useRef<HTMLDivElement>(null),drag=useRef<{x:number;y:number;start:Center}|null>(null);
  const [size,setSize]=useState({w:1,h:1}),[tile,setTile]=useState<{key:string;src?:string;error?:string}>();
  useEffect(()=>{const el=box.current;if(!el)return;const observer=new ResizeObserver(()=>{
    setSize({w:el.clientWidth,h:el.clientHeight});});observer.observe(el);return ()=>observer.disconnect();},[]);
  const dpr=window.devicePixelRatio||1;
  const w=Math.min(frame.fullWidth,Math.max(1,Math.round(size.w*dpr))),h=Math.min(frame.fullHeight,Math.max(1,Math.round(size.h*dpr)));
  const x=clamp(Math.round(center.x*frame.fullWidth-w/2),0,frame.fullWidth-w),y=clamp(Math.round(center.y*frame.fullHeight-h/2),0,frame.fullHeight-h);
  const key=[photo.id,photo.revision,x,y,w,h].join('/');
  useEffect(()=>{if(!detail||size.w<=1)return;let live=true;const timer=window.setTimeout(()=>{
    invoke<Preview>('viewport',{id:photo.id,revision:photo.revision??0,x,y,width:w,height:h,versionPanel:side}).then(f=>{
      if(live)setTile({key,src:f.image});
    }).catch(e=>{if(live)setTile({key,error:messageOf(e)});});
  },55);return ()=>{live=false;window.clearTimeout(timer);};},[detail,key,side]);
  const shown=detail&&tile?.key===key?tile:undefined;
  return <div ref={box} style={{height:220,overflow:'hidden',background:'#191b1f',display:'grid',placeItems:'center',touchAction:'none',cursor:detail?'grab':'crosshair'}}
    onPointerDown={e=>{if(e.button!==0)return;e.currentTarget.setPointerCapture(e.pointerId);drag.current={x:e.clientX,y:e.clientY,start:center};}}
    onPointerMove={e=>{const p=drag.current;if(!p||!detail)return;
      move({x:clamp(p.start.x-(e.clientX-p.x)*dpr/frame.fullWidth,0,1),y:clamp(p.start.y-(e.clientY-p.y)*dpr/frame.fullHeight,0,1)});}}
    onPointerUp={()=>{drag.current=null;}} onLostPointerCapture={()=>{drag.current=null;}}>
    {detail&&!shown?.src?<span role="status">{shown?.error||'正在加载原像素细节…'}</span>:<img draggable={false}
      style={detail?{width:w/dpr,height:h/dpr}:{maxWidth:'100%',maxHeight:220,objectFit:'contain'}} alt={String(photo.versionName||photo.name)}
      src={shown?.src||frame.image} onClick={e=>{if(detail)return;const r=e.currentTarget.getBoundingClientRect();move({x:clamp((e.clientX-r.left)/r.width,0,1),y:clamp((e.clientY-r.top)/r.height,0,1)});}}/>}
  </div>;
}
export function VersionCompare({versions,current,edit}:{versions:Photo[];current:Photo;edit:(p:Photo)=>void}){
  const [ids,choose]=useState([current.id,versions.find(p=>p.id!==current.id)!.id]),[detail,setDetail]=useState(false);
  const [center,move]=useState<Center>({x:.5,y:.5});
  const left=versions.find(p=>p.id===ids[0])||current,right=versions.find(p=>p.id===ids[1])||versions[1];
  const a=useOverview(left),b=useOverview(right);
  return <section><div className="button-line"><button className="secondary small" aria-pressed={detail} onClick={()=>setDetail(!detail)}>{detail?'适应窗口':'同步查看 100%'}</button>
    <button className="secondary small" onClick={()=>move({x:.5,y:.5})}>居中</button></div>
    <p>{a?.frame&&b?.frame&&a.frame.geometry!==b.frame.geometry?'两个版本的构图不同，联动位置按各自成片的相对坐标显示。':detail?'拖动任一侧，两侧同步移动。':'点照片选择细节位置，再切换到 100%。'}</p>
    <div style={{display:'grid',gridTemplateColumns:'1fr 1fr',gap:6}}>{[left,right].map((p,i)=>{const res=i?b:a;return <div key={i} style={{minWidth:0}}>
      <select aria-label={i?'右侧版本':'左侧版本'} value={p.id} onChange={e=>choose(i?[ids[0],e.target.value]:[e.target.value,ids[1]])}>{versions.map(v=><option key={v.id} disabled={v.id===ids[1-i]} value={v.id}>{String(v.versionName||v.name)}</option>)}</select>
      {res?.frame?<Pane photo={p} frame={res.frame} center={center} detail={detail} move={move} side={i?'right':'left'}/>:<p role="status">{res?.error||'正在读取照片…'}</p>}
      <button className="secondary small" onClick={()=>edit(p)}>{i?'编辑右侧版本':'编辑左侧版本'}</button></div>;})}</div></section>;
}
