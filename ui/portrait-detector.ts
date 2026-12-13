import {insidePhotographedLid} from './portrait-detector-lid';
import {foregroundEyeMask,loadFaceSkinReader} from './mask-detector';
type Input = HTMLImageElement | HTMLCanvasElement;
type Point = {x:number;y:number};
type Detector = {detect(image:Input):{faceLandmarks:Point[][]}};
type Vision = {
  FilesetResolver:{forVisionTasks(path:string):Promise<unknown>};
  FaceLandmarker:{createFromOptions(files:unknown, options:object):Promise<Detector>};
};
type Candidate = {points:Point[];cx:number;cy:number;width:number;score:number;views:Set<string>;coarse:boolean};
type CropBox={x:number;y:number;w:number;h:number};
type GroupCropReader=(box:CropBox)=>Promise<{box:CropBox;image:HTMLImageElement}>;
const maxFaces=16;
let loaded:Promise<Detector>|undefined;

export async function loadPortraitModel() {
  if(!loaded)loaded=(async()=>{
    const base=new URL('./BodyVision/',document.baseURI);
    const vision:Vision=await import(/* @vite-ignore */ new URL('vision_bundle.mjs',base).href);
    const files=await vision.FilesetResolver.forVisionTasks(new URL('wasm',base).href);
    return vision.FaceLandmarker.createFromOptions(files,{
      baseOptions:{modelAssetPath:new URL('face_landmarker.task',base).href,delegate:'CPU'},
      runningMode:'IMAGE',numFaces:maxFaces+1,minFaceDetectionConfidence:.55,minFacePresenceConfidence:.62,
      outputFaceBlendshapes:false,outputFacialTransformationMatrixes:false
    });
  })().catch(error=>{loaded=undefined;throw error;});
  return loaded;
}

function encode(points:Point[]) {
  const bytes=new Uint8Array(478*4),view=new DataView(bytes.buffer);
  for(let i=0;i<points.length;i++){
    view.setUint16(i*4,Math.round(points[i].x*65535),true);
    view.setUint16(i*4+2,Math.round(points[i].y*65535),true);
  }
  return btoa(String.fromCharCode(...bytes));
}

// Compare the predicted iris with sclera and nearby skin in the original detection image.
function visibleEyes(points:Point[], image:ImageData,requireIris=false,closed?:{bits:number;narrow:number}) {
  const {width,height,data}=image;
  const luma=(x:number,y:number)=>{
    const k=4*(Math.max(0,Math.min(height-1,Math.round(y)))*width+Math.max(0,Math.min(width-1,Math.round(x))));
    return .299*data[k]+.587*data[k+1]+.114*data[k+2];
  };
  let bits=0;
  for(const [side,a,b,iris,outerTop,outerBottom,innerTop,innerBottom] of [
    [0,33,133,468,160,144,158,153],[1,263,362,473,387,373,385,380]]){
    const dx=(points[b].x-points[a].x)*width,dy=(points[b].y-points[a].y)*height;
    const cx=points[iris].x*width,cy=points[iris].y*height;
    if(Math.min(cx,width-1-cx,cy,height-1-cy)<2 || !insidePhotographedLid(points,side,width,height))continue;
    function samples(xs:number[],ys:number[]){
      return xs.flatMap(x=>ys.map(y=>luma(cx+x*dx-y*dy,cy+x*dy+y*dx))).sort((a,b)=>a-b);
    }
    const core=samples([-.08,0,.08],[-.035,0,.035])[4];
    // A dark eyelid crease under clear glasses often passes the ordinary
    // iris-to-skin contrast test. In a narrow opening, look for photographed
    // sclera brighter than both the pupil and the adjacent lid on that side.
    const span2=dx*dx+dy*dy;
    const lidGap=(top:number,bottom:number)=>Math.abs(dx*(points[bottom].y-points[top].y)*height-
      dy*(points[bottom].x-points[top].x)*width)/span2;
    if(Math.max(lidGap(outerTop,outerBottom),lidGap(innerTop,innerBottom))<.165){
      const hasSclera=[a,b].some(i=>{
        const vx=points[i].x*width-cx,vy=points[i].y*height-cy;
        const sample=(t:number,n:number)=>luma(cx+t*vx-n*dy,cy+t*vy+n*dx);
        const wedge=[.50,.60,.70].map(t=>sample(t,0)).sort((u,v)=>u-v)[1];
        const lids=[.50,.60,.70].flatMap(t=>[-.13,.13].map(n=>sample(t,n))).sort((u,v)=>u-v);
        return wedge-core>=18&&wedge-(lids[2]+lids[3])/2>=12;
      });
      if(!hasSclera){
        if(closed){
          closed.bits|=1<<side;
          // A smiling eye can have dark makeup on both lids and a catchlight
          // in the sclera. Require a dark core with supporting light on BOTH
          // sides, not just a sharp crease or a bright edge next to the hand.
          if(Math.sqrt(span2)>=20 && Math.min(lidGap(outerTop,outerBottom),lidGap(innerTop,innerBottom))>.102 &&
            [-1,1].every(sign=>samples([.235*sign,.28*sign,.325*sign],[-.022,0,.022])[4]-core>=24) &&
            samples([-.12,0,.12],[-.24,.24])[2]-core>=42)closed.narrow|=1<<side;
        }
        continue;
      }
    }
    const rim=samples([-.42,-.32,-.22,.22,.32,.42],[-.02,.02]);
    const surround=samples([-.24,0,.24],[-.29,.29]);
    if(rim[9]-core>=10 || !requireIris&&Math.max(surround[4],rim[10])-Math.min(surround[1],core)>=18){
      bits|=1<<side;
    }else if(requireIris){
      // When the pupil sits higher than the canthi, a horizontal scan can land
      // on eyeliner. Follow both photographed sclera wedges inside the aperture.
      const brightWedges=[a,b].every(i=>{
        const vx=points[i].x*width-cx,vy=points[i].y*height-cy;
        const along=(t:number)=>luma(cx+t*vx,cy+t*vy);
        const wedge=[.48,.54,.60,.66,.72].map(along).sort((u,v)=>u-v);
        const limbus=[.32,.38,.44].map(along).sort((u,v)=>u-v);
        return wedge[2]-Math.min(core,limbus[1])>=18;
      });
      if(brightWedges)bits|=1<<side;
    }
  }
  return bits;
}

