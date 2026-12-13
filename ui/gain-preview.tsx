import React,{useState} from 'react';
import {invoke,messageOf} from './model';
import {language} from './locale';

type PhotoKey={id:string; revision:number};
type Scene={width:number;height:number;reference:string;extended:string;peak:number;above:number;ev:number};
type Result={width:number;height:number;pixelFormat:string;image:string;scene:Scene|null;digest:string;neutral:boolean;exposure:number};
type Output={cancelled?:boolean;file?:string;width:number;height:number};
type Proof={width:number;height:number;profile:string;before:string;after:string;overlay:string;device:string;
  mean:number;peak:number;samples:number;marked:number};
type Device='screen'|'swop'|'adobeRgb';

const local=(zh:string,en:string)=>language()==='en'?en:zh;
const card: React.CSSProperties={display:'grid',gap:8,minWidth:0,maxWidth:360,marginTop:8};
const photoStyle:React.CSSProperties={display:'block',width:'100%',maxHeight:255,objectFit:'contain'};
const row:React.CSSProperties={display:'flex',flexWrap:'wrap',alignItems:'center',gap:6};

function Compare({left,right,a,b}:{left:string;right:string;a:string;b:string}){
  const [pos,setPos]=useState(50);
  return <div>
    <div style={{...row,justifyContent:'space-between',paddingBottom:5}}><small>{a}</small><small>{b}</small></div>
    <div style={{position:'relative',overflow:'hidden',background:'#17191b'}}>
      <img src={right} alt={b} style={photoStyle}/>
      <img src={left} alt={a} style={{...photoStyle,position:'absolute',inset:0,height:'100%',clipPath:'inset(0 '+(100-pos)+'% 0 0)'}}/>
      <i aria-hidden style={{position:'absolute',left:pos+'%',top:0,bottom:0,borderLeft:'1px solid white'}}/>
    </div>
    <input type="range" min="0" max="100" aria-label={local('校样对比分界线','Proof comparison split')}
      value={pos} style={{width:'100%',margin:'6px 0'}} onChange={e=>setPos(Number(e.target.value))}/>
  </div>;
}

export function GainPreview({id,revision}:PhotoKey){
  const [view,setView]=useState<Result|null>(null),[pending,setPending]=useState(false),[error,setError]=useState('');
  const [saved,setSaved]=useState('');
  async function read(){
    if(pending)return;
    if(view){setView(null);setSaved('');setError('');return;}
    setPending(true);setError('');
    try{setView(await invoke<Result>('gainPreview',{id,revision}));}
    catch(e){setError(messageOf(e));}
    finally{setPending(false);}
  }
  async function save(){
    if(!view?.scene||(!view.neutral&&!view.exposure)||pending)return;
    setPending(true);setError('');setSaved('');
    try{
      const result=await invoke<Output>('gainPreview',{id,revision,action:view.exposure?'exportExposure':'export',digest:view.digest});
      if(result.file)setSaved(result.file+' · '+result.width+' × '+result.height);
    }catch(e){setError(messageOf(e));}
    finally{setPending(false);}
  }
  const scene=view?.scene;
  return <><dt>HDR 增益图</dt><dd>
    <button type="button" className="secondary small" disabled={pending} onClick={()=>void read()}>
      {view?'收起增益图':pending?'正在解码…':'查看增益图'}</button>
    {error&&<p role="alert">{error}</p>}
    {view&&<div style={card}>
      <img alt="HDR 增益图" src={view.image} style={photoStyle}/>
      <small>{view.width} × {view.height} · {view.pixelFormat}</small>
      {scene?<><Compare a={view.exposure?local('曝光版 SDR','Exposed SDR'):local('原片 SDR','Original SDR')} b={local('重建高光','Reconstructed highlights')}
        left={scene.reference} right={scene.extended}/>
        <small>{local('两侧同降','Both reduced by')} {scene.ev.toFixed(2)} EV · {local('SDR 屏幕模拟','SDR simulation')}</small>
        <small>{local('抽样亮度峰值','Sampled peak luminance')} {scene.peak.toFixed(3)} × {local('参考白','reference white')} · {scene.above}/{scene.width*scene.height} {local('点超白','above white')}</small>
        <span>{view.exposure?local('仅应用全局曝光 ','Global exposure only ')+(view.exposure>0?'+':'')+view.exposure+' EV'+local('。分享保持 SDR。',' · Sharing remains SDR.'):local('只从原片重建。普通修图和分享保持 SDR。','Reconstructed from the original. Editing and sharing remain SDR.')}</span>
        {(view.neutral||view.exposure!==0)?<><button type="button" className="secondary small" disabled={pending} onClick={()=>void save()}>
          {pending?local('正在重建…','Reconstructing…'):view.exposure?local('另存曝光版 HDR','Save exposure-adjusted HDR as'):local('另存原片 HDR','Save original HDR as')}</button>
          <small>{local('线性 sRGB 浮点 EXR，需支持 EXR 的查看器。','Linear sRGB float EXR. Requires an EXR viewer.')}</small></>:
          <small>{local('此版本包含其他调整。HDR 导出仅支持原片或单独调整曝光。','HDR export requires an original or exposure-only revision.')}</small>}
        {saved&&<small role="status">{saved}</small>}
      </>:<span>{local('增益参数或几何对应不完整，只显示辅助图。编辑与分享保持 SDR。','Incomplete gain metadata or geometry. Only the auxiliary map is available. Editing and sharing remain SDR.')}</span>}
    </div>}
  </dd></>;
}

