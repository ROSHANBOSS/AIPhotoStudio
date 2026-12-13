import React,{useState} from 'react';
import {Photo} from './model';
import {Evidence,ReviewRows,evidenceFor,eyesFor,qualityFor} from './set-review-data';

function assessment(photo:Photo,rows:ReviewRows,level:number){
  const row=rows[photo.id],ev=evidenceFor(photo,row);
  const quality=qualityFor(ev,level),eyes=eyesFor(ev,level);
  const suspect=row?.eyes==='clear'?[]:eyes.suspect,unknown=row?.eyes==='clear'?[]:eyes.unknown;
  const soft=row?.blur==='clear'?[]:quality?.softFaces??[];
  const blur=row?.blur==='flag'||(row?.blur!=='clear'&&quality?.blur==='image');
  const flagged=row?.eyes==='flag';
  const risks=[suspect.length+Number(flagged),soft.length+Number(blur),Number(!!quality?.over)+Number(!!quality?.under)];
  // A small change of sensitivity should not turn a moving face into a
  // confident rejection. Keep the finding visible for side-by-side review.
  const borderlineBlur=row?.blur==='auto'&&!!quality&&!!ev?.quality?.some(q=>
    q.blur!==quality.blur||q.softFaces.some(i=>!quality.softFaces.includes(i))||quality.softFaces.some(i=>!q.softFaces.includes(i)));
  const uncertain=borderlineBlur||!ev?.faces?.length||unknown.length>0||row?.blur!=='clear'&&(!quality||quality.blur==='unknown')||
    (row?.eyes!=='clear'&&!!ev?.faces?.some(f=>f.colorCover&&(!f.manual||f.manual==='auto')));
  const score=risks[0]*4+risks[1]*3+risks[2]+Number(uncertain)*2;
  return {photo,ev,score,risks,suspect,soft,unknown,uncertain,blur,flagged,borderlineBlur,kept:row?.mark==='keep',over:quality?.over,under:quality?.under};
}
function samePositions(a:Evidence,b:Evidence){
  if(!a.faces?.length||a.faces.length!==b.faces?.length)return false;
  const distance=(x:number[],y:number[])=>Math.hypot((x[0]+x[2]-y[0]-y[2])/2,(x[1]+x[3]-y[1]-y[3])/2);
  return a.faces.every((f,i)=>{
    const x=f.centers,y=b.faces![i].centers;
    const d=distance(x,y);
    const ax=x[2]-x[0],ay=x[3]-x[1],bx=y[2]-y[0],by=y[3]-y[1];
    const aSize=Math.hypot(ax,ay),bSize=Math.hypot(bx,by);
    // Similar midpoints can conceal a turn or a different subject. Only
    // compare measurements at comparable scale and eye-line orientation.
    if(Math.min(aSize,bSize)<=.68*Math.max(aSize,bSize)||(ax*bx+ay*by)<.94*aSize*bSize)return false;
    return d<.09&&b.faces!.every((g,j)=>i===j||distance(f.centers,g.centers)>d+.035);
  });
}
export function familyPicks(photos:Photo[],rows:ReviewRows,level:number){
  if(photos.length<3||photos.length>10)return null;
  const rated=photos.filter(p=>rows[p.id]?.mark!=='reject').map(p=>assessment(p,rows,level));
  if(rated.length<2||rated.some(r=>!r.ev))return null;
  // Keep the operator's retained frame in the comparison even if an
  // uncertain automatic eyelid or motion score would push it below #2.
  rated.sort((a,b)=>Number(b.kept)-Number(a.kept)||a.score-b.score);
  const [first,second]=rated;
  // Only label a first choice when the same faces can be reviewed and no competing
  // frame trades an improvement in one measured quality for a loss in another.
  const confident=rated.slice(1).every(other=>!first.uncertain&&!other.uncertain&&samePositions(first.ev!,other.ev!)&&
    first.score<other.score&&first.risks.every((v,i)=>v<=other.risks[i])&&
    (!other.suspect.length||other.ev!.faces?.every((f,i)=>!other.suspect.includes(i+1)||f.manual==='flag'))&&
    first.soft.every(n=>other.soft.includes(n))&&first.suspect.every(n=>other.suspect.includes(n)));
  return {first,second,confident};
}
type Rating=ReturnType<typeof assessment>;
function Reasons({r}:{r:Rating}){
  const parts=[r.kept?'已手动保留':'',r.borderlineBlur?'清晰度随灵敏度变化，建议放大核对':'',r.suspect.length?'闭眼待核对的人脸 '+r.suspect.join('、'):'',r.soft.length?'偏软的人脸 '+r.soft.join('、'):'',
    r.unknown.length?'眼睑不清的人脸 '+r.unknown.join('、'):'',r.blur?'画面可能偏软':'',r.flagged?'人工标为闭眼':'',
    r.over?'可能过曝':'',r.under?'可能欠曝':''].filter(Boolean);
  return <small>{parts.length?parts.join(' · '):r.uncertain?'人脸或清晰度证据不足':'未见明显闭眼或模糊'}</small>;
}
export function FamilyPick({photos,rows,level,analyze,busy,focus,picture}:{photos:Photo[];rows:ReviewRows;level:number;analyze:()=>void;busy:boolean;focus:(id:string)=>void;picture:(photo:Photo)=>React.ReactNode}){
  const [compare,setCompare]=useState(false);
  const picks=familyPicks(photos,rows,level);
  return <section className="local-section" aria-label="家庭连拍推荐"><strong>家庭连拍推荐</strong>
    {photos.length<3||photos.length>10?<p>请手选同一场景的 3 至 10 张照片。</p>:!picks?<><p>分析所选组后可比较两张候选。至少保留两张未淘汰的照片。</p>
      <button disabled={busy} onClick={analyze}>分析所选组</button></>:<>
      <p>{picks.confident?'根据人脸清晰度、眼睑和曝光推荐。':'笑眼、遮挡、位置变化或各有优劣时，请并排决定。'}</p>
      <button className="secondary small" type="button" aria-pressed={compare} onClick={()=>setCompare(v=>!v)}>{compare?'收起候选对照':'并排看两张候选'}</button>
      <div className={compare?'set-compare':undefined} style={compare?{gridTemplateColumns:'repeat(2,minmax(0,1fr))'}:undefined}>
        {[picks.first,picks.second].map((r,i)=><div key={r.photo.id} className={compare?'set-tile':'area-row'}><button type="button" onClick={()=>focus(r.photo.id)}>
          {compare&&picture(r.photo)}{picks.confident?(i?'备选':'首选'):(i?'候选 B':'候选 A')} · <span translate="no">{r.photo.name}</span></button><Reasons r={r}/></div>)}
      </div>
    </>}
  </section>;
}
