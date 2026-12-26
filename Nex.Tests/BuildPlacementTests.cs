using System;
using System.Linq;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

/// <summary>
/// 建造预览与网格吸附：吸附换算、贴边推进、各种落点判定，
/// 以及「预览绿框就等于点得下去」这条不变式。
/// </summary>
internal static class BuildPlacementTests
{
    public static void Run(TestRunner t)
    {
#if NEX_BETA
        BuildingAnchorProjection(t);
        BuildingSelection(t);
        CellPreview(t);
        // 高度、缩放和镜头偏移不能让吸附网格与同格建筑脱开。
        foreach (float zoom in new[] { .5f, 1f, 1.7f, 4f })
        foreach (int level in new[] { 0, 1, 4, 6 })
        {
            float h = 15 * zoom, top = 563.75f;
            var flat = new WeatherLabSlope(level,level,level,level).ProjectY(top,h);
            t.EqualFloat(top-level*h, flat.Top, "崖顶网格与建筑抬升一致");
            t.EqualFloat(top+2*h-level*h, flat.Bottom, "占地底角与建筑锚点一致");
            t.EqualFloat(flat.Right, flat.Left, "平地左右等高");
            for (int mask=0;mask<15;mask++)
            {
                var slope = WeatherLabSlope.FromMask(level,mask);
                var p = slope.ProjectY(top,h);
                // 占地红叉落在地面中心，与同格两三角形共用的对角线中点一致。
                t.EqualFloat(top+h-slope.Height(.5f,.5f)*h,(p.Top+p.Bottom)*.5f,
                    "受阻格中心与地表投影重合");
                var east = new WeatherLabSlope(slope.Right,level,level,slope.Bottom).ProjectY(top+h,h);
                var south = new WeatherLabSlope(slope.Left,slope.Bottom,level,level).ProjectY(top+h,h);
                t.Check(MathF.Abs(p.Right-east.Top)<.001f && MathF.Abs(p.Bottom-east.Left)<.001f &&
                    MathF.Abs(p.Left-south.Top)<.001f && MathF.Abs(p.Bottom-south.Right)<.001f,
                    "坡面与相邻吸附格共享边界");
            }
        }
#endif
        SnapOriginCentersFootprint(t);
        ClampsAtMapEdge(t);
        RejectsOutsideMap(t);
        RejectsTerrain(t);
        NavalYardNeedsWater(t);
        RejectsBuildings(t);
        RejectsUnits(t);
        RejectsWithoutCredits(t);
        LimitsSimultaneousConstruction(t);
        TerrainOutranksCredits(t);
        RejectsFarFromBase(t);
        PreviewMatchesPlacement(t);
        HeightRules(t);
    }

#if NEX_BETA
    private static void BuildingSelection(TestRunner t)
    {
        var defaults = new BuildingPickRules();
        var disabled = defaults.Apply(UnitRules.ParseSections(
            "[BuildingPicking]\nFootprintFallback=No\nAlphaThreshold=96\n"));
        var next = disabled.Apply(UnitRules.ParseSections("[BuildingPicking]\nAlphaThreshold=900\n"));
        t.Check(defaults.FootprintFallback && defaults.AlphaThreshold == 32, "建筑选取默认保留地基和低透明边缘过滤");
        t.Check(!disabled.FootprintFallback && disabled.AlphaThreshold == 96, "建筑选取读取 Beta 覆盖层");
        t.Check(!next.FootprintFallback && next.AlphaThreshold == 254, "建筑选取保留前层开关且限制阈值");

        // 四个相邻的 5×4 图块，跨过位数组字边界。在非左上角子像素写入不透明值。
        foreach (int scale in new[]{1,2})
        {
            int w=10*scale, h=8*scale;
            var rgba=new byte[w*h*4];
            void Mark(int x,int y,byte a) =>
                rgba[4*(((y+1)*scale-1)*w+(x+1)*scale-1)+3]=a;
            Mark(4,3,32);
            Mark(5,3,33);
            Mark(1,4,255);
            Mark(9,7,96);
            var mask = new BuildingPickMask(w,h,rgba,scale,defaults.AlphaThreshold);
            t.Check(!mask.Frame(4,3,5,4,2,0) && mask.Frame(0,3,5,4,2,1), "建筑透明度使用严格大于阈值");
            t.Check(!mask.Frame(5,3,5,4,2,0) && !mask.Frame(-1,3,5,4,2,1), "炮塔帧越界不能串到相邻朝向");
            t.Check(mask.Frame(1,0,5,4,2,2) && mask.Frame(4,3,5,4,2,3), "动画下排与末端像素可命中");
            var strict = new BuildingPickMask(w,h,rgba,scale,disabled.AlphaThreshold);
            t.Check(!strict.Hit(9,7) && strict.Hit(1,4), "改变选取阈值后只过滤半透明边缘");
        }
        t.Equal(1, BuildingAnimation.FrameIndex(.25f,false,0,.25f,3,true,6), "健康建筑待机帧");
        t.Equal(4, BuildingAnimation.FrameIndex(.25f,true,0,.25f,3,true,6), "受损建筑待机帧");
        t.Equal(2, BuildingAnimation.FrameIndex(.25f,true,1,.25f,3,false,6), "无损坏分段的动画保留建筑相位");
    }

