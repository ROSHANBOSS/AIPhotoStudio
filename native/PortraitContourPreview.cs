#if !STABLE
using System;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    // Reuse geometry and pre-pigment donors while scrubbing a fixed contour.
    // A map never owns its source bitmap or a final colour-corrected frame.
    internal static class PortraitContourPreview
    {
        private sealed class Entry
        {
            internal FaceMesh Face;
            internal double[] Amounts;
            internal LocalEdits.AreaMark[] Guards;
            internal Map Ready;
        }
        internal sealed class Map
        {
            internal readonly double[] X,Y;
            internal readonly bool[] Inside;
            internal struct Sample { internal double Red,Green,Blue,Alpha; }
            // Samples follow the moved pixels in scanline order. Keeping the
            // original doubles avoids an extra 16-bit rounding before pigment.
            private Sample[][] donors;
            private int count;
            internal bool HasDonors { get{return donors!=null;} }
            internal Sample At(int i){return donors[i>>10][i&1023];}
            internal void Append(double red,double green,double blue,double alpha)
            {
                if(donors==null)return;
                int block=count>>10;
                // Large displacements can outgrow the sample budget. Retain the
                // geometry, allowing ordinary resampling with no partial reuse.
                if(block>=donors.Length){donors=null;return;}
                if((count&1023)==0)donors[block]=new Sample[1024];
                donors[block][count&1023]=new Sample{Red=red,Green=green,Blue=blue,Alpha=alpha};
                count++;
            }
            internal Map(int size)
            {
                X=new double[size];Y=new double[size];Inside=new bool[size];
                donors=new Sample[Math.Min(128,(8*1024*1024-17*size)/(32*1024))][];
            }
        }
        private static readonly ConditionalWeakTable<BitmapSource,Entry> Entries=new ConditionalWeakTable<BitmapSource,Entry>();
        private static bool Same(Entry entry,FaceMesh face,double[] amounts,LocalEdits.AreaMark[] guards)
        {
            if(entry.Face!=face||entry.Amounts==null||entry.Amounts.Length!=amounts.Length)return false;
            for(int i=0;i<amounts.Length;i++){
                if(amounts[i]!=entry.Amounts[i]&&!PortraitControls.Keys[i].StartsWith("pigment_",StringComparison.Ordinal))return false;
            }
            // A live brush can change before the document revision advances.
            // Compare an immutable copy, including erase order and rail geometry.
            if(guards.Length!=entry.Guards.Length)return false;
            for(int i=0;i<guards.Length;i++){
                var a=entry.Guards[i];var b=guards[i];
                if(a.kind!=b.kind||a.radius!=b.radius||a.points.Length!=b.points.Length)return false;
                for(int j=0;j<a.points.Length;j++)
                    if(a.points[j].x!=b.points[j].x||a.points[j].y!=b.points[j].y)return false;
            }
            return true;
        }
        internal static Map Find(BitmapSource source,FaceMesh face,double[] amounts,LocalEdits.AreaMark[] guards,int size,out Map pending)
        {
            pending=null;
            // At most 8 MiB of array payload per immutable preview for both
            // full-precision offsets and a sparse list of sampled donors.
            if(!source.IsFrozen||size<=0||size>384*1024||(long)source.PixelWidth*source.PixelHeight>1024*1024)return null;
            int remaining=8192;
            if(guards.Length>64)return null;
            foreach(var mark in guards)if((remaining-=mark.points.Length)<0)return null;
            var entry=Entries.GetOrCreateValue(source);
            lock(entry){
                if(!Same(entry,face,amounts,guards)){
                    // A single pass may be part of a jaw drag. Allocate only if
                    // the next frame still uses the same deformation.
                    entry.Face=face;entry.Amounts=(double[])amounts.Clone();entry.Ready=null;
                    entry.Guards=Array.ConvertAll(guards,g=>g.Copy());
                    return null;
                }
                if(entry.Ready!=null&&entry.Ready.X.Length==size)return entry.Ready;
            }
            pending=new Map(size);
            return null;
        }
        internal static void Publish(BitmapSource source,FaceMesh face,double[] amounts,LocalEdits.AreaMark[] guards,Map complete)
        {
            var entry=Entries.GetOrCreateValue(source);
            lock(entry)if(Same(entry,face,amounts,guards))entry.Ready=complete;
        }
    }
}
#endif