type Active = ()=>boolean;
function ensureActive(active:Active) {
  if(!active())throw new DOMException('Portrait detection cancelled','AbortError');
}

async function observations(image:Input,active:Active=()=>true) {
  ensureActive(active);
  const model=await loadPortraitModel();
  ensureActive(active);
  const width=image instanceof HTMLImageElement?image.naturalWidth:image.width;
  const height=image instanceof HTMLImageElement?image.naturalHeight:image.height;
  const candidates:Candidate[]=[];
  function pass(input:Input,x:number,y:number,w:number,h:number,whole:boolean,coarse:boolean) {
    const view=[x,y,w,h].join('/');
    for(const mesh of model.detect(input).faceLandmarks) {
      if(mesh.length!==478||mesh.some(p=>!Number.isFinite(p.x)||!Number.isFinite(p.y)))continue;
      // Crops whose edge crosses the face can invent the missing outline. Use a different overlapping crop.
      const rim=[10,152,234,454,33,263,61,291];
      const nearEdge=!whole&&rim.some(i=>mesh[i].x<.02||mesh[i].y<.02||mesh[i].x>.98||mesh[i].y>.98);
      if(nearEdge&&rim.some(i=>mesh[i].x<.02&&x>0||mesh[i].y<.02&&y>0||
        mesh[i].x>.98&&x+w<width||mesh[i].y>.98&&y+h<height))continue;
      const points=mesh.map(p=>({x:(x+p.x*w)/width,y:(y+p.y*h)/height}));
      if(points.some(p=>p.x<0||p.y<0||p.x>1||p.y>1))continue;
      const left=points[33],right=points[263],span=Math.hypot((right.x-left.x)*width,(right.y-left.y)*height);
      if(span<11)continue;
      // At a photographic edge, keep a small face only when its contour remains
      // on film and a second overlapping tile independently confirms the fit.
      if(nearEdge&&(span>.22*Math.min(width,height)||points.some(p=>Math.min(p.x,1-p.x)*width<1||Math.min(p.y,1-p.y)*height<1)))continue;
      const length=(a:number,b:number)=>Math.hypot((points[a].x-points[b].x)*width,(points[a].y-points[b].y)*height);
      const breadth=length(234,454),tall=length(10,152);
      const cross=((right.x-left.x)*(points[152].y-points[10].y)-(right.y-left.y)*(points[152].x-points[10].x))*width*height;
      if(Math.min(length(33,133),length(263,362))<Math.max(2.25,.102*span)||span<.365*breadth||span>1.115*breadth||
        tall<.775*span||tall>3.89*span||Math.abs(cross)<.485*span*tall||length(78,308)<.172*span||
        length(1,152)<.182*tall||length(168,1)<.077*tall)continue;
      const cx=(left.x+right.x)*width/2,cy=(left.y+right.y)*height/2;
      const entry={points,cx,cy,width:span,score:span/Math.max(w,h),views:new Set([view]),coarse:coarse&&!nearEdge};
      const old=candidates.find(p=>Math.abs(Math.log(p.width/span))<.55&&Math.hypot(p.cx-cx,p.cy-cy)<.36*Math.min(p.width,span));
      if(!old)candidates.push(entry);
      else {
        old.views.add(view);
        if(old.score<entry.score && (!old.coarse || entry.coarse)) {
          old.points=points;old.cx=cx;old.cy=cy;old.width=span;old.score=entry.score;
        }
        old.coarse ||= entry.coarse;
      }
    }
  }
  pass(image,0,0,width,height,true,true);
  const canvas=document.createElement('canvas');
  const ctx=canvas.getContext('2d')!;
  const shortEdge=Math.min(width,height);
  async function grid(side:number,coarse:boolean) {
    if(side<96)return;
    canvas.width=canvas.height=Math.min(640,side);
    const columns=Math.min(14,Math.ceil((width-side)/(.58*side))+1);
    const rows=Math.min(14,Math.ceil((height-side)/(.58*side))+1);
    for(let row=0;row<rows;row++){
      await new Promise<void>(resolve=>setTimeout(resolve,0));
      ensureActive(active);
      let started=performance.now();
      for(let column=0;column<columns;column++){
        // A long row can contain fourteen model calls. Process queued input
        // after a time slice rather than scheduling a timer for every tile.
        if(column>0&&performance.now()-started>=70){
          await new Promise<void>(resolve=>setTimeout(resolve,0));
          ensureActive(active);
          started=performance.now();
        }
        const x=Math.round(column*(width-side)/Math.max(1,columns-1)),y=Math.round(row*(height-side)/Math.max(1,rows-1));
        ctx.drawImage(image,x,y,side,side,0,0,canvas.width,canvas.height);
        pass(canvas,x,y,side,side,false,coarse);
      }
    }
  }
  await grid(Math.min(shortEdge,Math.round(Math.max(width,height)*.55)),true);
  if(!candidates.length || candidates.length>1 || candidates[0].width<shortEdge*.11) {
    // A distant face occupies only a few input pixels in the whole-frame graph.
    // Read overlapping tiles at two scales from the original detector input.
    await grid(Math.round(shortEdge*.44),false);
    await grid(Math.round(shortEdge*.27),false);
    for(const face of candidates.slice()){
      if(face.coarse || face.views.size>=2)continue;
      const side=Math.min(shortEdge,Math.max(112,Math.round(face.width*5)));
      const x=Math.round(Math.min(width-side,Math.max(0,face.cx-side/2)));
      const y=Math.round(Math.min(height-side,Math.max(0,face.cy-side*.42)));
      canvas.width=canvas.height=Math.min(640,side);
      ctx.drawImage(image,x,y,side,side,0,0,canvas.width,canvas.height);
      pass(canvas,x,y,side,side,false,false);
    }
  }
  const confirmed=candidates.filter(face=>face.coarse || face.views.size>=2);
  // A model looking at a tile of an open mouth can place a second pair of
  // eyes along the lip seam. Test in the larger mouth's local coordinate
  // system so overlapping people elsewhere keep their independent meshes.
  function fittedOnMouth(face:Candidate,parent:Candidate){
    if(parent.width<1.25*face.width)return false;
    const p=parent.points,q=face.points;
    const dx=(p[291].x-p[61].x)*width,dy=(p[291].y-p[61].y)*height,mouth2=dx*dx+dy*dy;
    if(mouth2<1)return false;
    function position(point:Point){
      const x=(point.x-p[61].x)*width,y=(point.y-p[61].y)*height;
      return {along:(x*dx+y*dy)/mouth2,across:(y*dx-x*dy)/mouth2};
    }
    const left=position(q[468]),right=position(q[473]);
    if(Math.min(left.along,right.along)<-.12||Math.max(left.along,right.along)>1.12||
       (left.along-.5)*(right.along-.5)>=0||Math.max(Math.abs(left.across),Math.abs(right.across))>.18)return false;
    const lip=position(p[14]),nose=position(q[1]);
    return Math.hypot(lip.along-nose.along,lip.across-nose.across)<.23;
  }
  let faces=confirmed.filter(face=>!confirmed.some(parent=>fittedOnMouth(face,parent)));
  let rejectedMeshes:string[]=[];
  if(faces.length>1&&faces.length<=maxFaces+1&&faces.some(f=>f.width<shortEdge*.22)){
    const verified=await verifySmallGroupFaces(image,faces,width,height,active).catch(()=>faces);
    ensureActive(active);
    rejectedMeshes=faces.filter(f=>!verified.includes(f)).map(f=>encode(f.points));
    faces=verified;
  }
  // On heavily compressed portraits the two corners of one real eye can
  // generate a second, much smaller face. Require the two spurious iris
  // points to lie along *one* photographed lid and straddle its pupil.
  // Keep uncertain boxes available for review, never as deletion evidence.
  function fittedOnEye(child:Candidate,parent:Candidate){
    if(!parent.coarse||parent.width<2.1*child.width)return false;
    const p=parent.points,c=child.points;
    for(const [a,b,j] of [[33,133,468],[362,263,473]]){
      const dx=(p[b].x-p[a].x)*width,dy=(p[b].y-p[a].y)*height;
      const span2=dx*dx+dy*dy;
      if(span2<100)continue;
      const project=(q:Point)=>{
        const x=(q.x-p[a].x)*width,y=(q.y-p[a].y)*height;
        return {s:(dx*x+dy*y)/span2,t:(dx*y-dy*x)/span2};
      };
      const left=project(c[468]),right=project(c[473]),iris=project(p[j]);
      if(iris.s<.12||iris.s>.88||Math.abs(iris.t)>.30)continue;
      if(left.s<-.18||right.s>1.18||right.s-left.s<.46||
          left.s>=iris.s||right.s<=iris.s||Math.abs(left.t-right.t)>.23||
          Math.max(Math.abs(left.t),Math.abs(right.t))>.25)continue;
      const tip=project(c[1]);
      if(tip.s>=0&&tip.s<=1&&tip.t>.02&&tip.t<.72)return true;
    }
    return false;
  }
  const reviewBoxes:CropBox[]=[];
  faces=faces.filter(child=>{
    if(!faces.some(parent=>fittedOnEye(child,parent)))return true;
    const xs=child.points.map(p=>p.x),ys=child.points.map(p=>p.y);
    const x=Math.min(...xs),y=Math.min(...ys);
    reviewBoxes.push({x,y,w:Math.max(...xs)-x,h:Math.max(...ys)-y});
    return false;
  });
  return {width,height,faces:faces.sort((a,b)=>a.cx-b.cx||a.cy-b.cy),rejectedMeshes,reviewBoxes};
}

