import {Photo,folderOf,invoke} from './model';
import {matchingComposition} from './set-review-composition';

export type Mark='none'|'keep'|'reject';
export type Verdict='auto'|'flag'|'clear';
export type EyeManual=Verdict|'unknown';
export type EyeState='unknown'|'suspect'|'clear';
export type ReviewFace={key:string;centers:[number,number,number,number];eyes:EyeState[];closerEye:number;minEyePixels:number;colorCover?:boolean;manual?:EyeManual};
export type Quality={blur:'unknown'|'face'|'image'|'clear';softFaces:number[];over:boolean;under:boolean};
export type Evidence={version?:number;source:string;frame:number;signature:string;composition?:string;blur:Quality['blur'];
  faces?:ReviewFace[]|null;quality?:Quality[]|null;brightFraction?:number;darkFraction?:number;medianLuma?:number;
  eyes:'unknown'|'suspect'|'clear';detection:string;faceCount:number;softFaces:number[];narrowEyes:number[];uncertainEyes?:number[]};
export type GridExposure={frame:number;over:boolean;under:boolean};
export type ReviewRow={id:string;burst?:string|null;mark:Mark;blur:Verdict;eyes:Verdict;evidence?:Evidence|null;exposure?:GridExposure|null};
export type ReviewRows=Record<string,ReviewRow>;
export const emptyRow=(id:string):ReviewRow=>({id,mark:'none',blur:'auto',eyes:'auto'});
export const markLabels:Record<Mark,string>={none:'未标记',keep:'保留',reject:'淘汰'};
export const keyMarks:Readonly<Record<string,Mark>>={p:'keep',x:'reject',u:'none'};
export const markEvent='aiphoto-review-mark';
export const exposureEvent='aiphoto-review-exposure';

// Slots refer only to one native fitting session. A 10,000-photo selection occupies 1,250 bytes.
export function packSelection(slots:number[]){
  let last=-1;for(const slot of slots)last=Math.max(last,slot);
  const bytes=new Uint8Array(Math.ceil((last+1)/8));
  for(const slot of slots)bytes[slot>>3]|=1<<(slot%8);
  return btoa(Array.from(bytes,n=>String.fromCharCode(n)).join(''));
}

