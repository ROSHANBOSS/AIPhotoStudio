using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private sealed class StrandSession
        {
            internal string Id,Token,Hash;
            internal long Revision;
            internal BitmapSource Original;
            internal Dictionary<string,StrandRepair.Path> Paths=new Dictionary<string,StrandRepair.Path>();
        }
        private sealed class StrandChoice
        {
            public string key {get;set;}
            public int strength {get;set;}
            public int first {get;set;}
            public int last {get;set;}
            public LocalEdits.Mark[][] keep {get;set;}
        }
        private StrandSession strandSession;
        private long strandOpenOrder;
        private readonly object strandGate=new object();
        private async Task<object> StrandInput(Dictionary<string,object> args)
        {
            Selected(args);string id=TextOf(args,"id"),path=work.PathFor(id);
            long revision=Convert.ToInt64(args["revision"]),order=Interlocked.Increment(ref strandOpenOrder);
            var values=work.ValuesFor(id);
            string hash=work.OriginalHash(id);
            var mask=LocalEdits.ReadSet(values);
            if(mask.sourceHash!=null&&mask.sourceHash!=hash)throw new InvalidOperationException("原片已改变，请重新核对路径。");
            var photo=await Render(path,work.NeutralFor(id,path,revision),StrandRepair.TraceEdge);
            var frame=Map(await EncodePreview(photo));Selected(args);
            if(hash!=work.OriginalHash(id))throw new InvalidOperationException("原片已改变，请重新开启沿线修发。");
            var session=new StrandSession{Id=id,Revision=revision,Original=photo,Hash=hash,Token=Guid.NewGuid().ToString("N")};
            var list=new List<object>();
            foreach(var line in mask.strands??new StrandRepair.Path[0]){
                string key=Guid.NewGuid().ToString("N");session.Paths.Add(key,line);list.Add(new {key,path=line});
            }
            lock(strandGate){
                if(order!=Interlocked.Read(ref strandOpenOrder))throw new InvalidOperationException("原片视图已更新。");
                strandSession=session;
            }
            return new {image=frame["image"],width=photo.PixelWidth,height=photo.PixelHeight,token=session.Token,paths=list,hairColours=mask.hairColours??new HairColour.Edit[0]};
        }
        private StrandSession CheckStrand(Dictionary<string,object> args)
        {
            Selected(args);lock(strandGate){
                var s=strandSession;
                if(s==null||s.Id!=TextOf(args,"id")||s.Token!=TextOf(args,"token")||s.Revision!=Convert.ToInt64(args["revision"]))
                    throw new InvalidOperationException("发丝预览已过期，请重新开启。");
                return s;
            }
        }
        private object CloseStrand(Dictionary<string,object> args)
        {
            lock(strandGate)if(strandSession!=null&&strandSession.Token==TextOf(args,"token"))strandSession=null;
            return null;
        }
        private async Task<object> FindStrand(Dictionary<string,object> args)
        {
            var s=CheckStrand(args);
            if(args.ContainsKey("adjacent")&&Object.Equals(args["adjacent"],true)){
                var choices=StrandChoices(s,args);
                var active=Convert.ToInt32(args["active"]);
                var lines=await Task.Run(()=>StrandRepair.Neighbours(s.Original,choices,active,closing.Token));
                CheckStrand(args);
                var results=new List<object>();
                lock(strandGate){
                    // Repeated inspections of the same candidates must not consume
                    // the session's path budget. Edges/strength/keeps live in choices.
                    foreach(var line in lines){
                        string existing=s.Paths.FirstOrDefault(v=>StrandRepair.SameTrace(v.Value,line)).Key;
                        if(existing==null){
                            if(s.Paths.Count>=96)throw new InvalidOperationException("本次候选过多，请重新开启修发。");
                            existing=Guid.NewGuid().ToString("N");s.Paths.Add(existing,line);
                        }
                        results.Add(new {key=existing,path=line});
                    }
                }
                return results;
            }
            var seed=Json().ConvertToType<LocalEdits.Mark[]>(args["seed"]);
            StrandRepair.Path path;
            if(args.ContainsKey("correct")){
                var edit=Json().ConvertToType<StrandChoice>(args["correct"]);
                StrandRepair.Path original;
                lock(strandGate)if(edit==null||String.IsNullOrEmpty(edit.key)||!s.Paths.TryGetValue(edit.key,out original))
                    throw new InvalidOperationException("请选择当前发丝。");
                path=StrandRepair.Correct(original,edit.first,edit.last,seed,s.Original.PixelWidth,s.Original.PixelHeight);
                path.keep=edit.keep;path.strength=edit.strength;StrandRepair.Validate(new[]{path});
            }else path=await Task.Run(()=>StrandRepair.Trace(s.Original,seed,closing.Token));
            CheckStrand(args);string key=Guid.NewGuid().ToString("N");
            lock(strandGate){
                if(s.Paths.Count>=96)throw new InvalidOperationException("本次候选过多，请重新开启修发。");
                s.Paths.Add(key,path);
            }
            return new {key,path};
        }
        private StrandRepair.Path[] StrandChoices(StrandSession s,Dictionary<string,object> args)
        {
            var edits=Json().ConvertToType<StrandChoice[]>(args["items"]);
            if(edits==null||edits.Length>StrandRepair.MaxPaths||edits.Any(e=>e==null)||edits.Select(e=>e.key).Distinct().Count()!=edits.Length)
                throw new ArgumentException("发丝列表不完整。");
            var result=new List<StrandRepair.Path>();
            lock(strandGate)foreach(var e in edits){
                StrandRepair.Path original;
                if(String.IsNullOrEmpty(e.key)||!s.Paths.TryGetValue(e.key,out original)||e.first<0||e.last>=original.points.Length||e.last<=e.first)
                    throw new ArgumentException("请选择当前照片上的有效线段。");
                var line=original.Copy();line.points=line.points.Skip(e.first).Take(e.last-e.first+1).ToArray();line.strength=e.strength;line.keep=e.keep;
                result.Add(line);
            }
            var paths=result.ToArray();StrandRepair.Validate(paths);return paths;
        }
        private async Task<object> PreviewStrand(Dictionary<string,object> args)
        {
            var s=CheckStrand(args);var paths=StrandChoices(s,args);
            if(paths.Length==0)return null;
            var rect=StrandRepair.Bounds(s.Original,paths);
            bool range=args.ContainsKey("range")&&Object.Equals(args["range"],true);
            int active=range?Convert.ToInt32(args["active"]):-1;
            if(range&&(active<0||active>=paths.Length))throw new ArgumentException("请选择当前发丝。");
            var result=await Task.Run<object>(()=> {
                if(range)paths[active].strength=0;
                var first=EncodeFrame(StrandRepair.Patch(s.Original,paths,rect,closing.Token),false,closing.Token);
                string high=null;
                if(range){
                    paths[active].strength=100;
                    high=(string)EncodeFrame(StrandRepair.Patch(s.Original,paths,rect,closing.Token),false,closing.Token)["image"];
                }
                return new {x=rect.X,y=rect.Y,w=rect.Width,h=rect.Height,image=first["image"],high};
            });
            CheckStrand(args);return result;
        }
        private object SaveStrand(Dictionary<string,object> args)
        {
            var s=CheckStrand(args);var paths=StrandChoices(s,args);
            if(s.Hash!=work.OriginalHash(s.Id))throw new InvalidOperationException("原片已改变，请重新核对发丝。");
            var set=LocalEdits.ReadSet(work.ValuesFor(s.Id));set.strands=paths.Length==0?null:paths;
            var saved=CommitPatch(args,LocalEdits.SaveSet(set,s.Hash),"沿线修发 · "+paths.Length+" 根");
            CloseStrand(args);return saved;
        }
    }
}
