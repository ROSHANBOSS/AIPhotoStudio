using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace AIPhotoStudio
{
    internal sealed class ImagingCube
    {
        private readonly int size;
        private readonly double[] domainMin, scale;
        private readonly float[] samples;
#if !STABLE
        private float[] shaper;
        private double curveMin,curveScale;
        private int inputSpace;
        private bool declaredSpace;

        private static int ParseSpace(string name)
        {
            switch (name.ToLowerInvariant())
            {
                case "srgb": return 0;
                case "linear-srgb": return 1;
                case "display-p3": return 2;
                default: throw new NotSupportedException("LUT 输入仅支持 sRGB、线性 sRGB 和 Display P3。请勿把 Log 或 HDR 当作 sRGB。");
            }
        }

        // A non-sRGB choice is part of the library asset, not mutable user
        // preferences. Older decoders must reject that asset instead of
        // silently interpreting its samples as a plain sRGB table.
        internal static byte[] PrepareInput(byte[] data,string selected)
        {
            int wanted=ParseSpace(selected);
            var cube=Parse(data);
            if(cube.declaredSpace&&wanted!=cube.inputSpace)
                throw new InvalidDataException("LUT 声明的输入空间与所选空间不同，请核对后重新导入。");
            if(wanted==0||cube.declaredSpace)return data;
            using(var reader=new StreamReader(new MemoryStream(data,false),new UTF8Encoding(false,true),true))
                return new UTF8Encoding(false,true).GetBytes("AIPS_LUT_INPUT_SPACE "+selected.ToLowerInvariant()+"\n"+reader.ReadToEnd());
        }

        // Work in the encoded sRGB pipeline. For P3, first decode, then
        // transform linear D65 primaries and apply the sRGB transfer again.
        // Avoid calling Pow six times per pixel during strength drags.
        private static class Transfer
        {
            private static readonly double[] decode=Make(false),encode=Make(true);
            private static double Convert(double v,bool forward)
            {
                if(forward)return v<=.0031308?12.92*v:1.055*Math.Pow(v,1/2.4)-.055;
                return v<=.04045?v/12.92:Math.Pow((v+.055)/1.055,2.4);
            }
            private static double[] Make(bool forward)
            {
                var table=new double[65536];
                for(int i=0;i<table.Length;i++)table[i]=Convert(i/65535.0,forward);
                return table;
            }
            internal static double Value(double v,bool forward)
            {
                if(v<0||v>1)return Convert(v,forward);
                double x=v*65535;int index=Math.Min(65534,(int)x);
                var table=forward?encode:decode;
                return table[index]+(table[index+1]-table[index])*(x-index);
            }
        }
        private double Shape(double value,int channel)
        {
            int last=shaper.Length/3-1;
            double x=Math.Max(0,Math.Min(last,(value-curveMin)*curveScale));
            int left=Math.Min((int)x,last-1),i=left*3+channel;
            return shaper[i]+((double)shaper[i+3]-shaper[i])*(x-left);
        }
#endif
        private ImagingCube(int size, float[] samples, double[] min, double[] max)
        {
            this.size = size; this.samples = samples; domainMin = min;
            scale = new double[3];
            for (int i = 0; i < 3; i++)
            {
                if (max[i] - min[i] < 1e-9) throw new InvalidDataException("LUT 的每个输入通道需要非空范围。");
                scale[i] = (size - 1) / (max[i] - min[i]);
            }
        }
        private static double Number(string s)
        {
            double n;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out n) || double.IsNaN(n) || double.IsInfinity(n) || Math.Abs(n) > 65536)
                throw new InvalidDataException("LUT 内有无效或超出范围的数值。");
            return n;
        }
        internal static ImagingCube Parse(byte[] data)
        {
            double[] min = { 0, 0, 0 }, max = { 1, 1, 1 };
            bool hasMin = false, hasMax = false;
            int n = 0, row = 0;
            float[] values = null;
#if !STABLE
            int count=0,curveRow=0,space=0;
            bool hasRange=false,domain=false,declared=false,output=false;
            double lo=0,hi=1;
            float[] shaper=null;
#endif
            using (var input = new StreamReader(new MemoryStream(data, false), new UTF8Encoding(false, true), true))
            {
                string line;
                while ((line = input.ReadLine()) != null)
                {
                    if (line.Length > 4096) throw new InvalidDataException("LUT 行长度超出上限。");
                    int comment = line.IndexOf('#');
                    if (comment >= 0) line = line.Substring(0, comment);
                    string[] part = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                    if (part.Length == 0) continue;
                    switch (part[0])
                    {
                        case "TITLE":
                            if (row != 0) throw new InvalidDataException("LUT 标题必须位于数据之前。");
                            continue;
                        case "LUT_3D_SIZE":
                            if (n != 0 || part.Length != 2 || !Int32.TryParse(part[1], NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 2 || n > 65)
                                throw new InvalidDataException("支持每边 2 至 65 个格点的单张 3D LUT。");
                            values = new float[n * n * n * 3];
                            continue;
                        case "DOMAIN_MIN":
                        case "DOMAIN_MAX":
#if !STABLE
                            domain=true;
#endif
                            bool isMin = part[0] == "DOMAIN_MIN";
                            if (row != 0 || part.Length != 4 || (isMin ? hasMin : hasMax)) throw new InvalidDataException("LUT 输入范围声明无效。");
                            for (int i = 0; i < 3; i++) (isMin ? min : max)[i] = Number(part[i + 1]);
                            if (isMin) hasMin = true; else hasMax = true;
                            continue;
                        case "LUT_3D_INPUT_RANGE":
                            if (row != 0 || part.Length != 3 || hasMin || hasMax) throw new InvalidDataException("LUT 输入范围声明有冲突。");
                            for (int i = 0; i < 3; i++) { min[i] = Number(part[1]); max[i] = Number(part[2]); }
                            hasMin = hasMax = true;
                            continue;
#if !STABLE
                        case "LUT_1D_SIZE":
                            if(row!=0||count!=0||part.Length!=2||!Int32.TryParse(part[1],NumberStyles.None,CultureInfo.InvariantCulture,out count)||count<2||count>65536)
                                throw new InvalidDataException("LUT 前置曲线须包含 2 至 65536 行 RGB 数据，且只能声明一次。");
                            shaper=new float[count*3];
                            continue;
                        case "LUT_1D_INPUT_RANGE":
                            if(row!=0||curveRow!=0||part.Length!=3||hasRange)
                                throw new InvalidDataException("LUT 前置曲线输入范围声明无效或重复。");
                            lo=Number(part[1]);hi=Number(part[2]);hasRange=true;
                            if(hi-lo<1e-9)throw new InvalidDataException("LUT 前置曲线输入范围须由小到大。");
                            continue;
                        case "LUT_INPUT_COLORSPACE":
                        case "AIPS_LUT_INPUT_SPACE":
                            if(declared||part.Length!=2||row!=0||curveRow!=0)
                                throw new InvalidDataException("LUT 输入空间声明无效或重复。");
                            space=ParseSpace(part[1]);declared=true;continue;
                        case "LUT_OUTPUT_COLORSPACE":
                            if(output||part.Length!=2||row!=0||curveRow!=0||!String.Equals(part[1],"srgb",StringComparison.OrdinalIgnoreCase))
                                throw new NotSupportedException("LUT 仅支持输出到 sRGB，输出空间只能声明一次。");
                            output=true;continue;
#else
                        case "LUT_1D_SIZE": case "LUT_1D_INPUT_RANGE":
                            throw new NotSupportedException("请选择纯 3D .cube 文件。");
#endif
                    }
#if !STABLE
                    if(curveRow<count)
                    {
                        if(part.Length!=3)throw new InvalidDataException("LUT 前置曲线每行必须为 R G B 三个数值。");
                        for(int i=0;i<3;i++)shaper[curveRow*3+i]=(float)Number(part[i]);
                        curveRow++;continue;
                    }
#endif
                    if (part.Length != 3 || values == null || row >= n * n * n) throw new InvalidDataException("LUT 格点数量或行格式不正确。");
                    for (int i = 0; i < 3; i++) values[row * 3 + i] = (float)Number(part[i]);
                    row++;
                }
            }
#if !STABLE
            if(hasRange&&count==0)throw new InvalidDataException("LUT 声明了前置曲线范围，但没有提供曲线。");
            if(count>0)
            {
                if(n==0)throw new NotSupportedException("仅支持 3D 表或 1D 前置曲线加 3D 表，缺少三维部分。");
                if(curveRow!=count)throw new InvalidDataException("LUT 缺少完整的前置曲线数据。");
                if(domain)throw new NotSupportedException("复合 LUT 的 DOMAIN 范围含义不明确，请分别声明 LUT_1D_INPUT_RANGE 和 LUT_3D_INPUT_RANGE。");
            }
#endif
            if (n == 0 || row != n * n * n) throw new InvalidDataException("LUT 缺少完整的三维格点数据。");
            var cube=new ImagingCube(n, values, min, max);
#if !STABLE
            cube.shaper=shaper;cube.curveMin=lo;cube.curveScale=count>0?(count-1)/(hi-lo):0;
            cube.inputSpace=space;cube.declaredSpace=declared;
#endif
            return cube;
        }

        private double Component(int index, int sy, int sz, double x, double y, double z)
        {
            double p00 = samples[index] + (samples[index + 3] - samples[index]) * x;
            double p10 = samples[index + sy] + (samples[index + sy + 3] - samples[index + sy]) * x;
            double p01 = samples[index + sz] + (samples[index + sz + 3] - samples[index + sz]) * x;
            double p11 = samples[index + sz + sy] + (samples[index + sz + sy + 3] - samples[index + sz + sy]) * x;
            double first = p00 + (p10 - p00) * y, second = p01 + (p11 - p01) * y;
            return first + (second - first) * z;
        }
        internal void Apply(ref double r, ref double g, ref double b, double strength)
        {
            int last = size - 1;
            double red=r,green=g,blue=b;
#if !STABLE
            if(inputSpace!=0)
            {
                red=Transfer.Value(r,false);green=Transfer.Value(g,false);blue=Transfer.Value(b,false);
                if(inputSpace==2)
                {
                    double pr=.8224619687143622*red+.1775380312856376*green;
                    double pg=.0331941988509617*red+.9668058011490385*green;
                    double pb=.0170826307211200*red+.0723974406639635*green+.9105199286149165*blue;
                    red=Transfer.Value(pr,true);green=Transfer.Value(pg,true);blue=Transfer.Value(pb,true);
                }
            }
            if(shaper!=null){red=Shape(red,0);green=Shape(green,1);blue=Shape(blue,2);}
#endif
            double x = Math.Max(0, Math.Min(last, (red - domainMin[0]) * scale[0]));
            double y = Math.Max(0, Math.Min(last, (green - domainMin[1]) * scale[1]));
            double z = Math.Max(0, Math.Min(last, (blue - domainMin[2]) * scale[2]));
            int ix = Math.Min((int)x, last - 1), iy = Math.Min((int)y, last - 1), iz = Math.Min((int)z, last - 1);
            int index = ((iz * size + iy) * size + ix) * 3, sy = size * 3, sz = sy * size;
            x -= ix; y -= iy; z -= iz;
            r += (Component(index, sy, sz, x, y, z) - r) * strength;
            g += (Component(index + 1, sy, sz, x, y, z) - g) * strength;
            b += (Component(index + 2, sy, sz, x, y, z) - b) * strength;
        }
    }

    public static partial class Imaging
    {
        private const int MaxCubeBytes = 24 * 1024 * 1024;
        private static readonly object CubeLock = new object();
        private static string cubeLibrary, cachedCubePath;
        private static long cachedCubeTime, cachedCubeBytes;
        private static ImagingCube cachedCube;
        public static void ConfigureCubeLibrary(string directory)
        {
            if (String.IsNullOrWhiteSpace(directory)) throw new ArgumentException("需要指定当前通道的 LUT 库。");
            lock (CubeLock) cubeLibrary = Path.GetFullPath(directory);
        }

        private static byte[] ReadCube(string path)
        {
            using (var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                if (input.Length < 1 || input.Length > MaxCubeBytes) throw new InvalidDataException("LUT 文件必须在 24 MiB 之内。");
                using (var reader = new BinaryReader(input))
                {
                    byte[] result = reader.ReadBytes((int)input.Length);
                    if (result.Length != input.Length) throw new IOException("LUT 文件未完整读取。");
                    return result;
                }
            }
        }
        private static string ShaHex(byte[] contents)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(contents)).Replace("-", "").ToLowerInvariant();
        }
        public static string CubeHash(IDictionary<string, double> values)
        {
            bool any = false;
            var key = new StringBuilder(64);
            for (int i = 0; i < 5; i++)
            {
                double segment = 0;
                if (values != null) values.TryGetValue("lut_ref" + i, out segment);
                double max = i == 4 ? 281474976710655.0 : 4503599627370495.0;
                if (segment < 0 || segment > max || double.IsNaN(segment) || segment != Math.Truncate(segment))
                    throw new ArgumentException("LUT 指纹无效。");
                any |= segment != 0;
                key.Append(((long)segment).ToString(i == 4 ? "x12" : "x13", CultureInfo.InvariantCulture));
            }
            return any ? key.ToString() : null;
        }
        public static Dictionary<string, double> ImportCube(string path, string libraryDir)
        {
            return StoreCube(path,libraryDir,null);
        }
