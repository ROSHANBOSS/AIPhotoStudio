using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace AIPhotoStudio
{
    // A lossless 8-bit sRGB preview. The final image export keeps its own color and depth pipeline.
    internal static class PreviewPng
    {
        private static readonly uint[] Table=BuildTable();
        private static uint[] BuildTable(){
            var table=new uint[256];
            for(uint i=0;i<256;i++){uint v=i;for(int b=0;b<8;b++)v=(v>>1)^((v&1)==0?0:0xedb88320u);table[i]=v;}
            return table;
        }
        private static void Number(Stream stream,uint value){
            stream.WriteByte((byte)(value>>24));stream.WriteByte((byte)(value>>16));stream.WriteByte((byte)(value>>8));stream.WriteByte((byte)value);
        }
        private static void Chunk(Stream stream,string type,byte[] bytes,int length){
            byte[] tag=Encoding.ASCII.GetBytes(type);uint crc=0xffffffff;
            Number(stream,(uint)length);stream.Write(tag,0,4);
            foreach(byte b in tag)crc=Table[(crc^b)&255]^(crc>>8);
            for(int i=0;i<length;i++)crc=Table[(crc^bytes[i])&255]^(crc>>8);
            stream.Write(bytes,0,length);Number(stream,~crc);
        }
        internal static void Write(Stream output,byte[] bgra,int w,int h,bool opaque,CancellationToken token){
            int channels=opaque?3:4;
            byte[] sig={137,80,78,71,13,10,26,10};output.Write(sig,0,sig.Length);
            using(var header=new MemoryStream()){
                Number(header,(uint)w);Number(header,(uint)h);header.WriteByte(8);header.WriteByte((byte)(opaque?2:6));
                header.Write(new byte[3],0,3);Chunk(output,"IHDR",header.GetBuffer(),13);
            }
            Chunk(output,"sRGB",new byte[]{0},1);
            using(var data=new MemoryStream()){
                data.WriteByte(0x78);data.WriteByte(0x01);
                uint a=1,b=0;
                using(var deflate=new DeflateStream(data,CompressionLevel.Fastest,true)){
                    var row=new byte[w*channels+1];row[0]=1;
                    for(int y=0;y<h;y++){
                        token.ThrowIfCancellationRequested();
                        int r=0,g=0,blue=0,alpha=0,j=1;
                        int start=y*w*4,rowEnd=start+w*4;
                        for(int k=start;k<rowEnd;k+=4){
                            int nr=bgra[k+2],ng=bgra[k+1],nb=bgra[k],na=bgra[k+3];
                            row[j++]=unchecked((byte)(nr-r));row[j++]=unchecked((byte)(ng-g));row[j++]=unchecked((byte)(nb-blue));
                            if(!opaque)row[j++]=unchecked((byte)(na-alpha));
                            r=nr;g=ng;blue=nb;alpha=na;
                        }
                        for(int i=0;i<row.Length;){
                            int end=Math.Min(row.Length,i+5552);
                            while(i<end){a+=row[i++];b+=a;}
                            a%=65521;b%=65521;
                        }
                        deflate.Write(row,0,row.Length);
                    }
                }
                Number(data,(b<<16)|a);Chunk(output,"IDAT",data.GetBuffer(),checked((int)data.Length));
            }
            Chunk(output,"IEND",new byte[0],0);
        }
    }
}
