import React,{useEffect,useMemo,useState} from 'react';
import {invoke,messageOf,Photo} from './model';
import {Modal} from './widgets';

const labels={none:'无导出记录',stale:'修改后过期',missing:'成品丢失',replaced:'文件有变化',current:'已是最新',offline:'位置不可用',unknown:'检查失败'} as const;
type Row={id:string;status:keyof typeof labels;path?:string;width?:number;height?:number;bytes?:number;changed?:boolean};

export function OutputReview({photos,close,choose}:{photos:Photo[];close:()=>void;choose:(p:Photo)=>void}){
  const [spec,setSpec]=useState(''),[profiles,setProfiles]=useState<{id:string;name:string}[]>([]);
  const [records,setRecords]=useState<Row[]>([]),[error,setError]=useState('');
  const [round,refresh]=useState(0),[tag,setTag]=useState('all'),[term,search]=useState(''),[limit,more]=useState(60);
  const index=useMemo(()=>new Map(photos.map(p=>[p.id,p])),[photos]);
  useEffect(()=>{
    let live=true;
    void invoke<{id:string;name:string}[]>('shareProfiles',{}).then(list=>{if(live)setProfiles(list);}).catch(e=>{if(live)setError(messageOf(e));});
    return ()=>{live=false;};
  },[]);
  useEffect(()=>{
    let live=true;setRecords([]);setError('');more(60);
    void (async()=>{
      for(let i=0;live&&i<photos.length;i+=40){
        const batch=await invoke<Row[]>('checkLibraryOutputs',{ids:photos.slice(i,i+40).map(p=>p.id),profile:spec});
        if(live)setRecords(v=>v.concat(batch));
      }
    })().catch(e=>{if(live)setError(messageOf(e));});
    return ()=>{live=false;};
  },[photos,round,spec]);
  const counts=useMemo(()=>{const c:Record<string,number>={all:records.length};for(const r of records)c[r.status]=(c[r.status]||0)+1;return c;},[records]);
  const rows=records.filter(r=>(tag==='all'||r.status===tag)&&[index.get(r.id)?.path,r.path].join(' ').toLocaleLowerCase().includes(term.trim().toLocaleLowerCase()));
  return <Modal title="检查待重导照片" close={close} className="output-review">
    <div className="review-controls">
      <select aria-label="检查分享规格" value={spec} onChange={e=>{setTag('all');setRecords([]);setSpec(e.target.value);}}>
        <option value="">最近一次导出</option>{profiles.map(p=><option key={p.id} value={p.id}>{p.name}</option>)}</select>
      <input aria-label="筛选成品路径" placeholder="文件名或目录" value={term} onChange={e=>{search(e.target.value);more(60);}}/>
      <button className="secondary small" type="button" onClick={()=>refresh(round+1)}>重新检查</button>
      <span role="status">{records.length} / {photos.length}</span>
    </div>
    <p className="review-tip">按本机照片和分享规格的最新记录核对配方、文件体积与修改时间。旧版仅保留最近的单张导出。网络目录需另行核实。</p>
    <div className="review-tabs">{['all',...Object.keys(labels)].map(s=><button type="button" key={s} aria-pressed={tag===s} onClick={()=>{more(60);setTag(s);}}>
      {s==='all'?'全部':labels[s as keyof typeof labels]} {counts[s]||0}</button>)}</div>
    {error&&<p role="alert">{error}</p>}
    <section className="output-list">{rows.slice(0,limit).map(r=>{
      const p=index.get(r.id);if(!p)return null;
      return <button type="button" key={r.id} data-status={r.status} data-id={p.id} onClick={()=>choose(p)}>
        <span><strong translate="no">{p.name}</strong><small translate="no" title={p.path}>{p.path}</small>
          {r.path&&<small translate="no" title={r.path}>→ {r.path}</small>}</span>
        <span>{r.path?r.width+' × '+r.height:''}</span><b>{labels[r.status]}</b></button>;
    })}</section>
    {!rows.length&&records.length===photos.length&&<p>当前筛选没有匹配照片。</p>}
    {rows.length>limit&&<button type="button" className="secondary small" onClick={()=>more(limit+60)}>再看 60 张</button>}
  </Modal>;
}
