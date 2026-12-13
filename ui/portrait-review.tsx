import React,{useEffect,useMemo,useRef,useState} from 'react';
import {BodyPerson,PhotoDocument,Values,Preview,invoke,messageOf} from './model';
import {Modal} from './widgets';

type View='照片'|'肤色'|'纹理'|'明暗'|'变化';
type Plane={keeps?:[number,number,number][];raw:ImageData;bands:Uint8ClampedArray;luma:Float32Array;detail:Float32Array};
type Mark={x:number;y:number;w:number;h:number;label:string;reason:string;weight:number;area?:number};
type Pair={a:Plane;b:Plane;marks:Mark[];tone:number;energy:number;clip:number;scale:number;counts:number[]};
type Props={doc:PhotoDocument;person:BodyPerson;busy:boolean;close:()=>void;apply:(v:Values,label:string)=>void};
const skin=/^(smooth|even|redness|pigment_(?:left|right|nose|soft|dense)|acne_.+|under_eye|skin_shine|smile_lines|forehead_lines|eye_bag_shadow|eye_circle_color)$/;
const geometry=/^(slim|jaw|jaw_neck|jaw_profile|forehead|chin_(width|length)|double_chin|nose_.+|mouth_size|mouth_width|eye_(?:size|height|width|spacing)|(?:left|right)_(?:cheek.+|eye_.+|temple))$/;
const light=/^(light|selfie_fill|mixed_light_cast|lip_lightness)$/;
const groups=[['皮肤',skin],['轮廓与五官',geometry],['光线',light]] as const;
const clamp=(n:number,hi=255)=>Math.min(hi,Math.max(n,0));
const rect=(w:number,h:number,b:BodyPerson['box'])=>{
  const x=clamp(Math.floor((b.x-.055*b.w)*w),w-1),y=clamp(Math.floor((b.y-.055*b.h)*h),h-1);
  return [x,y,Math.max(1,Math.min(w-x,Math.ceil(b.w*w*1.11))),Math.max(1,Math.min(h-y,Math.ceil(b.h*h*1.11)))];
};
// A separable binomial blur. Keep the unclipped luma residual for all comparisons.
function plane(raw:ImageData):Plane{
  const {data:d,width:w,height:h}=raw,n=w*h;
  const bands=new Uint8ClampedArray(d.length),luma=new Float32Array(n),detail=new Float32Array(n);
  const tmp=new Float32Array(n);
  for(let c=0;c<3;c++){
    for(let p=0;p<n;p++){
      const x=p%w,lo=4*(p-x),hi=lo+4*(w-1),i=p*4;
      tmp[p]=(d[Math.max(lo,i-8)+c]+4*d[Math.max(lo,i-4)+c]+6*d[i+c]+4*d[Math.min(hi,i+4)+c]+d[Math.min(hi,i+8)+c])/16;
    }
    for(let p=0;p<n;p++){
      const lo=p%w,hi=lo+(h-1)*w;
      bands[4*p+c]=(tmp[Math.max(lo,p-2*w)]+4*tmp[Math.max(lo,p-w)]+6*tmp[p]+4*tmp[Math.min(hi,p+w)]+tmp[Math.min(hi,p+2*w)])/16;
    }
  }
  const y=(v:Uint8ClampedArray,i:number)=>.2126*v[i]+.7152*v[i+1]+.0722*v[i+2];
  for(let p=0;p<n;p++){const i=p*4;bands[i+3]=d[i+3];luma[p]=y(d,i);detail[p]=luma[p]-y(bands,i);}
  return {raw,bands,luma,detail};
}
async function facePreview(doc:PhotoDocument,person:BodyPerson,original:boolean,patch:Values){
  const req={id:doc.photoId,revision:doc.revision,original,frameView:'source',maxEdge:2048};
  const f=await invoke<Preview>('preview',original||!Object.keys(patch).length?req:{...req,values:patch});
  const im=new Image();im.src=f.image;await im.decode();
  const [x,y,w,h]=rect(im.naturalWidth,im.naturalHeight,person.box);
  const c=document.createElement('canvas');c.width=w;c.height=h;
  const z=c.getContext('2d')!;z.drawImage(im,-x,-y);
  const data=plane(z.getImageData(0,0,w,h));
  data.keeps=person.protectedSpots?.map(([px,py,r])=>[px*im.naturalWidth-x,py*im.naturalHeight-y,r*Math.min(im.naturalWidth,im.naturalHeight)]);
  return data;
}
export function inspectFace(a:Plane,b:Plane):Pair{
  const {width:w,height:h}=a.raw;
  if(w!==b.raw.width||h!==b.raw.height)throw Error('构图已变化，请重新检查。');
  const marks:Mark[]=[],counts=[0,0,0];let total=0,tone=0,energy=0,clip=0;
  // The preview renderer may include other colour and geometry controls.
  // Report differences as a location to check, never erase them automatically.
  for(const [cx,cy,r] of a.keeps||[]){
    let pixels=0,changed=0;
    for(let j=Math.max(0,Math.floor(cy-r));j<Math.min(h,Math.ceil(cy+r));j++)
      for(let i=Math.max(0,Math.floor(cx-r));i<Math.min(w,Math.ceil(cx+r));i++){
        if((i+.5-cx)**2+(j+.5-cy)**2>(.7*r)**2)continue;
        const k=4*(j*w+i);
        if(a.raw.data[k+3]<245)continue;
        pixels++;
        if([0,1,2].some(c=>Math.abs(a.raw.data[k+c]-b.raw.data[k+c])>=4))changed++;
      }
    if(pixels&&changed/pixels>=.15){
      const x=clamp(Math.floor(cx-r),w-1),y=clamp(Math.floor(cy-r),h-1);
      counts[0]++;
      marks.push({area:0,x,y,w:Math.min(w-x,Math.ceil(2*r)),h:Math.min(h-y,Math.ceil(2*r)),
        label:'保留点 '+Math.round(cx*100/w)+'% · '+Math.round(cy*100/h)+'%',reason:'核心变化 '+changed+'/'+pixels+' 像素',weight:8});
    }
  }
  const size=Math.max(8,Math.round(Math.min(w,h)/12));
  for(let y=0;y<h;y+=size)for(let x=0;x<w;x+=size){
    const r=Math.min(x+size,w),end=Math.min(y+size,h);
    let n=0,hi=0,before=0,after=0,jumps=0,motion=0;
    for(let j=y;j<end;j++)for(let i=x;i<r;i++){
      const p=j*w+i;
      if(((i/w-.5)/.42)**2+((j/h-.5)/.46)**2>1||a.raw.data[p*4+3]<245||b.raw.data[p*4+3]<245)continue;
      n++;total++;
      const av=a.luma[p],bv=b.luma[p],delta=bv-av;
      tone+=av;energy+=Math.abs(a.detail[p]);if(bv>249){clip++;if(av<=245)hi++;}
      before+=a.detail[p]**2;after+=b.detail[p]**2;
      if(Math.abs(delta)>24)motion++;
      for(const step of [1,w])if(p>=step&&(step!==1||i>0)&&Math.abs(av-a.luma[p-step])<3&&Math.abs(bv-b.luma[p-step])>8)jumps++;
    }
    if(n<size*size*.4)continue;
    const position=(x+r)/2/w<.37?'画面左':(x+r)/2/w>.63?'画面右':'中部';
    const part=(y+end)/2/h<.28?'额头':(y+end)/2/h<.47?'眼周':(y+end)/2/h<.7?(position==='中部'?'鼻梁':'面颊'):'口颌';
    function add(reason:string,weight:number,area?:number){
      if(area!==undefined)counts[area]++;
      marks.push({area,x,y,w:r-x,h:end-y,label:position+' · '+part,reason,weight});}
    if(hi/n>.018)add('新增亮白 '+Math.round(hi/n*100)+'%',4+hi/n,2);
    if(before/n>1.6&&after<before*.64)add('高频对比下降 '+Math.round((1-Math.sqrt(after/before))*100)+'%',3-after/before,0);
    if(jumps/n>.016)add('新增硬边 '+jumps+' 处',3+jumps/n,1);
    const outer=Math.abs((x+r)/2/w-.5)>.26||(y+end)/2/h>.81;
    if(outer&&motion/n>.18&&before/n>4&&after/n>4)
      add('轮廓附近变化较大',2+motion/n,1);
    else if(motion/n>.18)add('明暗变化较大',1+motion/n);
  }
  if(!total)throw Error('选中区域缺少可用像素。');
  marks.sort((l,r)=>r.weight-l.weight);
  const used=new Set<string>();
  return {a,b,counts,marks:marks.filter(m=>{const key=m.label+m.reason.split(' ')[0];if(used.has(key))return false;used.add(key);return true;}).slice(0,12),
    tone:tone/total,energy:energy/total,clip:clip/total,scale:Math.min(w,h)};
}
// Recommendations are relative to this person's existing edits. They are
// proposals only. Never move another person, enable a new tool or lift a lock.
export function reviewSuggestion(doc:PhotoDocument,person:BodyPerson,pair:Pick<Pair,'marks'|'scale'|'tone'|'energy'>){
  const prefix='portrait_p'+(person.index+1)+'_';
  const peak=groups.map(([,keys])=>person.available.reduce((max,k)=>
    k.startsWith(prefix)&&!doc.locks.includes(k)&&keys.test(k.slice(prefix.length))?
      Math.max(max,Math.abs(doc.parameters[k]||0)):max,0));
  const partial=person.croppedCheek||person.croppedForehead||person.imagePupils?.filter(p=>p.length===2).length===1;
  const small=pair.scale<165,dark=pair.tone<86,flat=pair.energy<1.4;
  const flags=[partial,small,dark,flat].filter(Boolean).length;
  for(const m of pair.marks){
    const area=m.area;
    if(area===undefined||peak[area]<3)continue;
    const strength=Math.max(50,90-10*Math.min(2,flags)-(m.weight>=4?10:0));
    return {area,strength,label:m.label,reason:m.reason,flags};
  }
  return null;
}
function Detail({pair,before,view,mark}:{pair:Pair;before:boolean;view:View;mark?:Mark}){
  const canvas=useRef<HTMLCanvasElement>(null);
  useEffect(()=>{
    const c=canvas.current!,p=before?pair.a:pair.b,w=p.raw.width,h=p.raw.height;
    const width=mark?Math.min(w,mark.w*4):w,height=mark?Math.min(h,mark.h*4):h;
    const x=mark?clamp(Math.round(mark.x+mark.w/2-width/2),w-width):0;
    const y=mark?clamp(Math.round(mark.y+mark.h/2-height/2),h-height):0;
    c.width=width;c.height=height;
    const ctx=c.getContext('2d')!,dst=ctx.createImageData(width,height);
    for(let j=0;j<height;j++)for(let i=0;i<width;i++){
      const k=(j+y)*w+i+x,out=4*(j*width+i);
      for(let ch=0;ch<3;ch++){
        const a=4*k+ch;
        dst.data[out+ch]=view==='照片'?p.raw.data[a]:view==='肤色'?p.bands[a]:view==='纹理'?128+6*p.detail[k]:
          view==='明暗'?128+(p.luma[k]-128)*1.35:before?p.raw.data[a]:Math.abs(p.raw.data[a]-pair.a.raw.data[a])*5;
      }
      dst.data[out+3]=p.raw.data[k*4+3];
    }
    ctx.putImageData(dst,0,0);
    if(mark){ctx.strokeStyle='#fec78e';ctx.lineWidth=Math.max(.5,width/280);ctx.strokeRect(mark.x-x,mark.y-y,mark.w,mark.h);}
  },[view,mark,pair,before]);
  return <canvas ref={canvas} aria-label={before?'原片检查区':'修后检查区'}/>;
}
export function PortraitReview({doc,person,busy,close,apply}:Props){
  const [view,setView]=useState<View>('照片'),[area,setArea]=useState(0),[strength,setStrength]=useState(100);
  const [pair,setPair]=useState<Pair|null>(null),[mark,setMark]=useState<number>(),[error,setError]=useState('');
  const [loading,setWaiting]=useState(true),[completed,setCompleted]=useState('');
  const base=useRef<{key:string;image:Plane}|null>(null);
  const scope=JSON.stringify([doc.photoId,doc.revision,person.index,person.box,person.protectedSpots]);
  const [baseline,setBaseline]=useState<{key:string;pair:Pair}|null>(null);
  const saved=baseline?.key===scope?baseline.pair:null;
  const offer=saved?reviewSuggestion(doc,person,saved):null;
  const prefix='portrait_p'+(person.index+1)+'_';
  const patch=useMemo(()=>{
    const result:Values={};
    for(const k of person.available){
      if(!k.startsWith(prefix)||doc.locks.includes(k)||!groups[area][1].test(k.slice(prefix.length)))continue;
      const current=doc.parameters[k]||0,next=Math.round(current*strength/100);
      if(next!==current)result[k]=next;
    }
    return result;
  },[area,strength,doc,person,prefix]);
  const request=scope+JSON.stringify(patch);
  const waiting=loading||!error&&completed!==request;
  useEffect(()=>{
    let active=true;setWaiting(true);setMark(undefined);setError('');
    const timer=window.setTimeout(()=>void (async()=>{
      try{
        const a=base.current?.key===scope?base.current.image:await facePreview(doc,person,true,{});
        if(!active)return;base.current={key:scope,image:a};
        const b=await facePreview(doc,person,false,patch);
        if(active){
          const read=inspectFace(a,b);
          setPair(read);setCompleted(request);
          if(!Object.keys(patch).length)setBaseline({key:scope,pair:read});
        }
      }catch(e){if(active)setError(messageOf(e));}
      finally{if(active)setWaiting(false);}
    })(),80);
    return ()=>{active=false;clearTimeout(timer);};
  },[doc,person,patch,scope,request]);
  const changed=Object.keys(patch).length;
  const partial=person.croppedCheek||person.croppedForehead||person.imagePupils?.filter(p=>p.length===2).length===1;
  const dark=pair&&pair.tone<86,small=pair&&pair.scale<165;
  return <Modal title={'人脸 '+(person.index+1)+' · 修后检查'} close={close} className="face-review">
    <div className="review-tabs">{(['照片','肤色','纹理','明暗','变化'] as View[]).map(v=>
      <button type="button" key={v} aria-pressed={view===v} onClick={()=>setView(v)}>{v}</button>)}
      {mark!==undefined&&<button type="button" onClick={()=>setMark(undefined)}>查看全脸</button>}</div>
    {error&&<p role="alert" className="field-error">{error}</p>}
    {waiting&&<p role="status">正在核对局部像素…</p>}
    {pair&&<div className="review-layout" aria-busy={waiting}>
      <div className="review-pair">{[true,false].map(first=><figure key={Number(first)}>
        <Detail before={first} pair={pair} mark={mark===undefined?undefined:pair.marks[mark]} view={view}/>
        <figcaption>{first?'原片':view==='变化'?'差异 ×5':changed?'调整预览':'已保存'}{view==='纹理'?' · 高频 ×6':''}</figcaption>
      </figure>)}</div>
      <aside>
        <strong>需要复核的位置 · {pair.marks.length}</strong>
        {!!pair.a.keeps?.length&&<p>已核对 {pair.a.keeps.length} 个保留点。全图调色和形变也会影响此读数。</p>}
        <p>亮白占比 {(pair.clip*100).toFixed(1)}% · 取样 {pair.a.raw.width} × {pair.a.raw.height}</p>
        {!pair.marks.length&&<p>未触发阈值。请放大原图复核。</p>}
        {pair.marks.map((m,i)=><button type="button" className="review-mark" key={i} disabled={waiting} aria-pressed={mark===i}
          onClick={()=>setMark(mark===i?undefined:i)}>{m.label}<small>{m.reason}</small></button>)}
      </aside>
    </div>}
    {pair&&<p className="review-tip">{partial?'单眼定位或面部不完整，建议先在可见脸颊试 10–20 档。':small?'脸部像素偏少，建议从 10–25 档看起。':dark?'光线偏暗，先检查提亮，再从 15–30 档淡斑。':pair.energy<1.4?'可见纹理较少，建议从 10–20 档淡斑。':'建议从 25–45 档淡斑，放大后检查鼻梁。'}
      {person.croppedCheek||person.croppedForehead?'面部不完整，注意裁切边缘。':''} 以长边最高 2048 的原片构图检查。调色和位移也可能触发提示。</p>}
    {offer&&saved&&pair&&!error&&<div className="review-offer" aria-live="polite">
      <span><strong>{offer.label} · {offer.reason}</strong>
        <small>{groups[offer.area][0]} · {offer.flags?'小脸、遮挡、暗光或低纹理会降低建议强度。':'先减弱当前调整，核对变化位置。'}</small>
      </span>
      {changed&&area===offer.area?<span>{'提示区域 '}{saved.counts[area]} → {pair.counts[area]}
        <small>{waiting?'正在核对局部像素…':pair.counts[area]<saved.counts[area]?'提示减少，仍请看图确认。':'提示没有减少，建议回到已保存。'}</small></span>:
        <button type="button" className="secondary small" disabled={busy||waiting}
          onClick={()=>{setArea(offer.area);setStrength(offer.strength);setView('照片');}}>试看建议 · 保留 {offer.strength}%</button>}
    </div>}
    <div className="review-controls"><select aria-label="减弱项目" value={area} onChange={e=>{setArea(+e.target.value);setStrength(100);}}>
      {groups.map(([name],i)=><option key={name} value={i}>{name}</option>)}</select>
      <button type="button" className="secondary small" disabled={strength===0||waiting} onClick={()=>setStrength(strength-10)}>减一档</button>
      <span>保留 {strength}%</span><button type="button" className="text-button" disabled={strength===100} onClick={()=>setStrength(100)}>回到已保存</button>
      <button type="button" className="primary small" disabled={!changed||busy||waiting||!!error} onClick={()=>{close();apply(patch,'复核减弱 · '+groups[area][0]);}}>应用 {changed} 项</button></div>
    {strength<100&&!changed&&<p>当前分组没有可减弱的调整，已跳过锁定项。</p>}
  </Modal>;
}
