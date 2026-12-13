import React,{useContext,useEffect,useRef,useState} from 'react';
import {Icon} from './icons';
import {BodyPerson,Preview,Snapshot,invoke,messageOf} from './model';
import {decodeBodyInput} from './body-detector';
import {detectPortraits} from './portrait-detector';
import {PortraitSpotDialog} from './portrait-spots';
import {StrandEditor} from './strand-editor';
import {HairColourEditor} from './hair-colour-editor';
import {PortraitKeepDialog} from './portrait-keep';
import {LandmarkEditor} from './portrait-landmarks';
import {PeopleChoices,usePeople} from './people';
import {PersonSearchContext,PersonSearchControls,OutlineItem} from './person-search';
import {findProfileOutlines} from './profile-outlines';
import {loadFaceSkinReader,MaskBox} from './mask-detector';
import {VisionModelStatus} from './vision-model';
export function PupilMarkers({points}:{points:([number,number]|[])[]}){
  return <div className="pupil-markers" role="group" aria-label="原片双眼定位">
    {points.map(([x,y],i)=>x!==undefined&&y!==undefined&&<span key={i} className="pupil-marker" role="img" aria-label={i===0?'原图左眼定位':'原图右眼定位'}
      style={{left:x*100+'%',top:y*100+'%'}}><i aria-hidden="true"/><b aria-hidden="true">{i===0?'原图左':'原图右'}</b></span>)}
  </div>;
}
export function PortraitPanel({allowUndo,undoLast,openExport,id,revision,onSaved,people,selected,disabled,searching,boxes,showBoxes,pupils,showPupils,openGuard,focus,restore,image,redEye}:{
  allowUndo:boolean;undoLast:()=>void;openExport:()=>void;
  people:BodyPerson[];selected?:number;disabled:boolean;searching:boolean;
  id:string;revision:number;onSaved:(snapshot:Snapshot)=>void;boxes:boolean;showBoxes:(enabled:boolean)=>void;
  pupils:boolean;showPupils?:(enabled:boolean)=>void;
  openGuard?:()=>void;focus:()=>void;restore:()=>void;image?:Preview;redEye?:()=>void;
}){
  const [phase,setPhase]=useState<'idle'|'landmarks'|'outlines'|'saving'>('idle'),[error,setError]=useState('');
  const busy=phase!=='idle';
  const [candidates,setCandidates]=useState<OutlineItem[]|null>(null);
  const [moreScales,setMoreScales]=useState(false);
  const quickImage=useRef<{encoded:string;image:HTMLImageElement}|null>(null);
  const remaining=useRef<{id:string;revision:number;boxes:OutlineItem[]}|null>(null);
  const search=useContext(PersonSearchContext)!;
  const [modelReady,setModelReady]=useState(false);
  const [locating,setLocating]=useState(false);
  const [spotBase,setSpotBase]=useState<{key:string;keep:boolean}|null>(null);
  const [keepBase,setKeepBase]=useState('');
  const [locatorBase,setLocatorBase]=useState('');
  const [strandBase,setStrandBase]=useState('');
  const [hairColourBase,setHairColourBase]=useState('');
  const persons=usePeople(),faceCount=persons.visible.filter(p=>p.face).length;
  const spotKey=id+'/'+revision+'/'+selected;
  const live=useRef({id,revision,mounted:true});live.current.id=id;live.current.revision=revision;
  const sequence=useRef(0);
  useEffect(()=>{live.current.mounted=true;return ()=>{live.current.mounted=false;sequence.current++;};},[]);
  useEffect(()=>{
    sequence.current++;setError('');setPhase('idle');setMoreScales(false);quickImage.current=null;
    const next=remaining.current;
    setCandidates(next?.id===id&&next.revision===revision?next.boxes:null);remaining.current=null;
  },[id,revision]);
  function stop(){sequence.current++;setPhase('idle');}
  async function recognize(outlinesOnly=false){
    if(busy||disabled)return;
    const seq=++sequence.current;
    const matches=()=>seq===sequence.current&&live.current.mounted&&live.current.id===id&&live.current.revision===revision;
    setPhase(outlinesOnly?'outlines':'landmarks');setError('');setCandidates(null);
    try{
      // Warm the local segmenter while WIC prepares the orientation-correct
      // detector input. Do not open it merely because a photo is selected.
      if(!outlinesOnly)void loadFaceSkinReader().catch(()=>{});
      const input=await invoke<{image:string;token:string}>('portraitInput',{id,revision});
      if(!matches())return;
      const previous=quickImage.current;
      const image=previous?.encoded===input.image?previous.image:await decodeBodyInput(input.image);
      if(!matches())return;
      if(!outlinesOnly){
        const result=await detectPortraits(image,true,async box=>{
          if(!matches())throw Error('识别已取消。');
          const crop=await invoke<{token:string;image:string;box:MaskBox}>('personRegionInput',{id,revision,box});
          try{return {box:crop.box,image:await decodeBodyInput(crop.image)};}
          finally{void invoke('personRegionCancel',{id,token:crop.token}).catch(()=>{});}
        },matches);
        if(!matches())return;
        if(result.meshes.length){
          setPhase('saving');
          const saved=await invoke<Snapshot>('portraitSave',{id,revision,token:input.token,result,
            preserveSelection:!!persons.active||persons.hidden.length>0});
          if(matches()){
            const boxes=result.reviewBoxes?.map((box,i)=>({number:i+1,box,overlap:true}));
            if(boxes?.length&&saved.document){
              adjusted.current.clear();setLocating(true);
              if(saved.document.revision!==revision)remaining.current={id,revision:saved.document.revision,boxes};
              else setCandidates(boxes);
            }
            onSaved(saved);
          }
          return;
        }
      }
      setPhase('outlines');
      if(Math.min(image.naturalWidth,image.naturalHeight)<256)quickImage.current={encoded:input.image,image};
      let found:MaskBox[];
      try{found=await findProfileOutlines(image,matches,outlinesOnly);}
      catch{throw Error('侧脸范围模型不可用，请手动补选人脸。');}
      if(!matches())return;
      const existing=persons.all.map(p=>p.face?.box??p.manual?.box).filter((b):b is MaskBox=>!!b);
      const missing=found.filter(b=>!existing.some(other=>{
        const w=Math.max(0,Math.min(other.x+other.w,b.x+b.w)-Math.max(b.x,other.x));
        const h=Math.max(0,Math.min(other.y+other.h,b.y+b.h)-Math.max(b.y,other.y));
        return w*h>.4*Math.min(b.w*b.h,other.w*other.h);
      }));
      adjusted.current.clear();setCandidates(missing.map((box,i)=>({number:i+1,box})));
      setMoreScales(!outlinesOnly&&Math.min(image.naturalWidth,image.naturalHeight)<256);
      if(!missing.length)setError('没有检测到清晰的新面部范围。可点选或手动框住漏检的人脸。');
    }catch(e){if(matches())setError(messageOf(e));}
    finally{if(matches())setPhase('idle');}
  }
  const adjusted=useRef(new Map<number,MaskBox>());
  useEffect(()=>{adjusted.current.clear();},[id,revision]);
  function review(items:OutlineItem[],chosen:OutlineItem){
    if(disabled||busy||search.active?.phase==='saving')return;
    const latest=(item:OutlineItem)=>({...item,box:adjusted.current.get(item.number)??item.box});
    const rest=()=>items.filter(item=>item.number!==chosen.number).map(latest);
    search.suggest(latest(chosen).box,nextRevision=>{
      remaining.current={id,revision:nextRevision,boxes:rest()};
      if(rest().length)setLocating(true);
    },{items:items.map(latest),selected:chosen.number,choose:item=>review(items,item),update:box=>{
      adjusted.current.set(chosen.number,box);
      setCandidates(items.map(latest));
    },skip:()=>{
      const next=rest();setCandidates(next);
      if(next.length)review(next,next[0]);else search.cancel();
    }});
  }
  const inactive=disabled||busy||searching;
  const showLocator=selected===undefined||locating||busy||searching||!modelReady||!!error;
  const currentFace=selected===undefined?undefined:people[selected];
  const has=(suffix:string)=>!!currentFace?.available.includes('portrait_p'+(currentFace.index+1)+'_'+suffix);
  const canRepair=has('smooth');
  const incomplete=currentFace&&!currentFace.croppedForehead&&currentFace.imagePupils?.some(p=>!p.length);
  const anyPupil=currentFace?.imagePupils?.some(p=>p.length);
  const limitedParts=incomplete&&!canRepair&&anyPupil;
  return <section className="local-section portrait-detection">
    <div className="portrait-choice-head">
      <b>分人脸精修</b>
      {selected!==undefined&&<button type="button" className="face-locate-toggle" disabled={inactive}
        aria-expanded={showLocator} onClick={()=>setLocating(v=>!v)}>检测与补选<Icon name="chevron" size={12}/></button>}
      {selected!==undefined&&<button type="button" className="face-focus" disabled={inactive} onClick={focus}>
        <Icon name="target" size={14}/>放大当前人脸
      </button>}
    </div>
    <PeopleChoices view="face" disabled={inactive} manage image={image}/>
    {(busy||selected===undefined)&&<p role="status">{phase==='saving'?'正在保存定位…':phase==='outlines'?'正在查找侧脸和画面边缘的人脸…':busy?'正在本机定位五官…':
      faceCount?'已识别人脸，点选人物即可精修。':people.length?'此照片中已定位的人脸均已忽略。':'检测照片中的人脸后，可单独调整肤质与五官。'}</p>}
    {people.length>0&&<div className="face-overlays">
      <label className="portrait-box-toggle"><input type="checkbox" checked={boxes} onChange={e=>showBoxes(e.target.checked)}/>显示人脸框</label>
      {showPupils&&<label className="portrait-box-toggle"><input type="checkbox" checked={pupils} disabled={searching} onChange={e=>showPupils(e.target.checked)}/>核对双眼定位</label>}
    </div>}
    {selected!==undefined&&people[selected]?.croppedForehead&&<p role="status">额头超出画面，已定位到完整口腔。可调整牙齿美白、去黄和齿色均匀。</p>}
    {incomplete&&(currentFace.available.length===0?
      <p role="status">没有可核对的五官。请补选人脸，或在局部工具中手绘可见部位。</p>:
      limitedParts?<p role="status" className="visible-parts">
        <b>{has('left_eye_size')?'画面左眼可调':'画面右眼可调'}</b>
        {has('nose_width')&&<span>鼻翼</span>}{has('mouth_width')&&<span>唇形</span>}{has('teeth')&&<span>牙齿</span>}
        <small>{[!has('nose_width')&&'鼻翼',!has('mouth_width')&&'唇形'].filter(Boolean).join('、')||'未核实的部位'}定位不明确，已暂停自动调整，可手绘修正。</small>
      </p>:<p role="status">部分眼部缺少可核对的纹理，已暂停对应眼形调整。可调节其余可见部位。</p>)}
    {pupils&&<p>请核对准星是否落在可见的瞳孔中心。位置不准时，可框选补检人物或忽略当前人物。</p>}
    {selected!==undefined&&people[selected]?.croppedCheek&&<p>一侧脸缘超出取景范围。收下颌只作用于轮廓完整的一侧。</p>}
    <div className="portrait-locate" hidden={!showLocator}>
      <VisionModelStatus onReady={setModelReady}/>
      <button type="button" className={people.length?"secondary small":"primary small"} onClick={()=>void recognize()} disabled={disabled||busy||searching||!modelReady}>
        {people.length?'重新检测人脸':'检测人脸'}</button>
      {(persons.all.length>0||moreScales)&&<button className="secondary small" type="button" disabled={disabled||busy||searching} onClick={()=>void recognize(true)}>查找遗漏侧脸</button>}
      {phase==='landmarks'&&<button className="text-button" type="button" onClick={stop}>停止检测</button>}
      {phase==='outlines'&&<button className="text-button" type="button" onClick={stop}>停止查找</button>}
      {candidates&&<div className="profile-suggestions" data-ready="true" data-count={candidates.length}>
        {candidates.length>0&&<><p>{'overlap' in candidates[0]?'发现与单眼重叠的疑似人脸，未自动新增。请在原图核对。':'选一处范围，在原图上核对。'}</p><div className="segment-actions">
          {candidates.map(item=><button key={item.number} type="button" className="secondary small" data-profile-box={JSON.stringify(item.box)}
            aria-pressed={search.active?.outline?.selected===item.number}
            disabled={disabled||busy||search.active?.phase==='saving'} onClick={()=>review(candidates,item)}>{('overlap' in item?'核对重叠范围 ':'核对侧脸范围 ')+item.number}</button>)}</div></>}
      </div>}
      <PersonSearchControls disabled={disabled||busy}/>
    </div>
    {error&&<p className="field-error" role="alert">{error}</p>}
    <details className="portrait-guide">
      <summary>第一次修人像</summary>
      <p>先检测，选中一张脸。可用「核对双眼定位」检查瞳孔，挡住的眼睛不要强行放大。</p>
      <div><svg aria-hidden="true" viewBox="0 0 52 48">
        <circle cx="25" cy="23" r="20" fill="#dbad93"/><circle cx="21" cy="19" r="3" fill="#71483c"/>
        <circle cx="28" cy="32" r="1.6" fill="#a4624e"/><circle cx="35" cy="23" r="2" fill="#97503e"/>
        <circle cx="21" cy="19" r="8" stroke="#115d46" strokeWidth="2" fill="none"/></svg>
        <section><button type="button" disabled={!canRepair||inactive} onClick={()=>setSpotBase({key:spotKey,keep:true})}>圈出要保留的痣</button>
          <p>用绿色保留点标记。若周围有一圈颜色，试试「保留点外沿过渡」。</p></section>
      </div>
      <div><svg aria-hidden="true" viewBox="0 0 52 48">
        <path d="M3 9 Q10 31 24 33 L45 41" fill="none" stroke="#d4a18c" strokeWidth="9" strokeLinecap="round"/>
        <ellipse cx="24" cy="21" rx="9" ry="18" stroke="#b9e4ce" strokeWidth="3" fill="none"/>
        <path d="M13 8 L15 32" stroke="#eab573" strokeWidth="4" strokeLinecap="round"/></svg>
        <section><button type="button" disabled={inactive||!openGuard} onClick={openGuard}>固定耳饰或嘴角</button>
          <p>描住必须不动的边缘。保护太宽会限制收颌，撤回最后一笔再画细些。</p></section>
      </div>
      <div><svg aria-hidden="true" viewBox="0 0 52 48" fill="none" stroke="#b9e4ce" strokeWidth="2.5">
        <path d="M4 36 Q12 -10 36 17 Q46 32 21 40" stroke="#968275"/>
        <path d="M11 16 Q16 5 32 14" strokeWidth="4" strokeLinecap="round"/></svg>
        <section><button type="button" disabled={inactive} onClick={()=>setStrandBase(spotKey)}>沿发丝起笔</button>
          <p>沿要去掉的发丝划一小段。检查两端和交叉处，走错方向先改线，再保存。</p></section>
      </div>
      <div><svg aria-hidden="true" viewBox="0 0 52 48" fill="none" stroke="#b9e4ce" strokeWidth="2.5">
        <path d="M15 7 L5 17 L15 27 M6 17 H31 A11 11 0 0 1 31 39 H20"/></svg>
        <section><button type="button" disabled={!allowUndo||inactive} onClick={undoLast}>撤销上一步</button>
          <p>快捷键 Ctrl+Z。只想退一项时，可点滑块旁的参数选项。</p></section>
      </div>
      <div><svg aria-hidden="true" viewBox="0 0 52 48" fill="none" stroke="#b9e4ce" strokeWidth="2.5">
        <path d="M26 31 V5 M16 15 L26 5 L36 15 M7 28 V40 H45 V28"/></svg>
        <section><button type="button" disabled={inactive} onClick={openExport}>检查导出设置</button>
          <p>先在修后检查里放大对照。确认尺寸和文件格式后另存，原片保留。</p></section>
      </div>
    </details>
    <div className="portrait-retouch-tools">
      {(has('eye_width')||has('nose_width')||has('mouth_width'))&&<button type="button" disabled={inactive} onClick={()=>setLocatorBase(spotKey)}><Icon name="target" size={14}/>修正五官定位</button>}
      {canRepair&&<button type="button" disabled={inactive} onClick={()=>setSpotBase({key:spotKey,keep:false})}><Icon name="target" size={14}/>查找小瑕疵</button>}
      {canRepair&&<button type="button" disabled={inactive} onClick={()=>setKeepBase(spotKey)}><Icon name="lock" size={14}/>保留痣和雀斑</button>}
      <button type="button" disabled={inactive} onClick={()=>setStrandBase(spotKey)}><Icon name="brush" size={14}/>沿线修发</button>
      <button type="button" disabled={inactive} onClick={()=>setHairColourBase(spotKey)}><Icon name="palette" size={14}/>局部发色</button>
      {openGuard&&<button type="button" disabled={inactive} onClick={openGuard} title="重新检测后会自动保护眼周细线、鬓发和脸侧饰品。可用保护笔补画或擦除。"><Icon name="lock" size={14}/>五官形变保护</button>}
      {redEye&&<button type="button" disabled={inactive} onClick={redEye}><Icon name="sun" size={14}/>单眼红眼修正</button>}
    </div>
    {persons.active&&<button className="text-button restore-person" disabled={inactive} onClick={restore}><Icon name="reset" size={12}/>只还原所选人物美颜</button>}
    {locatorBase===spotKey&&selected!==undefined&&<LandmarkEditor key={spotKey} id={id} revision={revision} faceIndex={selected}
      close={()=>setLocatorBase('')} onSaved={onSaved}/>}
    {strandBase===spotKey&&<StrandEditor key={spotKey} id={id} revision={revision} close={()=>setStrandBase('')} onSaved={onSaved}/>}
    {hairColourBase===spotKey&&<HairColourEditor key={spotKey} id={id} revision={revision} close={()=>setHairColourBase('')} onSaved={onSaved}/>}
    {keepBase===spotKey&&selected!==undefined&&<PortraitKeepDialog key={spotKey} id={id} revision={revision} faceIndex={selected}
      close={()=>setKeepBase('')} onSaved={onSaved}/>}
    {spotBase?.key===spotKey&&selected!==undefined&&<PortraitSpotDialog initialKeep={spotBase.keep} person={currentFace} key={spotKey} id={id} revision={revision} faceIndex={selected}
      close={()=>setSpotBase(null)} onSaved={onSaved}/>}
  </section>;
}
