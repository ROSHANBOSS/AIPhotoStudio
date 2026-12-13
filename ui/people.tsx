import React,{createContext,useContext,useMemo,useRef,useState} from 'react';
import {BodyPerson,PersonLink,Preview,Snapshot,invoke,messageOf} from './model';
import {displayedPreview} from './preview-source';

export type PeopleView='face'|'body'|'ai'|'mask';
type Box=BodyPerson['box'];
type Person={index:number;manualPair?:boolean;pairMissing?:boolean;body?:BodyPerson;face?:BodyPerson;manual?:{id:string;slot:number;box:Box}};
type Evidence={index:number;box:Box};
type Identity={body?:Evidence;face?:Evidence;maskId?:string};
type Preference={active?:Identity|null;hidden:Identity[]};

export function photoPeople(snapshot:Snapshot|null):Person[]{
  const bodies=snapshot?.bodyPeople??[],faces=snapshot?.portraitPeople??[];
  const links:PersonLink[]=snapshot?.people??[
    ...bodies.map(p=>({index:p.index,bodyIndex:p.index,faceIndex:null})),
    ...faces.map((p,i)=>({index:bodies.length+i,bodyIndex:null,faceIndex:p.index}))];
  return links.map(link=>({index:link.index,manualPair:link.manualPair,pairMissing:link.pairMissing,body:bodies.find(p=>p.index===link.bodyIndex),face:faces.find(p=>p.index===link.faceIndex),
    manual:link.maskId&&link.manualBox&&link.maskSlot?{id:link.maskId,slot:link.maskSlot,box:link.manualBox}:undefined}));
}

function identity(person:Person):Identity{
  const evidence=(p?:BodyPerson)=>p?{index:p.index,box:p.box}:undefined;
  return person.manual?{maskId:person.manual.id}:{body:evidence(person.body),face:evidence(person.face)};
}
function sameEvidence(old:Evidence,current:BodyPerson){
  if(old.index!==current.index||!old.box)return false;
  const a=old.box,b=current.box;
  const w=Math.max(0,Math.min(a.x+a.w,b.x+b.w)-Math.max(a.x,b.x));
  const h=Math.max(0,Math.min(a.y+a.h,b.y+b.h)-Math.max(a.y,b.y));
  return w*h>.55*(a.w*a.h+b.w*b.h-w*h);
}
function matches(id:Identity,p:Person){
  if(id.maskId)return id.maskId===p.manual?.id;
  const comparable=(['face','body'] as const).filter(k=>id?.[k]&&p[k]);
  return comparable.length>0&&comparable.every(k=>sameEvidence(id[k]!,p[k]!));
}
function readPreference(key:string,stored?:string|null):Preference{
  let legacy:string|null=null;
  try{legacy=localStorage.getItem(key);}catch{/* The library preference is also available offline. */}
  for(const raw of [stored,legacy]){
    if(!raw)continue;
    try{
      const value=JSON.parse(raw);
      if(value&&Array.isArray(value.hidden))return {active:value.active,hidden:value.hidden.filter((a:Identity)=>a?.face||a?.body||a?.maskId).slice(0,48)};
    }catch{/* Try the other available preference. */}
  }
  return {hidden:[]};
}
export function usePhotoPeople(snapshot:Snapshot|null,invalidate:()=>void,pair?:(body:number,face:number)=>Promise<void>){
  const key='aiphoto/people/1/'+JSON.stringify([snapshot?.dataRoot,snapshot?.selectedId]);
  const opened=useMemo(()=>readPreference(key,snapshot?.peoplePreference),[key,snapshot?.peoplePreference]);
  const [current,setCurrent]=useState<{key:string;value:Preference}|null>(null);
  const [failure,setFailure]=useState<{key:string;text:string}|null>(null);
  const queue=useRef(Promise.resolve()),sequence=useRef(0);
  const prefs=current?.key===key?current.value:opened;
  const all=useMemo(()=>photoPeople(snapshot),[snapshot]);
  const hidden=all.filter(p=>prefs.hidden.some(id=>matches(id,p)));
  const visible=all.filter(p=>!hidden.includes(p));
  const active=prefs.active===undefined?(visible.length===1?visible[0]:undefined):
    prefs.active===null?undefined:visible.find(p=>matches(prefs.active!,p));
  function save(value:Preference){
    invalidate();setCurrent({key,value});
    try{localStorage.setItem(key,JSON.stringify(value));}catch{/* In-memory selection remains available. */}
    const serial=++sequence.current;setFailure(null);
    if(snapshot?.libraryTools&&snapshot.selectedId){
      const data={id:snapshot.selectedId,preference:JSON.stringify(value)};
      queue.current=queue.current.then(()=>invoke('libraryPeople',data)).then(()=>{},e=>{
        if(serial===sequence.current)setFailure({key,text:messageOf(e)});
      });
    }
  }
  function select(p:Person|undefined){
    save({...prefs,active:p?identity(p):null,hidden:p?prefs.hidden.filter(id=>!matches(id,p)):prefs.hidden});
  }
  return {all,visible,hidden,active,pair:snapshot?.canPairPeople?pair:undefined,revision:snapshot?.document?.revision,settled:()=>queue.current,failure:failure?.key===key?failure.text:'',retry:()=>save(prefs),
    choose:(index:number)=>{if(active?.index!==index)select(visible.find(p=>p.index===index));},
    focus:(next:Snapshot,index:number)=>{const p=photoPeople(next).find(p=>p.index===index);if(p)select(p);},
    ignore:()=>{if(active)save({active:null,hidden:[...prefs.hidden,identity(active)].slice(-48)});},
    restore:(index:number)=>{const p=hidden.find(p=>p.index===index);if(p)select(p);}
  };
}
type Selection=ReturnType<typeof usePhotoPeople>;
export const PeopleContext=createContext<Selection|null>(null);
export const usePeople=()=>useContext(PeopleContext)!;

