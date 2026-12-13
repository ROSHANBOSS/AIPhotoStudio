import React,{useEffect,useRef,useState} from 'react';
import {VersionDiff,RestoreOptions} from './version-diff';
import {Values,clamp,invoke,messageOf,Photo,Preview} from './model';

type Overview=Preview&{settings:Values;faceKey?:string|null;fullWidth:number;fullHeight:number;geometry:string;toSource:number[]};
type Center={x:number;y:number};
type Pin=Center&{label:string};
const mid={x:.5,y:.5};
function project(m:number[],p:Center){
  const z=m[6]*p.x+m[7]*p.y+m[8];
  return {x:(m[0]*p.x+m[1]*p.y+m[2])/z,y:(m[3]*p.x+m[4]*p.y+m[5])/z};
}
function locate(frame:Overview,p:Center){
  // The adjugate has the same projected coordinates as the inverse.
  const [a,b,c,d,e,f,g,h,i]=frame.toSource;
  const q=project([e*i-f*h,c*h-b*i,b*f-c*e,f*g-d*i,a*i-c*g,c*d-a*f,d*h-e*g,b*g-a*h,a*e-b*d],p);
  if(!(q.x>=-1e-7&&q.y>=-1e-7&&q.x<=1.0000001&&q.y<=1.0000001))return null;
  return {x:clamp(q.x,0,1),y:clamp(q.y,0,1)};
}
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
function Pane({photo,frame,detail,center,move,side,blind}:{photo:Photo;frame:Overview;detail:boolean;center:Center|null;move:(p:Center)=>void;side:string;blind:boolean}){
  const box=useRef<HTMLDivElement>(null),drag=useRef<{x:number;y:number;start:Center}|null>(null);
  const [size,setSize]=useState({w:1,h:1}),[tile,setTile]=useState<{key:string;src?:string;error?:string}>();
  useEffect(()=>{const el=box.current;if(!el)return;const observer=new ResizeObserver(()=>{
    setSize({w:el.clientWidth,h:el.clientHeight});});observer.observe(el);return ()=>observer.disconnect();},[]);
  const dpr=window.devicePixelRatio||1;
  const w=Math.min(frame.fullWidth,Math.max(1,Math.round(size.w*dpr))),h=Math.min(frame.fullHeight,Math.max(1,Math.round(size.h*dpr)));
  const cx=(center?.x??.5)*frame.fullWidth,cy=(center?.y??.5)*frame.fullHeight;
  const x=clamp(Math.round(cx-w/2),0,frame.fullWidth-w),y=clamp(Math.round(cy-h/2),0,frame.fullHeight-h);
  const key=[photo.id,photo.revision,x,y,w,h].join('/');
  const inside=!!center;
  useEffect(()=>{if(!detail||!inside||size.w<=1)return;let live=true;const timer=window.setTimeout(()=>{
    invoke<Preview>('viewport',{id:photo.id,revision:photo.revision??0,x,y,width:w,height:h,versionPanel:side}).then(f=>{
      if(live)setTile({key,src:f.image});
    }).catch(e=>{if(live)setTile({key,error:messageOf(e)});});
  },55);return ()=>{live=false;window.clearTimeout(timer);};},[detail,key,side,inside]);
  const shown=detail&&tile?.key===key?tile:undefined;
  const ratio=Math.min(size.w/frame.width,size.h/frame.height);
  const width=frame.width*ratio,height=frame.height*ratio;
  return <div ref={box} className="version-pane" data-detail={detail} data-inside={inside}
    onPointerDown={e=>{if(e.button!==0||!detail||!center)return;e.currentTarget.setPointerCapture(e.pointerId);drag.current={x:e.clientX,y:e.clientY,start:center};}}
    onPointerMove={e=>{const p=drag.current;if(!p||!detail)return;
      move({x:clamp(p.start.x-(e.clientX-p.x)*dpr/frame.fullWidth,0,1),y:clamp(p.start.y-(e.clientY-p.y)*dpr/frame.fullHeight,0,1)});}}
    onPointerUp={()=>{drag.current=null;}} onLostPointerCapture={()=>{drag.current=null;}}>
    {detail&&!inside?<span role="status">此位置已被裁掉</span>:detail&&!shown?.src?<span role="status">{shown?.error||'正在加载原像素细节…'}</span>:<>
      <img draggable={false} alt={blind?(side==='left'?'A':'B'):String(photo.versionName||photo.name)}
        style={detail?{width:w/dpr,height:h/dpr,left:size.w/2+(x-cx)/dpr,top:size.h/2+(y-cy)/dpr}:{width,height,left:(size.w-width)/2,top:(size.h-height)/2}}
        src={shown?.src||frame.image} onClick={e=>{if(detail)return;const r=e.currentTarget.getBoundingClientRect();move({x:clamp((e.clientX-r.left)/r.width,0,1),y:clamp((e.clientY-r.top)/r.height,0,1)});}}/>
      {!detail&&center&&<i className="version-reticle" style={{left:size.w/2+(center.x-.5)*width,top:size.h/2+(center.y-.5)*height}}/>}
      {!inside&&<span className="pin-outside">此位置已被裁掉</span>}
    </>}
  </div>;
}

