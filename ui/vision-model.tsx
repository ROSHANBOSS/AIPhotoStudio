import React,{useEffect,useState} from 'react';
import {loadPortraitModel} from './portrait-detector';
import {loadBodyModel} from './body-detector';
import {invoke} from './model';

type State={status:'checking'|'ready'|'missing'|'failed';file?:string};
export function VisionModelStatus({body=false,onReady}:{body?:boolean;onReady:(ready:boolean)=>void}){
  const [attempt,setAttempt]=useState(0),[state,setState]=useState<State>({status:'checking'});
  useEffect(()=>{
    let live=true;
    setState({status:'checking'});onReady(false);
    void (async()=>{
      try{
        const missing=await invoke<string|null>('visionModelFiles',{body}).catch(()=>null);
        if(!live)return;
        if(missing){setState({status:'missing',file:missing});return;}
        await (body?Promise.all([loadBodyModel(),loadPortraitModel()]):loadPortraitModel());
        if(live){setState({status:'ready'});onReady(true);}
      }catch{
        const files=['vision_bundle.mjs',...(body?['pose_landmarker_lite.task']:[]),'face_landmarker.task',
          'wasm/vision_wasm_internal.js','wasm/vision_wasm_internal.wasm'];
        let missing:string|undefined;
        for(const file of files){
          try{const r=await fetch(new URL('./BodyVision/'+file,document.baseURI),{method:'HEAD',cache:'no-store'});if(r.status===404){missing=file;break;}}catch{/* Report a load error if the host cannot answer. */}
        }
        if(live)setState(missing?{status:'missing',file:missing}:{status:'failed'});
      }
    })();
    return ()=>{live=false;};
  },[body,attempt,onReady]);
  return <div className="body-scope" role="status">
    {state.status==='ready'?'本机模型已就绪':state.status==='checking'?'正在检查本机模型…':<>{state.status==='missing'?'缺少本机模型文件':'本机模型加载失败'}
      <p>{state.file&&<code>ui/BodyVision/{state.file} </code>}{state.file&&/\.(?:task|tflite)$/.test(state.file)
        ?'请按程序目录中 MODEL-DOWNLOADS.txt 的地址下载所需模型，再放入上述位置。':'请核对免安装包是否完整解压到同一目录。'}</p>
      <p>{body?'可继续手调已定位的身体，或打开蒙版手绘。':'可使用手动补选人脸或手绘蒙版。'}</p>
      <button className="text-button" type="button" onClick={()=>setAttempt(n=>n+1)}>重新检查模型</button></>}
  </div>;
}