    private static void BuildingAnchorProjection(TestRunner t)
    {
        void Verify(BuildingDefinition d)
        {
            foreach (float zoom in new[] { .5f, 1f, 1.7f, 4f })
            foreach (int level in new[] { 0, 4 })
            {
                float x = 358.25f, y = 447.5f, lift = 15 * level * zoom;
                var a = Ra2Game.ProjectBuilding(x,y,lift,d.Width,d.Height,110,zoom);
                var b = Ra2Game.ProjectBuilding(x,y,lift,d.Width,d.Height,246,zoom);
                float rear = y-lift;
                t.Check(MathF.Abs(a.CenterX-(x+30*zoom)) < .001f &&
                    MathF.Abs(a.BottomY-55*zoom-rear) < .001f &&
                    MathF.Abs(b.BottomY-123*zoom-rear) < .001f && b.CenterX == a.CenterX,
                    d.Type + " 更换画布和动画不改变占地后顶点");
                float front = rear+(d.Width+d.Height)*15*zoom;
                t.Check(MathF.Abs(a.FrontY-front)<.001f && a.FrontY==b.FrontY,
                    d.Type + " 地格前缘只由占地和高度决定");
            }
        }
        foreach (var d in BuildingCatalog.All) Verify(d);
        Verify(BuildingCatalog.ConstructionYardDef);
        Verify(BuildingCatalog.SovietConstructionYardDef);
    }


