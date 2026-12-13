import React,{useEffect,useLayoutEffect,useRef,useState} from 'react';
import {BodyPerson,Preview,Snapshot,invoke,messageOf} from './model';
import {Modal} from './widgets';

type Dot={x:number;y:number;radius:number;closeToLip?:boolean};
type Circle=[number,number,number,number];
type Search={token:string;image:string;points:Dot[];keep:Dot[];width:number;height:number;box:BodyPerson['box']};
type StrengthRange={low:HTMLImageElement;high:HTMLImageElement;deep:boolean};
async function decodeFrame(src:string){
  const image=new Image();image.src=src;await image.decode();return image;
}
function StrengthPreview({range,strength,style}:{range:StrengthRange;strength:number;style:React.CSSProperties}){
  const node=useRef<HTMLCanvasElement>(null);
  useLayoutEffect(()=>{
    const canvas=node.current,context=canvas?.getContext('2d');
    if(!canvas||!context)return;
    context.clearRect(0,0,canvas.width,canvas.height);
    context.globalAlpha=1-strength/100;context.drawImage(range.low,0,0);
    context.globalCompositeOperation='lighter';
    context.globalAlpha=strength/100;context.drawImage(range.high,0,0);
    context.globalCompositeOperation='source-over';context.globalAlpha=1;
    canvas.dataset.dragStrength=String(strength);
  },[range,strength]);
  return <canvas ref={node} aria-hidden="true" width={range.low.naturalWidth} height={range.low.naturalHeight}
    style={{...style,position:'absolute',pointerEvents:'none'}}/>;
}

// Explicit, in-memory reference. It contains no pixel data or identity match.
// Project offsets in the eye-line basis and reject incompatible poses.
type Basis={id:string;faceIndex:number;origin:[number,number];u:number;v:number;width:number;height:number;
  span:number;tilt:number;yaw:number;pitch:number;relative:number};
