#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

internal sealed record FrontierRules
{
    internal bool Base {get;init;}=true;
    internal bool Fleet {get;init;}=true;
    internal int Tanks {get;init;}=4;
    internal int Credits {get;init;}=50000;
    internal int Seed {get;init;}=2741;
    internal int VolcanoScale {get;init;}=60;
    internal int MountainScale {get;init;}=62;
    internal int LavaRate {get;init;}=15;
    internal int AshDensity {get;init;}=100;
    internal int Trees {get;init;}=100;
    internal bool Reveal {get;init;}=true;

    internal FrontierRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if(!sections.TryGetValue("Frontier",out var v))return this;
        int Read(string key,int value,int min,int max) =>
            int.TryParse(v.GetValueOrDefault(key),out int n)?Math.Clamp(n,min,max):value;
        bool Flag(string key,bool value) => v.GetValueOrDefault(key)?.ToLowerInvariant() switch
        {
            "yes" or "1" or "true"=>true, "no" or "0" or "false"=>false, _=>value
        };
        return this with
        {
            Base=Flag(nameof(Base),Base), Fleet=Flag(nameof(Fleet),Fleet), Reveal=Flag(nameof(Reveal),Reveal),
            Tanks=Read(nameof(Tanks),Tanks,0,8), Credits=Read(nameof(Credits),Credits,0,999999),
            Seed=Read(nameof(Seed),Seed,0,1000000), Trees=Read(nameof(Trees),Trees,0,200),
            VolcanoScale=Read(nameof(VolcanoScale),VolcanoScale,35,70),
            MountainScale=Read(nameof(MountainScale),MountainScale,35,70),
            LavaRate=Read(nameof(LavaRate),LavaRate,0,30), AshDensity=Read(nameof(AshDensity),AshDensity,0,150)
        };
    }
}

public sealed partial class Ra2Game
{
    private bool InFrontier {get;set;}
    private FrontierRules _frontierRules=new();
    private FrontierCity? _frontierCity;
    private (string Label,int X,int Y)[] _frontierViews=[];
    private int _frontierView;
    private bool _frontierFolded;
    private float _frontierOldZoom;

    private MapFile GenerateFrontier()
    {
        var catalogs=Array.ConvertAll(_zoneCatalogs,t=>t??throw new InvalidDataException("五境前哨缺少剧场瓦片"));
        _frontierCity=new FrontierCity(catalogs[ZoneTemperate]);
        return FrontierMap.Generate(catalogs,_frontierCity,_frontierRules,out _labCorners,_plateaus);
    }

    private void PopulateFrontier()
    {
        _frontierCity?.Block(_world);
        PrepareFrontierRanges();
        _world.Fog.FullVisibility=_frontierRules.Reveal;
        FrontierMap.Deploy(_world,_playerFaction,_frontierRules,_volcanoPatrol,Ember?.Camp);
    }

    private void ConfigureFrontierGround()
    {
        for(int zone=0;zone<ZoneCount;zone++)
        {
            if(_groundViews[zone] is not {} view)continue;
            view.MapRamps=_mapRamps;
            view.GeneratedCorners=_labCorners;
            view.Geography=_matchLandscape;
            if(!RemasterSkirmish)continue;
            view.Landscape=_matchLandscape;
            if(MatchArt.Mountains)
                view.UseSkirmishMountains(zone switch {0=>"des",2=>"sno",_=>"tem"},
                    MatchArt.MountainStrength,_world,_map!,0,MatchArt.PeakWidth);
        }
    }

    private bool? FrontierTree(int x,int y)
    {
        if(FrontierMap.KeepClear(x,y) || FrontierMap.DistanceFromVent(x,y)<20 || InVolcanoApron(x,y))return null;
        float chance=TerrainZoneAt(x,y) switch
        {
            ZoneDesert => FrontierMap.Shore(x-y,x+y-2*FrontierMap.Center)<9 ? .32f : .064f,
            ZoneSnow => .29f,
            _ => .41f
        };
        return ClusterNoise(x,y)>.49f &&
            Hash01(x*3+11+_frontierRules.Seed,y*5+17)<chance*(_frontierRules.Trees*.01f);
    }

