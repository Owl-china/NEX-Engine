#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

// The span is an additional surface. Terrain, original tile levels and sea depth stay intact.
public sealed class BridgeSpan
{
    public int X {get;}
    public int Y {get;}
    public bool AlongX {get;}
    public int Cells {get;}
    public int Width {get;}
    public int Level {get;}
    internal int GroundOffset {get;set;}=-1;
    public bool AllowUnderpass {get;}
    public string Kind {get;}
    public float MaxHp {get;}
    public float Hp {get;internal set;}
    public bool Intact => Hp>0;
    public bool OriginallyBroken {get;internal set;}
    public bool Repaired {get;internal set;}
    public int Gap {get;internal set;}
    private readonly List<(int X,int Y)> huts=new();
    public IReadOnlyList<(int X,int Y)> Huts=>huts;
    private readonly Dictionary<int,(string File,int Frame)> art=new();

    internal BridgeSpan(int x,int y,bool alongX,int cells,int width,int level,bool intact,
        bool allowUnderpass,string kind,float hp)
    {
        X=x;Y=y;AlongX=alongX;Cells=cells;Width=width;Level=level;
        AllowUnderpass=allowUnderpass;Kind=kind;MaxHp=hp;Hp=intact?hp:0;
        Gap=cells/2;
    }

    public bool Contains(int x,int y) => (uint)(x-X)<(AlongX?Cells:Width) && (uint)(y-Y)<(AlongX?Width:Cells);
    public (int X,int Y) At(int offset,int lane) => AlongX ? (X+offset,Y+lane) : (X+lane,Y+offset);
    internal void AddHut(int x,int y)
    {
        if(!huts.Contains((x,y)))huts.Add((x,y));
    }
    public void SetArt(int offset,string file,int frame,int lane=0)
    {
        if((uint)offset<Cells && (uint)lane<Width)art[offset*Width+lane]=(file,frame);
    }
    public (string File,int Frame)? Art(int offset,int lane=0) =>
        art.TryGetValue(offset*Width+lane,out var data)?data:null;
}

public sealed partial class Unit
{
    internal sealed record BridgeOrder(BridgeSpan Span,int X,int Y,bool Hut,int Owner);
    internal BridgeOrder? BridgeWork;
}

