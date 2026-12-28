#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

// A fresh, real GameWorld per take. Only the sandbox seeds buildings and charge.
// A and B deliberately do not appear in this class.
internal sealed class PowerTrial
{
    internal static string[] Order(RuleRow settings)
    {
        var list=(settings["Sequence"]??"Storm,Chrono,Nuke,Iron").Split(',',StringSplitOptions.TrimEntries);
        if(list.Length==4 && new HashSet<string>(list,StringComparer.OrdinalIgnoreCase)
            .SetEquals(new[]{"Storm","Chrono","Nuke","Iron"}))return list;
        return ["Storm","Chrono","Nuke","Iron"];
    }

    private readonly RuleRow _lab, _take;
    private readonly List<Unit> _squad=new();
    private bool _moving,_attacking,_warningSkipped,_tailSkipped;
    private readonly float _speed;
    internal readonly GameWorld World;
    internal readonly Structure Source;
    internal readonly int Index;
    internal readonly Vector2 Origin,Target;
    internal readonly float Fire,PanFrom,PanTo,FocusLift,SiteZoom,SiteLift,Zoom,Length,Lock;
    internal readonly float PairScale,PullAt,PullEnd,EndZoom,EndLift;
    internal readonly float SkipAt,SkipFade;
    internal float PilotTime {get;private set;}
    internal bool Fired {get;private set;}
    internal bool Rejected {get;private set;}
    internal float Skipped {get;private set;}
    internal float ReleaseAt {get;private set;}
    internal int Number => Source.Type switch {
        BuildingCatalog.WeatherControl=>0,BuildingCatalog.Chronosphere=>1,
        BuildingCatalog.SovietMissileSilo=>2,BuildingCatalog.SovietIronCurtain=>3,
        _=>throw new InvalidOperationException("演示条目需指向超级武器")};
    internal static readonly string[] Names=["闪电风暴","超时空传送","核弹","铁幕"];
    internal static readonly string[] LookA=["涡旋雷云","相位光环","凝结云环","分车护盾"];
    internal static readonly string[] LookB=["多点连击","双端电场","火球与蘑菇云","红色装甲"];
    internal string Name=>Names[Number];
    internal IReadOnlyList<Unit> Team=>_squad;
    internal string Stage
    {
        get
        {
            if(Rejected)return "释放失败";
            if(!Fired)return Number==1&&PilotTime>=Lock?"锁定车队":PilotTime>=PanFrom?"目标区":"设施就绪";
            return Number switch {
                0=>World.WeatherStrikeVersion==0?"积聚雷云":World.WeatherStorms.Count>0?"连续落雷":"云层消散",
                1=>_moving?"驶离":"跨岸传送",
                2=>World.MissileFlights.Count>0?(PilotTime<PanTo?"导弹升空":"弹头下降"):
                    World.MatchSeconds-Fire<GameWorld.NukeTravelTime+1?"引爆":PilotTime-Fire<GameWorld.NukeTravelTime+5?"蘑菇云":"辐射残留",
                _=>World.MatchSeconds>=ReleaseAt?"防护解除":_attacking?"拦截炮弹":_moving?"车队推进":"铁幕展开"};
        }
    }

    internal PowerTrial(GameWorld world,BattleRules rules,int index)
    {
        World=world;Index=Math.Clamp(index,0,3);
        _lab=rules.Row("SuperPowerLab");
        _take=rules.Row("SuperPowerLab."+Order(_lab)[Index]);
        int x=_take.Int("X",38,2,world.Width-3),y=_take.Int("Y",34,2,world.Height-3);
        Origin=new(x+.5f,y+.5f);
        Target=new(_take.Int("ToX",x,1,world.Width-2)+.5f,_take.Int("ToY",y,1,world.Height-2)+.5f);
        int sx=_lab.Int("LaunchX",22,1,world.Width-5),sy=_lab.Int("LaunchY",38,1,world.Height-5);
        _speed=_lab.Value("TargetSpeed",2.1f,.1f,10);
        SiteZoom=_lab.Value("SiteZoom",3.35f,.5f,5);
        SiteLift=_lab.Value("SiteLift",47,0,200);
        Zoom=_take.Value("Zoom",2,.5f,5);
        FocusLift=_take.Value("FocusLift",60,-160,320);
        Length=_take.Value("Length",12,2,120);
        PairScale=_take.Value("PairScale",.85f,.25f,1.5f);
        SkipAt=_take.Value("ShowRelease",Length,0,120);
        SkipFade=_lab.Has("SkipIdle",true) && _take["Building"]==BuildingCatalog.SovietIronCurtain?_take.Value("SkipFade",.35f,0,1):0;
        PullAt=_take.Value("PullAt",Length,0,120);
        PullEnd=Math.Max(PullAt+.05f,_take.Value("PullEnd",Length,0,120));
        EndZoom=_take.Value("EndZoom",Zoom,.5f,5);
        EndLift=_take.Value("EndLift",FocusLift,-160,320);
        Fire=Math.Min(Length-.25f,_take.Value("Fire",1.7f,.1f,119));
        PanFrom=_take.Value("PanStart",1.55f,0,120);
        PanTo=Math.Max(PanFrom+.05f,_take.Value("PanEnd",2.83f,0,120));
        Lock=_take.Value("Lock",Fire-.88f,0,Fire);
        int diagonal=_lab.Int("CanalDiagonal",10,-world.Width,world.Width);
        int half=_lab.Int("CanalHalfWidth",2,0,5);
        if(half>0)
            for(int yy=_lab.Int("CanalStart",6,0,world.Height-1);yy<=_lab.Int("CanalEnd",24,0,world.Height-1);yy++)
            for(int i=-half;i<=half;i++)
            {
                int xx=yy+diagonal+i;
                if(world.IsInside(xx,yy))world.FillTerrain(xx,yy,1,1,TerrainType.Water);
            }
        string type=_take["Building"]??throw new InvalidOperationException("缺少 SuperPowerLab 的 Building");
        world.PlayerFaction=type is BuildingCatalog.SovietIronCurtain or BuildingCatalog.SovietMissileSilo ?
            Faction.Soviet:Faction.Allied;
        Source=Place(type,Scenario.PlayerOwner,sx,sy)??throw new InvalidOperationException("超武演示设施位置不可建造 "+type);
        foreach(var part in Items(_lab["CampusPower"]))Place(part.Code,Scenario.PlayerOwner,sx+part.Dx,sy+part.Dy);
        foreach(var part in Items(_lab[Number<2?"CampusAllied":"CampusSoviet"]))
            Place(part.Code,Scenario.PlayerOwner,sx+part.Dx,sy+part.Dy);
        int owner=Number==1?Scenario.PlayerOwner:Scenario.EnemyOwner;
        foreach(var site in Items(_take["Sites"]))Place(site.Code,owner,x+site.Dx,y+site.Dy);
        foreach(var item in Items(_take["Vehicles"]))
        {
            var squad=Spawn(item,Number is 1 or 3?Scenario.PlayerOwner:Scenario.EnemyOwner);
            if(squad!=null)_squad.Add(squad);
        }
        world.Fog.RevealAll();
        Source.AdvanceSuperWeapon(_lab.Value("ReadyCharge",1,0,1));
    }

