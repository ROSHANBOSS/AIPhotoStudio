import React,{useEffect,useState} from 'react';
import {invoke,messageOf,Photo,Preview} from './model';
import {detectPortraits} from './portrait-detector';
import {Modal} from './widgets';

// Pick the crop offset in the same free margin used by ExportCanvas.
// Leave the current framing untouched if any detected face would be clipped.
export function positionFaces(meshes:string[],aspect:number,sourceAspect:number){
  if(!meshes.length||!(sourceAspect>0&&aspect>0))return null;
  const heads=meshes.map(raw=>{
    const data=new DataView(Uint8Array.from(atob(raw),c=>c.charCodeAt(0)).buffer);
    if(data.byteLength!==478*4)throw new Error('无法读取人脸坐标。');
    const coord=(n:number)=>Array.from({length:468},(_,i)=>data.getUint16(i*4+n,true)/65535);
    const x=coord(0),y=coord(2);
    return [Math.min(...x),Math.max(...x),Math.min(...y),Math.max(...y)];
  });
  function fit(start:number,span:number,aim:number){
    if(span>=.999999)return .5;
    const lo=Math.min(...heads.map(b=>b[start])),hi=Math.max(...heads.map(b=>b[start+1]));
    const room=1-span;
    if(hi-lo>span)return null;
    const bias=(lo+hi)/2-span*aim;
    const from=Math.max(0,hi-span),to=Math.min(room,lo);
    return Math.min(to,Math.max(from,bias))/room;
  }
  const x=fit(0,aspect/sourceAspect,.5),y=fit(2,sourceAspect/aspect,.39);
  return x===null||y===null?null:{x,y};
}
type Cell={id:string;revision:number;x:number;y:number};
export function CollageDialog({photos,close,development=false}:{photos:Photo[];close:()=>void;development?:boolean}){
  const [cells,setCells]=useState<Cell[]>([]),[query,setQuery]=useState(''),[selected,select]=useState('');
  const [layout,setLayout]=useState('row'),[size,setSize]=useState(800),[format,setFormat]=useState('jpeg');
  const [view,setView]=useState<{key:string;preview:Preview;sources:string[]}>(),[error,setError]=useState(''),[busy,working]=useState(false);
  const [written,setWritten]=useState<{path:string;width:number;height:number;bytes:number}>(),[attempt,retry]=useState(0);
  const [paper,setPaper]=useState('a4'),[orientation,setOrientation]=useState('portrait'),[fitting,setFit]=useState('pad');
  const [framing,setFraming]=useState(''),[previous,remember]=useState<{id:string;x:number;y:number}>();
  const [outer,setMargin]=useState(5),[gap,setGap]=useState(3),[bleed,setBleed]=useState(0);
  const print=development&&layout==='print',margin=bleed?0:outer,fit=bleed?'crop':fitting;
  const [short,long]=paper==='a4'?[2480,3508]:paper==='a5'?[1748,2480]:[1200,1800];
  const [pw,ph]=orientation==='portrait'?[short,long]:[long,short];
  const trim=(pixels:number)=>3500/(pixels+70)+'%';
  const options=print?{paper,orientation,fit,margin,gap,bleed}:{};
  const key=JSON.stringify({cells,layout,...options}),active=cells.find(c=>c.id===selected);
  const valid=cells.length>=(print?1:2),ready=valid&&view?.key===key;
  useEffect(()=>{setError('');setWritten(undefined);if(!valid||ready)return;
    let live=true;const timer=window.setTimeout(()=>void invoke<{preview:Preview;sources:string[]}>('collagePreview',JSON.parse(key))
      .then(r=>{if(live)setView({...r,key});}).catch(e=>{if(live)setError(messageOf(e));}),180);
    return()=>{live=false;clearTimeout(timer);};
  },[key,valid,attempt,ready]);
  useEffect(()=>{setFraming('');},[layout,paper,orientation,fit,bleed,margin,gap]);
  const matches=photos.filter(p=>p.name.toLocaleLowerCase().includes(query.trim().toLocaleLowerCase()));
  function toggle(p:Photo){
    setFraming('');if(p.id===previous?.id)remember(undefined);
    if(cells.some(c=>c.id===p.id)){const next=cells.filter(c=>c.id!==p.id);setCells(next);if(selected===p.id)select(next[0]?.id||'');}
    else if(cells.length<4){setCells([...cells,{id:p.id,revision:p.revision??0,x:.5,y:.5}]);select(p.id);}
  }
  function reorder(i:number,d:number){setFraming('');const next=[...cells];[next[i],next[i+d]]=[next[i+d],next[i]];setCells(next);}
  async function frameFace(){
    if(!active||!ready||!view||busy)return;
    const i=cells.indexOf(active);
    working(true);setFraming('正在本机定位人脸…');
    try{
      const r=await invoke<{preview:Preview;source:string;aspect:number}>('collagePreview',{...JSON.parse(key),focusCell:i});
      if(r.source!==view.sources[i])throw new Error('原片已变化，请重新打开拼图。');
      const img=new Image();img.src=r.preview.image;await img.decode();
      const {meshes}=await detectPortraits(img);
      const next=positionFaces(meshes,r.aspect,img.naturalWidth/img.naturalHeight);
      if(!next){setFraming(meshes.length?'无法同时保留所有人脸。请改用完整保留。':'未找到人脸，已保留原取景。');return;}
      if(Math.abs(next.x-active.x)+Math.abs(next.y-active.y)>1e-8)
        remember({id:active.id,x:active.x,y:active.y});
      setCells(cells.map(c=>c.id===active.id?{...c,...next}:c));
      setFraming('第 '+(i+1)+' 格已按 '+meshes.length+' 张人脸取景，请检查发顶和下巴。');
    }catch(e){setFraming(messageOf(e));}
    finally{working(false);}
  }
  async function write(){
    if(!ready||!view)return;working(true);setError('');setWritten(undefined);
    try{const result=await invoke<{cancelled?:boolean;path:string;width:number;height:number;bytes:number}>('collageExport',
      {cells:cells.map((c,i)=>({...c,source:view.sources[i]})),layout,size,format,...options});
      if(!result.cancelled)setWritten(result);
    }catch(e){setError(messageOf(e));}finally{working(false);}
  }
  return <Modal title="分享拼图" close={busy?()=>{}:close}><fieldset className="export-fields" disabled={busy}>
    <label>{print?'从图库选择 1 至 4 张照片':'从图库选择 2 至 4 张照片'}<input aria-label="搜索拼图照片" value={query} onChange={e=>setQuery(e.target.value)}/></label>
    <div className="collage-photos">{matches.map(p=><label key={p.id} title={p.path}><input type="checkbox" checked={cells.some(c=>c.id===p.id)}
      disabled={cells.length===4&&!cells.some(c=>c.id===p.id)} onChange={()=>toggle(p)}/><span translate="no">{p.name}</span></label>)}</div>
    <div className="export-grid"><label>拼图排列<select aria-label="拼图排列" value={layout} onChange={e=>setLayout(e.target.value)}><option value="row">横向并排</option>
      <option value="grid">两列网格</option><option value="stack">竖向长图</option>{development&&<option value="print">印刷排版</option>}</select></label>
      {!print&&<label>每格短边<select aria-label="每格短边" value={size} onChange={e=>{setSize(Number(e.target.value));setWritten(undefined);}}>{[480,800,1200,1600].map(v=><option key={v} value={v}>{v} px</option>)}</select></label>}
      <label>文件格式<select aria-label="文件格式" value={format} onChange={e=>{setFormat(e.target.value);setWritten(undefined);}}><option value="jpeg">JPEG</option><option value="png">PNG</option></select></label></div>
    {print&&<><div className="export-grid">
      <label>纸张<select aria-label="纸张" value={paper} onChange={e=>setPaper(e.target.value)}>
        <option value="a4">A4 · 210 × 297 mm</option><option value="a5">A5 · 148 × 210 mm</option>
        <option value="6in">4 × 6 in</option></select></label>
      <label>纸张方向<select aria-label="纸张方向" value={orientation} onChange={e=>setOrientation(e.target.value)}>
        <option value="portrait">纵向</option><option value="landscape">横向</option></select></label>
      <label>照片适配<select aria-label="照片适配" disabled={!!bleed} value={fit} onChange={e=>setFit(e.target.value)}>
        <option value="pad">完整保留</option><option value="crop">裁满格子</option></select></label>
      <label>外侧留白（毫米）<input aria-label="外侧留白" type="range" min={0} max={20} value={margin} disabled={!!bleed} onChange={e=>setMargin(e.target.valueAsNumber)}/>{margin}</label>
      <label>格间距（毫米）<input aria-label="格间距" type="range" min={0} max={12} value={gap} onChange={e=>setGap(e.target.valueAsNumber)}/>{gap}</label>
      </div>
      <label className="page-bleed"><input type="checkbox" checked={!!bleed} onChange={e=>setBleed(e.target.checked?3:0)}/>全版出血 3 mm</label>
      <small style={{display:'block'}}>{pw+(bleed?70:0)} × {ph+(bleed?70:0)} px · 300 ppi · sRGB<br/>{bleed?'向纸张四边各扩展 3 mm，按预览虚线裁切，虚线不会导出。':''}请先在照片信息中检查印刷软打样。</small></>}
    {valid&&view&&<div style={{position:'relative',display:'grid',justifyItems:'center',margin:'12px auto'}}><div style={{position:'relative',lineHeight:0,maxWidth:'100%'}}><img className="collage-proof" style={{margin:0,backgroundColor:format==='jpeg'?'white':'transparent',opacity:ready?1:.45}} src={view.preview.image} alt="拼图成品预览"/>
      {print&&!!bleed&&ready&&<span aria-hidden="true" style={{position:'absolute',pointerEvents:'none',border:'1px dashed #eaffee',
        boxShadow:'0 0 0 1px #0007',inset:trim(ph)+' '+trim(pw)}}/>}</div></div>}
    {valid&&!ready&&!error&&<small role="status">正在生成拼图预览…</small>}
    {cells.map((c,i)=><div className="button-line collage-cell" key={c.id}><button className={'secondary small '+(selected===c.id?'active':'')} onClick={()=>{select(c.id);setFraming('');}}>
      {i+1} · <span translate="no">{photos.find(p=>p.id===c.id)?.name}</span></button>
      <button className="secondary small" disabled={i===0} onClick={()=>reorder(i,-1)}>前移</button>
      <button className="secondary small" disabled={i===cells.length-1} onClick={()=>reorder(i,1)}>后移</button></div>)}
    {active&&(!print||fit==='crop')&&<div className="output-position">{(['x','y'] as const).map(axis=><label key={axis}>{axis==='x'?'水平取景':'垂直取景'}
      <input type="range" min={0} max={100} value={Math.round(active[axis]*100)} onChange={e=>setCells(cells.map(c=>c.id===selected?{...c,[axis]:e.target.valueAsNumber/100}:c))}/></label>)}</div>}
    {active&&print&&fit==='crop'&&<>
      <div className="button-line">
        <button className="secondary small" disabled={!ready} onClick={()=>void frameFace()}>按人脸取景</button>
        {previous?.id===active.id&&<button className="secondary small" onClick={()=>{
          setCells(cells.map(c=>c.id===active.id?{...c,x:previous.x,y:previous.y}:c));remember(undefined);setFraming('');
        }}>恢复取景</button>}
      </div>{framing&&<small role="status">{framing}</small>}</>}
    <small>保存前请检查每格人脸与文字。拼图采用各照片已应用的编辑，并移除拍摄位置与相机信息。</small></fieldset>
    {error&&<p className="field-error" role="alert">{error} <button disabled={busy} onClick={()=>{setView(undefined);retry(v=>v+1);}}>重新读取预览</button></p>}
    {written&&<p role="status"><span translate="no">{written.path}</span> · {written.width} × {written.height} px · {written.bytes.toLocaleString()} B</p>}
    <div className="dialog-actions"><button className="secondary" disabled={busy} onClick={close}>关闭</button>
    <button className="primary" disabled={busy||!ready||!!error} onClick={()=>void write()}>{print?'另存印刷排版':'另存分享拼图'}</button></div>
  </Modal>;
}
