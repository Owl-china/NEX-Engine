#if NEX_BETA
using System;
using System.Collections.Generic;
using Nex.Core;

namespace Nex.App;

// The same ordered IDs drive the selector, globe, briefing and deployment.
// A translated title never determines who owns a mission.
internal sealed class CampaignRoutes
{
    internal enum Chapter { Base,Expansion,Training,Additional }
    internal readonly record struct Group(Chapter Kind,int Start,int Count)
    {
        internal string Title=>Kind switch
        {
            Chapter.Base=>"红色警戒 2",Chapter.Expansion=>"尤里的复仇",
            Chapter.Training=>"新兵训练",_=>"其他行动"
        };
        internal bool Contains(int n)=>n>=Start&&n<Start+Count;
    }
    private readonly Faction?[] sides;
    private readonly Chapter[] chapters;
    private readonly string[] codes;
    private readonly List<Group> groups=new();
    internal IReadOnlyList<Group> Groups=>groups;
    internal bool Available(Chapter chapter,Faction? side=null)
    {
        for(int i=0;i<chapters.Length;i++)
            if(chapters[i]==chapter&&(side==null||sides[i]==null||sides[i]==side))return true;
        return false;
    }
    internal Faction? Side(int id)=>sides[id];

    internal static Faction? Resolve(ConsoleProfile profile,string key)
    {
        var prefix=key.Length>=3?key[..3]:key;
        // The shipped missions have a fixed player. Custom routes can use the INI.
        if(prefix.Equals("ALL",StringComparison.OrdinalIgnoreCase))return Faction.Allied;
        if(prefix.Equals("SOV",StringComparison.OrdinalIgnoreCase))return Faction.Soviet;
        string? value=profile.CampaignSides?.ReadString(key)??profile.CampaignSides?.ReadString(prefix);
        if(Enum.TryParse<Faction>(value,true,out var side)&&Enum.IsDefined(side))return side;
        return prefix.Equals("TRN",StringComparison.OrdinalIgnoreCase)?Faction.Allied:null;
    }

    internal static bool Expansion(MapEntry entry)=>entry.Mission?.Edition.Expansion
        ??entry.Source.Contains("md",StringComparison.OrdinalIgnoreCase);

    internal CampaignRoutes(IReadOnlyList<MapEntry> maps,string[] codes,ConsoleProfile profile)
    {
        this.codes=codes;
        sides=new Faction?[maps.Count];
        chapters=new Chapter[maps.Count];
        for(int i=0;i<maps.Count;i++)
        {
            var entry=maps[i];
            var mission=entry.Mission;
            sides[i]=Resolve(profile,mission?.Scenario??(entry.Source+"."+entry.Ordinal));
            chapters[i]=mission==null?Chapter.Additional:
                mission.Scenario.StartsWith("TRN",StringComparison.OrdinalIgnoreCase)?Chapter.Training:
                mission.Edition.Expansion?Chapter.Expansion:Chapter.Base;
        }
    }

    internal void Populate(Faction side,List<int> visible)
    {
        visible.Clear();groups.Clear();
        for(int id=0;id<sides.Length;id++)
            if(sides[id]==null||sides[id]==side)visible.Add(id);
        visible.Sort((a,b)=>
        {
            int order=chapters[a].CompareTo(chapters[b]);
            return order==0?StringComparer.Ordinal.Compare(codes[a],codes[b]):order;
        });
        for(int i=0;i<visible.Count;)
        {
            var chapter=chapters[visible[i]];
            int first=i++;
            while(i<visible.Count&&chapters[visible[i]]==chapter)i++;
            groups.Add(new(chapter,first,i-first));
        }
    }

    internal int GroupAt(int position)
    {
        for(int i=0;i<groups.Count;i++)if(groups[i].Contains(position))return i;
        return 0;
    }
}
#endif
