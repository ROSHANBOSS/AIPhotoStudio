import React,{useEffect,useRef,useState} from 'react';
import {invoke,messageOf,Photo,Snapshot} from './model';
import {draftLabel} from './editing-drafts';
import {Modal} from './widgets';
import type {RestoreOptions} from './version-diff';
import {VersionCompare} from './version-compare';

async function importFile(file:File){
  const ticket=await invoke<string>('mediaBegin',{name:file.name,size:file.size});
  try{
    const chunk=96*1024;
    for(let offset=0;offset<file.size;offset+=chunk){
      const part=new Uint8Array(await file.slice(offset,offset+chunk).arrayBuffer());
      let binary='';
      for(let i=0;i<part.length;i+=8192)binary+=String.fromCharCode(...part.subarray(i,i+8192));
      await invoke('mediaChunk',{ticket,offset,bytes:btoa(binary)});
    }
    return await invoke<Snapshot>('mediaFinish',{ticket});
  }catch(error){await invoke('mediaCancel',{ticket}).catch(()=>{});throw error;}
}
export function useMediaIntake(enabled:boolean,run:(files:File[])=>void){
  const handler=useRef(run);handler.current=run;
  useEffect(()=>{
    if(!enabled)return;
    function drag(event:DragEvent){if(event.dataTransfer?.types.includes('Files'))event.preventDefault();}
    function drop(event:DragEvent){
      if(!event.dataTransfer?.files.length)return;event.preventDefault();handler.current(Array.from(event.dataTransfer.files));
    }
    function paste(event:ClipboardEvent){
      if(event.target instanceof Element&&event.target.closest('input,textarea,[contenteditable=true]'))return;
      if(!event.clipboardData?.files.length)return;
      event.preventDefault();handler.current(Array.from(event.clipboardData.files));
    }
    window.addEventListener('dragover',drag);window.addEventListener('drop',drop);window.addEventListener('paste',paste);
    return ()=>{window.removeEventListener('dragover',drag);window.removeEventListener('drop',drop);window.removeEventListener('paste',paste);};
  },[enabled]);
}
export async function receiveMedia(files:File[],adopt:(value:Snapshot)=>Promise<void>,failure:(error:string)=>void){
  for(const file of files){
    try{await adopt(await importFile(file));}catch(e){failure(file.name+' · '+messageOf(e));}
  }
}
export function DraftList({photos,keys,open,close}:{photos:Photo[];keys:string[];open:(id:string,key:string)=>void;close:()=>void}){
  const rows=photos.map(photo=>({photo,items:keys.filter(k=>k.startsWith(photo.id+'/'))})).filter(row=>row.items.length);
  return <Modal title="未完成草稿" close={close}>{!rows.length&&<p>图库中没有未完成草稿。</p>}
    {rows.map(({photo,items})=><div key={photo.id}><strong translate="no">{photo.name}</strong><div className="button-line">
      {items.map(k=><button className="secondary small" key={k} onClick={()=>open(photo.id,k)}>{draftLabel(k.split('/')[1])}</button>)}</div></div>)}</Modal>;
}
export function ExplorerIntake({blocked,preview,accept}:{blocked:boolean;preview:boolean;accept:()=>Promise<void>}){
  const [item,setItem]=useState<{name:string}|null>(null),active=useRef(false);
  const latest=useRef(accept);latest.current=accept;
  const peek=()=>invoke<string|null>('explorerPending').then(name=>setItem(name?{name}:null));
  useEffect(()=>{
    const refresh=()=>{void peek().catch(()=>{});};
    refresh();window.addEventListener('aiphotoExplorerOpen',refresh);
    return ()=>window.removeEventListener('aiphotoExplorerOpen',refresh);
  },[]);
  async function open(){
    if(active.current||blocked)return;
    active.current=true;
    try{await latest.current();}finally{active.current=false;await peek();}
  }
  useEffect(()=>{if(item&&!blocked&&!preview)void open();},[item,blocked,preview]);
  if(!item||blocked||!preview)return null;
  return <div className="toast explorer-open" role="status"><span>当前预览尚未应用。</span><span translate="no">{item.name}</span>
    <button className="secondary small" onClick={()=>void open()}>放弃未应用预览并打开</button>
    <button className="secondary small" onClick={()=>void invoke('explorerDismiss').then(peek)}>继续当前编辑</button></div>;
}
export function PhotoVersions({photo,photos,busy,save,select,close,options}:{options:RestoreOptions;photo:Photo;photos:Photo[];busy:boolean;save:(name:string,rename:boolean)=>Promise<boolean>;select:(p:Photo)=>void;close:()=>void}){
  const [name,setName]=useState('');
  const [blind,setBlind]=useState(false),[compare,setCompare]=useState(false),versions=photos.filter(p=>p.originalId===photo.originalId);
  return <Modal title="照片版本" close={close} className={compare?'version-comparison':''}>
    {!compare&&<p>每个版本独立保存构图、蒙版和历史，共用同一张原片。</p>}
    {versions.length>1&&<button className="secondary small" aria-expanded={compare} onClick={()=>{setBlind(false);setCompare(!compare);}}>{compare?'返回版本管理':'并排比较两个版本'}</button>}
    {compare&&versions.length>1&&<VersionCompare options={options} blind={blind} setBlind={setBlind} versions={versions} current={photo} edit={p=>p.id===photo.id?close():select(p)}/>}
    {!compare&&<><div className="button-line">{photos.filter(p=>p.originalId===photo.originalId).map(p=><button className="secondary small" disabled={busy||p.id===photo.id} key={p.id} onClick={()=>select(p)}><span translate="no">{String(p.versionName||p.name)}</span></button>)}</div>
    <label>版本名称<input maxLength={64} value={name} onChange={e=>setName(e.target.value)}/></label><div className="button-line">
    <button className="primary" disabled={busy||!name.trim()} onClick={()=>void save(name,false)}>从当前效果新建版本</button>
    <button className="secondary" disabled={busy||!name.trim()} onClick={()=>void save(name,true)}>重命名当前版本</button></div></>}</Modal>;
}