export async function writeReview(id:string,field:'mark'|'blur'|'eyes',value:Mark|Verdict){
  await invoke('setReviewField',{id,field,value});
  if(field==='mark')window.dispatchEvent(new CustomEvent(markEvent,{detail:{id,mark:value}}));
}
export function evidenceFor(photo:Photo,row?:ReviewRow){
  return row?.evidence?.frame===Number(photo.selectedRawFrame||0)?row.evidence:null;
}
export function qualityFor(e:Evidence|null|undefined,level:number):Quality|undefined{
  return e?.quality?.[level]||(e&&level===1?{blur:e.blur,softFaces:e.softFaces,over:false,under:false}:undefined);
}
export function faceState(face:ReviewFace,level:number):EyeState{
  return !face.manual||face.manual==='auto'?face.eyes[level]:face.manual==='flag'?'suspect':face.manual;
}
export function eyesFor(e:Evidence|null|undefined,level:number):{state:EyeState;suspect:number[];unknown:number[]}{
  if(!e?.faces){
    return e&&level===1?{state:e.eyes,suspect:e.narrowEyes||[],unknown:e.uncertainEyes||[]}:{state:'unknown',suspect:[],unknown:[]};
  }
  const suspect:number[]=[],unknown:number[]=[];
  e.faces.forEach((face,i)=>{
    const state=faceState(face,level);
    if(state==='suspect')suspect.push(i+1);
    if(state==='unknown')unknown.push(i+1);
  });
  return {state:suspect.length?'suspect':!e.faces.length||unknown.length?'unknown':'clear',suspect,unknown};
}
export function reviewMatches(scope:string,photo:Photo,row:ReviewRow|undefined,level:number){
  const e=evidenceFor(photo,row);
  const quality=qualityFor(e,level);
  if(scope==='over'||scope==='under')return !!quality?.[scope];
  const eyes=eyesFor(e,level);
  const flaggedEyes=row?.eyes==='flag'||row?.eyes!=='clear'&&eyes.state==='suspect';
  if(scope==='eyes')return flaggedEyes;
  if(scope==='unknownEyes')return !!e&&row?.eyes!=='flag'&&row?.eyes!=='clear'&&eyes.unknown.length>0;
  return !!(flaggedEyes||row?.blur==='flag'||row?.blur!=='clear'&&(quality?.blur==='face'||quality?.blur==='image')||quality?.over||quality?.under);
}
export type SessionBoundaries=ReadonlyMap<string,'split'|'join'>;
export type CaptureSession={id:string;label:string;photos:Photo[];timed:boolean};
export function captureSessions(photos:Photo[],minutes=30,boundaries?:SessionBoundaries):CaptureSession[]{
  const folders=new Map<string,{photo:Photo;time?:number}[]>(),sessions:CaptureSession[]=[];
  for(const photo of photos){
    const key=folderOf(photo.path).toLowerCase();
    if(!folders.has(key))folders.set(key,[]);
    folders.get(key)!.push({photo,time:captureTime(photo)});
  }
  for(const group of folders.values()){
    group.sort((a,b)=>(a.time??Infinity)-(b.time??Infinity));
    let part:CaptureSession|undefined,end:number|undefined;
    for(const {photo,time} of group){
      const boundary=boundaries?.get(photo.id);
      if(!part||(time===undefined)!==(end===undefined)||boundary==='split'||
          (boundary!=='join'&&time!==undefined&&end!==undefined&&time-end>=minutes*60*1000)){
        const label=(time===undefined?'无时间 · 按目录':String(photo.dateTaken).slice(0,16))+' · '+folderOf(photo.path);
        part={id:photo.id,label,photos:[],timed:time!==undefined};
        sessions.push(part);
      }
      part.photos.push(photo);end=time;
    }
  }
  return sessions;
}

// A shortlist for inspection only. Never mark, reject or edit photos here.
export function sessionPicks(parts:CaptureSession[],rows:ReviewRows,level:number){
  return parts.flatMap(part=>{
    const eligible=part.photos.filter(p=>{
      const row=rows[p.id];
      if(row?.mark==='reject')return false;
      if(row?.mark==='keep')return true;
      const e=evidenceFor(p,row);
      return !!e&&e.detection!=='pending'&&e.detection!=='unavailable'&&!!qualityFor(e,level)&&!reviewMatches('flagged',p,row,level)&&
        (row?.blur==='clear'||qualityFor(e,level)?.blur==='clear')&&
        (!e.faceCount||row?.eyes==='clear'||eyesFor(e,level).state==='clear');
    });
    return eligible.sort((a,b)=>Number(rows[b.id]?.mark==='keep')-Number(rows[a.id]?.mark==='keep')||
      (rows[b.id]?.evidence?.faceCount||0)-(rows[a.id]?.evidence?.faceCount||0)).slice(0,3);
  });
}

// Compare automatic picks with decisions only after the user has made
// them. The automatic ranking must not know marks or eye/blur overrides.
export function auditPicks(parts:CaptureSession[],rows:ReviewRows,level:number){
  const raw:ReviewRows={};
  const undecided=new Set<string>();
  for(const part of parts)for(const p of part.photos){
    const e=evidenceFor(p,rows[p.id]);
    if(!e||!qualityFor(e,level)||e.detection==='pending'||e.detection==='unavailable'){
      undecided.add(p.id);continue;
    }
    const evidence={...e,faces:e.faces?.map(f=>({...f,manual:undefined}))};
    if(qualityFor(e,level)?.blur==='unknown'||e.faceCount&&eyesFor(evidence,level).state==='unknown'){
      undecided.add(p.id);continue;
    }
    raw[p.id]={...emptyRow(p.id),evidence};
  }
  const chosen=new Set(sessionPicks(parts,raw,level).map(p=>p.id));
  const omitted:Photo[]=[],rejected:Photo[]=[];
  let kept=0,known=0,pending=0;
  for(const part of parts)for(const p of part.photos){
    const m=rows[p.id]?.mark;
    if(!m||m==='none')continue;
    if(undecided.has(p.id)){pending++;continue;}
    if(m==='keep'){kept++;if(!chosen.has(p.id))omitted.push(p);}
    if(chosen.has(p.id)){known++;if(m==='reject')rejected.push(p);}
  }
  return {omitted,rejected,kept,known,pending};
}