type KeepGuide={basis:Basis;points:Dot[]};
let guide:KeepGuide|undefined;
export function referenceBasis(id:string,faceIndex:number,person:BodyPerson|undefined,width:number,height:number):Basis|undefined{
  if(!person||person.croppedCheek||person.croppedForehead)return;
  const [a,b]=person.imagePupils||[];
  if(!a?.length||!b?.length)return;
  const box=person.box,u=(b[0]-a[0])*width,v=(b[1]-a[1])*height,span=Math.hypot(u,v);
  const x=(a[0]+b[0])*.5,y=(a[1]+b[1])*.5;
  if(span<35||u<=0||box.w*width<span||box.h<=0)return;
  return {id,faceIndex,origin:[x,y],u,v,width,height,span,tilt:Math.atan2(v,u),
    yaw:(x-box.x)/box.w,pitch:(y-box.y)/box.h,relative:span/(box.w*width)};
}
export function projectMarks(previous:KeepGuide,now:Basis,box:BodyPerson['box']){
  const a=previous.basis,b=now;
  if(Math.abs(a.tilt-b.tilt)>.19||Math.abs(a.yaw-b.yaw)>.055||Math.abs(a.pitch-b.pitch)>.065||
      Math.abs(a.relative-b.relative)>.075||Math.abs(b.yaw-.5)>.125)return [];
  return previous.points.flatMap(p=>{
    const dx=(p.x-a.origin[0])*a.width,dy=(p.y-a.origin[1])*a.height;
    const i=(dx*a.u+dy*a.v)/(a.span*a.span),j=(dy*a.u-dx*a.v)/(a.span*a.span);
    const x=b.origin[0]+(i*b.u-j*b.v)/b.width,y=b.origin[1]+(j*b.u+i*b.v)/b.height;
    const radius=p.radius*Math.min(a.width,a.height)*b.span/a.span/Math.min(b.width,b.height);
    const norm=radius*Math.min(b.width,b.height)/Math.min(box.w*b.width,box.h*b.height);
    if(!(x>box.x&&x<box.x+box.w&&y>box.y&&y<box.y+box.h&&norm>0&&norm<=.05))return [];
    return [{x,y,radius}];
  });
}
export function PortraitSpotDialog({person,id,revision,faceIndex,close,onSaved,initialKeep=false}:{
  initialKeep?:boolean;
  person?:BodyPerson;
  id:string;revision:number;faceIndex:number;close:()=>void;onSaved:(state:Snapshot)=>void;
}){
  const [search,setSearch]=useState<Search|null>(null),[selected,setSelected]=useState<number[]>([]);
  const [highlight,setHighlight]=useState<number|null>(null);
  const [preview,setPreview]=useState<{before:string;after:string;strength:number;deep:boolean}|null>(null),[showBefore,setBefore]=useState(false);
  const [busy,setBusy]=useState('正在查找…'),[error,setError]=useState('');
  const [region,setRegion]=useState('all');
  const [circle,setCircle]=useState<Circle|null>(null),[rubber,setRubber]=useState<Circle|null>(null);
  const anchor=useRef<[number,number]|null>(null);
  const [tool,setTool]=useState<'pick'|'circle'|'keep'|'manual'>(initialKeep?'keep':'pick');
  const [keep,setKeep]=useState<Dot[]>([]),[manual,setManual]=useState<Dot[]>([]);
  const [strength,setStrength]=useState(100),[deep,setDeep]=useState(false),[brush,setBrush]=useState(2);
  const [edgeBlend,setEdgeBlend]=useState(false);
  const [preserveDetail,setPreserveDetail]=useState(false);
  const [needsPreview,setNeedsPreview]=useState(false);
  const [moving,setMoving]=useState(false),[range,setRange]=useState<StrengthRange|null>(null);
  const alive=useRef(true);
  useEffect(()=>{
    alive.current=true;let current=true,token='';
    const discard=()=>{if(token)void invoke('portraitSpotCancel',{id,token}).catch(()=>{});};
    setBusy('正在查找…');setSearch(null);setSelected([]);setHighlight(null);setError('');setPreview(null);setManual([]);setKeep([]);setEdgeBlend(false);setPreserveDetail(false);
    void invoke<Search>('portraitSpotFind',{id,revision,faceIndex,region,circle}).then(result=>{
      token=result.token;if(current)setSearch(result);else discard();
    })
      .catch(e=>{if(current)setError(messageOf(e));}).finally(()=>{if(current)setBusy('');});
    return ()=>{current=false;alive.current=false;discard();};
  },[id,revision,faceIndex,region,circle]);
  const count=selected.length+manual.length+keep.length;
  const [reference,setReference]=useState(guide),[proposals,suggest]=useState<Dot[]>([]),[hint,setHint]=useState('');
  const basis=search&&referenceBasis(id,faceIndex,person,search.width,search.height);
  function recallKeep(){
    if(!basis||!reference||!search||!person)return;
    const spots=projectMarks(reference,basis,person.box).filter(p=>![...(search.keep||[]),...keep].some(q=>
      Math.hypot((p.x-q.x)*search.width,(p.y-q.y)*search.height)<Math.max(p.radius,q.radius)*Math.min(search.width,search.height)));
    suggest(spots);setTool('pick');
    setHint(spots.length?'蓝圈仅为参考。请核对人物和位置，逐点加入。':'角度或比例差异过大，或该点已经保留。请手动点选。');
  }
  useEffect(()=>{suggest([]);setHint('');},[search]);
  const request=()=>({id,revision,faceIndex,token:search?.token,selected,strength,deep,edgeBlend:deep&&edgeBlend,preserveDetail:deep&&edgeBlend&&preserveDetail,manual,keep});
  const updating=!!preview&&needsPreview;
  const reviewing=!!preview;
  useEffect(()=>{
    setRange(null);
    if(!reviewing||!search)return;
    let current=true;
    async function endpoint(value:number){
      const source=preview?.strength===value&&preview.deep===deep?preview.after:
        (await invoke<Preview>('portraitSpotPreview',{...request(),strength:value,displayOnly:true})).image;
      return decodeFrame(source);
    }
    void Promise.all([endpoint(0),endpoint(100)]).then(([low,high])=>{
      if(current)setRange({low,high,deep});
    }).catch(()=>{}); // Exact native rendering also serves machines without a decoded endpoint.
    return ()=>{current=false;};
  },[reviewing,deep,search,selected,manual,keep,id,revision]);
  useEffect(()=>{
    if(!preview||!updating||(moving&&range?.deep===deep))return;
    let current=true;
    const timer=window.setTimeout(()=>{
      void invoke<Preview>('portraitSpotPreview',request()).then(result=>{
        if(current&&alive.current){setPreview({...preview,after:result.image,strength,deep});setBefore(false);setNeedsPreview(false);}
      }).catch(e=>{if(current&&alive.current){setError(messageOf(e));setPreview(null);}});
    },16);
    return ()=>{current=false;window.clearTimeout(timer);};
  },[preview,strength,deep,needsPreview,moving,range]);
  const [byClass,setClass]=useState<string[]>([]),[back,setBack]=useState<number[][]>([]);
  useEffect(()=>{
    let live=true;setClass([]);setBack([]);
    if(!search?.points.length)return;
    const image=new Image();image.src=search.image;
    void image.decode().then(()=>{
      if(!live)return;
      const c=document.createElement('canvas'),w=c.width=image.naturalWidth,h=c.height=image.naturalHeight;
      const ctx=c.getContext('2d',{willReadFrequently:true})!;ctx.drawImage(image,0,0);
      setClass(search.points.map(p=>{
        if(p.closeToLip)return '贴唇';
        const k=Math.max(1,p.radius*Math.min(w,h)),r=Math.ceil(k*2.4),n=2*r+1;
        const data=ctx.getImageData(Math.round(w*p.x)-r,Math.round(h*p.y)-r,n,n).data;
        let core=0,cn=0,ring=0,rn=0,red=0,skin=0;
        const around=Array(8).fill(0),number=Array(8).fill(0);
        for(let y=-r;y<=r;y++)for(let x=-r;x<=r;x++){
          const dist=Math.hypot(x,y)/k,i=4*((y+r)*n+x+r);
          if(data[i+3]<230)continue;
          const lum=.2126*data[i]+.7152*data[i+1]+.0722*data[i+2],a=data[i]-data[i+1];
          if(dist<.8){core+=lum;cn++;red+=a;}
          else if(dist>=1.25&&dist<=2.4){
            ring+=lum;rn++;skin+=a;
            const t=Math.round(Math.atan2(y,x)*4/Math.PI+8)%8;around[t]+=lum;number[t]++;
          }
        }
        if(!cn||rn<6)return '待辨认';
        const diff=ring/rn-core/cn;
        const gaps=around.map((v,i)=>number[i]?ring/rn-v/number[i]:0);
        if(gaps.slice(0,4).some((v,i)=>Math.min(v,gaps[i+4])>Math.max(5,diff*.27)))return '线状暗纹';
        if(red/cn-skin/rn>6)return '偏红点';
        if(Math.max(...gaps)-Math.min(...gaps)>Math.max(16,diff))return '阴影边缘';
        return diff>23?'深色点或痣':'浅色差';
      }));
    }).catch(()=>{if(live)setClass([]);});
    return ()=>{live=false;};
  },[search]);
  function selection(next:number[]){
    if(next.join(',')===selected.join(','))return;
    setBack(old=>[...old.slice(-24),selected]);setSelected(next);setTool('pick');
  }
  function toggle(i:number){
    if(busy||preview)return;
    selection(selected.includes(i)?selected.filter(k=>k!==i):[...selected,i].sort((a,b)=>a-b));
  }
  async function review(){
    if(!search||!count||busy)return;
    setBusy('正在预览…');setError('');
    try{
      const args=request();
      const [after,before]=await Promise.all([invoke<Preview>('portraitSpotPreview',args),invoke<Preview>('portraitSpotPreview',{...args,before:true})]);
      if(alive.current){setPreview({after:after.image,before:before.image,strength,deep});setBefore(false);setNeedsPreview(false);}
    }catch(e){if(alive.current)setError(messageOf(e));}finally{if(alive.current)setBusy('');}
  }
  async function apply(){
    if(!search||!preview||busy||updating)return;
    setBusy('正在保存…');
    try{
      const next=await invoke<Snapshot>('portraitSpotSave',request());
      if(alive.current){onSaved(next);close();}
    }catch(e){if(alive.current){setError(messageOf(e));setBusy('');}}
  }
  const b=search?.box;
  const focus=region==='circle'&&circle&&tool!=='circle'?{x:circle[0],y:circle[1],w:circle[2],h:circle[3]}:b;
  const x=focus?Math.max(0,focus.x-.14*focus.w):0,y=focus?Math.max(0,focus.y-.09*focus.h):0;
  const w=focus?Math.min(1,focus.x+1.14*focus.w)-x:1,h=focus?Math.min(1,focus.y+1.09*focus.h)-y:1;
  const aspect=search?w*search.width/(h*search.height):1;
  function coord(e:React.PointerEvent<HTMLDivElement>):[number,number]{
    const r=e.currentTarget.getBoundingClientRect(),unit=(n:number)=>Math.min(1,Math.max(0,n));
    return [x+w*unit((e.clientX-r.left)/r.width),y+h*unit((e.clientY-r.top)/r.height)];
  }
  function ellipse(a:[number,number],b:[number,number]):Circle{
    return [Math.min(a[0],b[0]),Math.min(a[1],b[1]),Math.abs(a[0]-b[0]),Math.abs(a[1]-b[1])];
  }
  function down(e:React.PointerEvent<HTMLDivElement>){
    if(!search||busy||preview||tool==='pick'||e.button!==0)return;
    const [px,py]=coord(e);
    if(tool==='circle'){e.currentTarget.setPointerCapture(e.pointerId);anchor.current=[px,py];setRubber(null);return;}
    const radius=.01*brush*Math.min(search.box.w*search.width,search.box.h*search.height)/Math.min(search.width,search.height);
    const set=tool==='keep'?setKeep:setManual;
    set(list=>[...list,{x:px,y:py,radius}]);setError('');
  }
  function up(e:React.PointerEvent<HTMLDivElement>){
    if(!anchor.current||!search)return;
    const box=ellipse(anchor.current,coord(e));anchor.current=null;setRubber(null);
    if(Math.min(box[2]*search.width,box[3]*search.height)<8){setError('请拖出至少 8 像素宽高的范围。');return;}
    if(region!=='circle')setStrength(55);
    setTool('pick');setRegion('circle');setCircle(box);
  }
  const blending=preview&&updating&&!showBefore&&range?.deep===deep?range:null;
  const photoStyle={width:100/w+'%',height:100/h+'%',left:-100*x/w+'%',top:-100*y/h+'%'};
  const outline=rubber||(tool!=='circle'&&circle);
  function mark(p:Dot,key:string,color:string){
    if(!search)return null;
    const d=2*p.radius*Math.min(search.width,search.height);
    return <span key={key} style={{position:'absolute',pointerEvents:'none',boxSizing:'border-box',border:'2px solid '+color,borderRadius:'50%',
      transform:'translate(-50%,-50%)',left:100*(p.x-x)/w+'%',top:100*(p.y-y)/h+'%',width:100*d/(search.width*w)+'%',height:100*d/(search.height*h)+'%'}}/>;
  }
  return <Modal title={'人脸 '+(faceIndex+1)+' · 查找小瑕疵'} close={busy==='正在保存…'?()=>{}:close} className="portrait-spot-dialog">
    {!preview&&<div role="group" aria-label="查找范围" className="channel-tabs">
      {[['all','全脸'],['left','画面左颊'],['nose','鼻梁'],['right','画面右颊']].map(([key,label])=>
        <button type="button" key={key} disabled={!!busy||count>0} aria-pressed={region===key}
          className={region===key?'active':''} onClick={()=>{setTool('pick');setCircle(null);setRegion(key);}}>{label}</button>)}
      <button type="button" disabled={!!busy||count>0} aria-pressed={tool==='circle'||region==='circle'} onClick={()=>{setError('');setTool(tool==='circle'?'pick':'circle');}}>圈选查斑</button>
    </div>}
    {search&&<><div className="portrait-spot-image" onPointerDown={down} onPointerUp={up}
      onPointerCancel={()=>{anchor.current=null;setRubber(null);}} onPointerMove={e=>{if(anchor.current)setRubber(ellipse(anchor.current,coord(e)));}}
      style={{touchAction:tool==='pick'?'auto':'none',cursor:tool==='pick'?'default':'crosshair',aspectRatio:String(aspect),width:'min(100%, '+(44*aspect)+'vh)'}}>
      <img draggable={false} data-rendered-strength={preview&&!showBefore?preview.strength:undefined} alt={preview?(showBefore?'已保存的效果':'所选点修效果'):'原片肤质与候选点'}
        src={preview?(showBefore?preview.before:preview.after):search.image}
        style={{...photoStyle,visibility:blending?'hidden':'visible'}}/>
      {blending&&<StrengthPreview range={blending} strength={strength} style={photoStyle}/>}
      {!preview&&outline&&<span style={{position:'absolute',pointerEvents:'none',boxSizing:'border-box',border:'2px dashed #55e6da',borderRadius:'50%',
        left:100*(outline[0]-x)/w+'%',top:100*(outline[1]-y)/h+'%',width:100*outline[2]/w+'%',height:100*outline[3]/h+'%'}}/>}
      {!preview&&[...(search.keep||[]),...keep].map((p,i)=>mark(p,'k'+i,'#60e9ac'))}
      {!preview&&proposals.map((p,i)=>mark(p,'ref'+i,'#69ceff'))}
      {!preview&&manual.map((p,i)=>mark(p,'m'+i,'#ff9b65'))}
      {!preview&&tool==='pick'&&search.points.map((p,i)=><button type="button" className="portrait-spot-dot" key={i}
        style={{left:100*(p.x-x)/w+'%',top:100*(p.y-y)/h+'%'}} data-highlighted={highlight===i} aria-pressed={selected.includes(i)} disabled={!!busy}
        aria-label={'候选点 '+(i+1)} onClick={()=>toggle(i)}><span>{i+1}</span></button>)}
    </div>
    {!preview&&tool==='circle'&&<p className="dialog-note">在原图上拖出椭圆，松开后放大并查找圈内斑点。</p>}
    {!preview&&(region==='circle'||region==='all')&&tool!=='circle'&&<><div className="channel-tabs">
      <button type="button" disabled={!!busy} aria-pressed={tool==='pick'} onClick={()=>setTool('pick')}>核对编号</button>
      <button type="button" disabled={!!busy||!search.points.length} onClick={()=>{selection(selected.length===search.points.length?[]:search.points.map((_,i)=>i));}}>{selected.length&&selected.length===search.points.length?'取消全选':region==='circle'?'全选圈内候选':'全选当前候选'}</button>
      <button type="button" disabled={!!busy} aria-pressed={tool==='keep'} onClick={()=>setTool(tool==='keep'?'pick':'keep')}>点选保留痣或雀斑</button>
      {region==='circle'&&<button type="button" disabled={!!busy} aria-pressed={tool==='manual'} onClick={()=>{setTool(tool==='manual'?'pick':'manual');setDeep(true);}}>手动点深斑</button>}
    </div>{(tool==='keep'||tool==='manual')&&<label className="spot-size">笔圈大小 <input type="range" aria-label="笔圈大小" min="1" max="5" value={brush} onChange={e=>setBrush(+e.target.value)}/>{brush}%</label>}
    {region==='all'&&<details className="spot-reference">
      <summary>跨图参考保留点</summary>
      <p>仅本次打开期间保留位置。请自行选择同一人物，不会识别身份。双眼不全或侧转过大时请手工点选。</p>
      <div className="portrait-actions">
        <button type="button" disabled={!!busy||!basis||!((search.keep||[]).length+keep.length)} onClick={()=>{
          if(!basis)return;
          guide={basis,points:[...(search.keep||[]),...keep].slice(0,96)};setReference(guide);suggest([]);setHint('已记住 '+guide.points.length+' 处，未修改照片。');
        }}>记住保留点</button>
        <button type="button" disabled={!!busy||!basis||!reference||reference.basis.id===id} onClick={recallKeep}>预览参考点</button>
        {reference&&<button type="button" onClick={()=>{guide=undefined;setReference(undefined);suggest([]);setHint('');}}>清除参考</button>}
      </div>
      {hint&&<p role="status">{hint}</p>}
      {proposals.map((p,i)=><div key={p.x+'/'+p.y} className="portrait-actions">
        <span>横 {Math.round(p.x*100)}% · 纵 {Math.round(p.y*100)}%</span>
        <button type="button" disabled={!!busy||(search.keep||[]).length+keep.length>=96} onClick={()=>{
          setKeep(old=>[...old,p]);suggest(old=>old.filter(point=>point!==p));
        }}>加入保留点 {i+1}</button>
        <button type="button" onClick={()=>suggest(old=>old.filter(point=>point!==p))}>跳过 {i+1}</button></div>)}
    </details>}
    {keep.length>0&&<button type="button" onClick={()=>setKeep(a=>a.slice(0,-1))}>撤回最后一个保留点</button>}
    {manual.length>0&&<button type="button" onClick={()=>setManual(a=>a.slice(0,-1))}>撤回最后一个深斑点</button>}</>}
    {!preview&&selected.some(i=>search.points[i]?.closeToLip)&&<p className="dialog-note">所选贴唇斑使用按斑缘收紧的深斑笔圈。</p>}
    {!preview&&byClass.length>1&&<details className="spot-categories">
      <summary>按外观筛选 · {byClass.length} 处</summary>
      <p>按亮度、颜色与方向分组。痣和毛发需要逐处核对。点编号可单独调整。</p>
      {Array.from(new Set(byClass)).map(label=>{
        const group=byClass.flatMap((x,i)=>x===label?[i]:[]);
        const count=group.filter(i=>selected.includes(i)).length;
        return <div className="spot-group" key={label} data-ids={group.join(',')}><span>{label} {count}/{group.length}</span>
          <button type="button" disabled={!!busy||count===group.length} onClick={()=>selection(Array.from(new Set([...selected,...group])).sort((a,b)=>a-b))}>选中</button>
          <button type="button" disabled={!!busy||!count} onClick={()=>selection(selected.filter(i=>!group.includes(i)))}>排除</button></div>;
      })}
      <button className="text-button" type="button" disabled={!!busy||!back.length}
        onClick={()=>{setSelected(back[back.length-1]);setBack(back.slice(0,-1));}}>撤回上次选择</button></details>}
    {!preview&&search.points.length>1&&<div className="spot-numbers" role="group" aria-label="按编号选择斑点">
      {search.points.map((_,i)=><button type="button" key={i} aria-label={'候选点 '+(i+1)}
        aria-pressed={selected.includes(i)} disabled={!!busy} onMouseEnter={()=>setHighlight(i)} onMouseLeave={()=>setHighlight(null)}
        onFocus={()=>setHighlight(i)} onBlur={()=>setHighlight(null)} onClick={()=>toggle(i)}>{i+1}</button>)}
    </div>}
    <p className="dialog-note" aria-live="polite">{preview?'在相同的已保存调整下比较修复前后。':search.points.length?
      '已找到 '+search.points.length+' 处局部色差。请点选想修复的编号，保留痣、雀斑和正常纹理。已选 '+selected.length+' 处。':
      '当前范围没有找到可靠的小瑕疵候选。'}</p>
    {!preview&&(keep.length>0||manual.length>0)&&<p role="status">手点深斑 {manual.length} 处，新增保留 {keep.length} 处。</p>}</>}
    {search&&tool!=='circle'&&<><label className="spot-size">点修强度 <input type="range" aria-label="点修强度" data-range-ready={!!range&&range.deep===deep}
        onPointerDown={e=>{e.currentTarget.setPointerCapture(e.pointerId);setMoving(true);}} onPointerUp={()=>setMoving(false)}
        onPointerCancel={()=>setMoving(false)} onLostPointerCapture={()=>setMoving(false)} onBlur={()=>setMoving(false)} min="0" max="100" step="1" value={strength} disabled={!!busy} onChange={e=>{setStrength(+e.target.value);if(preview){setBefore(false);setNeedsPreview(true);}}}/>{strength}%</label>
      <label><input type="checkbox" checked={deep} disabled={!!busy||manual.length>0} onChange={e=>{setDeep(e.target.checked);if(!e.target.checked)setEdgeBlend(false);if(preview)setNeedsPreview(true);}}/> 定点深斑强修</label>
      {deep&&<label><input type="checkbox" checked={edgeBlend} disabled={!!busy||!!preview} onChange={e=>setEdgeBlend(e.target.checked)}/> 沿斑缘融合</label>}
      {deep&&edgeBlend&&<label><input type="checkbox" checked={preserveDetail} disabled={!!busy||!!preview} onChange={e=>setPreserveDetail(e.target.checked)}/> 保留斑内皮纹</label>}</>}
    {preview&&<div className="channel-tabs"><button aria-pressed={showBefore} className={showBefore?'active':''} onClick={()=>setBefore(true)}>修复前</button>
      <button aria-pressed={!showBefore} className={showBefore?'':'active'} onClick={()=>setBefore(false)}>修复后</button></div>}
    {busy&&<p role="status">{busy}</p>}{error&&<p className="field-error" role="alert">{error}</p>}
    <div className="dialog-actions"><button type="button" className="secondary" disabled={busy==='正在保存…'} onClick={close}>取消</button>
      {preview?<><button type="button" className="secondary" disabled={!!busy} onClick={()=>setPreview(null)}>返回选点</button>
        <button type="button" className="primary" disabled={!!busy||updating} onClick={()=>void apply()}>应用点修</button></>:
        <button type="button" className="primary" disabled={!count||!!busy} onClick={()=>void review()}>预览点修</button>}
    </div>
  </Modal>;
}
