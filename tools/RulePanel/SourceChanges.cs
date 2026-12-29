using System.Text;
namespace Nex.Tools;

sealed record RestoredField(Field Field,string Value,bool Present);
sealed record RestoreSet(Source File,byte[] Original,List<RestoredField> Edits)
{
    public void Track()=>File.Restore=this;
}

// Use byte spans for existing fields. Only explicitly changed inherited values become real keys.
// Restoring an untouched backup must recover the original bytes, including a missing final EOL.
sealed partial class Source
{
    readonly Dictionary<string,int> headers=new(Store.Eq);
    bool HashComments=>Name is "eruption-climate.ini" or "eruption-pulses.ini" or "terrain-activity.ini";
    internal RestoreSet? Restore;
    readonly record struct Replace(int Offset,int Length,byte[] Bytes);

    public RestoreSet PlanRestore(Source prior)
    {
        var edits=new List<RestoredField>();
        var mapped=Fields.Where(f=>f.Weather!=null || f.Tunable).ToDictionary(f=>f.Section+"\0"+f.Key,Store.Eq);
        var matched=new HashSet<Field>();
        using var others=Fields.Where(f=>f.Weather==null && !f.Tunable).GetEnumerator();
        InvalidDataException Mismatch()=>new(Name+" 中的字段或顺序不匹配，未载入备份。");
        foreach(var old in prior.Fields)
        {
            if(mapped.TryGetValue(old.Section+"\0"+old.Key,out var f))
            {
                if(!matched.Add(f))throw Mismatch();
                if(f.Value!=old.Original || !f.Present)edits.Add(new(f,old.Original,true));
                continue;
            }
            if(!others.MoveNext() || others.Current.Key!=old.Key || others.Current.Section!=old.Section)
                throw Mismatch();
            var live=others.Current;
            if(live.Value!=old.Original)edits.Add(new(live,live.Check(old.Original),true));
        }
        if(others.MoveNext())throw Mismatch();
        foreach(var f in mapped.Values.Where(f=>!matched.Contains(f)&&f.Present))
            edits.Add(new(f,f.Weather?.Inherited()??"",false));
        return new(this,prior.Bytes,edits);
    }

    internal byte[] BuildChanges(Func<Field,bool>? include=null)
    {
        var changed=Fields.Where(f=>f.Changed && (include==null || include(f))).ToArray();
        if(Restore is {} plan && plan.Edits.Count==changed.Length &&
            plan.Edits.All(e=>e.Field.Changed && e.Field.Value==e.Value && e.Field.Present==e.Present))
            return plan.Original;

        var patches=new List<Replace>();
        foreach(var f in changed.Where(f=>!f.Virtual))
        {
            if(!f.Present)
            {
                if(Json || f.Weather==null && !f.Tunable)throw new InvalidDataException(f.Address);
                int start=Array.LastIndexOf(Bytes,(byte)'\n',f.Offset-1)+1;
                if(start==0 && Bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble))start=3;
                int end=Array.IndexOf(Bytes,(byte)'\n',f.Offset);
                patches.Add(new(start,(end<0?Bytes.Length:end+1)-start,[]));
            }
            else
            {
                if(f.Weather==null)f.Check(f.Value);
                patches.Add(new(f.Offset,f.Size,f.Render()));
            }
        }

        int firstNewLine=Array.IndexOf(Bytes,(byte)'\n');
        string eol=firstNewLine>0 && Bytes[firstNewLine-1]=='\r'?"\r\n":"\n";
        var extra=new StringBuilder();
        foreach(var g in changed.Where(f=>f.Virtual && f.Present).GroupBy(f=>f.Section,Store.Eq))
        {
            string lines=string.Concat(g.Select(f=>f.Key+"="+(f.Weather==null?f.Check(f.Value):f.Value)+eol));
            if(headers.TryGetValue(g.Key,out int offset))
            {
                if(offset>0 && Bytes[offset-1]!='\n')lines=eol+lines;
                patches.Add(new(offset,0,Codec.GetBytes(lines)));
            }
            else extra.Append('[').Append(g.Key).Append(']').Append(eol).Append(lines);
        }
        if(extra.Length!=0)
        {
            if(Bytes.Length>0 && Bytes[^1]!='\n')extra.Insert(0,eol);
            patches.Add(new(Bytes.Length,0,Codec.GetBytes(extra.ToString())));
        }

        using var result=new MemoryStream();
        int last=0;
        foreach(var patch in patches.OrderBy(p=>p.Offset).ThenBy(p=>p.Length))
        {
            if(patch.Offset<last)throw new InvalidDataException("发现重叠的配置修改 "+Name);
            result.Write(Bytes,last,patch.Offset-last);
            result.Write(patch.Bytes);
            last=patch.Offset+patch.Length;
        }
        result.Write(Bytes,last,Bytes.Length-last);
        return result.ToArray();
    }
}
