import React,{useEffect,useState} from 'react';
import {invoke,messageOf} from './model';
import {localize} from './locale';
import type {ExportSettings} from './export-settings';

type Requirement={
  id:string;revision:number;region:string;purpose:string;source:string;date:string;
  width:number;height:number;minBytes:number;maxBytes:number;format:ExportSettings['format'];background:string;tolerance:number;
};
type Shelf={items:Requirement[];selected:string|null};
type Receipt={name:string;format:string;bytes:number;width:number;height:number;orientation:number;frames:number;
  total:number;mismatch:number;failures:string[]};
const blank:Requirement={id:'',revision:0,region:'',purpose:'',source:'',date:'',width:0,height:0,
  minBytes:0,maxBytes:0,format:'jpeg',background:'',tolerance:12};

type Props={id:string;revision:number;busy:boolean;working:(v:boolean)=>void;apply:(options:ExportSettings)=>void};

export function CredentialRequirements({id,revision,busy,working,apply}:Props){
  const [book,setBook]=useState<Requirement[]>([]),[item,setItem]=useState(blank);
  const [receipt,setReceipt]=useState<Receipt|null>(null),[ready,setReady]=useState(false);
  const [error,setError]=useState(''),[note,setNote]=useState(''),[removing,setRemoving]=useState(false);
  useEffect(()=>{
    let live=true;
    invoke<Shelf>('photoRequirements',{action:'list'}).then(data=>{
      if(live&&Array.isArray(data?.items)){setBook(data.items);setReady(true);}
    }).catch(e=>{if(live)setError(messageOf(e));});
    return ()=>{live=false;};
  },[]);
  const valid=[item.width,item.height].every(n=>Number.isInteger(n)&&n>0&&n<=65535)&&item.width*item.height<=80000000&&
    [item.minBytes,item.maxBytes].every(n=>Number.isInteger(n)&&n>=0&&n<=500000000)&&
    (!item.maxBytes||item.maxBytes>=item.minBytes)&&Number.isInteger(item.tolerance)&&item.tolerance>=0&&item.tolerance<=64;
  const named=!!item.region.trim()&&!!item.purpose.trim();
  const documented=named&&!!item.source.trim()&&!!item.date;
  function update(next:Requirement){
    setItem(next);setReceipt(null);setNote('');setError('');setRemoving(false);
  }
  async function run(action:'save'|'copy'|'remove'|'inspect'){
    setError('');setNote('');setReceipt(null);working(true);
    try{
      if(action==='inspect'){
        setReceipt(await invoke<Receipt|null>('inspectCredentialPhoto',{id,revision,item}));
        return;
      }
      const data=await invoke<Shelf>('photoRequirements',{action:action==='remove'?'remove':'save',
        item:action==='copy'?{...item,id:'',revision:0}:item});
      setBook(data.items);update(data.items.find(r=>r.id===data.selected)??blank);
      setNote(action==='remove'?'已移除本地要求。':'已记入当前图库的报名要求。');
    }catch(e){setError(messageOf(e));}finally{working(false);}
  }
  const numberField=(key:'width'|'height'|'minBytes'|'maxBytes'|'tolerance',label:string,min:number,max:number)=>
    <label>{label}<input type="number" aria-label={label} min={min} max={max} step={1}
      value={item[key]|| (key==='tolerance'?0:'')} placeholder={min===0?'不限':'必填'} onChange={e=>update({...item,[key]:Number(e.target.value)})}/></label>;

  return <fieldset className="export-fields" disabled={busy||!ready}>
    <div className="export-grid">
    <strong style={{gridColumn:'1/-1'}}>证件照要求与成品核对</strong>
    <label style={{gridColumn:'1/-1'}}>已记要求<select aria-label="已记要求" value={item.id} onChange={e=>update(book.find(r=>r.id===e.target.value)??blank)}>
      <option value="">填写新要求</option>
      {book.map(r=><option key={r.id} value={r.id} translate="no">{r.region} · {r.purpose} · {r.date||localize('日期未填')}</option>)}
    </select></label>
    <label>适用地区<input aria-label="适用地区" value={item.region} maxLength={64} onChange={e=>update({...item,region:e.target.value})}/></label>
    <label>机构与用途<input aria-label="机构与用途" value={item.purpose} maxLength={96} onChange={e=>update({...item,purpose:e.target.value})}/></label>
    <label>要求来源<input aria-label="要求来源" placeholder="通知名称或网址，仅保存在本机" maxLength={512}
      value={item.source} onChange={e=>update({...item,source:e.target.value})}/></label>
    <label>来源日期<input type="date" aria-label="来源日期" value={item.date} onChange={e=>update({...item,date:e.target.value})}/></label>
    {numberField('width','要求宽度 px',1,65535)}{numberField('height','要求高度 px',1,65535)}
    <label>要求格式<select aria-label="要求格式" value={item.format} onChange={e=>update({...item,format:e.target.value as Requirement['format']})}>
      <option value="jpeg">JPEG</option><option value="png">PNG</option><option value="tiff">TIFF</option>
    </select></label>
    {numberField('minBytes','文件下限 B',0,500000000)}{numberField('maxBytes','文件上限 B',0,500000000)}
    <label style={{display:'flex',alignItems:'center'}}><input style={{width:'auto'}} type="checkbox" checked={!!item.background} onChange={e=>update({...item,background:e.target.checked?'#ffffff':''})}/>核对背景色</label>
    {!!item.background&&<>
      <label><span>目标 RGB <span translate="no">{item.background}</span></span><input type="color" aria-label="要求背景色" value={item.background} onChange={e=>update({...item,background:e.target.value})}/></label>
      {numberField('tolerance','每通道容差',0,64)}
    </>}
    </div>
    {!!item.background&&<p className="export-note">只抽查左右上角与距顶边五分之一处的两侧。头发或饰品进入样区也会提示差异。不会替换底色。</p>}
    <p className="export-note"><span>{documented?'仅依据你填写的资料。':'地区、用途、来源或日期未填全，无法确认要求是否适用。'}</span>不保证机构审核通过。</p>
    {!valid&&<small>请输入有效宽高、整数容差和文件范围。体积以字节为单位，空白表示不限。</small>}
    <div className="frame-actions" style={{marginTop:10,flexWrap:'wrap'}}>
      <button type="button" className="secondary small" disabled={!named||!valid} onClick={()=>void run('save')}>{item.id?'更新报名要求':'保存报名要求'}</button>
      {item.id&&<><button type="button" className="text-button" disabled={!named||!valid} onClick={()=>void run('copy')}>另存要求</button>
        <button type="button" className="text-button" onClick={()=>removing?void run('remove'):setRemoving(true)}>{removing?'确认移除要求':'移除要求'}</button></>}
    </div>
    <div className="frame-actions" style={{margin:'8px 0',flexWrap:'wrap'}}>
      <button type="button" className="secondary small" disabled={!valid} onClick={()=>{
        apply({format:item.format,layout:'crop',longEdge:0,outputWidth:item.width,outputHeight:item.height,quality:95,
          ...(item.format==='jpeg'?{maxBytes:item.maxBytes}:{})});
        setReceipt(null);setNote('已设定导出尺寸与格式。只有 JPEG 可限制文件上限，其他要求请在导出后核对。');
      }}>套用尺寸与格式</button>
      <button type="button" className="secondary small" disabled={!valid} onClick={()=>void run('inspect')}>选择成品核对</button>
    </div>
    {note&&<small role="status">{note}</small>}{error&&<small className="field-error" role="alert">{error}</small>}
    {receipt&&<div role="status" style={{background:'var(--surface)',border:'1px solid var(--line)',borderRadius:6,padding:10,overflowWrap:'anywhere',fontSize:12,lineHeight:1.6}}>
      <strong translate="no">{receipt.name}</strong>
      <p>{receipt.format.toUpperCase()} · {receipt.width} × {receipt.height} px · {receipt.bytes.toLocaleString()} B</p>
      <p>{receipt.total?<><span>背景样区超出容差或透明的像素</span> {receipt.mismatch} / {receipt.total}</>:'未检查背景色。'}</p>
      <p>{receipt.failures.length?<><strong>需复核</strong> {receipt.failures.map(s=><span key={s}> · <span>{s}</span></span>)}</>:'所填技术项目未发现差异。'}</p>
      <small>本次只核对所选文件。请另行检查头部占比、完整背景和机构最新要求。</small>
    </div>}
  </fieldset>;
}
