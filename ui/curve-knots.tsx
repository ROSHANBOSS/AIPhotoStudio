import React,{useLayoutEffect,useState} from 'react';
import type {AdvancedProps} from './advanced';
import {clamp} from './model';

type Knot={x:number;y:number;key:string;index:number;locked:boolean};
type Props=AdvancedProps&{channel:string;color:string};

// Hermite interpolation in the 0..255 editing domain. The chart shows only the second
// stage, leaving the legacy editor above it identical for saved fixed-anchor recipes.
function trace(active:Knot[]){
  const points=[{x:0,y:0},...active,{x:255,y:255}];
  const delta=(i:number)=>(points[i+1].y-points[i].y)/(points[i+1].x-points[i].x);
  const slope=points.map((_,i)=>{
    if(i===0)return delta(0);
    if(i===points.length-1)return delta(i-1);
    const a=delta(i-1),b=delta(i);
    return a*b<=0?0:2*a*b/(a+b);
  });
  const xy=(x:number,y:number)=>x+' '+(255-y);
  let path='M0 255';
  for(let i=1;i<points.length;i++){
    const a=points[i-1],b=points[i],d=(b.x-a.x)/3;
    path+=' C'+xy(a.x+d,a.y+d*slope[i-1])+' '+xy(b.x-d,b.y-d*slope[i])+' '+xy(b.x,b.y);
  }
  return path;
}
export function KnotEditor({list,channel,color,values,locks,disabled,commit,rows,initialKey,version}:Props){
  const slots:Knot[]=Array.from({length:5},(_,i)=>{
    const key='knot_'+channel+'_'+(i+1);
    return {key,index:i,x:values[key+'_x']??0,y:values[key+'_y']??0,locked:locks.includes(key+'_x')||locks.includes(key+'_y')};
  });
  const active=slots.filter(p=>p.x>0);
  const free=slots.find(p=>!p.x&&!p.locked);
  const selected=slots.find(p=>initialKey?.startsWith(p.key+'_'));
  const [index,select]=useState(selected?.index??free?.index??active[0]?.index??0);
  const point=slots[index];
  const [x,setX]=useState(String(point.x||128)),[y,setY]=useState(String(point.x?point.y:128));
  const choose=(p:Knot)=>{select(p.index);setX(String(p.x||128));setY(String(p.x?p.y:128));};
  useLayoutEffect(()=>{choose(point);},[version]);
  const duplicate=active.some(p=>p.index!==index&&p.x===+x);
  const valid=x!==''&&y!==''&&Number.isInteger(+x)&&Number.isInteger(+y)&&+x>0&&+x<255&&+y>=0&&+y<=255&&!duplicate;
  const dirty=+x!==point.x||+y!==point.y,blocked=disabled||point.locked;
  const ordered=active.filter((p,i)=>active.findIndex(q=>q.x===p.x)===i).sort((a,b)=>a.x-b.x);
  const write=(x:number,y:number)=>commit({[point.key+'_x']:x,[point.key+'_y']:y},x?'应用自由点':'删除自由点');
  return <div className="point-curve">
    <p>在固定曲线之后调整。点图选坐标，再应用。输入为 1 至 254，输出为 0 至 255。每个通道最多五点。</p>
    <svg viewBox="0 0 255 255" role="img" aria-label="自由点坐标" style={{width:'100%',aspectRatio:'1',display:'block',maxHeight:265,cursor:'crosshair',touchAction:'none',background:'#191c20'}} preserveAspectRatio="xMidYMid meet"
      onPointerDown={e=>{
        if(disabled||e.button!==0)return;
        const matrix=e.currentTarget.getScreenCTM();if(!matrix)return;
        const pos=new DOMPoint(e.clientX,e.clientY).matrixTransform(matrix.inverse());
        if(pos.x<0||pos.y<0||pos.x>255||pos.y>255)return;
        const u=Math.round(clamp(pos.x,1,254)),v=Math.round(clamp(255-pos.y,0,255));
        const hit=active.find(p=>Math.hypot(p.x-u,p.y-v)<7);
        if(hit){choose(hit);return;}
        if(!point.locked){setX(String(u));setY(String(v));}
      }}>
      <path className="curve-grid" d="M0 64H255 M0 128H255 M0 192H255 M64 0V255 M128 0V255 M192 0V255"/>
      <path className="curve-reference" d="M0 255L255 0"/>
      <path d={trace(ordered)} fill="none" stroke={color} strokeWidth="2"/>
      {ordered.map(k=><circle key={k.key} cx={k.x} cy={255-k.y} r={index===k.index?6:4}
        stroke="#151a20" fill={k.locked?'#707781':k.index===index?'#ffcb86':'#f3ede6'}/>)}
      {valid&&dirty&&<circle cx={+x} cy={255-Number(y)} r="5" fill="none" stroke="#7de2ce" strokeWidth="2"/>}
    </svg>
    <div className="segment-actions" style={{display:'flex',gap:6,flexWrap:'wrap',margin:'10px 0'}}>
      {active.map(k=><button type="button" className="secondary small" style={{borderColor:k.index===index?color:undefined}} key={k.key} aria-pressed={k.index===index} onClick={()=>choose(k)}>{k.x} → {k.y}</button>)}
      <button type="button" className="secondary small" disabled={!free||disabled} onClick={()=>free&&choose(free)}>新增点</button>
    </div>
    <div style={{display:'flex',gap:10,flexWrap:'wrap'}}>
      {(['输入坐标','输出坐标'] as const).map((name,i)=><label key={name} style={{display:'grid',gap:4,flex:1}}>{name} <input type="number" aria-label={name} min={i?0:1} max={i?255:254} value={i?y:x}
        style={{width:'100%',minWidth:58,maxWidth:110}} step="1" disabled={blocked} onChange={e=>(i?setY:setX)(e.target.value)} /></label>)}
    </div>
    {point.locked?<p role="status">所选点已锁定。</p>:!valid?<p role="status">{duplicate?'同一输入只能有一个点。':'请输入范围内的整数。'}</p>:null}
    {ordered.length!==active.length&&<p className="set-area-warning">存在重复输入，按参数编号使用第一点。请移走或删除重叠点。</p>}
    <div className="segment-actions" style={{display:'flex',gap:6,marginBlock:10}}>
      <button type="button" className="primary small" disabled={blocked||!valid||!dirty} onClick={()=>write(+x,+y)}>{point.x?'更新自由点':'添加自由点'}</button>
      <button type="button" className="secondary small" disabled={blocked||!point.x} onClick={()=>write(0,0)}>删除自由点</button>
    </div>
    <details><summary>节点参数与锁定</summary>{rows(list.filter(c=>c.key.startsWith(point.key+'_')))}</details>
  </div>;
}
