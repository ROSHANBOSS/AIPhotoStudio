using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal sealed partial class StudioBridge
    {
        private readonly SemaphoreSlim thumbnailSlot = new SemaphoreSlim(1);
        private readonly Imaging.DragCache dragCache=new Imaging.DragCache();
#if !STABLE
        // The editor adapts between three sizes. On a large PNG switching
        // from 256 back to 320 can otherwise decode the entire source again.
        // Cap the extra frozen surfaces at 4*(192²+256²)*8 bytes per window.
        private readonly Imaging.DragCache compactDrag=new Imaging.DragCache(false,256*256);
        private readonly Imaging.DragCache smallDrag=new Imaging.DragCache(false,192*192);
#endif
        private Imaging.DragCache DragFor(int edge)
        {
#if !STABLE
            if(edge==256)return compactDrag;
            if(edge==192)return smallDrag;
#endif
            return dragCache;
        }
#if STABLE
        private const int SettledEdge=1080, LosslessPreviewPixels=1400*1400;
        private readonly Imaging.DragCache settledCache=new Imaging.DragCache(false,1024*1024);
#else
        // Keep the same full-precision stages during a 1440 / 2048 overview edit.
        // DragCache evicts older surfaces independently of the native detail cache.
        private const int SettledEdge=2048, LosslessPreviewPixels=2048*2048;
        private readonly Imaging.DragCache settledCache=new Imaging.DragCache(false,SettledEdge*SettledEdge);
        private static readonly bool MeasurePreview=Environment.GetEnvironmentVariable("AIPHOTO_PREVIEW_TIMING")=="1";
        internal OverviewImages Overview;
        private bool triedPortraitWarmup;

        // A first 320 px drag on a large JPEG can spend its entire lifetime
        // decoding the photograph. Prepare that normal, validated drag path
        // once after face detection. Do not render another UI frame or queue
        // a worker behind foreground requests.
        private async void WarmPortraitDrag(string id,string path,Dictionary<string,double> values)
        {
            CancellationTokenSource job=null;
            bool acquired=false;
            try
            {
                lock(selectedPreviews)if(triedPortraitWarmup||id!=lastPreviewSelection)return;
                string ext=Path.GetExtension(path);
                if(!(ext.Equals(".jpg",StringComparison.OrdinalIgnoreCase)||ext.Equals(".jpeg",StringComparison.OrdinalIgnoreCase)||
                      ext.Equals(".png",StringComparison.OrdinalIgnoreCase))||PortraitAssets.Hash(values)==null||
                   LocalEdits.Hash(values)!=null||BodyEdits.Active(values)||SegmentAssets.Hash(values)!=null||
                   PortraitControls.Active(values))return;
                var scene=PortraitAssets.Resolve(values);
                if(scene==null||scene.Faces.Length<2)return;
                lock(selectedPreviews){
                    if(triedPortraitWarmup||id!=lastPreviewSelection||closing.IsCancellationRequested)return;
                    triedPortraitWarmup=true;
                    job=CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
                    selectedPreviews.Add(job,id);
                }
                var snapshot=new Dictionary<string,double>(values);
                await Task.Delay(65,job.Token).ConfigureAwait(false);
                if(!renderSlots.Wait(0))return;
                acquired=true;
                await Task.Run(delegate {
                    var image=Imaging.RenderDrag(path,snapshot,320,job.Token,null,dragCache);
                    // A neutral recipe returns before compiling the portrait warp and
                    // building the face guards. Exercise this path once on a private
                    // copy. Never publish the result, even to the drag stage cache.
                    job.Token.ThrowIfCancellationRequested();
                    for(int i=0;i<scene.Faces.Length;i++){
                        var key=PortraitControls.Key(i,"jaw");
                        if(!PortraitAssets.CanAdjust(snapshot,key))continue;
                        snapshot[key]=1;
                        PortraitRetouch.Apply(image,snapshot,job.Token,null,null,true);
                        break;
                    }
                },job.Token).ConfigureAwait(false);
            }
            catch(OperationCanceledException){}
            catch(Exception error){
                // A best-effort warm-up cannot invalidate the current preview.
                System.Diagnostics.Trace.WriteLine("Portrait warm-up skipped: "+error.GetType().Name);
            }
            finally{
                if(acquired)renderSlots.Release();
                if(job!=null)lock(selectedPreviews){selectedPreviews.Remove(job);job.Dispose();}
            }
        }
#endif
        private readonly Dictionary<CancellationTokenSource, string> selectedPreviews = new Dictionary<CancellationTokenSource, string>();
        private string lastPreviewSelection;

        private void CancelOtherPhotoPreviews(string selectedId)
        {
            lock (selectedPreviews)
            {
                if (lastPreviewSelection == selectedId) return;
                lastPreviewSelection = selectedId;
#if !STABLE
                triedPortraitWarmup=false;
#endif
                Imaging.SelectCameraDetail(String.IsNullOrEmpty(selectedId)?null:work.CameraSelectionPath(selectedId));
                // A revision change on this photo can still use its shared neutral RAW
                // decode. Selection changes release workers belonging to the old photo.
                foreach (var entry in new List<KeyValuePair<CancellationTokenSource, string>>(selectedPreviews))
                    if (entry.Value != selectedId) entry.Key.Cancel();
#if !STABLE
                if(Overview!=null)Overview.Clear();
#endif
                detailedStages.Clear();
                settledCache.Clear();dragCache.Clear();
#if !STABLE
                compactDrag.Clear();smallDrag.Clear();
#endif
                if(viewportSlot.Wait(0))
                {
                    try{cameraView=null;fullView=null;fullViewKey=null;}
                    finally{viewportSlot.Release();}
                }
            }
        }

        private static bool InteractivePreview(Dictionary<string, object> args)
        {
            return TextOf(args, "profile") == "interactive";
        }

        private static int PreviewEdge(Dictionary<string, object> args, bool interactive)
        {
            int maximum = interactive ? 512 : 2048;
            int requested = args.ContainsKey("maxEdge") ? Convert.ToInt32(args["maxEdge"]) : 1200;
            return Math.Max(32, Math.Min(maximum, requested));
        }

        private Dictionary<string, double> ReadPreviewValues(Dictionary<string, object> args, bool localDraft)
        {
            if (!args.ContainsKey("revision")) throw new ArgumentException("预览需要当前照片的修订。");
            object raw;
            var patch = args.TryGetValue("values", out raw) && raw != null ? Map(raw) : null;
            return work.PreviewValues(TextOf(args, "id"), Convert.ToInt64(args["revision"]), patch, localDraft);
        }

        private async Task<object> RenderPreview(string path, Dictionary<string, double> values, int edge, bool interactive, LocalEdits.MaskSet draft, string selectedId, bool thumbnail,PortraitSpot[] spotDraft=null,int clipping=0,bool includeRgb=true,bool localImage=false)
        {
            var lifetime = selectedId == null ? null : CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            if (lifetime != null) lock (selectedPreviews) {
                selectedPreviews.Add(lifetime,selectedId);
                if(lastPreviewSelection!=selectedId)localImage=false;
            }
            var token = lifetime == null ? closing.Token : lifetime.Token;
            bool thumbAcquired = false, slotAcquired = false;
            try
            {
                // A second background thumbnail waits outside the renderer queue, so
                // the visible canvas can use the other slot with a large catalog.
                if (thumbnail) { await thumbnailSlot.WaitAsync(token).ConfigureAwait(false); thumbAcquired = true; }
                await renderSlots.WaitAsync(token).ConfigureAwait(false);
                slotAcquired = true;
                return await Task.Run<object>(delegate
                {
#if !STABLE
                    var watch=MeasurePreview&&!thumbnail&&selectedId!=null?System.Diagnostics.Stopwatch.StartNew():null;
#endif
                    bool cacheStages=spotDraft==null && (interactive||(!thumbnail&&selectedId!=null&&edge<=SettledEdge));
                    var image = cacheStages ? Imaging.RenderDrag(path,values,edge,token,draft,interactive?DragFor(edge):settledCache) :
                        Imaging.Render(path, values, edge, token, draft,spotDraft);
                    token.ThrowIfCancellationRequested();
#if !STABLE
                    double renderMs=watch==null?0:watch.Elapsed.TotalMilliseconds;
#endif
                    OverviewImages output=null;
#if !STABLE
                    if(localImage&&selectedId!=null&&!interactive&&!thumbnail&&edge>=960&&edge<=2048)output=Overview;
#endif
                    var frame=EncodeOverview(image, interactive, token, clipping, includeRgb && selectedId!=null && !thumbnail,output);
#if !STABLE
                    if(watch!=null)frame["previewTiming"]=new {renderMs,encodeMs=watch.Elapsed.TotalMilliseconds-renderMs};
                    if(selectedId!=null&&!interactive&&!thumbnail&&edge>=480&&draft==null&&spotDraft==null)
                        WarmPortraitDrag(selectedId,path,values);
#endif
                    if(!thumbnail&&selectedId!=null&&edge>=320)Imaging.CameraOverviewVisible(path);
                    return frame;
                }, token).ConfigureAwait(false);
            }
            finally
            {
                if (slotAcquired) renderSlots.Release();
                if (thumbAcquired) thumbnailSlot.Release();
                if (lifetime != null) lock (selectedPreviews) { selectedPreviews.Remove(lifetime); lifetime.Dispose(); }
            }
        }

        private static Task<object> EncodePreview(BitmapSource image)
        {
            return Task.Run<object>(() => EncodeFrame(image, false, CancellationToken.None));
        }

        private static string PreviewReply(string requestId, Dictionary<string, object> frame)
        {
            // Encode the caller-supplied identifier normally. The large image field is
            // our own fixed MIME prefix and RFC 4648 Base64, with no JSON escapes.
            var json = Json();
            object timing, rgb;
            return String.Concat("{\"requestId\":", json.Serialize(requestId), ",\"ok\":true,\"result\":{",
                frame.TryGetValue("cameraTiming",out timing)?"\"cameraTiming\":"+json.Serialize(timing)+",":"",
#if !STABLE
                frame.TryGetValue("previewTiming",out timing)?"\"previewTiming\":"+json.Serialize(timing)+",":"",
#endif
                "\"width\":",
                Convert.ToString(frame["width"], CultureInfo.InvariantCulture), ",\"height\":",
                Convert.ToString(frame["height"], CultureInfo.InvariantCulture), ",\"histogram\":",
                json.Serialize(frame["histogram"]),
                frame.TryGetValue("rgbHistogram",out rgb)?",\"rgbHistogram\":"+json.Serialize(rgb):"",
                ",\"image\":\"", (string)frame["image"], "\"}}");
        }

        private static Dictionary<string, object> EncodeFrame(BitmapSource image, bool interactive, CancellationToken token,int clipping=0,bool includeRgb=false)
        {
            return EncodeOverview(image,interactive,token,clipping,includeRgb,null);
        }

        private static Dictionary<string, object> EncodeOverview(BitmapSource image,bool interactive,CancellationToken token,int clipping,bool includeRgb,OverviewImages output)
        {
            int width = image.PixelWidth, height = image.PixelHeight, stride = checked(width * 4);
            var converted = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            bool usePreviewPng=!interactive&&clipping==0&&includeRgb&&(long)width*height<=LosslessPreviewPixels;
            var display = usePreviewPng?null:new CachedBitmap(converted, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            int rows = Math.Max(1, Math.Min(height, 65536 / stride));
            int prefix=output!=null&&usePreviewPng&&width<=2048&&height<=2048?54:0;
#if !STABLE
            if(prefix!=0){
                var reuse=output.Reuse(image,token);
                if(reuse!=null)return reuse;
            }
#endif
            var pixels = new byte[checked(prefix+stride * (usePreviewPng?height:rows))];
            if(usePreviewPng)converted.CopyPixels(pixels,stride,prefix);
            var bins = new int[256];
            var rgb = includeRgb ? new[] {new int[256], new int[256], new int[256]} : null;
            bool opaque = true;
#if !STABLE
            // A settled preview already has an immutable, packed BGRA buffer.
            // Only scan that buffer in parallel. WIC objects stay on their
            // owning thread, and each worker has its own four counters.
            if(usePreviewPng&&rgb!=null&&width*height>=900000&&Environment.ProcessorCount>=4){
                int jobs=Math.Min(4,Environment.ProcessorCount/2);
                var options=new ParallelOptions{MaxDegreeOfParallelism=jobs,CancellationToken=token};
                Parallel.For(0,jobs,options,worker=>{
                    var grey=new int[256];var rs=new int[256];var gs=new int[256];var bs=new int[256];
                    bool solid=true;
                    int start=prefix+(height*worker/jobs)*stride,end=prefix+(height*(worker+1)/jobs)*stride;
                    for(int j=start;j<end;j+=65536){
                        token.ThrowIfCancellationRequested();
                        int limit=Math.Min(j+65536,end);
                        for(int i=j;i<limit;i+=4){
                            int a=pixels[i+3];
                            if(a!=255){solid=false;if(a==0)continue;}
                            int r=pixels[i+2],g=pixels[i+1],b=pixels[i];
                            grey[(54*r+183*g+19*b+128)>>8]++;rs[r]++;gs[g]++;bs[b]++;
                        }
                    }
                    lock(bins){
                        opaque&=solid;
                        for(int i=0;i<256;i++){
                            bins[i]+=grey[i];rgb[0][i]+=rs[i];rgb[1][i]+=gs[i];rgb[2][i]+=bs[i];
                        }
                    }
                });
            }else
#endif
            for (int y = 0; y < height; y += rows)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(rows, height - y);
                int offset=usePreviewPng?prefix+y*stride:0;
                if(!usePreviewPng)display.CopyPixels(new System.Windows.Int32Rect(0, y, width, count), pixels, stride, 0);
                for (int i = offset; i < offset+count * stride; i += 4)
                {
                    if (pixels[i + 3] != 255) opaque = false;
                    if (pixels[i + 3] == 0) continue;
                    int red=pixels[i+2], green=pixels[i+1], blue=pixels[i];
                    bins[(54 * red + 183 * green + 19 * blue + 128) >> 8]++;
                    if (rgb != null) { rgb[0][red]++; rgb[1][green]++; rgb[2][blue]++; }
                }
            }
            if(prefix!=0){
                if(opaque){
                    var url=output.Add(pixels,width,height,token);
#if !STABLE
                    output.Remember(url,image,bins,rgb);
#endif
                    return new Dictionary<string,object>{
                        {"image",url},{"histogram",bins},{"rgbHistogram",rgb},{"width",width},{"height",height}
                    };
                }
                // Preserve genuine alpha as PNG, including hidden colour.
                Buffer.BlockCopy(pixels,prefix,pixels,0,pixels.Length-prefix);
            }
            // A settled overview shares its exact BGRA pixels between histogram and PNG.
            // WIC encoders and overlays still use a cached surface and a short row buffer.
            bool jpeg = interactive && opaque && clipping==0;
            using (var buffer = new MemoryStream())
            {
                if(usePreviewPng)
                    PreviewPng.Write(buffer,pixels,width,height,opaque,token);
                else{
                    BitmapEncoder encoder = jpeg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 83 } : new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(ClippingDisplay.Mark(image,display,clipping,token)));
                    encoder.Save(buffer);
                }
                token.ThrowIfCancellationRequested();
                var frame = new Dictionary<string, object> {
                    {"image", (jpeg?"data:image/jpeg;base64,":"data:image/png;base64,")+Convert.ToBase64String(buffer.GetBuffer(),0,checked((int)buffer.Length))},
                    {"histogram", bins}, {"width", width}, {"height", height}
                };
                if (rgb != null) frame.Add("rgbHistogram",rgb);
                return frame;
            }
        }
    }

    public sealed partial class StudioWorkspace
    {
        internal Dictionary<string,double> NeutralFor(string id,string path,long? expectedRevision)
        {
            if(!String.Equals(System.IO.Path.GetExtension(path),".cr3",StringComparison.OrdinalIgnoreCase))
                return new Dictionary<string,double>();
            lock(gate)
            {
                State state=Current(id);
                if(expectedRevision.HasValue)CheckRevision(state,expectedRevision.Value);
                return CameraRawModes.Neutral(state.Values);
            }
        }
        // Per-frame validation must not construct the whole catalog, history, and presets.
        internal void VerifyPreviewRevision(string id, long revision)
        {
            lock (gate)
            {
                object current = db.Scalar("SELECT p.revision FROM photos p JOIN settings s ON s.name='selected' AND s.value=p.id WHERE p.id=?", id);
                if (current == null) throw new InvalidOperationException("所选照片已改变。");
                if ((long)current != revision) throw new InvalidOperationException("照片已更新，请基于当前修订重新操作。");
            }
        }

        internal Dictionary<string, double> PreviewValues(string id, long revision, Dictionary<string, object> patch, bool localDraft)
        {
            lock (gate)
            {
                VerifyPreviewRevision(id, revision);
                if (patch != null && patch.Count > 0)
                {
                    var request = new Dictionary<string, object> { {"id", id}, {"revision", revision}, {"values", patch} };
                    var proposal = (Dictionary<string, object>)Dispatch("previewProposal", request);
                    return (Dictionary<string, double>)proposal["parameters"];
                }
                State state = Current(id);
                if (localDraft) CheckEngine(state.Engine);
                return state.Values;
            }
        }
    }
}
