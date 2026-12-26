using System;

namespace Nex.Tests;

internal static class Program
{
    private static int Main()
    {
        var runner = new TestRunner();
        RunSuite(runner, "场景遮挡", SceneOrderTests.Run);
#if NEX_BETA
        RunSuite(runner, "画质分级与配置迁移", GraphicsQualityTests.Run);
        RunSuite(runner, "VXL 斜面重建", VxlSlopeTests.Run);
#endif
        RunSuite(runner, "单位光影", UnitLightTests.Run);

        RunSuite(runner, "页签与快捷键", BuildTabsTests.Run);
#if NEX_BETA
        RunSuite(runner, "实验室时间", WeatherLabClockTests.Run);
        RunSuite(runner, "侧栏生产与结算", SidebarProductionTests.Run);
#endif
        RunSuite(runner, "雷达与小地图", RadarLayoutTests.Run);
        RunSuite(runner, "建筑维修与出售", EconomyTests.Run);
        RunSuite(runner, "科技树前置解锁", TechTreeTests.Run);
        RunSuite(runner, "超级武器：天气控制机", SuperWeaponTests.Run);
        RunSuite(runner, "基地车与基地主建筑", ConstructionYardTests.Run);
        RunSuite(runner, "矿场附送矿车", RefineryTests.Run);
        RunSuite(runner, "矿车采矿与交货", HarvesterTests.Run);
        RunSuite(runner, "建造预览与网格吸附", BuildPlacementTests.Run);
        RunSuite(runner, "低电力雷达", RadarPowerTests.Run);
        RunSuite(runner, "载具碾压步兵", CrushTests.Run);
        RunSuite(runner, "悬浮单位越水", HoverTests.Run);
        RunSuite(runner, "盟军战机", AircraftTests.Run);
#if NEX_BETA
        RunSuite(runner, "死亡模式条件", DeathConditionTests.Run);
        RunSuite(runner, "坠毁惯性与分体", CrashMotionTests.Run);
        RunSuite(runner, "坠毁环境碰撞", CrashSurfaceTests.Run);
        RunSuite(runner, "死亡行为事件", DeathEventTests.Run);
#endif
        RunSuite(runner, "开火抛壳", CasingTests.Run);
        RunSuite(runner, "载具吨位与掀翻", VehiclePhysicsTests.Run);
        RunSuite(runner, "运输船装载", TransportTests.Run);
        RunSuite(runner, "老兵晋升", VeteranTests.Run);
        RunSuite(runner, "围墙", WallTests.Run);
        RunSuite(runner, "战争迷雾", FogTests.Run);
        RunSuite(runner, "镜头边界与小地图拖动", CameraLimitsTests.Run);
        RunSuite(runner, "多选框选与编队", SelectionTests.Run);
        RunSuite(runner, "选中面板分行与排序", UnitPanelLayoutTests.Run);
        RunSuite(runner, "炮塔与车体转速", TurretRotationTests.Run);
        RunSuite(runner, "载具残骸与炮塔抛飞", VehicleWreckTests.Run);
        RunSuite(runner, "体素美术与炮口", VoxelFeatureTests.Run);
        RunSuite(runner, "VPL 明暗表", VplShadeTests.Run);
        RunSuite(runner, "glTF mesh 素材", MeshTests.Run);
        RunSuite(runner, "群体寻路与路径平滑", PathfindingTests.Run);
        RunSuite(runner, "混编通行与批量寻路", NavigationRegressionTests.Run);
        RunSuite(runner, "工程师占领与一厂多产品", EngineerRepairTests.Run);
        RunSuite(runner, "单位避让与体积碰撞", TrafficTests.Run);
        RunSuite(runner, "幻影伪装与神盾散射、要塞载员", SpecialUnitsTests.Run);
        RunSuite(runner, "敌方 AI 发展与进攻", EnemyAiTests.Run);
        RunSuite(runner, "遭遇战胜负判定", SkirmishOutcomeTests.Run);
        RunSuite(runner, "SHP 帧解析", ShpFileTests.Run);
#if NEX_BETA
        RunSuite(runner, "音效包、采样解码与音效表", SoundTests.Run);
        RunSuite(runner, "地形随机化变体", TerrainTests.Run);
        RunSuite(runner, "综合试验场生态地图", WeatherLabMapTests.Run);
        RunSuite(runner, "世界地图", EarthMapTests.Run);
        RunSuite(runner, "海滩留白与低矮植被", PlantingTests.Run);
        RunSuite(runner, "弹坑与焦痕", BattleMarkTests.Run);
        RunSuite(runner, "火山流场与熔体覆盖物", VolcanoTests.Run);
        RunSuite(runner, "实弹落水", WaterImpactTests.Run);
        RunSuite(runner, "环境天气与强度过渡", WeatherTests.Run);
        RunSuite(runner, "海面波浪与潮汐", SeaWaveTests.Run);
        RunSuite(runner, "天气鸟叫素材", AmbientBirdSoundTests.Run);
        RunSuite(runner, "天气持续声与循环接缝", WeatherAudioTests.Run);
        RunSuite(runner, "四种天气的风声合成", WindSoundTests.Run);
        RunSuite(runner, "风对飞行单位的影响", WindTests.Run);
#endif
#if NEX_BETA
        RunSuite(runner, "盟军步兵", AlliedInfantryTests.Run);
        RunSuite(runner, "盟军科技建筑", AlliedBuildingsTests.Run);
        RunSuite(runner, "苏军建筑", SovietBuildingsTests.Run);
        RunSuite(runner, "防御建筑与超级武器", DefenseAndSuperWeaponTests.Run);
        RunSuite(runner, "盟军基地防御与机场", AlliedExpansionTests.Run);
        RunSuite(runner, "阵营选择与苏军开局", FactionTests.Run);
#endif
        RunSuite(runner, "征服模式：六边形战棋", ConquestTests.Run);
#if NEX_BETA
        RunSuite(runner, "Ctrl 强制攻击", ForceAttackTests.Run);

        // 最后才加载实战规则，避免污染前面的内置默认值测试。
        RunSuite(runner, "Beta 移动、转向与攻击改令", MotionTests.Run);
        RunSuite(runner, "Beta 实战参数下的寻路", NavigationRegressionTests.Run);
        RunSuite(runner, "Beta 实战参数下的避让", TrafficTests.Run);
        RunSuite(runner, "Beta 实战参数下的飞行与返航", AircraftTests.Run);
        RunSuite(runner, "Beta 输入、操控与编队", ControlTests.Run);
        RunSuite(runner, "技能面板", SkillPanelTests.Run);
#endif

        return runner.Report();
    }

    private static void RunSuite(TestRunner runner, string name, Action<TestRunner> suite)
    {
        try
        {
            suite(runner);
        }
        catch (Exception exception)
        {
            runner.Fail($"{name} 抛出异常：{exception.GetType().Name}: {exception.Message}");
        }
    }
}
