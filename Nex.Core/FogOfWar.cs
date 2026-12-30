using System;

namespace Nex.Core;

/// <summary>一格战争迷雾的状态。</summary>
public enum FogState
{
    /// <summary>从未探索过：整格全黑，地形也看不见。</summary>
    Unexplored,

    /// <summary>探索过但当前没有视野：地形保留，整体压暗。</summary>
    Explored,

    /// <summary>当前被己方单位或建筑看到：正常显示。</summary>
    Visible,
}

/// <summary>
/// 战争迷雾：以玩家侧活着的单位与已完工建筑为视野源，逐格维护三态。
/// 只做逻辑，渲染层按状态决定压黑还是压暗，小地图与拾取共用同一份数据。
/// </summary>
public sealed class FogOfWar
{
    private readonly int _width;
    private readonly int _height;

    // 每格用两位保存状态，已探索包含当前可见。另用一张临时位图投影，完成后交换。
    private readonly ulong[] _explored;
    private ulong[] _visible, _projected;
    private readonly ulong _lastMask;
#if NEX_BETA
    private GameWorld? _world;
    private int _viewer;
    private bool _allVisible;
    private readonly System.Collections.Generic.HashSet<int> _announced=new();
    private readonly System.Collections.Generic.Dictionary<string, float> _profileSight = new(StringComparer.Ordinal);
    private readonly System.Collections.Generic.Dictionary<float, int[]> _sightRows = new();
#endif

    public FogOfWar(int width, int height)
    {
        _width = width;
        _height = height;
        int cells = checked(width * height);
        int words = (int)((cells + 63L) / 64);
        _lastMask = ulong.MaxValue >> (-cells & 63);
        _explored = new ulong[words];
        _visible = new ulong[words];
        _projected = new ulong[words];
    }

    public int Width => _width;

    public int Height => _height;
    public long Revision { get; private set; }
#if NEX_BETA
    // 局部测试地图的观测模式。仅当前世界生效，普通对局默认为关。
    public bool FullVisibility { get; set; }
#endif

    /// <summary>
    /// 按当前世界重新计算迷雾：玩家侧活着的单位与已完工建筑点亮视野圆，
    /// 本帧没有视野的格子从「可见」降为「已探索」，没走过的地方保持「未探索」。
    /// </summary>
    /// <param name="world">要观察的世界。</param>
    /// <param name="owner">玩家所在的归属，只有该归属的部队提供视野。</param>
    public void Recompute(GameWorld world, int owner)
    {
#if NEX_BETA
        if (_world != world || _viewer != owner) _announced.Clear();
        _world = world;
        _viewer = owner;
        var hasSpySat = world.HasActiveSatellite(owner);
        bool reveal = FullVisibility || hasSpySat && BattleRules.Active?.Economy.Has("SpySatRevealsUnits",true)==true;
#else
        var hasSpySat = world.HasCompletedStructure(owner, BuildingCatalog.SpySat);
        const bool reveal = false;
#endif

        if (!reveal) ProjectUnitSight(world, owner);

        // 工地可以提供本方普通视野。展开、打包以及敌方全局揭示仍须等到完工。
        foreach (var structure in world.Structures)
        {
            if (structure.IsDead) continue;
#if NEX_BETA
            if (structure.IsUnderConstruction && (structure.Owner != owner || structure.IsPacking ||
                BuildingCatalog.IsConstructionYard(structure.Type) || BattleRules.Active?.ConstructionSight != true)) continue;
#else
            if (structure.IsUnderConstruction) continue;
#endif
            if (structure.Owner != owner)
            {
#if NEX_BETA
                if(BattleRules.Active is not {} rules || !rules.Intel.Has("RevealToAll",true) ||
                    rules.Site(structure.Type)?.Data.Has("RevealToAll")!=true || !_announced.Add(structure.Id))continue;
#else
                continue;
#endif
            }

            if (!reveal)
                RevealCircle(structure.CenterX, structure.CenterY, SightRadiusForStructure(structure.Type));
        }

#if NEX_BETA
        // 即使全图可见，仍要消费上面新建筑的一次性揭示，并刷新观察者。
        if (reveal && _allVisible) return;
        _allVisible = reveal;
        if (reveal) FillMap(_projected);
#endif
        bool changed = hasSpySat && FillMap(_explored);
        for (int i = 0; i < _visible.Length; i++)
        {
            ulong next = _projected[i];
            if (next == _visible[i]) continue;
            _explored[i] |= next;
            changed = true;
        }
        (_visible, _projected) = (_projected, _visible);
        if (changed) Revision++;
    }

