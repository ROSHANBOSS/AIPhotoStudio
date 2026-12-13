#if !STABLE
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;

namespace AIPhotoStudio
{
    // Only the gain item's own scalar XMP is admissible. A version marker on the
    // primary or an unrelated payload is not enough to infer a gain curve.
    internal sealed partial class HeifGainPreview
    {
        private int originalWidth,originalHeight;
        private GainCurve curve;
        private sealed class GainCurve
        {
            internal double Min,Max,Gamma,OffsetSdr,OffsetHdr,CapacityMin,CapacityMax;
            internal double Multiplier(double sample)
            {
                // At the declared maximum display capacity the blend weight is one.
                double logGain=Min+(Max-Min)*Math.Pow(sample,1/Gamma);
                return Math.Pow(2,logGain);
            }
        }

        private GainCurve ReadCurve(List<Box> meta,Box refs,Box info,int item)
        {
            try{
                var links=Boxes(refs,4).Where(b=>b.Type=="cdsc"&&b.End-b.Start==6&&
                    U16(b,2)==1&&U16(b,4)==item).ToArray();
                if(links.Length!=1)return null;
                int id=U16(links[0],0);
                var mime=Boxes(info,6).Where(b=>b.Type=="infe"&&b.End-b.Start>=33&&
                    bytes[b.Start]==2&&U16(b,4)==id&&U16(b,6)==0&&
                    Encoding.ASCII.GetString(bytes,b.Start+8,25)=="mime\0application/rdf+xml\0").ToArray();
                if(mime.Length!=1)return null;
                var iloc=One(meta,"iloc",8);
                int p=iloc.Start;
                // Strict subset: version 1, offset/length 4, no base offset, no
                // extent index, inline single-extent uncompressed XML in mdat.
                if(Number(ref p,iloc.End,4)!=0x01000000||Number(ref p,iloc.End,2)!=0x4400)return null;
                int items=Number(ref p,iloc.End,2);
                if(items>4096)return null;
                int start=0,length=0;
                for(int i=0;i<items;i++){
                    int key=Number(ref p,iloc.End,2),method=Number(ref p,iloc.End,2);
                    int file=Number(ref p,iloc.End,2),n=Number(ref p,iloc.End,2);
                    if(n>4096||n>(iloc.End-p)/8)return null;
                    if(key!=id){p+=n*8;continue;}
                    if(start!=0||n!=1||method!=0||file!=0)return null;
                    start=Number(ref p,iloc.End,4);length=Number(ref p,iloc.End,4);
                    if(start<8||length<50||length>65536||start>bytes.Length-length)return null;
                }
                if(p!=iloc.End||start==0||!Boxes(new Box{End=bytes.Length},0)
                    .Any(b=>b.Type=="mdat"&&start>=b.Start&&start<=b.End-length))return null;
                return ParseXmp(bytes,start,length);
            }catch(InvalidDataException){return null;}
             catch(XmlException){return null;}
             catch(FormatException){return null;}
        }

        private static GainCurve ParseXmp(byte[] payload,int offset,int length)
        {
            const string profile="http://ns.adobe.com/hdr-gain-map/1.0/";
            const string rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#";
            var settings=new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,
                MaxCharactersInDocument=65536,CheckCharacters=true};
            var fields=new Dictionary<string,string>();
            using(var stream=new MemoryStream(payload,offset,length,false))
            using(var xml=XmlReader.Create(stream,settings)){
                while(xml.Read()){
                    if(xml.Depth>24)return null;
                    if(xml.NodeType!=XmlNodeType.Element)continue;
                    if(xml.NamespaceURI==profile)return null; // arrays need a per-channel path
                    bool description=xml.NamespaceURI==rdf&&xml.LocalName=="Description";
                    if(!xml.HasAttributes)continue;
                    while(xml.MoveToNextAttribute()){
                        if(xml.NamespaceURI!=profile)continue;
                        if(!description||fields.ContainsKey(xml.LocalName))return null;
                        fields.Add(xml.LocalName,xml.Value);
                    }
                    xml.MoveToElement();
                }
            }
            string version,baseHdr;
            if(!fields.TryGetValue("Version",out version)||version!="1.0"||
               !fields.TryGetValue("BaseRenditionIsHDR",out baseHdr)||
               !String.Equals(baseHdr,"False",StringComparison.OrdinalIgnoreCase))return null;
            Func<string,double,double,double> number=(key,min,max)=>{
                string str;double v;
                if(!fields.TryGetValue(key,out str)||!Double.TryParse(str,NumberStyles.Float,CultureInfo.InvariantCulture,out v)||
                   !(v>=min&&v<=max))throw new FormatException();
                return v;
            };
            var curve=new GainCurve{Min=number("GainMapMin",-8,8),Max=number("GainMapMax",0,8),
                Gamma=number("Gamma",.05,20),OffsetSdr=number("OffsetSDR",0,1),OffsetHdr=number("OffsetHDR",0,1),
                CapacityMin=number("HDRCapacityMin",0,8),CapacityMax=number("HDRCapacityMax",0,8)};
            if(curve.Max<=curve.Min||curve.CapacityMax<=curve.CapacityMin)return null;
            return curve;
        }
    }
}
#endif
