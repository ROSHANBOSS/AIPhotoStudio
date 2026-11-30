using System;
using System.IO;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AIPhotoStudio;

internal static class PreviewPngChecks
{
    [STAThread] private static void Main()
    {
        foreach(int width in new[]{1,37,2048})foreach(bool opaque in new[]{true,false}){
            int h=17;var pixels=new byte[width*h*4];new Random(width).NextBytes(pixels);
            for(int p=3;p<pixels.Length;p+=4)pixels[p]=opaque?(byte)255:(byte)((p/4)%256);
            using(var buffer=new MemoryStream()){
                PreviewPng.Write(buffer,pixels,width,h,opaque,CancellationToken.None);buffer.Position=0;
                var frame=new PngBitmapDecoder(buffer,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad).Frames[0];
                var converted=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
                var decoded=new byte[pixels.Length];converted.CopyPixels(decoded,width*4,0);
                for(int i=0;i<pixels.Length;i++)if(decoded[i]!=pixels[i])throw new Exception("PNG pixel mismatch "+i);
            }
        }
        Console.WriteLine("Six exact BGRA32 round trips, including alpha and scan lines exceeding 5552 bytes.");
    }
}
