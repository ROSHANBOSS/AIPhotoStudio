import React,{useEffect,useState} from 'react';
import {invoke,messageOf,requestId} from './model';
import {BatchProgress,ExportSettings,validExport} from './export-settings';
import {OutputPicture,outputDimensions} from './share-review';

export type Profile={id:string;name:string;revision:number;options:ExportSettings};
type FileReceipt={id:string;name:string;path:string;width:number;height:number;bytes:number;format?:string};
type Failure={id:string;name:string;message:string};
type Result={cancelled?:boolean;interrupted?:boolean;files?:FileReceipt[];errors?:Failure[];warnings?:Failure[]};
type Props={id:string;revision:number;options:ExportSettings;change:(options:ExportSettings)=>void;busy:boolean;working:(v:boolean)=>void;
  width:number;height:number;image:string;updated:()=>void};

export function PersonalExports({id,revision,options,change,busy,working,width,height,image,updated}:Props){
  const [profiles,setProfiles]=useState<Profile[]>([]),[name,setName]=useState('');
  const [chosen,setChosen]=useState<string[]>([]),[files,setFiles]=useState<FileReceipt[]>([]),[errors,setErrors]=useState<Failure[]>([]);
  const [token,setToken]=useState(''),[warnings,setWarnings]=useState<Failure[]>([]);
  const [notice,setNotice]=useState(''),[error,setError]=useState(''),[removing,setRemoving]=useState(false);
  const [loaded,setLoaded]=useState(false),[attempt,readAgain]=useState(0);
  useEffect(()=>{
    let live=true;setError('');
    invoke<Profile[]>('shareProfiles',{id}).then(list=>{if(live){setProfiles(list);setLoaded(true);}}).catch(e=>{if(live)setError(messageOf(e));});
    return()=>{live=false;};
  },[attempt,id]);
  const current=profiles.find(p=>p.id===options.profileId);
  useEffect(()=>{setName(current?.name||'');setRemoving(false);},[current?.id,current?.name]);
  function clearResult(){setFiles([]);setErrors([]);setWarnings([]);setNotice('');setError('');}
  function useProfile(item?:Profile){
    setName(item?.name||'');setRemoving(false);setNotice('');setError('');
    if(item)change({...item.options,profileId:item.id});
  }
  async function persist(update:boolean){
    working(true);setError('');setNotice('');
    try{
      const item=await invoke<Profile>('saveShareProfile',{name,options,...(update&&current?{id:current.id,revision:current.revision}:{})});
      setProfiles(list=>[...list.filter(p=>p.id!==item.id),item]);useProfile(item);clearResult();setNotice('分享规格已保存。');updated();
    }catch(e){setError(messageOf(e));}finally{working(false);}
  }
  async function remove(){
    if(!current)return;
    working(true);setError('');
    try{await invoke('removeShareProfile',{id:current.id,revision:current.revision});
      setProfiles(list=>list.filter(p=>p.id!==current.id));setChosen(prev=>prev.filter(key=>key!==current.id));useProfile();change({...options,profileId:undefined});clearResult();updated();
    }catch(e){setError(messageOf(e));}finally{working(false);}
  }
  async function framing(reset:boolean){
    if(!current)return;working(true);setError('');
    try{const item=await invoke<Profile>('savePhotoFraming',{id,revision,profile:{id:current.id,revision:current.revision},
      positionX:options.positionX??.5,positionY:options.positionY??.5,reset});
      setProfiles(list=>list.map(p=>p.id===item.id?item:p));useProfile(item);clearResult();setNotice(reset?'已恢复通用取景。':'已为这张照片记住取景。');updated();
    }catch(e){setError(messageOf(e));}finally{working(false);}
  }
  async function write(retry:boolean){
    const done=new Set(files.map(f=>f.id));
    const keys=retry?chosen.filter(id=>!done.has(id)&&errors.some(e=>e.id===id)):chosen;
    if(!keys.length)return;
    const batchToken=requestId();
    setToken(batchToken);working(true);setNotice('');setError('');
    try{
      const result=await invoke<Result>('exportShareProfiles',{id,revision,batchToken,profiles:keys.map(key=>{
        const item=profiles.find(p=>p.id===key)!;return {id:key,revision:item.revision};
      })});
      if(!result.cancelled){
        const completed=[...(retry?files:[]),...(result.files||[])].sort((a,b)=>chosen.indexOf(a.id)-chosen.indexOf(b.id));
        const failures=(result.errors||[]).filter(e=>!completed.some(f=>f.id===e.id));
        setFiles(completed);setErrors(failures);
        setWarnings([...(retry?warnings:[]),...(result.warnings||[]),...(result.errors||[]).filter(e=>completed.some(f=>f.id===e.id))]);
        setNotice((result.interrupted?'已停止。':'')+'已写入 '+completed.length+' / '+chosen.length+' 份，按勾选顺序列出。');
      }
    }catch(e){setError(messageOf(e));}finally{setToken('');working(false);}
  }
  return <details className="personal-exports"><summary>个人分享规格与多规格导出</summary><fieldset disabled={busy||!loaded} className="export-fields">
    <label>已保存的规格 <select aria-label="已保存的规格" value={current?.id||''} onChange={e=>{useProfile(profiles.find(p=>p.id===e.target.value));if(!e.target.value)change({...options,profileId:undefined});}}>
      <option value="">当前自定义设置</option>{profiles.map(p=><option translate="no" key={p.id} value={p.id}>{p.name}</option>)}</select></label>
    <label>规格名称 <input aria-label="规格名称" maxLength={64} value={name} onChange={e=>setName(e.target.value)}/></label>
    <div className="frame-actions"><button className="secondary small" disabled={!name.trim()||!validExport(options)} onClick={()=>void persist(false)}>存为新规格</button>
      {current&&<><button className="secondary small" disabled={!name.trim()||!validExport(options)} onClick={()=>void persist(true)}>更新所选规格</button>
        <button className="text-button" onClick={()=>setRemoving(!removing)}>移除规格</button></>}</div>
    {removing&&<button className="secondary small" onClick={()=>void remove()}>确认移除此规格</button>}
    {current&&options.layout&&current.options.layout===options.layout&&current.options.outputWidth===options.outputWidth&&current.options.outputHeight===options.outputHeight&&<div className="frame-actions">
      <button className="secondary small" onClick={()=>void framing(false)}>仅为这张照片记住取景</button>
      <button className="secondary small" onClick={()=>void framing(true)}>恢复通用取景</button></div>}
    {profiles.length>0&&<div className="multi-specs"><strong>同时导出所勾选的规格</strong><small>按勾选顺序写入。遇到同名文件自动另存。</small>{profiles.map(p=>{
      const [w,h]=outputDimensions(p.options,width,height),checked=chosen.includes(p.id);
      return <div className="multi-spec" key={p.id}><label><input type="checkbox" checked={checked} onChange={()=>{
        clearResult();setChosen(prev=>checked?prev.filter(key=>key!==p.id):[...prev,p.id]);
      }}/>{checked&&(chosen.indexOf(p.id)+1)+' · '}<span translate="no">{p.name}</span> · {w} × {h} px · {p.options.format.toUpperCase()} {p.options.maxBytes?'≤ '+p.options.maxBytes.toLocaleString()+' B':''}</label>
        {checked&&image&&<OutputPicture value={p.options} width={width} height={height} image={image}/>}</div>;
    })}<button className="secondary" disabled={!chosen.length||!image} onClick={()=>void write(false)}>选择多规格导出目录</button></div>}
  </fieldset>
  {token&&<BatchProgress key={token} token={token}/>}
  {warnings.map(e=><small key={e.id} role="status"><span translate="no">{e.name}</span> · {e.message}</small>)}
  {files.length>0&&<div className="output-paths" role="status">{files.map(f=><div key={f.id}><span translate="no">{f.path}</span><small>{chosen.indexOf(f.id)+1} · {f.format?.toUpperCase()} · {f.width} × {f.height} px · {f.bytes.toLocaleString()} B</small></div>)}</div>}
  {errors.length>0&&<div role="alert">{errors.map(e=><p key={e.id}><span translate="no">{e.name}</span> · {e.message}</p>)}<button className="secondary" disabled={busy} onClick={()=>void write(true)}>更换目录重试失败的规格</button></div>}
  {error&&<p className="field-error" role="alert">{error} {!loaded&&<button onClick={()=>readAgain(n=>n+1)}>重试</button>}</p>}{notice&&<small role="status">{notice}</small>}</details>;
}
