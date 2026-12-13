import {loadFaceSkinReader,MaskBox} from './mask-detector';

type Observed=MaskBox&{confidence:number;context:boolean;view:MaskBox};
const smallPhotoScans=new WeakMap<HTMLImageElement,Map<string,Observed[]>>();
const unit=(v:number)=>Math.max(0,Math.min(1,v));
const center=(b:MaskBox)=>({x:b.x+b.w/2,y:b.y+b.h/2});
function agreement(a:MaskBox,b:MaskBox){
  const iw=Math.max(0,Math.min(a.x+a.w,b.x+b.w)-Math.max(a.x,b.x));
  const ih=Math.max(0,Math.min(a.y+a.h,b.y+b.h)-Math.max(a.y,b.y));
  const union=a.w*a.h+b.w*b.h-iw*ih;
  return union>0?iw*ih/union:0;
}

// A connected patch of facial skin can locate a visible cheek or profile even when the
// landmark model cannot see both eyes. Hair and clothing are separate output classes.
function regions(skin:Float32Array,hair:Float32Array,clothes:Float32Array,width:number,height:number,view:MaskBox,iw:number,ih:number):Observed[]{
  const seen=new Uint8Array(skin.length),pending=new Int32Array(skin.length),boxes:Observed[]=[];
  for(let first=0;first<skin.length;first++){
    if(seen[first]||skin[first]<.67)continue;
    let from=0,to=1;pending[0]=first;seen[first]=1;
    let x0=width,x1=0,y0=height,y1=0,total=0;
    while(from<to){
      const i=pending[from++],x=i%width,y=Math.floor(i/width);
      x0=Math.min(x0,x);x1=Math.max(x1,x+1);y0=Math.min(y0,y);y1=Math.max(y1,y+1);total+=skin[i];
      if(x>0)add(i-1);if(x+1<width)add(i+1);if(y>0)add(i-width);if(y+1<height)add(i+width);
    }
    function add(i:number){if(!seen[i]&&skin[i]>=.67){seen[i]=1;pending[to++]=i;}}
    const dx=x1-x0,dy=y1-y0;
    if(to<25||total/to<.77||to/(dx*dy)<.24)continue;
    if((x0<=1&&view.x>.001)||(y0<=1&&view.y>.001)||(x1>=width-1&&view.x+view.w<.999)||(y1>=height-1&&view.y+view.h<.999))continue;
    const w=dx/width*view.w,h=dy/height*view.h,aspect=w*iw/(h*ih);
    if(aspect<.36||aspect>2.05||w*iw<9||h*ih<10)continue;
    let nearHair=0,nearClothes=0;
    for(let y=Math.max(0,y0-Math.ceil(dy*.65));y<Math.min(height,y1+Math.ceil(dy*.8));y++){
      for(let x=Math.max(0,x0-Math.ceil(dx*.55));x<Math.min(width,x1+Math.ceil(dx*.55));x++){
        const i=y*width+x;if(hair[i]>.68)nearHair++;if(y>=y0+dy*.33&&clothes[i]>.68)nearClothes++;
      }
    }
    boxes.push({x:view.x+x0/width*view.w,y:view.y+y0/height*view.h,w,h,view,confidence:total/to,
      context:nearHair>Math.max(5,to*.06)&&nearClothes>Math.max(5,to*.065)});
  }
  return boxes;
}