    private Structure? Place(string type,int owner,int x,int y)
    {
        var spec=BuildingCatalog.Get(type);
        return World.PlaceStructure(type,owner,x,y,spec.Width,spec.Height,0);
    }
    private Unit? Spawn((string Code,int Dx,int Dy) item,int owner)
    {
        Vector2 p=Origin+new Vector2(item.Dx,item.Dy);
        if(!World.IsInside(p.X,p.Y)||World.TerrainAt((int)p.X,(int)p.Y)==TerrainType.Water)return null;
        var unit=World.Spawn(item.Code,owner,p.X,p.Y,_speed);
        unit.SetBodyAngle(owner==Scenario.PlayerOwner?-.78f:2.32f);
        unit.CanRetreat=false;
        return unit;
    }
    private static IEnumerable<(string Code,int Dx,int Dy)> Items(string? line)
    {
        if(string.IsNullOrWhiteSpace(line))yield break;
        foreach(string item in line.Split('|',StringSplitOptions.RemoveEmptyEntries))
        {
            string[] v=item.Split(',',StringSplitOptions.TrimEntries);
            if(v.Length==3 && v[0].Length>0 &&
                int.TryParse(v[1],NumberStyles.Integer,CultureInfo.InvariantCulture,out int x) &&
                int.TryParse(v[2],NumberStyles.Integer,CultureInfo.InvariantCulture,out int y))
                yield return (v[0],x,y);
        }
    }

    // Advance the actual 60 Hz mechanism during the two long unattended intervals.
    // We never edit missile timers, storm schedules, invulnerability or the unit health table.
    private void Skip(float seconds)
    {
        int steps=Math.Clamp((int)(seconds/BattleClock.Step),0,7200);
        for(int j=0;j<steps;j++)World.Update(BattleClock.Step);
        Skipped+=steps*BattleClock.Step;
    }

    internal void BeforeStep(float next)
    {
        PilotTime=next;
        if(!Fired && !Rejected && next>=Fire)
        {
            Fired=Number==1 ?
                World.FireChronoFrom(Source,Origin.X,Origin.Y,Target.X,Target.Y):
                World.FireSuperWeapon(Source,Target.X,Target.Y);
            Rejected=!Fired;
            if(Fired && Number==3)
                ReleaseAt=World.MatchSeconds+(BattleRules.Active?.Combat.Frames("IronCurtainDuration")??GameWorld.IronCurtainDurationSeconds);
        }
        if(!Fired)return;
        if(Number==0 && !_warningSkipped && next>=PanTo)
        {
            _warningSkipped=true;
            if(_lab.Has("SkipIdle",true))
                Skip(MathF.Max(0,GameWorld.StormWarning-_take.Value("Lead",2.4f,.1f,60)));
        }
        if(!_moving && _take["Move"]!=null && next>=_take.Value("Move",Length,0,120))
        {
            _moving=true;
            var movement=new Vector2(_take.Value("MoveX",0,-40,40),_take.Value("MoveY",0,-40,40));
            foreach(var u in _squad)
            {
                if(u.IsDead)continue;
                var p=new Vector2(u.X,u.Y)+movement;
                if(World.IsInside(p.X,p.Y))World.OrderMove(u,p.X,p.Y);
            }
        }
        if(!_attacking && _take["Attack"]!=null && next>=_take.Value("Attack",Length,0,120))
        {
            _attacking=true;
            int i=0;
            foreach(var spec in Items(_take["Attackers"]))
                if(_squad.Count!=0 && Spawn(spec,Scenario.EnemyOwner) is {} a)
                    a.Attack(_squad[i++%_squad.Count]);
        }
        if(Number==3 && !_tailSkipped && next>=SkipAt)
        {
            _tailSkipped=true;
            if(_lab.Has("SkipIdle",true))Skip(MathF.Max(0,ReleaseAt-World.MatchSeconds-.54f));
        }
    }
}
#endif
