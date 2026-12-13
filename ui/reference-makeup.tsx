import React,{useEffect,useRef,useState} from 'react';
import {BodyPerson,PhotoDocument,Values,invoke,messageOf} from './model';
import {MakeupSample,makeupOptions,referencePatch} from './reference-makeup-values';

type Sample={name:string;sample:MakeupSample};
type Pick=Sample&{root:string;photo:string;index:number};
// Keep only the sampled numbers and a label in this window, never the
// reference image or its facial coordinates. Do not persist them on disk.
let picked:Pick|undefined;
type Props={root:string;person:BodyPerson;doc:PhotoDocument;draft?:Values;busy:boolean;
  preview:(v:Values)=>void;stop:()=>void;apply:(v:Values,label:string)=>void};

export function ReferenceMakeup({root,person,doc,draft,busy,preview,stop,apply}:Props){
  const [source,setSource]=useState<Pick|undefined>(()=>picked?.root===root?picked:undefined);
  const [target,setTarget]=useState<Sample>(),[pending,setPending]=useState(false),[error,setError]=useState('');
  const [strength,setStrength]=useState(70),[enabled,setEnabled]=useState([true,true,true]),[keep,setKeep]=useState(true);
  const [view,setView]=useState<Values>();
  const current=!!view&&draft===view;
  const generation=useRef(0);
  useEffect(()=>()=>{generation.current++;},[]);
  const same=source?.photo===doc.photoId&&source.index===person.index;
  const rows=source&&target?makeupOptions(source.sample,target.sample,doc,person,keep):[];
  const patch=source?referencePatch(source.sample,rows,enabled,strength,doc):{};
  const possible=Object.keys(patch).length>0;
  function end(){
    if(current)stop();
    setView(undefined);
  }
  function forget(){
    end();picked=undefined;setSource(undefined);setTarget(undefined);setError('');
  }
  async function sample(reference:boolean){
    const token=++generation.current;
    stop();setView(undefined);setError('');setPending(true);setTarget(undefined);
    try{
      const result=await invoke<Sample>('makeupSample',{id:doc.photoId,revision:doc.revision,person:person.index});
      if(token!==generation.current)return;
      if(reference){
        picked={...result,photo:doc.photoId,index:person.index,root};setSource(picked);
      }else setTarget(result);
      setEnabled([true,true,true]);setStrength(70);setKeep(true);
    }catch(e){if(token===generation.current)setError(messageOf(e));}
    finally{if(token===generation.current)setPending(false);}
  }
  function display(values:Values){
    if(!Object.keys(values).length){end();return;}
    setView(values);preview(values);
  }
  const disabled=busy||pending;
  const colour=source?.sample.color==null?'':'#'+source.sample.color.toString(16).padStart(6,'0');
  return <details className="guard-template" onToggle={event=>{if(!event.currentTarget.open)end();}}>
    <summary>参考妆色</summary>
    <p>从选中人脸的原片取样。光线和肤色会影响结果，不判断是否化妆，不复制眼妆或五官。</p>
    {source&&<p className="layer-tip" style={{overflowWrap:'anywhere'}}>参考 · {source.name} · 人脸 {source.index+1}
      {colour&&<> <span style={{display:'inline-block',verticalAlign:'middle',width:16,height:16,background:colour,borderRadius:'50%'}}/> {colour.toUpperCase()}</>}
    </p>}
    <div className="portrait-actions">
      <button type="button" className="secondary small" disabled={disabled} onClick={()=>void sample(true)}>
        {source?'改用此人作参考':'取此人妆色作参考'}</button>
      {source&&<button type="button" className="text-button" disabled={disabled} onClick={forget}>清除参考</button>}
    </div>
    {same&&<p role="status">请切换照片或点选另一张脸，再打开分层妆容。关闭窗口会清除取样。</p>}
    {source&&!same&&!target&&<button type="button" className="secondary small" disabled={disabled} onClick={()=>void sample(false)}>比较当前人脸</button>}
    {pending&&<p role="status">正在本机取样…</p>}
    {error&&<p role="alert">{error}</p>}
    {source&&!same&&target&&<>
      <div style={{display:'grid',gap:5,marginBlock:8}}>
      <label><input type="checkbox" checked={keep} disabled={disabled} onChange={e=>{end();setKeep(e.target.checked);}}/>保留已有妆色调整</label>
      {rows.map((row,i)=><label key={row.keys[0]} style={{display:'flex',alignItems:'center',gap:6,opacity:row.reason ? .76 : 1}}>
        <input type="checkbox" disabled={disabled||!!row.reason} checked={enabled[i]&&!row.reason} onChange={e=>{
          const flags=enabled.map((v,j)=>i===j?e.target.checked:v);setEnabled(flags);
          if(current)display(referencePatch(source.sample,rows,flags,strength,doc));
        }}/>{['唇色','眉部加深','双颊暖红'][i]}<span style={{marginInlineStart:'auto'}}>{row.reason||(enabled[i]?(patch[row.keys[0]]??doc.parameters[row.keys[0]]??0)+'%':'—')}</span>
      </label>)}
      </div>
      <p>仅唇部使用参考色。眉部和双颊按相对明暗、红度估算，只增加深度或暖红。</p>
      <label className="layer-row">强度
        <input type="range" aria-label="参考妆色强度" min={0} max={100} value={strength} disabled={disabled} onChange={e=>{
          const amount=+e.target.value;setStrength(amount);
          if(current)display(referencePatch(source.sample,rows,enabled,amount,doc));
        }}/><span>{strength}%</span>
      </label>
      <div className="portrait-actions">
        <button type="button" disabled={disabled||!possible} className="secondary small" onClick={()=>display(patch)}>预览妆色</button>
        <button type="button" className="primary small" disabled={disabled||!possible} onClick={()=>{stop();setView(undefined);apply(patch,'参考妆色');}}>应用参考妆色</button>
        {current&&<button type="button" className="text-button" disabled={disabled} onClick={end}>取消预览</button>}
      </div>
    </>}
  </details>;
}

