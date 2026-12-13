import React,{useState} from 'react';
import type {Photo} from './model';
import type {AreaSelection} from './set-match-suggestions';

type Picks=Record<string,AreaSelection>;
type Pair={picks:Picks;excluded:boolean};
const letters='ABCDEFG'; // existing limit of seven additional local masks per photo
function overlaps(a:AreaSelection,b:AreaSelection){
  const first=a.regions.skin,second=b.regions.skin;
  if(!first||!second||a.digest!==b.digest)return false;
  if((a.person!=null&&a.person===b.person)||(first.maskId&&first.maskId===second.maskId))return true;
  const m=first.effect??first,n=second.effect??second;
  // Use conservative bounds, including the face effect, not only its cheek sample.
  return Math.abs(m.x-n.x)<m.rx+n.rx&&Math.abs(m.y-n.y)<m.ry+n.ry;
}

export function usePersonSamples(){
  const [pairs,setPairs]=useState<Pair[]>([{picks:{},excluded:false}]);
  const [active,select]=useState(0);
  const current=pairs[active];
  function clear(){select(0);setPairs([{picks:{},excluded:false}]);}
  function edit(change:(p:Picks)=>Picks){
    setPairs(all=>all.map((p,i)=>i===active&&!p.excluded?{...p,picks:change(p.picks)}:p));
  }
  function conflict(id:string,here:AreaSelection|undefined=current.picks[id]){
    if(!here)return '';
    const found=pairs.findIndex(({picks},i)=>i!==active&&picks[id]&&overlaps(here,picks[id]));
    return found<0?'':letters[found];
  }
  function controls(reset:()=>void,disabled:boolean,ref:string){
    return <div className="set-tools" aria-label="多人肤色对应">
      <label>对应组 <select aria-label="肤色对应组" disabled={disabled} value={active}
        onChange={e=>{reset();select(Number(e.target.value));}}>
        {pairs.map(({picks,excluded},i)=><option key={i} value={i}>{letters[i]} · {excluded?'已排除':
          picks[ref]?.regions.skin?picks[ref].person?'基准人物 '+picks[ref].person:'手圈基准':'待取样'}</option>)}
      </select></label>
      <button type="button" className="secondary small" disabled={disabled||pairs.length>=letters.length}
        onClick={()=>{reset();select(pairs.length);setPairs(all=>[...all,{picks:{},excluded:false}]);}}>新增一人</button>
      <label><input type="checkbox" checked={current.excluded} disabled={disabled}
        onChange={()=>{reset();setPairs(all=>all.map((p,i)=>i===active?{...p,excluded:!p.excluded}:p));}}/>排除此人</label>
      {current.excluded&&<span role="status">已保留取样，此人不参与拟合。</span>}
    </div>;
  }
  function notes(){
    return JSON.stringify(pairs.map(({picks,excluded})=>({excluded,picks:Object.fromEntries(
      Object.entries(picks).map(([id,pick])=>{
        const {revision,digest,person,side,suggested,skipped,omitted}=pick;
        return [id,{revision,digest,person,side,suggested,skipped,omitted,regions:{skin:pick.regions.skin}}];
      }))})));
  }
  function read(raw:string,reference:string,photos:Photo[]){
    const data=JSON.parse(raw) as Pair[];
    const rev=new Map(photos.map(p=>[p.id,p.revision??0]));
    if(!Array.isArray(data)||data.length===0||data.length>letters.length||data.some(group=>
      typeof group.excluded!=='boolean'||!group.picks||Object.keys(group.picks).length>0&&!group.picks[reference]?.regions?.skin||
      Object.entries(group.picks).some(([id,pick])=>!rev.has(id)||rev.get(id)!==pick.revision||!pick.digest||!pick.regions)))
      throw Error('照片已变化，请重新取样。');
    return data;
  }
  function replace(data:Pair[]){select(0);setPairs(data);}
  return {current,active,clear,edit,conflict,controls,notes,read,replace,
    savable:(ref:string)=>pairs.some(p=>p.picks[ref]?.regions.skin)&&pairs.every(p=>!Object.keys(p.picks).length||p.picks[ref]?.regions.skin)};
}
