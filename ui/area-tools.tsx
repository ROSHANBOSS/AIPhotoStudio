import React,{useEffect,useId,useLayoutEffect,useMemo,useRef,useState} from 'react';
import {NormalizedPoint,clamp,invoke,messageOf} from './model';
import type {FaceRect} from './model';
import {AdviceOverlay,AdvicePanel,useWaistAdvice} from './waist-advice';
import type {WriteDraft} from './editing-drafts';

export type AreaTool='privacy'|'guard'|'faceGuard'|'waist'|'shoulders';
type GuardTool='protectRect'|'garmentRect'|'guardPaint'|'guardErase'|'guardLine'|'waistLeft'|'waistRight'|'railShadow'|'shoulderLevel';
type FeatureAnchor='mouthCorner'|'lipEdge'|'eyeCorner';
type WaistSections={version:1;first:number;second:number;upper:number;middle:number;lower:number};
export type AreaMark={kind:'redactRect'|'guardRail'|'waistLeftCloth'|'waistRightCloth'|'waistLeftFlow'|'waistRightFlow'|'waistLeftWrist'|'waistRightWrist'|'waistLeftPin'|'waistRightPin'|'waistLeftSpan'|'waistRightSpan'|'waistLeftEdgeSpan'|'waistRightEdgeSpan'|'railShadowFit'|GuardTool;points:NormalizedPoint[];radius?:number|null;amount?:number;begin?:number;end?:number;margin?:number;sections?:WaistSections};
export type AreaDraft={areaTool:AreaTool;areas:AreaMark[]};
type TextCandidate=FaceRect&{kind:'email'|'phone'};
type RecordState={id:string;tool:AreaTool;revision:number;base:AreaMark[];marks:AreaMark[];redactions:AreaMark[];conflict:boolean};
const empty:AreaMark[]=[];
const isWaist=(kind:AreaMark['kind'])=>kind==='waistLeft'||kind==='waistRight'||kind==='waistLeftCloth'||kind==='waistRightCloth'||kind==='waistLeftFlow'||kind==='waistRightFlow'||kind==='waistLeftWrist'||kind==='waistRightWrist'||kind==='waistLeftPin'||kind==='waistRightPin'||kind==='waistLeftSpan'||kind==='waistRightSpan'||kind==='waistLeftEdgeSpan'||kind==='waistRightEdgeSpan';
const isLine=(mark:AreaMark|undefined)=>mark?.kind==='guardLine'||mark?.kind==='guardRail';
const equal=(a:AreaMark[],b:AreaMark[])=>a===b||JSON.stringify(a)===JSON.stringify(b);

