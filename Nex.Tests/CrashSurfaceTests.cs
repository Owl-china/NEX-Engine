#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.Core;

namespace Nex.Tests;

internal static class CrashSurfaceTests
{
    private sealed class Ridge : IFlightTerrain
    {
        public (float Surface,float Minimum) Sample(float x,float y) => (x*.2f,20);
        public bool CanLand(float x,float y) => false;
    }

    internal static void Run(TestRunner t)
    {
        var world = new GameWorld(36,36);
        var plane = world.Spawn(ProductCatalog.IntruderType,Scenario.PlayerOwner,12,12,4);
        try
        {
            CrashSurfaces.LoadText(null);
            world.SetCrashTerrain((x,y)=>1, (i,j)=>i<12 ? CrashSurfaceKind.Sand : CrashSurfaceKind.Snow);
            var sand=CrashSurfaces.Sample(world,9,10);
            var snow=CrashSurfaces.Sample(world,12,10);
            t.Check(sand.Friction>snow.Friction && sand.Restitution<snow.Restitution,
                "沙地比雪地减速更强且回弹更弱");
            CrashSurfaces.LoadText("[Sand]\nFriction=2.2\nRestitution=0.25");
            var changed=CrashSurfaces.Sample(world,9,10);
            t.Check(changed.Friction==2.2f && changed.Restitution==.25f,"INI 按表面覆盖摩擦和弹性");
            bool invalid=false;
            try { CrashSurfaces.LoadText("[Snow]\nFriction=-1"); }
            catch (InvalidDataException) { invalid=true; }
            t.Check(invalid && changed.Friction==2.2f,"错误地表参数不覆盖已加载规则");
            world.SetFlightTerrain(new Ridge());
            var hill=CrashSurfaces.Sample(world,10,10);
            t.Check(hill.Kind==CrashSurfaceKind.Mountain && Math.Abs(hill.Top-3)<.001f && hill.Normal.X<0 &&
                CrashSurfaces.GroundAt(world,10,10)==1,"山体高度叠加地形基准，不采用飞行避障高度");

            var flat=new GameWorld(36,36);
            var unit=flat.Spawn(ProductCatalog.IntruderType,Scenario.PlayerOwner,10.5f,10.5f,4);
            flat.FillTerrain(10,10,1,1,TerrainType.Decoration);
            var tree=CrashSurfaces.Sample(flat,unit.X,unit.Y);
            unit.ContactSurface(tree,10);
            t.Check(tree.Kind==CrashSurfaceKind.Forest && tree.Height>0 && flat.TerrainAt(10,10)==TerrainType.Clear
                && CrashSurfaces.Sample(flat,10.5f,10.5f).Height==0,"穿过树冠时清掉装饰，后续可继续下坠");
            var structure=flat.PlaceStructure(BuildingCatalog.PowerPlant,Scenario.PlayerOwner,18,18,2,2,0)!;
            var roof=CrashSurfaces.Sample(flat,19,19);
            unit.SetPosition(19,19);
            unit.ContactSurface(roof,200);
            t.Check(roof.Stop && roof.Height>0 && roof.Target==structure && structure.Hp<structure.MaxHp,
                "建筑落成后屋顶索引刷新，碰撞提前停止并按能量扣血");
            structure.TakeDamage(structure.Hp);
            t.Check(CrashSurfaces.Sample(flat,19,19).Kind==CrashSurfaceKind.Ground,"已毁建筑不继续挡住飞机");

            var water=new GameWorld(64,64);
            water.FillTerrain(0,0,64,64,TerrainType.Water);
            var carrier=water.Spawn(ProductCatalog.CarrierType,Scenario.PlayerOwner,9,9,2);
            var deck=CrashSurfaces.Sample(water,carrier.X,carrier.Y);
            t.Check(deck.Kind==CrashSurfaceKind.Deck && deck.Height>0 && deck.Target==carrier && deck.AllowSlide,
                "水面甲板采用舰体姿态与机位高度，允许滑行");
            var jet=water.Spawn(ProductCatalog.IntruderType,Scenario.PlayerOwner,32,32,4);
            jet.TakeOff();
            for (int i=0;i<40;i++) water.Update(.05f);
            jet.SetCrashPreview(CrashKind.Skip);
            jet.TakeDamage(jet.MaxHp);
            for(int i=0;i<100 && jet.IsCrashing;i++) water.Update(.05f);
            t.Check(!jet.IsCrashing && jet.CrashInWater && jet.GroundBounces==0 &&
                water.Effects.Count(e=>e.Kind==EffectKind.WaterSplash)==1,"K 型落水一次入水，禁用陆地弹跳");
            for(int i=0;i<80;i++) water.Update(.05f);
            t.Check(jet.CrashFloatScale==0,"水上短暂停留后沉没");
            CrashSurfaces.LoadText("[CrashSurfaces]\nEnabled=no");
            t.Check(CrashSurfaces.Sample(water,32,32).Kind==CrashSurfaceKind.Ground,"可通过 INI 关闭环境响应");
        }
        finally { CrashSurfaces.LoadText(null); }
    }
}
#endif