    private void FocusFrontier(int index)
    {
        _lavaView=0;
        _frontierView=(uint)index<_frontierViews.Length?index:0;
        if(Ember is {} layout)
        {
            PositionEmber(layout.Looks[_frontierView]);
            return;
        }
        var (_,x,y)=_frontierViews[_frontierView];
        // 看全十字街区和屋顶轮廓，山体上方保留烟柱空间。
        float span=_frontierView switch { 3=>1880, 4=>_frontierCaldera==null?1500:Math.Max(1580,1550*_frontierCaldera.Anchor.Scale), 2=>1430, 8=>890, >=6=>1050, _=>1250 };
        _zoom=Math.Clamp(Math.Min(SidebarLeft/span,Height/(span*.6f)),.55f,_frontierView==8?2f:1.7f);
        FocusPosition(x,y,SidebarLeft*.50f);
        if(_frontierView==4 && _frontierCaldera is {} land)
        {
            _cameraY+=80*land.Anchor.Scale*Zoom;
            ClampCamera();
        }
        if(_frontierView>=FrontierMap.LandViews.Length)
            Console.WriteLine($"Frontier {_frontierViews[_frontierView].Label} {x},{y} {_waterDepth[x,y].Kind} depth={_waterDepth.DepthAt(x+.5f,y+.5f):F2} bed={_waterDepth[x,y].Bed}");
    }

    private bool ShowFrontierBar=>InFrontier && !_observing && !_optionsOpen && !(FlightUI && _avHidden);
    private float FrontierStep=>Math.Clamp((SidebarLeft-42)/(_frontierViews.Length+1),46,62);
    private float FrontierLeft=>(SidebarLeft-FrontierStep*(_frontierViews.Length+1))/2;
    private float FrontierTop=>FrontierLeft<510?67:16;
    private int FrontierHit()
    {
        if(!ShowFrontierBar || Input.MouseY<FrontierTop || Input.MouseY>=FrontierTop+35)return -1;
        int index=(int)MathF.Floor((Input.MouseX-FrontierLeft)/FrontierStep);
        return index==_frontierViews.Length || !_frontierFolded && (uint)index<_frontierViews.Length ? index:-1;
    }
    private bool ClickFrontier()
    {
        int i=FrontierHit();
        if(i<0)return false;
        if(i==_frontierViews.Length)_frontierFolded=!_frontierFolded;
        else if(i==4 && i==_frontierView && _frontierCaldera?.Settings.Cycle==true)NextLavaView();
        else FocusFrontier(i);
        return true;
    }
    private void DrawFrontierBar()
    {
        int hit=FrontierHit(),count=_frontierViews.Length;
        float step=FrontierStep,top=FrontierTop;
        for(int i=_frontierFolded?count:0;i<=count;i++)
        {
            var text=i==count?(_frontierFolded?"定位":"收起"):_frontierViews[i].Label;
            float x=FrontierLeft+i*step;
            bool hot=hit==i,active=i==_frontierView;
            bool fire=Ember!=null;
            if(fire) Renderer.Fill(x,top,step-1,35,hot?.34f:.115f,hot?.145f:.072f,.067f,.93f);
            else Renderer.Fill(x,top,step-1,35,.025f,hot?.25f:.105f,hot?.29f:.15f,.89f);
            if(active||hot) Renderer.Fill(x,top+32,step-1,3,fire?1:.4f,fire?.56f:.89f,fire?.17f:.8f,1f);
            UiText.Draw(Renderer,text,x+(step-UiText.Measure(text,16).Width)*.5f,top+7,16,
                active?(fire?((byte)255,(byte)199,(byte)119):((byte)131,(byte)255,(byte)218)):((byte)218,(byte)235,(byte)241));
        }
    }
}
#endif
