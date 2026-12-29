#if NEX_BETA
using System;
using System.Text;
using Nex.Engine.Formats;

namespace Nex.App;

// Original maps share one 512×512 LCW plane format for overlay IDs and per-cell data.
internal static class PackedOverlay
{
    internal const int Row=512;
    private const int Area=Row*Row;
    static int U16(ReadOnlySpan<byte> data,int offset)=>data[offset]|(data[offset+1]<<8);
    static bool Block(ReadOnlySpan<byte> data,Span<byte> output)
    {
        int i=0,n=0;
        while(i<data.Length)
        {
            int tag=data[i++];
            if(tag==128)return n==output.Length && i==data.Length;
            int length,source;
            if(tag<128)
            {
                if(i==data.Length)return false;
                length=(tag>>4)+3;
                source=n-(((tag&15)<<8)+data[i++]);
            }
            else if(tag<192)
            {
                length=tag&63;
                if(i+length>data.Length || n+length>output.Length)return false;
                data.Slice(i,length).CopyTo(output.Slice(n));
                i+=length;n+=length;continue;
            }
            else
            {
                if(i+2>data.Length)return false;
                if(tag==254)
                {
                    length=U16(data,i);i+=2;
                    if(i==data.Length || n+length>output.Length)return false;
                    output.Slice(n,length).Fill(data[i++]);n+=length;continue;
                }
                if(tag==255)
                {
                    length=U16(data,i);i+=2;
                    if(i+2>data.Length)return false;
                }
                else length=(tag&63)+3;
                source=U16(data,i);i+=2;
            }
            if(source<0 || source>=n || n+length>output.Length)return false;
            // Dictionary copies may overlap at short repeat distances.
            for(int k=0;k<length;k++)output[n++]=output[source++];
        }
        return n==output.Length;
    }

    internal static byte[]? Plane(MapSection? section)
    {
        if(section==null)return null;
        var text=new StringBuilder();
        foreach(string line in section.Values)
        {
            if(line.Length>Area*2-text.Length)return null;
            text.Append(line);
        }
        if(text.Length==0)return null;
        byte[] packed;
        try{packed=Convert.FromBase64String(text.ToString());}
        catch(FormatException){return null;}
        var result=new byte[Area];
        int pos=0,at=0;
        while(pos+4<=packed.Length)
        {
            int input=U16(packed,pos),output=U16(packed,pos+2);
            pos+=4;
            if(input==0 || output is <=0 or >8192 || pos+input>packed.Length || at+output>Area ||
                !Block(packed.AsSpan(pos,input),result.AsSpan(at,output)))return null;
            pos+=input;at+=output;
        }
        return at==Area && pos==packed.Length?result:null;
    }
}
#endif
