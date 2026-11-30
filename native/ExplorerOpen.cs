using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace AIPhotoStudio
{
    internal static class ExplorerOpen
    {
        internal const int CopyData=0x4a;
        private const int Signature=0x41505346;
        private delegate bool EnumCallback(IntPtr window,IntPtr parameter);
        [DllImport("user32.dll")]private static extern bool EnumWindows(EnumCallback callback,IntPtr parameter);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]internal static extern bool SetProp(IntPtr window,string key,IntPtr value);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr GetProp(IntPtr window,string key);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]private static extern IntPtr SendMessageTimeout(IntPtr window,int message,IntPtr from,ref Packet packet,uint flags,uint timeout,out IntPtr reply);
        [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
        [DllImport("user32.dll")]private static extern bool AllowSetForegroundWindow(uint process);
        [StructLayout(LayoutKind.Sequential)]private struct Packet{internal IntPtr tag;internal int size;internal IntPtr data;}
        internal static string Scope(string path)
        {
            string owner=WindowsIdentity.GetCurrent().User.Value;
            string identity=owner+"|"+Application.ExecutablePath.ToUpperInvariant()+"|"+Path.GetFullPath(path).TrimEnd('\\').ToUpperInvariant();
            using(var sha=SHA256.Create())return "AIPhotoStudio-"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(identity))).Replace("-","");
        }
        internal static bool ValidPath(string path)
        {
            return !String.IsNullOrEmpty(path)&&path.Length<32768&&Path.IsPathRooted(path)
                &&!path.StartsWith(@"\\.\",StringComparison.Ordinal)&&StudioBridge.PhotoExtensions.Contains(Path.GetExtension(path));
        }
        internal static string Read(IntPtr pointer)
        {
            var packet=(Packet)Marshal.PtrToStructure(pointer,typeof(Packet));
            if(packet.tag!=new IntPtr(Signature)||packet.data==IntPtr.Zero||packet.size<2||packet.size>65536||packet.size%2!=0)return null;
            string value=Marshal.PtrToStringUni(packet.data,packet.size/2);
            if(value==" ")return "";
            return value.IndexOf('\0')<0&&ValidPath(value)?value:null;
        }
        internal static bool Forward(string scope,string path,bool starting)
        {
            IntPtr target=IntPtr.Zero;
            for(int attempt=0;attempt<(starting?80:1);attempt++){
                EnumWindows(delegate(IntPtr hwnd,IntPtr unused){
                    if(GetProp(hwnd,scope)==IntPtr.Zero)return true;
                    target=hwnd;return false;
                },IntPtr.Zero);
                if(target!=IntPtr.Zero)break;
                if(starting)Thread.Sleep(100);
            }
            if(target==IntPtr.Zero)return false;
            string value=path??" ";
            IntPtr data=Marshal.StringToHGlobalUni(value);
            try{
                uint pid;GetWindowThreadProcessId(target,out pid);AllowSetForegroundWindow(pid);
                IntPtr reply;var packet=new Packet{tag=new IntPtr(Signature),size=value.Length*2,data=data};
                return SendMessageTimeout(target,CopyData,IntPtr.Zero,ref packet,2,5000,out reply)!=IntPtr.Zero&&reply==new IntPtr(1);
            }finally{Marshal.FreeHGlobal(data);}
        }
    }
}
