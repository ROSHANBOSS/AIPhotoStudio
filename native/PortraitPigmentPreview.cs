#if !STABLE
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Media.Imaging;

namespace AIPhotoStudio
{
    // Each entry lives only as long as the immutable preview pixels it measures.
    // Keep masks and geometric obstructions are evaluated at the final sample.
    internal static class PortraitPigmentPreview
    {
        private sealed class SpotEntry { internal PortraitScene Scene;internal BitmapSource Image; }
        private sealed class CorrectionEntry
        {
            internal FaceMesh Face;
            internal double Left,Nose,Right,Dense,Soft,Guard;
            internal RegionalPigment Correction;
        }
        private static readonly ConditionalWeakTable<BitmapSource,SpotEntry> Spots=new ConditionalWeakTable<BitmapSource,SpotEntry>();
        private static readonly ConditionalWeakTable<BitmapSource,CorrectionEntry> Corrections=new ConditionalWeakTable<BitmapSource,CorrectionEntry>();
        private static bool SmallFrozen(BitmapSource image){return image.IsFrozen&&(long)image.PixelWidth*image.PixelHeight<=1024*1024;}

        internal static BitmapSource RepairSpots(BitmapSource image,PortraitScene scene,IDictionary<string,double> values,CancellationToken cancel)
        {
            double left,nose,right,dense,soft;
            if(scene==null||scene.Faces.Length!=1||scene.Spots.Length==0||!SmallFrozen(image)||
                !(values.TryGetValue("portrait_p1_pigment_soft",out soft)&&soft>0||
                  values.TryGetValue("portrait_p1_pigment_dense",out dense)&&dense>0||
                  values.TryGetValue("portrait_p1_pigment_left",out left)&&left>0||
                  values.TryGetValue("portrait_p1_pigment_nose",out nose)&&nose>0||
                  values.TryGetValue("portrait_p1_pigment_right",out right)&&right>0))
                return PortraitSpots.Apply(image,scene,null,cancel);
            cancel.ThrowIfCancellationRequested();
            var entry=Spots.GetOrCreateValue(image);
            lock(entry){if(entry.Scene==scene)return entry.Image;}
            var repaired=PortraitSpots.Apply(image,scene,null,cancel);
            if(repaired.IsFrozen)lock(entry){entry.Scene=scene;entry.Image=repaired;}
            return repaired;
        }
        internal static RegionalPigment Measure(BitmapSource image,FaceMesh face,double[] amounts,CancellationToken cancel)
        {
            if(!SmallFrozen(image))return new RegionalPigment(image,face,amounts,cancel);
            cancel.ThrowIfCancellationRequested();
            var entry=Corrections.GetOrCreateValue(image);
            double left=amounts[30],nose=amounts[31],right=amounts[32],dense=amounts.Length>35?amounts[35]:0;
            double soft=PortraitDetailControls.Amount(amounts,"pigment_soft"),gain=1;
            double guard=soft>0?PortraitDetailControls.Amount(amounts,"pigment_guard"):0;
            double master=soft,l=left,n=nose,r=right;
            if(guard>0){
                // Guarded correction depends on guard itself, not on the
                // master or regional caps. Apply those in a per-frame wrapper.
                soft=1;left=nose=right=dense=0;
            }else if(left==0&&right==0&&nose==0&&(soft>0)!=(dense>0)){
                amounts=(double[])amounts.Clone();
                if(soft>0){gain=RegionalPigment.SoftGain(soft);soft=1;amounts[Array.IndexOf(PortraitControls.Keys,"pigment_soft")]=1;}
                else{gain=dense;dense=1;amounts[35]=1;}
            }
            lock(entry){
                if(entry.Face==face&&entry.Left==left&&entry.Nose==nose&&entry.Right==right&&entry.Dense==dense&&entry.Soft==soft&&entry.Guard==guard)
                    return guard>0?entry.Correction.AtLimits(master,l,n,r):entry.Correction.AtStrength(gain);
            }
            var measured=new RegionalPigment(image,face,amounts,cancel);
            lock(entry){entry.Face=face;entry.Left=left;entry.Nose=nose;entry.Right=right;entry.Dense=dense;entry.Soft=soft;entry.Guard=guard;entry.Correction=measured;}
            return guard>0?measured.AtLimits(master,l,n,r):measured.AtStrength(gain);
        }
    }
}
#endif
