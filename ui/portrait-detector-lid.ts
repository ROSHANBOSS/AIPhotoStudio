type Point = {x:number;y:number};

// A contrast peak may be a fingernail or an eyebrow. Reject only an
// impossible pupil position, before letting contrast grant an eye edit.
// Use the eyelid's local chord to handle roll and foreshortening. The
// tolerance includes one pixel of sampling error on small group faces.
export function insidePhotographedLid(points:Point[],side:number,width:number,height:number){
  const [a,b,c]=side===0?[33,133,468]:[263,362,473];
  const lid=side===0?[33,160,159,158,133,153,145,144]:[263,387,386,385,362,380,374,373];
  const dx=(points[b].x-points[a].x)*width,dy=(points[b].y-points[a].y)*height;
  const span2=dx*dx+dy*dy;
  if(span2<16)return false;
  const along=(i:number)=>((points[i].x-points[a].x)*width*dx+(points[i].y-points[a].y)*height*dy)/span2;
  const across=(i:number)=>((points[i].y-points[a].y)*height*dx-(points[i].x-points[a].x)*width*dy)/span2;
  const t=along(c),distance=across(c);
  const band=lid.map(across),pad=.075+1/Math.sqrt(span2);
  return t>=-pad&&t<=1+pad&&distance>=Math.min(...band)-pad&&distance<=Math.max(...band)+pad;
}
