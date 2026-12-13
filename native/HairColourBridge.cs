using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private object SampleHairColour(Dictionary<string,object> args)
        {
            var s=CheckStrand(args);
            return HairColour.Sample(s.Original,Convert.ToDouble(args["x"]),Convert.ToDouble(args["y"]));
        }
        private HairColour.Edit[] ColourChoices(StrandSession session,Dictionary<string,object> args)
        {
            var edits=Json().ConvertToType<HairColour.Edit[]>(args["items"]);
            if(edits==null)throw new ArgumentException("局部发色的取样或笔迹无效。");
            HairColour.Validate(edits);
            foreach(var e in edits){
                e.root=HairColour.Sample(session.Original,e.root.x,e.root.y);
                e.tip=e.Mode=="white"?HairColour.WhiteTarget(session.Original,e.points):HairColour.Sample(session.Original,e.tip.x,e.tip.y);
            }
            return edits;
        }
        private async Task<object> PreviewHairColour(Dictionary<string,object> args)
        {
            var s=CheckStrand(args);var edits=ColourChoices(s,args);
            if(edits.Length==0)return null;
            var box=HairColour.Bounds(edits,s.Original.PixelWidth,s.Original.PixelHeight);
            var image=await Task.Run(()=>EncodeFrame(HairColour.Apply(s.Original,edits,true,closing.Token),false,closing.Token));
            CheckStrand(args);return new{x=box.X,y=box.Y,w=box.Width,h=box.Height,image=image["image"]};
        }
        private object SaveHairColour(Dictionary<string,object> args)
        {
            var s=CheckStrand(args);var edits=ColourChoices(s,args);
            if(s.Hash!=work.OriginalHash(s.Id))throw new InvalidOperationException("原片已改变，请重新取色。");
            var set=LocalEdits.ReadSet(work.ValuesFor(s.Id));set.hairColours=edits.Length>0?edits:null;
            var snapshot=CommitPatch(args,LocalEdits.SaveSet(set,s.Hash),"局部发色 · "+edits.Length);
            CloseStrand(args);return snapshot;
        }
    }
}
