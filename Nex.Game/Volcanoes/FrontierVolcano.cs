#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using Nex.Core;
using Nex.Engine;
using static System.MathF;
using V=System.Numerics.Vector2;

namespace Nex.App;

// A second, fully volcanic layout of the 100×100 Frontier map. X,Y pairs on
// the grid and projected offsets share the same central tile and 2:1 scale.
internal sealed class FrontierVolcano
{
    internal const string Name="烬冠火山";
    internal const int SummitView=4;
    internal const int MountainId=16;
    internal readonly VolcanoBattle? Battle;
    internal static bool OnMap(int x,int y)=>(uint)x<FrontierMap.Width && (uint)y<FrontierMap.Width &&
        Abs(x-y)<=FrontierMap.Center && (uint)(x+y-FrontierMap.Center)<=FrontierMap.Width;
    internal static IEnumerable<(int X,int Y)> MountainCells(int id,(int X,int Y) point,float scale)
    {
        var mask=File.ReadAllBytes(LabRanges.Asset($"{id}.mask"));
        for(int i=0;i+1<mask.Length;i+=2)
            yield return(point.X+(int)Round(unchecked((sbyte)mask[i])*scale),
                         point.Y+(int)Round(unchecked((sbyte)mask[i+1])*scale));
    }
    internal const int Radius=FrontierMap.Size*30;
    internal readonly record struct Look(string Label,int X,int Y,int Span);
    internal readonly (int X,int Y) Peak,Camp;
    internal readonly int Outcrops,CampRadius,Clearance;
    internal readonly bool FixedLight,FollowAmbient;
    internal bool TintFixedRock=>FixedLight && FollowAmbient;
    internal readonly int StoneValue;
    internal readonly V[][] Roads;
    internal readonly Look[] Looks;
    internal readonly Dictionary<string,Dictionary<string,string>> Sections;
    internal readonly V[][] Coast;
    internal readonly V Summit,Base;
    internal static V Offset(int x,int y)=>new((x-y)*30,(x+y-2*FrontierMap.Center)*15);

    // Collapse the two prelit faces once, retaining the source coverage.
    // Cool exposed rock toward the basalt columns. Hot red fissures retain
    // their colour and the animated river is still composited separately.
    internal static DecodedImage Basalt(DecodedImage west,DecodedImage east,int value)
    {
        if(west.Width!=east.Width || west.Height!=east.Height)
            throw new InvalidDataException("Mismatched volcano faces");
        byte[] a=west.Rgba,b=east.Rgba;
        static byte Pack(float x)=>(byte)Math.Clamp((int)(x+.5f),0,255);
        float gain=value*.01f;
        for(int i=0;i<a.Length;i+=4)
        {
            if(a[i+3]==0)continue;
            float r=.65f*a[i]+.35f*b[i],g=.65f*a[i+1]+.35f*b[i+1],blue=.65f*a[i+2]+.35f*b[i+2];
            float y=.27f*r+.63f*g+.10f*blue;
            float fringe=Math.Clamp((a[i+3]-186)/69f,0,1);
            float rock=Max(0,(y-5)*gain+3)*(.63f+.37f*fringe);
            float hot=Math.Clamp((r-1.48f*g-17)*.021f,0,1);
            a[i]=Pack(float.Lerp(1.064f*rock+.095f*(r-y),r,hot));
            a[i+1]=Pack(float.Lerp(.955f*rock+.13f*(g-y),g,hot));
            a[i+2]=Pack(float.Lerp(1.018f*rock+.095f*(blue-y),blue,hot));
        }
        return west;
    }

