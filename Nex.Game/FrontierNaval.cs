#if NEX_BETA
using System;
using System.Numerics;
using Nex.Core;
using Nex.Engine;

namespace Nex.App;

public sealed partial class Ra2Game
{
    private static readonly string[] NavalLabels=["漩涡试航","小型沉船","中型沉船","大型沉船","深海沉船","定位漩涡","立即刷新"];
    private readonly Unit?[] _driftBoats=new Unit?[3], _lossBoats=new Unit?[3];
    private int _navalStart=-1, _navalView=-1;
    private float _navalStrikeAt=-1;
    internal void ConfigureNavalTrial(string? mode) => _navalStart=mode?.ToLowerInvariant() switch
    {
        "gyre"=>0, "small"=>1, "medium"=>2, "large"=>3, "deep"=>4, "locate"=>5, "refresh"=>6, _=>-1
    };

    private void ResetNavalTrials()
    {
        _focusGyreAfterStep=false;
        _lastGyreText=null;
        Array.Clear(_driftBoats);
        Array.Clear(_lossBoats);
        _navalStrikeAt=-1;
        _navalView=-1;
        if (NavalButtons && _navalStart>=0) BeginNavalTrial(_navalStart);
        _navalStart=-1;
    }

    private bool NavalButtons => InFrontier && Ember==null && _frontierView==8 && !_frontierFolded &&
        _frontierRules.Gyre && _frontierRules.NavalTrials;
    private float NavalStep=>Math.Min(Math.Min(101,FrontierStep*1.6f),(SidebarLeft-12)/NavalLabels.Length);
    private bool NavalEnabled(int index)=>index switch
    {
        0=>_frontierRules.Fleet && _waterDepth.Gyre!=null,
        5=>_waterDepth.Gyre!=null,
        6=>_waterDepth.Gyres is {CandidateCount:>0,RefreshPending:false},
        _=>_frontierRules.Fleet
    };
    private float NavalLeft=>(SidebarLeft-NavalStep*NavalLabels.Length)*.5f;
    private float NavalBarTop=>FrontierTop+FrontierBarHeight+4;
    private float NavalReadoutTop=>NavalBarTop+(_navalView is >=0 and <=4?68:37);
    private void DrawNavalButtons(int hit)
    {
        float step=NavalStep,y=NavalBarTop;
        if(_navalView is >=0 and <=4)DrawTrialReadout(y+37);
        DrawGyreReadout(NavalReadoutTop);
        for (int i=0;i<NavalLabels.Length;i++)
        {
            var label=NavalLabels[i];
            float x=NavalLeft+i*step;
            bool enabled=NavalEnabled(i),hot=enabled && hit==i;
            Renderer.Fill(x,y,step-1,33,.024f,hot?.27f:i>=5?.173f:.107f,hot?.31f:i>=5?.206f:.16f,.94f);
            if (i==_navalView) Renderer.Fill(x,y+30,step-1,3,.31f,.88f,.81f,1);
            int font=step<68?12:15;
            UiText.Draw(Renderer,label,x+(step-UiText.Measure(label,font).Width)*.5f,y+6,font,
                enabled?((byte)207,(byte)243,(byte)242):((byte)111,(byte)137,(byte)147));
        }
    }

    private static string ClassName(ShipClass tier) => tier switch
    {
        ShipClass.Small=>"小型", ShipClass.Medium=>"中型", ShipClass.Large=>"大型", _=>string.Empty
    };

    private string ShipStatus(Unit boat)
    {
        if (boat.IsDead)
        {
            if (_fleet.TryGetValue(boat,out var hull)) return hull.Motion.Loss.Deep ? "下沉淡出":"沉没中";
            foreach (ref readonly var burst in _breakups.Live)
                if (burst.Id==boat.Id) return "水下爆炸";
            return "已沉没";
        }
        if (_waterDepth.Gyre is not {} eye || boat.GyreStrength<=0) return "航行";
        var p=eye.Rules[boat.Ship.Class];
        if (boat.GyreStrength<1) return "受牵引";
        if (p.SinkAfter<=0) return "受困";
        if (boat.IsInvulnerable) return "受保护";
        return p.Thrust>0?"可驶离":"卷入中";
    }