export function useAreaEditor(id:string|undefined,revision:number,tool:AreaTool|null,persist:WriteDraft,lineSupport=false){
  // The panel can unmount while these per-photo drafts stay alive.
  const unbounded=useRef(new WeakMap<NormalizedPoint[],AreaMark['kind']>());
  const [records,setRecords]=useState<Record<string,RecordState>>({});
  const [error,setError]=useState(''),[attempt,setAttempt]=useState(0);
  const [preview,setPreview]=useState(false),[replace,setReplace]=useState<number|null>(null);
  const [pickFaces,setPickFaces]=useState(false);
  const [textReview,setTextReview]=useState<{items:TextCandidate[];selected:number[];message:string;busy:boolean}|null>(null);
  const ocrRequest=useRef(0);
  const [textRegion,setTextRegion]=useState(false);
  const [guardTool,setGuardTool]=useState<GuardTool>('protectRect');
  const [anchor,setAnchor]=useState<FeatureAnchor|null>(null),[holdOpening,setHoldOpening]=useState(true);
  const [anchorEdit,setAnchorEdit]=useState<{index:number;original:AreaMark}|null>(null);
  const [lineIndex,setLineIndex]=useState<number|null>(null),[finding,setFinding]=useState(false);
  const [acrossRail,setAcrossRail]=useState(false),[traceShadow,setTraceShadow]=useState(false);
  const lineRequest=useRef(0);
  const bodyRadius=useState(.035),faceRadius=useState(.007);
  const [radius,setRadius]=tool==='faceGuard'?faceRadius:bodyRadius;
  const key=(id??'')+'/'+tool,record=records[key];
  const ready=!!record&&record.revision===revision;
  useLayoutEffect(()=>{setTextReview(null);setTextRegion(false);return ()=>{ocrRequest.current++;};},[key,revision]);
  useLayoutEffect(()=>{setAnchor(null);setAnchorEdit(null);setFinding(false);setLineIndex(null);setAcrossRail(false);setTraceShadow(false);return ()=>{lineRequest.current++;};},[key,revision]);
  useLayoutEffect(()=>{setPreview(false);setPickFaces(false);setReplace(null);setGuardTool(tool==='shoulders'?'shoulderLevel':tool==='waist'?'waistLeft':tool==='faceGuard'?'guardPaint':'protectRect');setError('');},[key,revision]);
  useEffect(()=>{
    if(!id||!tool||ready)return;
    let live=true;
    const read=(areaTool:AreaTool)=>invoke<AreaMark[]>('areaData',{id,revision,areaTool});
    Promise.all([read(tool),tool!=='privacy'?read('privacy'):Promise.resolve(empty)]).then(([data,redactions])=>{
      if(!live)return;
      const base=data.map(m=>m.radius==null?{kind:m.kind,points:m.points}:m);
      setRecords(all=>{
        const old=all[key];const dirty=old&&!equal(old.base,old.marks)&&!equal(old.marks,base);
        const next={...all,[key]:{id,tool,revision,base,redactions,marks:dirty?old.marks:base,conflict:!!dirty&&!equal(old.base,base)}};
        if(Object.keys(next).length>16){const unused=Object.keys(next).find(k=>k!==key&&equal(next[k].base,next[k].marks));if(unused)delete next[unused];}
        return next;
      });
    }).catch(cause=>{if(live)setError(messageOf(cause));});
    return ()=>{live=false;};
  },[id,revision,tool,attempt,ready]);
  const marks=ready?record.marks:empty,dirty=useMemo(()=>!!record&&!equal(record.base,record.marks),[record]);
  const pending=useMemo(()=>Object.values(records).filter(r=>r.tool==='privacy'&&!equal(r.base,r.marks)).map(r=>r.id),[records]);
  function write(next:AreaMark[],keepPreview=false){
    if(!ready||record.conflict)return;
    lineRequest.current++;setFinding(false);
    if(tool==='privacy')persist(record.id,tool,equal(record.base,next)?null:{base:record.base,marks:next});
    setRecords(previous=>({...previous,[key]:{...record,marks:next}}));if(!keepPreview)setPreview(false);setReplace(null);
  }
  function restore(id:string,data:unknown){
    const entry=data as Pick<RecordState,'base'|'marks'>;
    setRecords(all=>({...all,[id+'/privacy']:{...entry,id,tool:'privacy',revision:-1,redactions:[],conflict:false}}));
  }
  function discard(id:string){
    persist(id,'privacy',null);
    setRecords(all=>{const next={...all};delete next[id+'/privacy'];return next;});
  }
  function dismissText(){
    ocrRequest.current++;setTextRegion(false);setTextReview(null);
  }
  function selectTextRegion(){
    if(!ready||tool!=='privacy'||record.conflict)return;
    dismissText();setTextRegion(!textRegion);setReplace(null);setPreview(false);setPickFaces(false);setError('');
  }
  async function scanText(region?:FaceRect){
    if(!ready||tool!=='privacy'||record.conflict)return;
    const request=++ocrRequest.current;setPreview(false);setReplace(null);setPickFaces(false);setTextRegion(false);setError('');
    setTextReview({items:[],selected:[],busy:true,message:region?'正在本机放大复查选区内的小字…':'正在本机识别文字…'});
    try{
      const {candidates,truncated}=await invoke<{candidates:TextCandidate[];truncated:boolean}>('privacyText',{id,revision,...(region?{region}:{})});
      if(request!==ocrRequest.current)return;
      setTextReview({items:candidates,selected:candidates.map((_,i)=>i),busy:false,message:truncated?'候选框超过 64 处，请逐一检查并手动补框。':candidates.length?'对照画面勾选要遮挡的文字。遗漏处可手动画框。':region?'选区内未识别出手机号或邮箱。请核对原图，漏掉的文字可手动遮挡。':'未识别出手机号或邮箱。可框选小字复查，或直接手动遮挡。'});
    }catch(e){if(request===ocrRequest.current)setTextReview({items:[],selected:[],busy:false,message:messageOf(e)});}
  }
  function acceptText(){
    if(!textReview||!ready||record.conflict)return;
    const additions=textReview.selected.map(i=>textReview.items[i]).map(c=>({kind:'redactRect' as const,points:[{x:c.x,y:c.y},{x:c.x+c.width,y:c.y+c.height}]}))
      .filter(m=>!marks.some(prior=>equal([prior],[m])));
    if(marks.length+additions.length>64){setError('已有 64 处标记，请先移除或重画现有范围。');return;}
    write([...marks,...additions]);setTextReview(null);
  }
  function pickAnchor(mode:FeatureAnchor|null,edit:number|null=null){
    lineRequest.current++;setFinding(false);setError('');setLineIndex(null);setAcrossRail(false);setTraceShadow(false);
    setGuardTool('guardPaint');setAnchor(mode);setReplace(null);setPreview(false);
    setAnchorEdit(edit===null?null:{index:edit,original:marks[edit]});
  }
  async function findAnchor(point:NormalizedPoint,end:NormalizedPoint){
    if(!ready||!lineSupport||tool!=='faceGuard'||!anchor||record.conflict)return;
    const token=++lineRequest.current;setFinding(true);setError('');
    try{
      const rows=await invoke<AreaMark[]>('lipAnchorAt',{id,revision,anchor,...point,endX:end.x,endY:end.y,seam:holdOpening});
      if(token!==lineRequest.current)return;
      if(!rows.length||rows.some(m=>m.kind!=='guardPaint'||!m.points.length))throw Error('没有可用的保护点。');
      const next=[...marks,...rows];
      if(next.length>64||next.reduce((n,m)=>n+m.points.length,0)>4096)throw Error('标记过多，请先移除一处再试。');
      write(next);setAnchorEdit({index:marks.length,original:rows[0]});
    }catch(cause){if(token===lineRequest.current)setError(messageOf(cause));}
    finally{if(token===lineRequest.current)setFinding(false);}
  }
  async function findLine(point:NormalizedPoint,end?:NormalizedPoint){
    if(!ready||!lineSupport||tool==='privacy'||record.conflict)return;
    if(marks.length>=64){setError('已有 64 处标记，请先移除或重画现有范围。');return;}
    const token=++lineRequest.current;setFinding(true);setError('');
    try{
      const line=traceShadow?await invoke<AreaMark>('guardShadowAt',{id,revision,...point,rails:marks.filter(isLine)}):await invoke<AreaMark>('guardLineAt',{id,revision,...point,...(end?{endX:end.x,endY:end.y}:{})});
      if(token!==lineRequest.current)return;
      write([...marks,line]);setLineIndex(traceShadow?null:marks.length);
    }catch(cause){if(token===lineRequest.current)setError(messageOf(cause));}
    finally{if(token===lineRequest.current)setFinding(false);}
  }
  const advice=useWaistAdvice(tool==='waist'&&ready?id:undefined,revision,marks,spanAt);
  return {advice,unbounded,marks,ready,dirty,redactions:ready?record.redactions:empty,conflict:!!record?.conflict,error,preview,replace,guardTool,radius,setRadius,
    anchor,anchorEdit,pickAnchor,findAnchor,holdOpening,setHoldOpening,
    lineSupport,lineIndex,finding,findLine,acrossRail,traceShadow,editLine:(index:number)=>{lineRequest.current++;setFinding(false);setAnchor(null);setAnchorEdit(null);setGuardTool('guardLine');setAcrossRail(false);setTraceShadow(false);setLineIndex(index);setPreview(false);},
    textReview,textRegion,selectTextRegion,scanText,acceptText,dismissText,
    toggleText:(i:number)=>setTextReview(prev=>prev&&({...prev,selected:prev.selected.includes(i)?prev.selected.filter(n=>n!==i):[...prev.selected,i]})),
    pickGuard:(kind:GuardTool,across=false,shadow=false)=>{setAnchor(null);setAnchorEdit(null);setError('');lineRequest.current++;setFinding(false);setLineIndex(null);setAcrossRail(across);setTraceShadow(shadow);setGuardTool(kind);setReplace(null);setPreview(false);},
    setPreview:(value:boolean)=>{if(tool==='privacy')dismissText();lineRequest.current++;setFinding(false);setPreview(value);setReplace(null);},
    replaceAt:(index:number)=>{lineRequest.current++;setFinding(false);setAnchor(null);setAnchorEdit(null);if(tool==='privacy')dismissText();setReplace(replace===index?null:index);setGuardTool(marks[index]?.kind==='garmentRect'?'garmentRect':'protectRect');setPreview(false);},
    add:(mark:AreaMark)=>{if(replace!==null)write(marks.map((m,i)=>i===replace?mark:m));else if(marks.length<64)write([...marks,mark]);else setError('已有 64 处标记，请先移除或重画现有范围。');},
    remove:(index:number)=>{setAnchorEdit(null);setLineIndex(null);write(marks.filter((_,i)=>i!==index));},
    restore,discard,pickFaces,setPickFaces,move:(index:number,mark:AreaMark)=>write(marks.map((m,i)=>i===index?plainMark(mark):m),tool==='waist'&&isWaist(mark.kind)),
    reset:()=>{setAnchorEdit(null);if(tool==='privacy')dismissText();lineRequest.current++;setFinding(false);setLineIndex(null);if(record){if(tool==='privacy')persist(record.id,tool,null);setRecords(all=>({...all,[key]:{...record,marks:record.base,conflict:false}}));}setReplace(null);setPreview(false);},
    retry:()=>{setError('');setAttempt(a=>a+1);},
    saved:()=>{if(record&&tool==='privacy')persist(record.id,tool,null);setRecords(all=>{const current=all[key];return current?{...all,[key]:{...current,base:current.marks,conflict:false}}:all;});},
    pendingPrivacy:(ids?:string[])=>pending.find(id=>!ids||ids.includes(id)),
  };
}
type Editor=ReturnType<typeof useAreaEditor>;

