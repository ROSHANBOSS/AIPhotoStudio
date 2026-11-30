using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AIPhotoStudio
{
    // Read bounded property boxes only. Media payloads may be hundreds of MB.
    internal sealed class HeifDisplayInfo
    {
        private bool gainMap,displayP3;
        private int boxes;
        internal static void Describe(Stream stream,Dictionary<string,object> info)
        {
            long position=stream.Position;
            try{
                var details=new HeifDisplayInfo();
                details.Scan(stream,0,stream.Length,0);
                info["displayRendering"]=details.gainMap?"SDR · HDR 增益图未参与显示或导出":"SDR · 使用系统解码的主图";
                if(details.displayP3)info["containerColor"]="Display P3";
            }finally{stream.Position=position;}
        }
        private void Scan(Stream stream,long start,long end,int depth)
        {
            var header=new byte[8];
            while(start<=end-8 && boxes++<4096 && depth<=4){
                stream.Position=start;
                if(!Read(stream,header))return;
                long size=UInt32(header,0);string kind=Encoding.ASCII.GetString(header,4,4);
                if(size==1){if(!Read(stream,header)||UInt32(header,0)!=0)return;size=UInt32(header,4);}
                if(size==0)size=end-start;
                long payload=stream.Position;
                if(size<payload-start||size>end-start)return;
                long next=start+size;
                if(kind=="meta"||kind=="iprp"||kind=="ipco")Scan(stream,payload+(kind=="meta"?4:0),next,depth+1);
                else if(kind=="auxC"||kind=="colr"){
                    var bytes=new byte[(int)Math.Min(16384,next-payload)];
                    if(!Read(stream,bytes))return;
                    string ascii=Encoding.ASCII.GetString(bytes);
                    if(kind=="auxC"&&ascii.IndexOf("hdrgainmap",StringComparison.OrdinalIgnoreCase)>=0)gainMap=true;
                    if(kind=="colr" && (ascii.IndexOf("Display P3",StringComparison.OrdinalIgnoreCase)>=0||
                        Encoding.BigEndianUnicode.GetString(bytes).IndexOf("Display P3",StringComparison.OrdinalIgnoreCase)>=0||
                        (bytes.Length>=6&&ascii.StartsWith("nclx",StringComparison.Ordinal)&&bytes[4]==0&&bytes[5]==12)))displayP3=true;
                }
                start=next;
            }
        }
        private static long UInt32(byte[] b,int offset){return ((long)b[offset]<<24)|((long)b[offset+1]<<16)|((long)b[offset+2]<<8)|(long)b[offset+3];}
        private static bool Read(Stream stream,byte[] bytes){
            for(int i=0;i<bytes.Length;){int n=stream.Read(bytes,i,bytes.Length-i);if(n==0)return false;i+=n;}
            return true;
        }
    }
}
