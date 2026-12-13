import React,{useEffect,useState} from 'react';
import {Snapshot,invoke,messageOf} from './model';
import {Modal} from './widgets';
import {RecoveryPoints} from './library-recovery';

type Disk={root:string;originals:number;unknown:number;edits:number;backups:number;previews:number;browser:number;released:number;last?:string};
type Transfer={path:string;photos:number;assets?:number;missing?:number;names?:string[]};
type LocationOffer={ticket:string;item:{root:string;channel:string;status:string;schema:number;photos:number;drafts:number}};
type Inventory={albums?:{id:string;ids:string[];more:number;bytes:number;unknown:number;missing:number;stamp:string}[];total:number;carried:number;external:number;offline:number;rows:{id:string;path:string;volume:string;available:boolean;inPackage:boolean}[]};
const size=(bytes:number)=>bytes<1024?bytes+' B':bytes<1048576?(bytes/1024).toFixed(1)+' KiB':bytes<1073741824?(bytes/1048576).toFixed(1)+' MiB':(bytes/1073741824).toFixed(2)+' GiB';
async function carryOldPreferences(state:Snapshot){
  const prefix='aiphoto/people/1/';
  let keys:string[]=[];
  try{keys=Object.keys(localStorage).filter(k=>k.startsWith(prefix));}catch{return;}
  for(const key of keys){
    let pair:unknown,pref:string|null;
    try{pair=JSON.parse(key.slice(prefix.length));pref=localStorage.getItem(key);}catch{continue;}
    if(Array.isArray(pair)&&pair[0]===state.dataRoot&&typeof pair[1]==='string'&&pref)
      await invoke('libraryPeople',{id:pair[1],preference:pref,onlyIfMissing:true});
  }
}
export function LibraryStorage({state,close}:{state:Snapshot;close:()=>void}){
  const [disk,setDisk]=useState<Disk>(),[busy,setBusy]=useState(''),[error,setError]=useState(''),[report,setReport]=useState<Transfer>();
  const [note,setNote]=useState('');
  const [places,setPlaces]=useState<LocationOffer[]>([]),[selection,setSelection]=useState<LocationOffer>(),[inventory,setInventory]=useState<Inventory>();
  const [project,setProject]=useState('');
  const selected=inventory?.albums?.find(a=>a.id===project);
  const albumIds=new Set(selected?.ids);
  const [retryBackup,setRetryBackup]=useState(false);
  const refreshPlaces=()=>invoke<LocationOffer[]>('libraryLocations').then(setPlaces);
  useEffect(()=>{void refreshPlaces().catch(e=>setError(messageOf(e)));},[]);
  async function location(kind:'choose'|'create'|'open',entry?:LocationOffer){
    setBusy('正在打开图库…');setError('');
    try{
      if(kind==='open'&&entry){
        const copy=await invoke<LocationOffer|boolean|null>('libraryOpenChoice',{ticket:entry.ticket});
        if(copy&&typeof copy==='object'){setSelection(copy);await refreshPlaces();setNote('图库副本已校验，可以打开。');}
      }
      else{
        const offer=await invoke<LocationOffer|null>(kind==='choose'?'libraryChoose':'libraryCreate');
        if(offer){setSelection(offer);if(kind==='create')await refreshPlaces();}
      }
    }catch(e){setError(messageOf(e));}finally{setBusy('');}
  }
  useEffect(()=>{let live=true;void invoke<Disk>('libraryDisk').then(v=>{if(live)setDisk(v);}).catch(e=>{if(live)setError(messageOf(e));});return ()=>{live=false;};},[]);
  async function act(kind:'clear'|'backup'|'restore'|'pointRestore'|'open'|'refresh'){
    setBusy(({clear:'正在清理预览…',backup:'正在打包编辑资料…',restore:'正在校验并恢复图库…',pointRestore:'正在校验并恢复图库…',open:'正在打开图库…',refresh:'正在统计…'})[kind]);setError('');setNote('');
    try{
      if(kind==='open'){await invoke('libraryOpenRestored');return;}
      if(kind==='clear'||kind==='refresh'){
        const info=await invoke<Disk>(kind==='clear'?'libraryClearPreviews':'libraryDisk');setDisk(info);
        if(kind==='clear')setNote('已清理 '+size(info.released)+' 照片预览。再次打开照片会按需生成。');
        return;
      }
      if(kind==='backup'){
        setReport(undefined);
        if(!inventory){setInventory(await invoke<Inventory>('libraryPreflight'));return;}
        await carryOldPreferences(state);
      }
      const value=await invoke<Transfer|null>(kind==='backup'?'libraryBackup':kind==='pointRestore'?'pointRestore':'libraryRestore',
        kind==='backup'&&selected?{project:selected.id,stamp:selected.stamp}:{});
      if(value){setReport(value);setRetryBackup(false);if(kind!=='backup'){setDisk(await invoke<Disk>('libraryDisk'));await refreshPlaces();}}
    }catch(e){setError(messageOf(e));if(kind==='backup'&&inventory)setRetryBackup(true);}finally{setBusy('');}
  }
  return <Modal title="图库与空间" close={busy?()=>{}:close}>
    <h3>当前图库</h3><p translate="no">{state.dataRoot}</p><h3>最近打开的图库</h3>
    {places.map(p=><div key={p.item.root}><button className="text-button" disabled={!!busy} onClick={()=>setSelection(p)}><span translate="no">{p.item.root}</span></button>
      {p.item.status==='offline'&&<span>离线</span>}</div>)}
    <div className="button-line"><button className="secondary small" disabled={!!busy} onClick={()=>void location('choose')}>选择已有图库</button><button className="secondary small" disabled={!!busy} onClick={()=>void location('create')}>新建图库</button></div>
    {selection&&<div className="transfer-report"><p translate="no">{selection.item.root} / {selection.item.channel}</p>{['ready','copy'].includes(selection.item.status)?<>
      <p><span>照片数</span> {selection.item.photos} · <span>有草稿的照片</span> {selection.item.drafts} · SQLite v{selection.item.schema}</p>
      <button className="primary small" disabled={!!busy} onClick={()=>void location('open',selection)}>{selection.item.status==='copy'?'复制到新目录并继续':'确认在新窗口打开'}</button></>:<p>{selection.item.status==='offline'?'目录离线或此通道没有图库。':selection.item.status==='incomplete'?'图库复制未完成，请重新生成副本。':'图库版本不兼容，请用原版本备份。'}</p>}</div>}
    <RecoveryPoints disabled={!!busy} restore={()=>void act('pointRestore')}/>
    <h3>图库占用</h3>{disk?<><dl className="storage-sizes"><dt>原片引用 <small>按登记大小，可能在其他磁盘</small></dt><dd>{size(disk.originals)}{disk.unknown>0?'，另有 '+disk.unknown+' 张大小未知':''}</dd>
      <dt>编辑资料与个人预设</dt><dd>{size(disk.edits)}</dd><dt>升级前的数据库备份</dt><dd>{size(disk.backups)}</dd>
      <dt>可重建的照片预览</dt><dd>{size(disk.previews)}</dd><dt>桌面界面数据</dt><dd>{size(disk.browser)}</dd></dl>
      <div className="button-line"><button className="secondary small" disabled={!!busy||!disk.previews} onClick={()=>void act('clear')}>清理照片预览 · {size(disk.previews)}</button>
      <button className="text-button" disabled={!!busy} onClick={()=>void act('refresh')}>重新统计</button></div></>:<p>正在统计占用…</p>}
    <h3>备份或换电脑</h3><p className="dialog-note">图库包包含编辑历史、草稿和拖入或粘贴的照片。通过文件选择器引用的原片需要单独携带。</p>
    {inventory&&<div>
      {!!inventory.albums?.length&&<label>随整库附带相册原片 <select disabled={!!busy} value={project} onChange={e=>{setProject(e.target.value);setError('');}}>
        <option value="">仅保留默认原片</option>
        {inventory.albums.map(a=><option key={a.id} value={a.id}>{state.projects?.find(p=>p.id===a.id)?.name??a.id} · {a.ids.length}</option>)}
      </select></label>}
      {selected&&<div className="dialog-note">
        <p>以下仍是整库备份。仅额外携带所选相册的原片，不适合分享给他人。</p>
        <span>额外携带</span> {selected.more} · <span>未压缩估计</span> {size(selected.bytes)}
        {selected.unknown>0&&<> · <span>大小未知</span> {selected.unknown}</>}
        {selected.missing>0&&<p role="alert" className="field-error">请先找回选中相册中的离线原片。</p>}
      </div>}
      <p><span>随包带走</span> {inventory.carried+(selected?.more??0)} · <span>需单独携带</span> {inventory.total-inventory.carried-(selected?.more??0)} · <span>外置盘原片</span> {inventory.external} · <span>离线或未核验</span> {inventory.offline}</p>
      <details><summary>查看本地原片清单</summary>{inventory.rows.map((row,i)=><p key={i}><span translate="no">{row.path}</span> · <span>{row.inPackage?'随包带走':albumIds.has(row.id)?'随所选相册带走':'需单独携带'}</span> · <span>{row.available?'已核验':'离线或未核验'}</span></p>)}</details></div>}
    <div className="button-line"><button className="primary small" disabled={!!busy||!!selected?.missing} onClick={()=>void act('backup')}>{retryBackup?'更换位置重试备份':inventory?'选择位置并备份':'备份整库'}</button>
      <button className="secondary small" disabled={!!busy} onClick={()=>void act('restore')}>从备份恢复</button>
      {disk?.last&&<button className="secondary small" title={disk.last} disabled={!!busy} onClick={()=>void act('open')}>打开已恢复的图库</button>}</div>
    {report&&<div className="transfer-report"><strong>{report.missing===undefined?'已备份 '+report.photos+' 条照片记录':'已恢复 '+report.photos+' 张在库照片'}</strong><p>{report.path}</p>
      {report.missing!==undefined&&<p>{report.missing?'有 '+report.missing+' 张需要在新图库点「找回原片」：'+(report.names??[]).join('、'):'所有在库原片均可在当前电脑定位。'}</p>}</div>}
    {(busy||note)&&<p role="status">{busy||note}</p>}{error&&<p className="field-error" role="alert">{error}</p>}
  </Modal>;
}