async function verifySmallGroupFaces(image:Input,faces:Candidate[],width:number,height:number,active:Active){
  const read=await loadFaceSkinReader(),canvas=document.createElement('canvas');
  ensureActive(active);
  canvas.width=canvas.height=256;
  const ctx=canvas.getContext('2d')!,short=Math.min(width,height);
  const rejected=new Set<Candidate>();
  let started=performance.now();
  for(const face of faces){
    if(face.width>=.22*short)continue;
    // The whole-frame segmentation can miss a distant face completely. Check the
    // photographed nose, cheeks and brows in two crops with different surroundings.
    let absent=0;
    for(const scale of [3,5]){
      if(performance.now()-started>=70){
        await new Promise<void>(resolve=>setTimeout(resolve,0));
        ensureActive(active);
        started=performance.now();
      }
      const side=Math.min(short,Math.max(72,Math.round(scale*face.width)));
      const x=Math.min(width-side,Math.max(0,face.cx-.5*side));
      const y=Math.min(height-side,Math.max(0,face.cy-.42*side));
      ctx.drawImage(image,x,y,side,side,0,0,256,256);
      read(canvas,(skin,_hair,_clothes,w,h)=>{
        const sample=(point:Point)=>{
          const px=Math.max(0,Math.min(w-1,Math.floor((point.x*width-x)*w/side)));
          const py=Math.max(0,Math.min(h-1,Math.floor((point.y*height-y)*h/side)));
          return skin[py*w+px];
        };
        const supported=[1,168,205,425,9,152].filter(i=>sample(face.points[i])>.25);
        if(supported.length<=1)absent++;
      });
      if(!absent)break;
    }
    if(absent===2)rejected.add(face);
  }
  return faces.filter(face=>!rejected.has(face));
}