    internal static FrontierVolcano? Load(bool skirmish=false)
    {
        try
        {
            var layout=new FrontierVolcano(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"Volcanic","frontier-volcano.ini")),skirmish);
            return skirmish && layout.Battle==null ? null : layout;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or FormatException)
        {
            Console.Error.WriteLine($"Frontier volcano layout unavailable: {e.Message}");
            return null;
        }
    }

    internal FrontierVolcano(string text,bool skirmish=false)
    {
        Sections=UnitRules.ParseSections(text);
        Dictionary<string,string> Section(string key)=>Sections.GetValueOrDefault(key)
            ?? throw new FormatException($"Missing [{key}]");
        var data=Section("Ember");
        int Number(string key,int lo,int hi) => int.TryParse(data.GetValueOrDefault(key),out int n)
            ? Math.Clamp(n,lo,hi) : throw new FormatException("Missing "+key);
        static (int X,int Y) Pair(string value)
        {
            var p=value.Split(',',StringSplitOptions.TrimEntries);
            if(p.Length==2 && int.TryParse(p[0],out int x) && int.TryParse(p[1],out int y))return(x,y);
            throw new FormatException("Bad map coordinate "+value);
        }
        (int X,int Y) Cell(string key)
        {
            var p=Pair(data.GetValueOrDefault(key,""));
            if(!OnMap(p.X,p.Y))
                throw new FormatException(key+" is outside the map");
            return p;
        }
        bool Enabled(string key)=>data.GetValueOrDefault(key)?.ToLowerInvariant() is not ("no" or "false" or "0");
        FixedLight=Enabled(nameof(FixedLight));
        FollowAmbient=Enabled(nameof(FollowAmbient));
        StoneValue=int.TryParse(data.GetValueOrDefault("StoneValue"),out int value)?Math.Clamp(value,35,130):71;
        Peak=Cell("Peak");
        Camp=Cell("Camp");
        Summit=Offset(Peak.X,Peak.Y);
        Base=Offset(Camp.X,Camp.Y);
        Outcrops=Number("Outcrops",0,4000);
        CampRadius=Number("CampRadius",6,14);
        Clearance=Number("RoadClearance",0,180);
        if(skirmish && Sections.TryGetValue("Skirmish",out var battle) &&
            battle.GetValueOrDefault("Enabled")?.ToLowerInvariant() is "yes" or "true" or "1")
        {
            Battle=new VolcanoBattle(battle);
            if(Sections.TryGetValue("SkirmishCoast",out var coast))
                foreach(var (key,polygon) in coast)Section("Coast")["Skirmish."+key]=polygon;
        }
        Coast=VolcanicTerrain.ReadContours(string.Join('|',Section("Coast").Values),Radius)
            ?? throw new FormatException("Invalid volcanic coast");
        V[] Route(string key)
        {
            var pairs=data.GetValueOrDefault(key,"").Split(' ',StringSplitOptions.RemoveEmptyEntries);
            if(pairs.Length is <2 or >128)throw new FormatException(key);
            return Array.ConvertAll(pairs,s=>
            {
                var (x,y)=Pair(s);
                if(x< -Radius || x>Radius || y< -Radius/2 || y>Radius/2)throw new FormatException(key);
                return new V(x,y*2);
            });
        }
        Roads=[Route("WestRoute"),Route("EastRoute")];
        var views=Section("Views");
        var list=new List<Look>();
        foreach(string key in new[]{"全图","西峡","北崖","熔河","主峰","哨站","东门","断岛","岩海"})
        {
            var p=views.GetValueOrDefault(key,"").Split(',',StringSplitOptions.TrimEntries);
            if(p.Length!=3 || !int.TryParse(p[0],out int x) || !int.TryParse(p[1],out int y)
                || !int.TryParse(p[2],out int span))throw new FormatException("Invalid view "+key);
            var anchor=key=="主峰"?Summit:key=="哨站"?Base:V.Zero;
            list.Add(new(key,Math.Clamp(x,-Radius,Radius)+(int)anchor.X,
                Math.Clamp(y,-Radius/2,Radius/2)+(int)anchor.Y,Math.Clamp(span,420,2*Radius)));
        }
        Looks=list.ToArray();
    }

    internal VolcanicRules Material(VolcanicRules original)=>original.Apply(Sections) with
        {Title=Name,Contours=string.Join('|',Sections["Coast"].Values),DrillUnits=""};

    // Keep the natural rock bridges open. This only excludes scatter and
    // cracks from the dry road. It never turns a lava tile into passable land.
    internal bool ClearOfFeatures(float x,float y,float pad,int scale)
    {
        float dx=Abs(x-Summit.X),dy=y-Summit.Y;
        float f=scale/60f;
        if(dx<720*f+pad && dy> -370*f-pad && dy<440*f+pad)return true;
        if(Battle?.Reserved(x,y,pad) ?? (Abs(x-Base.X)+2*Abs(y-Base.Y)<CampRadius*60+pad))return true;
        if(Clearance==0)return false;
        var pos=new V(x,y*2);
        foreach(var route in Roads)
        for(int i=1;i<route.Length;i++)
        {
            var a=route[i-1];
            var d=route[i]-a;
            float along=Math.Clamp(Vector2.Dot(pos-a,d)/Max(1,d.LengthSquared()),0,1);
            if(V.DistanceSquared(pos,a+d*along)<(Clearance+pad)*(Clearance+pad))return true;
        }
        return false;
    }
}

public sealed partial class Ra2Game
{
    private bool _startFrontierVolcano;
    internal void ConfigureFrontier(string? layout)=>_startFrontierVolcano=
        string.Equals(layout,"volcano",StringComparison.OrdinalIgnoreCase);
    private FrontierVolcano? Ember=>_volcanic?.Layout;
    private (int X,int Y) FrontierPeak=>Ember?.Peak??FrontierMap.Volcano;

    private void PositionEmber(FrontierVolcano.Look look)
    {
        float width=_observing?Width:SidebarLeft;
        float minimum=MinimumViewZoom();
        _zoom=Math.Clamp(Min(width/look.Span,Height/(look.Span*.54f)),minimum,Max(minimum,4f));
        _cameraX=_viewOriginX+look.X*Zoom-width*.50f;
        _cameraY=_viewOriginY+(_volcanic!.Origin+15+look.Y-_volcanic.Rules.Relief*15)*Zoom-Height*.50f;
        ClampCamera();
    }
}
#endif