    private void ProjectUnitSight(GameWorld world, int owner)
    {
        Array.Clear(_projected);
#if NEX_BETA
        _profileSight.Clear(); // 仅在这次投影内共享。换规则、同一帧重算也必须重新取值。
#endif
        foreach (var unit in world.Units)
        {
            if (unit.Owner != owner || unit.IsDead)
                continue;

#if NEX_BETA
            if (unit.IsLoaded) continue;
            if (!_profileSight.TryGetValue(unit.ProfileType, out float radius))
                _profileSight.Add(unit.ProfileType, radius = SightRadiusForUnit(unit.ProfileType));
            radius = world.WeatherAt(unit.X,unit.Y).UnitSight(unit.PromotedSight(radius));
            if(unit.CameraUntil>world.MatchSeconds)radius=Math.Max(radius,unit.CameraSight);
            if (world.Avionics is { UnitAbilities:true } avionics && unit.PulseUntil > world.MatchSeconds && !unit.IsLoaded)
                radius = Math.Max(radius, avionics.ScanRadius);
#else
            var radius = SightRadiusForUnit(unit.ProfileType);
#endif
            RevealCircle(unit.X, unit.Y, radius);
        }
    }

#if NEX_BETA
    public void SetExploredArea(int x,int y,int radius,bool explored)
    {
        radius=Math.Clamp(radius,0,Math.Max(_width,_height));
        bool changed=false;
        for(int yy=Math.Max(0,y-radius);yy<=Math.Min(_height-1,y+radius);yy++)
        for(int xx=Math.Max(0,x-radius);xx<=Math.Min(_width-1,x+radius);xx++)
        {
            if ((xx - x) * (xx - x) + (yy - y) * (yy - y) > radius * radius) continue;
            int cell = yy * _width + xx;
            ulong mask = 1UL << (cell & 63);
            if ((_visible[cell >> 6] & mask) != 0) continue;
            ref ulong word = ref _explored[cell >> 6];
            ulong next = explored ? word | mask : word & ~mask;
            if (word == next) continue;
            word = next;
            changed = true;
        }
        if(changed)Revision++;
    }
    public void ForgetExploration()
    {
        _allVisible = false;
        Array.Clear(_explored);
        Array.Clear(_visible);
        Revision++;
    }
#endif

    /// <summary>把全图标成已探索（观战 / 截图调试用），仍保留敌方单位的真实视野限制。</summary>
    public void RevealAll()
    {
        if (FillMap(_explored)) Revision++;
    }

    // 最后一个字的空位始终为零，整图公开之后再次投影不能凭空多一次修订。
    private bool FillMap(ulong[] map)
    {
        int last = map.Length - 1;
        if (last < 0) return false;
        bool changed = map[last] != _lastMask;
        map[last] = _lastMask;
        for (int i = 0; i < last; i++)
        {
            if (map[i] == ulong.MaxValue) continue;
            map[i] = ulong.MaxValue;
            changed = true;
        }
        return changed;
    }

    /// <summary>某一格（格坐标）的迷雾状态；越界按未探索处理。</summary>
    public FogState StateAt(int x, int y)
    {
        if (!IsInside(x, y))
            return FogState.Unexplored;

        int cell = y * _width + x;
        ulong mask = 1UL << (cell & 63);
        if ((_visible[cell >> 6] & mask) != 0) return FogState.Visible;
        return (_explored[cell >> 6] & mask) != 0 ? FogState.Explored : FogState.Unexplored;
    }

    /// <summary>某一格（世界浮点坐标）的迷雾状态。</summary>
    public FogState StateAt(float x, float y) => StateAt((int)MathF.Floor(x), (int)MathF.Floor(y));

    /// <summary>该格当前是否在视野内。</summary>
    public bool IsVisible(int x, int y)
    {
        if (!IsInside(x, y)) return false;
        int cell = y * _width + x;
        return (_visible[cell >> 6] & (1UL << (cell & 63))) != 0;
    }

    public bool IsVisible(float x, float y) => IsVisible((int)MathF.Floor(x), (int)MathF.Floor(y));

    /// <summary>单位所在格当前是否在视野内。单位是点状站位，按脚下格判定。</summary>
    public bool IsVisible(Unit unit) =>
#if NEX_BETA
        !unit.IsLoaded && _world?.HiddenInWater(unit,_viewer)!=true &&
#endif
        IsVisible(unit.X, unit.Y);

    /// <summary>
    /// 建筑占地里只要有一格在视野内，整栋建筑就算被看见。
    /// 大楼体的中心可能刚好卡在视野边上，按任意格判定才不会出现只露一角却整栋消失。
    /// </summary>
    public bool IsVisible(Structure structure)
    {
        for (var y = structure.Y; y < structure.Y + structure.Height; y++)
            for (var x = structure.X; x < structure.X + structure.Width; x++)
                if (IsVisible(x, y))
                    return true;

        return false;
    }

    /// <summary>该格是否探索过（包括当前可见）。</summary>
    public bool IsExplored(int x, int y) => StateAt(x, y) != FogState.Unexplored;

    public bool IsExplored(float x, float y) => IsExplored((int)MathF.Floor(x), (int)MathF.Floor(y));