export async function findPortraitAnchors(image:Input) {
  const {faces,width,height}=await observations(image);
  return faces.map(face=>{
    const p=face.points;
    const distance=(a:number,b:number)=>Math.hypot((p[a].x-p[b].x)*width,(p[a].y-p[b].y)*height);
    return {x:face.cx/width,y:face.cy/height,span:face.width/width,noseX:p[1].x,noseY:p[1].y,
      faceWidth:distance(234,454)/width,faceHeight:distance(10,152)/height};
  });
}

async function matteViews(image:Input,width:number,height:number) {
  const model=await loadPortraitModel(),canvas=document.createElement('canvas');
  canvas.width=canvas.height=512;
  const ctx=canvas.getContext('2d')!;
  const cache=new Map<number,Point[]|null>();
  return (pad:number)=>{
    if(cache.has(pad))return cache.get(pad)!;
    const scale=512/((1+2*pad)*Math.max(width,height));
    const w=width*scale,h=height*scale,x=(512-w)/2,y=(512-h)/2;
    ctx.fillStyle='#808080';ctx.fillRect(0,0,512,512);ctx.drawImage(image,x,y,w,h);
    const meshes=model.detect(canvas).faceLandmarks;
    const points=meshes.length===1&&meshes[0].length===478
      ?meshes[0].map(p=>({x:(p.x*512-x)/w,y:(p.y*512-y)/h})):null;
    const result=points?.every(p=>Number.isFinite(p.x)&&Number.isFinite(p.y))?points:null;
    cache.set(pad,result);
    return result;
  };
}
type MatteView=(pad:number)=>Point[]|null;

