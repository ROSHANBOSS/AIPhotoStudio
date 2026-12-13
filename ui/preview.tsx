import React, {useEffect, useLayoutEffect, useRef, useState} from 'react';
import {Args, BrushStroke, Photo, Preview, Values, clamp, formatOf, invoke, messageOf} from './model';
import {Icon} from './icons';
import {CameraPoster,DetailLayer,ViewNavigator} from './detail-view';
import type {GradientPreview} from './gradient';
import type {RangePreview} from './range-mask';
import type {AreaDraft} from './area-tools';
import type {DraftView} from './editing-drafts';
import {localFrame} from './model';
import {displayedPreview} from './preview-source';

type Frame = {id: string; key: string; space: string; revision:number; sequence: number; value: Preview; waistFamily?:string};
type PreviewJob = {id: string; key: string; space: string; family: string; sequence: number; args: Args; method: string; interactive: boolean; canonical:boolean};
type Lane = {running:boolean; pending:PreviewJob|null; lastSent:number; timer?:number; document?:string; firstFamily?:string; firstReply?:number};

export function usePreview(photoId: string | null, revision: number, values?: Values, original = false, maxEdge = 1400, strokes?:BrushStroke[], gesture?:number, settling=false,maskSlot=0,frameView:'source'|'output'|'default'='default',layoutKey='',gradient?:GradientPreview|RangePreview,clipping=0,bypassMaskSlot?:number,areas?:AreaDraft,dragRgb=true) {
  const [frame, setFrame] = useState<Frame | null>(null);
  const [failure, setFailure] = useState<{key: string; text: string} | null>(null);
  const [attempt, setAttempt] = useState(0);
  const fallback=useRef('');
  const deliveryKey=JSON.stringify([photoId,revision,maxEdge]);
  const geometry=useRef({strokes, serial:0});
  if(geometry.current.strokes!==strokes)geometry.current={strokes,serial:geometry.current.serial+1};
  const space=frameView+'/'+layoutKey;
  // Hold the previous frame only for the same paths and revision. Include
  // every editable value in the key, even when the paths did not move.
  const waist=areas?.areaTool==='waist'&&!values&&gesture===undefined&&!strokes&&!gradient;
  const paths=waist?['waist',areas.areas.map(m=>[m.kind,m.points])]:areas;
  const family=JSON.stringify([photoId,revision,maxEdge,original,geometry.current.serial,strokes||gradient?maskSlot:null,attempt,gesture??null,settling,Object.keys(values||{}).sort(),space,gradient,clipping,bypassMaskSlot,paths,gesture!==undefined&&dragRgb]);
  const key=family+JSON.stringify(waist?areas.areas.map(({kind,points,...settings})=>settings):values || null);
  const desired=useRef({key,family});
  desired.current={key,family};
  const lanes=useRef<{drag:Lane; exact:Lane; nextDocument:Lane}>({
    drag:{running:false,pending:null,lastSent:-Infinity},exact:{running:false,pending:null,lastSent:-Infinity},
    nextDocument:{running:false,pending:null,lastSent:-Infinity}
  });
  const sequence=useRef(0);
  const dragQuality=useRef({average:32, gesture:undefined as number|undefined, edge:320, photo:''});
  const canonical=useRef<Frame|null>(null);
  const mounted = useRef(true);
  useEffect(() => {
    mounted.current=true;
    return () => {
      mounted.current=false;
      for(const lane of Object.values(lanes.current)){lane.pending=null;window.clearTimeout(lane.timer);}
    };
  }, []);
  useEffect(() => {
    if(!photoId||settling)return;
    const interactive=gesture!==undefined;
    // A drag samples the same native recipe at a smaller edge. Fit, zoom, proposals,
    // restored history and the settled photo always use the requested full-size path.
    const quality=dragQuality.current;
    if(quality.photo!==photoId){quality.photo=photoId;quality.average=32;quality.gesture=undefined;quality.edge=320;}
    if(interactive&&quality.gesture!==gesture){
      quality.gesture=gesture;
      if(quality.average>68)quality.edge=quality.edge===320?256:192;
      else if(quality.average<25)quality.edge=quality.edge===192?256:320;
    }
    const edge=interactive?Math.min(maxEdge,quality.edge):maxEdge;
    const args:Args={id:photoId,revision,maxEdge:edge};
    if(!original&&clipping)args.clipping=clipping;
    if(bypassMaskSlot!==undefined)args.bypassMaskSlot=bypassMaskSlot;
    if(frameView!=='default')args.frameView=frameView;
    if(interactive){args.profile='interactive';args.lumaOnly=!dragRgb;}
    if(areas)Object.assign(args,areas);
    else if(strokes!==undefined||gradient){
      if(strokes!==undefined)args.strokes=strokes;
      if(gradient)args['range' in gradient?'rangeMask':'gradient']=gradient;
      args.maskSlot=maskSlot;
    }else args.original=original;
    if (values && Object.keys(values).length) args.values = values;
    const job:PreviewJob={id:photoId,key,space,family,args,sequence:++sequence.current,method:strokes!==undefined||gradient||areas?'localPreview':'preview',
      interactive,canonical:!interactive&&!values&&strokes===undefined&&!gradient&&!areas&&bypassMaskSlot===undefined};
    if(job.canonical&&!original&&!clipping&&edge>=960&&edge<=2048&&fallback.current!==deliveryKey)args.localImage=true;
    const {drag,exact,nextDocument}=lanes.current;
    const documentKey=photoId+'@'+revision;
    // Keep edits within the same revision coalesced. A new selection or undo can
    // start its exact frame while an obsolete reply is still in transit.
    let lane=interactive?drag:exact;
    if(!interactive){
      if(nextDocument.running&&nextDocument.document===documentKey)lane=nextDocument;
      else if(exact.running&&exact.document!==documentKey&&!nextDocument.running)lane=nextDocument;
      exact.pending=null;nextDocument.pending=null;
    }
    // Each lane owns one native request and only the latest pending input. Separating
    // the two lets a final render start as soon as the committed revision arrives.
    function pump(){
      if(lane.running||!mounted.current||!lane.pending)return;
      if(lane.pending.key!==desired.current.key){lane.pending=null;return;}
      // Let a newly decoded first preview reach the compositor. Only the
      // second request in this gesture waits. Exact commits have their own lane.
      const firstDeadline=lane.firstFamily===lane.pending.family?(lane.firstReply??-Infinity)+24:-Infinity;
      const delay=lane.pending.interactive?Math.max(lane.lastSent+16,firstDeadline)-performance.now():0;
      if(delay>0){
        if(lane.timer===undefined)lane.timer=window.setTimeout(()=>{lane.timer=undefined;pump();},delay);
        return;
      }
      const next=lane.pending;
      const startsDrag=next.interactive&&lane.firstFamily!==next.family;
      lane.pending=null; lane.running=true; lane.lastSent=performance.now();
      lane.document=next.id+'@'+next.args.revision;
      void invoke<Preview>(next.method,next.args).then(result=>{
        // First use includes decoder and portrait-kernel startup. Downscaling
        // from that one measurement evicts the warm surface and forces a second
        // cold decode at a different edge. Adapt only from sustained input.
        if(next.interactive&&!startsDrag&&dragQuality.current.photo===next.id&&desired.current.family===next.family){
          const elapsed=performance.now()-lane.lastSent;
          dragQuality.current.average=.7*dragQuality.current.average+.3*elapsed;
          if(elapsed>85 && next.args.maxEdge===dragQuality.current.edge){
            dragQuality.current.edge=elapsed>150?192:Math.max(192,dragQuality.current.edge-64);
            if(lane.pending)(lane.pending as PreviewJob).args.maxEdge=dragQuality.current.edge;
          }
        }
        const local=next.args.localImage&&localFrame(result?.image);
        if(typeof result?.image!=='string'||(!local&&!/^data:image\/(?:jpeg|jpg|png|webp);base64,/i.test(result.image)))throw Error('未能读取这张照片的预览。');
        const waistFamily=next.args.areaTool==='waist'?next.family:undefined;
        if(!mounted.current || (desired.current.key!==next.key && !((next.interactive||waistFamily)&&desired.current.family===next.family)))return;
        if(startsDrag){lane.firstFamily=next.family;lane.firstReply=performance.now();}
        const delivered={id:next.id,key:next.key,space:next.space,revision:Number(next.args.revision),sequence:next.sequence,value:result,waistFamily};
        if(next.canonical&&(!canonical.current||canonical.current.sequence<next.sequence))canonical.current=delivered;
        setFrame(previous=>!previous||previous.sequence<delivered.sequence?delivered:previous);
        setFailure(null);
      }).catch(error=>{
        if(mounted.current&&desired.current.key===next.key)setFailure({key:next.key,text:messageOf(error)});
      }).finally(()=>{
        lane.running=false;
        if(!next.interactive&&!lane.pending){
          const other=lane===exact?nextDocument:exact;
          if(other.pending&&other.pending.key===desired.current.key&&other.document!==other.pending.id+'@'+other.pending.args.revision){
            lane.pending=other.pending;other.pending=null;
          }
        }
        pump();
      });
    }
    const submit=()=>{lane.pending=job;pump();};
    // Deferred previews for full-resolution proposal/brush edits coalesce separately.
    if(!interactive&&!waist&&(values||strokes||gradient||areas)){
      const timer=window.setTimeout(submit,45); return ()=>window.clearTimeout(timer);
    }
    submit();
  }, [key]);
  const saved=canonical.current;
  const displayed=frame?.id===photoId&&frame?.space===space&&(!areas||frame.key===key||waist&&frame.waistFamily===family) ? frame : null;
  const current=!settling&&!values&&strokes===undefined&&!gradient&&!areas&&saved?.key===key?saved:displayed;
  return {
    portraitFrame:saved?.id===photoId&&saved?.space===space&&saved?.revision===revision?saved.value:undefined,
    image: current?.value || null, clipping, bypassMaskSlot, sameRevision:current?.revision===revision,
    // A committed native tile carries its own revision. Request it alongside the overview when a canvas is visible.
    revision,detailReady:!!current&&!settling&&!values&&strokes===undefined&&!gradient&&!areas&&gesture===undefined&&failure?.key!==key,
    ready: !!photoId && !settling && gesture===undefined && current?.key === key,
    error: failure?.key === key ? failure.text : null,
    retry: () => setAttempt(v => v + 1),
    fallback: () => {
      if(fallback.current===deliveryKey)return;
      fallback.current=deliveryKey;
      setAttempt(v=>v+1);
    },
  };
}

