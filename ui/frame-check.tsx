import React,{useState} from 'react';
import {frameLayout} from './framing';
import type {BodyPerson,NormalizedPoint,Preview,Values,Photo} from './model';

type Pos=NormalizedPoint;
type Layout=ReturnType<typeof frameLayout>;
const labels=['发顶','左肩外侧','右肩外侧','文字左上','文字右下'];

// Inspect a bounded copy of the edited preview, never the original or an older frame.
// Edge variation flags uneven backdrop, hair and clothes alike. It is not a pass threshold.
function background(im:HTMLImageElement){
  const canvas=document.createElement('canvas');
  canvas.width=64;canvas.height=80;
  const ctx=canvas.getContext('2d');if(!ctx)return;
  ctx.drawImage(im,0,0,64,80);
  const d=ctx.getImageData(0,0,64,80).data;
  const colors:number[][]=[];
  for(const x of [1,59])for(const y of [1,12,24,36]){
    const a=[0,0,0];
    for(let j=0;j<4;j++)for(let i=0;i<4;i++){
      const k=((y+j)*64+x+i)*4;
      if(d[k+3]<250)return;
      for(let c=0;c<3;c++)a[c]+=d[k+c]/16;
    }
    colors.push(a.map(Math.round));
  }
  const span=Math.max(...[0,1,2].map(c=>{
    const v=colors.map(a=>a[c]);return Math.max(...v)-Math.min(...v);
  }));
  return {colors,span};
}

