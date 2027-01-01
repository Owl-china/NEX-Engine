#if NEX_BETA
using System;
using System.Collections.Generic;

namespace Nex.Core;

public sealed partial class Unit
{
    // Stop and order changes keep the occupied surface. Only a committed
    // position change can switch surfaces, never a path probe or render sample.
    internal BridgeSpan? BelowSpan;

    private void EnterBridgeCell(int x,int y)
    {
        if(TerrainProbe?.World is not { GroundNodeCount: >0 } world || !IsVehicle || IsAircraft)return;
        var next=world.BridgeAt(x,y);
        if(next==BelowSpan)return;
        BelowSpan=next!=null && GameWorld.BySide(next,(int)X,(int)Y) &&
            world.CanDriveBelow(x,y,CanCrushDecorations) && !GameWorld.UsesUnderpass(this) ? next : null;
    }
}

public sealed partial class GameWorld
{
    // Append only span footprints to the ordinary vehicle graph. Each extra
    // node decodes to the same ground coordinate as its independent deck node.
    private readonly List<int> _groundNodes=new();
    private bool[]? _nearGround;
    internal int GroundNodeCount=>_groundNodes.Count;
    private int _driveClearance;

    private void RegisterGround(BridgeSpan span,int width,int height)
    {
        if(!span.AllowUnderpass || !BridgeRules.Has("GroundUnderpass",true))return;
        _driveClearance=BridgeRules.Int("GroundClearance",2,1,32);
        if(span.Level<_driveClearance)return;
        span.GroundOffset=_groundNodes.Count;
        _nearGround??=new bool[Width*Height];
        int first=Math.Max(0,span.X-1),last=Math.Min(Width,span.X+width+1);
        for(int y=Math.Max(0,span.Y-1);y<Math.Min(Height,span.Y+height+1);y++)
            Array.Fill(_nearGround,true,y*Width+first,last-first);
        for(int y=span.Y;y<span.Y+height;y++)
        for(int x=span.X;x<span.X+width;x++)_groundNodes.Add(y*Width+x);
    }

    internal int GroundCell(int slot)=>_groundNodes[slot];
    internal bool NearGround(int x,int y)=>_nearGround!=null && IsInside(x,y) && _nearGround[y*Width+x];
    internal int GroundSlot(int x,int y)
    {
        var span=BridgeAt(x,y)!;
        return span.GroundOffset+(y-span.Y)*(span.AlongX?span.Cells:span.Width)+x-span.X;
    }

    public bool CanDriveBelow(int x,int y,bool crush=false)
    {
        if(BridgeAt(x,y) is not {GroundOffset:>=0} span || IsBlockedByStructure(x,y))return false;
        var land=TerrainAt(x,y);
        if(land!=TerrainType.Clear && !(crush && land==TerrainType.Decoration))return false;
        int rise=_foundations?[y*Width+x]==FoundationKind.Slope ? TerrainHeight.SlopeRise : 0;
        return span.Level-LevelAt(x,y)-rise>=_driveClearance;
    }

    internal static bool BySide(BridgeSpan span,int x,int y) => span.AlongX
        ? (uint)(x-span.X)<span.Cells && (y==span.Y-1 || y==span.Y+span.Width)
        : (uint)(y-span.Y)<span.Cells && (x==span.X-1 || x==span.X+span.Width);

    // A wide hull reaches the side before its centre. The overhanging portion
    // must fit on the ground plane, while the approach to an end stays elevated.
    internal bool SideClearance(int x,int y,int i,int j,bool crush)
    {
        if(BridgeAt(i,j) is not {GroundOffset:>=0} span || BridgeAt(x,y)!=null)return false;
        return (span.AlongX ? (uint)(x-span.X)<span.Cells : (uint)(y-span.Y)<span.Cells) &&
            CanDriveBelow(i,j,crush) && CanStep(x,y,i,j,true);
    }

    public bool UnderBridge(Unit u) => !u.IsLoaded && !u.IsAircraft &&
        BridgeAt((int)u.X,(int)u.Y) is {} span && (u.BelowSpan==span || UsesUnderpass(u));

    // Also classify the leading edge of the hull before the centre crosses.
    private bool OnLowerSurface(Unit u,BridgeSpan span) => UsesUnderpass(u) || u.BelowSpan==span ||
        (u.IsVehicle && span.GroundOffset>=0 && BySide(span,(int)u.X,(int)u.Y));

    private bool LowerAt(Unit u,int x,int y) => BridgeAt(x,y) is {} span
        ? OnLowerSurface(u,span) : UsesUnderpass(u);

    // The end connects to the elevated deck, the side to original terrain.
    // Crossing an internal edge never permits a change of height layer.
    internal bool DriveEdge(int x,int y,bool below,int nx,int ny,bool crush,out bool nextBelow)
    {
        var a=BridgeAt(x,y);
        var b=BridgeAt(nx,ny);
        nextBelow=b!=null && (a==b ? below : BySide(b,x,y));
        if(!below && !nextBelow)return DeckStep(x,y,nx,ny);
        if(a!=b && ((a!=null && (!below || !BySide(a,nx,ny))) || (b!=null && !nextBelow)))return false;
        return (!nextBelow || CanDriveBelow(nx,ny,crush)) && CanStep(x,y,nx,ny,true);
    }

    private bool SeparateLevels(Unit a,float x,float y,Unit b)
    {
        if(BridgeVersion==0)return false;
        var span=BridgeAt((int)x,(int)y) is {Intact:true} at ? at : BridgeAt((int)b.X,(int)b.Y);
        return span is {Intact:true} && OnLowerSurface(a,span)!=OnLowerSurface(b,span);
    }
}
#endif
