import React, {useEffect, useId, useLayoutEffect, useMemo, useRef, useState} from 'react';
import {Control, PhotoDocument, Preview, Values, invoke, messageOf, displayValue, groupControls, groupName, manualGroup, quantize} from './model';
import {ControlVisit,useVisitPanel} from './adjusted';
import {Icon, IconName} from './icons';
import {AdvancedProps, CurveEditor, GradingEditor, HslEditor} from './advanced';
import {parameterSearch} from './parameter-search';
import {deepSpotRecipe} from './portrait-deep-spots';
import {language} from './locale';

export function IconButton({icon, label, onClick, disabled, active, className = '', size = 16}: {
  icon: IconName; label: string; onClick: () => void; disabled?: boolean; active?: boolean; className?: string; size?: number;
}) {
  return <button type="button" className={'icon-button ' + className + (active ? ' active' : '')} title={label} aria-label={label}
    aria-pressed={active === undefined ? undefined : active} disabled={disabled} onClick={onClick}><Icon name={icon} size={size}/></button>;
}
export function Modal({title, children, close, className = ''}: {title: string; children: React.ReactNode; close: () => void; className?: string}) {
  const panel = useRef<HTMLDivElement>(null);
  const closeRef = useRef(close); closeRef.current = close;
  const heading = useId();
  useEffect(() => {
    const previous = document.activeElement as HTMLElement | null;
    const targets = () => Array.from(panel.current?.querySelectorAll<HTMLElement>('button:not(:disabled), input:not(:disabled), select:not(:disabled), textarea:not(:disabled), [tabindex="0"]') || []);
    const timer = window.setTimeout(() => (panel.current?.querySelector<HTMLElement>('[data-focus]') || targets()[0] || panel.current)?.focus(), 0);
    const trap = (event: KeyboardEvent) => {
      if (event.key === 'Escape') { event.stopImmediatePropagation(); event.preventDefault(); closeRef.current(); }
      if (event.key !== 'Tab') return;
      const choices = targets();
      if (!choices.length) { event.preventDefault(); return; }
      const first = choices[0], last = choices[choices.length - 1];
      if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
      else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
    };
    document.addEventListener('keydown', trap, true);
    return () => {window.clearTimeout(timer); document.removeEventListener('keydown', trap, true); if (previous?.isConnected) previous.focus();};
  }, []);
  return <div className="scrim" onPointerDown={e => {if (e.target === e.currentTarget) close();}}>
    <div role="dialog" aria-modal="true" aria-labelledby={heading} tabIndex={-1} className={'dialog ' + className} ref={panel}>
      <div className="dialog-title"><h2 id={heading}>{title}</h2><IconButton label="关闭对话框" icon="close" onClick={close}/></div>
      {children}
    </div>
  </div>;
}
export function Histogram({frame, empty, mode, setMode}: {
  frame: Preview | null; empty: boolean; mode: 'luma'|'rgb'; setMode: (mode: 'luma'|'rgb')=>void;
}) {
  const [open, setOpen] = useState(true);
  const lines = useMemo(()=>{
    if (!open || empty || !frame) return [];
    const channels = mode==='rgb' ? frame.rgbHistogram : [frame.histogram];
    if (!channels || channels.length!==(mode==='rgb'?3:1) || !channels.every(bins=>
      Array.isArray(bins) && bins.length===256 && bins.every(n=>Number.isFinite(n) && n>=0))) return [];
    const maximum = Math.max(1,...channels.map(bins=>Math.max(...bins)));
    return channels.map(bins=>bins.map((count,i)=>(i===0?'M':'L')+i+' '+(50-count/maximum*47).toFixed(1)).join(' '));
  },[frame,empty,mode,open]);
  return <section className={'hist-section' + (open ? '' : ' closed')}>
    <div className="hist-header">
      <button className="section-trigger" aria-expanded={open} onClick={() => setOpen(!open)}>直方图<Icon name="chevron" className={open ? '' : 'folded'} size={13}/></button>
      <select aria-label="直方图显示模式" value={mode} onChange={e=>setMode(e.target.value==='rgb'?'rgb':'luma')}>
        <option value="luma">亮度</option><option value="rgb">RGB 彩色</option>
      </select>
    </div>
    {open && <div className="hist-chart">
      <svg viewBox="0 0 256 52" role="img" aria-label={!lines.length?'暂无直方图':mode==='rgb'?'当前预览的红绿蓝通道分布，横轴从弱到强':'当前预览的亮度分布，横轴从阴影到高光'} preserveAspectRatio="none">
        <path className="grid-line" d="M1 1v50 M64 1v50 M128 1v50 M192 1v50 M255 1v50 M1 26h254 M1 50h254"/>
        {lines.map((line,i)=><g key={i} className={mode==='rgb'?['hist-red','hist-green','hist-blue'][i]:undefined}>
          <path className="hist-fill" d={line+' L255 50 L0 50Z'}/><path className="hist-outline" d={line}/>
        </g>)}
      </svg>
      {!lines.length && <span className="hist-empty">{empty?'导入后显示':frame&&mode==='rgb'?'此预览没有 RGB 数据':'正在计算…'}</span>}
    </div>}
  </section>;
}