// Fit source marks in an existing fixed ratio. Preserve locks, orientation and perspective.
// Re-check actual integer output dimensions after rounding the pan and crop controls.
export function retainMarks(width:number,height:number,v:Values,locks:string[],points:Pos[],round:boolean){
  if(!v.frame_ratio||!points.length)return;
  const safe=({x,y}:Pos)=>x>=.012&&x<=.988&&y>=.012&&y<=.988&&(!round||Math.hypot(x-.5,y-.5)<=.488);
  const layout=frameLayout(width,height,v);
  const coords=(f:Layout)=>points.map(p=>f.toOutput(p.x,p.y));
  if(coords(layout).every(safe))return;
  const xy=coords(layout);
  const middle=(v:number[])=>(Math.min(...v)+Math.max(...v))/2;
  const centre=layout.toSource(middle(xy.map(p=>p.x)),middle(xy.map(p=>p.y)));
  const q=layout.toPlane(centre.x,centre.y);
  const pan=(c:number,size:number,travel:number,initial:number)=>travel<1?initial:
    Math.max(-100,Math.min(100,Math.round((2*c-1)*size*1000/travel)/10));
  for(let i=0;i<=Math.ceil(v.frame_trim_x);i++){
    if(i&&locks.includes('frame_trim_x'))break;
    const next:Values={...v,frame_trim_x:Math.max(0,v.frame_trim_x-i)};
    const f=frameLayout(width,height,next);
    if(!locks.includes('frame_pan_x'))next.frame_pan_x=pan(q.x,f.planeW,f.travelX,v.frame_pan_x);
    if(!locks.includes('frame_pan_y'))next.frame_pan_y=pan(q.y,f.planeH,f.travelY,v.frame_pan_y);
    if(coords(frameLayout(width,height,next)).every(safe))return next;
  }
}
export function FrameCheck({face,layout,frame,preview,toggle,busy,photo,values,locks,change}:{
  photo:Photo;values:Values;locks:string[];change:(v:Values)=>void;
  face:BodyPerson;layout:Layout;frame?:Preview|null;preview:boolean;toggle:()=>void;busy:boolean;
}){
  const [open,expand]=useState(false),[round,circle]=useState(false);
  const [sel,pick]=useState(0),[marks,set]=useState<(Pos|undefined)[]>([]);
  const [sample,read]=useState<{src:Preview;bg?:ReturnType<typeof background>}>();
  const {width:w,height:h}=layout;
  const points=marks.map(p=>p&&layout.toOutput(p.x,p.y));
  const eyes=(face.imagePupils??[]).flatMap(p=>p.length===2?[layout.toOutput(p[0],p[1])]:[]);
  const clip=round&&w===h;
  const inside=({x,y}:Pos)=>x>=0&&y>=0&&x<=1&&y<=1&&(!clip||(x-.5)**2+(y-.5)**2<=.25);
  const bg=sample&&sample.src===frame?sample.bg:undefined;
  const measure=(n:number,length:number)=>Math.round(n*length)+' px · '+Math.round(n*1000)/10+'%';
  const positioned=(p:Pos):React.CSSProperties=>({position:'absolute',left:p.x*100+'%',top:p.y*100+'%',transform:'translate(-50%,-50%)',pointerEvents:'none'});
  const [top,l,r,a,b]=points;
  const rect=a&&b?[a,b,{x:a.x,y:b.y},{x:b.x,y:a.y}]:[];
  const consider=[...eyes,...points.filter((p):p is Pos=>!!p),...rect];
  const checkFit=!!values.frame_ratio&&consider.some(p=>!inside(p));
  const next=checkFit?retainMarks(photo.width,photo.height,values,locks,consider.map(p=>layout.toSource(p.x,p.y)),clip):undefined;
  const stage=frame&&preview&&open;
  return <details className="local-section frame-check" onToggle={e=>{expand(e.currentTarget.open);if(!e.currentTarget.open)read(undefined);}}>
    <summary>报名照与头像检查</summary>
    {open&&<>
      <p>在下方成品图点发顶、两边肩线或文字对角。标记随取景更新，仅用于本次检查。请按实际用途核对像素与背景。</p>
      {!preview?<button type="button" disabled={busy} className="secondary small" onClick={toggle}>打开成品检查</button>:!frame?<p>请等待成品预览，检查时关闭曝光提示。</p>:null}
      {stage&&frame&&<>
        <div style={{display:'flex',flexWrap:'wrap',gap:6}}>
          <select aria-label="检查标记" value={sel} onChange={e=>pick(+e.target.value)}>
            {labels.map((name,i)=><option key={name} value={i}>{name}</option>)}
          </select>
          <button className="secondary small" onClick={()=>{set([]);pick(0);}}>清除检查标记</button>
        </div>
        {w===h&&<label><input type="checkbox" checked={round} onChange={e=>circle(e.target.checked)}/>圆形头像预览</label>}
        <div style={{position:'relative',margin:'8px auto',width:'100%',maxWidth:Math.min(400,285*w/h),overflow:'hidden'}}>
          <img alt="取景核对图" src={frame.image} draggable={false} style={{width:'100%',display:'block',cursor:'crosshair'}}
            onLoad={e=>{try{read({src:frame,bg:background(e.currentTarget)});}catch{read(undefined);}}}
            onClick={e=>{
              const box=e.currentTarget.getBoundingClientRect();
              const pos=layout.toSource((e.clientX-box.x)/box.width,(e.clientY-box.y)/box.height);
              if(!Number.isFinite(pos.x+pos.y))return;
              const next=marks.slice();next[sel]=pos;set(next);pick((sel+1)%labels.length);
            }}/>
          {clip&&<span style={{position:'absolute',inset:0,borderRadius:'50%',border:'1px solid white',boxShadow:'0 0 0 400px #080c13b0',pointerEvents:'none'}}/>}
          {eyes.filter(inside).map((p,i)=><i key={i} style={{...positioned(p),width:9,height:9,border:'1px solid #fff',borderRadius:'50%',boxShadow:'0 0 2px black'}}/>)}
          {points.map((p,i)=>p&&inside(p)&&<span key={i} title={labels[i]} style={{...positioned(p),borderRadius:8,background:'#102727',color:'#8aefca',padding:'0 3px',fontSize:11}}>{i+1}</span>)}
        </div>
        {clip&&<p>圆形仅模拟显示，导出仍是方图。</p>}
      </>}
      <div role="status" style={{lineHeight:1.75}} data-size={w+'x'+h}>
        {eyes.length===2?<div>双眼距顶边 <b>{measure((eyes[0].y+eyes[1].y)/2,h)}</b></div>:<div>双眼定位不足，请手动核对。</div>}
        {top&&<div>发顶距上边 <b>{measure(top.y,h)}</b></div>}
        {l&&r&&<div>肩宽占比 <b>{measure(Math.abs(r.x-l.x),w)}</b></div>}
        {eyes.some(p=>!inside(p))&&<div className="set-area-warning">眼睛超出当前范围。</div>}
        {[top,l,r].some(p=>p&&!inside(p))&&<div className="set-area-warning">发顶或肩部标记超出范围。</div>}
        {rect.length>0&&<div className={rect.every(inside)?'':'set-area-warning'}>{rect.every(inside)?'文字角点在范围内。':'文字可能被裁掉。'}</div>}
        {a&&b&&Math.abs(a.x-b.x)*w<2&&<div>请标出文字两端。</div>}
      </div>
      {checkFit&&<>{next?<button type="button" className="secondary small" disabled={busy} onClick={()=>change(next)}>为标记留边</button>:
        <p>当前比例、边界或锁定设置无法容纳所有标记。</p>}</>}
      {stage&&bg&&<>
        <div aria-label="背景八处取样" style={{display:'flex',gap:2,marginBlock:6}}>{bg.colors.map((v,i)=>
          <span key={i} title={'RGB '+v.join(', ')} style={{background:'rgb('+v.join(',')+')',height:17,flex:1}}/>)}</div>
        <div>两侧最大通道差 <b>{bg.span} / 255</b></div>
        <p>取左右上半部各四处均色。头发、衣领和阴影也会拉大差值。请再核对导出文件。</p>
      </>}
    </>}
  </details>;
}
