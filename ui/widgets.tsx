import React, {useEffect, useId, useLayoutEffect, useMemo, useRef, useState} from 'react';
import {Control, PhotoDocument, Preview, Values, displayValue, groupControls, groupName, manualGroup, quantize} from './model';
import {ControlVisit,useVisitPanel} from './adjusted';
import {Icon, IconName} from './icons';
import {AdvancedProps, CurveEditor, GradingEditor, HslEditor} from './advanced';
import {parameterSearch} from './parameter-search';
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
  if(control.key.endsWith('_backgroundOutput'))return <div className="slider-row" data-parameter={control.key}>
    <div className="slider-caption"><label htmlFor={id}>背景替换</label><button className="param-more" type="button" onClick={more}
      disabled={disabled} aria-label="背景替换选项"><Icon name={locked?'lock':'dots'} size={13}/></button></div>
    <select id={id} value={Math.min(value,2)} disabled={disabled||locked} onChange={e=>finish(Number(e.target.value)===2?0xffffff+2:Number(e.target.value))}>
      <option value={0}>保留原图</option><option value={1}>透明背景</option><option value={2}>纯色背景</option></select>
    {value>=2&&<input type="color" aria-label="替换背景颜色" disabled={disabled||locked} value={'#'+(value-2).toString(16).padStart(6,'0')}
      onChange={e=>finish(parseInt(e.target.value.slice(1),16)+2)}/>}
  </div>;
  return <div className={'slider-row' + (locked ? ' locked' : '') + (committed !== control.initial ? ' modified' : '')} data-parameter={control.key}>
    <div className="slider-caption"><label htmlFor={id}>{control.label}</label>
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
    <input id={id} aria-label={control.label} type="range" min={control.min} max={control.max} step={control.step} value={value}
      disabled={disabled || locked} style={{'--pos': ratio + '%','--low': Math.min(ratio, middle) + '%','--high': Math.max(ratio, middle) + '%','--mid': middle + '%'} as React.CSSProperties}
      onPointerDown={beginPointer}
      onChange={e => {if(active.current!==null && active.current!==version)return; active.current=version; draft(Number(e.target.value));}}
      onKeyUp={e => { if (['ArrowLeft','ArrowRight','ArrowDown','ArrowUp','Home','End','PageDown','PageUp'].includes(e.key)) commitRange(e.currentTarget.value); }}
      onBlur={e => {if(pointer.current===null)commitRange(e.currentTarget.value);}}/>
  </div>;
});
export function ParameterPanel({controls, doc, previewValues, busy, compact, draft, commit, draftMany, commitMany, importLut, cancel, more, openFaceLight,visit}: {
  controls: Control[]; doc: PhotoDocument | null; previewValues?: Values; busy: boolean; compact?:boolean; visit?:ControlVisit;
  draft: (c: Control, v: number) => void; commit: (c: Control, v: number) => void; cancel: () => void; more: (c: Control) => void;
  draftMany: (patch:Values)=>void; commitMany:(patch:Values,label:string)=>void; importLut?:()=>void; openFaceLight?:()=>void;
}) {
  const [expanded, setExpanded] = useState<Record<string, boolean>>({});
  const actions=useRef<RowActions>({draft,commit,cancel,more});
  useLayoutEffect(()=>{actions.current={draft,commit,cancel,more};},[draft,commit,cancel,more]);
  const [query, setQuery] = useState('');
  const [searching, setSearching] = useState(false);
  const panel=useVisitPanel<HTMLDivElement>(visit);
  const groups = useMemo(()=>groupControls(controls,manualGroup),[controls]);
  const panelValues=useMemo(()=>previewValues?{...doc?.parameters,...previewValues}:doc?.parameters||{},[doc?.parameters,previewValues]);
  const term = query.trim().toLowerCase();
  const search=parameterSearch(term);
  const visibleGroups=term?groups.map(([group,items]):[string,Control[]]=>[group,items.filter(c=>search.matches(c,group))]):groups;
  const faceResult=!!openFaceLight&&search.faceLight;
  const version=doc?doc.photoId+'@'+doc.revision:'';
  const rows=(items:Control[])=>items.map(c=><SliderRow key={c.key} control={c}
    value={previewValues?.[c.key] ?? doc?.parameters[c.key] ?? c.initial} committed={doc?.parameters[c.key] ?? c.initial}
    locked={doc?.locks.includes(c.key) || false} disabled={!doc || busy} version={version} actions={actions} languageKey={language()}/>);
  if(compact)return <div ref={panel} className="parameter-panel compact">{rows(controls)}</div>;
  return <div ref={panel} className="parameter-panel">
    <div className="section-heading controls-heading"><h2>{controls.length>0&&controls.every(c=>c.group==='人体美型')?'手动微调':'手动调色'}</h2><IconButton label="搜索参数" icon="search" active={searching} onClick={() => {setSearching(v => !v); setQuery('');}}/></div>
    {searching && <div className="inline-search"><Icon name="search" size={14}/><input autoFocus placeholder="搜参数或问题，如“偏黄”" aria-label="搜索参数" value={query} onChange={e => setQuery(e.target.value)}/></div>}
    {faceResult&&<button type="button" className="frame-open" disabled={!doc||busy} onClick={openFaceLight}>
      <Icon name="target" size={15}/>只提亮选中的人脸<Icon name="right" size={13}/></button>}
    {visibleGroups.map(([group, shown], index) => {
      if (!shown.length) return null;
      const target=shown.find(c=>c.key===visit?.key);
      const open = !!term || (expanded[group] ?? (index === 0 || group==='色彩'||!!target));
      const changed = doc && shown.filter(c => (doc.parameters[c.key] ?? c.initial) !== c.initial).length;
      const advanced:AdvancedProps={list:shown,initialKey:target?.key,values:panelValues,locks:doc?.locks||[],disabled:!doc||busy,version,rows,draft:draftMany,commit:commitMany,cancel};
      return <section className="control-group" key={group}>
        <button className="group-head" onClick={() => setExpanded(s => ({...s, [group]: !open}))} aria-expanded={open}>
          <Icon name={groupIcon(group)} size={16}/><span>{groupName(group)}</span>
          {!!changed && <span className="change-count" title={changed + ' 项已调整'}>{changed}</span>}
          <Icon name="chevron" size={14} className={'group-chevron ' + (open ? '' : 'folded')}/>
        </button>
        {open && <div className="group-body">
          {importLut && shown.some(c=>c.key==='lut_strength')&&<button className="secondary small lut-import" disabled={!doc||busy} onClick={importLut}><Icon name="import" size={13}/>导入 .cube LUT</button>}
          {!term&&group==='RGB 曲线'?<CurveEditor {...advanced}/>:!term&&group==='HSL 八色'?<HslEditor {...advanced}/>:!term&&group==='色彩分级'?<GradingEditor {...advanced}/>:rows(shown)}</div>}
      </section>;
    })}
    {term && !faceResult && !visibleGroups.some(([,list])=>list.length) && <p className="muted empty-line">没有匹配的参数</p>}
  </div>;
}
