#if NEX_BETA
using System;
using System.Numerics;
using static System.MathF;

namespace Nex.Core;

public sealed partial class GameWorld
{
    private bool LegalGround(Unit u,Vector2 at)
    {
        if(!Vortex.OnMap(this,at) || !CanStandAt(u,at.X,at.Y))return false;
        // 正常行走允许涉浅滩，空投陆地车辆时不把水格选作停放点。
        return !u.IsVehicle || u.IsNaval || u.IsHovering || AccessOf(u)==MarineAccess.Amphibious ||
            TerrainAt((int)at.X,(int)at.Y)!=TerrainType.Water || BridgeAt((int)at.X,(int)at.Y) is { Intact: true };
    }

    // 风柱与技能共用落点规则。若被挡，在落点和起点附近选最近的空地。
    // 全部被占就交回正常的单位分离流程，不能把单位永久悬在高度 0。
    private Vector2 FindFooting(Unit u,Vector2 target,Vector2 start,int search)
    {
        Vector2? crowded=null;
        bool Test(Vector2 at)
        {
            if(!LegalGround(u,at))return false;
            if(!OverlapsOtherUnit(u,at.X,at.Y))return true;
            crowded??=at;
            return false;
        }
        for(int pass=0;pass<2;pass++)
        {
            Vector2 origin=pass==0 ? target : start;
            if(Test(origin))return origin;
            int x=(int)Floor(origin.X),y=(int)Floor(origin.Y);
            for(int n=0;n<=search;n++)
            {
                Vector2 best=default;
                float score=float.MaxValue;
                for(int j=-n;j<=n;j++)
                for(int i=-n;i<=n;i++)
                {
                    if(Max(Abs(i),Abs(j))!=n)continue;
                    Vector2 q=new(x+i+.5f,y+j+.5f);
                    float dist=Vector2.DistanceSquared(origin,q);
                    if(dist>=score || !Test(q))continue;
                    best=q;score=dist;
                }
                if(score<float.MaxValue)return best;
            }
        }
        if(crowded.HasValue)return crowded.Value;
        // 极端情况：起点在滞空期间也被改造成禁行地形。沿地图边界有界地查找合法地格。
        int sx=(int)start.X,sy=(int)start.Y;
        int edge=Math.Max(Math.Max(sx,Width-1-sx),Math.Max(sy,Height-1-sy));
        for(int n=search+1;n<=edge;n++)
        {
            for(int k=-n;k<=n;k++)
            {
                Vector2 q=new(sx+k+.5f,sy-n+.5f);
                if(LegalGround(u,q))return q;
                q.Y+=2*n;
                if(LegalGround(u,q))return q;
                q=new(sx-n+.5f,sy+k+.5f);
                if(LegalGround(u,q))return q;
                q.X+=2*n;
                if(LegalGround(u,q))return q;
            }
        }
        return start;
    }

    private static void SettleUnit(Unit u, Vector2 at)
    {
        u.TeleportTo(at.X,at.Y);
        u.BeginWorldStep();
        u.SeparationAnchorValid=false;
    }

    // External displacement is committed through the same grid and position notifications.
    private bool TryDrift(Unit u,Vector2 from,Vector2 step) => TryPlaceGroundStep(u,from,from+step);

    private bool TryPlaceGroundStep(Unit u,Vector2 from,Vector2 q)
    {
        if(!Vortex.OnMap(this,q) || !CanStandAt(u,q.X,q.Y) || OverlapsOtherUnit(u,q.X,q.Y) ||
            !(GroundNodeCount>0 && u.IsVehicle && !UsesUnderpass(u)
                ? DriveEdge((int)from.X,(int)from.Y,u.BelowSpan!=null,(int)q.X,(int)q.Y,u.CanCrushDecorations,out _)
                : CanStep((int)from.X,(int)from.Y,(int)q.X,(int)q.Y,UsesUnderpass(u))))return false;
        u.SetPosition(q.X,q.Y);
        return true;
    }
}
#endif
