import {useEffect,useRef,useState} from 'react';
import {invoke,messageOf} from './model';

export type WriteDraft=(id:string,kind:string,data:unknown|null)=>void;
export type DraftView={x:number;y:number;zoom:number;fit:boolean;width:number;height:number;source:boolean};
export function draftLabel(kind:string){
  if(kind==='privacy')return '隐私遮挡';
  if(kind==='crop')return '裁切';
  return kind==='brush-structure'?'修复笔迹':'手绘笔迹'+(kind==='brush-0'?'':' · 蒙版 '+kind.slice(6));
}
export function useEditingDrafts(report:(message:string,error:boolean)=>void){
  const pending=useRef(new Set<string>()),loaded=useRef(new Set<string>()),enabled=useRef(false);
  type Job={id:string;kind:string;content:string};
  const queue=useRef(new Map<string,Job>()),running=useRef(new Map<string,Promise<void>>()),failed=useRef(new Map<string,string>());
  const [recovered,setRecovered]=useState<string[]>([]);
  const [,refresh]=useState(0);
  const views=useRef(new Map<string,DraftView>()),bodies=useRef(new Map<string,unknown>()),timers=useRef(new Map<string,number>());
  function flushView(key:string){
    window.clearTimeout(timers.current.get(key));timers.current.delete(key);
    const data=bodies.current.get(key);
    if(data){const split=key.indexOf('/');write(key.slice(0,split),key.slice(split+1),data);}
  }
  function rememberView(key:string,view:DraftView){
    if(!key||recovered.includes(key)||JSON.stringify(views.current.get(key))===JSON.stringify(view))return;
    views.current.set(key,view);
    if(bodies.current.has(key)){
      window.clearTimeout(timers.current.get(key));
      timers.current.set(key,window.setTimeout(()=>flushView(key),250));
    }
  }
  function begin(index?:string[]){
    enabled.current=Array.isArray(index);
    pending.current=new Set(index??[]);loaded.current.clear();setRecovered(index??[]);
  }
  const acknowledge=(key:string)=>setRecovered(list=>list.filter(item=>item!==key));
  const write:WriteDraft=(id,kind,data)=>{
    if(!enabled.current)return;
    const key=id+'/'+kind;
    if(data!==null)pending.current.add(key);
    loaded.current.add(key);refresh(n=>n+1);
    window.clearTimeout(timers.current.get(key));timers.current.delete(key);
    if(data===null){bodies.current.delete(key);views.current.delete(key);}else bodies.current.set(key,data);
    const view=views.current.get(key);
    queue.current.set(key,{id,kind,content:data===null?'':JSON.stringify(view?{...data as object,workspaceView:view}:data)});
    failed.current.delete(key);
    void drain(key);
  };
  function drain(key:string){
    const active=running.current.get(key);
    if(active)return active;
    const task=(async()=>{
      while(queue.current.has(key)){
        const job=queue.current.get(key)!;
        try{await invoke('draftWrite',job);}
        catch(e){
          failed.current.set(key,messageOf(e));report('草稿写入图库失败：'+messageOf(e),true);break;
        }
        if(queue.current.get(key)===job){
          queue.current.delete(key);
          if(!job.content){pending.current.delete(key);acknowledge(key);}
        }
      }
    })().finally(()=>{running.current.delete(key);refresh(n=>n+1);});
    running.current.set(key,task);return task;
  }
  async function retry(){
    failed.current.clear();refresh(n=>n+1);
    await Promise.all([...queue.current.keys()].map(drain));
    return queue.current.size===0;
  }
  useEffect(()=>{
    const close=async(ticket:string)=>{
      for(const key of [...timers.current.keys()])flushView(key);
      await Promise.all([...running.current.values()]);
      await invoke('draftCloseResult',{ticket,allow:queue.current.size===0});
    };
    const target=window as Window & {aiphotoCloseDrafts?:typeof close};
    target.aiphotoCloseDrafts=close;
    return ()=>{delete target.aiphotoCloseDrafts;};
  },[]);
  async function load(id:string|null,restore:(kind:string,data:unknown)=>void){
    if(!id)return;
    for(const key of pending.current){
      if(!key.startsWith(id+'/')||loaded.current.has(key))continue;
      const kind=key.slice(id.length+1),raw=await invoke<string|null>('draftRead',{id,kind});
      if(raw){const data=JSON.parse(raw),view=data.workspaceView;delete data.workspaceView;
        if(view&&[view.x,view.y,view.zoom,view.width,view.height].every(Number.isFinite)&&view.zoom>0)views.current.set(key,view);
        bodies.current.set(key,data);restore(kind,data);}
      else {pending.current.delete(key);acknowledge(key);}
      loaded.current.add(key);
    }
  }
  function privacy(ids?:string[]){
    if(ids)return ids.find(id=>pending.current.has(id+'/privacy'));
    for(const key of pending.current)if(key.endsWith('/privacy'))return key.slice(0,-8);
  }
  return {begin,load,write,privacy,recovered,acknowledge,retry,rememberView,viewFor:(key:string)=>views.current.get(key),keys:[...pending.current],
    writing:running.current.size>0,failures:[...failed.current].map(([key,error])=>({key,error})),
    unsaved:()=>queue.current.size>0,has:(id:string)=>Array.from(pending.current).some(key=>key.startsWith(id+'/'))};
}
