#if !STABLE
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    // Inspect the auxiliary samples separately. Never feed the diagnostic frame to
    // the colour pipeline, the cached original, the history or the output encoder.
    internal sealed partial class HeifGainPreview
    {
        private readonly byte[] bytes;
        private int remaining=4096;
        private HeifGainPreview(byte[] data){bytes=data;}
        private static InvalidDataException Unsupported()
        {return new InvalidDataException("无法确认增益图与主图的对应关系，仍使用 SDR 主图。");}
        private struct Box {internal string Type;internal int Start,End;}
        private int Number(ref int pos,int end,int length)
        {
            if(length<1||length>4||pos<0||pos>end-length)throw Unsupported();
            long n=0;
            for(int i=0;i<length;i++)n=(n<<8)+bytes[pos++];
            if(n>Int32.MaxValue)throw Unsupported();
            return (int)n;
        }
        private List<Box> Boxes(Box parent,int skip)
        {
            var boxes=new List<Box>();
            int pos=parent.Start+skip;
            if(pos>parent.End)throw Unsupported();
            while(pos<parent.End){
                if(--remaining<0)throw Unsupported();
                int start=pos,size=Number(ref pos,parent.End,4);
                if(pos>parent.End-4)throw Unsupported();
                string type=Encoding.ASCII.GetString(bytes,pos,4);pos+=4;
                if(size==1){
                    if(Number(ref pos,parent.End,4)!=0)throw Unsupported();
                    size=Number(ref pos,parent.End,4);
                }else if(size==0)size=parent.End-start;
                if(size<pos-start||size>parent.End-start)throw Unsupported();
                boxes.Add(new Box{Type=type,Start=pos,End=start+size});pos=start+size;
            }
            return boxes;
        }
        private static Box One(List<Box> list,string type,int length)
        {
            var matches=list.Where(b=>b.Type==type).ToArray();
            if(matches.Length!=1||matches[0].End-matches[0].Start<length)throw Unsupported();
            return matches[0];
        }
        private int U16(Box b,int offset)
        {
            int pos=b.Start+offset;return Number(ref pos,b.End,2);
        }
        private bool geometrySupported=true;
        private void SelectAuxiliary(out int width,out int height)
        {
            var top=Boxes(new Box{End=bytes.Length},0);
            One(top,"ftyp",8);
            var meta=Boxes(One(top,"meta",4),4);
            var main=One(meta,"pitm",6);
            if(bytes[main.Start]!=0)throw Unsupported();
            int primary=U16(main,4);
            var props=Boxes(One(meta,"iprp",8),0);
            var entries=Boxes(One(props,"ipco",8),0);
            var assoc=One(props,"ipma",8);
            int pos=assoc.Start,flags=Number(ref pos,assoc.End,4),count=Number(ref pos,assoc.End,4);
            if(flags>1||count>4096)throw Unsupported();
            width=height=0;
            int item=0;
            for(int i=0;i<count;i++){
                int id=Number(ref pos,assoc.End,2),n=Number(ref pos,assoc.End,1);
                bool gain=false,aligned=true;
                Box size=new Box();
                for(int j=0;j<n;j++){
                    int index=Number(ref pos,assoc.End,flags+1)&(flags==1?32767:127);
                    if(index==0)continue;
                    if(index>entries.Count)throw Unsupported();
                    var box=entries[index-1];
                    if(box.Type=="ispe")size=box;
                    if(box.Type=="imir"||box.Type=="clap"||box.Type=="pasp"||
                        box.Type=="irot"&&(box.End-box.Start!=1||bytes[box.Start]!=0))aligned=false;
                    if(box.Type!="auxC"||box.End-box.Start<5)continue;
                    int begin=box.Start+4,end=Array.IndexOf(bytes,(byte)0,begin,Math.Min(256,box.End-begin));
                    if(end>begin){
                        string name=Encoding.ASCII.GetString(bytes,begin,end-begin);
                        gain|=name=="urn:com:apple:photo:2020:aux:hdrgainmap"||name=="urn:com:samsung:photo:2024:aux:hdrgainmap";
                    }
                }
                if(id==primary||gain)geometrySupported&=aligned;
                if(id==primary&&size.End-size.Start>=12){
                    int off=size.Start+4;
                    originalWidth=Number(ref off,size.End,4);originalHeight=Number(ref off,size.End,4);
                }
                if(!gain)continue;
                if(item!=0||id==0||id==primary||size.End-size.Start<12)throw Unsupported();
                int p=size.Start+4;
                width=Number(ref p,size.End,4);height=Number(ref p,size.End,4);item=id;
                if(width<1||height<1||width>8192||height>8192||(long)width*height>16000000)throw Unsupported();
            }
            if(item==0||pos!=assoc.End)throw Unsupported();
            var refs=One(meta,"iref",4);
            if(bytes[refs.Start]!=0||Boxes(refs,4).Count(r=>r.Type=="auxl"&&r.End-r.Start==6&&
                U16(r,0)==item&&U16(r,2)==1&&U16(r,4)==primary)!=1)throw Unsupported();
            var info=One(meta,"iinf",6);
            if(bytes[info.Start]!=0)throw Unsupported();
            var candidates=Boxes(info,6).Where(b=>b.Type=="infe"&&b.End-b.Start>=12&&bytes[b.Start]==2&&U16(b,4)==item).ToArray();
            if(candidates.Length!=1||U16(candidates[0],6)!=0)throw Unsupported();
            int entry=candidates[0].Start;
            string codec=Encoding.ASCII.GetString(bytes,entry+8,4);
            if(codec!="hvc1"&&codec!="grid")throw Unsupported();
            // WIC exposes the primary image. Retarget only this private byte
            // buffer after proving the auxiliary link and excluding depth images.
            if(geometrySupported&&originalWidth>0&&originalHeight>0&&(long)width*originalHeight==(long)height*originalWidth)
                curve=ReadCurve(meta,refs,info,item);
            bytes[main.Start+4]=(byte)(item>>8);bytes[main.Start+5]=(byte)item;
            bytes[entry+3]&=254;
        }
    }
}
#endif