// Only propose an editable outline. Inferred points beyond the photographed frame must
// never become eye/nose landmarks or unlock face reshaping.
export async function findProfileOutlines(image:HTMLImageElement,alive:()=>boolean=()=>true,fullSearch=true):Promise<MaskBox[]>{
  const iw=image.naturalWidth,ih=image.naturalHeight,short=Math.min(iw,ih);
  if(short<96)return [];
  const canvas=document.createElement('canvas');
  canvas.width=canvas.height=192;
  const context=canvas.getContext('2d');if(!context)return [];
  // A uniform frame contains no locatable outline. Avoid opening the optional
  // segmentation model on blank imports; even dim visible edges should still be scanned.
  context.drawImage(image,0,0,192,192);
  const sample=context.getImageData(0,0,192,192).data;
  let varies=false;
  for(let i=4;i<sample.length;i+=4){
    if(sample[i]!==sample[0]||sample[i+1]!==sample[1]||sample[i+2]!==sample[2]){varies=true;break;}
  }
  if(!varies||!alive())return [];
  const reader=await loadFaceSkinReader();
  const observations=smallPhotoScans.get(image)??new Map<string,Observed[]>();
  if(short<256)smallPhotoScans.set(image,observations);
  const scan=(b:MaskBox)=>{
    const key=JSON.stringify(b),cached=observations.get(key);
    if(cached)return cached;
    context.drawImage(image,b.x*iw,b.y*ih,b.w*iw,b.h*ih,0,0,192,192);
    let found:Observed[]=[];
    reader(canvas,(skin,hair,clothes,w,h)=>{found=regions(skin,hair,clothes,w,h,b,iw,ih);});
    observations.set(key,found);
    return found;
  };
  const centered=(x:number,y:number,side:number)=>{
    const w=Math.min(1,side/iw),h=Math.min(1,side/ih);
    return {x:Math.max(0,Math.min(1-w,x-w/2)),y:Math.max(0,Math.min(1-h,y-h/2)),w,h};
  };
  const pause=()=>new Promise<void>(resolve=>setTimeout(resolve,0));
  const seeds:Observed[]=[];
  const contextRegions:Observed[]=[];
  const offer=(b:Observed)=>{
    if(b.context)contextRegions.push(b);
    const match=seeds.findIndex(old=>agreement(old,b)>.38);
    if(match<0)seeds.push(b);
    else if((b.context&&!seeds[match].context)||(b.context===seeds[match].context&&b.confidence>seeds[match].confidence))seeds[match]=b;
  };
  // On small inputs the finest tiles enlarge fewer than 118 original pixels.
  // Keep these available in the explicit missing-profile search.
  const scales=!fullSearch&&short<256?[1.7,.8]:[1.7,.8,.46];
  for(const frac of scales){
    const w=Math.min(1,short*frac/iw),h=Math.min(1,short*frac/ih);
    const cols=Math.min(8,1+Math.ceil((1-w)/(.75*w))),rows=Math.min(8,1+Math.ceil((1-h)/(.75*h)));
    for(let row=0;row<rows;row++)for(let col=0;col<cols;col++){
      await pause();if(!alive())return [];
      scan({x:(1-w)*col/Math.max(1,cols-1),y:(1-h)*row/Math.max(1,rows-1),w,h}).forEach(offer);
    }
  }
  seeds.sort((a,b)=>Number(b.context)-Number(a.context)||b.confidence-a.confidence);
  const verified:MaskBox[]=[];
  for(const seed of seeds.slice(0,8)){
    const c=center(seed),diam=Math.max(seed.w*iw,seed.h*ih);
    const support:Observed[]=[];
    const views=new Set([JSON.stringify(seed.view)]);
    for(const factor of [3.25,5]){
      await pause();if(!alive())return [];
      const view=centered(c.x,c.y,Math.max(60,diam*factor)),key=JSON.stringify(view);
      if(views.has(key))continue;views.add(key);
      const best=scan(view).filter(b=>agreement(seed,b)>.3).sort((a,b)=>agreement(seed,b)-agreement(seed,a))[0];
      if(best)support.push(best);
    }
    if(!support.length||(!seed.context&&!support.some(b=>b.context))||
      (support.length===1&&(!seed.context||!support[0].context)))continue;
    // A cheek split by glasses can form a smaller patch than the visible face.
    // Prefer a fuller matching extent only when it overlaps the verified area
    // and has independent hair and clothing support of its own.
    const extent=[seed,...support].sort((a,b)=>b.w*b.h-a.w*a.h)[0];
    const b=contextRegions.reduce((best,other)=>{
      const area=other.w*other.h;
      return area>best.w*best.h&&area<2*extent.w*extent.h&&agreement(other,extent)>.5?other:best;
    },extent);
    const x=unit(b.x-b.w*.06),y=unit(b.y-b.h*.12);
    const box={x,y,w:unit(b.x+b.w*1.06)-x,h:unit(b.y+b.h*1.05)-y};
    const duplicate=verified.findIndex(other=>agreement(box,other)>.25);
    if(duplicate<0)verified.push(box);else if(box.w*box.h>verified[duplicate].w*verified[duplicate].h)verified[duplicate]=box;
  }
  return verified.sort((a,b)=>a.x-b.x);
}
