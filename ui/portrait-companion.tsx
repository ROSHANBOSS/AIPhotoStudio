import React,{useState} from 'react';
import {PhotoDocument,BodyPerson,Control,Values} from './model';

type Template={name:string;parts:string[]};
const localKey=(root:string)=>'aiphoto/portrait-locks/v1/'+root;
function read(root:string):Template[]{
  try{
    const list=JSON.parse(localStorage.getItem(localKey(root))||'[]');
    return Array.isArray(list)?list.filter(r=>typeof r?.name==='string'&&Array.isArray(r.parts)&&r.parts.length<=256&&
      r.parts.every((s:unknown)=>typeof s==='string'&&/^[a-z0-9_]+$/.test(s))).slice(0,40):[];
  }catch{return [];}
}
type Data={root:string;doc:PhotoDocument;person:BodyPerson;controls:Control[];disabled:boolean;lock:(k:string[],l:boolean)=>void};
export function GuardTemplates({root,doc,person,controls,disabled,lock}:Data){
  const [remove,askRemove]=useState('');
  const [list,setList]=useState<Template[]>(()=>read(root)),[name,setName]=useState(''),[choice,select]=useState(''),[problem,setProblem]=useState('');
  const prefix='portrait_p'+(person.index+1)+'_';
  const saved=doc.locks.filter(k=>k.startsWith(prefix)).map(k=>k.slice(prefix.length));
  const current=list.find(v=>v.name===choice);
  const keys=Array.from(new Set((current?.parts||[]).map(t=>prefix+t))).filter(k=>person.available.includes(k));
  const add=keys.filter(k=>!doc.locks.includes(k));
  function persist(next:Template[],chosen:string){
    try{localStorage.setItem(localKey(root),JSON.stringify(next));setList(next);setProblem('');select(chosen);askRemove('');setName('');}
    catch{setProblem('无法写入本机保护模板。');}
  }
  return <details className="guard-template"><summary>分人保护模板</summary>
    <p>只保存锁定项目名称。切换照片后，先点选人物再核对套用。</p>
    <label>模板名 <input aria-label="保护模板名" maxLength={36} value={name} onChange={e=>setName(e.target.value)}/></label>
    <button type="button" disabled={disabled||!name.trim()||!saved.length||list.length>=40||list.some(v=>v.name===name.trim())} className="secondary small"
      onClick={()=>persist([...list,{name:name.trim(),parts:saved}],name.trim())}>保存当前 {saved.length} 项锁定</button>
    {!!list.length&&<label>选择模板<select value={choice} aria-label="选择保护模板" onChange={e=>{select(e.target.value);askRemove('');}}>
      <option value="">未选择</option>{list.map(v=><option key={v.name}>{v.name}</option>)}</select></label>}
    {current&&<><p>人脸 {person.index+1} · 已锁定 {keys.length-add.length} · 不可用 {current.parts.length-keys.length}</p>
      <p>{add.map(k=>controls.find(c=>c.key===k)?.label.split(' · ').pop()||k.slice(prefix.length)).join('、')}</p>
      <div className="portrait-actions"><button type="button" disabled={disabled||!add.length} onClick={()=>{select('');lock(add,true);}}>给当前人脸加锁 {add.length} 项</button>
      <button type="button" className="text-button" disabled={disabled} onClick={()=>{if(remove===current.name)persist(list.filter(v=>v!==current),'');else askRemove(current.name);}}>{remove===current.name?'确认删除模板':'删除模板'}</button></div></>}
    {problem&&<p role="alert">{problem}</p>}
  </details>;
}

const riskGroups:[string,RegExp][]=[
  ['画面左眼',/^(eye_(?:size|size_natural|width|height|spacing)|left_eye_(?:size|height|width|tilt)|match_right_eye|left_iris_size)$/],
  ['画面右眼',/^(eye_(?:size|size_natural|width|height|spacing)|right_eye_(?:size|height|width|tilt)|match_left_eye|right_iris_size)$/],
  ['脸宽',/^(slim|jaw|jaw_profile|(?:left|right)_(cheek_width|cheekbone|temple)|selfie_perspective)$/],
  ['下巴',/^(jaw|chin_width|chin_length|jaw_neck|double_chin|jaw_profile)$/],
  ['鼻部',/^nose_(?:tip|tip_width|width|size|bridge|length)$/],
  ['唇形',/^(mouth_width|mouth_size|upper_lip|lower_lip|lip_peak|smile|lips)$/]
];
export function StackNotice({doc,person,undo,disabled,controls}:{doc:PhotoDocument;person:BodyPerson;undo:(k:string)=>void;disabled:boolean;controls:Control[]}){
  const prefix='portrait_p'+(person.index+1)+'_';
  const edits=person.available.filter(k=>k.startsWith(prefix)&&doc.parameters[k]);
  const risks=riskGroups.map(([name,re])=>({name,keys:edits.filter(k=>re.test(k.slice(prefix.length)))}))
    .filter(r=>r.keys.length>=2&&r.keys.reduce((sum,k)=>sum+Math.abs(doc.parameters[k]),0)>=135);
  if(!risks.length)return null;
  const target=new Set(risks.flatMap(r=>r.keys));
  const last=doc.history.filter(h=>h.index!==undefined&&h.index<=doc.cursor).reverse().flatMap(h=>h.changed||[]).find(k=>target.has(k));
  const canUndo=last&&!doc.locks.includes(last)&&doc.undoableParams?.includes(last);
  return <div role="status" className="stack-notice"><b>{risks.map(r=>r.name).join('、')} · 强度叠加</b>
    <p>多项调整绝对值合计达到 135。建议查看原图和修后轮廓。</p>
    {last&&<button type="button" className="text-button" disabled={disabled||!canUndo} onClick={()=>undo(last)}>撤回上次{controls.find(c=>c.key===last)?.label.split(' · ').pop()||'局部调整'}</button>}
  </div>;
}

export const cosmetics=[
  {name:'眉',recipe:{brow_color:36}},
  {name:'眼',recipe:{eye_light:28,eye_detail:34}},
  {name:'唇',recipe:{lip_color:52,lip_relief:24}},
  {name:'腮红',recipe:{blush:34}},
] as const;
export const makeupKeys=new Set([...cosmetics.flatMap(l=>Object.keys(l.recipe)),'lip_swatch','lip_saturation','lip_lightness','mascara_fade','eyeliner_fade','shadow_makeup_fade']);
export function makeupPatch(layer:number[],prefix:string,doc:PhotoDocument,person:BodyPerson){
  const patch:Values={};
  cosmetics.forEach(({recipe},i)=>{
    if(!layer[i])return;
    for(const [suffix,target] of Object.entries(recipe)){
      const key=prefix+suffix;
      if(doc.locks.includes(key)||!person.available.includes(key))continue;
      const start=doc.parameters[key]||0;
      const value=Math.round(start+(target-start)*layer[i]/100);
      if(value!==start)patch[key]=value;
    }
  });
  return patch;
}
