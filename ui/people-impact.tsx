import React,{useEffect,useRef,useState} from 'react';
import {Preview} from './model';
import {usePreview} from './preview';

export function PeopleImpact({id,revision,edge,space,clipping,preview}:{id:string;revision:number;edge:number;space:'default'|'source'|'output';clipping:number;preview:Preview|null}){
  const base=usePreview(id,revision,undefined,false,edge,undefined,undefined,false,0,space,'',undefined,clipping);
  const canvas=useRef<HTMLCanvasElement>(null),[error,setError]=useState(false);
  useEffect(()=>{
    let live=true;const out=canvas.current;if(!out)return;
    out.width=1;out.height=1;setError(false);
    if(!base.ready||!base.image||!preview)return;
    const read=async(frame:Preview)=>{
      const img=new Image();img.crossOrigin="anonymous";img.src=frame.image;await img.decode();
      const buffer=document.createElement('canvas');buffer.width=img.naturalWidth;buffer.height=img.naturalHeight;
      const ctx=buffer.getContext('2d')!;ctx.drawImage(img,0,0);return ctx.getImageData(0,0,buffer.width,buffer.height);
    };
    void Promise.all([read(base.image),read(preview)]).then(([a,b])=>{
      if(!live||a.width!==b.width||a.height!==b.height)return;
      const pixels=b.data,previous=a.data;
      for(let i=0;i<pixels.length;i+=4){
        const changed=previous[i]!==pixels[i]||previous[i+1]!==pixels[i+1]||previous[i+2]!==pixels[i+2]||previous[i+3]!==pixels[i+3];
        pixels[i]=32;pixels[i+1]=223;pixels[i+2]=209;pixels[i+3]=changed?105:0;
      }
      out.width=b.width;out.height=b.height;out.getContext('2d')!.putImageData(b,0,0);
    }).catch(()=>{
      if(!live)return;
      if(base.image?.image.startsWith('https://preview.aiphoto.invalid/_overview/'))base.fallback();
      else setError(true);
    });
    return ()=>{live=false;};
  },[base.ready,base.image,preview]);
  return <><canvas ref={canvas} role="img" aria-label="当前提案改变的像素" style={{position:'absolute',inset:0,width:'100%',height:'100%',pointerEvents:'none'}}/>
    {(error||base.error)&&<span role="status" className="state-pill">无法显示影响范围</span>}</>;
}
