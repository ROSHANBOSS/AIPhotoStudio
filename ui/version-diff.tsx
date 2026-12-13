import React,{useState} from 'react';
import {Control,Photo,Values,displayValue,manualGroup} from './model';

type Snapshot={settings:Values;faceKey?:string|null};
export type RestoreOptions={
  controls:Control[];locks:string[];busy:boolean;
  restore:(source:Photo,keys:string[])=>void;
};
export function VersionDiff({other,base,from,options}:{other:Photo;base:Snapshot;from:Snapshot;options:RestoreOptions}){
  const [chosen,set]=useState<string[]>([]);
  const lookup=new Map(options.controls.map(c=>[c.key,c]));
  const parts=new Map<string,Control[]>();
  const faces=base.faceKey&&base.faceKey===from.faceKey;
  for(const k of new Set([...Object.keys(base.settings),...Object.keys(from.settings)])){
    const c=lookup.get(k);
    if(!c||(base.settings[k]??0)===(from.settings[k]??0))continue;
    const who=k.match(/^portrait_p(\d+)_/);
    const name=k.startsWith('frame_')?'构图':(who?'人脸 '+who[1]+' · ':'')+manualGroup(c);
    if(!parts.has(name))parts.set(name,[]);
    parts.get(name)!.push(c);
  }
  const linked=(k:string)=>k.startsWith('frame_')?'frame':k.startsWith('knot_')?k.slice(0,-1):k;
  const disabled=(c:Control)=>options.locks.some(k=>linked(c.key)===linked(k)&&
    (!k.startsWith('frame_')||(base.settings[k]??0)!==(from.settings[k]??0)))||(!faces&&c.key.startsWith('portrait_'));
  const keys=Array.from(parts.values()).flat().filter(c=>!disabled(c)&&chosen.includes(linked(c.key))).map(c=>c.key);
  function toggle(items:Control[],on:boolean){
    const group=new Set(items.filter(c=>!disabled(c)).map(c=>linked(c.key)));
    set(old=>on?[...new Set([...old,...group])]:old.filter(key=>!group.has(key)));
  }
  return <details className="version-diff">
    <summary>按组恢复设置</summary>
    <p>仅修改当前编辑的版本。右边数值来自 <b translate="no">{String(other.versionName||other.name)}</b>。构图和同一点坐标分别联动。蒙版、资源及不同定位的人脸不参与恢复。</p>
    {!parts.size?<p>可比较的设置相同。</p>:
      <div style={{maxHeight:'28vh',overflow:'auto'}}>{[...parts].map(([name,items])=>{
        const all=items.filter(c=>!disabled(c));
        return <div key={name} style={{marginBottom:8}}>
          <label style={{display:'flex',gap:6,fontWeight:600}}>
            <input type="checkbox" disabled={options.busy||!all.length} checked={!!all.length&&all.every(c=>keys.includes(c.key))}
              onChange={e=>toggle(items,e.target.checked)}/>{name}</label>
          {items.map(c=><label key={c.key} style={{display:'flex',alignItems:'center',gap:6,margin:'5px 0 0 16px',flexWrap:'wrap'}}>
            <input type="checkbox" data-restore={c.key} checked={keys.includes(c.key)} disabled={options.busy||disabled(c)} onChange={e=>toggle([c],e.target.checked)}/>
            {c.label}<span style={{marginLeft:'auto',fontVariantNumeric:'tabular-nums'}}>{displayValue(base.settings[c.key]??0,c)} → {displayValue(from.settings[c.key]??0,c)}</span>
            {disabled(c)&&<small>{!faces&&c.key.startsWith('portrait_')?'定位不同':'已锁定'}</small>}
          </label>)}
        </div>;
      })}</div>}
    <button className="primary small" disabled={!keys.length||options.busy} onClick={()=>options.restore(other,keys)}>恢复到当前版本</button>
  </details>;
}