export function ColorProof({id,revision}:PhotoKey){
  const [proof,setProof]=useState<Proof|null>(null);
  const [target,setTarget]=useState<Device>('screen');
  const [overlay,setOverlay]=useState(false);
  const [busy,setBusy]=useState(false),[error,setError]=useState('');
  async function run(){
    if(busy)return;
    if(proof){setProof(null);return;}
    setBusy(true);setError('');setOverlay(false);
    try{setProof(await invoke<Proof>('colorProof',{id,revision,target}));}
    catch(e){setError(messageOf(e));}
    finally{setBusy(false);}
  }
  const label=local('ICC 软打样','ICC soft proof');
  return <><dt>{label}</dt><dd><div style={row}>
    <select disabled={busy} aria-label={local('校样目标','Proof target')} value={target}
      style={{maxWidth:'100%'}} onChange={e=>{setTarget(e.target.value as Device);setProof(null);setError('');}}>
      <option value="screen">{local('窗口所在显示器','Current monitor')}</option>
      <option value="swop">{local('印刷 · SWOP 涂布纸','Print · SWOP coated')}</option>
      <option value="adobeRgb">Adobe RGB (1998)</option>
    </select>
    <button disabled={busy} className="secondary small" type="button" onClick={()=>void run()}>
      {busy?local('正在校样…','Proofing…'):proof?local('收起校样','Hide proof'):local('查看校样','View proof')}</button>
    </div>
    {error&&<p role="alert">{error}</p>}
    {proof&&<div style={card}>
      <small>{proof.profile} · {proof.device}</small>
      <Compare a={local('已保存调整','Saved edits')} b={overlay?local('差异位置','Difference map'):label}
        left={proof.before} right={overlay?proof.overlay:proof.after}/>
      <label style={row}><input type="checkbox" checked={overlay} onChange={e=>setOverlay(e.target.checked)}/>
        {local('标出通道差 ≥ 10 的位置','Mark channel differences ≥ 10')}</label>
      <small>{(100*proof.marked/proof.samples).toFixed(2)}% · {local('平均最大通道差','Mean max channel difference')} {proof.mean.toFixed(2)}/255</small>
      <small>{local('已提交画面转入目标配置再转回 sRGB，透明处按白底。色差图用于检查，不能代替校准或实物打样。','Saved image converted to the target profile and back to sRGB over white. This cannot replace calibration or a physical proof.')}</small>
    </div>}
  </dd></>;
}
