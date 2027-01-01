using System;

namespace Nex.Core;

public sealed partial class Pathfinder
{
    private (int X,int Y) PositionOf(int node)
    {
#if NEX_BETA
        if(node>=_walkable.Length)node=_world.GroundCell(node-_walkable.Length);
#endif
        return (node%_width,node/_width);
    }

#if NEX_BETA
    private bool _driveBelow, _startsBelow;

    private void PrepareGroundNodes()
    {
        _driveBelow=_resolution==1 && _world.GroundNodeCount!=0 &&
            Profile is MarineAccess.Track or MarineAccess.Wheel or MarineAccess.Heavy or MarineAccess.Miner;
        if(!_driveBelow)return;
        int size=_walkable.Length+_world.GroundNodeCount;
        if(_cost.Length>=size)return;
        Array.Resize(ref _cost,size);
        Array.Resize(ref _parent,size);
        Array.Resize(ref _seen,size);
        Array.Resize(ref _hint,size);
        Array.Resize(ref _next,size);
    }

    private int StartNode(int x,int y) => _driveBelow && _startsBelow &&
        _world.BridgeAt(x,y) is {GroundOffset:>=0} ? FloorNode(x,y) : y*_width+x;

    private int FloorNode(int x,int y) => _walkable.Length+_world.GroundSlot(x,y);

    private float RoadCost(int x,int y,bool lower)
    {
        if(!lower)return TravelCost(x,y);
        if(_world.Sea is not {} sea || sea.KindAt(x,y)==WaterKind.None)return 1;
        float speed=sea.Speed(x,y,Profile);
        return speed>0 ? 1/speed : float.PositiveInfinity;
    }

    internal bool GroundFits(int x,int y,int radius,bool crush,MarineAccess profile)
    {
        for(int j=y-radius;j<=y+radius;j++)
        for(int i=x-radius;i<=x+radius;i++)
        {
            if(_world.BridgeAt(i,j)!=null)
            {
                if(!_world.CanDriveBelow(i,j,crush))return false;
            }
            else if(!_world.IsPassable(i,j,crush))return false;
            if(!_world.CanStep(x,y,i,j,true))return false;
            if(_world.Sea is {} sea && sea.KindAt(i,j)!=WaterKind.None && sea.Speed(i,j,profile)<=0)return false;
        }
        return true;
    }

    private bool OpenBelow(int x,int y)
    {
        if(_avoidRadiusSquared>0)
        {
            float dx=x+.5f-_avoidX,dy=y+.5f-_avoidY;
            if(dx*dx+dy*dy<_avoidRadiusSquared)return false;
        }
        return GroundFits(x,y,_clearance,_crushDecorations,Profile) &&
            (_terrainOnly || !_world.RouteInfantryAt(x,y,true));
    }

    private bool DriveStep(int x,int y,bool lower,int nx,int ny,out bool next)
    {
        if(!_world.DriveEdge(x,y,lower,nx,ny,_crushDecorations,out next))return false;
        return next ? OpenBelow(nx,ny) : IsWalkable(nx,ny);
    }

    // Search, shortcut testing and actual driving use exactly the same transition.
    // Both orthogonal exits of a diagonal must lead to the same destination layer.
    private bool CrossStep(int x,int y,bool lower,int nx,int ny,out bool next)
    {
        if(!DriveStep(x,y,lower,nx,ny,out next))return false;
        if(x==nx || y==ny)return true;
        return DriveStep(x,y,lower,nx,y,out bool hor) && DriveStep(x,y,lower,x,ny,out bool vert) &&
            _world.DriveEdge(nx,y,hor,nx,ny,_crushDecorations,out bool a) && a==next &&
            _world.DriveEdge(x,ny,vert,nx,ny,_crushDecorations,out bool b) && b==next;
    }

#endif
}