const thumbs = new Map<string, string>();
const thumbRequests = new Map<string, Promise<string>>();
const thumbQueue: (() => void)[] = [];
let thumbActive = 0;
function thumbnail(photo: Photo): Promise<string> {
  const key = photo.id + '@' + photo.path + '@' + (photo.selectedRawFrame??0)+'@'+(photo.hasEdits===undefined?'legacy':photo.revision);
  const saved = thumbs.get(key);
  if (saved) return Promise.resolve(saved);
  const pending = thumbRequests.get(key);
  if (pending) return pending;
  let run: () => void;
  const request = new Promise<string>((resolve, reject) => {
    run = () => {
      thumbActive++;
      invoke<Preview>(photo.hasEdits===undefined?'preview':'libraryThumbnail', {id: photo.id, revision: photo.revision ?? 0, original: true, maxEdge: 144})
        .then(result => {
          if (!result?.image?.startsWith('data:image/')) throw new Error('无缩略图');
          if (thumbs.size >= 180) thumbs.delete(thumbs.keys().next().value!);
          thumbs.set(key, result.image);
          resolve(result.image);
        }).catch(reject).finally(() => {
          thumbRequests.delete(key);
          thumbActive--;
          thumbQueue.shift()?.();
        });
    };
  });
  thumbRequests.set(key, request);
  if (thumbActive < 2) run!();
  else thumbQueue.push(run!);
  return request;
}
export function Thumb({photo, editing=false}: {photo: Photo; editing?: boolean}) {
  const holder = useRef<HTMLSpanElement>(null);
  const [frame,setFrame]=useState<{key:string;url:string}|null>(null);
  const source=JSON.stringify([photo.id,photo.path,photo.selectedRawFrame]);
  const key=JSON.stringify([source,photo.revision]);
  const url=frame?.key===key?frame.url:'';
  const previousSource=useRef('');
  useEffect(() => {
    let live = true;
    const updating=previousSource.current===source;
    previousSource.current=source;
    let timer:number|undefined;
    const load = () => { thumbnail(photo).then(url => { if (live) setFrame({key,url}); }).catch(() => {}); };
    // Prioritize the edited canvas over its filmstrip thumbnail. Never display a
    // thumbnail from an earlier revision (which may predate a privacy mask).
    const visible=()=>{if(editing&&updating)timer=window.setTimeout(load,240);else load();};
    let observer: IntersectionObserver | undefined;
    if (holder.current && 'IntersectionObserver' in window) {
      observer = new IntersectionObserver(entries => {
        if (entries.some(entry => entry.isIntersecting)) { observer?.disconnect(); visible(); }
      }, {rootMargin: '90px'});
      observer.observe(holder.current);
    } else visible();
    return () => { live = false; observer?.disconnect();window.clearTimeout(timer); };
  }, [photo.id, photo.path,photo.selectedRawFrame,photo.revision,editing]);
  return <span className="thumb" ref={holder}>
    {url ? <img alt="" src={url} draggable={false}/> : <span className="thumb-placeholder"><Icon name="photo"/><small>{formatOf(photo)}</small></span>}
  </span>;
}

