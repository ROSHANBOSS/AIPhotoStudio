// One user gesture can emit a chain of sampling stamps. Store only prefix
// lengths, not another potentially large copy of the point arrays.
export function gestureBreaks<T>(past:T[][],draft:T[],baseSize:number){
  const cuts:number[]=[];
  let last=draft.length;
  for(let i=past.length-1;i>=0;i--){
    const before=past[i];
    if(before.length<=baseSize||before.length>=last||!before.every((stroke,k)=>stroke===draft[k]))break;
    cuts.push(before.length);last=before.length;
  }
  return cuts.reverse();
}

export function restoredPast<T>(base:T[],draft:T[],same:(a:T[],b:T[])=>boolean,cuts?:number[]){
  const past=[base];
  if(draft.length<=base.length||!same(base,draft.slice(0,base.length)))return past;
  // Older drafts predate grouped strokes. Each appended stamp was one gesture.
  if(cuts===undefined){
    for(let n=base.length+1;n<draft.length;n++)past.push(draft.slice(0,n));
  }else if(Array.isArray(cuts)&&cuts.length<draft.length&&cuts.every((n,i)=>
    Number.isInteger(n)&&n>(i?cuts[i-1]:base.length)&&n<draft.length)){
    for(const n of cuts)past.push(draft.slice(0,n));
  }
  return past;
}
