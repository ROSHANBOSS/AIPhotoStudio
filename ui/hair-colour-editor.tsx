import React,{useEffect,useRef,useState} from 'react';
import {Snapshot,invoke,messageOf} from './model';
import {Modal} from './widgets';

type XY={x:number;y:number};
type Swatch=XY&{r:number;g:number;b:number};
type Kind='white'|'rootToTip'|'tipToRoot';
type StrokeKind=Kind|`${Kind}Taper`|`${Kind}Fiber`;
function mode(value:StrokeKind){return value.replace(/(Taper|Fiber)$/,'') as Kind;}
function strokeKind(value:Kind,taper:boolean,fibers:boolean):StrokeKind{return fibers?`${value}Fiber`:taper?`${value}Taper`:value;}
type Edit={kind:StrokeKind;root:Swatch;tip:Swatch;points:XY[];radius:number;strength:number};
type Input={token:string;image:string;width:number;height:number;hairColours:Edit[]};
type Patch={x:number;y:number;w:number;h:number;image:string};
const labels:Record<Kind,string>={white:'局部白发着色',rootToTip:'发尾向发根靠色',tipToRoot:'发根向发尾靠色'};
function colour(s:Swatch){return 'rgb('+[s.r,s.g,s.b].map(v=>Math.round(v*255)).join(',')+')';}

