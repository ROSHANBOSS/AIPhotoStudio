using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static class PortraitGuardCache
    {
        // Slider strengths do not affect detection. Reuse only fields calculated from
        // the very same immutable pixels and geometry; changing either invalidates them.
        private sealed class Entry
        {
            internal FaceMesh Face;
            internal readonly PortraitAccessoryGuard[] Fields=new PortraitAccessoryGuard[4];
        }
        private static readonly ConditionalWeakTable<BitmapSource,Entry> Images=new ConditionalWeakTable<BitmapSource,Entry>();

        private static bool SameDetection(FaceMesh a,FaceMesh b)
        {
            if(a==b)return true;
#if !STABLE
            // A revised landmark record changes only the editable pivots.
            // Guards deliberately use the original, immutable detector mesh.
            if(a==null||b==null||a.EyeBits!=b.EyeBits||a.Aspect!=b.Aspect||
                a.Points.Length!=b.Points.Length||a.CroppedJawSide!=b.CroppedJawSide)return false;
            for(int i=0;i<a.Points.Length;i++)if(a.Points[i]!=b.Points[i])return false;
            return true;
#else
            return false;
#endif
        }

        internal static PortraitAccessoryGuard Get(BitmapSource image,FaceMesh face,CancellationToken token,bool eyes,bool jaw)
        {
            token.ThrowIfCancellationRequested();
            if(!image.IsFrozen)return new PortraitAccessoryGuard(image,face,token,eyes,jaw);
            Entry entry=Images.GetOrCreateValue(image);
            int index=(eyes?1:0)|(jaw?2:0);
            lock(entry){
                if(!SameDetection(entry.Face,face))Array.Clear(entry.Fields,0,entry.Fields.Length);
                entry.Face=face;
                if(entry.Fields[index]!=null)return entry.Fields[index];
            }
            var field=new PortraitAccessoryGuard(image,face,token,eyes,jaw);
            lock(entry){if(entry.Face==face)entry.Fields[index]=field;}
            return field;
        }
    }
}
