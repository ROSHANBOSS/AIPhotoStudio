using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private sealed class SpotTicket
        {
            internal string Id,Token,Geometry,Previewed;
            internal long Revision,PreviewOrder;
            internal int Face;
            internal int Width,Height;
            internal double[] Circle;
            internal PortraitSpot[] Candidates;
        }
        private readonly object spotGate=new object();
        private long spotOrder;
        private SpotTicket currentSpot;
        private async Task<object> FindPortraitSpots(Dictionary<string,object> args)
        {
            var doc=Selected(args);string id=TextOf(args,"id");
            var values=work.ValuesFor(id);int index=PortraitIndex(args,values);
            var scene=PortraitAssets.Resolve(values);
            if(scene==null||index<0)throw new InvalidOperationException("请先识别并选择要检查的人脸。");
            long order=Interlocked.Increment(ref spotOrder);
            lock(spotGate)currentSpot=null;
            string path=work.PathFor(id);
            await Task.Run(()=>PortraitAssets.ValidateFile(path,values,true));
            BitmapSource image;
            await renderSlots.WaitAsync(closing.Token);
            try{image=await Task.Run(()=>Imaging.PortraitSearchImage(path,values,closing.Token));}
            finally{renderSlots.Release();}
            string region=args.ContainsKey("region")?TextOf(args,"region"):"all";
            double[] circle=null;
            if(region=="circle"){
                var raw=args.ContainsKey("circle")?args["circle"] as IEnumerable:null;
                if(raw==null||raw is string)throw new ArgumentException("请在原图上圈出查找范围。");
                circle=raw.Cast<object>().Select(StudioWorkspace.Number).ToArray();
            }
            var candidates=await Task.Run(()=>circle==null?PortraitSpots.FindRegion(image,scene,index,region,closing.Token):
                PortraitSpots.FindCircle(image,scene,index,circle,closing.Token));
            var frame=Map(await EncodePreview(image));
            await Task.Run(()=>PortraitAssets.ValidateFile(path,values,true));
            Selected(args);
            var ticket=new SpotTicket{Id=id,Geometry=PortraitAssets.Hash(values),Revision=Convert.ToInt64(doc["revision"]),
                Token=Guid.NewGuid().ToString("N"),Face=index,Candidates=candidates,Circle=circle,Width=image.PixelWidth,Height=image.PixelHeight};
            lock(spotGate){
                if(order!=Interlocked.Read(ref spotOrder))throw new InvalidOperationException("已经开始检查另一张脸。");
                currentSpot=ticket;
            }
            return new {token=ticket.Token,points=candidates,keep=scene.KeepMarks.Where(p=>p.face==index),image=frame["image"],width=image.PixelWidth,height=image.PixelHeight,box=scene.Faces[index].Box};
        }
        private SpotTicket SpotSelection(Dictionary<string,object> args,out int[] chosen)
        {
            Selected(args);
            SpotTicket ticket;
            lock(spotGate)ticket=currentSpot;
            string id=TextOf(args,"id");var values=work.ValuesFor(id);
            if(ticket==null||ticket.Token!=TextOf(args,"token")||ticket.Id!=id||ticket.Revision!=Convert.ToInt64(args["revision"])||
                !Object.Equals(args["faceIndex"],ticket.Face)||ticket.Geometry!=PortraitAssets.Hash(values))
                throw new InvalidOperationException("小瑕疵候选已过期，请重新查找。");
            var raw=args["selected"] as IEnumerable;
            if(raw==null||raw is string)throw new ArgumentException("请选择要修复的小点。");
            var ids=new HashSet<int>();
            foreach(object value in raw){
                if(!(value is int)||(int)value<0||(int)value>=ticket.Candidates.Length||!ids.Add((int)value))
                    throw new ArgumentException("选择中包含无效的候选点。");
            }
            chosen=ids.OrderBy(i=>i).ToArray();
            PortraitAssets.ValidateFile(work.PathFor(id),values,true);
            return ticket;
        }
        private static PortraitSpot[] DraftMarks(Dictionary<string,object> args,string field,SpotTicket ticket)
        {
            if(!args.ContainsKey(field))return new PortraitSpot[0];
            var raw=args[field] as IEnumerable;
            if(raw==null||raw is string)throw new ArgumentException("标记格式无效。");
            var result=new List<PortraitSpot>();
            foreach(var item in raw){
                var d=item as IDictionary<string,object>;
                if(result.Count>=96||d==null||!d.ContainsKey("x")||!d.ContainsKey("y")||!d.ContainsKey("radius"))throw new ArgumentException("标记数量或格式无效。");
                var p=new PortraitSpot{face=ticket.Face,x=StudioWorkspace.Number(d["x"]),y=StudioWorkspace.Number(d["y"]),radius=StudioWorkspace.Number(d["radius"])};
                if(!(p.x>=0&&p.x<=1&&p.y>=0&&p.y<=1&&p.radius>0&&p.radius<=.1))throw new ArgumentException("标记超出原图。");
                result.Add(p);
            }
            return result.ToArray();
        }
        private Dictionary<string,double> SpotPatch(Dictionary<string,object> args,SpotTicket t,int[] ids,PersonDetectionDraft draft)
        {
            var values=work.ValuesFor(t.Id);var scene=PortraitAssets.Resolve(values);
            if(args.ContainsKey("strength")&&!(args["strength"] is int)||args.ContainsKey("deep")&&!(args["deep"] is bool))throw new ArgumentException("点修设置无效。");
            int strength=args.ContainsKey("strength")?(int)args["strength"]:100;
            bool deep=args.ContainsKey("deep")&&Object.Equals(args["deep"],true);
            bool edgeBlend=args.ContainsKey("edgeBlend")&&Object.Equals(args["edgeBlend"],true);
            bool preserveDetail=args.ContainsKey("preserveDetail")&&Object.Equals(args["preserveDetail"],true);
            if(args.ContainsKey("preserveDetail")&&!(args["preserveDetail"] is bool)||preserveDetail&&!edgeBlend)
                throw new ArgumentException("保留斑内皮纹需要选择沿斑缘融合。");
            if(args.ContainsKey("edgeBlend")&&!(args["edgeBlend"] is bool)||edgeBlend&&!deep)
                throw new ArgumentException("沿斑缘融合需要选择定点深斑强修。");
            if(strength<0||strength>100)throw new ArgumentException("点修强度超出范围。");
            var manual=DraftMarks(args,"manual",t);
            var keep=DraftMarks(args,"keep",t);
            foreach(var p in manual){
                p.Edge=!PortraitSpots.Safe(scene,p,t.Width,t.Height);
                if(deep&&t.Circle!=null&&!PortraitSpots.Safe(scene,p,t.Width,t.Height))
                    PortraitSpots.FitManualLip(p,t.Candidates,scene,t.Width,t.Height);
            }
            if(ids.Length+manual.Length+keep.Length==0)throw new InvalidOperationException("请至少选择一处候选点。");
            if(manual.Any(p=>!deep||t.Circle==null||!PortraitSpots.CircleFootprint(t.Circle,p,t.Width,t.Height)||
                !PortraitSpots.Safe(scene,p,t.Width,t.Height)||!scene.Faces[t.Face].SpotArea.Value.OutsideOrbits(p.x,p.y)))
                throw new ArgumentException("请把强修笔圈完整放在圈选区内的皮肤上。");
            if(strength==0&&keep.Length==0)return values.Where(p=>p.Key.StartsWith("portrait_ref",StringComparison.Ordinal)).ToDictionary(p=>p.Key,p=>p.Value);
            var selected=strength==0?new PortraitSpot[0]:ids.Select(i=>t.Candidates[i]).Concat(manual).Select(p=>p.Adjusted(strength,deep)).ToArray();
            if(edgeBlend)foreach(var point in selected){point.EdgeBlend=true;point.PreserveDetail=preserveDetail;}
            return PortraitAssets.WriteEdits(values,scene.Spots.Concat(selected).ToArray(),scene.KeepMarks.Concat(keep).ToArray(),draft);
        }
        private async Task<object> PreviewPortraitSpots(Dictionary<string,object> args)
        {
            int[] ids;var ticket=SpotSelection(args,out ids);long sequence;
            if(args.ContainsKey("before")&&Object.Equals(args["before"],true))
                return await RenderPreview(work.PathFor(ticket.Id),FrameGeometry.SourceValues(work.ValuesFor(ticket.Id)),1200,false,null,ticket.Id,false,new PortraitSpot[0]);
            bool displayOnly=args.ContainsKey("displayOnly")&&Object.Equals(args["displayOnly"],true);
            sequence=0;
            if(!displayOnly)lock(spotGate){sequence=++ticket.PreviewOrder;ticket.Previewed=null;}
            var draft=new PersonDetectionDraft();var patch=SpotPatch(args,ticket,ids,draft);
            var values=FrameGeometry.SourceValues(work.ValuesFor(ticket.Id));foreach(var p in patch)values[p.Key]=p.Value;
            var previous=PortraitAssets.SpotPreviewDraft.Value;object image;
            try{
                PortraitAssets.SpotPreviewDraft.Value=draft;
                image=await RenderPreview(work.PathFor(ticket.Id),values,1200,false,null,ticket.Id,false,new PortraitSpot[0]);
            }finally{PortraitAssets.SpotPreviewDraft.Value=previous;}
            Selected(args);
            lock(spotGate){
                if(currentSpot!=ticket||(!displayOnly&&ticket.PreviewOrder!=sequence))throw new InvalidOperationException("点修预览已更新。");
                if(!displayOnly)ticket.Previewed=PortraitAssets.Hash(patch);
            }
            return image;
        }
        private object CancelPortraitSpots(Dictionary<string,object> args)
        {
            lock(spotGate){
                if(currentSpot!=null&&currentSpot.Token==TextOf(args,"token")&&currentSpot.Id==TextOf(args,"id"))currentSpot=null;
            }
            return null;
        }
        private object SavePortraitSpots(Dictionary<string,object> args)
        {
            int[] ids;var ticket=SpotSelection(args,out ids);
            lock(spotGate){
                var draft=new PersonDetectionDraft();var patch=SpotPatch(args,ticket,ids,draft);
                if(currentSpot!=ticket||ticket.Previewed!=PortraitAssets.Hash(patch))throw new InvalidOperationException("请先预览本次勾选的小瑕疵。");
                if(PortraitAssets.Hash(work.ValuesFor(ticket.Id))==PortraitAssets.Hash(patch)){currentSpot=null;return Snapshot();}
                draft.StoreSelected(patch);
                int count=ids.Length+DraftMarks(args,"manual",ticket).Length;
                bool keepOnly=(args.ContainsKey("strength")&&(int)args["strength"]==0)||count==0;
                var saved=CommitPatch(args,patch,"人脸 "+(ticket.Face+1)+(keepOnly?" · 保留痣和雀斑":" · 修复 "+count+" 处小瑕疵"));
                currentSpot=null;return saved;
            }
        }
    }
}