    /// <summary>
    /// 单位类型的视野半径（格）。优先取 rules.ini / rulesmd.ini 里该类型段的 Sight；
    /// 步兵段同样支持 Sight，未写时保持内置默认值。
    /// </summary>
    public static float SightRadiusForUnit(string type)
    {
#if NEX_BETA
        // 隐形侦察和投送平台可以显式设置 Sight=0。禁止回退成普通载具视野。
        if (OriginalUnits.Active?.FindType(type)?.Effective.ContainsKey("Sight")==true && UnitRules.Get(type) is {} actor)
            return actor.Sight;
#endif
        if (UnitRules.Get(type)?.Sight is > 0f and var vehicleSight)
            return vehicleSight;

        if (InfantryRules.Get(type) is { } infantry)
            return infantry.Sight;

        return type switch
        {
            "gi" or "cons" or "engineer" => 6f,
            "harv" => 5f,
            _ => 8f,
        };
    }

    /// <summary>
    /// 建筑类型的视野半径（格）。基地类建筑最高，兵营与防御工事依次收小，
    /// 保证基地周围亮、外围逐渐进入压暗区。
    /// </summary>
    public static float SightRadiusForStructure(string type) =>
#if NEX_BETA
        BattleRules.For(type)?.Sight ??
#endif
        type switch
    {
        BuildingCatalog.Refinery or BuildingCatalog.WarFactory => 9f,
        BuildingCatalog.PowerPlant or BuildingCatalog.Barracks => 8f,
#if NEX_BETA
        BuildingCatalog.GrandCannon or BuildingCatalog.Patriot => 10f,
#endif
        BuildingCatalog.Pillbox or BuildingCatalog.GunTurret => 7f,
        _ => 8f,
    };

#if NEX_BETA
    // 格心投影的 dx、dy 为整数，逐行沿用精确的闭圆判定。只缓存几何，不缓存可见性。
    private bool RevealCentered(int cx, int cy, float radius)
    {
        if (!_sightRows.TryGetValue(radius, out var widths))
        {
            // 连续变化的半径或大范围技能走通用分支，缓存容量不限制视野。
            if (_sightRows.Count >= 32 || !(radius >= 0 && radius <= 128)) return false;
            int half = (int)radius;
            widths = new int[half + 1];
            float r2 = radius * radius;
            for (int dy = 0, dx = half; dy <= half; dy++)
            {
                while (dx * dx + dy * dy > r2) dx--;
                widths[dy] = dx;
            }
            _sightRows.Add(radius, widths);
        }
        int first = Math.Max(0, cy - widths.Length + 1);
        int last = Math.Min(_height - 1, cy + widths.Length - 1);
        for (int y = first; y <= last; y++)
        {
            int half = widths[Math.Abs(y - cy)];
            int left = Math.Max(0, cx - half), right = Math.Min(_width - 1, cx + half);
            RevealSpan(y, left, right);
        }
        return true;
    }
#endif

    // 同一行的闭区间。先后两端要保留其他视野源写入的位。
    private void RevealSpan(int y, int left, int right)
    {
        int row = y * _width;
        int from = row + left, to = row + right;
        int first = from >> 6, last = to >> 6;
        ulong head = ulong.MaxValue << (from & 63);
        ulong tail = ulong.MaxValue >> (63 - (to & 63));
        if (first == last)
        {
            _projected[first] |= head & tail;
            return;
        }
        _projected[first] |= head;
        _projected[last] |= tail;
        for (int i = first + 1; i < last; i++) _projected[i] = ulong.MaxValue;
    }

    /// <summary>把以 (centerX, centerY) 为圆心、半径 radius 内的格子标进本帧视野表。</summary>
    private void RevealCircle(float centerX, float centerY, float radius)
    {
#if NEX_BETA
        int cx = (int)centerX, cy = (int)centerY;
        if (centerX == cx + .5f && centerY == cy + .5f && IsInside(cx, cy) && RevealCentered(cx, cy, radius))
            return;
#endif
        var minX = Math.Max(0, (int)MathF.Floor(centerX - radius));
        var maxX = Math.Min(_width - 1, (int)MathF.Ceiling(centerX + radius));
        var minY = Math.Max(0, (int)MathF.Floor(centerY - radius));
        var maxY = Math.Min(_height - 1, (int)MathF.Ceiling(centerY + radius));

        var radiusSquared = radius * radius;

        for (var y = minY; y <= maxY; y++)
        {
            // 每行可见区域是一段连续区间。只检查左右端点，保留格心的浮点判定。
            var dy = y + 0.5f - centerY;
            var dy2 = dy * dy;
            if (dy2 > radiusSquared) continue;
            var left = minX;
            var right = maxX;
            while (left <= right)
            {
                var dx = left + 0.5f - centerX;
                if (dx * dx + dy2 <= radiusSquared) break;
                left++;
            }
            while (right >= left)
            {
                var dx = right + 0.5f - centerX;
                if (dx * dx + dy2 <= radiusSquared) break;
                right--;
            }
            if (left <= right)
                RevealSpan(y, left, right);
        }
    }

    private bool IsInside(int x, int y) => x >= 0 && y >= 0 && x < _width && y < _height;
}
