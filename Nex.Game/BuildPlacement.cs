using System;
using Nex.Core;

namespace Nex.App;

/// <summary>建造落点判定结果。Ready 以外都不能落子，预览与点击都按它变色。</summary>
public enum PlacementStatus
{
    /// <summary>地形、占位、资金都通过，可以放置。</summary>
    Ready,

    /// <summary>光标在地图之外，预览应当收起。</summary>
    Outside,

    /// <summary>占地内有不可建造的地形或地基不合要求。</summary>
    Terrain,

    /// <summary>占地范围与已有建筑重叠。</summary>
    Occupied,

    /// <summary>占地范围里站着单位。</summary>
    Blocked,

    /// <summary>离己方已完工建筑太远，超出建造范围。</summary>
    OutOfRange,

    /// <summary>同时施工的己方建筑已经到上限，得等某座完工。</summary>
    ConstructionLimit,

    /// <summary>资金不足。</summary>
    NoCredits,
}

/// <summary>一次落点判定的结果：吸附后的左上角格，以及能不能放。</summary>
public readonly record struct PlacementResult(int OriginX, int OriginY, PlacementStatus Status)
{
    public bool CanPlace => Status == PlacementStatus.Ready;
}

/// <summary>
/// 建造预览与网格吸附：把光标换算成地图格、按建筑占地居中吸附到格子上，
/// 再逐格检查地形、建筑、单位与资金。
/// 预览绘制与点击落子共用这一份判定，看到绿框就一定能放下，看到红框就落不下去。
/// 逻辑不依赖渲染，可单独测试。
/// </summary>
public static class BuildPlacement
{
    /// <summary>
    /// 建造范围：新建筑占地与己方已完工建筑的间隔不得超过这么多格（横纵都算）。
    /// 原版只能贴着基地往外扩，这里取 2 格，既能贴着现有建筑放，也允许空出一小段路。
    /// </summary>
    public const int Radius = 2;

    /// <summary>
    /// 把光标所在格换算成建筑占地的左上角格。
    /// 占地为偶数时没有正中心，按整数除法的约定偏左上，与原版落点手感一致。
    /// </summary>
    public static (int X, int Y) SnapOrigin(float tileX, float tileY, int width, int height)
    {
        var cellX = (int)MathF.Floor(tileX);
        var cellY = (int)MathF.Floor(tileY);

        return (cellX - (width - 1) / 2, cellY - (height - 1) / 2);
    }

#if NEX_BETA
    /// <summary>选址期间科技条件可能变化。已放置的超级武器不允许重复建造。</summary>
    public static bool CanSelect(GameWorld world, string type)
    {
        const int owner = Scenario.PlayerOwner;
        if (!world.HasCompletedStructure(owner, BuildingCatalog.ConstructionYard)
            || !world.IsUnlocked(owner, type)) return false;
        if (BattleRules.For(type)==null && GameWorld.IsSuperWeaponStructure(type))
            foreach (var building in world.Structures)
                if (building.Owner == owner && !building.IsDead && building.Type == type) return false;
        return true;
    }
#endif

#if NEX_BETA
    /// <summary>按行输出占地提示。整栋的限制与单格阻挡分开，点击仍以 Evaluate 为准。</summary>
    public static void PreviewCells(GameWorld world, BuildingDefinition definition,
        PlacementResult result, Span<bool> blocked)
    {
        int w = definition.Width, h = definition.Height;
        blocked = blocked[..(w * h)];
        blocked.Clear();
        if (result.Status is PlacementStatus.Ready or PlacementStatus.NoCredits or
            PlacementStatus.ConstructionLimit or PlacementStatus.Outside) return;

        if (result.Status is PlacementStatus.Terrain or PlacementStatus.Occupied)
            world.MarkBlockedFoundation(result.OriginX, result.OriginY, w, h, definition.NeedsWater, blocked);
        // 范围与地形都可能先于单位判定返回，仍标出所有被单位占用的格。
        for (int i = 0; i < blocked.Length; i++)
            blocked[i] |= world.HasUnitAt(result.OriginX + i % w, result.OriginY + i / w);
    }
#endif