// A close portrait can lose one outer cheek at the edge while its eyes, lips
// and chin are fully photographed. Require agreement from two neutral mattes.
function croppedCheek(view:MatteView,width:number,height:number) {
  const anchors=[10,152,33,133,263,362,468,473,1,168,61,291,13,14];
  const cheeks=[[234,93,132,58,172,136],[454,323,361,288,397,365]];
  const temples=[[109,67,103,54,21,162,127],[338,297,332,284,251,389,356]];
  const eyeRims=[33,7,163,144,145,153,154,155,133,173,157,158,159,160,161,246,
    263,249,390,373,374,380,381,382,362,398,384,385,386,387,388,466];
  function observe(pad:number){
    const points=view(pad);
    if(!points||points.some(p=>p.y<=0||p.y>=1||p.x<-.12||p.x>1.12))return null;
    const left=points.filter(p=>p.x<0).length,right=points.filter(p=>p.x>1).length;
    if((left>0)===(right>0)||left+right>48)return null;
    if(anchors.some(i=>{const p=points[i];return Math.min(p.x,p.y,1-p.x,1-p.y)<.016;}))return null;
    const clipped=(i:number)=>points[i].x<=0||points[i].x>=1;
    const sides=cheeks.map(indices=>indices.filter(clipped).length);
    let side=sides[0]?0:1,temple=false;
    if(Math.max(...sides)<2){
      // Head roll can move the temples past the frame while both lower cheeks stay inside.
      // A consecutive run on the outer oval must agree across views. Keep the whole eye rim on film.
      const runs=temples.map(indices=>indices.some((i,k)=>k>0&&clipped(i)&&clipped(indices[k-1])));
      if(runs[0]===runs[1]||eyeRims.some(i=>Math.min(points[i].x,1-points[i].x)<.012))return null;
      side=runs[0]?0:1;temple=true;
    }
    if(sides[1-side]||temples[1-side].some(clipped))return null;
    const span=Math.hypot((points[263].x-points[33].x)*width,(points[263].y-points[33].y)*height);
    if(span<.24*Math.min(width,height))return null;
    return {points,side,temple,span};
  }
  const first=observe(.12);
  if(!first)return null;
  const second=observe(.28);
  if(!second||second.side!==first.side||second.temple!==first.temple||anchors.some(i=>Math.hypot(
    (first.points[i].x-second.points[i].x)*width,(first.points[i].y-second.points[i].y)*height)>.09*first.span))return null;
  const points=first.points.map(p=>({x:Math.min(1,Math.max(0,p.x)),y:p.y}));
  return {temple:first.temple,points,cx:(points[33].x+points[263].x)*width/2,cy:(points[33].y+points[263].y)*height/2,
    width:first.span,score:0,views:new Set<string>(),coarse:false};
}

// A clipped forehead can leave a complete open mouth, nose and chin on film.
function croppedForeheadMouth(view:MatteView,width:number,height:number) {
  const anchors=[33,263,234,454,1,152,61,291,78,308,13,14,82,312,87,317];
  const distance=(a:Point,b:Point)=>Math.hypot((a.x-b.x)*width,(a.y-b.y)*height);
  function observe(pad:number) {
    const p=view(pad);
    if(!p||p[10].y>=-.006||p[10].y<-.38||p.some(q=>q.x<=0||q.x>=1||q.y>=1||q.y<-.42))return null;
    if(anchors.some(i=>Math.min(p[i].x,1-p[i].x,p[i].y,1-p[i].y)<.015))return null;
    const span=distance(p[78],p[308]);
    if(span<Math.max(18,.13*Math.min(width,height))||distance(p[13],p[14])<.07*span||
       p[1].y>=p[13].y||p[14].y>=p[152].y||distance(p[1],p[152])<.66*span)return null;
    return {p,span};
  }
  const a=observe(.12),b=observe(.28);
  if(!a||!b||anchors.some(i=>distance(a.p[i],b.p[i])>.085*a.span))return null;
  return {width,height,meshes:[encode(a.p.map(p=>({x:p.x,y:Math.max(0,p.y)})))],eyeVisibility:[64]};
}

// Only use points from the original (unreflected) photo. A crop may leave
// the alae intact but cut the lips, or vice versa. Never infer the missing
// side of either feature from a single landmark or from the mirrored fit.
async function lowerFaceParts(plane:HTMLCanvasElement,first:Point[],other:Point[]) {
  const {width,height}=plane;
  const length=(p:Point,q:Point)=>Math.hypot((p.x-q.x)*width,(p.y-q.y)*height);
  const fits=(ids:number[],minWidth:number,allowance:number)=>{
    const span=length(first[ids[0]],first[ids[1]]);
    if(span<minWidth||length(other[ids[0]],other[ids[1]])<minWidth)return false;
    return ids.every(i=>length(first[i],other[i])<.105*span&&[first[i],other[i]].every(p=>
      Math.min(p.x*width,(1-p.x)*width,p.y*height,(1-p.y)*height)>Math.max(3,span*allowance)));
  };
  const nose=fits([98,327,129,358,1,2,4],14,.18)&&length(first[129],first[358])>10&&length(first[4],first[2])>3;
  const mouth=fits([61,291,0,17,13,14,78,308,37,267,84,314],22,.175)&&length(first[0],first[17])>4&&length(first[78],first[308])>12;
  if(!nose&&!mouth)return 0;
  const noseSites=[98,327,129,358,1,4], lipSites=[61,291,0,17,37,267,84,314];
  const sites=[...noseSites,...lipSites].map((i,k)=>({
    ...first[i],radius:.07*(k<noseSites.length?length(first[98],first[327]):length(first[61],first[291]))/width,
    requireFaceSkin:true
  }));
  const hidden=await foregroundEyeMask(plane,sites).catch(()=>null);
  if(!hidden)return 0;
  return (nose&&!hidden.slice(0,noseSites.length).some(Boolean)?32:0)|
    (mouth&&!hidden.slice(noseSites.length).some(Boolean)?64:0);
}