function nameOf(p:Person,view:PeopleView){
  return (view==='face'&&p.face?'人脸 ':'人物 ')+(p.index+1);
}
// At high zoom, assigning a multi-megabyte data URL separately to every
// person button blocks the main photo. Decode once per immutable preview.
type PortraitSource={main?:HTMLImageElement;ready:Promise<HTMLImageElement>;fallback?:Promise<HTMLImageElement>;users:number};
const portraitSources=new WeakMap<Preview,PortraitSource>();
async function decodedPortrait(image:Preview,main?:HTMLImageElement){
  if(main){
    try{
      await main.decode();
      if(displayedPreview.get(image)===main)return main;
    }catch{/* An interactive frame may have superseded the committed canvas. */}
  }
  const still=new Image();still.crossOrigin="anonymous";still.src=image.image;
  await still.decode();return still;
}
function PersonThumbnail({image,box}:{image:Preview;box:Box}){
  const side=Math.max(1,Math.max(box.w*image.width,box.h*image.height)*1.26);
  const x=(box.x+box.w/2)*image.width;
  const y=(box.y+box.h/2)*image.height;
  const canvas=useRef<HTMLCanvasElement>(null);
  const large=Math.max(image.width,image.height)>1080;
  const size=Math.ceil(28*(window.devicePixelRatio||1));
  React.useLayoutEffect(()=>{
    const ctx=canvas.current?.getContext('2d');
    if(!large||!ctx)return;
    let live=true;
    let entry=portraitSources.get(image);
    if(!entry){
      const main=displayedPreview.get(image);
      entry={main,ready:decodedPortrait(image,main),users:0};
      portraitSources.set(image,entry);
    }
    const source=entry;
    source.users++;
    source.ready.then(async photo=>{
      // A newly mounted button may share the old committed preview while the
      // main image temporarily shows a drag, a split or the original.
      if(live&&photo===source.main&&displayedPreview.get(image)!==photo)
        photo=await (source.fallback??=decodedPortrait(image));
      if(live)ctx.drawImage(photo,x-side/2,y-side/2,side,side,0,0,size,size);
    }).catch(()=>{/* An unavailable crop leaves the button's text visible. */});
    return ()=>{
      live=false;ctx.clearRect(0,0,size,size);
      if(--source.users===0){
        portraitSources.delete(image);
      }
    };
  },[large,image,x,y,side,size]);
  if(large)return <canvas ref={canvas} aria-hidden="true" className="person-thumbnail" width={size} height={size}/>;
  return <span className="person-thumbnail" aria-hidden="true"><img alt="" draggable={false} crossOrigin="anonymous" src={image.image}
    style={{width:image.width/side*100+'%',height:image.height/side*100+'%',left:(.5-x/side)*100+'%',top:(.5-y/side)*100+'%'}}/></span>;
}
function PairEditor({s,disabled,image}:{s:Selection;disabled:boolean;image?:Preview}){
  const target=s.active?.body;
  const [choice,pick]=useState<number|undefined>(undefined);
  if(!target||!s.pair)return null;
  const visible=s.visible.filter(p=>p.face).sort((a,b)=>a.face!.box.x-b.face!.box.x);
  const selected=visible.find(p=>p.face?.index===choice);
  const active=s.active!;
  const displaced=selected?.body&&selected.body.index!==target.index;
  return <details className="person-pair">
    <summary>{active.pairMissing?'人脸定位已变化，重新配对':active.manualPair?active.face?'已手动配对 · 修改':'已分开 · 重新配对':'校正人脸与身体配对'}</summary>
    <p>人物 {active.index+1} 的身体 · {active.face?'当前人脸 '+(active.face.index+1):'未配对'}。选择同一个人的脸，原有滑块分别留在原部位。</p>
    <div role="group" aria-label="选择要配对的人脸" className="person-choices">
      {visible.map(p=><button key={p.face!.index} type="button" disabled={disabled}
        aria-pressed={choice===p.face!.index} onClick={()=>pick(p.face!.index)}>
        {image&&<span className="person-thumb-slot"><PersonThumbnail image={image} box={p.face!.box}/></span>}
        人脸 {p.face!.index+1} · {Math.round((p.face!.box.x+p.face!.box.w/2)*100)}%
      </button>)}
    </div>
    {displaced&&<p role="status">应用后，人物 {selected!.index+1} 将与这张脸分开。不会自动对调另一张脸。</p>}
    {s.hidden.some(p=>p.face)&&<p>已忽略的脸需先恢复才能选择。</p>}
    <div className="people-manage">
      <button type="button" disabled={disabled||!selected||active.face?.index===choice}
        onClick={()=>{if(selected?.face)void s.pair?.(target.index,selected.face.index);}}>应用配对</button>
      {(active.face||active.pairMissing)&&<button type="button" disabled={disabled}
        onClick={()=>void s.pair?.(target.index,-1)}>分开脸和身体</button>}
      {s.all.some(p=>p.manualPair)&&<button type="button" disabled={disabled}
        onClick={()=>void s.pair?.(target.index,-2)}>恢复全部自动配对</button>}
    </div>
  </details>;
}
export function PeopleChoices({view,disabled,manage=false,image}:{view:PeopleView;disabled:boolean;manage?:boolean;image?:Preview}){
  const s=usePeople();
  if(!s.all.length)return null;
  return <div className="people-selection">
    {s.visible.length>0&&<div className="person-choices" role="group" aria-label="选择当前人物" onKeyDown={e=>{
      const dir=e.key==='ArrowLeft'?-1:e.key==='ArrowRight'?1:0;if(!dir||disabled)return;
      const buttons=Array.from(e.currentTarget.querySelectorAll('button'));
      const at=buttons.indexOf(e.target as HTMLButtonElement);if(at<0)return;
      e.preventDefault();e.stopPropagation();const next=(at+buttons.length+dir)%buttons.length;
      s.choose(s.visible[next].index);buttons[next].focus();
    }}>
      {s.visible.map(p=><button type="button" key={p.index} disabled={disabled} aria-pressed={s.active?.index===p.index}
        onClick={()=>s.choose(p.index)}>
          {view==='face'&&p.face&&<span className="person-thumb-slot">{image?<PersonThumbnail image={image} box={p.face.box}/>:null}</span>}
          {nameOf(p,view)}</button>)}</div>}
    {manage&&<div className="people-manage">
      {s.active&&<button className="text-button" type="button" disabled={disabled} onClick={s.ignore}>忽略当前人物</button>}
      {s.hidden.length>0&&<details><summary>已忽略 {s.hidden.length} 人</summary>
        {s.hidden.map(p=><button key={p.index} type="button" className="text-button" disabled={disabled}
          onClick={()=>s.restore(p.index)}>恢复人物 {p.index+1}</button>)}</details>}
    </div>}
    {manage&&(view==='body'||view==='face')&&s.pair&&s.active?.body&&
      <PairEditor key={s.active.index+'-'+s.revision} s={s} disabled={disabled} image={image}/>}
    {s.failure&&<p role="alert">人物选择未存入图库。 <button type="button" onClick={s.retry}>重试保存人物选择</button> {s.failure}</p>}
    {s.active?.manual&&<p>当前人物使用手选人脸蒙版，可在修图助手中提亮。</p>}
    {s.active&&!s.active.manual&&((view==='face'&&!s.active.face)||(view==='body'&&!s.active.body))&&
      <p className="body-scope">人物 {s.active.index+1} 尚未可靠定位{view==='face'?'人脸':'身体'}。可框选这位人物补检。</p>}
  </div>;
}
export function PeopleBoxes({view,disabled,passive=false}:{view:PeopleView;disabled:boolean;passive?:boolean}){
  const s=usePeople();
  const rows=(passive?(s.active?[s.active]:[]):s.visible).map(p=>({p,box:p.manual?.box??((view==='face'||view==='ai')?(p.face||p.body):(p.body||p.face))!.box}));
  rows.sort((a,b)=>b.box.w*b.box.h-a.box.w*a.box.h);
  return <div className={'person-boxes'+(passive?' passive':'')}>{rows.map(({p,box})=>{
    const style={left:box.x*100+'%',top:box.y*100+'%',width:box.w*100+'%',height:box.h*100+'%'};
    const name=nameOf(p,view);
    if(passive)return <div key={p.index} className="person-box picked-person" style={style}><span>{name}</span></div>;
    return <button type="button" key={p.index} className="person-box" aria-pressed={s.active?.index===p.index}
      disabled={disabled} aria-label={'选择画面中的'+name} style={style} onPointerDown={e=>e.stopPropagation()}
      onDoubleClick={e=>e.stopPropagation()} onClick={e=>{e.stopPropagation();s.choose(p.index);}}><span>{name}</span></button>;
  })}</div>;
}
