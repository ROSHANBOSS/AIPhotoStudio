import React,{useEffect,useState} from 'react';
import {invoke,messageOf,Photo,Preview} from './model';
import {Modal} from './widgets';

type Cell={id:string;revision:number;x:number;y:number};
export function CollageDialog({photos,close}:{photos:Photo[];close:()=>void}){
  const [cells,setCells]=useState<Cell[]>([]),[query,setQuery]=useState(''),[selected,select]=useState('');
  const [layout,setLayout]=useState('row'),[size,setSize]=useState(800),[format,setFormat]=useState('jpeg');
  const [view,setView]=useState<{key:string;preview:Preview;sources:string[]}>(),[error,setError]=useState(''),[busy,working]=useState(false);
  const [written,setWritten]=useState<{path:string;width:number;height:number;bytes:number}>(),[attempt,retry]=useState(0);
  const key=JSON.stringify({cells,layout}),active=cells.find(c=>c.id===selected);
  const valid=cells.length>=2,ready=valid&&view?.key===key;
  useEffect(()=>{setError('');setWritten(undefined);if(!valid)return;
    let live=true;const timer=window.setTimeout(()=>void invoke<{preview:Preview;sources:string[]}>('collagePreview',JSON.parse(key))
      .then(r=>{if(live)setView({...r,key});}).catch(e=>{if(live)setError(messageOf(e));}),180);
    return()=>{live=false;clearTimeout(timer);};
  },[key,valid,attempt]);
  const matches=photos.filter(p=>p.name.toLocaleLowerCase().includes(query.trim().toLocaleLowerCase()));
  function toggle(p:Photo){
    if(cells.some(c=>c.id===p.id)){const next=cells.filter(c=>c.id!==p.id);setCells(next);if(selected===p.id)select(next[0]?.id||'');}
    else if(cells.length<4){setCells([...cells,{id:p.id,revision:p.revision??0,x:.5,y:.5}]);select(p.id);}
  }
  function reorder(i:number,d:number){const next=[...cells];[next[i],next[i+d]]=[next[i+d],next[i]];setCells(next);}
  async function write(){
    if(!ready||!view)return;working(true);setError('');setWritten(undefined);
    try{const result=await invoke<{cancelled?:boolean;path:string;width:number;height:number;bytes:number}>('collageExport',
      {cells:cells.map((c,i)=>({...c,source:view.sources[i]})),layout,size,format});
      if(!result.cancelled)setWritten(result);
    }catch(e){setError(messageOf(e));}finally{working(false);}
  }
  return <Modal title="分享拼图" close={busy?()=>{}:close}><fieldset className="export-fields" disabled={busy}>
    <label>从图库选择 2 至 4 张照片<input aria-label="搜索拼图照片" value={query} onChange={e=>setQuery(e.target.value)}/></label>
    <div className="collage-photos">{matches.map(p=><label key={p.id} title={p.path}><input type="checkbox" checked={cells.some(c=>c.id===p.id)}
      disabled={cells.length===4&&!cells.some(c=>c.id===p.id)} onChange={()=>toggle(p)}/><span translate="no">{p.name}</span></label>)}</div>
    <div className="export-grid"><label>拼图排列<select aria-label="拼图排列" value={layout} onChange={e=>setLayout(e.target.value)}><option value="row">横向并排</option>
      <option value="grid">两列网格</option><option value="stack">竖向长图</option></select></label>
      <label>每格短边<select aria-label="每格短边" value={size} onChange={e=>{setSize(Number(e.target.value));setWritten(undefined);}}>{[480,800,1200,1600].map(v=><option key={v} value={v}>{v} px</option>)}</select></label>
      <label>文件格式<select aria-label="文件格式" value={format} onChange={e=>{setFormat(e.target.value);setWritten(undefined);}}><option value="jpeg">JPEG</option><option value="png">PNG</option></select></label></div>
    {valid&&view&&<img className="collage-proof" style={{backgroundColor:format==='jpeg'?'white':'transparent',opacity:ready?1:.45}} src={view.preview.image} alt="拼图成品预览"/>}
    {valid&&!ready&&!error&&<small role="status">正在生成拼图预览…</small>}
    {cells.map((c,i)=><div className="button-line collage-cell" key={c.id}><button className={'secondary small '+(selected===c.id?'active':'')} onClick={()=>select(c.id)}>
      {i+1} · <span translate="no">{photos.find(p=>p.id===c.id)?.name}</span></button>
      <button className="secondary small" disabled={i===0} onClick={()=>reorder(i,-1)}>前移</button>
      <button className="secondary small" disabled={i===cells.length-1} onClick={()=>reorder(i,1)}>后移</button></div>)}
    {active&&<div className="output-position">{(['x','y'] as const).map(axis=><label key={axis}>{axis==='x'?'水平取景':'垂直取景'}
      <input type="range" min={0} max={100} value={Math.round(active[axis]*100)} onChange={e=>setCells(cells.map(c=>c.id===selected?{...c,[axis]:e.target.valueAsNumber/100}:c))}/></label>)}</div>}
    <small>保存前请检查每格人脸与文字。拼图采用各照片已应用的编辑，并移除拍摄位置与相机信息。</small></fieldset>
    {error&&<p className="field-error" role="alert">{error} <button disabled={busy} onClick={()=>retry(v=>v+1)}>重新读取预览</button></p>}
    {written&&<p role="status"><span translate="no">{written.path}</span> · {written.width} × {written.height} px · {written.bytes.toLocaleString()} B</p>}
    <div className="dialog-actions"><button className="secondary" disabled={busy} onClick={close}>关闭</button>
    <button className="primary" disabled={busy||!ready||!!error} onClick={()=>void write()}>另存分享拼图</button></div>
  </Modal>;
}