    private static void CellPreview(TestRunner t)
    {
        var world = NewWorld();
        var def = BuildingCatalog.PowerPlantDef;
        void Check(PlacementStatus status, string expected, string sample)
        {
            var result = BuildPlacement.Evaluate(world, def, 5.5f, 5.5f);
            t.Equal(status, result.Status, sample + "，整体判定");
            var cells = new bool[def.Width * def.Height];
            Array.Fill(cells, true);
            BuildPlacement.PreviewCells(world, def, result, cells);
            t.Equal(expected, string.Concat(cells.Select(b => b ? "X" : ".")), sample);
            t.Equal(result, BuildPlacement.Evaluate(world, def, 5.5f, 5.5f), sample + "，点击判定一致");
        }
        Check(PlacementStatus.Ready, "....", "平地可建");
        world.FillTerrain(5, 5, 1, 1, TerrainType.Rock);
        Check(PlacementStatus.Terrain, "X...", "仅首格岩石");
        world.Spawn("gi", Scenario.PlayerOwner, 6.5f, 6.5f, 1f);
        Check(PlacementStatus.Terrain, "X..X", "地形与单位同时阻挡");
        world.FillTerrain(5, 5, 1, 1, TerrainType.Clear);
        Check(PlacementStatus.Blocked, "...X", "仅末格站人");
        world = NewWorld();
        Place(world, def, 4, 4);
        Check(PlacementStatus.Occupied, "X...", "与现有建筑重叠一格");
        world = NewWorld();
        Place(world, def, 12, 12);
        Check(PlacementStatus.OutOfRange, "....", "离基地过远不涂红地面");
        world = NewWorld();
        var levels = new byte[world.Width * world.Height];
        var kinds = new FoundationKind[levels.Length];
        Array.Fill(levels, (byte)4);
        world.SetTileLevels(levels, kinds);
        int first = 5 * world.Width + 5;
        levels[first] = 0;
        Check(PlacementStatus.Terrain, "X...", "跨崖时首格为低地");
        levels[first] = 5;
        Check(PlacementStatus.Terrain, "X...", "跨崖时首格为高地");
        levels[first] = 4;
        kinds[first+1] = FoundationKind.Slope;
        Check(PlacementStatus.Terrain, ".X..", "坡口仅一格倾斜");
        kinds[first+1] = FoundationKind.Dune;
        levels[first+1] = 3;
        Check(PlacementStatus.Ready, "....", "一级沙丘仍允许施工");
        levels[first+1] = 2;
        Check(PlacementStatus.Terrain, ".X..", "超高差沙丘");
        world = NewWorld();
        world.PlaceStructure(def.Type, Scenario.PlayerOwner, 2, 5, 2, 2, world.Credits);
        Check(PlacementStatus.NoCredits, "....", "资金不足不误报阻挡");
        world = NewWorld();
        for (int i = 0; i < GameWorld.MaxSimultaneousConstruction; i++)
            world.PlaceStructure(def.Type, Scenario.PlayerOwner, 0, 2*i, 2, 2, def.Cost, complete: false);
        Check(PlacementStatus.ConstructionLimit, "....", "施工已满不误报阻挡");
        world = NewWorld();
        def = BuildingCatalog.NavalYardDef;
        world.FillTerrain(0, 0, world.Width, world.Height, TerrainType.Water);
        world.FillTerrain(5, 5, 1, 1, TerrainType.Clear);
        var naval = BuildPlacement.Evaluate(world, def, 5.5f, 5.5f);
        var water = new bool[def.Width * def.Height];
        BuildPlacement.PreviewCells(world, def, naval, water);
        t.Check(water.Count(b => b) == 1 && water[(5-naval.OriginY)*def.Width+5-naval.OriginX],
            "船坞只标出混入的陆地格");
    }
#endif

    /// <summary>
    /// 行走检查相邻格高差，建筑检查完整地基。
    /// </summary>
    private static void HeightRules(TestRunner t)
    {
        var world = NewWorld();
        var levels = new byte[world.Width * world.Height];

        // 右半边整体抬高两级，最左一列留成一级的坡道
        for (var y = 0; y < world.Height; y++)
        {
            for (var x = 8; x < world.Width; x++)
                levels[y * world.Width + x] = 2;
            levels[y * world.Width + 8] = 1;
        }

        world.SetTileLevels(levels);

        t.Check(world.CanStep(7, 4, 8, 4), "高差一级的坡道可以走上去");
        t.Check(world.CanStep(8, 4, 9, 4), "坡道到台地同样是高差一级，可以走");
        t.Check(!world.CanStep(7, 4, 9, 4), "跳过坡道直接从平地跨到两级台地不行");

#if NEX_BETA
        t.Check(world.CanPlace(6, 4, 1, 1) && world.CanPlace(9, 4, 4, 3), "平地和同高台顶都能建造");
        t.Check(!world.CanPlace(8, 4, 2, 1), "未提供坡形也不能跨一级落差");
        t.Check(!world.CanPlace(7, 4, 3, 1), "不能跨崖壁建造");
        var kinds = new FoundationKind[levels.Length];
        kinds[4 * world.Width + 8] = FoundationKind.Slope;
        world.SetTileLevels(levels, kinds);
        t.Check(!world.CanPlace(8, 4, 1, 1) && !world.CanPlace(8, 3, 1, 3), "单格和同底高的多格均排除坡面");
        t.Equal(PlacementStatus.Terrain, BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 8.5f, 4.5f).Status,
            "单格防御建筑在坡上显示红框");
        t.Check(world.CanStep(7, 4, 8, 4), "禁建坡仍然能走");