function rectOf(m:AreaMark){
  const [a,b]=m.points;return {x:Math.min(a.x,b.x),y:Math.min(a.y,b.y),width:Math.abs(a.x-b.x),height:Math.abs(a.y-b.y)};
}
function faceMark(face:FaceRect):AreaMark{
  const padX=face.width*.09,padY=face.height*.12;
  return {kind:'redactRect',points:[{x:clamp(face.x-padX,0,1),y:clamp(face.y-padY,0,1)},
    {x:clamp(face.x+face.width+padX,0,1),y:clamp(face.y+face.height+padY,0,1)}]};
}

function spanAt(m:AreaMark,value:number){
  const path=[...m.points].sort((a,b)=>a.y-b.y),last=path.length-1;
  const y=path[0].y+(path[last].y-path[0].y)*value/100;
  let i=0;while(i+1<last&&path[i+1].y<y)i++;
  const a=path[i],b=path[i+1]??a;
  return {x:a.x+(b.x-a.x)*(y-a.y)/Math.max(1e-9,b.y-a.y),y};
}
function adjustSpan(m:AreaMark,which:'begin'|'end',p:NormalizedPoint){
  const a=spanAt(m,0),b=spanAt(m,100),v=Math.round(100*(p.y-a.y)/Math.max(1e-9,b.y-a.y));
  return which==='begin'?{...m,begin:clamp(v,0,(m.end??100)-10)}:{...m,end:clamp(v,(m.begin??0)+10,100)};
}
function spanGeometry(mark:AreaMark,w:number,h:number){
  const a=spanAt(mark,mark.begin??0),b=spanAt(mark,mark.end??100);
  const points=[a,...mark.points.filter(p=>p.y>a.y&&p.y<b.y).sort((u,v)=>u.y-v.y),b];
  const step=(mark.kind.startsWith('waistLeft')?1:-1)*(mark.radius??.065)*Math.min(w,h);
  const text=(offset:number)=>points.map(p=>(p.x*w+offset*step)+','+p.y*h);
  const inner=Math.min(.91,.70*(b.y-a.y)*h/Math.max(.001,Math.abs(step)));
  return {edge:text(0).join(' '),field:[...text(-(mark.margin??0)/100),...text(inner).reverse()].join(' ')};
}
function plainMark(m:AreaMark){
  if(m.kind.endsWith('EdgeSpan'))return m;
  const {sections,...span}=m;
  if(m.kind.endsWith('Span'))return span;
  const {begin,end,margin,...plain}=span;return plain;
}

function sectionPoint(m:AreaMark,percent:number){
  const start=m.begin??0;
  return start+((m.end??100)-start)*percent/100;
}

function SectionControls({editor,mark,index,disabled}:{editor:Editor;mark:AreaMark;index:number;disabled:boolean}){
  const parts=mark.sections;
  const move=(change:Partial<WaistSections>)=>parts&&editor.move(index,{...mark,sections:{...parts,...change}});
  const toggle=()=>{
    if(parts){const {sections,...whole}=mark;editor.move(index,whole);}
    else editor.move(index,{...mark,sections:{version:1,first:33,second:67,upper:100,middle:100,lower:100}});
  };
  const suffix=' '+(index+1);
  return <>
    <AdvicePanel advice={editor.advice} mark={mark} index={index} disabled={disabled} change={next=>editor.move(index,next)}/>
    <div><button type="button" aria-pressed={!!parts} disabled={disabled} onClick={toggle}>{parts?'恢复整段强度':'分段调整'}</button></div>
    {parts&&<>
      <small>{mark.kind.startsWith('waistLeft')?'画面左侧':'画面右侧'}按比例保留总强度。遇到手腕或袖口，把对应一段调到 0%。</small>
      {(['upper','middle','lower'] as const).map((key,i)=>{
        const title=['上段','中段','下段'][i];
        return <div key={key} style={{display:'grid',gridTemplateColumns:'minmax(0,1fr) auto'}}>
          <label>{title}<output>{parts[key]}%</output>
            <input type="range" min="0" max="100" step="1" value={parts[key]} disabled={disabled}
              aria-label={title+'保留强度'+suffix} onChange={e=>move({[key]:Number(e.target.value)})}/></label>
          <button type="button" aria-label={(parts[key]?'还原':'启用')+title+suffix} disabled={disabled}
            onClick={()=>move({[key]:parts[key]?0:100})}>{parts[key]?'还原':'启用'}</button>
        </div>;
      })}
      {(['first','second'] as const).map((key,j)=>{
        const title=['上段分界','下段分界'][j];
        return <label key={key}>{title}<output>{parts[key]}%</output>
          <input type="range" aria-label={title+suffix} min={j?parts.first+10:10} max={j?90:parts.second-10}
            step="1" disabled={disabled} value={parts[key]} onChange={e=>move({[key]:Number(e.target.value)})}/></label>;
      })}
      <small>白色短线标出分界。百分比从收束起点算起，调整起止点时分界同步移动。</small>
    </>}
  </>;
}

function GuardShape({mark,w,h}:{mark:AreaMark;w:number;h:number}){
  if(mark.sections){
    const {sections,...whole}=mark;
    const ends=[0,sections.first,sections.second,100];
    return <>{[sections.upper,sections.middle,sections.lower].map((scale,i)=>
      <g key={i} opacity={.12+.88*scale/100}>
        <GuardShape w={w} h={h} mark={{...whole,begin:sectionPoint(mark,ends[i]),end:sectionPoint(mark,ends[i+1])}}/>
      </g>)}</>;
  }
  if(mark.kind.endsWith('Span')){
    const shape=spanGeometry(mark,w,h);
    return <><polygon points={shape.field} fill="white" opacity=".42"/>
      <polyline points={shape.edge} stroke="white" strokeWidth={Math.max(2,Math.min(w,h)*.004)} fill="none"/></>;
  }
  if(isWaist(mark.kind)||mark.kind==='shoulderLevel'){
    return <polyline points={mark.points.map(p=>(p.x*w)+','+(p.y*h)).join(' ')} fill="none" stroke="white" strokeWidth={Math.max(2,Math.min(w,h)*.004)} strokeLinecap="round"/>;
  }
  if(mark.kind==='protectRect'||mark.kind==='garmentRect'){
    if(mark.points.length<2)return null;
    const rect=rectOf(mark),r=(mark.radius??0)*Math.min(w,h);
    return <>
      {mark.kind==='garmentRect'&&<rect x={rect.x*w-r} y={rect.y*h-r} width={rect.width*w+2*r} height={rect.height*h+2*r}
        rx={r} fill="white" opacity=".32"/>}
      <rect x={rect.x*w} y={rect.y*h} width={rect.width*w} height={rect.height*h} fill="white"/>
    </>;
  }
  const color=mark.kind==='guardErase'?'black':'white',r=(mark.radius??.035)*Math.min(w,h);
  if(mark.points.length===1)return <circle cx={mark.points[0].x*w} cy={mark.points[0].y*h} r={r} fill={color}/>;
  return <polyline points={mark.points.map(p=>(p.x*w)+','+(p.y*h)).join(' ')} fill="none" stroke={color} strokeWidth={2*r} strokeLinecap="round" strokeLinejoin="round"/>;
}