// Audit the machine's original observations, before manual eyes/blur
// overrides or keep-first ranking. Missing evidence is not a false reject.
export function reviewDisagreements(photos:Photo[],rows:ReviewRows,level:number){
  const kept:Photo[]=[],rejected:Photo[]=[],unknown:Photo[]=[];
  for(const p of photos){
    const row=rows[p.id];
    if(!row||row.mark==='none')continue;
    const e=evidenceFor(p,row),q=qualityFor(e,level);
    if(!e||!q){unknown.push(p);continue;}
    const auto=e.faces?{...e,faces:e.faces.map(f=>({...f,manual:undefined}))}:e;
    const eyes=eyesFor(auto,level).state;
    const flag=q.over||q.under||q.blur==='face'||q.blur==='image'||eyes==='suspect';
    if(flag){if(row.mark==='keep')kept.push(p);}
    else if(q.blur!=='clear'||(e.faceCount&&eyes!=='clear')||e.detection==='unavailable'||e.detection==='pending')unknown.push(p);
    else if(row.mark==='reject')rejected.push(p);
  }
  return {kept,rejected,unknown,differences:[...kept,...rejected]};
}

function captureTime(p:Photo){
  const date=String(p.dateTaken||'').trim().replace(/^(\d{4}):(\d\d):(\d\d)/,'$1-$2-$3');
  const time=date?Date.parse(date):NaN;
  return Number.isFinite(time)?time:undefined;
}

export function nearbyCaptures(anchor:Photo,photos:Photo[],groups:Photo[][]){
  const stamp=captureTime(anchor);
  if(stamp===undefined || !anchor.cameraModel)return [];
  const grouped=new Set(groups.find(g=>g.some(p=>p.id===anchor.id))?.map(p=>p.id)||[anchor.id]);
  const folder=folderOf(anchor.path).toLowerCase();
  return photos.flatMap(photo=>{
    if(grouped.has(photo.id)||photo.cameraModel!==anchor.cameraModel||folderOf(photo.path).toLowerCase()!==folder)return [];
    const time=captureTime(photo);
    if(time===undefined||Math.abs(stamp-time)>60000)return [];
    return [{photo,seconds:Math.round(Math.abs(time-stamp)/1000)}];
  }).sort((a,b)=>a.seconds-b.seconds).slice(0,12);
}
type Frame={photo:Photo;index:number;e:Evidence;time?:number;rgb:Uint8Array;luma:number[];mean:number;sd:number;composition?:Uint8Array};
function frame(photo:Photo,index:number,e:Evidence):Frame{
  const rgb=Uint8Array.from(atob(e.signature),c=>c.charCodeAt(0));
  const luma:number[]=[];
  for(let i=0;i<rgb.length;i+=3)luma.push((54*rgb[i]+183*rgb[i+1]+19*rgb[i+2])/256);
  const mean=luma.reduce((n,x)=>n+x,0)/luma.length;
  const sd=Math.sqrt(luma.reduce((n,x)=>n+(x-mean)**2,0)/luma.length);
  const composition=e.composition?.length===544?Uint8Array.from(atob(e.composition),c=>c.charCodeAt(0)):undefined;
  return {photo,index,e,time:captureTime(photo),rgb,luma,mean,sd,composition};
}
function reframed(a:Frame,b:Frame){
  if(!a.composition||!b.composition)return false;
  if(a.time!==undefined&&b.time!==undefined&&Math.abs(a.time-b.time)>12000)return false;
  if((a.time===undefined||!a.photo.cameraModel)&&Math.abs(a.index-b.index)>2)return false;
  return matchingComposition(a.composition,b.composition);
}
function similarity(a:Frame,b:Frame):'fixed'|'reframed'|undefined{
  if(a.e.source===b.e.source&&a.e.frame===b.e.frame)return 'fixed';
  if(Math.abs(Math.log((a.photo.width/a.photo.height)/(b.photo.width/b.photo.height)))>.07||
     Math.min(a.sd,b.sd)<7||Math.abs(a.mean-b.mean)>55)return;
  let correlation=0,color=0;
  for(let i=0;i<a.luma.length;i++){
    correlation+=(a.luma[i]-a.mean)*(b.luma[i]-b.mean);
    const j=i*3,rg=a.rgb[j]-a.rgb[j+1]-b.rgb[j]+b.rgb[j+1],bg=a.rgb[j+2]-a.rgb[j+1]-b.rgb[j+2]+b.rgb[j+1];
    color+=rg*rg+bg*bg;
  }
  const closeCapture=a.time!==undefined&&b.time!==undefined&&Math.abs(a.time-b.time)<=12000;
  if(correlation/(a.luma.length*a.sd*b.sd)>(closeCapture ? .86 : .94)&&Math.sqrt(color/(2*a.luma.length))<(closeCapture?28:19))return 'fixed';
  if(reframed(a,b))return 'reframed';
}