// For a crop through one eye, return only the opposite, photographed eye.
// A mesh on the hidden side supplies no editable landmarks.
async function singleCroppedEye(view:MatteView,plane:HTMLCanvasElement,pixels:ImageData,secondPad:number) {
  const {width,height}=pixels;
  const first=view(0),second=view(secondPad);
  if(!first||!second)return null;
  const views=[first,second];
  const distance=(a:Point,b:Point)=>Math.hypot((a.x-b.x)*width,(a.y-b.y)*height);
  const eyeIndices=[[33,133,468,159,145],[263,362,473,386,374]];
  if(views.some(points=>points.some(p=>p.x<-.32||p.x>1.32||p.y<=0||p.y>=1)))return null;
  const eyes=views.flatMap(points=>eyeIndices.map(([outer,inner,iris])=>({
    ...points[iris],radius:.18*distance(points[outer],points[inner])/width
  })));
  const hidden=await foregroundEyeMask(plane,eyes).catch(()=>null);
  if(!hidden)return null;
  const supported=views.map(points=>visibleEyes(points,pixels,true));
  for(const side of [0,1]){
    const indices=eyeIndices[side],other=eyeIndices[1-side];
    const clippedLeft=first[other[2]].x<first[indices[2]].x;
    const edge=(p:Point)=>clippedLeft?p.x:1-p.x;
    // Both temples can run outside a tight crop. At the opposite edge allow
    // a shallow contour clip only, keeping the complete retained eye on film.
    if(views.some(points=>points.filter(p=>edge(p)<0).length<2||points.some(p=>edge(p)>1.12)))continue;
    const span=distance(first[indices[0]],first[indices[1]]);
    if(span<Math.max(12,.08*Math.min(width,height)))continue;
    if(indices.some(i=>distance(first[i],second[i])>.12*span) ||
      [1,61,291,152].some(i=>distance(first[i],second[i])>.36*span))continue;
    const cornerCuts=views.map(points=>Math.min(edge(points[other[0]]),edge(points[other[1]])));
    const rimCrosses=cornerCuts.some(d=>d<=0)&&cornerCuts.every(d=>d<.025);
    // The far corner of a strongly turned head may be fitted a few pixels
    // inside the photograph. An incomplete rim never authorizes that eye.
    const farRim=side===1?[33,7,163,144,145,153,154,155,133,173,157,158,159,160,161,246]:
      [263,249,390,373,374,380,381,382,362,398,384,385,386,387,388,466];
    const rimNearEdge=views.every(points=>{
      const margin=Math.min(.012,.10*distance(points[other[0]],points[other[1]])/width);
      return farRim.some(i=>edge(points[i])<=margin);
    });
    if(views.every((points,k)=>
      (supported[k]&(1<<side))&&!hidden[2*k+side] &&
      indices.every(i=>Math.min(points[i].x,1-points[i].x,points[i].y,1-points[i].y)>.025) &&
      Math.min(edge(points[other[0]]),edge(points[other[1]]))<.08 &&
      (rimCrosses||rimNearEdge||other.some(i=>edge(points[i])<=0)||hidden[2*k+1-side]))) {
      const points=first.map(p=>({x:Math.max(0,Math.min(1,p.x)),y:p.y}));
      const extra=await lowerFaceParts(plane,first,second);
      return {width,height,meshes:[encode(points)],eyeVisibility:[128|4|(1<<side)|extra]};
    }
  }
  return null;
}