export type ViewCommand = {action: 'fit' | 'actual' | 'compareDetail' | 'in' | 'out'|'resume'|'face'; serial: number;view?:DraftView;id?:string;box?:{x:number;y:number;w:number;h:number}};
type Point = {x: number; y: number};
type CanvasProps = {
  photo: Photo; edited: ReturnType<typeof usePreview>; original: ReturnType<typeof usePreview>;
  compare: boolean; peek: boolean; command: ViewCommand; onZoom: (percent: number) => void;
  transient: string; picker?: (x: number, y: number) => void; pickerOverlay?:React.ReactNode; pickerImage?:Preview|null;
  overlay?:React.ReactNode; neutral?:boolean;detailSourceView?:boolean;detailEnabled?:boolean;cameraPoster?:boolean;
  draftKey?:string;recordView?:(key:string,view:DraftView)=>void;
};
export function PhotoCanvas({photo, edited, original, compare, peek, command, onZoom, transient, picker, pickerOverlay,pickerImage,overlay,neutral=false,detailSourceView=false,detailEnabled=false,cameraPoster=false,draftKey,recordView}: CanvasProps) {
  const stage = useRef<HTMLDivElement>(null);
  const canvas = useRef<HTMLDivElement>(null);
  const mainPhoto = useRef<HTMLImageElement>(null);
  const drag = useRef<{origin: Point; initial: Point; pointer: number} | null>(null);
  const wipe = useRef(false);
  const [size, setSize] = useState({w: 0, h: 0});
  const [factor, setFactor] = useState(1);
  const [pan, setPan] = useState({x: 0, y: 0});
  const [split, setSplit] = useState(50);
  const [dragging, setDragging] = useState(false);
  const [detailPhase,setDetailPhase]=useState<'loading'|'ready'|'error'>('loading');
  const width = Math.max(1, photo.width || edited.image?.width || 1);
  const height = Math.max(1, photo.height || edited.image?.height || 1);
  const margin = size.w < 550 ? 34 : 62;
  const fit = Math.min(Math.max(1, size.w - margin) / width, Math.max(1, size.h - 46) / height, 1);
  const scale = fit * factor;
  const density=window.devicePixelRatio||1;
  const imageW = width * scale, imageH = height * scale;
  const restored=useRef(-1);
  useLayoutEffect(() => {
    if (!stage.current) return;
    const update = () => { const r = stage.current!.getBoundingClientRect(); setSize({w: r.width, h: r.height}); };
    const observer = new ResizeObserver(update);
    observer.observe(stage.current); update();
    return () => observer.disconnect();
  }, []);
  useEffect(() => { if(size.w>0 && size.h>0)onZoom(Math.round(scale*density*100)); }, [scale,density,onZoom,size.w,size.h]);
  const boundedPan = (point: Point, zoom: number): Point => ({
    x: clamp(point.x, -Math.max(0, (width * fit * zoom - size.w + 100) / 2), Math.max(0, (width * fit * zoom - size.w + 100) / 2)),
    y: clamp(point.y, -Math.max(0, (height * fit * zoom - size.h + 100) / 2), Math.max(0, (height * fit * zoom - size.h + 100) / 2)),
  });
  const zoom = (target: number, anchor = {x: 0, y: 0}) => {
    const next = clamp(target, Math.min(1, .05 / fit), Math.max(1, 8 / fit));
    const ratio = next / factor;
    setFactor(next);
    setPan(boundedPan({x: anchor.x - (anchor.x - pan.x) * ratio, y: anchor.y - (anchor.y - pan.y) * ratio}, next));
  };
  useEffect(() => {
    if(command.action==='resume'||command.action==='face')return;
    if (command.action === 'fit') { setPan({x: 0, y: 0}); setFactor(1); }
    else if (command.action === 'actual'||command.action==='compareDetail'){
      zoom(1 / (fit*density));if(command.action==='compareDetail')setSplit(50);
    }
    else zoom(factor * (command.action === 'in' ? 1.25 : .8));
  }, [command.serial]);
  useLayoutEffect(()=>{
    const box=command.box;
    if(command.action!=='face'||!box||command.id!==photo.id||restored.current===command.serial||!size.w||!size.h)return;
    restored.current=command.serial;
    const desiredScale=Math.min(.80*size.w/(width*box.w),.74*size.h/(height*box.h));
    const next=clamp(desiredScale/fit,1,Math.max(1,4/fit));
    setPan(boundedPan({x:(.5-box.x-box.w/2)*width*fit*next,y:(.5-box.y-box.h/2)*height*fit*next},next));
    setFactor(next);
    setSplit(50);
  },[command.serial,size.w,size.h,width,height,photo.id]);
  useLayoutEffect(()=>{
    const v=command.view;
    if(command.action!=='resume'||restored.current===command.serial||!v||photo.id!==command.id||!size.w||!size.h)return;
    if(width!==v.width||height!==v.height||detailSourceView!==v.source)return;
    restored.current=command.serial;
    const next=v.fit?1:clamp(v.zoom/(density*fit),.05/fit,8/fit);
    setFactor(next);setPan(boundedPan({x:(.5-v.x)*width*fit*next,y:(.5-v.y)*height*fit*next},next));
  },[command.serial,size.w,size.h,width,height,detailSourceView]);
  useEffect(()=>{
    if(draftKey&&size.w&&size.h)recordView?.(draftKey,{x:clamp(.5-pan.x/imageW,0,1),y:clamp(.5-pan.y/imageH,0,1),
      zoom:scale*density,fit:factor===1,width,height,source:detailSourceView});
  },[draftKey,pan.x,pan.y,scale,density,width,height,detailSourceView,size.w,size.h]);
  useEffect(() => {
    const el = stage.current;
    if (!el) return;
    const wheel = (ev: WheelEvent) => {
      if((ev.target as Element)?.closest('.viewport-navigator'))return;
      ev.preventDefault();
      const r = el.getBoundingClientRect();
      zoom(factor * Math.exp(-clamp(ev.deltaY, -200, 200) * .002), {x: ev.clientX - r.left - r.width / 2, y: ev.clientY - r.top - r.height / 2});
    };
    el.addEventListener('wheel', wheel, {passive: false});
    return () => el.removeEventListener('wheel', wheel);
  }, [factor, pan, fit, size]);
  const visibleLeft=Math.max(0,(imageW-size.w)/2-pan.x);
  const visibleRight=Math.min(imageW,(imageW+size.w)/2-pan.x);
  const visibleSpan=Math.max(1,visibleRight-visibleLeft);
  const imageSplit=100*(visibleLeft+visibleSpan*split/100)/imageW;
  const gripY=clamp(imageH/2-pan.y,Math.min(16,imageH/2),Math.max(imageH-16,imageH/2));
  const changeSplit = (clientX: number) => {
    const r = canvas.current?.getBoundingClientRect();
    if (r) setSplit(clamp((clientX-r.left-visibleLeft)*100/visibleSpan,0,100));
  };
  const source = pickerImage!==undefined?pickerImage:neutral ? (original.ready?original.image:null) : peek && original.ready ? original.image : edited.image;
  useLayoutEffect(()=>{
    const node=mainPhoto.current;
    if(!node||!source)return;
    displayedPreview.set(source,node);
    return ()=>{if(displayedPreview.get(source)===node)displayedPreview.delete(source);};
  },[source]);
  const activeFrame=neutral?original:edited;
  const detail=detailEnabled&&pickerImage===undefined&&scale*density>=.995&&!!source&&(width>source.width||height>source.height)&&size.w>0&&size.h>0;
  const detailProps={id:photo.id,revision:edited.revision,width,height,scale,pan,stage:size,sourceView:detailSourceView};
  return <div className={'photo-stage' + (dragging ? ' dragging' : '') + (picker ? ' picking' : '')} ref={stage}
    onPointerDown={e => {
      if (e.button !== 0 || !source || picker) return;
      e.currentTarget.setPointerCapture(e.pointerId);
      drag.current = {origin: {x: e.clientX, y: e.clientY}, initial: pan, pointer: e.pointerId}; setDragging(true);
    }}
    onPointerMove={e => {
      const start = drag.current;
      if (start && start.pointer === e.pointerId) setPan(boundedPan({x: start.initial.x + e.clientX - start.origin.x, y: start.initial.y + e.clientY - start.origin.y}, factor));
    }}
    onPointerUp={() => { drag.current = null; setDragging(false); }}
    onPointerCancel={() => { drag.current = null; setDragging(false); }}
    onDoubleClick={e => { if (picker||(e.target as Element).closest('button')) return;
      const r=e.currentTarget.getBoundingClientRect();
      if (Math.abs(factor - 1) < .001) zoom(1 / (fit*density),{x:e.clientX-r.left-r.width/2,y:e.clientY-r.top-r.height/2}); else {setFactor(1); setPan({x: 0, y: 0});} }}>
    {source && <div ref={canvas} className="image-plane" style={{width: imageW, height: imageH, left: 'calc(50% + ' + pan.x + 'px)', top: 'calc(50% + ' + pan.y + 'px)'}}
      onClick={e => { if (!picker) return; const r = e.currentTarget.getBoundingClientRect(); picker(clamp((e.clientX-r.left)/r.width,0,1), clamp((e.clientY-r.top)/r.height,0,1)); }}>
      <img ref={mainPhoto} crossOrigin="anonymous" className="main-image" onError={e=>{
        const url=e.currentTarget.getAttribute('src');
        if(url===edited.image?.image&&(url?.startsWith('blob:')||url?.startsWith('https://preview.aiphoto.invalid/_overview/')))edited.fallback();
      }} src={source.image} alt={photo.name} draggable={false}/>
      {detail&&(neutral||peek?original.detailReady:edited.detailReady)&&<DetailLayer {...detailProps} original={neutral||peek} clipping={neutral||peek?0:edited.clipping} bypassMaskSlot={neutral||peek?undefined:edited.bypassMaskSlot} onPhase={setDetailPhase}/>}
      {!compare&&!peek&&!picker&&overlay}
      {!compare&&!peek&&picker&&pickerOverlay}
      {compare && !peek && original.sameRevision && original.image && <>
        <img className="before-image" src={original.image.image} alt="原片" draggable={false} style={{clipPath: 'inset(0 ' + (100-imageSplit) + '% 0 0)'}}/>
        {detail&&original.detailReady&&<DetailLayer {...detailProps} original clip={imageSplit}/>}
        <span className="compare-tag before-tag">原片</span><span className="compare-tag after-tag">调整后</span>
        <div className="wipe-line" style={{left: imageSplit + '%'}}><button type="button" className="wipe-grip" style={{top:gripY}} aria-label="移动前后对比分界线" title="拖动或用左右方向键移动"
          role="slider" aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(split)}
          onPointerDown={e => { e.stopPropagation(); e.currentTarget.setPointerCapture(e.pointerId); wipe.current = true; }}
          onPointerMove={e => { if (wipe.current) {e.stopPropagation(); changeSplit(e.clientX);} }}
          onPointerUp={e => { e.stopPropagation(); wipe.current = false; }} onPointerCancel={() => {wipe.current=false;}}
          onKeyDown={e => { if (['ArrowLeft','ArrowRight','Home','End'].includes(e.key)) {e.preventDefault(); e.stopPropagation(); setSplit(s => e.key === 'Home' ? 0 : e.key === 'End' ? 100 : clamp(s + (e.key === 'ArrowLeft' ? -2 : 2), 0, 100));} }}>
          <Icon name="left" size={11}/><Icon name="right" size={11}/></button></div>
      </>}
    </div>}
    {source&&size.w>0&&size.h>0&&(imageW>size.w+1||imageH>size.h+1)&&<ViewNavigator main={mainPhoto} image={source.image} width={imageW} height={imageH} stage={size} pan={pan}
      move={(x,y)=>setPan(boundedPan({x:(.5-x)*imageW,y:(.5-y)*imageH},factor))}/>}
    {detail&&source&&<span className="detail-note">{!(neutral||peek?original.detailReady:edited.detailReady)?'快速预览':detailPhase==='ready'?'原像素细节':detailPhase==='error'?'原像素读取失败':'正在加载原像素细节…'}</span>}
    {(!source || activeFrame.error) && (cameraPoster&&!activeFrame.error&&!neutral&&!peek&&/\.(nef|nrw|cr2|cr3|crw|arw|sr2|srf|raf|rw2|orf|dng)$/i.test(photo.name)?
      <CameraPoster id={photo.id} revision={edited.revision}/>:
      <div className="canvas-message" role="status">{activeFrame.error || (neutral?'正在读取取样用原片…':'正在读取照片…')}{activeFrame.error && <button className="text-button" onClick={activeFrame.retry}>重新读取</button>}</div>)}
    {(compare || peek) && original.error && <div className="canvas-message">{original.error}<button className="text-button" onClick={original.retry}>重读原片</button></div>}
    {(transient || peek || (compare && !original.ready && !original.error)) && <span className="state-pill">{peek ? (original.ready ? '原片' : '正在读取原片…') : transient || '正在读取原片…'}</span>}
  </div>;
}
