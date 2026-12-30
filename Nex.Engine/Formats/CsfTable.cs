#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Nex.Engine.Formats;

/// <summary>Westwood string table. Keep all text variants, including STRW annotations.</summary>
public sealed class CsfTable
{
    public readonly record struct Value(string Text, string? Annotation);
    private readonly Dictionary<string,Value[]> labels = new(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string,Value[]> Labels => labels;
    public int Language { get; private init; }
    public string? Lookup(string key) =>
        labels.TryGetValue(key,out var list) && list.Length>0 ? list[0].Text : null;

    public static CsfTable Parse(byte[] bytes)
    {
        using var stream=new MemoryStream(bytes,false);
        using var reader=new BinaryReader(stream,Encoding.Latin1);
        int Length(int unit)
        {
            int n=reader.ReadInt32();
            if(n<0 || n>(stream.Length-stream.Position)/unit)throw new InvalidDataException("CSF 长度越界");
            return n;
        }
        string Label()=>Encoding.Latin1.GetString(reader.ReadBytes(Length(1)));
        if(reader.ReadUInt32()!=0x43534620 || reader.ReadInt32() is <1 or >3)
            throw new InvalidDataException("未知的 CSF 版本");
        int count=Length(12),remaining=Length(8);
        reader.ReadInt32();
        var result=new CsfTable {Language=reader.ReadInt32()};
        for(int i=0;i<count;i++)
        {
            if(reader.ReadUInt32()!=0x4c424c20)throw new InvalidDataException("无效的 CSF 标签");
            int n=Length(8);
            if(n>remaining)throw new InvalidDataException("CSF 文本计数越界");
            remaining-=n;
            string key=Label();
            var values=new Value[n];
            for(int j=0;j<n;j++)
            {
                uint tag=reader.ReadUInt32();
                if(tag is not (0x53545220 or 0x53545257))throw new InvalidDataException("无效的 CSF 字符串");
                byte[] data=reader.ReadBytes(Length(2)*2);
                for(int p=0;p<data.Length;p++)data[p]=(byte)~data[p];
                values[j]=new(Encoding.Unicode.GetString(data).TrimEnd('\0'),tag==0x53545257?Label():null);
            }
            result.labels[key]=values;
        }
        if(remaining!=0)throw new InvalidDataException("CSF 文本计数不符");
        return result;
    }
}
#endif