    /// <summary>按建筑类型直接判定落点。</summary>
    public static PlacementResult Evaluate(GameWorld world, string type, float tileX, float tileY) =>
        Evaluate(world, BuildingCatalog.Get(type), tileX, tileY);

    /// <summary>
    /// 判定光标处能否放下这座建筑。
    /// 光标出了地图就返回 Outside（界面据此收起预览）；
    /// 贴边时把整块占地推进地图内，边缘几格也能正常建造，不会半个楼挂在图外。
    /// </summary>
    public static PlacementResult Evaluate(GameWorld world, BuildingDefinition definition,
        float tileX, float tileY)
    {
        if (tileX < 0f || tileY < 0f || tileX >= world.Width || tileY >= world.Height)
            return new PlacementResult(0, 0, PlacementStatus.Outside);

        var (originX, originY) = SnapOrigin(tileX, tileY, definition.Width, definition.Height);

        // 贴边吸附：整块占地夹进地图，边缘格同样可以建造
        originX = Math.Clamp(originX, 0, Math.Max(0, world.Width - definition.Width));
        originY = Math.Clamp(originY, 0, Math.Max(0, world.Height - definition.Height));

        return new PlacementResult(originX, originY, Classify(world, definition, originX, originY));
    }

    /// <summary>
    /// 逐格判定：地形、建筑、建造范围、单位依次检查，最后才看资金。
    /// 地形与占位比缺钱更硬，所以缺钱压在地图上时优先报红而不是报黄。
    /// </summary>
    private static PlacementStatus Classify(GameWorld world, BuildingDefinition definition,
        int originX, int originY)
    {
        var site = world.CheckBuildSite(originX, originY, definition.Width, definition.Height, definition.NeedsWater);
        if (site == BuildSiteStatus.Occupied)
            return PlacementStatus.Occupied;
        if (site != BuildSiteStatus.Ready)
            return PlacementStatus.Terrain;

        int adjacent=Radius;
#if NEX_BETA
        adjacent=BattleRules.For(definition.Type)?.Adjacent ?? Radius;
#endif
        if (!InBuildRadius(world, originX, originY, definition.Width, definition.Height, adjacent))
            return PlacementStatus.OutOfRange;

        for (var ty = originY; ty < originY + definition.Height; ty++)
            for (var tx = originX; tx < originX + definition.Width; tx++)
                if (world.HasUnitAt(tx, ty))
                    return PlacementStatus.Blocked;

        // 同时施工的建筑有上限：已经排满时先落红，等前面某座完工再放
        if (!world.CanStartConstruction(Scenario.PlayerOwner))
            return PlacementStatus.ConstructionLimit;

        return world.Credits >= definition.Cost ? PlacementStatus.Ready : PlacementStatus.NoCredits;
    }

    /// <summary>
    /// 新建筑是否贴着己方基地：与任意一座己方已完工建筑的横纵间隔都不超过 Radius 格。
    /// 施工中的建筑不算支点，拆掉基地后也不会凭空留下建造范围；
    /// 玩家还没有任何已完工建筑时不设限，避免开局或基地被夷平后无处可建。
    /// </summary>
    public static bool InBuildRadius(GameWorld world, int originX, int originY, int width, int height, int adjacent=Radius)
    {
#if NEX_BETA
        return world.WithinBase(Scenario.PlayerOwner,originX,originY,width,height,adjacent);
#else
        var hasAnchor = false;
        foreach (var structure in world.Structures)
        {
            if (structure.Owner != Scenario.PlayerOwner || structure.IsDead || structure.IsUnderConstruction)
                continue;

            hasAnchor = true;

            var gapX = Math.Max(Math.Max(originX - (structure.X + structure.Width), structure.X - (originX + width)), 0);
            var gapY = Math.Max(Math.Max(originY - (structure.Y + structure.Height), structure.Y - (originY + height)), 0);

            if (gapX <= adjacent && gapY <= adjacent)
                return true;
        }

        return !hasAnchor;
#endif
    }
}