function groupIcon(label: string): IconName {
  if (/光|light|tone|basic|基础/i.test(label)) return 'sun';
  if (/HSL|曲线|curve/i.test(label)) return 'channels';
  if (/色|color|白平衡/i.test(label)) return 'palette';
  if (/局部|蒙版|人物|mask|portrait/i.test(label)) return 'brush';
  if (/细节|detail/i.test(label)) return 'detail';
  return 'sliders';
}
type RowActions={draft:(c:Control,v:number)=>void;commit:(c:Control,v:number)=>void;cancel:()=>void;more:(c:Control)=>void};
const hexShade=(color:number)=>'#'+color.toString(16).padStart(6,'0').toUpperCase();
function SavedLipPalette({value,disabled,apply}:{value:number;disabled:boolean;apply:(value:number)=>void}){
  const [colors,setColors]=useState<number[]>([]),[error,setError]=useState(''),[saving,setSaving]=useState(false);
  useEffect(()=>{let live=true;invoke<number[]>('lipPalette').then(v=>{if(live)setColors(v);}).catch(e=>{if(live)setError(messageOf(e));});return ()=>{live=false;};},[]);
  const color=(value-1)&0xffffff;
  async function edit(remove:boolean){
    setSaving(true);setError('');
    try{setColors(await invoke<number[]>('editLipPalette',{color,remove}));}catch(e){setError(messageOf(e));}finally{setSaving(false);}
  }
  return <div className="lip-palette">
    {colors.map(rgb=><button type="button" key={rgb} disabled={disabled||saving} aria-label={'使用唇色 '+hexShade(rgb)} aria-pressed={value>0&&color===rgb}
      onClick={()=>apply((value>0x2000000?0x2000001:0x1000001)+rgb)}><span aria-hidden="true" style={{backgroundColor:hexShade(rgb),display:'inline-block',width:12,height:12}}/> {hexShade(rgb)}</button>)}
    {value>0&&<button type="button" disabled={disabled||saving} onClick={()=>void edit(colors.includes(color))}>{colors.includes(color)?'移除当前收藏':'收藏当前色号'}</button>}
    {error&&<small role="alert">{error}</small>}
  </div>;
}
const SliderRow=React.memo(function SliderRow({control, value, committed, locked, disabled, version, actions}: {
  control: Control; value: number; committed: number; locked: boolean; disabled: boolean; version:string;
  actions:React.MutableRefObject<RowActions>;languageKey:string;
}) {
  const draft=(v:number)=>actions.current.draft(control,v),finish=(v:number)=>actions.current.commit(control,v);
  const cancel=()=>actions.current.cancel(),more=()=>actions.current.more(control);
  const numberInput=useRef<HTMLInputElement>(null);
  const editingNumber=useRef<string|null>(null);
  const active = useRef<string|null>(null);
  const pointer=useRef<number|null>(null);
  const releaseFallback=useRef<(()=>void)|null>(null);
  useEffect(()=>()=>releaseFallback.current?.(),[version]);
  const id = useId();
  const formatted=displayValue(value,control);
  useLayoutEffect(()=>{
    if(editingNumber.current!==version && numberInput.current)numberInput.current.value=formatted;
  },[formatted,version]);
  const ratio = (value - control.min) / (control.max - control.min || 1) * 100;
  const middle = (control.initial - control.min) / (control.max - control.min || 1) * 100;
  const enterNumber = (input: HTMLInputElement) => {
    if(editingNumber.current!==version){editingNumber.current=null;return;}
    editingNumber.current=null;
    const raw=input.value;
    if (raw.trim() === '' || !Number.isFinite(Number(raw))) { input.value=displayValue(committed,control);cancel(); return; }
    const n = quantize(Number(raw), control);
    input.value=displayValue(n,control);
    if (n !== committed) finish(n); else cancel();
  };
  const commitRange = (raw: string) => {
    const owner=active.current; active.current=null;
    if(owner!==version)return;
    const n = quantize(Number(raw), control);
    if (n !== committed) finish(n); else cancel();
  };
  function beginPointer(e:React.PointerEvent<HTMLInputElement>){
    if(e.button!==0||!e.isPrimary)return;
    releaseFallback.current?.();
    const input=e.currentTarget,id=e.pointerId;
    pointer.current=id;active.current=version;
    let trackingOutsideThumb=false;
    const resume=(event:PointerEvent)=>{if(event.pointerId===id)trackingOutsideThumb=true;};
    // A WebView range can release its native thumb capture while the primary
    // button is still held. Continue against the same track until the real up.
    const follow=(event:PointerEvent)=>{
      if(!trackingOutsideThumb||event.pointerId!==id||input.disabled)return;
      const box=input.getBoundingClientRect();
      const thumb=parseFloat(getComputedStyle(input).getPropertyValue('--slider-thumb'))||9;
      const fraction=Math.max(0,Math.min(1,(event.clientX-box.left-thumb/2)/Math.max(1,box.width-thumb)));
      const next=quantize(control.min+fraction*(control.max-control.min),control);
      if(Number(input.value)===next)return;
      Object.getOwnPropertyDescriptor(HTMLInputElement.prototype,'value')!.set!.call(input,String(next));
      input.dispatchEvent(new Event('input',{bubbles:true}));
    };
    const move=(event:PointerEvent)=>{if(event.buttons&1)follow(event);};
    const cleanup=()=>{
      window.removeEventListener('pointerup',up,true);window.removeEventListener('pointercancel',stop,true);
      window.removeEventListener('pointermove',move,true);input.removeEventListener('lostpointercapture',resume);
      window.removeEventListener('blur',blur);releaseFallback.current=null;pointer.current=null;
    };
    const up=(event:PointerEvent)=>{if(event.pointerId===id){follow(event);cleanup();commitRange(input.value);}};
    const blur=()=>{cleanup();if(active.current===version){active.current=null;cancel();}};
    const stop=(event:PointerEvent)=>{if(event.pointerId===id)blur();};
    window.addEventListener('pointerup',up,true);window.addEventListener('pointercancel',stop,true);
    input.addEventListener('lostpointercapture',resume);window.addEventListener('pointermove',move,true);
    window.addEventListener('blur',blur);releaseFallback.current=cleanup;
  }
  if(control.key.endsWith('_lip_swatch'))return <div className="slider-row" data-parameter={control.key}>
    <div className="slider-caption"><label htmlFor={id}>{control.label}</label><button type="button" className="param-more" disabled={disabled} onClick={more} aria-label={control.label+'选项'}><Icon name={locked?'lock':'dots'} size={13}/></button></div>
    <select id={id} value={value===0?'natural':value>0x2000000?'fill':'custom'} disabled={disabled||locked} onChange={e=>finish(e.target.value==='natural'?0:(e.target.value==='fill'?0x2000001:0x1000001)+(value?((value-1)&0xffffff):0xad5368))}>
      <option value="natural">自然提色</option><option value="custom">自选唇色</option><option value="fill">自选唇色 · 补齐唇内</option>
    </select>
    {value>0&&<input type="color" aria-label="选择唇色" disabled={disabled||locked} value={'#'+((value-1)&0xffffff).toString(16).padStart(6,'0')} onChange={e=>finish((value>0x2000000?0x2000001:0x1000001)+parseInt(e.target.value.slice(1),16))}/>}
    <SavedLipPalette value={value} disabled={disabled||locked} apply={finish}/>
    <small>用「自然唇色」调节上色强度</small>
  </div>;
  if(control.key.endsWith('_backgroundOutput'))return <div className="slider-row" data-parameter={control.key}>
    <div className="slider-caption"><label htmlFor={id}>背景替换</label><button className="param-more" type="button" onClick={more}
      disabled={disabled} aria-label="背景替换选项"><Icon name={locked?'lock':'dots'} size={13}/></button></div>
    <select id={id} value={Math.min(value,2)} disabled={disabled||locked} onChange={e=>finish(Number(e.target.value)===2?0xffffff+2:Number(e.target.value))}>
      <option value={0}>保留原图</option><option value={1}>透明背景</option><option value={2}>纯色背景</option></select>
    {value>=2&&<input type="color" aria-label="替换背景颜色" disabled={disabled||locked} value={'#'+(value-2).toString(16).padStart(6,'0')}
      onChange={e=>finish(parseInt(e.target.value.slice(1),16)+2)}/>}
  </div>;
  const portraitValue=control.key.startsWith('portrait_p');
  const isPreview=value!==committed;
  const feedback=portraitValue&&(locked||isPreview||committed!==control.initial);
  const feedbackState=locked?'locked':isPreview?'preview':'saved';
  const en=language()==='en';
  const defaultText=displayValue(control.initial,control);
  const previousText=displayValue(committed,control);
  const summary=locked?(en?'Locked':'已锁定'):isPreview?
    (en?'Preview ':'预览 ')+previousText+' →':(en?'Default ':'初始 ')+defaultText+' →';
  const description=portraitValue?[
    (en?'Default ':'初始 ')+defaultText,(en?'Current ':'已应用 ')+previousText,
    isPreview?(en?'Preview ':'预览 ')+formatted:'',locked?(en?'Locked':'已锁定'):''
  ].filter(Boolean).join(' · '):undefined;
  return <div className={'slider-row' + (locked ? ' locked' : '') + (committed !== control.initial ? ' modified' : '')} data-parameter={control.key}>
    <div className="slider-caption"><label htmlFor={id} title={description}>{control.label}</label>
      {feedback&&<span className="setting-feedback" data-initial={control.initial} data-committed={committed}
        data-value={value} data-state={feedbackState} title={description}>{summary}</span>}
      <button className={'param-more' + (locked ? ' is-locked' : '')} type="button" onClick={more}
        disabled={disabled} aria-label={control.label + '选项'} title={control.label + '选项'}><Icon name={locked ? 'lock' : 'dots'} size={13}/></button>
      <input ref={numberInput} className="number-entry" type="text" inputMode="decimal" aria-label={control.label + '数值'} defaultValue={formatted}
        disabled={disabled || locked} onFocus={e => {editingNumber.current=version;e.currentTarget.select();}}
        onKeyDown={e => {
          if(e.nativeEvent.isComposing)return;
          if(e.key==='Enter'){e.preventDefault();e.currentTarget.blur();}
          if(e.key==='Escape'){editingNumber.current=null;e.currentTarget.value=displayValue(committed,control);cancel();e.currentTarget.blur();}
        }}
        onBlur={e=>enterNumber(e.currentTarget)}/>
    </div>
    <input id={id} aria-label={control.label} aria-valuetext={description} type="range" min={control.min} max={control.max} step={control.step} value={value}
      disabled={disabled || locked} style={{'--pos': ratio + '%','--low': Math.min(ratio, middle) + '%','--high': Math.max(ratio, middle) + '%','--mid': middle + '%'} as React.CSSProperties}
      onPointerDown={beginPointer}
      onChange={e => {if(active.current!==null && active.current!==version)return; active.current=version; draft(Number(e.target.value));}}
      onKeyUp={e => { if (['ArrowLeft','ArrowRight','ArrowDown','ArrowUp','Home','End','PageDown','PageUp'].includes(e.key)) commitRange(e.currentTarget.value); }}
      onBlur={e => {if(pointer.current===null)commitRange(e.currentTarget.value);}}/>
  </div>;
});
const faceSections=[
  {name:'肤质',suffix:/^(light|smooth|redness|even|under_eye|pigment_|skin_|acne_|selfie_|mixed_light_|neck_lines|forehead_lines|smile_lines|eye_circle|eye_bag)/},
  {name:'脸型',suffix:/^(slim|jaw|chin|forehead$|cheek|temple|double_chin|id_face)/},
  {name:'眼眉',suffix:/eye|iris|brow|sclera|mascara/},
  {name:'鼻唇',suffix:/nose|mouth|lip|philtrum/},
  {name:'妆容',suffix:/lip_(swatch|color|saturation|lightness|relief)|eyeliner|mascara|makeup|blush|brow_color|teeth|gum_show|smile$/},
  {name:'头发',suffix:/^hair/},
];
function PigmentLimits({list,values,locks,disabled,commit}:AdvancedProps){
  const control=list.find(c=>c.key.endsWith('_pigment_guard'));
  if(!control)return null;
  const prefix=control.key.slice(0,-5);
  const value=(part:string)=>values[prefix+part]??0;
  const soft=value('soft'),guard=value('guard'),active=soft>0&&guard>0;
  const limits=['left','nose','right'];
  const person=prefix.slice(0,-'pigment_'.length);
  const acneKeys=[person+'acne_red',person+'acne_relief'];
  const supportsAcne=acneKeys.every(k=>list.some(c=>c.key===k));
  const acneLocked=acneKeys.some(k=>locks.includes(k));
  const focus=prefix+'focus';
  const supportsFocus=supportsAcne&&list.some(c=>c.key===focus);
  const canStart=list.some(c=>c.key===prefix+'soft')&&!disabled&&!locks.includes(control.key)&&!locks.includes(prefix+'soft');
  const deep=deepSpotRecipe(person,list,values,locks);
  return <div className="pigment-limits">
    {deep&&<button type="button" className="secondary small"
      disabled={disabled||deep.locked||deep.applied}
      title={deep.locked?'深斑配方中有参数已锁定':'淡斑、痘印和局部加强设为 80，分区保护 100，保留点外沿过渡 85。保留原有分区上限。'}
      onClick={()=>commit(deep.patch,'深斑保纹')}>深斑保纹</button>}
    {!active?<><p>{guard>0?'先调柔和淡斑，保护才会生效。':'开启保护后，左右颊和鼻梁可分别限量，密斑暂停叠加。'}</p>
      <button type="button" className="secondary small" disabled={!canStart}
        onClick={()=>commit({[prefix+'soft']:soft||70,[control.key]:guard||100},'开启分区保护')}>开启分区保护</button></>:
      <><div aria-label="当前分区上限">{limits.map((part,i)=><span key={part}>{['左颊','鼻梁','右颊'][i]} <b>{Math.min(soft,value(part)||soft)}</b></span>)}</div>
      <p>分区值为 0 时随总量，其余数值为上限。密斑暂停叠加。</p>
      {supportsAcne&&<button type="button" className="secondary small"
        disabled={disabled||acneLocked||acneKeys.every(k=>values[k]===soft)}
        title={acneLocked?'痘印参数已锁定':'将红痘印、凸痘亮边和暗影设为当前柔和淡斑总量，分区上限仅限制淡斑。'}
        onClick={()=>commit({[acneKeys[0]]:soft,[acneKeys[1]]:soft},'痘印与淡斑同强度')}>痘印也调到 {soft}</button>}
      {supportsFocus&&<button type="button" className="secondary small"
        disabled={disabled||acneLocked||locks.includes(focus)||[...acneKeys,focus].every(k=>values[k]===soft)}
        title={acneLocked||locks.includes(focus)?'痘印参数已锁定':'只加强孤立的红印和深斑。保留痣请先用保护笔。'}
        onClick={()=>commit({[acneKeys[0]]:soft,[acneKeys[1]]:soft,[focus]:soft},'局部加强')}>局部加强</button>}
      {value('focus')>0&&<p>只加强孤立的红印和深斑。保留痣请先用保护笔。</p>}
      {list.some(c=>c.key===prefix+'feather')&&<>
        <button type="button" className="secondary small" disabled={disabled||locks.includes(prefix+'feather')} onClick={()=>commit({[prefix+'feather']:value('feather')?0:75},'保留点外沿过渡')}>
          {value('feather')?'恢复原保留范围':'柔化保留点外沿'}</button>
        <p>保留核心不变，向外减弱淡斑。当前过渡到 {Number((1+value('feather')*.012).toFixed(2))} 倍半径。</p>
      </>}
      {soft>=78&&<p className="pigment-warning">强档请放大检查斑缘。保留痣请用保护笔。</p>}</>}
  </div>;
}

