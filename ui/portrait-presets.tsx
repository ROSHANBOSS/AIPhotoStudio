import {ReferenceMakeup} from './reference-makeup';
import {PortraitReview} from './portrait-review';
import {StackNotice,GuardTemplates,cosmetics,makeupKeys,makeupPatch} from './portrait-companion';
import React,{useEffect,useRef,useState} from 'react';
import {BodyPerson,Control,PhotoDocument,Values,invoke,messageOf} from './model';

const textureLook={name:'保纹淡斑与收颌',values:{pigment_dense:90,jaw:80,jaw_neck:40,chin_width:28,jaw_hair_guard:100}} as const;
const softProfile={name:'柔和淡斑与侧颜',values:{pigment_soft:82,jaw_profile:84}} as const;
const lightEyes={name:'淡化眼线与睫毛膏',values:{eyeliner_fade:90,mascara_fade:75}} as const;
const styles=[
  {name:'日常自然',values:{acne_red:34,acne_relief:20,skin_shine:20,eye_circle_color:16,eye_bag_shadow:12,skin_texture_keep:75}},
  {name:'保留年岁与肤质',values:{acne_red:24,skin_shine:16,eye_circle_color:15,skin_texture_keep:95}},
  {name:'逆光自拍',values:{selfie_fill:45,mixed_light_cast:25,eye_circle_color:12,skin_texture_keep:80}},
  {name:'半身肖像',values:{acne_red:25,skin_shine:20,skin_neck_match:42,skin_arm_match:32,eye_circle_color:12,skin_texture_keep:75}},
  textureLook,softProfile,lightEyes,
] as const;
const areas=[
  {name:'肤质与光色',matches:/^(?:light|smooth|even|redness|pigment_|under_eye|acne_|skin_|selfie_|neck_lines|mixed_light_|forehead_lines|smile_lines|eye_circle|eye_bag)/},
  {name:'眼眉',matches:/eye|iris|brow|sclera|mascara/},
  {name:'鼻唇与表情',matches:/nose|lip|mouth|philtrum|smile|teeth|gum|blush|makeup/},
  {name:'脸型与下颌',matches:/cheek|temple|jaw|chin|slim|forehead/},
  {name:'头发',matches:/^hair/},
];
function areaFor(suffix:string){
  if(suffix.startsWith('hair'))return 4;
  if(suffix==='selfie_perspective')return 3;
  return areas.findIndex(area=>area.matches.test(suffix));
}

type Props={draft?:Values;undo:(key:string)=>void;root:string;doc:PhotoDocument;person:BodyPerson;controls:Control[];busy:boolean;preview:(v:Values)=>void;cancel:(v:Values)=>void;
  apply:(v:Values,label:string)=>void;lock:(keys:string[],locked:boolean)=>void};