export function AreaOverlay({editor,tool,busy,w,h,faces}:{editor:Editor;tool:AreaTool;busy:boolean;w:number;h:number;faces:FaceRect[]}){
  const [gesture,setGesture]=useState<AreaMark|null>(null);
  const [hover,setHover]=useState<NormalizedPoint|null>(null);
  const brushing=tool!=='privacy'&&(editor.guardTool==='guardPaint'||editor.guardTool==='guardErase'||editor.guardTool==='railShadow');
  const pin=tool==='faceGuard'?editor.anchorEdit:null;
  const pinned=pin&&editor.marks[pin.index]?.kind==='guardPaint'?editor.marks[pin.index]:null;
  const active=useRef<{pointer:number;mark:AreaMark;grip?:{index:number;start:NormalizedPoint};span?:{index:number;end:'begin'|'end'};railWidth?:boolean;lineEnd?:{index:number;end:number};move?:{index:number;box:ReturnType<typeof rectOf>;start:NormalizedPoint}}|null>(null);
  const maskId=useId().replace(/:/g,'');
  useLayoutEffect(()=>{active.current=null;setGesture(null);setHover(null);},[tool,editor.ready,editor.replace,editor.guardTool,editor.acrossRail,editor.textRegion,editor.anchor,editor.anchorEdit,busy]);
  function point(e:React.PointerEvent<HTMLDivElement>){
    const rect=e.currentTarget.getBoundingClientRect();return {x:clamp((e.clientX-rect.left)/rect.width,0,1),y:clamp((e.clientY-rect.top)/rect.height,0,1)};
  }
  function extend(mark:AreaMark,p:NormalizedPoint){
    if(mark.kind==='protectRect'||mark.kind==='garmentRect'||mark.kind==='redactRect'||mark.kind==='shoulderLevel')return {...mark,points:[mark.points[0],p]};
    const last=mark.points[mark.points.length-1];if(Math.hypot((p.x-last.x)*w,(p.y-last.y)*h)<.8)return mark;
    const points=mark.points.length<512?mark.points:mark.points.filter((_p,i)=>i===0||i%2===1);
    return {...mark,points:[...points,p]};
  }
  function translated(mark:AreaMark,dx:number,dy:number){
    const xs=mark.points.map(p=>p.x),ys=mark.points.map(p=>p.y);
    dx=clamp(dx,-Math.min(...xs),1-Math.max(...xs));dy=clamp(dy,-Math.min(...ys),1-Math.max(...ys));
    return {...mark,points:mark.points.map(p=>({x:clamp(p.x+dx,0,1),y:clamp(p.y+dy,0,1)}))};
  }
  const target=active.current?.grip?.index??active.current?.span?.index??active.current?.lineEnd?.index??active.current?.move?.index??editor.replace;
  const readingText=tool==='privacy'&&editor.textRegion;
  const scanBox=readingText&&gesture?rectOf(gesture):null;
  const displayed=readingText?editor.marks:gesture&&target!==null?editor.marks.map((m,i)=>i===target?gesture:m):gesture?[...editor.marks,gesture]:editor.marks;
  function moved(p:NormalizedPoint){
    const {box,start}=active.current!.move!;
    const x=clamp(box.x+p.x-start.x,0,1-box.width),y=clamp(box.y+p.y-start.y,0,1-box.height);
    return {kind:'redactRect' as const,points:[{x,y},{x:x+box.width,y:y+box.height}]};
  }
  return <div className="area-overlay" aria-label={tool==='privacy'?'隐私遮挡画布':tool==='faceGuard'?'五官保护画布':tool==='shoulders'?'肩线端点画布':tool==='waist'?'可见衣缘画布':'文字保护画布'} aria-busy={!editor.ready} onPointerDown={e=>{
    if(e.button!==0||active.current||!editor.ready||editor.conflict||busy)return;
    e.preventDefault();e.stopPropagation();e.currentTarget.setPointerCapture(e.pointerId);
    const p=point(e),kind=tool==='privacy'?'redactRect':editor.guardTool;
    if(pin&&pinned&&(e.target as HTMLElement).closest('[data-anchor-grip]')){
      active.current={pointer:e.pointerId,mark:pinned,grip:{index:pin.index,start:p}};return;
    }
    const handle=(e.target as HTMLElement).closest<HTMLElement>('[data-waist-end]');
    if(tool==='waist'&&handle){
      const index=Number(handle.dataset.mark),end=handle.dataset.waistEnd==='begin'?'begin':'end';
      active.current={pointer:e.pointerId,mark:editor.marks[index],span:{index,end}};return;
    }
    if(kind==='guardLine'){
      const end=(e.target as HTMLElement).closest<HTMLElement>('[data-line-end]')?.dataset.lineEnd,index=editor.lineIndex;
      if(end!==undefined&&index!==null&&isLine(editor.marks[index])){
        active.current={pointer:e.pointerId,mark:editor.marks[index],lineEnd:{index,end:Number(end)}};return;
      }
      if(editor.acrossRail){
        const mark:AreaMark={kind:'guardLine',radius:.003,points:[p,p]};
        active.current={pointer:e.pointerId,mark,railWidth:true};setGesture(mark);
      }else void editor.findLine(p);
      return;
    }
    const hit=(e.target as HTMLElement).dataset.move;
    if(tool==='privacy'&&!readingText&&editor.replace===null&&hit!==undefined){
      const index=Number(hit),mark=editor.marks[index];
      active.current={pointer:e.pointerId,mark,move:{index,box:rectOf(mark),start:p}};return;
    }
    const mark:AreaMark=kind==='garmentRect'?{kind,points:[p,p],radius:editor.replace===null?.015:editor.marks[editor.replace]?.radius??.015}
      :kind==='redactRect'||kind==='protectRect'?{kind,points:[p,p]}:kind==='shoulderLevel'?{kind,points:[p,p],radius:.065,amount:55}:isWaist(kind)?{kind,points:[p],radius:.065,amount:55}:{kind,points:[p],radius:editor.radius};
    active.current={pointer:e.pointerId,mark};setGesture(mark);
  }} onPointerMove={e=>{
    const p=point(e);if(brushing)setHover(p);
    const job=active.current;if(job?.pointer!==e.pointerId)return;e.stopPropagation();
    if(job.grip){setGesture(translated(job.mark,p.x-job.grip.start.x,p.y-job.grip.start.y));return;}
    if(job.span){setGesture(adjustSpan(job.mark,job.span.end,p));return;}
    if(job.railWidth){job.mark={...job.mark,points:[job.mark.points[0],p]};setGesture(job.mark);return;}
    job.mark=job.lineEnd?{...job.mark,points:job.mark.points.map((old,i)=>i===job.lineEnd!.end?p:old)}:job.move?moved(p):extend(job.mark,p);setGesture(job.mark);
  }} onPointerUp={e=>{
    const job=active.current;if(job?.pointer!==e.pointerId)return;e.stopPropagation();
    if(job.grip){
      const p=point(e);editor.move(job.grip.index,translated(job.mark,p.x-job.grip.start.x,p.y-job.grip.start.y));
      active.current=null;setGesture(null);return;
    }
    if(job.span){
      editor.move(job.span.index,adjustSpan(job.mark,job.span.end,point(e)));
      active.current=null;setGesture(null);return;
    }
    if(job.railWidth){active.current=null;setGesture(null);void editor.findLine(job.mark.points[0],point(e));return;}
    if(job.lineEnd){
      const points=job.mark.points.map((old,i)=>i===job.lineEnd!.end?point(e):old);
      if(Math.abs(points[1].x-points[0].x)+Math.abs(points[1].y-points[0].y)>=.008)
        editor.move(job.lineEnd.index,{...job.mark,points});
      active.current=null;setGesture(null);return;
    }
    if(job.move){
      const p=point(e);
      if(Math.abs(p.x-job.move.start.x)+Math.abs(p.y-job.move.start.y)>.001)editor.move(job.move.index,moved(p));
      active.current=null;setGesture(null);return;
    }
    active.current=null;setGesture(null);
    const mark=extend(job.mark,point(e));
    if(readingText){void editor.scanText(rectOf(mark));return;}
    if(tool==='faceGuard'&&editor.anchor&&mark.kind==='guardPaint'){
      void editor.findAnchor(mark.points[0],point(e));return;
    }
    if(mark.kind==='shoulderLevel'){if(Math.abs(mark.points[1].x-mark.points[0].x)>=.045)editor.add(mark);}
    else if(isWaist(mark.kind)){if(Math.max(...mark.points.map(p=>p.y))-Math.min(...mark.points.map(p=>p.y))>=.01)editor.add(mark);}
    else if(mark.kind==='guardPaint'||mark.kind==='guardErase'||mark.kind==='railShadow')editor.add(mark);
    else {const box=rectOf(mark),rect=e.currentTarget.getBoundingClientRect();if(box.width*rect.width>=1&&box.height*rect.height>=1)editor.add(mark);}
  }} onPointerLeave={()=>setHover(null)} onLostPointerCapture={()=>{active.current=null;setGesture(null);}} onPointerCancel={()=>{active.current=null;setGesture(null);}}>
    {tool!=='privacy'&&<svg className="area-guard-overlay" viewBox={'0 0 '+w+' '+h} preserveAspectRatio="none" aria-hidden="true">
      <defs><mask id={maskId} maskUnits="userSpaceOnUse" x="0" y="0" width={w} height={h}><rect width={w} height={h} fill="black"/>
        {displayed.map((m,i)=><GuardShape key={i} mark={m} w={w} h={h}/>)}</mask></defs>
      <rect width={w} height={h} fill="#37dbc0" opacity=".45" mask={'url(#'+maskId+')'}/>
      {tool==='waist'&&<AdviceOverlay advice={editor.advice} marks={displayed} at={spanAt} w={w} h={h}/>}
      {tool==='waist'&&displayed.map((m,i)=>m.sections&&[m.sections.first,m.sections.second].map((v,j)=>{
        const p=spanAt(m,sectionPoint(m,v)),width=Math.max(4,(m.radius??.065)*Math.min(w,h)*.45);
        return <line key={i+'-'+j} x1={p.x*w-width} x2={p.x*w+width} y1={p.y*h} y2={p.y*h}
          stroke="white" strokeWidth={2} vectorEffect="non-scaling-stroke"/>;
      }))}
      {brushing&&hover&&<circle cx={hover.x*w} cy={hover.y*h} r={editor.radius*Math.min(w,h)} stroke="white" strokeWidth="1.5" fill="none" vectorEffect="non-scaling-stroke"/>}</svg>}
    {pinned&&pin&&(()=>{
      const mark=displayed[pin.index],p=mark.points[Math.floor(mark.points.length/2)];
      return <button type="button" className="area-line-end" data-anchor-grip="1" aria-label="拖动保护落点"
        style={{left:p.x*100+'%',top:p.y*100+'%',cursor:'move'}} disabled={busy||editor.conflict}
        onKeyDown={e=>{
          if(!['ArrowUp','ArrowDown','ArrowLeft','ArrowRight'].includes(e.key))return;
          e.preventDefault();e.stopPropagation();
          editor.move(pin.index,translated(mark,(e.key==='ArrowRight'?1:e.key==='ArrowLeft'?-1:0)/w,(e.key==='ArrowDown'?1:e.key==='ArrowUp'?-1:0)/h));
        }}/>;
    })()}
    {tool==='waist'&&editor.replace===null&&displayed.map((m,i)=>m.kind.endsWith('Span')&&(['begin','end'] as const).map(which=>{
      const p=spanAt(m,m[which]??(which==='begin'?0:100));
      return <button type="button" key={i+which} className="area-line-end" data-waist-end={which} data-mark={i}
        style={{left:p.x*100+'%',top:p.y*100+'%',background:which==='begin'?'#2cc7aa':'#ffb875',cursor:'ns-resize'}}
        aria-label={(which==='begin'?'衣缘起点 ':'袖口止点 ')+(i+1)} onKeyDown={ev=>{
          if(!['ArrowUp','ArrowDown'].includes(ev.key)||busy||editor.conflict)return;
          ev.preventDefault();ev.stopPropagation();
          editor.move(i,adjustSpan(m,which,spanAt(m,clamp((m[which]??0)+(ev.key==='ArrowDown'?1:-1),0,100))));
        }}/>;
    }))}
    {editor.guardTool==='guardLine'&&editor.lineIndex!==null&&isLine(displayed[editor.lineIndex])&&
      displayed[editor.lineIndex].points.map((p,i)=><button type="button" key={i} data-line-end={i} className="area-line-end"
        aria-label={i===0?'直线起点':'直线终点'} style={{left:(p.x*100)+'%',top:(p.y*100)+'%'}}/>)}
    {(tool==='privacy'?displayed:editor.redactions).map((mark,i)=>{const box=rectOf(mark);return <span key={i} className="area-box redaction" data-move={tool==='privacy'?i:undefined} style={{left:box.x*100+'%',top:box.y*100+'%',width:box.width*100+'%',height:box.height*100+'%',
      pointerEvents:tool==='privacy'&&editor.replace===null?'auto':'none',cursor:'move'}}/>;})}
    {scanBox&&<span aria-hidden="true" style={{position:'absolute',pointerEvents:'none',border:'2px dashed #ffbd39',background:'#ffbd391c',
      left:scanBox.x*100+'%',top:scanBox.y*100+'%',width:scanBox.width*100+'%',height:scanBox.height*100+'%'}}/>}
    {tool==='privacy'&&editor.textReview?.items.map((c,i)=><span key={'text'+i} aria-hidden="true"
      style={{position:'absolute',pointerEvents:'none',border:'2px dashed '+(editor.textReview!.selected.includes(i)?'#ffbd39':'#aaa'),
        color:'white',textShadow:'0 1px 3px black',left:c.x*100+'%',top:c.y*100+'%',width:c.width*100+'%',height:c.height*100+'%'}}>{i+1}</span>)}
    {tool==='privacy'&&editor.pickFaces&&editor.replace===null&&faces.map((face,i)=>{
      const mark=faceMark(face),selected=editor.marks.some(m=>equal([m],[mark]));
      if(selected)return null;
      return <button type="button" key={i} className="person-box privacy-face" aria-label={'遮挡画面中的人脸 '+(i+1)}
        style={{left:face.x*100+'%',top:face.y*100+'%',width:face.width*100+'%',height:face.height*100+'%'}}
        disabled={!editor.ready||busy||editor.conflict} onPointerDown={e=>e.stopPropagation()} onClick={e=>{e.stopPropagation();editor.add(mark);}}><span>人脸 {i+1}</span></button>;
    })}
  </div>;
}

