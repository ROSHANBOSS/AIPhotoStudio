using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using Microsoft.Web.WebView2.Core;

namespace AIPhotoStudio
{
    // One in-memory store per editor window. The reserved .invalid origin is
    // handled here without a file mapping, HTTP listener, or disk cache.
    internal sealed class OverviewImages
    {
        internal const string Prefix="https://preview.aiphoto.invalid/_overview/";
        private readonly Queue<string> order=new Queue<string>();
        private readonly Dictionary<string,byte[]> frames=new Dictionary<string,byte[]>();
#if !STABLE
        // The regional stage often returns the original frozen bitmap on
        // undo. Reuse only an object identity that is still in the three-frame
        // transport window. A fresh URL keeps normal expiry and isolation.
        private sealed class Transfer
        {
            internal WeakReference Source;
            internal int[] Luma;
            internal int[][] Rgb;
        }
        private readonly Dictionary<string,Transfer> transfers=new Dictionary<string,Transfer>();
        internal void Remember(string url,System.Windows.Media.Imaging.BitmapSource image,int[] luma,int[][] rgb)
        {
            if(!image.IsFrozen||rgb==null)return;
            lock(frames)if(frames.ContainsKey(url))
                transfers[url]=new Transfer{Source=new WeakReference(image),Luma=luma,Rgb=rgb};
        }
        internal Dictionary<string,object> Reuse(System.Windows.Media.Imaging.BitmapSource image,CancellationToken token)
        {
            if(!image.IsFrozen)return null;
            lock(frames){
                string hit=null;
                foreach(var key in order){
                    Transfer entry;
                    if(transfers.TryGetValue(key,out entry)&&ReferenceEquals(entry.Source.Target,image)){hit=key;break;}
                }
                if(hit==null)return null;
                var cached=transfers[hit];
                string url=Insert(frames[hit],token);
                transfers[url]=cached;
                return new Dictionary<string,object>{{"image",url},{"histogram",cached.Luma},
                    {"rgbHistogram",cached.Rgb},{"width",image.PixelWidth},{"height",image.PixelHeight}};
            }
        }
#endif
        internal void Clear(){lock(frames){
            order.Clear();frames.Clear();
#if !STABLE
            transfers.Clear();
#endif
        }}

        internal string Add(byte[] pixels,int width,int height,CancellationToken token)
        {
            if(width<=0||height<=0||width>2048||height>2048||pixels.Length!=checked(54+4*width*height))
                throw new ArgumentOutOfRangeException();
            // A top-down 32-bit DIB shares the histogram's opaque BGRA surface.
            using(var buffer=new MemoryStream(pixels,0,54,true))
            using(var header=new BinaryWriter(buffer)){
                header.Write((ushort)0x4d42);header.Write(pixels.Length);header.Write(0);header.Write(54);
                header.Write(40);header.Write(width);header.Write(-height);header.Write((ushort)1);
                header.Write((ushort)32);header.Write(0);header.Write(pixels.Length-54);
                for(int i=0;i<4;i++)header.Write(0);
            }
            return Insert(pixels,token);
        }
        private string Insert(byte[] pixels,CancellationToken token){
            string url=Prefix+Guid.NewGuid().ToString("N")+".bmp";
            lock(frames){
                token.ThrowIfCancellationRequested();
                // The displayed image and both exact-render lanes can overlap.
                while(order.Count>=3){
                    string expired=order.Dequeue();frames.Remove(expired);
#if !STABLE
                    transfers.Remove(expired);
#endif
                }
                order.Enqueue(url);frames.Add(url,pixels);
            }
            return url;
        }

        private bool unavailable;
        internal void Share(CoreWebView2 core,CoreWebView2Environment environment,string url)
        {
            if(unavailable)return;
            byte[] bytes;
            lock(frames)if(!frames.TryGetValue(url,out bytes))return;
            // Copy on the WebView owner thread and send read-only. Retain the
            // ordinary same-site image until the bounded fallback cache expires.
            try{
                using(var shared=environment.CreateSharedBuffer((ulong)bytes.Length)){
                    System.Runtime.InteropServices.Marshal.Copy(bytes,0,shared.Buffer,bytes.Length);
                    core.PostSharedBufferToScript(shared,CoreWebView2SharedBufferAccess.ReadOnly,
                        "{\"overview\":\""+url+"\"}");
                }
            }
            catch(NotImplementedException){unavailable=true;}
            catch(NotSupportedException){unavailable=true;}
            catch(System.Runtime.InteropServices.COMException){unavailable=true;}
            catch(InvalidOperationException){unavailable=true;}
            catch(OutOfMemoryException){unavailable=true;}
        }

        internal Stream Read(string url)
        {
            lock(frames){
                byte[] bytes;
                return frames.TryGetValue(url,out bytes)?new MemoryStream(bytes,false):null;
            }
        }

        internal void Attach(CoreWebView2 core,CoreWebView2Environment environment,string home)
        {
            core.AddWebResourceRequestedFilter("https://preview.aiphoto.invalid/*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=delegate(object sender,CoreWebView2WebResourceRequestedEventArgs e){
                if(!e.Request.Uri.StartsWith("https://preview.aiphoto.invalid/",StringComparison.Ordinal))return;
                var content=e.ResourceContext==CoreWebView2WebResourceContext.Image&&core.Source==home&&e.Request.Method=="GET"?Read(e.Request.Uri):null;
                const string headers="Cache-Control: no-store\r\nAccess-Control-Allow-Origin: https://studio.aiphoto.invalid\r\nCross-Origin-Resource-Policy: same-site\r\nX-Content-Type-Options: nosniff\r\n";
                e.Response=content==null
                    ?environment.CreateWebResourceResponse(null,404,"Not Found",headers)
                    :environment.CreateWebResourceResponse(content,200,"OK",headers+"Content-Type: image/bmp\r\nContent-Length: "+content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)+"\r\n");
            };
        }
    }
}
