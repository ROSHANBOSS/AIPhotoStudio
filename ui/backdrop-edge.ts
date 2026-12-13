// Opt-in, ordinary 256 x 256 backdrop prediction. Never touch an existing mask.
export function refineBackdrop(base:Uint8Array,rgba:Uint8ClampedArray) {
  const side=256,step=(n:number)=>Math.max(0,Math.min(1,n));
  const out=base.slice(),ridge=new Uint8Array(base.length);
  for(let y=0;y<side;y++)for(let x=0;x<side;x++){
    const p=x+y*side;
    if(base[p]===255&&x>1&&y>1&&x<254&&y<254&&
       base[p-2]===255&&base[p+2]===255&&base[p-512]===255&&base[p+512]===255)continue;
    let n=0,r=0,g=0,b=0,square=0,fg=0,fr=0,fgreen=0,fb=0;
    for(let j=y-9;j<=y+9;j+=3)for(let i=x-9;i<=x+9;i+=3){
      if(i<0||i>=side||j<0||j>=side)continue;
      const u=i+j*side,h=u*4,a=base[u];
      if(a>250){
        n++;r+=rgba[h];g+=rgba[h+1];b+=rgba[h+2];
        square+=rgba[h]**2+rgba[h+1]**2+rgba[h+2]**2;
      }else if(a<5){
        fg++;fr+=rgba[h];fgreen+=rgba[h+1];fb+=rgba[h+2];
      }
    }
    if(n<5||fg<2)continue;
    r/=n;g/=n;b/=n;
    const sd=Math.sqrt(Math.max(0,(square/n-r*r-g*g-b*b)/3));
    const gap=Math.hypot(fr/fg-r,fgreen/fg-g,fb/fg-b)/Math.sqrt(3);
    const trust=step((26-sd)/13)*step((gap-35)/35);
    if(!trust)continue;
    const h=p*4,d=Math.hypot(rgba[h]-r,rgba[h+1]-g,rgba[h+2]-b)/Math.sqrt(3);
    // Keep narrow filaments that contrast with both flanks. The sign of
    // the colour difference does not assume a black or a white backdrop.
    if(x>1&&x<side-2&&y>1&&y<side-2&&d>6){
      const projection=(k:number)=>((rgba[h]-r)*(rgba[h]-rgba[k])+(rgba[h+1]-g)*(rgba[h+1]-rgba[k+1])+(rgba[h+2]-b)*(rgba[h+2]-rgba[k+2]))/(3*d);
      let peak=0;
      for(const offset of [8,side*8,(side-1)*8,(side+1)*8])
        peak=Math.max(peak,Math.min(projection(h-offset),projection(h+offset)));
      ridge[p]=Math.round(step((peak-3)/10)*255);
    }
    const near=step((Math.min(gap*.91,115)-d)/Math.max(10,Math.min(gap*.91,115)-38));
    out[p]=Math.round(base[p]+(255-base[p])*trust*near);
    // Thin fibres may already be missing in the prediction. Restore a
    // partial foreground only for a continuous ridge with background on
    // opposite flanks. The estimated coverage follows optical contrast.
    if(ridge[p]>70&&base[p]>115&&trust>.45){
      const weight=step((d-7)/Math.max(30,gap-7))*trust;
      let continuity=0;
      const diff=(k:number)=>Math.hypot(rgba[k]-r,rgba[k+1]-g,rgba[k+2]-b)/Math.sqrt(3);
      for(const step of [4,side*4,(side-1)*4,(side+1)*4]){
        const plus=diff(h+step),minus=diff(h-step);
        continuity=Math.max(continuity,Math.min(plus,minus));
      }
      if(continuity>Math.max(8,d*.49))out[p]=Math.min(out[p],255-Math.round(242*weight*ridge[p]/255));
    }
  }
  const expanded=out.slice();
  for(let p=side;p<base.length-side;p++){
    if(p%side===0||p%side===side-1||out[p]===255)continue;
    let n=0,m=0;
    for(const i of [p-1,p+1,p-side,p+side]){
      if(out[i]>=248&&out[i]>base[i]+3)n++;
      m=Math.max(m,out[i]-base[i]);
    }
    if(n>0)expanded[p]=Math.min(255,out[p]+Math.round(Math.min(255-out[p],m)*(.32+.11*n)));
  }
  for(let p=0;p<base.length;p++)if(ridge[p]&&expanded[p]>base[p])expanded[p]-=Math.round((expanded[p]-base[p])*ridge[p]/255);
  return expanded;
}
