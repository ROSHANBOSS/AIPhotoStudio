import React,{useEffect,useState} from 'react';
import {invoke,messageOf} from './model';

export function useRecoverySchedule(enabled:boolean){
  useEffect(()=>{
    if(!enabled)return;
    let live=true,pending=false;
    async function tick(){
      if(!live||pending)return;
      pending=true;
      try{await invoke('pointTick');}catch{/* The status dialog also reports persisted backup errors. */}
      finally{pending=false;if(live)window.dispatchEvent(new Event('recoveryStatusChanged'));}
    }
    const start=window.setTimeout(tick,1500),timer=window.setInterval(tick,60000);
    return ()=>{live=false;window.clearTimeout(start);window.clearInterval(timer);};
  },[enabled]);
}
type Policy={enabled:boolean;folder:string;days:number;keep:number;last:string;error:string;linked:number;points:string[]};
export function RecoveryPoints({disabled,restore}:{disabled:boolean;restore:()=>void}){
  const [policy,setPolicy]=useState<Policy>(),[busy,setBusy]=useState(false),[error,setError]=useState('');
  const [days,setDays]=useState(1),[keep,setKeep]=useState(3);
  const [originals,setOriginals]=useState<{path:string;volume:string;available:boolean}[]>();
  useEffect(()=>{
    let live=true;
    function refresh(){void invoke<Policy>('pointStatus').then(p=>{if(live)setPolicy(p);}).catch(e=>{if(live)setError(messageOf(e));});}
    refresh();window.addEventListener('recoveryStatusChanged',refresh);
    return ()=>{live=false;window.removeEventListener('recoveryStatusChanged',refresh);};
  },[]);
  useEffect(()=>{if(policy){setDays(policy.days);setKeep(policy.keep);}},[policy?.days,policy?.keep]);
  useEffect(()=>setOriginals(undefined),[policy?.last,policy?.folder]);
  async function change(method:'pointRun'|'pointConfigure',enabled:boolean,choose=false){
    setBusy(true);setError('');
    try{setPolicy(await invoke<Policy>(method,{enabled,days,keep,choose}));}
    catch(e){setError(messageOf(e));setPolicy(await invoke<Policy>('pointStatus'));}
    finally{setBusy(false);}
  }
  const locked=busy||disabled||!policy;
  return <details className="recovery-points"><summary>定期恢复点</summary>
    <p>程序运行时，按周期为有新编辑的图库创建恢复点。文件选择器引用的原片需另行携带。</p>
    <p><span>备份目录</span> · <span translate="no">{policy?.folder||'—'}</span></p>
    <div className="button-line"><button className="secondary small" disabled={locked} onClick={()=>void change('pointConfigure',true,true)}>选择备份目录并启用</button>
      {policy?.folder&&<button className="secondary small" disabled={locked} onClick={()=>void change('pointConfigure',!policy.enabled)}>{policy.enabled?'暂停定期备份':'启用定期备份'}</button>}</div>
    <label>备份周期（天）<input type="number" min={1} max={30} value={days} onChange={e=>setDays(Number(e.target.value))}/></label>
    <label>保留份数<input type="number" min={1} max={20} value={keep} onChange={e=>setKeep(Number(e.target.value))}/></label>
    <div className="button-line"><button className="secondary small" disabled={locked||!policy?.folder||!Number.isInteger(days)||days<1||days>30||!Number.isInteger(keep)||keep<1||keep>20} onClick={()=>void change('pointConfigure',!!policy?.enabled)}>保存周期与份数</button>
      <button className="secondary small" disabled={locked||!policy?.enabled} onClick={()=>void change('pointRun',true)}>立即创建恢复点</button>
      <button className="secondary small" disabled={locked} onClick={restore}>从目录恢复点恢复</button></div>
    {policy?.last?<><p><span>最近成功备份</span> · <time>{new Date(policy.last).toLocaleString(document.documentElement.lang)}</time></p>
      <p><span>需单独携带</span> · {policy.linked}</p><p translate="no">{policy.points[0]}</p>
      <button className="text-button" disabled={locked} onClick={()=>void invoke<NonNullable<typeof originals>>('pointOriginals').then(setOriginals).catch(e=>setError(messageOf(e)))}>查看此恢复点未包含的原片</button>
      {originals&&<ul>{originals.map(o=><li key={o.path}><span translate="no">{o.path}</span> · <span>{o.volume==='external'?'外置盘原片':'引用原片'}</span> · <span>{o.available?'已核验':'离线或未核验'}</span></li>)}</ul>}</>:<p>尚无成功的定期备份。</p>}
    {(error||policy?.error)&&<p className="field-error" role="alert">{error||policy?.error}</p>}
  </details>;
}