export async function detectPortraits(image:Input,checkOcclusion=false,readGroupCrop?:GroupCropReader,active:Active=()=>true):
  Promise<{width:number;height:number;meshes:string[];eyeVisibility:number[];rejectedMeshes?:string[];reviewBoxes?:CropBox[];lensReview?:boolean}> {
  const {width,height,faces,rejectedMeshes,reviewBoxes}=await observations(image,active);
  ensureActive(active);
  if(faces.length>maxFaces)throw new Error('识别到超过 '+maxFaces+' 张脸，请使用包含目标人物的裁切副本。');
  if(!checkOcclusion)return {width,height,meshes:faces.map(face=>encode(face.points)),eyeVisibility:[] as number[]};
  const plane=document.createElement('canvas');
  plane.width=width;plane.height=height;
  const ctx=plane.getContext('2d')!;ctx.drawImage(image,0,0);
  const pixels=ctx.getImageData(0,0,width,height);
  let trimFlag=0,view:MatteView|undefined;
  if(!faces.length){
    view=await matteViews(image,width,height);
    ensureActive(active);
    const close=croppedCheek(view,width,height);
    if(close){faces.push(close);trimFlag=close.temple?12:8;}
    else {
      // One pupil sample may fall on a reflected highlight in a nearly closed
      // lid. Keep the same two-view evidence threshold at a second matte scale.
      const mouth=croppedForeheadMouth(view,width,height);
      if(mouth)return mouth;
      const first=await singleCroppedEye(view,plane,pixels,.12);
      ensureActive(active);
      const single=first??await singleCroppedEye(view,plane,pixels,.28);
      ensureActive(active);
      if(single)return single;
    }
  }
  if(!faces.length && height>=.75*width){
    // A crop through the nose may leave too little context for the whole-face graph.
    // Reflection is used only for finding a candidate. Only the photographed eye is editable.
    const joined=document.createElement('canvas');
    joined.width=2*width;joined.height=height;
    const g=joined.getContext('2d')!, model=await loadPortraitModel();
    ensureActive(active);
    for(const nearLeft of [true,false]){
      const offset=nearLeft?width:0;
      g.setTransform(1,0,0,1,0,0);g.drawImage(image,offset,0);
      g.setTransform(-1,0,0,1,nearLeft?width:2*width,0);g.drawImage(image,0,0);
      for(const mesh of model.detect(joined).faceLandmarks){
        if(mesh.length!==478 || Math.abs(mesh[1].x-.5)>.045)continue;
        const points=mesh.map(p=>({x:Math.max(0,Math.min(1,2*p.x-offset/width)),y:Math.max(0,Math.min(1,p.y))}));
        const side=mesh[468].x*2*width-offset>0 && mesh[468].x*2*width-offset<width?0:1;
        const eye=side===0?[33,133,468]:[263,362,473];
        if(eye.some(i=>points[i].x<.015||points[i].x>.985||points[i].y<.015||points[i].y>.985))continue;
        const span=Math.hypot((points[eye[0]].x-points[eye[1]].x)*width,(points[eye[0]].y-points[eye[1]].y)*height);
        if(span<8||!(visibleEyes(points,pixels,true)&(1<<side)))continue;
        const pupil=points[eye[2]];
        // A nose or fingernail can look like an eye after reflection. When the
        // unreflected views returned a location, the proposed pupil must agree.
        const observed=[view!(0),view!(.12)].filter((p):p is Point[]=>p!==null);
        const errors=observed.map(p=>Math.hypot((p[eye[2]].x-pupil.x)*width,(p[eye[2]].y-pupil.y)*height)/span);
        if(errors.length&&(Math.min(...errors)>.25||Math.max(...errors)>.50))continue;
        const hidden=await foregroundEyeMask(plane,[{...pupil,radius:.18*span/width}]).catch(()=>[true]);
        ensureActive(active);
        if(hidden[0])continue;
        return {width,height,meshes:[encode(points)],eyeVisibility:[128|4|(1<<side)]};
      }
    }
  }
  const closed=faces.map(()=>({bits:0,narrow:0}));
  const eyeVisibility=faces.map((face,i)=>visibleEyes(face.points,pixels,false,closed[i]));
  if(faces.length){
    const eyes=faces.flatMap(({points:p},i)=>[[468,33,133],[473,263,362]].map(([c,a,b])=>({
      ...p[c],radius:.18*Math.hypot(p[a].x-p[b].x,(p[a].y-p[b].y)*height/width),requireFaceSkin:!trimFlag&&closed[i].bits===3
    })));
    const hidden=await foregroundEyeMask(plane,eyes).catch(()=>null);
    ensureActive(active);
    if(hidden){
      hidden.forEach((occluded,i)=>{if(occluded)eyeVisibility[i>>1]&=~(1<<(i%2));});
      // A good pupil fit does not prove that the opposite nostril or lip
      // corner is exposed. A hand may cover all three at once. Retain the
      // verified eye and check the mouth independently of the pupil rescue.
      if(!trimFlag&&faces.length===1&&hidden[0]!==hidden[1]&&eyeVisibility[0]===(hidden[0]?2:1)){
        const p=faces[0].points,bit=eyeVisibility[0];
        const region=await matteViews(image,width,height).catch(()=>null);
        ensureActive(active);
        const second=region&&(region(.12)??region(.28));
        const lips=second?(await lowerFaceParts(plane,p,second))&64:0;
        ensureActive(active);
        eyeVisibility[0]=128|4|bit|lips;
      }
      if(!trimFlag&&faces.length===1&&eyeVisibility[0]===0&&hidden[0]!==hidden[1]){
        const side=hidden[0]?1:0,bit=1<<side,p=faces[0].points;
        if(closed[0].narrow&bit){
          const region=await matteViews(image,width,height);
          ensureActive(active);
          const [a,b,j]=side===0?[33,133,468]:[263,362,473];
          const dist=(p:Point,q:Point)=>Math.hypot((p.x-q.x)*width,(p.y-q.y)*height);
          const span=dist(p[a],p[b]);
          for(const pad of [0,.12,.28]){
            const second=region(pad);
            if(!second||[a,b,j].some(k=>dist(p[k],second[k])>.115*span))continue;
            // Do not require a second sclera threshold at a slightly shifted
            // center. Both corners and the pupil must fit the photographed lid,
            // including the vertical axis of the narrow aperture.
            if(dist(p[j],second[j])>.07*span)continue;
            const [upper,lower]=side===0?[159,145]:[386,374];
            if(dist(p[upper],second[upper])>.10*span||dist(p[lower],second[lower])>.10*span)continue;
            const veto=await foregroundEyeMask(plane,[{...eyes[side],requireFaceSkin:true}]).catch(()=>[true]);
            ensureActive(active);
            // A hand over the other eye may extend across the nasal bridge.
            // Only the lower lip region is tested for additional controls here.
            if(!veto[0])eyeVisibility[0]=128|4|bit|((await lowerFaceParts(plane,p,second))&64);
            ensureActive(active);
            break;
          }
        }
      }
      // Only a complete, unobstructed face with closed lids on both sides
      // supports editing other features without making its pupils available.
      if(!trimFlag)closed.forEach((c,i)=>{
        if(c.bits===3&&!hidden[2*i]&&!hidden[2*i+1])eyeVisibility[i]=32;
      });
    }else if(trimFlag)eyeVisibility[0]=0;
  }
  if(trimFlag){
    if(!eyeVisibility[0])return {width,height,meshes:[],eyeVisibility:[]};
    eyeVisibility[0]|=trimFlag;
  }
  if(readGroupCrop&&faces.length>1&&Math.max(width,height)>=1200){
    for(const [i,face] of faces.entries()){
      if(eyeVisibility[i]||face.width>=.22*Math.min(width,height))continue;
      const recovered=await refineGroupFace(face,width,height,readGroupCrop,active).catch(()=>null);
      ensureActive(active);
      if(recovered){face.points=recovered.points;eyeVisibility[i]=recovered.bits;}
    }
  }
  // A cheap screen for two broad dark areas only requests a second look.
  // The native pass confirms both lenses on a pristine frame before it can
  // restrict any edit. Never infer a covered pair from a single usable eye.
  const lensReview=faces.length===1&&eyeVisibility[0]===3&&needsLensReview(faces[0].points,pixels);
  return {width,height,meshes:faces.map(face=>encode(face.points)),eyeVisibility,rejectedMeshes,reviewBoxes,lensReview};
}