export function VersionCompare({versions,current,edit,blind,setBlind,options}:{options:RestoreOptions;versions:Photo[];current:Photo;edit:(p:Photo)=>void;blind:boolean;setBlind:(v:boolean)=>void}){
  const [ids,choose]=useState([current.id,versions.find(p=>p.id!==current.id)!.id]),[detail,setDetail]=useState(false);
  const [center,move]=useState<Center|null>(null),[align,setAlign]=useState(true);
  const [points,save]=useState<Pin[]>([]),[name,setName]=useState('');
  const left=versions.find(p=>p.id===ids[0])||current,right=versions.find(p=>p.id===ids[1])||versions[1];
  const a=useOverview(left),b=useOverview(right);
  const both=!!a?.frame&&!!b?.frame;
  const origin=a?.frame?project(a.frame.toSource,mid):mid;
  const anchor=center??(align?origin:mid);
  const source=align?anchor:a?.frame?project(a.frame.toSource,anchor):mid;
  function linked(on:boolean){
    move(on?source:a?.frame?locate(a.frame,source)??mid:mid);
    setAlign(on);
  }
  function add(){
    if(!both||!name.trim())return;
    save([...points.filter(p=>p.label!==name.trim()),{...source,label:name.trim()}]);
    setName('');setAlign(true);move(source);
  }
  function toggleBlind(){
    if(!blind){
      move(anchor);
      if(crypto.getRandomValues(new Uint8Array(1))[0]&1)choose([ids[1],ids[0]]);
    }
    setBlind(!blind);
  }
  return <section className="version-review">
    <div className="button-line review-bar">
      <button className="secondary small" aria-pressed={detail} onClick={()=>setDetail(!detail)}>{detail?'适应窗口':'同步查看 100%'}</button>
      <button className="secondary small" aria-pressed={align} onClick={()=>linked(!align)}>按原片对齐</button>
      <button className="secondary small" onClick={()=>move(null)}>居中</button>
      <button className="secondary small blind-toggle" aria-pressed={blind} disabled={!both&&!blind} onClick={toggleBlind}>{blind?'揭晓版本':'随机盲评'}</button>
    </div>
    <p className="review-instructions">{!align&&a?.frame&&b?.frame&&a.frame.geometry!==b.frame.geometry?'两个版本的构图不同，联动位置按各自成片的相对坐标显示。':detail?'拖动任一侧，两侧同步移动。':align?'点选眼睛、皮肤或轮廓，两侧按原片位置对齐。':'点照片选择细节位置，再切换到 100%。'}</p>
    <div className="version-pair">{[left,right].map((p,i)=>{const res=i?b:a;return <div key={i}>
      {blind?<b className="blind-side">{i?'B':'A'}</b>:<select aria-label={i?'右侧版本':'左侧版本'} value={p.id} onChange={e=>choose(i?[ids[0],e.target.value]:[e.target.value,ids[1]])}>{versions.map(v=><option key={v.id} disabled={v.id===ids[1-i]} value={v.id}>{String(v.versionName||v.name)}</option>)}</select>}
      {res?.frame?<Pane photo={p} frame={res.frame} center={align?locate(res.frame,anchor):anchor} detail={detail} move={pos=>move(align?project(res.frame!.toSource,pos):pos)} side={i?'right':'left'} blind={blind}/>:<p role="status">{res?.error||'正在读取照片…'}</p>}
      {!blind&&<button className="secondary small" onClick={()=>edit(p)}>{i?'编辑右侧版本':'编辑左侧版本'}</button>}</div>;})}</div>
    <div className="version-points">
      <input aria-label="取景点名称" value={name} maxLength={24} placeholder="取景点名称" onChange={e=>setName(e.target.value)}
        onKeyDown={e=>{if(e.key==='Enter'&&!e.nativeEvent.isComposing){e.preventDefault();add();}}}/>
      <button className="secondary small" disabled={!name.trim()||!both} onClick={add}>{points.some(p=>p.label===name.trim())?'更新位置':'记住位置'}</button>
      {points.map(p=><span key={p.label}><button type="button" translate="no" aria-pressed={align&&Math.hypot(p.x-anchor.x,p.y-anchor.y)<1e-7} onClick={()=>{setDetail(true);setAlign(true);move(p);}}>{p.label}</button>
        <button type="button" aria-label={'移除取景点 '+p.label} onClick={()=>save(points.filter(v=>v!==p))}>×</button></span>)}
    </div>
    {!blind&&a?.frame&&b?.frame&&(left.id===current.id||right.id===current.id)&&
      <VersionDiff key={left.id+'@'+left.revision+':'+right.id+'@'+right.revision} options={options}
        other={left.id===current.id?right:left} base={left.id===current.id?a.frame:b.frame} from={left.id===current.id?b.frame:a.frame}/>}
    <small>{blind?'左右已随机排列，揭晓前隐藏版本名称。':'取景点仅在本次对比中保留。'}</small>
  </section>;
}