    private void DrawTrialReadout(float y)
    {
        if (_navalView<0) return;
        float width=Math.Min(194,FrontierStep*3);
        var group=_navalView==0?_driftBoats:_lossBoats;
        for (int i=0;i<group.Length;i++)
        {
            if (group[i] is not {} boat) continue;
            float left=(SidebarLeft-width*group.Length)*.5f+i*width;
            string heading=_navalView==0 ? $"{ClassName(boat.Ship.Class)}  {DeckTitle(boat.Type)}" :
                ShipLossName(boat.Ship.Class,NavalRules.Active.Variant(boat.Ship.Class,i));
            string status=_navalView==0?ShipStatus(boat):DeckTitle(boat.Type);
            if (_navalView==4)
            {
                heading=$"{ClassName(boat.Ship.Class)}  {DeckTitle(boat.Type)}";
                status=boat.IsDead?ShipStatus(boat):"深海";
            }
            else if (_navalView>0 && boat.IsDead && !_fleet.ContainsKey(boat))
            {
                int variant=_breakupRules[boat.Ship.Class].Pick(i);
                if (_breakupRules.Enabled && _breakupRules.Limit>0) heading=BottomBurst.Name(boat.Ship.Class,variant);
                status=ShipStatus(boat);
            }
            Renderer.Fill(left,y,width-1,28,.025f,.087f,.128f,.85f);
            if (UiText.Measure(heading,14).Width+UiText.Measure(status,13).Width+25>width)
                heading=_navalView==0?ClassName(boat.Ship.Class):heading;
            UiText.Draw(Renderer,heading,left+9,y+4,14,(219,240,241));
            UiText.Draw(Renderer,status,left+width-10-UiText.Measure(status,13).Width,y+5,13,
                boat.IsDead?((byte)174,(byte)192,(byte)198):((byte)122,(byte)240,(byte)218));
            float limit=NavalRules.Active[boat.Ship.Class].SinkAfter;
            if (_navalView==0 && !boat.IsDead && limit>0 && boat.GyreExposure>0)
                Renderer.Fill(left,y+26,(width-1)*Math.Clamp(boat.GyreExposure/limit,0,1),2,.99f,.60f,.31f,1);
        }
    }

    private static string ShipLossName(ShipClass tier,int variant)=>(tier,variant) switch
    {
        (ShipClass.Small,1)=>"舰艏俯冲", (ShipClass.Small,2)=>"侧翻倒扣", (ShipClass.Small,3)=>"舰尾倒栽",
        (ShipClass.Medium,1)=>"舰艏灌水", (ShipClass.Medium,2)=>"侧倾回摆", (ShipClass.Medium,3)=>"舰尾翻沉",
        (ShipClass.Large,1)=>"重艏斜沉", (ShipClass.Large,2)=>"舷侧倾覆", _=>"分舱渐沉"
    };

