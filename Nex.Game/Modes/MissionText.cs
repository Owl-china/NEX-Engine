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
    private string[] body=[],tasks=[];
    internal bool Objectives{get;private set;}
    internal bool HasObjectives=>tasks.Length!=0;
    private string[] rows=>Objectives?tasks:body;
    internal void Read(bool objectives)
    {
        if(objectives&&!HasObjectives)return;
        if(Objectives!=objectives){Objectives=objectives;Page=0;}
    }
    private MapEntry? current;
    internal int Page {get;private set;}
    internal int Pages=>Math.Max(1,(rows.Length+Lines-1)/Lines);
    internal string Line(int i) => (uint)(Page*Lines+i)<rows.Length ? rows[Page*Lines+i] : "";
    internal void Move(int delta)=>Page=Math.Clamp(Page+delta,0,Pages-1);
    internal bool Show(MapEntry? entry)
    {
        if(current==entry)return false;
        current=entry;Page=0;Objectives=false;
        if(entry==null){body=[];tasks=[];return true;}
        var mission=entry.Mission;
        string text=mission?.Briefing.Trim()??"";
        string objectives=mission?.Objectives.Trim()??"";
        if(text.Length==0)text=mission?.Description.Trim()??"";
        if(text.Length==0)text=objectives.Length==0?GameWorld.BaseObjective:objectives;
        body=Wrap(text).ToArray();
        tasks=Wrap(objectives).ToArray();
        return true;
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