#if !STABLE
        public static Dictionary<string, double> ImportCubeWithInput(string path,string libraryDir,string space)
        {
            return StoreCube(path,libraryDir,space??"srgb");
        }
#endif
        private static Dictionary<string,double> StoreCube(string path,string libraryDir,string space)
        {
            string full = ImagingInput.FullPath(path);
            if (!String.Equals(Path.GetExtension(full), ".cube", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException("请选择 .cube 文件。");
            byte[] bytes = ReadCube(full);
#if !STABLE
            if(space!=null)
            {
                bytes=ImagingCube.PrepareInput(bytes,space);
                if(bytes.Length>MaxCubeBytes)throw new InvalidDataException("转换后的 LUT 文件须在 24 MiB 之内。");
            }
#endif
            var parsed = ImagingCube.Parse(bytes);
            string hash = ShaHex(bytes), library = Path.GetFullPath(libraryDir);
            Directory.CreateDirectory(library);
            string target = Path.Combine(library, hash + ".cube");
            if (!File.Exists(target))
            {
                string tmp = Path.Combine(library, ".lut-" + Guid.NewGuid().ToString("N") + ".tmp");
                bool owned = false;
                try
                {
                    using (var output = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        owned = true; output.Write(bytes, 0, bytes.Length); output.Flush(true);
                    }
                    try { File.Move(tmp, target); owned = false; }
                    catch (IOException) { if (!File.Exists(target)) throw; }
                }
                finally { if (owned) File.Delete(tmp); }
            }
            if (ShaHex(ReadCube(target)) != hash) throw new InvalidDataException("LUT 库中同名内容的摘要不一致。");
            lock (CubeLock)
            {
                cachedCubePath = target; cachedCubeBytes = bytes.Length;
                cachedCubeTime = File.GetLastWriteTimeUtc(target).Ticks; cachedCube = parsed;
            }
            var result = new Dictionary<string, double>(StringComparer.Ordinal) { {"lut_strength", 100} };
            for (int i = 0; i < 5; i++) result.Add("lut_ref" + i, Convert.ToInt64(hash.Substring(i * 13, i == 4 ? 12 : 13), 16));
            return result;
        }
        internal static ImagingCube ResolveCube(string hash)
        {
            if (hash == null) return null;
            lock (CubeLock)
            {
                if (String.IsNullOrEmpty(cubeLibrary)) throw new InvalidOperationException("当前通道尚未设置 LUT 库。");
                string path = Path.Combine(cubeLibrary, hash + ".cube");
                var file = new FileInfo(path);
                if (!file.Exists) throw new FileNotFoundException("此通道缺少该配方引用的 LUT。请重新导入同一份 .cube 文件。", path);
                if (cachedCube != null && String.Equals(path, cachedCubePath, StringComparison.OrdinalIgnoreCase) &&
                    file.Length == cachedCubeBytes && file.LastWriteTimeUtc.Ticks == cachedCubeTime) return cachedCube;
                byte[] bytes = ReadCube(path);
                if (ShaHex(bytes) != hash) throw new InvalidDataException("LUT 资源与配方指纹不符。");
                cachedCube = ImagingCube.Parse(bytes); cachedCubePath = path;
                cachedCubeTime = file.LastWriteTimeUtc.Ticks; cachedCubeBytes = bytes.Length;
                return cachedCube;
            }
        }
    }
}
