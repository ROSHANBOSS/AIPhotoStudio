import React,{useEffect,useRef,useState} from 'react';
import {Snapshot,invoke,messageOf} from './model';
import {Modal} from './widgets';

type XY={x:number;y:number};
type Path={points:XY[];radius:number;strength:number;polarity:number;keep?:XY[][]};
type Found={key:string;path:Path};
type Item=Found&{first:number;last:number;strength:number;keep:XY[][];group?:string;previous?:Item};
type Input={token:string;image:string;width:number;height:number;paths:Found[]};
const initial=(f:Found):Item=>({...f,first:0,last:f.path.points.length-1,strength:f.path.strength,keep:f.path.keep??[]});

type Patch={x:number;y:number;w:number;h:number;image:string;high:string|null};
type Pixels={box:Patch;low:ImageData;high:ImageData;shape:string};
async function decodePatch(uri:string){
  const image=new Image();image.src=uri;await image.decode();
  const surface=document.createElement('canvas');surface.width=image.naturalWidth;surface.height=image.naturalHeight;
  const ctx=surface.getContext('2d',{willReadFrequently:true})!;ctx.drawImage(image,0,0);
  return ctx.getImageData(0,0,surface.width,surface.height);
}

export function StrandEditor({id,revision,close,onSaved}:{id:string;revision:number;close:()=>void;onSaved:(s:Snapshot)=>void}){
  const [input,setInput]=useState<Input|null>(null),[items,setItems]=useState<Item[]>([]),[active,setActive]=useState('');
  const [seed,setSeed]=useState<XY[]>([]),[zoom,setZoom]=useState(1),[center,setCenter]=useState<XY>({x:.5,y:.5});
  const [mode,setMode]=useState<'trace'|'protect'|'correct'>('trace');
  const [pan,setPan]=useState(false),[overlay,setOverlay]=useState(true),[before,setBefore]=useState(false);
  const [ready,setReady]=useState(''),[busy,setBusy]=useState('载入原片…'),[error,setError]=useState('');
  const [range,setRange]=useState<Pixels|null>(null),[exact,setExact]=useState<{data:ImageData;box:Patch;edit:string}|null>(null);
  const [moving,setMoving]=useState(false),surface=useRef<HTMLCanvasElement|null>(null);
  const [dirty,setDirty]=useState(false);
  const alive=useRef(true),gesture=useRef<{points:XY[];center:XY;pan:boolean;startX:number;startY:number}|null>(null);
  const selected=items.find(i=>i.key===active);
  const values=items.map(({key,first,last,strength,keep})=>({key,first,last,strength,keep}));
  const edit=JSON.stringify(values),index=items.findIndex(item=>item.key===active);
  const shape=JSON.stringify(values.map(it=>it.key===active?{...it,strength:-1}:it));
  useEffect(()=>{
    alive.current=true;let live=true,token='';
    const release=()=>token&&void invoke('strandClose',{id,token}).catch(()=>{});
    void invoke<Input>('strandInput',{id,revision}).then(data=>{
      token=data.token;if(!live){release();return;}
      setInput(data);setItems(data.paths.map(initial));setActive(data.paths.at(-1)?.key??'');setBusy('');
    }).catch(e=>{if(live){setError(messageOf(e));setBusy('');}});
    return ()=>{live=false;alive.current=false;release();};
  },[id,revision]);
  useEffect(()=>{
    if(!input||index<0){setRange(null);return;}
    let live=true;
    void invoke<Patch>('strandPreview',{id,revision,token:input.token,items:JSON.parse(edit),range:true,active:index}).then(async box=>{
      const [low,high]=await Promise.all([decodePatch(box.image),decodePatch(box.high!)]);
      if(live)setRange({box,low,high,shape});
    }).catch(e=>{if(live)setError(messageOf(e));});
    return ()=>{live=false;};
  },[input,shape,index,id,revision]);
  useEffect(()=>{
    if(!input)return;
    if(!items.length){setExact(null);setReady(edit);return;}
    if(moving)return;
    let live=true;
    const timer=window.setTimeout(()=>{
      void invoke<Patch>('strandPreview',{id,revision,token:input.token,items:JSON.parse(edit)}).then(async box=>{
        const data=await decodePatch(box.image);if(live)setExact({data,box,edit});
      }).catch(e=>{if(live)setError(messageOf(e));});
    },16);
    return ()=>{live=false;clearTimeout(timer);};
  },[input,edit,id,revision,moving]);
  const settled=!moving&&exact?.edit===edit?exact:null,liveRange=range?.shape===shape?range:null;
  const box=settled?.box??liveRange?.box;
  useEffect(()=>{
    if(!box||!surface.current||before)return;
    const raf=requestAnimationFrame(()=>{
      const canvas=surface.current;if(!canvas)return;
      if(canvas.width!==box.w)canvas.width=box.w;if(canvas.height!==box.h)canvas.height=box.h;
      const ctx=canvas.getContext('2d')!;
      if(settled){ctx.putImageData(settled.data,0,0);setReady(edit);}
      else if(liveRange&&selected){
        const t=selected.strength/100,a=liveRange.low,b=liveRange.high;
        if(t===0||t===1)ctx.putImageData(t===0?a:b,0,0);
        else{
          const mixed=ctx.createImageData(box.w,box.h);
          for(let i=0;i<mixed.data.length;i++)mixed.data[i]=Math.round(a.data[i]+t*(b.data[i]-a.data[i]));
          ctx.putImageData(mixed,0,0);
        }
      }
      // The canvas has already received these pixels. The next animation
      // boundary lets the interaction test distinguish input from presentation.
      canvas.dataset.paintedStrength=String(selected?.strength??0);canvas.dataset.paintedKind=settled?'exact':'range';
    });
    return ()=>cancelAnimationFrame(raf);
  },[box,liveRange,settled,selected,before,edit]);
  const iw=input?.width??1,ih=input?.height??1,vw=iw/zoom,vh=ih/zoom;
  const vx=Math.max(0,Math.min(iw-vw,center.x*iw-vw/2)),vy=Math.max(0,Math.min(ih-vh,center.y*ih-vh/2));
  function position(e:React.PointerEvent<SVGSVGElement>):XY{
    const rect=e.currentTarget.getBoundingClientRect();
    return {x:Math.max(0,Math.min(1,(vx+(e.clientX-rect.left)/rect.width*vw)/iw)),
      y:Math.max(0,Math.min(1,(vy+(e.clientY-rect.top)/rect.height*vh)/ih))};
  }
  function update(delta:Partial<Item>){
    setItems(old=>old.map(item=>item.key===active?{...item,...delta}:item));setDirty(true);setBefore(false);
  }
  const [proposals,setProposals]=useState<Found[]>([]),[excluded,setExcluded]=useState<string[]>([]);
  const nearby=proposals.filter(v=>!excluded.includes(v.key));
  const current=useRef('');
  current.current=edit+active;
  useEffect(()=>{setProposals([]);setExcluded([]);},[active,edit]);
  async function findAdjacent(){
    if(!input||!selected||busy)return;
    const expected=current.current;
    setBusy('检查相邻发丝…');setError('');setProposals([]);setExcluded([]);
    try{
      const found=await invoke<Found[]>('strandFind',{id,revision,token:input.token,items:values,adjacent:true,active:index});
      if(alive.current&&current.current===expected){
        setProposals(found);
        if(!found.length)setError('没有找到可独立跟踪的邻近发丝，请单独描画。');
        else setOverlay(true);
      }
    }catch(e){if(alive.current)setError(messageOf(e));}finally{if(alive.current)setBusy('');}
  }
  async function find(points:XY[],correct?:Item){
    if(!input||busy)return;
    setBusy('沿原片跟踪…');setError('');
    try{
      const line=await invoke<Found>('strandFind',{id,revision,token:input.token,seed:points,
        ...(correct?{correct:values.find(v=>v.key===correct.key)}:{})});
      if(alive.current){
        setItems(old=>correct?old.map(i=>i.key===correct.key?{...initial(line),group:correct.group,previous:correct}:i):[...old,initial(line)]);
        setActive(line.key);setDirty(true);setOverlay(true);setBefore(false);
      }
    }catch(e){if(alive.current)setError(messageOf(e));}
    finally{if(alive.current){setBusy('');setSeed([]);}}
  }
  async function apply(){
    if(!input||busy||!dirty||edit!==ready)return;
    setBusy('保存路径…');setError('');
    try{const next=await invoke<Snapshot>('strandSave',{id,revision,token:input.token,items:values});if(alive.current){onSaved(next);close();}}
    catch(e){if(alive.current){setError(messageOf(e));setBusy('');}}
  }
  const points=(xy:XY[])=>xy.map(p=>p.x*iw+','+p.y*ih).join(' ');
  return <Modal title="沿线修发" close={busy==='保存路径…'?()=>{}:close} className="portrait-spot-dialog">
    <p>点发丝附近放大，沿目标划一小段。核对两端，可收短待修范围。</p>
    {input&&<><div className="channel-tabs">
      <button type="button" disabled={zoom===1} onClick={()=>setZoom(v=>Math.max(1,v/2))}>缩小</button>
      <button type="button" disabled={zoom>=8} onClick={()=>setZoom(v=>Math.min(8,v*2))}>放大</button>
      <button type="button" aria-pressed={pan} onClick={()=>setPan(!pan)}>移动画面</button>
      {selected&&<><button type="button" aria-pressed={mode==='correct'&&!pan} onClick={()=>{setMode(mode==='correct'&&!pan?'trace':'correct');setPan(false);}}>沿线补描</button>
      <button type="button" aria-pressed={mode==='protect'&&!pan} onClick={()=>{setMode(mode==='protect'&&!pan?'trace':'protect');setPan(false);}}>保护邻发和背景</button></>}
      <button type="button" aria-pressed={overlay} onClick={()=>setOverlay(!overlay)}>显示路径</button>
      <button type="button" aria-pressed={before} onClick={()=>setBefore(!before)}>查看原片</button>
    </div>{mode==='correct'&&selected&&!pan&&<p>从已有路径接上，沿发丝拖过缺口，或重画走偏的一段。</p>}<svg aria-label="沿线修发画布" data-zoom={zoom} data-view-x={vx} data-view-y={vy}
      data-image-width={iw} data-image-height={ih} data-range-ready={liveRange?'true':'false'} data-preview-ready={!moving&&ready===edit?'true':'false'}
      style={{display:'block',width:'min(100%, '+(49*iw/ih)+'vh)',maxHeight:'49vh',aspectRatio:iw+'/'+ih,margin:'0 auto',touchAction:'none',cursor:pan?'grab':'crosshair',background:'#222'}}
      viewBox={[vx,vy,vw,vh].join(' ')} onPointerDown={e=>{
        if(busy||e.button!==0)return;const p=position(e);e.currentTarget.setPointerCapture(e.pointerId);
        gesture.current={points:[p],center:{x:(vx+vw/2)/iw,y:(vy+vh/2)/ih},pan:pan||e.altKey,startX:e.clientX,startY:e.clientY};setSeed([]);
      }} onPointerMove={e=>{
        const drag=gesture.current;if(!drag)return;
        if(drag.pan){const rect=e.currentTarget.getBoundingClientRect();setCenter({x:drag.center.x-(e.clientX-drag.startX)/rect.width/zoom,y:drag.center.y-(e.clientY-drag.startY)/rect.height/zoom});return;}
        const p=position(e),last=drag.points[drag.points.length-1];
        if(Math.hypot((last.x-p.x)*iw,(last.y-p.y)*ih)>.8&&drag.points.length<150){drag.points.push(p);setSeed([...drag.points]);}
      }} onPointerCancel={()=>{gesture.current=null;setSeed([]);}} onPointerUp={e=>{
        const drag=gesture.current;gesture.current=null;if(!drag||drag.pan)return;
        const p=position(e);drag.points.push(p);
        if(mode==='protect'&&selected){
          if(selected.keep.length<6)update({keep:[...selected.keep,drag.points]});else setError('每根发丝最多六笔保护。');
          setSeed([]);return;
        }
        const first=drag.points[0];
        if(Math.hypot((first.x-p.x)*iw,(first.y-p.y)*ih)<3){setCenter(p);setZoom(v=>Math.min(8,v*2));setSeed([]);return;}
        if(mode==='correct'&&selected)void find(drag.points,selected);
        else if(items.length<24)void find(drag.points);else setError('单张最多保存 24 根发丝。');
      }}>
      <defs><mask id="strand-photo-cut"><rect x={0} y={0} width={iw} height={ih} fill="white"/>
        {box&&!before&&<rect x={box.x} y={box.y} width={box.w} height={box.h} fill="black"/>}</mask></defs>
      <image href={input.image} x={0} y={0} width={iw} height={ih} mask={box&&!before?'url(#strand-photo-cut)':undefined}/>
      {box&&!before&&<foreignObject x={box.x} y={box.y} width={box.w} height={box.h} pointerEvents="none">
        <canvas ref={surface} width={box.w} height={box.h} style={{width:'100%',height:'100%',display:'block'}}/></foreignObject>}
      {overlay&&items.map(item=>{
        const pts=item.path.points.slice(item.first,item.last+1);const color=item.key===active?'#ffce52':'#89dcf7';
        return <g key={item.key} pointerEvents="none"><polyline points={points(pts)} fill="none" stroke={color} opacity=".23"
          strokeWidth={2*item.path.radius*Math.min(iw,ih)} strokeLinecap="round" strokeLinejoin="round"/>
          <polyline points={points(pts)} fill="none" stroke={color} strokeWidth="1" vectorEffect="non-scaling-stroke"/>
          {item.keep.map((stroke,k)=><polyline key={'keep'+k} points={points(stroke)} fill="none" stroke="#41dcca" opacity=".55"
            strokeWidth={2*item.path.radius*Math.min(iw,ih)} strokeLinecap="round" strokeLinejoin="round"/>)}
          {[pts[0],pts[pts.length-1]].map((a,n)=><circle key={n} cx={a.x*iw} cy={a.y*ih} r={Math.max(2,iw/270)/zoom} fill={color}/>)}</g>;
      })}
      {seed.length>1&&<polyline points={points(seed)} fill="none" stroke={mode==='protect'?'#41dcca':'#ffce52'} strokeWidth="2" vectorEffect="non-scaling-stroke"/>}
      {overlay&&nearby.map((v,i)=><g key={v.key} pointerEvents="none">
        <polyline points={points(v.path.points)} fill="none" stroke="#ffbc75" strokeWidth={Math.max(.8,iw/410/zoom)}/>
        <text x={v.path.points[0].x*iw} y={v.path.points[0].y*ih} fill="#ffe1ad" stroke="#211" paintOrder="stroke" fontSize={iw/27/zoom}>{i+1}</text></g>)}
    </svg></>}
    {selected&&<div className="channel-tabs">
      <button type="button" disabled={!!busy||items.length>=24} onClick={()=>void findAdjacent()}>查找同向邻发</button>
      {nearby.map((v,i)=><button type="button" key={v.key} onClick={()=>setExcluded(old=>[...old,v.key])}>排除第 {i+1} 根</button>)}
      {excluded.length>0&&<button type="button" onClick={()=>setExcluded(old=>old.slice(0,-1))}>撤回末次排除</button>}
      {nearby.length>0&&<button type="button" disabled={!!busy||items.length+nearby.length>24} onClick={()=>{
        const group=selected.group??selected.key;
        setItems([...items.map(v=>v.key===active?{...v,group}:v),...nearby.map(v=>({...initial(v),group}))]);
        setDirty(true);setProposals([]);setExcluded([]);setBefore(false);
      }}>加入 {nearby.length} 根</button>}
      {selected.group&&items.some(v=>v.group===selected.group&&v.strength!==selected.strength)&&
        <button type="button" disabled={!!busy} onClick={()=>{
          setItems(items.map(v=>v.group===selected.group?{...v,strength:selected.strength}:v));
          setDirty(true);setBefore(false);
        }}>同步本组强度</button>}</div>}
    {items.length>0&&<div className="channel-tabs" aria-label="已标记的发丝">{items.map((p,i)=><button key={p.key} type="button" aria-pressed={active===p.key} onClick={()=>setActive(p.key)}>发丝 {i+1}</button>)}</div>}
    {selected&&<><label>修发强度 {selected.strength}% <input aria-label="修发强度" type="range" min={0} max={100} value={selected.strength} onPointerDown={e=>{e.currentTarget.setPointerCapture(e.pointerId);setMoving(true);}} onPointerUp={()=>setMoving(false)} onPointerCancel={()=>setMoving(false)} onBlur={()=>setMoving(false)} onChange={e=>update({strength:Number(e.target.value)})}/></label>
      {selected.keep.length>0&&<button type="button" className="text-button" onClick={()=>update({keep:selected.keep.slice(0,-1)})}>撤去末笔保护</button>}
      {selected.previous&&<button type="button" className="text-button" disabled={!!busy} onClick={()=>{
        const previous=selected.previous!;update({...previous,previous:previous.previous,group:selected.group,keep:selected.keep,strength:selected.strength});setActive(previous.key);
      }}>撤回末笔补描</button>}
      <details><summary>调整两端</summary><label>起点 <input aria-label="发丝起点" type="range" min={0} max={selected.path.points.length-2} value={selected.first} onChange={e=>update({first:Math.min(selected.last-1,Number(e.target.value))})}/></label>
      <label>终点 <input aria-label="发丝终点" type="range" min={1} max={selected.path.points.length-1} value={selected.last} onChange={e=>update({last:Math.max(selected.first+1,Number(e.target.value))})}/></label></details>
      <button className="text-button" type="button" disabled={!!busy} onClick={()=>{const left=items.filter(p=>p.key!==active);setItems(left);setActive(left.at(-1)?.key??'');setDirty(true);}}>撤去这根</button></>}
    {busy&&<p role="status">{busy}</p>}{error&&<p className="field-error" role="alert">{error}</p>}
    <div className="dialog-actions"><button type="button" className="secondary" disabled={busy==='保存路径…'} onClick={close}>取消</button>
      <button type="button" className="primary" disabled={!dirty||!!busy||ready!==edit} onClick={()=>void apply()}>保存修发</button></div>
    </Modal>;
}
