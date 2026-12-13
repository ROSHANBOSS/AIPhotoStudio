#if !STABLE
using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    internal static partial class PortraitRetouch
    {
        private sealed partial class Frame
        {
            private int activeRegion;

            // Maps are sampled successively in inverse order. If a changed map
            // receives a sample moved by an earlier map, recompute the earlier
            // map's support as well. Include the old footprint on reset.
            internal Rect ChangedBounds(int mask)
            {
                Rect area=Rect.Empty;
                for(int i=features.Count-1;i>=0;i--){
                    var map=features[i];
                    Rect bounds=map.Bounds;
                    if(map.PriorEye!=null)bounds.Union(map.PriorEye.Bounds);
                    if((map.Region&mask)!=0||area.IntersectsWith(bounds))area.Union(bounds);
                }
                return area;
            }
        }

        // Immutable preview pixels only. Never use a prior output as a donor.
        // Changes to the source, detector record, sliders or guards require
        // the ordinary rendering path. A cancelled frame is never published.
        private sealed class LandmarkPreview
        {
            private sealed class Entry
            {
                internal string Geometry;
                internal double[] Sliders;
                internal FaceMesh Face,Detector;
                internal BitmapSource Result;
                internal Rect[] Groups;
            }
            private static readonly ConditionalWeakTable<BitmapSource,Entry> Recent=new ConditionalWeakTable<BitmapSource,Entry>();
            internal static BitmapSource Render(BitmapSource source,PortraitScene scene,double[] sliders,CancellationToken cancel)
            {
                if(!source.IsFrozen||(long)source.PixelWidth*source.PixelHeight>1024*1024||
                    String.IsNullOrEmpty(scene.GeometryHash)||scene.Spots.Length!=0||scene.KeepMarks.Length!=0)return null;
                // Only compact controls built by BuildFeatures. Do not reuse
                // composited makeup, contour, skin, or hand-painted protection.
                for(int i=0;i<sliders.Length;i++)if(sliders[i]!=0){
                    if(i>=14&&i<=21||i>=24&&i<=29)continue;
                    string name=PortraitControls.Keys[i];
                    if(name!="left_iris_size"&&name!="right_iris_size"&&name!="eye_size_natural")return null;
                }
                var current=scene.Faces[0];
                var entry=Recent.GetOrCreateValue(source);
                FaceMesh detector;
                lock(entry)detector=entry.Geometry==scene.GeometryHash?entry.Detector:current;
                var frame=new Frame(current,source.PixelWidth,source.PixelHeight,sliders,detector);
                if(!frame.HasFeatures||frame.HasCustomLipBand||frame.HasJaw||frame.Warps.Count!=0)return null;
                var groups=new Rect[4];
                for(int i=0;i<groups.Length;i++)groups[i]=frame.ChangedBounds(1<<i);
                BitmapSource last=null;
                Rect changed=Rect.Empty;
                lock(entry){
                    if(entry.Result!=null&&entry.Geometry==scene.GeometryHash&&entry.Sliders.SequenceEqual(sliders)){
                        last=entry.Result;
                        int mask=PortraitAssets.ChangedFeatures(entry.Face,current);
                        for(int i=0;i<groups.Length;i++)if((mask&(1<<i))!=0){
                            changed.Union(entry.Groups[i]);changed.Union(groups[i]);
                        }
                    }
                }
                cancel.ThrowIfCancellationRequested();
                if(last!=null&&changed.IsEmpty)return last;
                var output=new WriteableBitmap(last??source);
                ApplyFace(source,output,scene,current,sliders,cancel,null,true,0,last==null?(Rect?)null:changed,frame);
                output.Freeze();
                cancel.ThrowIfCancellationRequested();
                lock(entry){
                    entry.Geometry=scene.GeometryHash;entry.Face=current;entry.Detector=detector;
                    entry.Sliders=sliders;entry.Result=output;entry.Groups=groups;
                }
                return output;
            }
        }
    }
}
#endif
