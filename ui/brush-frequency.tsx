import React,{useEffect,useId,useState} from 'react';
import type {BrushStroke} from './model';
import type {LocalEditor} from './local';

export const frequencyTitles={
  dodge:'减淡笔',burn:'加深笔',detailWarm:'局部暖肤',detailCool:'局部冷肤',detailSoften:'柔化纹理',detailEnhance:'加强纹理',detailErase:'擦回精修'
} as const;
export type FrequencyTool=keyof typeof frequencyTitles;
export type FrequencyView='photo'|'tone'|'texture'|'grey';

export function frequencyTool(kind:string):kind is FrequencyTool {
  return Object.prototype.hasOwnProperty.call(frequencyTitles,kind);
}
export function opposite(kind:FrequencyTool):FrequencyTool {
  return kind==='dodge'?'burn':kind==='burn'?'dodge':
    kind==='detailWarm'?'detailCool':kind==='detailCool'?'detailWarm':
    kind==='detailEnhance'?'detailSoften':kind==='detailSoften'?'detailEnhance':kind;
}

const views:Record<FrequencyView,string>={photo:'成片',tone:'低频肤色',texture:'高频皮纹',grey:'中性灰'};

// Filters are attached only while the photo's brush overlay is mounted.
// Both the overview and the aligned 1:1 tiles use the same screen scale.
// Compare, peek, export and history always read unfiltered image data.
export function FrequencyOverlay({view}:{view:FrequencyView}){
  const id='skin'+useId().replace(/[^a-z0-9]/gi,'');
  if(view==='photo')return null;
  const grey=view==='grey',gain=grey?2.5:4;
  const marker='[data-frequency="'+id+'"]';
  const parent='.image-plane:has('+marker+')';
  return <svg aria-hidden="true" width="0" height="0" data-frequency={id} style={{position:'absolute',pointerEvents:'none'}}>
    <style>{parent+' > .main-image, '+parent+' > .exact-layer {filter:url(#'+id+');}'}</style>
    <defs><filter id={id} colorInterpolationFilters="sRGB" x="0%" y="0%" width="100%" height="100%">
      {view==='tone'?<feGaussianBlur stdDeviation="2" edgeMode="duplicate"/>:<>
        <feColorMatrix type="saturate" values="0"/>
        <feGaussianBlur stdDeviation={grey?1:.15} edgeMode="duplicate" result="signal"/>
        <feGaussianBlur in="signal" stdDeviation={grey?13:1.3} edgeMode="duplicate" result="average"/>
        <feComponentTransfer in="signal" result="offset">
          <feFuncR type="linear" slope={gain/(1+gain)} intercept={.5/(1+gain)}/>
          <feFuncG type="linear" slope={gain/(1+gain)} intercept={.5/(1+gain)}/>
          <feFuncB type="linear" slope={gain/(1+gain)} intercept={.5/(1+gain)}/>
        </feComponentTransfer>
        <feComposite in="offset" in2="average" operator="arithmetic" k2={gain+1} k3={-gain}/>
      </>}
    </filter></defs>
  </svg>;
}

export function drawFrequency(context:CanvasRenderingContext2D,w:number,h:number,strokes:BrushStroke[]){
  context.save();
  context.lineCap='round';context.lineJoin='round';
  for(const s of strokes){
    if(!frequencyTool(s.kind)||!s.points.length)continue;
    const p=s.points[0];
    context.strokeStyle=s.kind==='detailErase'?'#ffffff':s.kind==='dodge'||s.kind==='detailWarm'||s.kind==='detailEnhance'?'#ffcb6c':'#7ed1ff';
    context.globalAlpha=.34;
    context.lineWidth=2*Math.min(w,h)*s.radius;
    context.beginPath();context.moveTo(p.x*w,p.y*h);
    if(s.points.length===1)context.lineTo(p.x*w+.01,p.y*h);
    for(const point of s.points.slice(1))context.lineTo(point.x*w,point.y*h);
    context.stroke();
  }
  context.restore();
}

export function FrequencyPanel({local,locked}:{local:LocalEditor;locked:boolean}){
  const rows=local.strokes.map((s,i)=>({s,i})).filter(({s})=>frequencyTool(s.kind));
  const [picked,pick]=useState(-1);
  useEffect(()=>pick(-1),[local.photoKey,rows.length]);
  const index=rows.some(({i})=>i===picked)?picked:rows[rows.length-1]?.i;
  const stroke=local.strokes[index];
  return <fieldset className="local-extra-tools" disabled={locked||!local.ready||local.conflict}
    style={{padding:0,border:0,margin:'8px 0',minWidth:0}}>
    <h3>局部分频与中性灰</h3>
    <div className="brush-modes">{(Object.keys(frequencyTitles) as FrequencyTool[]).map(k=>
      <button key={k} type="button" aria-pressed={local.tool===k} className={local.tool===k?'selected':''}
        onClick={()=>local.setTool(k)}>{frequencyTitles[k]}</button>)}</div>
    {local.frequency&&<>
      <div className="brush-modes" role="group" aria-label="分频检查" style={{marginTop:6,gridTemplateColumns:'repeat(2,minmax(0,1fr))'}}>
        {(Object.keys(views) as FrequencyView[]).map(k=><button key={k} type="button"
          aria-pressed={local.frequencyView===k} className={local.frequencyView===k?'selected':''}
          onClick={()=>local.setFrequencyView(k)}>{views[k]}</button>)}
      </div>
      <p>{local.frequencyView==='grey'?'在灰底寻找局部亮暗不匀，浅刷暗处，压低亮处。':
        local.frequencyView==='texture'?'高频显示细小起伏，建议放大到原像素检查毛孔。':
        local.frequencyView==='tone'?'低频暂时隐藏皮纹，方便看明暗和肤色分布。':'减淡与加深分开叠加。按住 Alt 临时切换相反方向。'} 检查视图不会写进成片。</p>
      {stroke&&<details><summary>修改已画笔迹 · {rows.length}</summary>
        <select aria-label="选择精修笔迹" style={{width:'100%'}} value={index} onChange={e=>pick(Number(e.target.value))}>
          {rows.map(({s,i},n)=><option key={i} value={i}>{n+1} · {frequencyTitles[s.kind as FrequencyTool]} · {Math.round(s.strength*100)}%</option>)}
        </select>
        <div className="local-actions" style={{marginTop:6}}>
          <button className="secondary small" disabled={stroke.strength<=0} onClick={()=>local.editFrequency(index,Math.max(0,Math.round(stroke.strength*100)-5)/100)}>降低 5%</button>
          <button className="secondary small" disabled={stroke.strength>=1} onClick={()=>local.editFrequency(index,Math.min(100,Math.round(stroke.strength*100)+5)/100)}>提高 5%</button>
          <button className="secondary small" onClick={()=>local.editFrequency(index,null)}>删除这笔</button>
        </div>
      </details>}
    </>}
  </fieldset>;
}