public sealed partial class GameWorld
{
    private readonly List<BridgeSpan> _bridges=new();
    private BridgeSpan?[]? _bridgeCells;
    public IReadOnlyList<BridgeSpan> Bridges=>_bridges;
    public int BridgeVersion {get;private set;}
    private RuleRow? _bridgeRules;
    private RuleRow BridgeRules=>_bridgeRules??=BattleRules.Active?.Row("NexBridges")
        ??new RuleRow(new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase));
    public BridgeSpan? BridgeAt(int x,int y) => _bridgeCells!=null && IsInside(x,y)?_bridgeCells[y*Width+x]:null;

    public BridgeSpan? AddBridge(int x,int y,bool alongX,int cells,int width,int level,bool intact,
        bool allowUnderpass,string kind,bool mapArt=false)
    {
        int nx=alongX?cells:width,ny=alongX?width:cells;
        if(!BridgeRules.Has("Enabled",true) || cells<=0 || width<=0 || level<0 || level>byte.MaxValue
            || x<0 || y<0 || nx>Width-x || ny>Height-y)return null;
        for(int j=y;j<y+ny;j++)
        for(int i=x;i<x+nx;i++)if(BridgeAt(i,j)!=null)return null;
        var span=new BridgeSpan(x,y,alongX,cells,width,level,intact,allowUnderpass,kind,
            BridgeRules.Value("Strength",1500,1,1000000));
        span.OriginallyBroken=!intact && mapArt;
        _bridgeCells??=new BridgeSpan?[Width*Height];
        for(int j=y;j<y+ny;j++)Array.Fill(_bridgeCells,span,j*Width+x,nx);
        _bridges.Add(span);
        RegisterGround(span,nx,ny);
        BridgeVersion++;
        return span;
    }

    public void LinkBridgeHut(BridgeSpan span,int x,int y)
    {
        if(!IsInside(x,y) || BridgeAt(x,y)!=null || !_bridges.Contains(span))return;
        span.AddHut(x,y);
        if(TerrainAt(x,y)==TerrainType.Clear)FillTerrain(x,y,1,1,TerrainType.Rock);
    }

    public bool DamageBridge(int x,int y,float damage)
    {
        if(!(damage>0) || !float.IsFinite(damage) || BridgeAt(x,y) is not {Intact:true} b
            || !BridgeRules.Has("Destroyable",true))return false;
        if(damage<b.Hp){b.Hp-=damage;return true;}
        // Snapshot the upper layer before withdrawing it. A ship at the same point is unaffected.
        List<Unit>? falling=null;
        foreach(var u in _units)
            if(!u.IsDead && !u.IsLoaded && b.Contains((int)u.X,(int)u.Y) && OnBridge(u))
                (falling??=new()).Add(u);
        b.Gap=Math.Clamp(b.AlongX?x-b.X:y-b.Y,0,b.Cells-1);
        b.Hp=0;
        BridgeVersion++;
        if(falling!=null)
        {
            float amount=BridgeRules.Value("CollapseDamage",1000000,0,1000000);
            int search=BridgeRules.Int("LandingSearch",5,0,32);
            foreach(var u in falling)
            {
                u.Stop();
                if(amount>0)DamageUnit(u,amount);
                if(u.IsDead)continue;
                var end=b.At((b.AlongX?u.X-b.X:u.Y-b.Y)<b.Cells*.5f?-1:b.Cells,b.Width/2);
                SettleUnit(u,FindFooting(u,new(u.X,u.Y),new(end.X+.5f,end.Y+.5f),search));
            }
            RebuildUnitCells();
        }
        return true;
    }

    public bool BridgeEngineer(Unit u) => u.Type==ProductCatalog.EngineerType && !u.IsDead && !u.IsLoaded &&
        !u.InMotion && !u.Suspended && u.BoardingTransport==null && BridgeRules.Has("EngineerRepair",true);

    public BridgeSpan? BridgeRepairTarget(int x,int y)
    {
        if(_bridgeCells==null || !IsInside(x,y))return null;
        if(BridgeAt(x,y) is {} deck)
            return deck.Hp<deck.MaxHp && BridgeRules.Has("ClickDeck",true)?deck:null;
        foreach(var span in _bridges)
            if(span.Hp<span.MaxHp && HasHut(span,x,y))return span;
        return null;
    }

    private static bool HasHut(BridgeSpan b,int x,int y)
    {
        foreach(var hut in b.Huts)if(hut==(x,y))return true;
        return false;
    }

    private float BridgeReach=>BridgeRules.Value("RepairRange",1.25f,.5f,4);
    private static bool NearBridgeWork(float x,float y,int tx,int ty,float reach)
    {
        float dx=x-tx-.5f,dy=y-ty-.5f;
        return dx*dx+dy*dy<=reach*reach;
    }

    // Resolve the nearest reachable working position, including the opposite bank if needed.
    public bool OrderBridgeRepair(Unit u,int x,int y)
    {
        if(!BridgeEngineer(u) || BridgeRepairTarget(x,y) is not {} bridge || GetUnit(u.Id)!=u)return false;
        bool onHut=HasHut(bridge,x,y);
        var choices=new List<(int X,int Y)>();
        if(onHut)choices.Add((x,y));
        else if(bridge.Huts.Count>0)choices.AddRange(bridge.Huts);
        else if(BridgeRules.Has("RepairAtEnds",true))
        {
            choices.Add(bridge.At(-1,bridge.Width/2));
            choices.Add(bridge.At(bridge.Cells,bridge.Width/2));
        }
        if(choices.Count==0)return false;
        float reach=BridgeReach;
        RefreshReservations();
        (int X,int Y) chosen=default;
        var path=_infantryPathfinder.FindInfantryStop(u,(sx,sy)=>{
            if(ReservedByOther(u,(sx,sy)))return false;
            foreach(var site in choices)
                if(IsInside(site.X,site.Y) && NearBridgeWork((sx+.5f)/2,(sy+.5f)/2,site.X,site.Y,reach))
                {chosen=site;return true;}
            return false;
        });
        if(path==null)return false;
        InterruptMoveJobs(u);
        _plans.Remove(u);
        u.SetMovePriority(++_moveOrderSequence);
        u.MoveAlong(ToWaypoints(path,2));
        u.BridgeWork=new(bridge,chosen.X,chosen.Y,bridge.Huts.Count>0,u.Owner);
        return true;
    }

    private bool AdvanceBridgeWork(Unit u,ref List<Unit>? consumed)
    {
        if(u.BridgeWork is not {} job)return false;
        if(!BridgeEngineer(u) || u.Owner!=job.Owner || u.Target!=null || job.Span.Hp>=job.Span.MaxHp)
        {u.BridgeWork=null;return false;}
        if(!NearBridgeWork(u.X,u.Y,job.X,job.Y,BridgeReach))
        {
            if(u.State!=UnitState.Moving)u.BridgeWork=null;
            return true;
        }
        u.Stop();
        foreach(var b in _bridges)
        {
            if(b!=job.Span && !(job.Hut && HasHut(b,job.X,job.Y)))continue;
            if(b.Hp>=b.MaxHp)continue;
            b.Hp=b.MaxHp;
            b.OriginallyBroken=false;
            b.Repaired=true;
            BridgeVersion++;
        }
        PushSound(BridgeRules["RepairSound"],(u.X,u.Y));
        if(BridgeRules.Has("ConsumeEngineer",true))(consumed??=new()).Add(u);
        return true;
    }
}
#endif
