using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace AIPhotoStudio
{
    public static partial class LocalEdits
    {
        internal sealed class MaskCombination
        {
            public string first {get;set;}
            public string second {get;set;}
            public string operation {get;set;}
            internal MaskCombination Copy(){return (MaskCombination)MemberwiseClone();}
        }

        internal static int OperandSlot(MaskSet set,string id)
        {
            if(id!=null&&id==set.primaryId&&set.primaryName!=null)return 0;
            var found=set.layers.FirstOrDefault(l=>l.id==id);
            if(found==null)throw new InvalidDataException("找不到组合蒙版引用的选区。");
            return found.slot;
        }
        private static bool UsesRangeOperand(MaskSet set,int slot)
        {
            if(slot==0)return false;
            var l=set.Layer(slot);
            if(l.range!=null)return true;
            return l.combination!=null&&(UsesRangeOperand(set,OperandSlot(set,l.combination.first))||
                UsesRangeOperand(set,OperandSlot(set,l.combination.second)));
        }
        private static void CheckBranch(MaskSet set,int slot,int visited)
        {
            if((visited&(1<<slot))!=0)throw new InvalidDataException("组合蒙版不能引用自身或形成循环。");
            if(slot==0||set.Layer(slot).kind!="combined")return;
            var c=set.Layer(slot).combination;
            if(c==null||c.first==c.second||c.operation!="intersect"&&c.operation!="subtract")
                throw new InvalidDataException("请选择两块不同的蒙版及组合方式。");
            visited|=1<<slot;
            CheckBranch(set,OperandSlot(set,c.first),visited);
            CheckBranch(set,OperandSlot(set,c.second),visited);
        }
        private static void CheckCombinations(MaskSet set)
        {
            foreach(var l in set.layers){
                if(l.kind=="combined"){
                    if(set.version<8)throw new InvalidDataException("组合蒙版需要第 8 版蒙版资源。");
                    CheckBranch(set,l.slot,0);
                }else if(l.combination!=null)throw new InvalidDataException("组合方式与蒙版类型不符。");
            }
        }
        internal static MaskLayer Combine(MaskSet set,int left,int right,string op,int slot=-1)
        {
            set.RequireEditable();
            if(left==right||!set.Exists(left)||!set.Exists(right)||op!="intersect"&&op!="subtract")
                throw new ArgumentException("请选择两块不同的蒙版及组合方式。");
            var layer=set.ShapeLayer("combined",op=="intersect"?"蒙版交集":"蒙版相减",slot<0,slot);
            layer.combination=new MaskCombination{first=set.IdFor(left),second=set.IdFor(right),operation=op};
            CheckBranch(set,layer.slot,0);
            return layer;
        }

        private delegate double CoverageAt(double x,double y,ushort[] rgba,int offset);

        // Coordinates stay in oriented image pixels. Range selections use the same neutral
        // source pixel as a standalone range layer. Only the small overlay uses its saved swatch map.
        private static CoverageAt OperandField(MaskSet set,int slot,int w,int h,CancellationToken cancel,bool includeStrokes=true)
        {
            var layer=slot==0?null:set.Layer(slot);
            var strokes=set.Strokes(slot);
            if(layer==null||layer.geometry==null&&layer.range==null&&layer.combination==null){
                if(layer!=null&&(StudioFinish.HandDetail(layer.kind)||layer.kind=="backdrop")){
                    var brush=new DetailBrush(strokes,w,h,cancel,layer.kind=="browFiber");
                    var alpha=set.Alpha(slot);
                    return (x,y,p,i)=>brush.At((int)Math.Round(x),(int)Math.Round(y),
                        alpha==null?0:SamplePrediction(alpha,(x+.5)/w,(y+.5)/h));
                }
                var field=CoverageGrid(set,slot,w,h,cancel,false);
                return (x,y,p,i)=>field.At(field.Mask,x,y)*(1-field.At(field.Protect,x,y));
            }
            CoverageAt original;
            if(layer.combination!=null){
                var c=layer.combination;
                var left=OperandField(set,OperandSlot(set,c.first),w,h,cancel);
                var right=OperandField(set,OperandSlot(set,c.second),w,h,cancel);
                bool subtract=c.operation=="subtract";
                original=(x,y,p,i)=>{
                    double a=left(x,y,p,i);
                    if(a<=0)return 0;
                    double b=right(x,y,p,i);
                    return a*(subtract?1-b:b);
                };
            }else if(layer.geometry!=null){
                var gradient=new GradientField(layer.kind,layer.geometry,w,h);
                original=(x,y,p,i)=>gradient.At(x,y);
            }else{
                var range=new RangeField(layer.kind,layer.range);
                var preview=set.Alpha(slot);
                original=(x,y,p,i)=>p!=null?range.At(p,i):SamplePrediction(preview,(x+.5)/w,(y+.5)/h);
            }
            if(!includeStrokes||strokes.Length==0)return original;
            var corrections=CoverageGrid(set,slot,w,h,cancel,true);
            return (x,y,p,i)=>CorrectedWeight(original(x,y,p,i),corrections,x,y);
        }
        internal static byte[] CombinationPreview(MaskSet set,int slot,int w,int h,bool includeStrokes)
        {
            var field=OperandField(set,slot,w,h,CancellationToken.None,includeStrokes);
            var alpha=new byte[PredictionSide*PredictionSide];
            for(int y=0;y<PredictionSide;y++)for(int x=0;x<PredictionSide;x++){
                double px=Clamp((x+.5)*w/PredictionSide-.5,0,w-1),py=Clamp((y+.5)*h/PredictionSide-.5,0,h-1);
                alpha[y*PredictionSide+x]=(byte)Math.Round(255*field(px,py,null,0));
            }
            return alpha;
        }
    }
}
