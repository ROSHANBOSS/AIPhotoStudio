import React,{useContext,useEffect,useRef,useState} from 'react';
import {BodyPerson,Snapshot,invoke,messageOf} from './model';
import {decodeBodyInput} from './body-detector';
import {detectPortraits} from './portrait-detector';
import {PortraitSpotDialog} from './portrait-spots';
import {PortraitKeepDialog} from './portrait-keep';
import {PeopleChoices,usePeople} from './people';
import {PersonSearchContext,PersonSearchControls} from './person-search';
import {findProfileOutlines} from './profile-outlines';
import {MaskBox} from './mask-detector';
import {VisionModelStatus} from './vision-model';
export function PortraitPanel({id,revision,onSaved,people,selected,disabled,searching,boxes,showBoxes}:{
  people:BodyPerson[];selected?:number;disabled:boolean;searching:boolean;
  id:string;revision:number;onSaved:(snapshot:Snapshot)=>void;boxes:boolean;showBoxes:(enabled:boolean)=>void;
}){
  const [phase,setPhase]=useState<'idle'|'landmarks'|'outlines'>('idle'),[error,setError]=useState('');
  const busy=phase!=='idle';
  const [candidates,setCandidates]=useState<MaskBox[]|null>(null);
  const remaining=useRef<{id:string;revision:number;boxes:MaskBox[]}|null>(null);
  const search=useContext(PersonSearchContext)!;
  const [modelReady,setModelReady]=useState(false);
  const [spotBase,setSpotBase]=useState('');
  const [keepBase,setKeepBase]=useState('');
  const persons=usePeople(),faceCount=persons.visible.filter(p=>p.face).length;
  const spotKey=id+'/'+revision+'/'+selected;
  const live=useRef({id,revision,mounted:true});live.current.id=id;live.current.revision=revision;
  const sequence=useRef(0);
  useEffect(()=>{live.current.mounted=true;return ()=>{live.current.mounted=false;sequence.current++;};},[]);
  useEffect(()=>{
    sequence.current++;setError('');setPhase('idle');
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
      const input=await invoke<{image:string;token:string}>('portraitInput',{id,revision});
      if(!matches())return;
      const image=await decodeBodyInput(input.image);
      if(!matches())return;
      if(!outlinesOnly){
        const result=await detectPortraits(image);
        if(!matches())return;
        if(result.meshes.length){
          const saved=await invoke<Snapshot>('portraitSave',{id,revision,token:input.token,result});
          if(matches())onSaved(saved);
          return;
        }
      }
      setPhase('outlines');
      let found:MaskBox[];
      try{found=await findProfileOutlines(image,matches);}
      catch{throw Error('侧脸范围模型不可用，请手动补选人脸。');}
      if(!matches())return;
      const existing=persons.all.map(p=>p.face?.box??p.manual?.box).filter((b):b is MaskBox=>!!b);
      const missing=found.filter(b=>!existing.some(other=>{
        const w=Math.max(0,Math.min(other.x+other.w,b.x+b.w)-Math.max(b.x,other.x));
        const h=Math.max(0,Math.min(other.y+other.h,b.y+b.h)-Math.max(b.y,other.y));
        return w*h>.4*Math.min(b.w*b.h,other.w*other.h);
      }));
      setCandidates(missing);
      if(!missing.length)setError('没有检测到清晰的新面部范围。可点选或手动框住漏检的人脸。');
    }catch(e){if(matches())setError(messageOf(e));}
    finally{if(matches())setPhase('idle');}
  }
  return <section className="local-section portrait-detection"><b>分人脸精修</b>
    <VisionModelStatus onReady={setModelReady}/>
    <p role="status">{phase==='outlines'?'正在查找侧脸和画面边缘的人脸…':busy?'正在本机定位五官…':faceCount>1?'检测到 '+faceCount+' 张脸。点照片上的框或编号，分别调整。':
      faceCount?(selected===undefined?'已识别人脸，点选人物即可精修。':'已选中这张脸。'):people.length?'此照片中已定位的人脸均已忽略。':'检测照片中的人脸后，可单独调整肤质与五官。'}</p>
    <button type="button" className="secondary small" onClick={()=>void recognize()} disabled={disabled||busy||searching||!modelReady}>
      {people.length?'重新检测人脸':'检测人脸'}</button>
    {persons.all.length>0&&<button className="secondary small" type="button" disabled={disabled||busy||searching} onClick={()=>void recognize(true)}>查找遗漏侧脸</button>}
    {phase==='outlines'&&<button className="text-button" type="button" onClick={stop}>停止查找</button>}
    {candidates&&<div className="profile-suggestions" data-ready="true" data-count={candidates.length}>
      {candidates.length>0&&<><p>选一处范围，在原图上核对。</p><div className="segment-actions">
        {candidates.map((b,i)=><button key={i} type="button" className="secondary small" data-profile-box={JSON.stringify(b)}
          disabled={disabled||busy||search.active?.phase==='saving'} onClick={()=>search.suggest(b,nextRevision=>{
            remaining.current={id,revision:nextRevision,boxes:candidates.filter((_,index)=>index!==i)};
          })}>{'核对侧脸范围 '+(i+1)}</button>)}</div></>}
    </div>}
    <PersonSearchControls disabled={disabled||busy}/>
    {people.length>0&&<label className="portrait-box-toggle"><input type="checkbox" checked={boxes} onChange={e=>showBoxes(e.target.checked)}/>显示人脸框</label>}
    {selected!==undefined&&<div className="portrait-mark-tools"><button className="secondary small" type="button" disabled={busy||disabled||searching} onClick={()=>setSpotBase(spotKey)}>查找小瑕疵</button>
      <button className="secondary small" type="button" disabled={busy||disabled||searching} onClick={()=>setKeepBase(spotKey)}>保留痣和雀斑</button></div>}
    {keepBase===spotKey&&selected!==undefined&&<PortraitKeepDialog key={spotKey} id={id} revision={revision} faceIndex={selected}
      close={()=>setKeepBase('')} onSaved={onSaved}/>}
    {spotBase===spotKey&&selected!==undefined&&<PortraitSpotDialog key={spotKey} id={id} revision={revision} faceIndex={selected}
      close={()=>setSpotBase('')} onSaved={onSaved}/>}
    {error&&<p className="field-error" role="alert">{error}</p>}
    <PeopleChoices view="face" disabled={disabled||busy||searching} manage/>
  </section>;
}
