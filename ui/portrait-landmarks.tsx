import React,{useEffect,useRef,useState} from 'react';
import {BodyPerson,Snapshot,clamp,invoke,messageOf} from './model';
import {Modal} from './widgets';

type Marker={index:number;x:number;y:number;autoX:number;autoY:number;rx:number;ry:number};
type Input={image:string;width:number;height:number;mesh:string;box:BodyPerson['box'];leftFirst:boolean;points:Marker[]};
type Props={id:string;revision:number;faceIndex:number;close:()=>void;onSaved:(v:Snapshot)=>void};
const names=['左眼外角','左眼内角','左瞳孔','右眼外角','右眼内角','右瞳孔','左鼻翼','右鼻翼','左嘴角','右嘴角'];
const changed=(m:Marker)=>m.x!==m.autoX||m.y!==m.autoY;
const auto=(m:Marker)=>({...m,x:m.autoX,y:m.autoY});

export function LandmarkEditor({id,revision,faceIndex,close,onSaved}:Props){
  const [input,setInput]=useState<Input>(),[points,setPoints]=useState<Marker[]>([]),[active,select]=useState(-1);
  const [focus,setFocus]=useState<Marker>(),[busy,setBusy]=useState(false),[error,setError]=useState('');
  const area=useRef<HTMLDivElement>(null),live=useRef(true);
  const drag=useRef<{pointer:number;startX:number;startY:number;point:Marker}|null>(null);
  useEffect(()=>{
    live.current=true;
    void invoke<Input>('portraitLandmarks',{id,revision,faceIndex}).then(s=>{
      if(!live.current)return;
      setInput(s);setPoints(s.points);select((s.points.find(changed)??s.points[0])?.index??-1);
    }).catch(e=>{if(live.current)setError(messageOf(e));});
    return ()=>{live.current=false;};
  },[id,revision,faceIndex]);
  const marker=points.find(p=>p.index===active);
  const dirty=input&&points.some((p,i)=>p.x!==input.points[i].x||p.y!==input.points[i].y);
  const name=(i:number)=>names[input?.leftFirst!==false?i:i<6?(i+3)%6:i^1];
  const box=input?.box;
  const w=box?Math.min(1,box.w*(focus?.53:1.14)):1,h=box?Math.min(1,box.h*(focus?.40:1.13)):1;
  const cx=focus?focus.autoX:box?box.x+box.w/2:.5;
  const cy=focus?focus.autoY:box?box.y+box.h/2:.5;
  const left=clamp(cx-w/2,0,1-w),top=clamp(cy-h/2,0,1-h);
  const xx=(x:number)=>(x-left)/w*100+'%',yy=(y:number)=>(y-top)/h*100+'%';
  const aspect=input?w*input.width/(h*input.height):1;
  function move(m:Marker,x:number,y:number){
    if(busy)return;
    const dx=x-m.autoX,dy=y-m.autoY,scale=Math.max(1,Math.hypot(dx/m.rx,dy/m.ry));
    const quantize=(v:number)=>Math.round(clamp(v,0,1)*65535)/65535;
    setPoints(list=>list.map(p=>p.index!==m.index?p:{...p,x:quantize(m.autoX+dx/scale),y:quantize(m.autoY+dy/scale)}));
    setError('');
  }
  function key(e:React.KeyboardEvent<HTMLButtonElement>,m:Marker){
    if(!input||!['ArrowLeft','ArrowRight','ArrowUp','ArrowDown'].includes(e.key))return;
    e.preventDefault();e.stopPropagation();
    const amount=e.shiftKey?4:1;
    move(m,m.x+amount*(e.key==='ArrowLeft'?-1:e.key==='ArrowRight'?1:0)/input.width,
      m.y+amount*(e.key==='ArrowUp'?-1:e.key==='ArrowDown'?1:0)/input.height);
  }
  async function save(){
    if(!input||!dirty||busy)return;
    setBusy(true);setError('');
    try{
      const state=await invoke<Snapshot>('portraitLandmarkSave',{id,revision,faceIndex,mesh:input.mesh,
        points:points.filter(changed).map(({index,x,y})=>({index,x,y}))});
      if(live.current){onSaved(state);close();}
    }catch(e){if(live.current){setError(messageOf(e));setBusy(false);}}
  }
  return <Modal title="修正五官定位" close={busy?()=>{}:close} className="portrait-spot-dialog">
    {input&&marker?<><p className="dialog-note">在原片上拖动圆点，方向键微调。只影响对应部位的形变，不会直接拉动照片。</p>
      <div ref={area} className="portrait-spot-image landmark-image" style={{width:'min(100%, '+(43*aspect)+'vh)',aspectRatio:String(aspect),borderRadius:6,touchAction:'none'}}>
        <img alt="所选人脸的原片" src={input.image} draggable={false}
          style={{width:100/w+'%',height:100/h+'%',left:-100*left/w+'%',top:-100*top/h+'%',pointerEvents:'none'}}/>
        <span aria-hidden="true" style={{position:'absolute',left:xx(marker.autoX),top:yy(marker.autoY),
          width:200*marker.rx/w+'%',height:200*marker.ry/h+'%',transform:'translate(-50%,-50%)',borderRadius:'50%',
          border:'1px dashed #fff9',boxShadow:'0 0 1px #000',pointerEvents:'none'}}/>
        {points.map(m=>{
          const on=m.index===active;
          if(focus&&!on&&(m.x<left||m.x>left+w||m.y<top||m.y>top+h))return null;
          return <button type="button" key={m.index} disabled={busy} aria-label={name(m.index)}
            aria-pressed={on} data-landmark={m.index} style={{position:'absolute',left:xx(m.x),top:yy(m.y),
              width:20,height:20,minWidth:0,minHeight:0,border:0,borderRadius:12,transform:'translate(-50%,-50%)',
              padding:0,background:'transparent',display:'grid',placeItems:'center',cursor:'grab',touchAction:'none',zIndex:on?3:1}}
            onKeyDown={e=>key(e,m)} onClick={()=>select(m.index)} onPointerDown={e=>{
              if(!area.current||busy||e.button!==0||drag.current)return;
              select(m.index);e.currentTarget.setPointerCapture(e.pointerId);
              drag.current={point:m,startX:e.clientX,startY:e.clientY,pointer:e.pointerId};
            }} onPointerMove={e=>{
              const d=drag.current,box=area.current?.getBoundingClientRect();
              if(!box||!d||d.pointer!==e.pointerId||d.point.index!==m.index)return;
              move(d.point,d.point.x+(e.clientX-d.startX)*w/box.width,d.point.y+(e.clientY-d.startY)*h/box.height);
            }} onLostPointerCapture={()=>{drag.current=null;}}>
            <span aria-hidden="true" style={{width:on?13:9,height:on?13:9,borderRadius:'50%',
              border:'2px solid '+(on?'#ffc178':changed(m)?'#75f1c0':'white'),boxShadow:'0 0 2px 1px #16191dba, inset 0 0 1px 1px #16191d8c'}}/>
          </button>;
        })}
      </div>
      <div style={{display:'flex',flexWrap:'wrap',gap:6,alignItems:'center'}}>
        <select aria-label="选择定位点" disabled={busy} style={{width:'auto',flex:1,minWidth:110}} value={active} onChange={e=>{
          const i=Number(e.target.value);select(i);
          if(focus)setFocus(points.find(m=>m.index===i));
        }}>
          {points.map(m=><option key={m.index} value={m.index}>{name(m.index)}</option>)}
        </select>
        <button type="button" disabled={busy} className="secondary small" aria-pressed={!!focus} onClick={()=>setFocus(focus?undefined:marker)}>{focus?'查看整张脸':'放大此处'}</button>
        <button type="button" disabled={busy||!changed(marker)} className="secondary small" onClick={()=>move(marker,marker.autoX,marker.autoY)}>还原此点</button>
      </div>
      <p className="dialog-note" role="status">{changed(marker)?'此点已修正':'此点为自动位置'} · {points.filter(changed).length} / {points.length}</p>
    </>:!error&&<p role="status">{input?'当前人脸没有可修正的定位点。':'正在读取这张脸的原片…'}</p>}
    {error&&<p className="field-error" role="alert">{error}</p>}
    <div className="dialog-actions">
      <button type="button" disabled={busy||!points.some(changed)} className="text-button" onClick={()=>{setPoints(points.map(auto));setError('');}}>恢复自动定位</button>
      <button type="button" disabled={busy} className="secondary" onClick={close}>取消</button>
      <button type="button" disabled={!dirty||busy} className="primary" onClick={()=>void save()}>应用定位</button>
    </div>
  </Modal>;
}
