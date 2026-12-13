import React,{useEffect,useState} from 'react';
import {Photo,invoke} from './model';
import {language} from './locale';
import {loadFaceSkinReader} from './mask-detector';
import {AreaSelection,Guide,MatchPerson,PreparedSuggestions,prepareSuggestions,propose} from './set-match-suggestions';
import {shirtColors,matchShirts,OutfitResult} from './set-match-outfit';

const messages={
  pending:['正在本机比对衣着…','Comparing clothing on this device…'],
  missing:['衣着或取样信息不足，请点选人物。','Insufficient clothing or sampling detail. Pick a person.'],
  ambiguous:['衣着难区分，请点选人物。','Clothing is too similar. Pick a person.'],
  changed:['衣着不够相似，请点选人物。','No clear clothing match. Pick a person.'],
  taken:['这位人物已在其他组取样，请核对。','This person is already sampled in another group. Please review.'],
  stale:['照片已变化，请重新取样。','The photo changed. Please sample again.'],
  dismiss:['忽略建议','Dismiss'],
  help:['仅本机临时比对衣着颜色。请核对两张照片中的人物。','Only clothing colors are compared, temporarily on this device. Check both people.']
} as const;
type Result=OutfitResult|'pending'|'stale'|'dismiss';

async function compare(source:Photo,reference:AreaSelection,guide:Guide,options:PreparedSuggestions):Promise<Result>{
  const baseline=await invoke<Guide>('setMatchAreaInput',{id:source.id,revision:source.revision??0,suggest:true});
  if(baseline.digest!==reference.digest||reference.revision!==(source.revision??0))return 'stale';
  const original=await prepareSuggestions(source,baseline);
  if(!original.people.length||original.people.length!==options.people.length||
    [...original.people,...options.people].some(p=>p.uncertain))return 'missing';
  const segment=await loadFaceSkinReader();
  async function inspect(photo:Guide,people:MatchPerson[]){
    const image=new Image();image.src=photo.image;await image.decode();
    const canvas=document.createElement('canvas'),scale=Math.min(1,480/Math.max(image.naturalWidth,image.naturalHeight));
    canvas.width=Math.max(4,Math.round(image.naturalWidth*scale/4)*4);
    canvas.height=Math.max(1,Math.round(image.naturalHeight*scale));
    const ctx=canvas.getContext('2d')!;
    ctx.drawImage(image,0,0,canvas.width,canvas.height);
    const pixels=ctx.getImageData(0,0,canvas.width,canvas.height);
    let shirts:ReturnType<typeof shirtColors>=[];
    segment(canvas,(_skin,_hair,clothes,w,h)=>{
      if(w===pixels.width&&h===pixels.height)shirts=shirtColors(pixels.data,clothes,w,h,people);
    });
    return shirts;
  }
  return matchShirts(await inspect(baseline,original.people),await inspect(guide,options.people),reference.person!);
}

export function OutfitHint({source,reference,guide,options,revision,disabled,blocked,choose}:{
  source:Photo;reference:AreaSelection;guide:Guide;options:PreparedSuggestions;revision:number;
  disabled:boolean;blocked?:(draft:AreaSelection)=>boolean;choose:(person:MatchPerson)=>void;
}){
  const [result,setResult]=useState<Result>('pending');
  useEffect(()=>{
    let current=true;
    void compare(source,reference,guide,options).then(match=>{if(current)setResult(match);})
      .catch(()=>{if(current)setResult('missing');});
    return ()=>{current=false;};
  },[source.id,source.revision,reference.digest,reference.person,guide,options]);
  if(result==='dismiss')return null;
  const person=options.people.find(p=>p.number===result&&!p.uncertain&&p.cheeks.length);
  const taken=person&&blocked?.({...propose(options,person,reference),revision,digest:guide.digest});
  const en=language()==='en',msg=(key:keyof typeof messages)=>messages[key][en?1:0];
  const notice=typeof result==='string'?result:!person?'missing':taken?'taken':null;
  return <div className="set-area-tags" style={{flexWrap:'wrap'}} role="status" title={msg('help')}>
    {notice||!person?<span>{msg(notice??'missing')}</span>:<>
      <span>{en?'Similar clothing. Check the person.':'衣着相似，请核对人物。'}</span>
      <button type="button" disabled={disabled} onClick={()=>choose(person)}>
        {en?'Confirm person '+person.number:'确认对应人物 '+person.number}</button>
      <button type="button" disabled={disabled} onClick={()=>setResult('dismiss')}>{msg('dismiss')}</button>
    </>}
  </div>;
}
