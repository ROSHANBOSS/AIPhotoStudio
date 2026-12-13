import React,{useEffect,useRef,useState} from 'react';
import {Modal} from './widgets';
import {invoke,messageOf} from './model';
import {localize} from './locale';
import type {AdjustmentTarget} from './adjusted';

const tools:{label:string;target:AdjustmentTarget}[]=[
  {label:'曝光',target:{key:'exposure',panel:'manual'}},{label:'裁切',target:{key:'frame_ratio',panel:'frame'}},
  {label:'蒙版画笔',target:{key:'local_exposure',panel:'mask'}},{label:'高光',target:{key:'highlights',panel:'manual'}},
  {label:'阴影',target:{key:'shadows',panel:'manual'}},{label:'色温',target:{key:'temperature',panel:'manual'}},
  {label:'锐化',target:{key:'sharpness',panel:'manual'}}
];
export function PinnedTools({disabled,open}:{disabled:boolean;open:(target:AdjustmentTarget)=>void}){
  const [pins,setPins]=useState<string[]>([]),[choices,setChoices]=useState<string[]|null>(null),[busy,setBusy]=useState(false),[error,setError]=useState('');
  const [loaded,setLoaded]=useState(false),[attempt,setAttempt]=useState(0);
  useEffect(()=>{let live=true;setError('');
    invoke<string[]>('getPinnedTools').then(ids=>{if(live){setPins(Array.isArray(ids)?ids.filter(v=>typeof v==='string'):[]);setLoaded(true);}}).catch(e=>{if(live)setError(messageOf(e));});
    return ()=>{live=false;};
  },[attempt]);
  async function save(){
    if(busy||!choices)return;
    setBusy(true);
    try{setPins(await invoke<string[]>('setPinnedTools',{tools:choices.join(',')}));setChoices(null);setError('');}
    catch(e){setError(messageOf(e));}finally{setBusy(false);}
  }
  return <div className="pinned-tools" aria-label="常用工具">
    {pins.map(id=>{const tool=tools.find(t=>t.target.key===id);return tool&&<button key={id} data-pin={id} disabled={disabled} onClick={()=>open(tool.target)}>{tool.label}</button>;})}
    <button className="pin-manage" aria-label="管理常用工具" title="管理常用工具" disabled={!loaded&&!error} onClick={()=>{if(!loaded){setAttempt(v=>v+1);return;}setChoices([...pins]);setError('');}}>{!loaded&&error?'重试':'固定工具'}</button>
    {error&&!choices&&<span role="alert">{error}</span>}
    {choices&&<Modal title="管理常用工具" close={()=>{if(!busy)setChoices(null);}}>
      <div className="workspace-options">{tools.map(t=><label key={t.target.key}><input type="checkbox" data-choice={t.target.key} checked={choices.includes(t.target.key)} onChange={e=>setChoices(e.target.checked?[...choices,t.target.key]:choices.filter(id=>id!==t.target.key))}/>{t.label}</label>)}</div>
      {error&&<p role="alert">{error}</p>}<div className="dialog-actions"><button className="primary" disabled={busy} onClick={()=>void save()}>保存</button></div>
    </Modal>}
  </div>;
}

const categories=['显示或预览','导入或识别','调整或蒙版','保存或导出','其他问题'];
const steps=['打开软件','导入照片','选择照片','调整参数','应用蒙版','重新打开图库','导出照片'];
const knownFormats=new Set('JPEG JPG PNG HEIC HEIF TIFF TIF WEBP BMP DNG NEF NRW CR2 CR3 CRW ARW SR2 SRF RAF RW2 ORF AVIF GIF'.split(' '));
export function FeedbackSummary({version,format,close}:{version:string;format:string;close:()=>void}){
  const [category,setCategory]=useState(categories[0]),[sequence,setSequence]=useState<string[]>([]),[copied,setCopied]=useState(false),[manual,setManual]=useState(false);
  const box=useRef<HTMLTextAreaElement>(null);
  const safeVersion=/^\d{1,4}\.\d{1,4}\.\d{1,4}(?:-(?:dev|beta|rc)\.\d{1,4})?$/.test(version)?version:'—';
  const safeFormat=knownFormats.has(format.toUpperCase())?format.toUpperCase():'—';
  const summary=[localize('软件版本')+'  '+safeVersion,localize('照片格式')+'  '+safeFormat,localize('问题类别')+'  '+localize(category),localize('复现步骤')+'  '+(sequence.length?sequence.map(localize).join(' → '):'—')].join('\n');
  function copy(){box.current?.focus();box.current?.select();try{if(document.execCommand('copy')){setCopied(true);return;}}catch{}setManual(true);}
  return <Modal title="反馈摘要" close={close}>
    <p className="dialog-note">按发生顺序添加步骤，预览下方摘要后可自行复制分享。</p>
    <label>{'问题类别'} <select value={category} onChange={e=>{setCategory(e.target.value);setCopied(false);}}>{categories.map(c=><option key={c} value={c}>{c}</option>)}</select></label>
    <div className="workspace-options">{steps.map(step=><button className="secondary small" key={step} disabled={sequence.length>=20} onClick={()=>{setSequence([...sequence,step]);setCopied(false);}}>{step}</button>)}</div>
    <textarea className="feedback-preview" ref={box} readOnly value={summary} aria-label="摘要预览"/>
    <div className="dialog-actions"><button className="secondary" disabled={!sequence.length} onClick={()=>{setSequence(sequence.slice(0,-1));setCopied(false);}}>撤回最后一步</button><button className="primary" onClick={copy}>{copied?'已复制':'复制摘要'}</button></div>
    {manual&&<p role="status">摘要已选中，请按 Ctrl+C 复制。</p>}
  </Modal>;
}
