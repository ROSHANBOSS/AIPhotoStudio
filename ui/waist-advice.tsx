import React,{useLayoutEffect,useRef,useState} from 'react';
import {clamp,invoke,messageOf} from './model';
import type {NormalizedPoint,Preview} from './model';
import type {AreaMark} from './area-tools';

const keys=['upper','middle','lower'] as const;
const names=['上段','中段','下段'];
const defaults={version:1 as const,first:33,second:67,upper:100,middle:100,lower:100};
type PointAt=(mark:AreaMark,percent:number)=>NormalizedPoint;
type Suggestion={key:typeof keys[number];from:number;to:number;status:string;percent:number};
type Guide={sections:Suggestion[];end:number};
type Review={index:number;shape:string;guide?:Guide;error?:string;skipped:number[];prior:Partial<Record<number,number>>;hadSections:boolean};
const shape=(m:AreaMark)=>JSON.stringify([m.kind,m.points,m.begin,m.end,m.radius,m.margin,m.sections?.first??33,m.sections?.second??67]);

// A short sequence of transverse colour samples gives a conservative warning
// about competing edges. It cannot tell a wrist from another warm object.
function evaluate(m:AreaMark,at:PointAt,raster:ImageData,boxes:AreaMark[]):Guide{
  const {width:w,height:h,data}=raster;
  const left=m.kind.startsWith('waistLeft'),sign=left?1:-1;
  const radius=(m.radius??.065)*Math.min(w,h);
  const start=m.begin??0,end=m.end??100,parts=m.sections??defaults;
  const range=[0,parts.first,parts.second,100].map(x=>start+(end-start)*x/100);
  const bounds=boxes.filter(b=>['garmentRect','protectRect','redactRect'].includes(b.kind)).map(b=>{
    const [p,q]=b.points;
    return [Math.min(p.x,q.x)*w,Math.max(p.x,q.x)*w,Math.min(p.y,q.y)*h,Math.max(p.y,q.y)*h];
  });
  function score(p:number){
    const point=at(m,p),x=point.x*(w-1),y=Math.round(point.y*(h-1));
    if(bounds.some(([l,r,t,b])=>y>=t&&y<=b&&x>=l-radius*.25&&x<=r+radius*.25))return '保护框相交';
    const sample=(v:number)=>{
      const px=Math.round(clamp(x+sign*radius*v,0,w-1)),j=4*(px+w*y);
      return [data[j],data[j+1],data[j+2],data[j+3]];
    };
    const values=[-.46,-.32,-.19,-.09,0,.09,.19,.32,.46].map(sample);
    if(radius<5||values.some(c=>c[3]<240)||x<radius*.4||x>w-radius*.4)return '边界不完整';
    const diff=(a:number[],b:number[])=>Math.max(...a.slice(0,3).map((v,k)=>Math.abs(v-b[k])));
    const edges=values.slice(1).map((v,j)=>diff(v,values[j]));
    const centre=Math.max(...edges.slice(2,6)),outer=Math.max(...edges.slice(0,2));
    if(centre<12)return '衣缘偏弱';
    const warm=values.slice(0,4).filter(([r,g,b])=>r>52&&r>g+9&&r>b+16&&g>=b-5).length;
    if(warm>=3&&diff(values[1],values[6])>18)return '外侧暖色贴边';
    if(outer>=24&&outer>centre*.8)return '外侧有相邻边缘';
    return '';
  }
  const sections=keys.map((key,i)=>{
    const from=range[i],to=range[i+1],tall=(at(m,to).y-at(m,from).y)*h;
    const counts=new Map<string,number>();
    for(let n=0;n<17;n++){
      const reason=score(from+(to-from)*(n+.5)/17);
      if(reason)counts.set(reason,(counts.get(reason)??0)+1);
    }
    const issues=[...counts.values()].reduce((a,b)=>a+b,0);
    const hard=counts.has('保护框相交');
    const reason=[...counts].sort((a,b)=>b[1]-a[1])[0]?.[0]??'';
    const status=hard?'保护框相交':tall<6?'边界不完整':issues<5?'可收束':reason;
    const percent=hard||tall<6?0:issues<5?100:issues<9?70:issues<14?45:20;
    return {key,from,to,status,percent};
  });
  // The proposed endpoint never extends a user's range. Only cut back a
  // continuous conflicting tail; an interior conflict stays a section.
  let proposed=end;
  if(sections[2].percent<=70){
    let clear=0;
    for(let n=0;n<=30;n++){
      const p=end-(end-start)*n/60;
      if(score(p))clear=0;else if(++clear===3){
        proposed=clamp(Math.floor(p+(end-start)/30),start+10,end);break;
      }
    }
    if(proposed===end&&clear<3)proposed=clamp(Math.round(range[2]),start+10,end);
    if(end-proposed<3)proposed=end;
  }
  return {sections,end:proposed};
}