function needsLensReview(points:Point[], image:ImageData){
  const {width,height,data}=image;
  const span=Math.hypot((points[234].x-points[454].x)*width,(points[234].y-points[454].y)*height);
  if(span<62)return false;
  for(const iris of [468,473]){
    let dark=0;
    for(let j=-4;j<=4;j++)for(let i=-4;i<=4;i++){
      const x=Math.round(points[iris].x*width+i*.0225*span);
      const y=Math.round(points[iris].y*height+j*.0225*span);
      if(x<0||x>=width||y<0||y>=height)return false;
      const k=4*(y*width+x);
      if(77*data[k]+150*data[k+1]+29*data[k+2]<55*256)dark++;
    }
    if(dark<44)return false;
  }
  return true;
}

// Full-frame downsampling may erase a distant pupil. Re-run the ordinary
// photographic checks on a neutral original crop, then match the same face
// before adopting its landmarks in full-image coordinates.
async function refineGroupFace(face:Candidate,width:number,height:number,read:GroupCropReader,active:Active){
  const side=Math.min(Math.min(width,height),4.5*face.width),w=side/width,h=side/height;
  const {box,image}=await read({x:Math.min(1-w,Math.max(0,face.cx/width-.5*w)),
    y:Math.min(1-h,Math.max(0,face.cy/height-.42*h)),w,h});
  ensureActive(active);
  if(image.naturalWidth<=side*1.1)return null;
  const result=await detectPortraits(image,true,undefined,active);
  ensureActive(active);
  for(const [i,encoded] of result.meshes.entries()){
    const bits=result.eyeVisibility[i];
    if(!bits||bits>3&&bits!==32)continue;
    const bytes=Uint8Array.from(atob(encoded),s=>s.charCodeAt(0)),view=new DataView(bytes.buffer);
    const points=Array.from({length:478},(_,k)=>({x:box.x+box.w*view.getUint16(k*4,true)/65535,
      y:box.y+box.h*view.getUint16(k*4+2,true)/65535}));
    if([33,263,1,152,61,291].every(k=>Math.hypot((points[k].x-face.points[k].x)*width,
      (points[k].y-face.points[k].y)*height)<.15*face.width))return {points,bits};
  }
  return null;
}
