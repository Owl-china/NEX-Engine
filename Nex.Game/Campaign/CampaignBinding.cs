#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Nex.Engine.Formats;

namespace Nex.App;

// The package remains immutable. A patch belongs to exactly one edition and scenario.
// Both the briefing and the battle consume the same merged keys, in original row order.
internal static class CampaignBinding
{
    private static readonly StringComparer Names=StringComparer.OrdinalIgnoreCase;
    private static readonly HashSet<string> Sections=new(Names)
        {"Triggers","Events","Actions","VariableNames","CellTags","Tags","ObjectTags","RemoveTriggers","Scenery"};

    internal static string Root
    {
        get
        {
            string bin=AppContext.BaseDirectory;
            // Normal SDK output and a separate campaign build differ by one directory.
            var parent=new DirectoryInfo(bin);
            for(int depth=0;parent!=null && depth<=4;depth++,parent=parent.Parent)
            {
                if(!File.Exists(Path.Combine(parent.FullName,"Nex.Game","Nex.Game.csproj")))continue;
                if(Directory.Exists(Path.Combine(parent.FullName,"rules","CampaignMaps")))bin=parent.FullName;
                break;
            }
            return Path.Combine(bin,"rules","CampaignMaps");
        }
    }

    internal static IniFile Load(string name,bool expansion,ReadOnlySpan<byte> bytes,bool metadata)
    {
        string edition=expansion?"YR":"RA2";
        string path=Path.Combine(Root,edition,name+".ini");
        if(!File.Exists(path))return metadata?CampaignReferences.Metadata(bytes):IniFile.ParseText(Encoding.Latin1.GetString(bytes));
        try
        {
            var patch=IniFile.ParseText(File.ReadAllText(path,Encoding.UTF8));
            CheckIdentity(patch,edition,name);
            if(patch.Sections.Any(s=>!Names.Equals(s.Name,"Binding") && s.Values.Count!=0))
                return Merge(IniFile.ParseText(Encoding.Latin1.GetString(bytes)),patch);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Never let one bad customization remove the other missions in this MIX batch.
            Console.Error.WriteLine($"Campaign patch ignored: {path}: {e.Message}");
        }
        return metadata?CampaignReferences.Metadata(bytes):IniFile.ParseText(Encoding.Latin1.GetString(bytes));
    }

    internal static void CheckIdentity(IniFile patch,string edition,string name)
    {
        if(!Names.Equals(patch.ReadString("Binding","Edition"),edition) ||
           !Names.Equals(patch.ReadString("Binding","Scenario"),name))
            throw new InvalidDataException("地图或版本不匹配");
    }

    internal static IniFile Merge(IniFile original,IniFile patch)
    {
        var rows=new Dictionary<string,Dictionary<string,string>>(Names);
        foreach(var s in original.Sections)rows[s.Name]=new(s.Values,Names);
        foreach(var section in patch.Sections)
        {
            if(Names.Equals(section.Name,"Binding") || Names.Equals(section.Name,"RemoveTriggers"))continue;
            if(!Sections.Contains(section.Name))throw new InvalidDataException(section.Name);
            if(!rows.TryGetValue(section.Name,out var table))rows[section.Name]=table=new(Names);
            foreach(var (id,value) in section.Values)
            {
                if(value=="-" && (Names.Equals(section.Name,"CellTags") || Names.Equals(section.Name,"Tags") ||
                   Names.Equals(section.Name,"VariableNames")))table.Remove(id);
                else table[id]=value;
            }
        }
        var removed=new HashSet<string>(Names);
        if(patch.GetSection("RemoveTriggers") is {} remove)
            foreach(string id in remove.Values.Keys)
                if(remove.ReadBool(id))removed.Add(id);
        var definitions=rows.GetValueOrDefault("Triggers")??new(Names);
        string Next(string id)
        {
            var seen=new HashSet<string>(Names);
            while(removed.Contains(id))
            {
                if(!seen.Add(id) || !definitions.TryGetValue(id,out var link))return "<none>";
                id=link.Split(',',StringSplitOptions.TrimEntries).ElementAtOrDefault(1)??"<none>";
            }
            return id;
        }
        if(removed.Count>0)
        {
            foreach(string id in removed)
                if(!definitions.ContainsKey(id))throw new InvalidDataException("未知触发 "+id);
            foreach(var (id,row) in definitions.ToArray())
            {
                var p=row.Split(',',StringSplitOptions.TrimEntries);
                if(p.Length>1 && !removed.Contains(id) && removed.Contains(p[1]))
                {p[1]=Next(p[1]);definitions[id]=string.Join(',',p);}
            }
            if(rows.TryGetValue("Tags",out var tags))
            foreach(var (id,row) in tags.ToArray())
            {
                var p=row.Split(',',StringSplitOptions.TrimEntries);
                if(p.Length<3 || !removed.Contains(p[^1]))continue;
                p[^1]=Next(p[^1]);
                if(definitions.ContainsKey(p[^1]))tags[id]=string.Join(',',p);
                else tags.Remove(id);
            }
            foreach(string id in removed)
                foreach(string table in new[]{"Triggers","Events","Actions"})rows.GetValueOrDefault(table)?.Remove(id);
        }
        var buffer=new StringBuilder();
        foreach(var (section,table) in rows)
        {
            buffer.Append('[').Append(section).AppendLine("]");
            foreach(var (key,value) in table)buffer.Append(key).Append('=').AppendLine(value);
        }
        var merged=IniFile.ParseText(buffer.ToString());
        var check=new CampaignTriggers(merged,1);
        if(check.InvalidRows>0)throw new InvalidDataException("条件、动作或标签格式错误");
        foreach(string section in new[]{"Triggers","Events","Actions"})
            if(patch.GetSection(section) is {} changes)
                foreach(string id in changes.Values.Keys)
                    if(!removed.Contains(id) && !check.Items.Any(t=>Names.Equals(t.Id,id) && t.Tag.Length>0))
                        throw new InvalidDataException("缺少对应触发或标签 "+id);
        return merged;
    }
}
#endif