export function useWaistAdvice(id:string|undefined,revision:number,marks:AreaMark[],at:PointAt){
  const [review,set]=useState<Review|null>(null);
  const request=useRef(0);
  const current=review&&marks[review.index];
  const signature=current?shape(current):'';
  useLayoutEffect(()=>{set(null);return()=>{request.current++;};},[id,revision]);
  useLayoutEffect(()=>{
    if(review&&review.shape!==signature){request.current++;set(null);}
  },[review,signature]);
  async function inspect(index:number){
    if(!id||!marks[index])return;
    const token=++request.current,mark=marks[index];
    const row:Review={index,shape:shape(mark),skipped:[],prior:{},hadSections:!!mark.sections};
    set(row);
    try{
      const [image,guard,privacy]=await Promise.all([
        invoke<Preview>('preview',{id,revision,original:true,frameView:'source',maxEdge:1440}),
        invoke<AreaMark[]>('areaData',{id,revision,areaTool:'guard'}),
        invoke<AreaMark[]>('areaData',{id,revision,areaTool:'privacy'})]);
      if(token!==request.current)return;
      const picture=new Image();picture.src=image.image;
      await picture.decode();
      if(token!==request.current)return;
      const canvas=document.createElement('canvas');
      canvas.width=picture.naturalWidth;canvas.height=picture.naturalHeight;
      const context=canvas.getContext('2d');
      if(!context)throw Error('无法读取原片预览。');
      context.drawImage(picture,0,0);
      const guide=evaluate(mark,at,context.getImageData(0,0,canvas.width,canvas.height),[...guard,...privacy]);
      set({...row,guide});
    }catch(e){if(token===request.current)set({...row,error:messageOf(e)});}
  }
  return {review:review?.shape===signature?review:null,inspect,
    close:()=>{request.current++;set(null);},
    remember:(i:number,amount:number|undefined)=>set(v=>v&&({...v,prior:{...v.prior,[i]:amount}})),
    skip:(i:number)=>set(v=>v&&({...v,skipped:v.skipped.includes(i)?v.skipped.filter(j=>j!==i):[...v.skipped,i]}))};
}
type Advice=ReturnType<typeof useWaistAdvice>;
export function AdvicePanel({advice,index,disabled,mark,change}:{advice:Advice;index:number;disabled:boolean;mark:AreaMark;change:(m:AreaMark)=>void}){
  const review=advice.review?.index===index?advice.review:null;
  if(!review)return <button type="button" disabled={disabled} onClick={()=>void advice.inspect(index)}>检查衣缘分段</button>;
  const {guide,skipped}=review;
  const parts=mark.sections??defaults;
  function setPart(s:Suggestion,i:number,undo:boolean){
    if(!review)return;
    const value=undo?review.prior[i]:s.percent;
    if(value===undefined)return;
    advice.remember(i,undo?undefined:parts[s.key]);
    const sections={...parts,[s.key]:value};
    if(undo&&!review.hadSections&&keys.every(k=>sections[k]===100)&&sections.first===33&&sections.second===67){
      const {sections:removed,...rest}=mark;change(rest);
    }else change({...mark,sections});
  }
  return <section className="local-section" style={{display:'grid',gap:6}}>
    <div style={{display:'flex',alignItems:'center',justifyContent:'space-between',flexWrap:'wrap'}}><strong>衣缘分段建议</strong><button type="button" onClick={advice.close}>收起建议</button></div>
    {review.error?<small role="alert">{review.error}</small>:!guide?<small role="status">正在检查原片边缘…</small>:<>
      <small>绿色可收束，橙色可能冲突。按颜色和边缘估计，请核对手腕和衣料。采纳只改草稿。</small>
      {guide.sections.map((s,i)=><section key={s.key} style={{borderLeft:'3px solid '+(skipped.includes(i)?'#888':s.percent===100?'#54c7a7':'#f8ae58'),paddingLeft:6}}>
        <small><b>{names[i]}</b> · <span>{s.status}</span> · {s.percent}%</small>
        <div style={{display:'flex',gap:6,flexWrap:'wrap'}}>
          {review.prior[i]!==undefined&&parts[s.key]===s.percent?
            <button type="button" disabled={disabled} onClick={()=>setPart(s,i,true)}>撤销本段</button>:
            <button type="button" disabled={disabled||skipped.includes(i)||parts[s.key]===s.percent}
              onClick={()=>setPart(s,i,false)}>{parts[s.key]===s.percent?'与当前一致':'采纳本段'}</button>}
          <button type="button" disabled={disabled} aria-pressed={skipped.includes(i)} onClick={()=>{
            if(review.prior[i]!==undefined&&parts[s.key]===s.percent)setPart(s,i,true);
            advice.skip(i);
          }}>{skipped.includes(i)?'恢复建议':'跳过本段'}</button>
        </div>
      </section>)}
      <small>建议止点 {guide.end}%</small>
      {guide.end!==(mark.end??100)&&<>
        <small>缩短止点会同步移动三段分界，请重新检查。</small>
        <div><button type="button" disabled={disabled||skipped.includes(3)} onClick={()=>change({...mark,end:guide.end})}>采纳止点</button>
          <button type="button" disabled={disabled} aria-pressed={skipped.includes(3)} onClick={()=>advice.skip(3)}>{skipped.includes(3)?'恢复建议':'跳过止点'}</button></div>
      </>}
    </>}
  </section>;
}
export function AdviceOverlay({advice,marks,at,w,h}:{advice:Advice;marks:AreaMark[];at:PointAt;w:number;h:number}){
  const r=advice.review,guide=r?.guide;
  if(!r||!guide||!marks[r.index])return null;
  const mark=marks[r.index],end=at(mark,guide.end);
  return <g pointerEvents="none">
    {guide.sections.map((s,i)=>r.skipped.includes(i)?null:<polyline key={s.key} fill="none" strokeWidth="3" vectorEffect="non-scaling-stroke"
      stroke={s.percent===100?'#54e7a7':'#ffae52'} points={Array.from({length:15},(_,j)=>{
        const p=at(mark,s.from+(s.to-s.from)*j/14);return p.x*w+','+p.y*h;
      }).join(' ')}/>)}
    {!r.skipped.includes(3)&&guide.end!==mark.end&&<line x1={(end.x-.017)*w} x2={(end.x+.017)*w} y1={end.y*h} y2={end.y*h}
      stroke="#ffe28c" strokeWidth="3" vectorEffect="non-scaling-stroke"/>}
  </g>;
}
