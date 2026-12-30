#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using Nex.Core;

namespace Nex.App;

// Preserve explicit paragraph breaks. Never truncate the mission briefing to a single line.
// Count display units once per selection, not one GPU texture per candidate line every frame.
internal sealed class MissionText
{
    internal const int Lines=5;
    private const int Units=19*4;
    private string[] rows=[];
    private MapEntry? current;
    internal int Page {get;private set;}
    internal int Pages=>Math.Max(1,(rows.Length+Lines-1)/Lines);
    internal string Line(int i) => (uint)(Page*Lines+i)<rows.Length ? rows[Page*Lines+i] : "";
    internal void Move(int delta)=>Page=Math.Clamp(Page+delta,0,Pages-1);
    internal void Show(MapEntry? entry)
    {
        if(current==entry)return;
        current=entry;Page=0;
        if(entry==null){rows=[];return;}
        var mission=entry.Mission;
        string text=mission?.Briefing.Trim()??"";
        if(mission is {} m)
        {
            string objectives=m.Objectives.Trim();
            if(objectives.Length>0&&!text.Contains(objectives,StringComparison.Ordinal))
                text=text.Length==0?objectives:text+"\n"+objectives;
            if(text.Length==0)text=m.Description.Trim();
        }
        if(text.Length==0)text="本关使用地图推演规则。"+GameWorld.BaseObjective;
        rows=Wrap(text).ToArray();
    }

    internal static List<string> Wrap(string text)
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
                    if(used+width>Units)break;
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
