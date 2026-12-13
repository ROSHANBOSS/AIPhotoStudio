#if !STABLE
using System;
using System.IO;
using System.Text;
using System.Threading;

namespace AIPhotoStudio
{
    // Single-part uncompressed scanline OpenEXR. The explicit sRGB chromaticities
    // describe linear float RGB; out-of-gamut and >1 values are never clamped.
    internal static class LinearExr
    {
        private static void Name(BinaryWriter b,string value)
        {
            b.Write(Encoding.ASCII.GetBytes(value));b.Write((byte)0);
        }
        private static void Attr(BinaryWriter b,string name,string type,int size)
        {
            Name(b,name);Name(b,type);b.Write(size);
        }

        internal static void Serialize(Stream output,int w,int h,float[] rgb,Action<int> render,CancellationToken token)
        {
            if(w<1||h<1||(long)w*h>32000000||rgb.Length!=3*w)throw new InvalidDataException();
            var b=new BinaryWriter(output,Encoding.ASCII,true);
            b.Write(20000630);b.Write(2);
            Attr(b,"channels","chlist",55);
            foreach(string channel in new[]{"B","G","R"}){
                Name(b,channel);b.Write(2);b.Write(0);b.Write(1);b.Write(1);
            }
            b.Write((byte)0);
            Attr(b,"compression","compression",1);b.Write((byte)0);
            foreach(string window in new[]{"dataWindow","displayWindow"}){
                Attr(b,window,"box2i",16);b.Write(0);b.Write(0);b.Write(w-1);b.Write(h-1);
            }
            Attr(b,"lineOrder","lineOrder",1);b.Write((byte)0);
            Attr(b,"pixelAspectRatio","float",4);b.Write(1f);
            Attr(b,"screenWindowCenter","v2f",8);b.Write(0f);b.Write(0f);
            Attr(b,"screenWindowWidth","float",4);b.Write(1f);
            Attr(b,"chromaticities","chromaticities",32);
            foreach(float value in new[]{.64f,.33f,.30f,.60f,.15f,.06f,.3127f,.329f})b.Write(value);
            b.Write((byte)0);
            long first=output.Position+8L*h;
            for(int y=0;y<h;y++)b.Write(first+y*(12L*w+8));
            var plane=new float[w];var bytes=new byte[4*w];
            for(int y=0;y<h;y++){
                token.ThrowIfCancellationRequested();render(y);b.Write(y);b.Write(12*w);
                for(int c=2;c>=0;c--){
                    for(int x=0;x<w;x++)plane[x]=rgb[x*3+c];
                    Buffer.BlockCopy(plane,0,bytes,0,bytes.Length);b.Write(bytes);
                }
            }
            b.Flush();
        }

        internal static void Write(string path,int w,int h,float[] rgb,Action<int> render,Action verify,CancellationToken stop)
        {
            string target=ImagingInput.FullPath(path);
            if(!String.Equals(Path.GetExtension(target),".exr",StringComparison.OrdinalIgnoreCase)||File.Exists(target))
                throw new IOException("请使用新的 .exr 文件名。");
            string stage=Path.Combine(Path.GetDirectoryName(target),".aips-"+Guid.NewGuid().ToString("N")+".tmp");
            bool owned=false;
            try{
                using(var file=new FileStream(stage,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    owned=true;
                    Serialize(file,w,h,rgb,render,stop);
                    file.Flush(true);
                }
                verify();
                stop.ThrowIfCancellationRequested();
                File.Move(stage,target);owned=false;
            }finally{
                if(owned)try{File.Delete(stage);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
#endif
