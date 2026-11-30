import React,{useEffect,useRef,useState} from 'react';
import {clamp,invoke,messageOf,Preview} from './model';
import {Modal} from './widgets';
import {language} from './locale';

export type Annotation={kind:'text'|'arrow'|'box';text?:string;color:string;x:number;y:number;endX:number;endY:number};
type Props={id:string;revision:number;busy:boolean;close:()=>void;save:(marks:Annotation[])=>Promise<boolean>};
const labels={text:'文字',arrow:'箭头',box:'方框'};
function moved(m:Annotation,dx:number,dy:number){
  const x=clamp(dx,-Math.min(m.x,m.endX),1-Math.max(m.x,m.endX));
  const y=clamp(dy,-Math.min(m.y,m.endY),1-Math.max(m.y,m.endY));
  return {...m,x:m.x+x,endX:m.endX+x,y:m.y+y,endY:m.endY+y};
}
export function AnnotationEditor({id,revision,busy,save,close}:Props){
  const [marks,setMarks]=useState<Annotation[]>([]),[initial,setInitial]=useState<Annotation[]>(),[selected,select]=useState(0);
  const [past,history]=useState<Annotation[][]>([]),[frame,setFrame]=useState<{image:string;key:string;width:number;height:number}>();
  const [error,setError]=useState(''),[leaving,setLeaving]=useState(false),[attempt,reload]=useState(0);
  const drag=useRef<{index:number;part:'move'|'end'|'start';x:number;y:number;marks:Annotation[]}|null>(null);
  const canvas=useRef<HTMLDivElement>(null),m=marks[selected],key=JSON.stringify(marks);
  const valid=marks.every(item=>item.kind!=='text'||item.text?.trim());
  useEffect(()=>{let live=true;setError('');void invoke<Annotation[]>('annotationData',{id,revision}).then(list=>{
    if(live){setMarks(list);setInitial(list);}
  }).catch(e=>{if(live)setError(messageOf(e));});return()=>{live=false;};},[id,revision,attempt]);
  useEffect(()=>{if(!initial||!valid)return;let live=true;
    const timer=window.setTimeout(()=>void invoke<Preview>('annotationPreview',{id,revision,annotations:JSON.parse(key)}).then(v=>{
      if(live){setFrame({...v,key});setError('');}
    }).catch(e=>{if(live)setError(messageOf(e));}),100);
    return()=>{live=false;clearTimeout(timer);};
  },[id,revision,key,initial,valid]);
  const dirty=!!initial&&JSON.stringify(initial)!==key;
  function remember(before:Annotation[]){history(list=>[...list.slice(-39),before]);}
  function replace(next:Annotation[]){remember(marks);setMarks(next);setError('');}
  function update(patch:Partial<Annotation>){replace(marks.map((a,i)=>i===selected?{...a,...patch}:a));}
  function add(kind:Annotation['kind']){
    replace([...marks,{kind,text:kind==='text'?(language()==='en'?'Title':'标题'):undefined,color:'#ff543e',x:.14,y:.2,endX:kind==='text'?.82:.62,endY:kind==='text'?.33:.55}]);select(marks.length);
  }
  function point(e:React.PointerEvent){const b=canvas.current!.getBoundingClientRect();return {x:clamp((e.clientX-b.left)/b.width,0,1),y:clamp((e.clientY-b.top)/b.height,0,1)};}
  function start(e:React.PointerEvent,index:number,part:'move'|'end'|'start'){
    if(busy||e.button!==0)return;e.preventDefault();e.stopPropagation();select(index);canvas.current!.setPointerCapture(e.pointerId);
    drag.current={index,part,...point(e),marks};
  }
  function move(e:React.PointerEvent){
    const d=drag.current;if(!d)return;const p=point(e),a=d.marks[d.index];
    let next=moved(a,p.x-d.x,p.y-d.y);
    if(d.part!=='move'){
      if(d.part==='end')next={...a,endX:a.kind==='arrow'?p.x:Math.max(a.x+.01,p.x),endY:a.kind==='arrow'?p.y:Math.max(a.y+.01,p.y)};
      else next={...a,x:a.kind==='arrow'?p.x:Math.min(a.endX-.01,p.x),y:a.kind==='arrow'?p.y:Math.min(a.endY-.01,p.y)};
      if(Math.abs(next.x-next.endX)+Math.abs(next.y-next.endY)<.012)return;
    }
    setMarks(d.marks.map((v,i)=>i===d.index?next:v));setError('');
  }
  function finish(){const d=drag.current;drag.current=null;if(d&&JSON.stringify(d.marks)!==key)remember(d.marks);}
  function dismiss(){if(!busy){if(dirty)setLeaving(true);else close();}}
  return <Modal title="文字与图形标注" close={dismiss}>
    <fieldset className="export-fields" disabled={!initial||busy}><div className="button-line">
      {(['text','arrow','box'] as const).map(kind=><button className="secondary" key={kind} disabled={marks.length>=32} onClick={()=>add(kind)}>{labels[kind]}</button>)}
      <button className="secondary" disabled={!past.length} onClick={()=>{const prev=past[past.length-1];setMarks(prev);history(past.slice(0,-1));select(Math.max(0,Math.min(selected,prev.length-1)));}}>撤销标注修改</button>
    </div>
    {frame&&<div ref={canvas} className="annotation-stage" style={{aspectRatio:frame.width+'/'+frame.height,width:'min(100%, '+320*frame.width/frame.height+'px)'}}
      onPointerMove={move} onPointerUp={finish} onPointerCancel={finish}>
      <img src={frame.image} alt="标注成品预览" draggable={false}/>
      {marks.map((a,i)=><button key={i} type="button" aria-label={labels[a.kind]+' '+(i+1)} className={'annotation-bounds '+(i===selected?'active':'')}
        style={{left:Math.min(a.x,a.endX)*100+'%',top:Math.min(a.y,a.endY)*100+'%',width:Math.abs(a.endX-a.x)*100+'%',height:Math.abs(a.endY-a.y)*100+'%'}}
        onFocus={()=>select(i)} onPointerDown={e=>start(e,i,'move')} onKeyDown={e=>{
          const dx=e.key==='ArrowLeft'?-.01:e.key==='ArrowRight'?.01:0,dy=e.key==='ArrowUp'?-.01:e.key==='ArrowDown'?.01:0;
          if(dx||dy){e.preventDefault();replace(marks.map((item,j)=>j===i?moved(item,dx,dy):item));}
        }}/>)}
      {m&&(['start','end'] as const).map(part=><button key={part} type="button" className="annotation-handle" aria-label={part==='start'?'起点':'终点'}
        style={{left:(part==='start'?m.x:m.endX)*100+'%',top:(part==='start'?m.y:m.endY)*100+'%'}} onPointerDown={e=>start(e,selected,part)}/>)}
    </div>}
    {m&&<div className="export-grid"><label>选中标注<select aria-label="选中标注" value={selected} onChange={e=>select(Number(e.target.value))}>
      {marks.map((a,i)=><option key={i} value={i}>{i+1} · {labels[a.kind]}</option>)}</select></label>
      {m.kind==='text'&&<label>标题文字<input maxLength={160} value={m.text||''} onChange={e=>update({text:e.target.value})}/></label>}
      <label>标注颜色<input type="color" value={m.color} onChange={e=>update({color:e.target.value})}/></label>
      <button className="secondary small" onClick={()=>{replace(marks.filter((_,i)=>i!==selected));select(Math.max(0,selected-1));}}>删除选中标注</button>
    </div>}</fieldset>
    <small>拖动标注移动位置，拖动端点改变范围。方向键可微移选中的标注。</small>
    {error&&<p className="field-error" role="alert">{error} {!initial&&<button onClick={()=>reload(v=>v+1)}>重试</button>}</p>}
    {leaving?<div className="dialog-actions"><button className="secondary" onClick={()=>setLeaving(false)}>继续编辑</button><button className="secondary" onClick={close}>放弃标注修改</button></div>:
      <div className="dialog-actions"><button className="secondary" disabled={busy} onClick={dismiss}>关闭</button>
      <button className="primary" disabled={busy||!dirty||!valid||frame?.key!==key||!!error} onClick={async()=>{if(await save(marks))close();}}>应用标注</button></div>}
  </Modal>;
}