export function ParameterPanel({controls, doc, previewValues, busy, compact, draft, commit, draftMany, commitMany, importLut, cancel, more, openFaceLight,visit}: {
  controls: Control[]; doc: PhotoDocument | null; previewValues?: Values; busy: boolean; compact?:boolean; visit?:ControlVisit;
  draft: (c: Control, v: number) => void; commit: (c: Control, v: number) => void; cancel: () => void; more: (c: Control) => void;
  draftMany: (patch:Values)=>void; commitMany:(patch:Values,label:string)=>void; importLut?:(space:string)=>void; openFaceLight?:()=>void;
}) {
  const [expanded, setExpanded] = useState<Record<string, boolean>>({});
  const [inputSpace,setInputSpace]=useState('srgb');
  const actions=useRef<RowActions>({draft,commit,cancel,more});
  useLayoutEffect(()=>{actions.current={draft,commit,cancel,more};},[draft,commit,cancel,more]);
  const [query, setQuery] = useState('');
  const [searching, setSearching] = useState(false);
  const [section,setSection]=useState('');
  const panel=useVisitPanel<HTMLDivElement>(visit);
  const groups = useMemo(()=>groupControls(controls,manualGroup),[controls]);
  const portrait=!!controls.length&&controls.every(c=>c.key.startsWith('portrait_p'));
  const sections=useMemo(()=>portrait?faceSections.filter(s=>controls.some(c=>s.suffix.test(c.key.replace(/^portrait_p\d+_/,'')))):[],[controls,portrait]);
  const activeSection=sections.find(s=>s.name===section);
  const panelValues=useMemo(()=>!portrait&&previewValues?{...doc?.parameters,...previewValues}:doc?.parameters||{},[doc?.parameters,previewValues,portrait]);
  const term = query.trim().toLowerCase();
  const search=useMemo(()=>parameterSearch(term),[term]);
  const visibleGroups=useMemo(()=>term||activeSection?groups.map(([group,items]):[string,Control[]]=>[
    group,items.filter(c=>term?search.matches(c,group):activeSection!.suffix.test(c.key.replace(/^portrait_p\d+_/,'')))
  ]):groups,[groups,term,search,activeSection]);
  const revealSection=useRef(false);
  function chooseSection(name:string){
    revealSection.current=true;
    setQuery('');
    setSection(name);
    setExpanded({});
  }
  useLayoutEffect(()=>{
    if(revealSection.current){
      revealSection.current=false;
      panel.current?.scrollIntoView({block:'start',inline:'nearest'});
    }
  });
  useLayoutEffect(()=>{
    const parent=panel.current?.closest('.inspector-scroll');
    if(term&&portrait&&parent&&panel.current&&panel.current.getBoundingClientRect().top<parent.getBoundingClientRect().top){
      panel.current.scrollIntoView({block:'start'});
    }
  },[term,portrait]);
  const faceResult=!!openFaceLight&&search.faceLight;
  const version=doc?doc.photoId+'@'+doc.revision:'';
  const rows=(items:Control[])=>items.map(c=><SliderRow key={c.key} control={c}
    value={previewValues?.[c.key] ?? doc?.parameters[c.key] ?? c.initial} committed={doc?.parameters[c.key] ?? c.initial}
    locked={doc?.locks.includes(c.key) || false} disabled={!doc || busy} version={version} actions={actions} languageKey={language()}/>);
  if(compact)return <div ref={panel} className="parameter-panel compact">{rows(controls)}</div>;
  return <div ref={panel} className="parameter-panel">
    {portrait?<div className="portrait-find">
      <div className="inline-search"><Icon name="search" size={14}/>
        <input placeholder="搜索人像参数，如瘦脸、去斑、口红" aria-label="搜索参数" value={query}
          onChange={e=>setQuery(e.target.value)}
          onKeyDown={e=>{if(e.key==='Escape'&&!e.nativeEvent.isComposing){e.stopPropagation();setQuery('');}}}/>
        {query&&<IconButton label="清空搜索" icon="close" onClick={()=>setQuery('')}/>}
      </div>
      <div className="face-sections" role="group" aria-label="按部位筛选">
        <button aria-pressed={!term&&!activeSection} onClick={()=>chooseSection('')}>全部</button>
        {sections.map(s=><button key={s.name} aria-pressed={!term&&activeSection===s} onClick={()=>chooseSection(s.name)}>{s.name}</button>)}
      </div>
      {/(头发|发缝|发色|发量|hair)/i.test(term)&&!controls.some(c=>c.key.endsWith('_hair_part'))&&
        <p className="local-hint">调整头发前，请在蒙版中选择头发并保存，再回到人像。</p>}
    </div>:<>
      <div className="section-heading controls-heading"><h2>{controls.length>0&&controls.every(c=>c.group==='人体美型'||c.group==='人像')?'手动微调':'手动调色'}</h2><IconButton label="搜索参数" icon="search" active={searching} onClick={() => {setSearching(v => !v); setQuery('');}}/></div>
      {searching && <div className="inline-search"><Icon name="search" size={14}/><input autoFocus placeholder="搜参数或问题，如“偏黄”" aria-label="搜索参数" value={query} onChange={e => setQuery(e.target.value)}/></div>}
    </>}
    {faceResult&&<button type="button" className="frame-open" disabled={!doc||busy} onClick={openFaceLight}>
      <Icon name="target" size={15}/>只提亮选中的人脸<Icon name="right" size={13}/></button>}
    {visibleGroups.map(([group, shown], index) => {
      if (!shown.length) return null;
      const target=shown.find(c=>c.key===visit?.key);
      const open = !!term || (expanded[group] ?? (!!activeSection||index === 0 || group==='色彩'||!!target));
      const changed = doc && shown.filter(c => (doc.parameters[c.key] ?? c.initial) !== c.initial).length;
      const advanced:AdvancedProps={list:shown,initialKey:target?.key,values:panelValues,locks:doc?.locks||[],disabled:!doc||busy,version,rows,draft:draftMany,commit:commitMany,cancel};
      return <section className="control-group" key={group}>
        <button className="group-head" onClick={() => setExpanded(s => ({...s, [group]: !open}))} aria-expanded={open}>
          <Icon name={groupIcon(group)} size={16}/><span>{groupName(group)}</span>
          {!!changed && <span className="change-count" title={changed + ' 项已调整'}>{changed}</span>}
          <Icon name="chevron" size={14} className={'group-chevron ' + (open ? '' : 'folded')}/>
        </button>
        {open && <div className="group-body">
          {(group==='单独调整画面左眼'||group==='单独调整画面右眼')&&!!(panelValues.frame_mirror||panelValues.frame_turn)&&
            <p className="local-hint">左右以旋转、镜像前的原图为准。</p>}
          {group==='分区淡斑'&&<PigmentLimits {...advanced} list={controls} values={previewValues?{...panelValues,...previewValues}:panelValues}/>}
          {importLut && shown.some(c=>c.key==='lut_strength')&&<div className="lut-input">
            <label>输入色域<select aria-label="LUT 输入色域" value={inputSpace} disabled={!doc||busy} onChange={e=>setInputSpace(e.target.value)}>
              <option value="srgb">sRGB</option><option value="linear-srgb">线性 sRGB</option><option value="display-p3">Display P3</option>
            </select></label>
            <small>仅用于下次导入。请核对表的输入定义，输出按 sRGB 处理。</small>
            <button className="secondary small lut-import" disabled={!doc||busy} onClick={()=>importLut(inputSpace)}><Icon name="import" size={13}/>导入 .cube LUT</button>
          </div>}
          {!term&&group==='RGB 曲线'?<CurveEditor {...advanced}/>:!term&&group==='HSL 八色'?<HslEditor {...advanced}/>:!term&&group==='色彩分级'?<GradingEditor {...advanced}/>:rows(shown)}</div>}
      </section>;
    })}
    {term && !faceResult && !visibleGroups.some(([,list])=>list.length) && <p className="muted empty-line">没有匹配的参数</p>}
  </div>;
}
