#if NEX_BETA
using System;
using System.Collections.Generic;
using System.Collections.Frozen;
using System.Globalization;

namespace Nex.Core;

public sealed record CliffTerrainRules(bool SpecialCliffs = true, bool ConnectedExits = true,
    int ExitRadius = 8, bool PreserveBase = true, bool SteepSlopes = true)
{
    private static FrozenSet<string> ParseSets(string names) =>
        names.Split(',',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .ToFrozenSet(StringComparer.OrdinalIgnoreCase);
    private static readonly FrozenSet<string> DefaultSets = ParseSets(
        "cliff,cliffa,cliffc,mclif,mclifa,mclifc,dcliff,wcliff,wclifa,wclifb,wclifc,mwclif,mwclfa,mwclfb,wcave,mwcave,ramp,clifx,mclfx,clifxl,cliffx,mclifx,wclifx,mwclfx,rmpx,rampx,crevas,w-a-,w-b-,w-c-,w-d-");
    // 首次加载 Active 时实例初始化器就需要 DefaultSets。
    public static CliffTerrainRules Active { get; set; } = new();
    public bool ConformVehicleShadows { get; init; } = true;
    public float VehicleShadowContact { get; init; } = .75f;
    public FrozenSet<string> CliffSets { get; init; } = DefaultSets;
    public bool IsCliffSet(string? name) => SpecialCliffs && name != null && CliffSets.Contains(name);

    public CliffTerrainRules Apply(Dictionary<string,Dictionary<string,string>> sections)
    {
        if (!sections.TryGetValue("CliffTerrain",out var fields)) return this;
        bool Flag(string key,bool previous) => fields.GetValueOrDefault(key)?.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" => true,
            "0" or "false" or "no" => false,
            _ => previous
        };
        return new(Flag(nameof(SpecialCliffs),SpecialCliffs),Flag(nameof(ConnectedExits),ConnectedExits),
            int.TryParse(fields.GetValueOrDefault(nameof(ExitRadius)),out int steps) ? Math.Clamp(steps,0,16) : ExitRadius,
            Flag(nameof(PreserveBase),PreserveBase),Flag(nameof(SteepSlopes),SteepSlopes))
        {
            ConformVehicleShadows = Flag(nameof(ConformVehicleShadows), ConformVehicleShadows),
            VehicleShadowContact = float.TryParse(fields.GetValueOrDefault(nameof(VehicleShadowContact)),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var weight) && float.IsFinite(weight)
                ? Math.Clamp(weight, 0f, 1f) : VehicleShadowContact,
            CliffSets = fields.TryGetValue(nameof(CliffSets),out var names) ? ParseSets(names) : CliffSets
        };
    }
}

public sealed partial class GameWorld
{
    // 工厂用占地内的门格。兵营、船坞先从正面可达的合法出口出发。
    // 只从能走到的格子扩展，不能越过岩壁或建筑直接挑另一侧的空位。
    private (int X,int Y)? ConnectedExit(Structure site,bool naval,int radius)
    {
        int ox = site.HasDoor ? site.DoorX : site.X + site.Width/2;
        int oy = site.HasDoor ? site.DoorY : site.Y + site.Height;
        bool Exit(int x) => IsPassable(x,oy,false,false,naval) &&
            (site.HasDoor || CanStep(x,oy-1,x,oy));
        if (Exit(ox) && !HasUnitAt(ox,oy)) return (ox,oy);
        radius = Math.Clamp(radius,0,16);
        if (radius == 0) return null;

        // 替补出口限于同一条正面边。多源广搜，不沿对角线剪穿两块障碍物。
        int side = 2*radius + 1;
        Span<byte> distance = stackalloc byte[side*side];
        distance.Clear();
        Span<int> queue = stackalloc int[side*side];
        int head=0, tail=0;
        int reach = site.HasDoor ? 0 : Math.Min(radius,site.Width/2);
        for (int d=0; d<=reach; d++)
        for (int dx=-d; dx<=d; dx+=Math.Max(1,2*d))
        {
            int x=ox+dx;
            if (x<site.X || x>=site.X+site.Width || !Exit(x)) continue;
            if (!HasUnitAt(x,oy)) return (x,oy);
            int seed=radius*side+radius+dx;
            distance[seed]=1;
            queue[tail++]=seed;
        }

        ReadOnlySpan<(int X,int Y)> offsets = [(0,1),(-1,0),(1,0),(0,-1)];
        while (head<tail)
        {
            int cell=queue[head++];
            if (distance[cell]>radius) continue;
            int col=cell%side,row=cell/side;
            int x=ox+col-radius, y=oy+row-radius;
            foreach (var step in offsets)
            {
                int u=col+step.X, v=row+step.Y;
                if ((uint)u>=side || (uint)v>=side) continue;
                int next=v*side+u;
                if (distance[next]!=0) continue;
                int nx=x+step.X, ny=y+step.Y;
                if (!IsPassable(nx,ny,false,false,naval) || !CanStep(x,y,nx,ny)) continue;
                if (!HasUnitAt(nx,ny)) return (nx,ny);
                distance[next]=(byte)(distance[cell]+1);
                queue[tail++]=next;
            }
        }
        // 保留已完工订单，待出口腾空后再生成。
        return null;
    }
}
#endif
