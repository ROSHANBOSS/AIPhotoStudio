using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio.Tests
{
    internal static class PersonalExportFaultTests
    {
        // Give the actual encoder a short writable file, then return the Windows disk-full error.
        private sealed class QuotaFile : FileStream
        {
            private readonly int quota;
            internal long Accepted;
            internal QuotaFile(string path,FileAccess access,int bytes):base(path,FileMode.CreateNew,access,FileShare.None){quota=bytes;}
            public override void Write(byte[] bytes,int start,int count)
            {
                int accepted=(int)Math.Min(count,Math.Max(0,quota-Position));
                if(accepted>0){base.Write(bytes,start,accepted);Accepted+=accepted;}
                if(accepted!=count)throw new IOException("Disk quota reached",unchecked((int)0x80070070));
            }
            public override void SetLength(long length)
            {
                if(length>quota)throw new IOException("Disk quota reached",unchecked((int)0x80070070));
                base.SetLength(length);
            }
        }
        private static Dictionary<string,object> Args(params object[] pairs)
        {
            var result=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)result[(string)pairs[i]]=pairs[i+1];return result;
        }
        private static void Require(bool outcome,string message){if(!outcome)throw new Exception(message);Console.WriteLine(message);}
        private static string Digest(string path){using(var stream=File.OpenRead(path))return DeliveryDirectory.Digest(stream,CancellationToken.None);}
        private static ShareProfile Save(StudioWorkspace work,string name,int edge)
        {
            return work.SaveShareProfile(Args("name",name,"options",Args("format","png","quality",95,"longEdge",edge)));
        }
        private static int Count(Dictionary<string,object> result,string list){return ((IList)result[list]).Count;}
        private static Dictionary<string,object> Report(object value)
        {return StudioBridge.Json().Deserialize<Dictionary<string,object>>(StudioBridge.Json().Serialize(value));}

        [STAThread] private static int Main(string[] args)
        {
            string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
            string input=Path.Combine(root,"noise.png"),dir=Directory.CreateDirectory(Path.Combine(root,"quota")).FullName;
            int w=420,h=260;var bytes=new byte[w*h*3];new Random(982).NextBytes(bytes);
            var frame=BitmapSource.Create(w,h,96,96,PixelFormats.Rgb24,null,bytes,w*3);
            using(var f=new FileStream(input,FileMode.CreateNew)){
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(frame));png.Save(f);
            }
            string original=Digest(input),id;ShareProfile first,second;
            string library=Path.Combine(root,"library");
            using(var work=new StudioWorkspace(StudioWorkspace.ChannelDirectory(library,Program.Channel))){
                id=work.AddPhoto(input,Imaging.Inspect(input));first=Save(work,"Chat",128);second=Save(work,"Full",0);
                var updated=work.SaveShareProfile(Args("id",second.id,"revision",second.revision,"name","Full size","options",second.options));
                try{work.RemoveShareProfile(Args("id",second.id,"revision",second.revision));throw new Exception("Stale revision accepted");}
                catch(InvalidOperationException){}
                second=updated;
            }
            using(var work=new StudioWorkspace(StudioWorkspace.ChannelDirectory(library,Program.Channel)))
            using(var stop=new CancellationTokenSource()){
                var bridge=new StudioBridge(null,work,library);
                var profiles=work.ShareProfiles();Require(profiles.Length==2&&profiles[1].name=="Full size","Profiles and updated name restored after reopening");
                int opens=0;QuotaFile limited=null;
                var partial=Report(bridge.WriteShareProfiles(id,0,profiles,dir,stop.Token,delegate(string path,FileAccess access){
                    if(++opens==2)return limited=new QuotaFile(path,access,4096);
                    return new FileStream(path,FileMode.CreateNew,access,FileShare.None);
                }));
                Require(Count(partial,"files")==1&&Count(partial,"errors")==1&&limited!=null&&limited.Accepted>0,"A real encoded prefix hit the quota; only the complete output was reported");
                var failed=StudioBridge.Map(((IList)partial["errors"])[0]);
                Require((string)failed["id"]==second.id,"Only the failed preset is offered for retry");
                Require(((string)failed["message"]).Contains("配额"),"The Windows quota failure is identified despite WIC wrapping the stream error");
                string saved=Directory.GetFiles(dir).Single();string hash=Digest(saved);
                Require(Convert.ToInt32(Imaging.Inspect(saved)["width"])==128,"Earlier finished output reopens at 128 pixels");
                var missing=Report(bridge.WriteShareProfiles(id,0,new[]{second},Path.Combine(root,"unavailable"),stop.Token));
                Require(Count(missing,"files")==0&&Count(missing,"errors")==1,"Missing destination was reported as a failure");
                string retry=Directory.CreateDirectory(Path.Combine(root,"retry")).FullName;
                var recovered=Report(bridge.WriteShareProfiles(id,0,new[]{second},retry,stop.Token));
                Require(Count(recovered,"files")==1&&Count(recovered,"errors")==0,"Failed output succeeds in the replacement folder");
                var picture=Imaging.Render(Directory.GetFiles(retry).Single(),null,0);
                Require(picture.PixelWidth==w&&picture.PixelHeight==h&&Digest(input)==original&&Digest(saved)==hash,"Recovered file dimensions, earlier file and original hashes verified");
                var cancelled=Directory.CreateDirectory(Path.Combine(root,"interrupted")).FullName;
                try{
                    bridge.WriteShareProfiles(id,0,new[]{first},cancelled,stop.Token,delegate(string path,FileAccess access){
                        var f=new FileStream(path,FileMode.CreateNew,access,FileShare.None);stop.Cancel();return f;
                    });throw new Exception("Cancellation ignored");
                }catch(OperationCanceledException){}
                Require(!Directory.EnumerateFiles(cancelled).Any()&&!Directory.EnumerateFiles(root,".aips-*.tmp",SearchOption.AllDirectories).Any(),"Interrupted exports left no output or staging files");
                File.WriteAllText(Path.Combine(root,"results.json"),StudioBridge.Json().Serialize(new {partiallyWrittenBytes=limited.Accepted,partial=partial,missing=missing,retry=recovered,
                    previousSHA256=hash,sourceSHA256=original,interruptedFiles=Directory.GetFiles(cancelled).Length}));
                bridge.Stop();
            }
            return 0;
        }
    }
}