export function PortraitPresets({draft,root,undo,doc,person,controls,busy,preview,cancel,apply,lock}:Props){
  const [visited,setVisited]=useState(false);
  const [openMakeup,setMakeup]=useState(false);
  const [style,setStyle]=useState(0),[strength,setStrength]=useState(65),[scope,setScope]=useState(-1);
  const [omit,setOmit]=useState<string[]>([]);
  const [showing,setShowing]=useState(false);
  const [saved,setSaved]=useState<{name:string;values:Values}[]>([]),[name,setName]=useState(''),[error,setError]=useState('');
  const choices=[...styles,...saved];
  const exists=useRef(true);
  useEffect(()=>{
    exists.current=true;
    void invoke<{name:string;values:Values}[]>('portraitLooks',{}).then(rows=>{if(exists.current)setSaved(rows);})
      .catch(e=>{if(exists.current)setError(messageOf(e));});
    return ()=>{exists.current=false;};
  },[]);
  const ownPreview=useRef<Values|undefined>(undefined),cancelRef=useRef(cancel);cancelRef.current=cancel;
  useEffect(()=>()=>{if(ownPreview.current)cancelRef.current(ownPreview.current);},[]);
  useEffect(()=>{
    if(ownPreview.current)cancelRef.current(ownPreview.current);
    ownPreview.current=undefined;setShowing(false);setLayers([0,0,0,0]);setReview(false);
  },[doc.revision]);
  useEffect(()=>{
    if(ownPreview.current&&draft!==ownPreview.current){
      ownPreview.current=undefined;setShowing(false);setLayers([0,0,0,0]);
    }
  },[draft]);
  const prefix='portrait_p'+(person.index+1)+'_';
  const available=new Set(person.available),locks=new Set(doc.locks);
  const items=Object.entries(choices[style].values).filter(([suffix])=>available.has(prefix+suffix));
  const [respect,setRespect]=useState(false);
  const [first,setFirst]=useState(-1);
  const baseValues=first<0?{}:patch(first,strength,omit,respect,{});
  const combined=first<0?items:Array.from(new Map([...Object.entries(choices[first].values).filter(([k])=>available.has(prefix+k)),...items]));
  const conflicts=items.filter(([k])=>Object.hasOwn(baseValues,prefix+k)&&!omit.includes(k));
  function patch(index:number,amount:number,skip:string[],protect=respect,base:Values=first<0?{}:patch(first,amount,skip,protect,{})):Values{
    const result:Values={...base};
    for(const [suffix,target] of Object.entries(choices[index].values)){
      const key=prefix+suffix;
      if(!available.has(key)||locks.has(key)||skip.includes(suffix))continue;
      const original=doc.parameters[key]??0;
      if(protect&&(original!==0||suffix==='lip_swatch'&&doc.parameters[prefix+'lip_color']))continue;
      if(suffix==='lip_swatch'&&(skip.includes('lip_color')||locks.has(prefix+'lip_color')))continue;
      // A stored swatch includes the colour and its renderer version. The lip intensity
      // slider mixes the look; numeric interpolation of the packed value changes hue.
      const fullGuard=choices[index]===textureLook&&suffix==='jaw_hair_guard';
      result[key]=suffix==='lip_swatch'||fullGuard?(amount>0?target:original):Math.round(original+(target-original)*amount/100);
    }
    return result;
  }
  const selected=person.available.filter(key=>scope===5?makeupKeys.has(key.slice(prefix.length)):scope<0||areaFor(key.slice(prefix.length))===scope);
  const current=patch(style,strength,omit);
  const changed=Object.keys(current).some(key=>current[key]!==doc.parameters[key]);
  const allLocked=selected.length>0&&selected.every(k=>locks.has(k));
  async function save(){
    if(!name.trim())return;
    try{
      const list=await invoke<{name:string;values:Values}[]>('savePortraitLook',{
        id:doc.photoId,revision:doc.revision,keys:selected,name:name.trim()});
      if(exists.current){stop();setFirst(-1);setSaved(list);setName('');setStyle(styles.length+list.length-1);setOmit([]);setError('');}
    }catch(e){if(exists.current)setError(messageOf(e));}
  }
  function display(next:Values,fromLayers=false){
    if(!fromLayers)setLayers([0,0,0,0]);
    ownPreview.current=next;preview(next);setShowing(!fromLayers);
  }
  function stop(){
    if(ownPreview.current)cancel(ownPreview.current);
    ownPreview.current=undefined;setShowing(false);setLayers([0,0,0,0]);
  }
  const [review,setReview]=useState(false),[layers,setLayers]=useState([0,0,0,0]);
  const makeup=makeupPatch(layers,prefix,doc,person);
  function renderLayers(next:number[]){
    setLayers(next);
    const change=makeupPatch(next,prefix,doc,person);
    if(Object.keys(change).length)display(change,true);else stop();
  }
  return <>
    <StackNotice doc={doc} person={person} disabled={busy} controls={controls} undo={key=>{stop();undo(key);}}/>
    <div className="face-utils"><button type="button" disabled={busy} onClick={()=>{stop();setReview(true);}}>修后检查</button>
    <button type="button" disabled={busy} onClick={()=>{stop();setLayers([0,0,0,0]);setMakeup(v=>!v);}} aria-expanded={openMakeup}>分层妆容</button></div>
    {review&&<PortraitReview key={doc.revision} person={person} doc={doc} busy={busy} close={()=>setReview(false)} apply={apply}/>}
    {openMakeup&&<section className="local-section cosmetics"><div className="makeup-choice">
      <button type="button" disabled={busy} onClick={()=>renderLayers([55,65,70,55])}>清透日常</button>
      <button type="button" disabled={busy} onClick={()=>renderLayers([90,80,100,85])}>暖调肖像</button></div>
      <p className="layer-tip">各层为相对当前妆容的混合比例。降至零保留原值，跳过锁定和不可用项目。</p>
      {cosmetics.map((layer,i)=>{
        const enabled=Object.keys(layer.recipe).some(k=>available.has(prefix+k)&&!locks.has(prefix+k));
        return <label key={layer.name} className="layer-row">{layer.name}
          <input type="range" min="0" max="100" aria-label={layer.name+'层比例'} value={layers[i]} disabled={busy||!enabled}
            onChange={e=>renderLayers(layers.map((v,j)=>j===i?+e.target.value:v))}/><span>{enabled?layers[i]:'—'}</span></label>;
      })}
      <div className="portrait-actions"><button type="button" className="secondary small" disabled={busy||!Object.keys(makeup).length}
       onClick={()=>{stop();apply(makeup,'分层妆容');setLayers([0,0,0,0]);}}>应用妆容</button>
       <button type="button" className="text-button" onClick={()=>renderLayers([0,0,0,0])}>取消各层预览</button></div>
      <p className="layer-tip">应用后可在个人精修预设中选「妆容各层」保存。</p>
      {available.has(prefix+'lip_swatch')&&<ReferenceMakeup key={root+'/'+doc.photoId+'/'+person.index+'/'+doc.revision}
        root={root} doc={doc} person={person} draft={draft} busy={busy}
        preview={v=>{setLayers([0,0,0,0]);display(v,true);}} stop={stop} apply={apply}/>}
    </section>}
    <details className="local-section portrait-personal" onToggle={e=>{if(e.currentTarget.open)setVisited(true);else if(showing)stop();}}>
    <summary>个人精修预设与局部保护</summary>
    {visited&&<>
    <label>先应用 <select aria-label="第一套预设" disabled={busy} value={first} onChange={e=>{
      stop();setFirst(Number(e.target.value));setOmit([]);
    }}><option value={-1}>仅用下方预设</option>{choices.map((s,i)=><option key={i} value={i}>{s.name}</option>)}</select></label>
    <label>精修预设 <select aria-label="精修预设" disabled={busy} value={style} onChange={e=>{
      const index=Number(e.target.value);setStyle(index);setOmit([]);if(showing)display(patch(index,strength,[]));
    }}>{choices.map((s,i)=><option key={i} value={i}>{s.name}</option>)}</select></label>
    <label>本次预设强度 {strength}% <input type="range" min="0" max="100" value={strength} disabled={busy} onChange={e=>{
      const n=Number(e.target.value);setStrength(n);display(patch(style,n,omit));
    }}/></label>
    {choices[style]===softProfile&&<p>{available.has(prefix+'jaw_profile')?'先看鼻梁和下颌，再比较耳饰和嘴角。':'这张脸未开放侧脸提收，只调整可用的淡斑项。'}</p>}
    {choices[style]===lightEyes&&<p>放大检查眼睑与睫毛。可单独取消其中一项。</p>}
    {choices[style]===textureLook&&<p>从 65% 开始，放大看鼻梁与下颌。勾选护发时保护力度保持最大，取消勾选会沿用原值。</p>}
    <label><input type="checkbox" checked={respect} disabled={busy} onChange={e=>{setRespect(e.target.checked);if(showing)display(patch(style,strength,omit,e.target.checked));}}/>保留已有手调值</label>
    {first>=0&&<div className="look-order">
      <strong>{choices[first].name} → {choices[style].name}</strong>
      <p>{conflicts.length?'以下重复项按后一套目标值混合一次。':'没有重复的可用项。'}</p>
      {conflicts.map(([k])=><div key={k}>{controls.find(c=>c.key===prefix+k)?.label.split(' · ').pop()||k}
        {k!=='lip_swatch'&&<b> {baseValues[prefix+k]} → {current[prefix+k]}</b>}</div>)}
    </div>}
    <div className="portrait-options">{combined.map(([suffix])=>{
      const key=prefix+suffix;
      return <label key={key}><input type="checkbox" checked={!omit.includes(suffix)&&Object.hasOwn(current,key)} disabled={busy||locks.has(key)||(respect&&!!doc.parameters[key])}
        onChange={e=>{const skip=e.target.checked?omit.filter(v=>v!==suffix):[...omit,suffix];setOmit(skip);if(showing)display(patch(style,strength,skip));}}/>{controls.find(c=>c.key===key)?.label.split(' · ').pop()}</label>;
    })}</div>
    <div className="portrait-actions"><button type="button" className="secondary small" disabled={busy||!changed} onClick={()=>display(current)}>预览预设</button>
      <button type="button" disabled={busy||!changed} onClick={()=>{stop();apply(current,first<0?choices[style].name:choices[first].name+' + '+choices[style].name);}}>应用到当前人脸</button>
      {showing&&<button type="button" className="text-button" disabled={busy} onClick={stop}>取消预览</button>}</div>
    <label>保护部位 <select value={scope} disabled={busy} onChange={e=>setScope(Number(e.target.value))}>
      <option value={-1}>整张选中人脸</option>{areas.map((a,i)=><option value={i} key={a.name}>{a.name}</option>)}<option value={5}>妆容各层</option></select></label>
    <div className="portrait-actions"><button type="button" className="secondary small" disabled={busy||!selected.length}
      onClick={()=>{stop();lock(selected,!allLocked);}}>{allLocked?'解锁所选部位':'锁定所选部位'}</button>
      <button type="button" className="text-button" disabled={busy||!selected.some(k=>!locks.has(k)&&!!doc.parameters[k])}
        onClick={()=>{stop();apply(Object.fromEntries(selected.filter(k=>!locks.has(k)&&!!doc.parameters[k]).map(k=>[k,0])),'局部还原');}}>还原所选部位</button></div>
    <label>自定预设名称 <input value={name} maxLength={60} onChange={e=>setName(e.target.value)}/></label>
    <button type="button" className="secondary small" disabled={busy||!name.trim()||!selected.some(k=>!!doc.parameters[k])}
      onClick={()=>void save()}>从所选部位保存预设</button>
    {error&&<p role="alert">{error}</p>}
    <GuardTemplates key={doc.photoId+'/'+person.index+'/'+doc.revision} root={root} doc={doc} person={person} controls={controls} disabled={busy}
      lock={(keys,locked)=>{stop();lock(keys,locked);}}/>
    </>}
  </details></>;
}
