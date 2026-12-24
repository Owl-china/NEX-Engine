#if NEX_BETA
using System;
using System.Collections.Generic;
using System.IO;
using Nex.Core;
using Nex.Engine;
using V=System.Numerics.Vector2;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private sealed partial class Wildlife
    {
        // One immutable byte per cell after setup. Obstacles and units are checked separately.
        private enum Area : byte { None, Forest, Meadow, Desert, Snow, Fresh, Bank, UnclassifiedWater }
        private readonly Area[] _area;
        private readonly record struct Rule(Area Region,int Limit,int Minimum,int Delay);
        // Per-species ceiling, preferred minimum pack size, seconds before one slot can return.
        // Pack maximum and movement remain in species.json. Bears are solitary.
        private static Rule Habitat(string atlas)=>atlas switch
        {
            "RedFox"        => new(Area.Forest,20,1,150),
            "SikaDoe"       => new(Area.Forest,32,3,150),
            "SikaStag"      => new(Area.Forest,12,1,180),
            "WildBoar"      => new(Area.Forest,22,2,150),
            "Squirrel"      => new(Area.Forest,32,1,90),
            "GreyWolf"      => new(Area.Forest,12,2,210),
            "BrownBear"     => new(Area.Forest, 6,1,240),
            "Hare"          => new(Area.Meadow,30,2,90),
            "WildHorse"     => new(Area.Meadow,20,3,180),
            "Bison"         => new(Area.Meadow,16,3,210),
            "Antelope"      => new(Area.Meadow,28,3,150),
            "BactrianCamel" => new(Area.Desert,22,2,180),
            "Fennec"        => new(Area.Desert,20,1,120),
            "Lizard"        => new(Area.Desert,30,1,90),
            "Scorpion"      => new(Area.Desert,20,1,90),
            "ArcticFox"     => new(Area.Snow,20,1,150),
            "SnowHare"      => new(Area.Snow,28,2,90),
            "Reindeer"      => new(Area.Snow,28,3,180),
            "PolarBear"     => new(Area.Snow, 6,1,240),
            "Mallard"       => new(Area.Fresh,24,2,120),
            "Frog"          => new(Area.Bank,24,2,90),
            "Otter"         => new(Area.Bank,10,1,180),
            "FishSchool"    => new(Area.Fresh,18,1,90),
            _=>throw new InvalidDataException("Missing habitat for "+atlas)
        };

        private int Climate(int x,int y)=>_game._weatherLab?_game.TerrainZoneAt(x,y):
            _game._theater==TheaterProfile.Desert?ZoneDesert:_game._theater==TheaterProfile.Snow?ZoneSnow:ZoneTemperate;
        private bool Inside(int x,int y)=>_world.IsInside(x,y)&&(_game._mapCells==null||_game._mapCells[y*_side+x]);

        private void MapHabitats()
        {
            int valid=0;
            for(int y=0;y<_side;y++)
            for(int x=0;x<_side;x++)
            {
                if(!Inside(x,y))continue;
                valid++;
                int key=y*_side+x,zone=Climate(x,y);
                var terrain=_world.TerrainAt(x,y);
                int v=x+y-2*WeatherLabMap.Center;
                if(terrain==TerrainType.Water)
                {
                    if(zone!=ZoneTemperate)continue;
                    if(!_game._weatherLab)_area[key]=Area.UnclassifiedWater;
                    // The river connects to the ocean. Use the same inland divide as the bank
                    // vegetation plus an extra buffer upstream of the estuary.
                    else if(v>=80&&PlantingMap.InlandBank(x-y,v))_area[key]=Area.Fresh;
                    continue;
                }
                if(terrain!=TerrainType.Clear||_world.IsBeach(x,y)||_game._planting?.IsCoast(x,y)==true||
                    (_game._weatherLab&&v< -54))continue;
                bool forest=_game._weatherLab?WeatherLabMap.TreeDensity(x,y)>.3f:_game._planting?.InWoodland(x,y)==true;
                _area[key]=zone==ZoneDesert?Area.Desert:zone==ZoneSnow?Area.Snow:forest?Area.Forest:Area.Meadow;
            }
            if(!_game._weatherLab)ClassifyLakes(valid);
            for(int key=0;key<_area.Length;key++)
            {
                if(_area[key]!=Area.Fresh)continue;
                int x=key%_side,y=key/_side;
                for(int j=Math.Max(0,y-3);j<=Math.Min(_side-1,y+3);j++)
                for(int i=Math.Max(0,x-3);i<=Math.Min(_side-1,x+3);i++)
                {
                    int b=j*_side+i;
                    if(_area[b]==Area.Bank||_area[b]==Area.Fresh||(x-i)*(x-i)+(y-j)*(y-j)>9)continue;
                    if(Inside(i,j)&&Climate(i,j)==ZoneTemperate&&_world.TerrainAt(i,j)==TerrainType.Clear)
                        _area[b]=Area.Bank;
                }
            }
        }

        // Maps without hydrography: conservatively reject even diagonally sea-connected
        // water, large basins and puddles. Use the playable diamond, not just array bounds.
        private void ClassifyLakes(int valid)
        {
            var component=new List<int>();
            for(int start=0;start<_area.Length;start++)
            {
                if(_area[start]!=Area.UnclassifiedWater)continue;
                bool open=false;
                component.Clear();
                component.Add(start);
                _area[start]=Area.None;
                for(int p=0;p<component.Count;p++)
                {
                    int x=component[p]%_side,y=component[p]/_side;
                    for(int j=y-1;j<=y+1;j++)
                    for(int i=x-1;i<=x+1;i++)
                    {
                        if(!Inside(i,j)){open=true;continue;}
                        int key=j*_side+i;
                        if(_area[key]!=Area.UnclassifiedWater)continue;
                        _area[key]=Area.None;
                        component.Add(key);
                    }
                }
                if(!open&&component.Count>=24&&component.Count<=valid/8)
                    foreach(int key in component)_area[key]=Area.Fresh;
            }
        }

        private V Roam(Pack pack)
        {
            for(int i=0;i<5;i++)
            {
                var target=pack.Home+Scatter(4.6f);
                if(Land(target,pack.Kind))return target;
            }
            return pack.Home;
        }

        private bool SpawnSite(V p,Species kind,Area region)
        {
            int x=(int)p.X,y=(int)p.Y;
            return Land(p,kind)&&_area[y*_side+x]==region&&!_world.HasUnitAt(x,y)&&!_world.HasVehicleAt(x,y);
        }

        private void Join(Pack g,V p)
        {
            g.Members.Add(new Animal(p,p-g.Home,_rand.NextSingle(),g.Kind)
                {Rest=_clock+.4f+_rand.NextSingle()*2.8f,Facing=_rand.Next(8)});
            Population++;
        }

        private bool Space(V p,float gap,bool homes)
        {
            int x=(int)p.X/Cell,y=(int)p.Y/Cell;
            for(int j=Math.Max(0,y-1);j<=Math.Min(y+1,_columns-1);j++)
            for(int i=Math.Max(0,x-1);i<=Math.Min(x+1,_columns-1);i++)
            {
                var sector=_sectors[j*_columns+i];
                if(sector==null)continue;
                foreach(var g in sector)
                {
                    if(homes){if(V.DistanceSquared(g.Home,p)<gap*gap)return false;}
                    else foreach(var a in g.Members)
                        if(V.DistanceSquared(a.Position,p)<gap*gap)return false;
                }
            }
            return true;
        }

        private void Populate(Species[] kinds,int total,bool custom)
        {
            MapHabitats();
            var sites=new List<int>[(int)Area.Bank+1];
            var available=new int[sites.Length];
            for(int i=1;i<sites.Length;i++)sites[i]=new();
            for(int key=0;key<_area.Length;key++)
                if(_area[key]!=Area.None)sites[(int)_area[key]].Add(key);
            for(int i=1;i<sites.Length;i++)
            {
                int cells=sites[i].Count;
                available[i]=custom||_game._wildLab?cells:
                    cells/((Area)i is Area.Bank or Area.Fresh?40:220);
            }
            var remaining=new int[kinds.Length];
            var rules=new Rule[kinds.Length];
            var pages=new Dictionary<(string,int),Sheet[]>();
            for(int i=0;i<kinds.Length;i++)
            {
                rules[i]=Habitat(kinds[i].Atlas);
                remaining[i]=custom?total:rules[i].Limit;
            }
            var occupied=new HashSet<int>();
            while(Population<total)
            {
                int sum=0;
                for(int i=0;i<kinds.Length;i++)
                    sum+=Math.Min(remaining[i],available[(int)rules[i].Region]);
                if(sum==0)break;
                int pick=_rand.Next(sum),index=0;
                while((pick-=Math.Min(remaining[index],available[(int)rules[index].Region]))>=0)index++;
                var rule=rules[index];
                var k=kinds[index];
                int region=(int)rule.Region;
                var cells=sites[region];
                bool placed=false;
                for(int attempt=0;attempt<64;attempt++)
                {
                    int key=cells[_rand.Next(cells.Count)];
                    V p=new(key%_side+.5f,key/_side+.5f);
                    if(occupied.Contains(key)||!SpawnSite(p,k,rule.Region)||
                        (!custom&&(!Space(p,k.Habitat=="Land"?10:7,true)||!Quiet((int)p.X,(int)p.Y))))continue;
                    int slot=_game.EcoStress?_packs.Count%_game._ecoSlots:0;
                    if(!pages.TryGetValue((k.Atlas,slot),out var close))
                    {
                        close=new Sheet[4];
                        for(int page=0;page<4;page++)close[page]=GetSheet(k.Atlas+".near"+page,slot,k.Motion.Frames);
                        pages[(k.Atlas,slot)]=close;
                    }
                    var g=new Pack(k,p,close,GetSheet(k.Atlas+".far",slot,k.Motion.Frames));
                    _packs.Add(g);
                    (_sectors[(int)p.Y/Cell*_columns+(int)p.X/Cell]??=new()).Add(g);
                    int max=k.Atlas is "BrownBear" or "PolarBear"?1:k.Group;
                    int size=Math.Min(_rand.Next(Math.Min(max,rule.Minimum),max+1),
                        Math.Min(total-Population,Math.Min(remaining[index],available[region])));
                    occupied.Add(key);
                    Join(g,p);
                    for(int retry=0;retry<24&&g.Members.Count<size;retry++)
                    {
                        var q=p+Scatter(2.8f);
                        if(SpawnSite(q,k,rule.Region)&&Space(q,.85f,false)&&(custom||Quiet((int)q.X,(int)q.Y))&&
                            occupied.Add((int)q.Y*_side+(int)q.X))Join(g,q);
                    }
                    g.Capacity=g.Members.Count;
                    available[region]-=g.Capacity;
                    remaining[index]-=g.Capacity;
                    placed=true;
                    break;
                }
                if(!placed)remaining[index]=0;
            }
            // Keep the observer's "next species" order independent of random placement.
            var order=new Dictionary<string,int>();
            for(int i=0;i<kinds.Length;i++)order[kinds[i].Atlas]=i;
            _packs.Sort((a,b)=>order[a.Kind.Atlas].CompareTo(order[b.Kind.Atlas]));
        }

        private readonly PriorityQueue<Pack,float> _pending=new();
        private void ScheduleRefill(Pack g,bool retry=false)
        {
            g.RefillAt=_clock+(retry?10:Habitat(g.Kind.Atlas).Delay)+_rand.NextSingle()*(retry?5:30);
            _pending.Enqueue(g,g.RefillAt);
        }

        // At most one due pack per frame, with no new sectors, groups or textures.
        private void Replenish()
        {
            if(!_pending.TryPeek(out var g,out float due)||due>_clock)return;
            _pending.Dequeue();
            bool added=false;
            if(g.Flight<_clock)
            {
                var rule=Habitat(g.Kind.Atlas);
                for(int i=0;i<8;i++)
                {
                    V p=i==0?g.Home:g.Home+Scatter(2.8f);
                    if(!SpawnSite(p,g.Kind,rule.Region)||!Space(p,1,false))continue;
                    var screen=_game.TileToScreen(p.X,p.Y);
                    float z=_game.Zoom,x=screen.X+30*z,y=screen.Y-_game.GroundLift(p.X,p.Y),pad=96*z;
                    if(x>=-pad&&x<=_game.SidebarLeft+pad&&y>=-pad&&y<=_game.Height+pad)continue;
                    if(!Quiet((int)p.X,(int)p.Y))continue;
                    Join(g,p);
                    added=true;
                    break;
                }
            }
            g.RefillAt=0;
            if(g.Members.Count<g.Capacity)ScheduleRefill(g,!added);
        }

        private bool Quiet(int x,int y)
        {
            for(int j=Math.Max(0,y-4);j<=Math.Min(_side-1,y+4);j++)
            for(int i=Math.Max(0,x-4);i<=Math.Min(_side-1,x+4);i++)
                if(_built.Contains(j*_side+i)||_world.HasUnitAt(i,j)||_world.HasVehicleAt(i,j))return false;
            return true;
        }
    }
}
#endif