        var def = BuildingCatalog.RefineryDef;
        var preview = BuildPlacement.Evaluate(world, def, 10.5f, 6.5f);
        int ox = preview.OriginX, oy = preview.OriginY;
        int corner = (oy + def.Height - 1) * world.Width + ox + def.Width - 1;
        t.Check(preview.CanPlace, "高平台上的精炼厂预览通过");
        kinds[corner] = FoundationKind.Slope;
        int credits = world.Credits;
        t.Equal(PlacementStatus.Terrain, BuildPlacement.Evaluate(world, def, 10.5f, 6.5f).Status,
            "仅远角一格有坡也拒绝");
        t.Check(world.PlaceStructure(def.Type, Scenario.PlayerOwner, ox, oy, def.Width, def.Height, def.Cost, false) == null
            && world.Structures.Count == 0 && world.Credits == credits, "禁建时不扣款、不施工");
        kinds[corner] = FoundationKind.Dune;
        levels[corner] = 1;
        t.Check(BuildPlacement.Evaluate(world, def, 10.5f, 6.5f).CanPlace && world.CanPlace(ox,oy,def.Width,def.Height),
            "沙丘可与一级内的平台一起建造");
        kinds[corner-1] = FoundationKind.Slope;
        t.Check(!world.CanPlace(ox,oy,def.Width,def.Height), "沙丘不能豁免邻格的普通坡");
        kinds[corner-1] = FoundationKind.Flat;
        levels[corner-1] = 1;
        t.Check(!world.CanPlace(ox,oy,def.Width,def.Height), "沙丘不能连接不同高度的平台");
        levels[corner-1] = 2;
        levels[corner] = 0;
        t.Check(!world.CanPlace(ox,oy,def.Width,def.Height), "沙丘也不能跨两级落差");
        levels[corner] = 1;
        world.FillTerrain(ox, oy, 1, 1, TerrainType.Rock);
        t.Check(!world.CanPlace(ox,oy,def.Width,def.Height), "沙丘不能绕过岩石禁建");
        world.FillTerrain(ox, oy, 1, 1, TerrainType.Clear);
        Place(world, def, ox, oy);