export function HairColourEditor({id,revision,close,onSaved}:{id:string;revision:number;close:()=>void;onSaved:(s:Snapshot)=>void}){
  const [input,setInput]=useState<Input|null>(null),[edits,setEdits]=useState<Edit[]>([]),[active,setActive]=useState(-1);
  const [kind,setKind]=useState<Kind>('white'),[action,setAction]=useState<'zoom'|'root'|'tip'|'paint'>('root');
  const [root,setRoot]=useState<Swatch|null>(null),[tip,setTip]=useState<Swatch|null>(null);
  const [taper,setTaper]=useState(false),[fibers,setFibers]=useState(false);
  const [strength,setStrength]=useState(70),[radius,setRadius]=useState(1);
  const [zoom,setZoom]=useState(1),[center,setCenter]=useState<XY>({x:.5,y:.5});
  const [before,setBefore]=useState(false),[marks,setMarks]=useState(false),[draft,setDraft]=useState<XY[]>([]);
  const [busy,setBusy]=useState(false),[error,setError]=useState(''),[dirty,setDirty]=useState(false);
  const [preview,setPreview]=useState<{key:string;box:Patch}|null>(null);
  const stroke=useRef<XY[]|null>(null),alive=useRef(true);
  const key=JSON.stringify(edits),ready=!edits.length||preview?.key===key;
  const iw=input?.width??1,ih=input?.height??1,vw=iw/zoom,vh=ih/zoom;
  const vx=Math.max(0,Math.min(iw-vw,center.x*iw-vw/2)),vy=Math.max(0,Math.min(ih-vh,center.y*ih-vh/2));
  const line=(pts:XY[])=>pts.map(p=>p.x*iw+','+p.y*ih).join(' ');
  const choose=(e:Edit,i:number)=>{
    setKind(mode(e.kind));setTaper(e.kind.endsWith('Taper')||e.kind.endsWith('Fiber'));setFibers(e.kind.endsWith('Fiber'));setRoot(e.root);setTip(e.tip);setStrength(e.strength);setRadius(e.radius*100);setActive(i);setAction('paint');
  };
  useEffect(()=>{
    let live=true,token='';alive.current=true;
    const release=()=>token&&void invoke('strandClose',{id,token}).catch(()=>{});
    void invoke<Input>('strandInput',{id,revision}).then(data=>{
      token=data.token;if(!live){release();return;}setInput(data);setEdits(data.hairColours);
      if(data.hairColours.length)choose(data.hairColours[data.hairColours.length-1],data.hairColours.length-1);
    }).catch(e=>{if(live)setError(messageOf(e));});
    return ()=>{live=false;alive.current=false;release();};
  },[id,revision]);
  useEffect(()=>{
    if(!input||!edits.length){setPreview(null);return;}
    let live=true;
    const timer=window.setTimeout(()=>{void invoke<Patch>('hairColourPreview',{id,revision,token:input.token,items:JSON.parse(key)}).then(async box=>{
      const img=new Image();img.src=box.image;await img.decode();if(live)setPreview({key,box});
    }).catch(e=>{if(live)setError(messageOf(e));});},24);
    return ()=>{live=false;clearTimeout(timer);};
  },[input,key,id,revision]);
  function position(e:React.PointerEvent<SVGSVGElement>){
    const box=e.currentTarget.getBoundingClientRect();
    return {x:Math.min(1,Math.max(0,(vx+(e.clientX-box.left)/box.width*vw)/iw)),y:Math.min(1,Math.max(0,(vy+(e.clientY-box.top)/box.height*vh)/ih))};
  }
  function adjust(change:Partial<Edit>){
    if(active>=0){setEdits(items=>items.map((e,i)=>i===active?{...e,...change}:e));setDirty(true);setBefore(false);}
  }
  const [variants,setVariants]=useState<{base:string;pos:number;data:{item:Edit;patch:Patch;reference:Swatch}[]}|null>(null);
  const [refs,setRefs]=useState<Swatch[]>([]);
  const reference=kind==='tipToRoot'?tip:root;
  const currentSet=variants&&variants.base===key&&variants.pos===active?variants.data:null;
  async function compare(){
    if(!input||busy||active<0||refs.length<2)return;
    setBusy(true);setError('');setVariants(null);
    try{
      const data=[];
      for(const reference of refs){
        if(!alive.current)return;
        const old=edits[active];
        const item=mode(old.kind)==='tipToRoot'?{...old,tip:reference}:{...old,root:reference};
        const items=edits.map((v,i)=>i===active?item:v);
        const patch=await invoke<Patch>('hairColourPreview',{id,revision,token:input.token,items});
        data.push({item,patch,reference});
      }
      if(alive.current)setVariants({base:key,pos:active,data});
    }catch(e){if(alive.current)setError(messageOf(e));}finally{if(alive.current)setBusy(false);}
  }
  async function finish(points:XY[]){
    if(!input)return;setBusy(true);setError('');
    try{
      const sample=(p:XY)=>invoke<Swatch>('hairColourSample',{id,revision,token:input.token,...p});
      if(action==='zoom'){setCenter(points[0]);setZoom(z=>Math.min(8,z*2));}
      if(action==='root'||action==='tip'){
        const s=await sample(points[0]);if(!alive.current)return;
        if(action==='root'){setRoot(s);adjust({root:s});setAction(kind==='white'||tip?'paint':'tip');}
        else{setTip(s);adjust({tip:s});setAction(root?'paint':'root');}
      }
      if(action==='paint'&&root&&(kind==='white'||tip)&&edits.length<24){
        const target=kind==='white'?await sample(points[0]):tip!;
        if(!alive.current)return;
        const e={kind:strokeKind(kind,taper,fibers),root,tip:target,points,radius:radius/100,strength};setTip(target);setActive(edits.length);
        setEdits(items=>[...items,e]);setDirty(true);setBefore(false);
      }
    }catch(e){if(alive.current)setError(messageOf(e));}
    finally{if(alive.current){setBusy(false);setDraft([]);}}
  }
  const switchMode=(k:Kind)=>{setKind(k);setActive(-1);setAction('root');setRoot(null);setTip(null);};
  const save=async()=>{
    if(!input||busy||!ready||!dirty)return;setBusy(true);
    try{const s=await invoke<Snapshot>('hairColourSave',{id,revision,token:input.token,items:edits});if(alive.current){onSaved(s);close();}}
    catch(e){if(alive.current){setError(messageOf(e));setBusy(false);}}
  };
  const canPaint=!!root&&(kind==='white'||!!tip)&&edits.length<24;
  return <Modal title="局部发色" close={busy?()=>{}:close} className="portrait-spot-dialog">
    <div className="channel-tabs">{(Object.keys(labels) as Kind[]).map(k=><button key={k} type="button" aria-pressed={kind===k} onClick={()=>switchMode(k)}>{labels[k]}</button>)}</div>
    <p>{kind==='white'?'先点同一人物相邻的有色头发，再沿要着色的白发拖动。':'先在同一人物上分别点发根和发尾，再沿要调整的一端拖动。'}</p>
    {input&&<><div className="channel-tabs">
      <button type="button" aria-pressed={action==='zoom'} onClick={()=>setAction('zoom')}>定位放大</button>
      <button type="button" disabled={zoom<=1} onClick={()=>setZoom(z=>Math.max(1,z/2))}>缩小</button>
      <button type="button" aria-pressed={action==='root'} onClick={()=>setAction('root')}>{kind==='white'?'取同人参考发色':'点选发根'}</button>
      {root&&<i title={kind==='white'?'参考发色':'发根色'} style={{display:'inline-block',background:colour(root),width:16,height:16,border:'1px solid currentColor'}}/>}
      {kind!=='white'&&<button type="button" aria-pressed={action==='tip'} onClick={()=>setAction('tip')}>点选发尾</button>}
      {tip&&kind!=='white'&&<i title="发尾色" style={{display:'inline-block',background:colour(tip),width:16,height:16,border:'1px solid currentColor'}}/>}
      <button type="button" aria-pressed={action==='paint'} disabled={!canPaint} onClick={()=>setAction('paint')}>涂修发区</button>
      <button type="button" aria-pressed={before} onClick={()=>setBefore(!before)}>查看原片</button>
      <button type="button" aria-pressed={marks} onClick={()=>setMarks(!marks)}>显示笔迹</button>
    </div>
    <div className="channel-tabs">
      <button type="button" disabled={!reference||busy||refs.length>=3||refs.some(r=>reference?.x===r.x&&reference.y===r.y)}
        onClick={()=>{if(reference){setRefs([...refs,reference]);setVariants(null);}}}>记下参考色 {refs.length}/3</button>
      {refs.map((r,i)=><button type="button" key={i} aria-label={'移除参考色 '+(i+1)} disabled={busy} onClick={()=>{setRefs(refs.filter(v=>v!==r));setVariants(null);}}>
        <i style={{display:'inline-block',background:colour(r),width:16,height:14}}/> ×</button>)}
      <button type="button" disabled={!ready||busy||active<0||refs.length<2} onClick={()=>void compare()}>并排试色</button>
    </div>
    {currentSet&&<div className="hair-variants">{currentSet.map(({patch,item,reference},i)=>{
      const line=item.points;
      const minx=Math.min(...line.map(p=>p.x))*iw,maxx=Math.max(...line.map(p=>p.x))*iw;
      const miny=Math.min(...line.map(p=>p.y))*ih,maxy=Math.max(...line.map(p=>p.y))*ih;
      const w=Math.max(32,maxx-minx,maxy-miny)+4*item.radius*Math.min(iw,ih);
      return <button key={i} type="button" disabled={busy} onClick={()=>{adjust(item);choose(item,active);setVariants(null);}}>
      <svg viewBox={[(minx+maxx-w)/2,(miny+maxy-w)/2,w,w].join(' ')}><image href={input.image} width={iw} height={ih}/>
        <image href={patch.image} x={patch.x} y={patch.y} width={patch.w} height={patch.h}/></svg>
        <i style={{display:'inline-block',background:colour(reference),width:16,height:12}}/> 采用 {i+1}</button>;
    })}</div>}
    <svg aria-label="局部发色画布" data-zoom={zoom} data-image-width={iw} data-image-height={ih} data-view-x={vx} data-view-y={vy} data-preview-ready={ready} data-edit-count={edits.length}
      viewBox={[vx,vy,vw,vh].join(' ')} style={{display:'block',width:'min(100%, '+(43*iw/ih)+'vh)',maxHeight:'43vh',aspectRatio:iw+'/'+ih,margin:'0 auto',touchAction:'none',cursor:'crosshair'}}
      onPointerDown={e=>{if(busy||e.button!==0||action==='paint'&&!canPaint)return;e.currentTarget.setPointerCapture(e.pointerId);stroke.current=[position(e)];}}
      onPointerMove={e=>{const s=stroke.current;if(!s||action!=='paint')return;const p=position(e),q=s[s.length-1];
        if(Math.hypot((p.x-q.x)*iw,(p.y-q.y)*ih)<.5)return;
        if(s.length>=160)stroke.current=s.filter((_,i)=>i%2===0);stroke.current!.push(p);setDraft([...stroke.current!]);}}
      onPointerCancel={()=>{stroke.current=null;setDraft([]);}}
      onPointerUp={e=>{const s=stroke.current;if(!s)return;stroke.current=null;
        if(action==='paint'&&s.length<160)s.push(position(e));void finish(s);}}>
      <image href={input.image} width={iw} height={ih}/>
      {!before&&preview&&edits.length>0&&<image href={preview.box.image} x={preview.box.x} y={preview.box.y} width={preview.box.w} height={preview.box.h}/>}
      {!before&&marks&&edits.map((it,i)=><polyline key={i} fill="none" points={line(it.points)} stroke={i===active?'#7ef3bd':'#fff'} strokeWidth={Math.max(.8,iw/360/zoom)} />)}
      {draft.length>0&&<polyline fill="none" points={line(draft)} stroke="#7ef3bd" strokeWidth={Math.max(.8,iw/360/zoom)}/>}
    </svg>
    <div className="channel-tabs"><label>发色强度 <input aria-label="发色强度" type="range" min="0" max="100" value={strength} onChange={e=>{const n=+e.target.value;setStrength(n);adjust({strength:n});}}/> {strength}</label>
    <label><input type="checkbox" checked={taper} onChange={e=>{setTaper(e.target.checked);if(!e.target.checked)setFibers(false);adjust({kind:strokeKind(kind,e.target.checked,e.target.checked&&fibers)});}}/>沿发束渐隐</label>
    <label><input type="checkbox" checked={fibers} onChange={e=>{const on=e.target.checked;setFibers(on);if(on)setTaper(true);adjust({kind:strokeKind(kind,on||taper,on)});}}/>按原发色选染</label>
    {fibers&&<small>自动渐隐两端，减少邻近发束和高光染色。沿发束画长一些，收笔处留出余量。</small>}
    <label>着色笔半径 <input aria-label="着色笔半径" type="range" min=".05" max="10" step=".05" value={radius} onChange={e=>{const n=+e.target.value;setRadius(n);adjust({radius:n/100});}}/> {radius.toFixed(2)}%</label></div>
    {edits.length>0&&<div className="channel-tabs">{edits.map((e,i)=><button key={i} type="button" aria-pressed={active===i} onClick={()=>choose(e,i)}>{labels[mode(e.kind)]} {i+1}</button>)}
      <button type="button" disabled={active<0} onClick={()=>{setEdits(v=>v.filter((_,i)=>i!==active));setActive(-1);setDirty(true);}}>移除选中笔迹</button></div>}
    </>}
    {error&&<p role="alert">{error}</p>}
    <button className="primary" type="button" disabled={!input||!dirty||!ready||busy} onClick={save}>应用局部发色</button>
  </Modal>;
}