    private void BeginNavalTrial(int view)
    {
        if (!NavalButtons || (uint)view>=NavalLabels.Length || !NavalEnabled(view))return;
        if(view==6)
        {
            _waterDepth.Gyres!.RequestRefresh();
            _focusGyreAfterStep=true;
            return;
        }
        if(view==5){LocateGyre();return;}
        bool current=view==0;
        var site=_waterDepth.Gyre;
        var cfg=_frontierRules;
        var center=current ? site!.Center : view==4 ? new Vector2(cfg.DeepTrialX+.5f,cfg.DeepTrialY+.5f)
            : new Vector2(cfg.TrialX+.5f,cfg.TrialY+.5f);
        string Hull(int tier)=>tier switch { 1=>cfg.SmallHull, 2=>cfg.MediumHull, _=>cfg.LargeHull };
        var ships=current ? _driftBoats : _lossBoats;
        // Never target the player's normal fleet. A second click cannot stack new ships on a live trial.
        if (!current && _navalStrikeAt>=0) return;
        if (!current && _breakups.Count>0)
            foreach (ref readonly var burst in _breakups.Live)
                foreach (var prior in ships)
                    if (prior?.Id==burst.Id) return;
        if (!current)
            foreach (var previous in ships)
                if (previous!=null && _fleet.TryGetValue(previous,out var track) && track.Motion.Flooding<1) return;
        for (int i=0;i<ships.Length;i++)
        {
            string type=Hull(current || view==4 ? i+1 : view);
            if (UnitRules.Get(type) is not {Naval:true} rule ||
                NavalRules.Active.Classify(type,rule.Weight).Class==ShipClass.None) continue;
            int radius=i switch { 0=>cfg.SmallRadius, 1=>cfg.MediumRadius, _=>cfg.LargeRadius };
            var delta=current ? i switch { 0=>new Vector2(-1,1), 1=>new Vector2(1,-1), _=>Vector2.One }
                * (site!.Rules.Radius*radius*.007071068f)
                : new Vector2(1,-1)*((i-1)*cfg.TrialSpacing);
            var at=center+delta;
            int x=(int)at.X,y=(int)at.Y;
            if (!_world.IsInside(x,y) || _world.TerrainAt(x,y)!=TerrainType.Water ||
                _waterDepth.Speed(x,y,MarineAccess.LargeShip)<=0) continue;
            if(current && ships[i] is {IsDead:false} priorBoat)
            {
                // Reuse the old test ship after relocation. No teleport or new large ship per cycle.
                if(!priorBoat.IsLoaded && Vector2.DistanceSquared(new(priorBoat.X,priorBoat.Y),center)>site!.Rules.Radius*site.Rules.Radius)
                    _world.OrderMove(priorBoat,center.X,center.Y);
                continue;
            }
            bool blocked=false;
            foreach (var u in _world.Units)
                if (!u.IsDead && !u.IsLoaded && !u.IsAirTarget && Vector2.DistanceSquared(new(u.X,u.Y),at)<1)
                    { blocked=true; break; }
            if (blocked) continue;
            var boat=ships[i]=_world.Spawn(type,Scenario.PlayerOwner,at.X,at.Y,rule.Speed);
            boat.SetBodyAngle(current ? MathF.Atan2(-delta.Y,-delta.X) : -.21f);
            if (!current && cfg.TrialSurface && boat.DiveRequested) boat.ToggleDive();
        }
        _navalView=view;
        if (!current) _navalStrikeAt=_world.MatchSeconds+cfg.TrialDelayMs*.001f;
        _zoom=Math.Clamp(SidebarLeft/(current ? site!.Rules.Radius*93 : cfg.TrialSpacing*195),.65f,current ? 3.2f : 3.5f);
        FocusPosition((int)center.X,(int)center.Y,SidebarLeft*.5f);
        if(current)
        {
            _cameraY+=Height*.062f;
            ClampCamera();
        }
        else
        {
            // Keep both the first impact and the underwater end of the shot clear of the command strip.
            _cameraY+=MathF.Min(Height*.145f,TileHeight*Zoom*1.72f);
            ClampCamera();
        }
        Console.WriteLine($"Frontier naval {NavalLabels[view]} center={center} radius={NavalRules.Active.Radius} zoom={Zoom:F2}");
    }

    private void StepNavalTrial()
    {
        if (_world.MatchSeconds<_navalStrikeAt) return;
        // Test submarines surface via the normal dive controller before taking a demonstration hit.
        if (_frontierRules.TrialSurface)
            foreach (var ship in _lossBoats)
                if (ship is {IsDead:false,IsSubmarine:true,DiveRequested:false,DiveProgress:>0}) return;
        _navalStrikeAt=-1;
        foreach (var ship in _lossBoats)
            if (ship is {IsDead:false,IsLoaded:false} && _world.TerrainAt((int)ship.X,(int)ship.Y)==TerrainType.Water)
                ship.TakeDamage(ship.Hp);
    }
}
#endif