function WaistExtent({mark,w,h}:{mark:AreaMark;w:number;h:number}){
  const height=(spanAt(mark,mark.end??100).y-spanAt(mark,mark.begin??0).y)*h;
  const radius=(mark.radius??0)*Math.min(w,h);
  const verticalLimit=height*(mark.kind.endsWith('EdgeSpan')?.134:.084);
  const peak=height<2||radius<1?0:Math.min(radius*.167,verticalLimit)*(mark.amount??0)/100;
  return <small className="waist-extent">可用段 {Math.round(height)} px · 单侧位移上限 {peak.toFixed(1)} px
    {verticalLimit<radius*.167&&<span>收束段较短，加宽画笔也不会多收。只在衣缘清晰处延长。</span>}
  </small>;
}

export function AreaPanel({editor,tool,busy,close,save,faces,detect,detecting,faceError,w,h}:{w:number;h:number;editor:Editor;tool:AreaTool;busy:boolean;close:()=>void;save:()=>void;
  faces:FaceRect[];detect?:()=>void;detecting:boolean;faceError:string}){
  const {unbounded}=editor;
  const privacy=tool==='privacy';const labels:Record<AreaMark['kind'],string>={redactRect:'遮挡',protectRect:'保护框',garmentRect:'服装结构框',guardPaint:'补保护',guardErase:'擦保护',guardLine:'直线保护',guardRail:'整根栏杆',waistLeft:'画面左衣缘',waistRight:'画面右衣缘',waistLeftCloth:'画面左衣缘',waistRightCloth:'画面右衣缘',waistLeftFlow:'画面左衣缘',waistRightFlow:'画面右衣缘',waistLeftWrist:'画面左衣缘',waistRightWrist:'画面右衣缘',waistLeftEdgeSpan:'画面左衣缘',waistRightEdgeSpan:'画面右衣缘',waistLeftSpan:'画面左衣缘',waistRightSpan:'画面右衣缘',waistLeftPin:'画面左衣缘',waistRightPin:'画面右衣缘',railShadow:'栏旁阴影',railShadowFit:'自动跟踪的栏旁阴影',shoulderLevel:'双肩端点'};
  const face=tool==='faceGuard',waist=tool==='waist',shoulders=tool==='shoulders';
  return <section className="area-panel"><h2 className="body-title">{privacy?'隐私遮挡':face?'五官形变保护':shoulders?'证件照上身校平':waist?'手选可见衣缘':'文字与直线保护'}</h2>
    <p className="local-hint">{privacy?'在原片上拖框遮住姓名、工牌或人脸。拖动黑框可挪动位置。应用后，遮挡会写进成品。':face?
      '放大原片，沿眼镜框、鼻环、露出的牙齿或遮住脸的物体涂抹。青色范围在调整五官和脸形时保持原位，仍可调色。':shoulders?'从画面左肩外缘横划到右肩同一解剖位置。两侧同时趋向同高，拖动强度预览。请避开厚垫肩、肩带与抬手姿势。':waist?'选择画面左侧或右侧，沿露出的衣缘上下描一笔。每侧向内收束，可单独调强度。两侧都被遮挡时请保留原样。':
      '在原片上框住标题或门框，青色区域在人体美型时保持原位。可用画笔补边或擦开重叠的肩部。'}</p>
    {privacy&&<><button className="secondary small" disabled={busy||!editor.ready||editor.textReview?.busy||editor.conflict} onClick={()=>void editor.scanText()}>识别手机号和邮箱</button>
      <button className="secondary small" disabled={busy||!editor.ready||editor.textReview?.busy||editor.conflict}
        aria-pressed={editor.textRegion} onClick={editor.selectTextRegion}>{editor.textRegion?'取消框选':'框选复查小字'}</button>
      {editor.textRegion&&<p className="local-hint" role="status">拖框选中一两行手机号或邮箱，四周留一点空白。松手后仅在本机识别，确认后再加入遮挡。</p>}
      {editor.textReview&&<div className="local-section"><p role="status">{editor.textReview.message}</p>
        {editor.textReview.items.map((c,i)=><label key={i} className="area-row"><input type="checkbox" checked={editor.textReview!.selected.includes(i)} onChange={()=>editor.toggleText(i)}/>{i+1} · {c.kind==='email'?'邮箱':'手机号'}</label>)}
        {!!editor.textReview.items.length&&<button disabled={!editor.textReview.selected.length||busy} onClick={editor.acceptText}>加入遮挡草稿</button>}
        <button onClick={editor.dismissText}>关闭文字候选</button></div>}</>}
    {privacy&&(detect||faces.length>0)&&<><button className="secondary small" disabled={busy||!editor.ready||detecting||editor.conflict}
      aria-pressed={editor.pickFaces} onClick={()=>{editor.setPreview(false);editor.setPickFaces(!editor.pickFaces);if(!editor.pickFaces&&!faces.length)detect?.();}}>点选人脸遮挡</button>
      {editor.pickFaces&&<p role="status">{detecting?'正在本机检测人脸…':faceError||(!faces.length?'未找到可选人脸，可手动画框。':'点击画面上的人脸框。遗漏的人脸可手动画框。')}</p>}</>}
    {waist&&<div className="area-actions">{(['waistLeft','waistRight'] as const).map(k=><button key={k} disabled={busy||!editor.ready} aria-pressed={editor.guardTool===k} onClick={()=>editor.pickGuard(k)}>{labels[k]}</button>)}</div>}
    {!privacy&&!waist&&!shoulders&&<><div className="area-actions">{(['protectRect','guardPaint','guardErase'] as GuardTool[]).map(kind=><button key={kind} aria-pressed={editor.guardTool===kind&&!editor.anchor} disabled={busy||!editor.ready} onClick={()=>editor.pickGuard(kind)}>{kind==='protectRect'?'画保护框':labels[kind]}</button>)}</div>
      {face&&editor.lineSupport&&<>
        <div className="area-actions">{(['mouthCorner','lipEdge','eyeCorner'] as const).map((item,i)=>
          <button key={item} type="button" aria-pressed={editor.anchor===item} disabled={busy||!editor.ready||editor.conflict}
            onClick={()=>editor.pickAnchor(item)}>{['固定嘴角','贴合唇线','固定眼角'][i]}</button>)}</div>
        {editor.anchor&&<p className="local-hint" role="status">{editor.finding?'正在定位可见轮廓…':editor.anchor==='lipEdge'?'沿可见唇缘拖一小段，或单击固定附近唇线。请避开遮挡。':editor.anchor==='eyeCorner'?'点选要固定的内眼角或外眼角。':'点选要固定的一侧嘴角，另一侧仍可调整。'}</p>}
        {editor.anchor&&editor.anchor!=='eyeCorner'&&<label className="area-actions"><input type="checkbox" checked={editor.holdOpening}
          onChange={e=>editor.setHoldOpening(e.target.checked)} disabled={editor.finding}/>同时保持口腔开合，另加一笔</label>}
        {editor.anchorEdit&&<div className="local-section">
          <small>拖动圆点或用方向键修正位置。保存后按补保护笔迹保留。</small>
          <div className="area-actions"><button type="button" disabled={busy||editor.conflict} onClick={()=>{const p=editor.anchorEdit!;editor.move(p.index,p.original);}}>恢复初始落点</button>
          <button type="button" disabled={busy} onClick={()=>editor.pickAnchor(null)}>结束微调</button></div>
        </div>}
      </>}
      {!face&&<button aria-pressed={editor.guardTool==='garmentRect'} disabled={busy||!editor.ready} onClick={()=>editor.pickGuard('garmentRect')}>固定图案、拉链或腰扣</button>}
      {editor.guardTool==='garmentRect'&&<small>框住完整图案或配件。框内保持原位，框外浅色带平滑过渡。</small>}
      {editor.lineSupport&&<div className="area-actions"><button type="button" aria-pressed={editor.guardTool==='guardLine'&&!editor.acrossRail&&!editor.traceShadow} disabled={busy||!editor.ready} onClick={()=>editor.pickGuard('guardLine')}>点选门框或栏杆</button>
        <button type="button" aria-pressed={editor.guardTool==='guardLine'&&editor.acrossRail} disabled={busy||!editor.ready} onClick={()=>editor.pickGuard('guardLine',true)}>横划栏杆宽度</button></div>}
      {face&&editor.lineSupport&&editor.marks.some(isLine)&&<button disabled={busy||!editor.ready} aria-pressed={editor.traceShadow} onClick={()=>editor.pickGuard('guardLine',false,true)}>点选并跟踪栏旁阴影</button>}
      {face&&editor.lineSupport&&<button disabled={busy||!editor.ready} aria-pressed={editor.guardTool==='railShadow'} onClick={()=>{editor.pickGuard('railShadow');editor.setRadius(.011);}}>保留栏旁阴影</button>}
      {editor.guardTool==='railShadow'&&<p role="status">沿原片上贴栏的暗带描一笔，再预览收颌。请避开嘴唇和眼睛。</p>}
      {editor.guardTool==='guardLine'&&<p role="status">{editor.finding?'正在沿直边定位…':editor.traceShadow?'点已标栏杆旁的暗带中段。':editor.acrossRail?'从栏杆的一侧直边横划到另一侧。遇到双栏，各划一次，预览下颌和栏边。':'点可见直边的中段。端点会为交界处的衣料留出余量，可再拖动端点修正。'}</p>}
      {editor.guardTool==='guardLine'&&editor.lineIndex!==null&&isLine(editor.marks[editor.lineIndex])&&<label className="area-radius">保护线宽度 <input aria-label="保护线宽度" type="range" min={.0005} max={.05} step={.00025} value={editor.marks[editor.lineIndex].radius??.003} onChange={e=>editor.move(editor.lineIndex!,{...editor.marks[editor.lineIndex!],radius:Number(e.target.value)})}/></label>}
      {!editor.anchor&&(editor.guardTool==='guardPaint'||editor.guardTool==='guardErase'||editor.guardTool==='railShadow')&&<label className="area-radius">笔刷半径 <input aria-label="保护笔半径" type="range" min={face?.0005:.003} max={face?.06:.18} step={face?.0005:.001} value={editor.radius} onChange={e=>editor.setRadius(Number(e.target.value))}/></label>}</>}
    {editor.error?<p role="alert">{editor.error} <button onClick={editor.retry}>重读选区</button></p>:!editor.ready?<p role="status">正在读取选区…</p>:null}
    {editor.conflict&&<p role="alert">这张照片的选区已经改变。请点“撤回草稿”载入当前版本。</p>}
    {editor.marks.map((m,i)=><div className="area-row" key={i}><span>{labels[m.kind]} {i+1}</span>
      {isWaist(m.kind)&&!m.kind.endsWith('Span')&&<label><input type="checkbox" checked={m.kind.endsWith('Cloth')||m.kind.endsWith('Flow')||(m.kind.endsWith('Wrist')||m.kind.endsWith('Pin'))} disabled={busy||editor.conflict} onChange={e=>{const left=m.kind.startsWith('waistLeft');editor.move(i,{...m,kind:e.target.checked?(left?'waistLeftCloth':'waistRightCloth'):(left?'waistLeft':'waistRight')});}}/>沿衣料边界保护贴臂</label>}
      {isWaist(m.kind)&&(m.kind.endsWith('Cloth')||m.kind.endsWith('Flow')||(m.kind.endsWith('Wrist')||m.kind.endsWith('Pin')))&&<label><input type="checkbox" checked={m.kind.endsWith('Flow')||(m.kind.endsWith('Wrist')||m.kind.endsWith('Pin'))} disabled={busy||editor.conflict} onChange={e=>{
        const left=m.kind.startsWith('waistLeft');
        editor.move(i,{...m,kind:e.target.checked?(left?'waistLeftFlow':'waistRightFlow'):(left?'waistLeftCloth':'waistRightCloth')});
      }}/>平滑整段衣缘</label>}
      {isWaist(m.kind)&&(m.kind.endsWith('Flow')||(m.kind.endsWith('Wrist')||m.kind.endsWith('Pin')))&&<label><input type="checkbox" checked={(m.kind.endsWith('Wrist')||m.kind.endsWith('Pin'))} disabled={busy||editor.conflict} onChange={e=>{
        const left=m.kind.startsWith('waistLeft');
        editor.move(i,{...m,kind:e.target.checked?(left?'waistLeftWrist':'waistRightWrist'):(left?'waistLeftFlow':'waistRightFlow')});
      }}/>保护外侧手腕和直线</label>}
      {isWaist(m.kind)&&(m.kind.endsWith('Wrist')||m.kind.endsWith('Pin'))&&<label><input type="checkbox" checked={m.kind.endsWith('Pin')} disabled={busy||editor.conflict} onChange={e=>{
        const left=m.kind.startsWith('waistLeft');
        editor.move(i,{...m,kind:e.target.checked?(left?'waistLeftPin':'waistRightPin'):(left?'waistLeftWrist':'waistRightWrist')});
      }}/>固定外侧袖口与邻人</label>}
      {isWaist(m.kind)&&<label><input type="checkbox" checked={m.kind.endsWith('Span')} disabled={busy||editor.conflict} onChange={e=>{
        const left=m.kind.startsWith('waistLeft');
        if(e.target.checked)unbounded.current.set(m.points,m.kind);
        const restore=unbounded.current.get(m.points)??(left?'waistLeftPin':'waistRightPin');
        editor.move(i,e.target.checked?{...m,kind:left?'waistLeftSpan':'waistRightSpan',begin:0,end:100,margin:m.kind.endsWith('Pin')?6:35}:{...m,kind:restore});
      }}/>限定收束范围</label>}
      {isWaist(m.kind)&&!m.kind.endsWith('EdgeSpan')&&<small>启用限定范围和跟随衣缘后，可检查分段建议。</small>}
      {m.kind.endsWith('Span')&&<div className="waist-reach">
        <label><input type="checkbox" style={{width:'auto',flex:'0 0 auto'}} checked={m.kind.endsWith('EdgeSpan')} disabled={busy||editor.conflict} onChange={e=>{
          const left=m.kind.startsWith('waistLeft');
          editor.move(i,{...m,kind:e.target.checked?(left?'waistLeftEdgeSpan':'waistRightEdgeSpan'):(left?'waistLeftSpan':'waistRightSpan')});
        }}/>跟随衣缘</label>
        {m.kind.endsWith('EdgeSpan')&&<small>沿连续的明暗边收束。遇到平行格纹或两层衣物时，请预览后选择。</small>}
        <WaistExtent mark={m} w={w} h={h}/>
        {m.kind.endsWith('EdgeSpan')&&<SectionControls editor={editor} mark={m} index={i} disabled={busy||editor.conflict}/>}
        <small>上下拖动绿点和橙点。橙点下方不变，浅绿色为影响范围。</small>
        {(['begin','end','margin'] as const).map((key,j)=>{
          const title=['收束起点','收束止点','外侧余量'][j];
          return <label key={key}>{title}<output>{m[key]}%</output>
            <input type="range" aria-label={title+' '+(i+1)} disabled={busy||editor.conflict} min={key==='end'?(m.begin??0)+10:0}
              max={key==='begin'?(m.end??100)-10:key==='end'?100:60} step={1} value={m[key]} onChange={e=>editor.move(i,{...m,[key]:Number(e.target.value)})}/></label>;
        })}
        <div>{[4,24,44].map((margin,j)=><button type="button" key={margin} disabled={busy||editor.conflict} aria-pressed={m.margin===margin} onClick={()=>editor.move(i,{...m,margin})}>{['贴腕','常规','格纹'][j]}</button>)}</div>
        <small>外侧余量按半径计算。贴腕时减小，衣边拉丝时增加。</small>
      </div>}
      {m.kind.endsWith('Pin')&&<p>沿衣缘偏外侧画，袖口前收笔。若出现双边，请重画或缩小半径。</p>}
      {isWaist(m.kind)&&<div className="waist-reach">
        <label>影响半径 <output>{((m.radius??.065)*100).toFixed(1)}%</output>
          <input aria-label={'衣缘影响半径 '+(i+1)} type="range" min={.003} max={.18} step={.001} value={m.radius??.065}
            disabled={busy||editor.conflict} onChange={e=>editor.move(i,{...m,radius:Number(e.target.value)})}/></label>
        <div>{[.018,.035,.065].map((r,j)=><button type="button" key={r} disabled={busy||editor.conflict}
          aria-pressed={m.radius===r} onClick={()=>editor.move(i,{...m,radius:r})}>{['窄缝','贴袖','标准'][j]}</button>)}</div>
        <small>按照片短边计算。袖口或邻人靠得很近时，先缩小半径，再调强度。</small>
      </div>}
      {(isWaist(m.kind)||m.kind==='shoulderLevel')&&<label className="area-radius">{shoulders?'校平强度':'收束强度'} {m.amount}<input aria-label={(shoulders?'校平强度 ':'收束强度 ')+(i+1)} type="range" min={0} max={100} step={1} value={m.amount??55} disabled={busy||editor.conflict} onChange={e=>editor.move(i,{...m,amount:Number(e.target.value)})}/></label>}
      {face&&m.kind==='guardPaint'&&editor.lineSupport&&<button type="button" disabled={busy||editor.conflict} aria-pressed={editor.anchorEdit?.index===i} onClick={()=>editor.pickAnchor(null,i)}>微调位置</button>}
      {face&&editor.anchorEdit?.index===i&&m.kind==='guardPaint'&&<label className="area-radius">固定半径
        <input aria-label="固定半径" type="range" min={.0005} max={.06} step={.0005} value={m.radius??.007}
          disabled={busy||editor.conflict} onChange={e=>editor.move(i,{...m,radius:Number(e.target.value)})}/></label>}
      {isLine(m)&&<button disabled={busy||editor.conflict} aria-pressed={editor.lineIndex===i} onClick={()=>editor.editLine(i)}>修正端点</button>}
      {m.kind==='garmentRect'&&<div className="waist-reach">
        <label>框外过渡<output>{((m.radius??.015)*100).toFixed(1)}%</output>
          <input type="range" aria-label={'框外过渡 '+(i+1)} min={.003} max={.06} step={.001} value={m.radius??.015}
            disabled={busy||editor.conflict} onChange={e=>editor.move(i,{...m,radius:Number(e.target.value)})}/></label>
        <small>按照片短边计算。衣料接缝过硬时，扩大过渡范围。</small>
      </div>}
      {(m.kind==='redactRect'||m.kind==='protectRect'||m.kind==='garmentRect')&&<button disabled={busy||editor.conflict} aria-pressed={editor.replace===i} onClick={()=>editor.replaceAt(i)}>重画</button>}
      <button disabled={busy||editor.conflict} aria-label={'移除'+labels[m.kind]+' '+(i+1)} onClick={()=>editor.remove(i)}>移除</button></div>)}
    {editor.replace!==null&&<p role="status">拖出新框，替换第 {editor.replace+1} 处{privacy?'遮挡':'保护范围'}。</p>}
    <div className="area-actions"><button disabled={!editor.ready||busy||editor.conflict} onClick={()=>editor.setPreview(!editor.preview)}>{editor.preview?'回到原片定位':'预览成品'}</button>
      <button disabled={!editor.dirty||busy} onClick={editor.reset}>撤回草稿</button>
      <button className="primary" disabled={!editor.ready||!editor.dirty||busy||editor.conflict} onClick={save}>{privacy?'应用遮挡':shoulders?'应用肩线校平':waist?'应用衣缘收束':'应用保护范围'}</button>
      <button onClick={close} disabled={busy}>{privacy?'返回调色':face?'返回人像':'返回人体美型'}</button></div>
  </section>;
}
