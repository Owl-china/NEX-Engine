#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.App;

// The briefing and the loading caption can disagree. Keep the full briefing's
// wording; use the short caption only when there is no embedded objective list.
internal sealed class MissionText
{
    internal const int Lines=8;
    internal const int PerPage=3;
    private static readonly Regex Numbered=new(@"(?im)^[ \t]*(?:(?:任务|任務|主要|次要)?目[标標]|(?:primary |secondary )?objective)\s*[一二三四五六七八九十0-9０-９]*\s*[：:]");
    private readonly List<string> body=new();
    private readonly List<int> groups=new();
    internal readonly List<Order> Tasks=new();
    internal bool Objectives{get;private set;}
    internal bool HasObjectives=>Tasks.Count!=0;
    internal int Page {get;private set;}
    internal int Pages=>Math.Max(1,Objectives?(Tasks.Count+PerPage-1)/PerPage:(body.Count+Lines-1)/Lines);
    internal int Count=>Math.Min(Lines,body.Count-Page*Lines);
    internal string Line(int i)=>(uint)(Page*Lines+i)<body.Count?body[Page*Lines+i]:"";
    internal int Paragraph(int i)=>groups[Page*Lines+i]-groups[Page*Lines];
    internal string Code=>current?.Mission?.Code??"";
    private MapEntry? current;
    internal bool Read(bool objectives)
    {
        if(Objectives==objectives||objectives&&!HasObjectives)return false;
        Objectives=objectives;Page=0;return true;
    }
    internal void Move(int delta)=>Page=Math.Clamp(Page+delta,0,Pages-1);
    internal bool Show(MapEntry? entry)
    {
        if(current==entry)return false;
        current=entry;Page=0;Objectives=false;body.Clear();groups.Clear();Tasks.Clear();
        var mission=entry?.Mission;
        var config=ConsoleProfile.Active;
        if(entry==null)return true;
        string text=mission?.Briefing.Trim()??"";
        string objectives=mission?.Objectives.Trim()??"";
        var match=Numbered.Match(text);
        if(match.Success)
        {
            objectives=text[match.Index..];
            text=text[..match.Index].Trim();
        }
        if(text.Length==0)text=mission?.Description.Trim()??"";
        if(text.Length==0)text=objectives.Length==0?GameWorld.BaseObjective:objectives;
        int para=0;
        foreach(string block in text.Replace("\r","").Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            // Break on full sentences, keeping the opening alert and its context together.
            int start=0;
            for(int i=0;i<block.Length;i++)
            {
                if(i+1<block.Length&&(!(block[i] is '。' or '！' or '？')||i-start<16))continue;
                string section=block[start..(i+1)];
                foreach(var row in Wrap(section,23)){body.Add(row);groups.Add(para);}
                start=i+1;para++;
            }
        }
        bool numbered=Numbered.IsMatch(objectives);
        foreach(string chunk in numbered?Numbered.Split(objectives):objectives.Split('\n'))
        {
            string value=chunk.Trim();
            if(value.Length==0)continue;
            string[] parts=value.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            string title=parts[0].TrimEnd('。');
            if(title.Length==0)continue;
            string note=string.Join(" ",parts.Skip(1));
            Tasks.Add(new Order(title,note,config.ObjectiveLinks?.ReadString(Code+"."+(Tasks.Count+1))));
        }
        return true;
    }

    internal sealed class Order
    {
        internal readonly string Title,Label,Kind,Role;
        internal readonly string[] Head,Detail;
        internal readonly string[] Types;
        internal readonly string Owner;
        internal Order(string title,string note,string? link)
        {
            var data=(link??"").Split('|',StringSplitOptions.TrimEntries);
            string Part(int i)=>i<data.Length?data[i]:"";
            Title=title;Label=Part(1).Length==0?title:Part(1);
            Kind=Part(0).Length>0?Part(0):
                title.Contains("保护")||title.Contains("防守")||title.Contains("防卫")||title.Contains("存活")||title.Contains("不能")?"protect":
                title.Contains("占领")||title.Contains("联络")||title.Contains("建立")||title.Contains("解救")?"contact":
                title.Contains("次要")?"secondary":"attack";
            Role=Kind switch{"protect"=>"保护目标","contact"=>"行动目标","secondary"=>"次要目标",_=>"打击目标"};
            Owner=Part(3);
            Types=Part(2).Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            Head=Wrap(title,17).ToArray();
            string detail=Part(4).Length>0?Part(4):note.Length>0?note:
                ConsoleProfile.Active.FieldNotes?.ReadString(Label) is {Length:>0} help?help:
                Types.Length>0?Role+"  /  "+Label:Role+"  /  "+(Kind=="protect"?"行动期间持续保护该目标。":"根据战场情报确认行动位置。");
            Detail=Wrap(detail,20).ToArray();
        }
        internal bool Matches(MapPlacement p)
        {
            if(Owner.Length>0&&!Owner.Equals(p.Owner,StringComparison.OrdinalIgnoreCase))return false;
            foreach(string id in Types)if(id.Equals(p.Type,StringComparison.OrdinalIgnoreCase))return true;
            return false;
        }
    }

    internal static List<string> Wrap(string text,int columns=19)
    {
        var parts=new List<string>();
        foreach(string raw in text.Replace("\r","").Split('\n'))
        {
            string source=raw.Trim();
            for(int start=0;start<source.Length;)
            {
                int end=start,used=0,space=-1;
                while(end<source.Length)
                {
                    char ch=source[end];
                    int width=ch<128 && ch is not ('W' or 'M' or '@' or '%')?3:4;
                    if(used+width>columns*4)break;
                    if(ch==' ')space=end;
                    used+=width;
                    end+=StringInfo.GetNextTextElementLength(source,end);
                }
                if(end<source.Length)
                {
                    if(space>start+8 && source[end-1]<128 && source[end]<128)end=space+1;
                    else if("，。；？！、：）】”".Contains(source[end]))end++;
                }
                parts.Add(source[start..end].TrimEnd());
                start=end;
                while(start<source.Length && source[start]==' ')start++;
            }
        }
        return parts;
    }
}
#endif