        var deploy = NewWorld();
        var slopes = new FoundationKind[256];
        slopes[9 * 16 + 9] = FoundationKind.Slope;
        deploy.SetTileLevels(new byte[256], slopes);
        deploy.FillTerrain(6,6,1,1,TerrainType.Decoration);
        var mcv = deploy.Spawn("amcv", 0, 8f, 8f, 2f);
        mcv.Deploy();
        for (int i=0; i<40; i++) deploy.Update(.05f);
        t.Check(deploy.Structures.Count == 0 && deploy.Units.Count == 1 && deploy.Units[0] == mcv && mcv.CanDeploy &&
            deploy.TerrainAt(6,6) == TerrainType.Decoration, "坡面展开失败，保留基地车和装饰物");
#else
        t.Check(world.CanPlace(6, 4, 1, 1), "平地可以建造");
        t.Check(world.CanPlace(8, 4, 1, 1), "坡道格高差只有一级，可以建造");
        t.Check(!world.CanPlace(7, 4, 3, 1), "跨崖壁的占地不允许建造");
        t.Check(world.CanPlace(8, 4, 2, 1), "坡道加台地高差一级，允许建造");

#endif
        // 没有高度数据时一切按平地处理（沙盘与性能场）
        world.SetTileLevels(null);
        t.Check(world.CanStep(7, 4, 9, 4), "没有高度数据时不做高差限制");
        t.Check(world.CanPlace(7, 4, 2, 1), "没有高度数据时任何空地都能建造");
    }

    private static GameWorld NewWorld() => new(16, 16);

    private static void SnapOriginCentersFootprint(TestRunner t)
    {
        // 1×1：光标所在格就是它自己的格
        var one = BuildPlacement.SnapOrigin(3.4f, 4.6f, 1, 1);
        t.Equal(3, one.X, "1×1 建筑吸附到光标格 X");
        t.Equal(4, one.Y, "1×1 建筑吸附到光标格 Y");

        // 4×3：向左上各让一格，让光标格落在占地中间
        var refinery = BuildPlacement.SnapOrigin(10.8f, 7.2f, 4, 3);
        t.Equal(9, refinery.X, "4×3 建筑向左让一格");
        t.Equal(6, refinery.Y, "4×3 建筑向上让一格");

        // 5×3：横向让两格
        var factory = BuildPlacement.SnapOrigin(10.8f, 7.2f, 5, 3);
        t.Equal(8, factory.X, "5×3 建筑向左让两格");

        // 偶数占地没有正中心，按整数除法偏左上
        var even = BuildPlacement.SnapOrigin(5.9f, 5.9f, 2, 2);
        t.Equal(5, even.X, "2×2 建筑偏左上吸附 X");
        t.Equal(5, even.Y, "2×2 建筑偏左上吸附 Y");
    }

    private static void ClampsAtMapEdge(TestRunner t)
    {
        var world = NewWorld();
        var factory = BuildingCatalog.WarFactoryDef;

        // 光标贴左上角时占地会算出负格，必须整块推进地图里，边缘也能建造
        var topLeft = BuildPlacement.Evaluate(world, factory, 0.4f, 0.4f);
        t.Equal(0, topLeft.OriginX, "贴左边界时占地推进到 0");
        t.Equal(0, topLeft.OriginY, "贴上边界时占地推进到 0");
        t.Check(topLeft.CanPlace, "左上角仍可放置兵工厂");

        var bottomRight = BuildPlacement.Evaluate(world, factory, 15.6f, 15.6f);
        t.Equal(world.Width - factory.Width, bottomRight.OriginX, "贴右边界时占地夹在地图内");
        t.Equal(world.Height - factory.Height, bottomRight.OriginY, "贴下边界时占地夹在地图内");
        t.Check(bottomRight.CanPlace, "右下角仍可放置兵工厂");
    }

    private static void RejectsOutsideMap(TestRunner t)
    {
        var world = NewWorld();
        var pillbox = BuildingCatalog.PillboxDef;

        t.Equal(PlacementStatus.Outside, BuildPlacement.Evaluate(world, pillbox, -0.1f, 4f).Status,
            "光标在地图左侧之外时判为场外");
        t.Equal(PlacementStatus.Outside, BuildPlacement.Evaluate(world, pillbox, 4f, -0.1f).Status,
            "光标在地图上方之外时判为场外");
        t.Equal(PlacementStatus.Outside, BuildPlacement.Evaluate(world, pillbox, 16.1f, 4f).Status,
            "光标在地图右侧之外时判为场外");
        t.Equal(PlacementStatus.Outside, BuildPlacement.Evaluate(world, pillbox, 4f, 16.1f).Status,
            "光标在地图下方之外时判为场外");

        // 地图最后一格的内部仍然算场内
        t.Equal(PlacementStatus.Ready, BuildPlacement.Evaluate(world, pillbox, 15.9f, 15.9f).Status,
            "最后一格内部不算场外");
    }

    private static void RejectsTerrain(TestRunner t)
    {
        var world = NewWorld();
        world.FillTerrain(0, 0, 4, 4, TerrainType.Water);

        var result = BuildPlacement.Evaluate(world, BuildingCatalog.RefineryDef, 2.5f, 2.5f);
        t.Equal(PlacementStatus.Terrain, result.Status, "压到水面时判为地形不可建");

        world.FillTerrain(8, 8, 2, 2, TerrainType.Rock);
        t.Equal(PlacementStatus.Terrain,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 8.5f, 8.5f).Status,
            "压到岩地时判为地形不可建");
    }

    private static void NavalYardNeedsWater(TestRunner t)
    {
        var world = NewWorld();

        // 船坞与普通建筑正好相反：陆地不行，水面才落得下去
        t.Equal(PlacementStatus.Terrain,
            BuildPlacement.Evaluate(world, BuildingCatalog.NavalYardDef, 5.5f, 5.5f).Status,
            "海军船坞不能建在陆地上");

        world.FillTerrain(4, 4, 4, 4, TerrainType.Water);
        t.Equal(PlacementStatus.Ready,
            BuildPlacement.Evaluate(world, BuildingCatalog.NavalYardDef, 5.5f, 5.5f).Status,
            "海军船坞能建在水面上");
    }

    private static void RejectsBuildings(TestRunner t)
    {
        var world = NewWorld();
        world.PlaceStructure(BuildingCatalog.PowerPlant, 0, 2, 2, 2, 2, BuildingCatalog.PowerPlantDef.Cost);

        t.Equal(PlacementStatus.Occupied,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 2.5f, 2.5f).Status,
            "与已有建筑重叠时判为占位冲突");

        // 施工中的楼同样占格，不能在上面再摞一座
        world.PlaceStructure(BuildingCatalog.Barracks, 0, 8, 8, 3, 2,
            BuildingCatalog.BarracksDef.Cost, complete: false);
        t.Equal(PlacementStatus.Occupied,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 9.5f, 8.5f).Status,
            "施工中的建筑也算占位");
    }

    private static void RejectsUnits(TestRunner t)
    {
        var world = NewWorld();
        world.Spawn("gi", Scenario.PlayerOwner, 6.5f, 6.5f, 1f);

        t.Equal(PlacementStatus.Blocked,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 6.5f, 6.5f).Status,
            "占地里站着单位时判为占位");
    }

    private static void RejectsWithoutCredits(TestRunner t)
    {
        var world = NewWorld();

        // 10000 起家，连放三座楼之后还剩 7300，再用一次等额扣款把资金清空，
        // 不足 400 的碉堡就买不起了。最后一座楼落在目标旁边，
        // 确保这条用例只反映资金问题、不会被建造范围拦下
        Place(world, BuildingCatalog.RefineryDef, 0, 0);
        Place(world, BuildingCatalog.WarFactoryDef, 0, 4);
        Place(world, BuildingCatalog.BarracksDef, 12, 10);
        world.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.PlayerOwner,
            8, 0, 2, 2, world.Credits);

        t.Check(world.Credits < BuildingCatalog.PillboxDef.Cost, "测试前置：资金已不足碉堡造价");
        t.Equal(PlacementStatus.NoCredits,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 10.5f, 10.5f).Status,
            "缺钱时判为资金不足");
    }

    /// <summary>同时施工的己方建筑最多 3 座，第 4 座要等前面某座完工。</summary>
    private static void LimitsSimultaneousConstruction(TestRunner t)
    {
        var world = NewWorld();

        // 三座工期不同的建筑一起开工：电厂 10 秒、兵营 12 秒、精炼厂 18 秒
        var definitions = new[]
        {
            BuildingCatalog.RefineryDef, BuildingCatalog.PowerPlantDef, BuildingCatalog.BarracksDef,
        };

        var y = 0;
        foreach (var definition in definitions)
        {
            world.PlaceStructure(definition.Type, Scenario.PlayerOwner, 0, y,
                definition.Width, definition.Height, definition.Cost, complete: false);
            y += definition.Height;
        }

        t.Equal(GameWorld.MaxSimultaneousConstruction, world.ConstructionCount(Scenario.PlayerOwner),
            "三座建筑同时在施工");

        t.Equal(PlacementStatus.ConstructionLimit,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 3.5f, 3.5f).Status,
            "工地排满时预览判为施工数量到顶");
        t.Check(world.PlaceStructure(BuildingCatalog.Pillbox, Scenario.PlayerOwner, 3, 3, 1, 1,
                BuildingCatalog.PillboxDef.Cost, complete: false) is null,
            "世界层同样拒绝超过上限的建造");

        // 等到只剩精炼厂还在施工：前两座腾出名额，新工地又能开
        for (var i = 0; i < 600 && world.ConstructionCount(Scenario.PlayerOwner) > 1; i++)
            world.Update(0.05f);

        t.Equal(1, world.ConstructionCount(Scenario.PlayerOwner), "完工后只剩最后一座还在施工");
        t.Equal(PlacementStatus.Ready,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 3.5f, 3.5f).Status,
            "有空位后又能继续建造");
    }

    private static void TerrainOutranksCredits(TestRunner t)
    {
        var world = NewWorld();
        Place(world, BuildingCatalog.RefineryDef, 0, 0);
        Place(world, BuildingCatalog.WarFactoryDef, 0, 4);
        Place(world, BuildingCatalog.BarracksDef, 0, 8);

        // 先把资金清空，确认地形问题确实排在资金不足之前
        world.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.PlayerOwner,
            8, 0, 2, 2, world.Credits);

        world.FillTerrain(10, 10, 1, 1, TerrainType.Water);

        // 既缺钱又压着水：先报地形，玩家才知道换地方也没用
        t.Equal(PlacementStatus.Terrain,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 10.5f, 10.5f).Status,
            "地形问题优先于资金不足");
    }

    private static void PreviewMatchesPlacement(TestRunner t)
    {
        var world = NewWorld();
        var refinery = BuildingCatalog.RefineryDef;

        // 空地图上随机取几点：预览说能放，就一定能放下去，且扣的钱正好是造价
        var before = world.Credits;
        var result = BuildPlacement.Evaluate(world, refinery, 8.4f, 8.4f);
        t.Check(result.CanPlace, "空地中央预览判为可放置");

        var placed = world.PlaceStructure(refinery.Type, Scenario.PlayerOwner,
            result.OriginX, result.OriginY, refinery.Width, refinery.Height, refinery.Cost, complete: false);
        t.Check(placed is not null, "预览为可放置时真的放得下");
        t.Equal(before - refinery.Cost, world.Credits, "放置按造价扣款");

        // 放下之后同一点再预览，必然变成占位冲突
        t.Equal(PlacementStatus.Occupied,
            BuildPlacement.Evaluate(world, refinery, 8.4f, 8.4f).Status,
            "放下后再预览同一处判为占位冲突");

        // 预览判定与世界层 CanPlace 保持一致（预览不给出无法落子的绿框）
        var world2 = NewWorld();
        world2.FillTerrain(0, 0, 16, 1, TerrainType.Water);
        for (var x = 0.5f; x < 16f; x += 1f)
        {
            for (var y = 0.5f; y < 16f; y += 1f)
            {
                var probe = BuildPlacement.Evaluate(world2, refinery, x, y);
                var worldSays = world2.CanPlace(probe.OriginX, probe.OriginY, refinery.Width, refinery.Height);
                if (probe.CanPlace != worldSays)
                    t.Fail($"预览与世界层判定不一致于 ({x},{y})：预览 {probe.Status}，CanPlace {worldSays}");
            }
        }
    }

    private static void RejectsFarFromBase(TestRunner t)
    {
        var world = NewWorld();
        var refinery = BuildingCatalog.RefineryDef;
        Place(world, refinery, 0, 0);

        // 精炼厂占地 4×3，间隔 2 格以内算贴着基地
        t.Equal(PlacementStatus.Ready,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 6.5f, 2.5f).Status,
            "基地右侧间隔 2 格仍可建造");

        t.Equal(PlacementStatus.OutOfRange,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 7.5f, 2.5f).Status,
            "基地右侧间隔 3 格超出建造范围");

        // 斜向也按横纵各自的间隔算，角上刚好 2 格时仍能放
        t.Equal(PlacementStatus.Ready,
            BuildPlacement.Evaluate(world, BuildingCatalog.PillboxDef, 6.5f, 5.5f).Status,
            "基地右下角间隔 2×2 格仍可建造");

        // 施工中的建筑不算支点；除它之外没有己方完工建筑时不受距离限制
        var underConstruction = NewWorld();
        underConstruction.PlaceStructure(refinery.Type, Scenario.PlayerOwner, 0, 0,
            refinery.Width, refinery.Height, refinery.Cost, complete: false);
        t.Equal(PlacementStatus.Ready,
            BuildPlacement.Evaluate(underConstruction, BuildingCatalog.PillboxDef, 12.5f, 12.5f).Status,
            "施工中的建筑不提供建造范围");

        // 敌方建筑同样不是己方基地的支点
        var enemyOnly = NewWorld();
        Place(enemyOnly, refinery, 0, 0, owner: 1);
        t.Equal(PlacementStatus.Ready,
            BuildPlacement.Evaluate(enemyOnly, BuildingCatalog.PillboxDef, 12.5f, 12.5f).Status,
            "敌方建筑不算己方建造范围");
    }

    private static void Place(GameWorld world, BuildingDefinition definition, int x, int y,
        int owner = Scenario.PlayerOwner)
    {
        var placed = world.PlaceStructure(definition.Type, owner, x, y,
            definition.Width, definition.Height, definition.Cost);
        if (placed is null)
            throw new InvalidOperationException($"无法放置 {definition.Type}");
    }
}