export function burstGroups(photos:Photo[],rows:ReviewRows):Photo[][]{
  const saved=new Map<string,Photo[]>();
  const buckets=new Map<string,Frame[]>();
  photos.forEach((p,index)=>{
    const decision=rows[p.id]?.burst;
    if(decision){
      if(decision!=='alone'){
        const id=decision.split('/')[0];
        if(!saved.has(id))saved.set(id,[]);
        saved.get(id)!.push(p);
      }
      return;
    }
    const e=evidenceFor(p,rows[p.id]);
    if(!e || e.signature.length!==400)return;
    const f=frame(p,index,e);
    const bucket=JSON.stringify([folderOf(p.path).toLowerCase(),p.cameraModel||'',f.time!==undefined]);
    if(!buckets.has(bucket))buckets.set(bucket,[]);
    buckets.get(bucket)!.push(f);
  });
  const groups:Frame[][]=[];
  for(const bucket of buckets.values()){
    bucket.sort((a,b)=>(a.time??a.index)-(b.time??b.index)||a.index-b.index);
    const recent:Frame[][]=[];
    for(const f of bucket){
      let group:Frame[]|undefined,ambiguous=false;
      for(const candidate of recent){
        const anchor=candidate[0];
        if(f.time!==undefined?f.time-anchor.time!>30000:f.index-candidate[candidate.length-1].index>4)continue;
        const match=similarity(f,anchor);
        if(match==='fixed'){group=candidate;ambiguous=false;break;}
        if(match==='reframed'){if(group)ambiguous=true;else group=candidate;}
      }
      if(ambiguous)group=undefined;
      if(group)group.push(f);
      else{
        const next=[f]; recent.unshift(next); groups.push(next);
        if(recent.length>8)recent.pop();
      }
    }
  }
  // A temporarily missing member must never make its partner rejoin
  // an unrelated automatic group. Keep the original selection order.
  const fixed=[...saved.values()].filter(g=>g.length>1);
  for(const g of fixed)g.sort((a,b)=>rows[a.id].burst!.localeCompare(rows[b.id].burst!));
  return fixed.concat(groups.filter(g=>g.length>1).sort((a,b)=>a[0].index-b[0].index).map(g=>g.map(f=>f.photo)));
}
