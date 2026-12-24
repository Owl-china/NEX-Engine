#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;
using Nex.App;
using static Nex.Core.BuildingCatalog;
namespace Nex.Tests;

internal static class AlliedExpansionTests
{
    private const int Us=Scenario.PlayerOwner;
    private static Structure Place(GameWorld w,string type,int x,int y)
    {
        var def=BuildingCatalog.Get(type);
        return w.PlaceStructure(type,Us,x,y,def.Width,def.Height,0,true)
            ?? throw new InvalidOperationException("无法放置 "+type);
    }

    private static void Advance(GameWorld w,int frames)
    {
        for(int i=0;i<frames;i++) w.Update(.05f);
    }

    public static void Run(TestRunner t)
    {
        foreach (var id in new[] { "amradr", "gagate_a", "gasand" })
        {
            t.Check(!BuildingCatalog.Contains(id) && !GameWorld.IsSuperWeaponStructure(id), id+" 不注册为可用建筑或超级武器");
            t.Check(!BuildTabCatalog.Items(BuildTab.Structures).Concat(BuildTabCatalog.Items(BuildTab.Defenses))
                .Any(item => item.StructureType==id), id+" 不进入盟军建造栏");
        }
        var w=new GameWorld(48,48);
        Place(w,ConstructionYard,5,5);
        Place(w,PowerPlant,2,2);
        Place(w,Refinery,2,12);
        Place(w,Barracks,8,12);
        Place(w,PowerPlant,10,2);
        foreach(string type in new[]{Airfield,PrismTower,GrandCannon,Patriot})
        {
            var def=BuildingCatalog.Get(type);
            t.Check(BuildPlacement.CanSelect(w,type),"从建造栏选择 "+type);
            var site=BuildPlacement.Evaluate(w,type,12,7);
            for(int y=4;!site.CanPlace&&y<24;y++)
            for(int x=4;!site.CanPlace&&x<24;x++)
                site=BuildPlacement.Evaluate(w,type,x,y);
            t.Check(site.CanPlace,"建造范围内可放置 "+type);
            int credits=w.Credits;
            var build=w.PlaceStructure(type,Us,site.OriginX,site.OriginY,def.Width,def.Height,def.Cost,false);
            t.Check(build is {IsUnderConstruction:true}&&w.Credits==credits-def.Cost,"扣款后开始施工 "+type);
            Advance(w,460);
            t.Check(build is {IsUnderConstruction:false,IsDead:false},"正常完工 "+type);
        }

        t.Check(ProductCatalog.CanProduce(Airfield,ProductCatalog.IntruderType),"普通空指部保留战机生产");
        var hq=w.Structures.Single(s=>s.Type==Airfield);
        for(int i=0;i<4;i++)t.Check(w.SpawnParkedAircraft(ProductCatalog.IntruderType,hq)!=null,"普通空指部能停放战机");
        t.Check(!w.HasFreeAirfieldBerth(Us),"普通空指部有四个机位");

        w=new GameWorld(48,48);
        Place(w,PrismTower,10,10);
        Place(w,PrismTower,4,10);
        var victim=w.Spawn("gi",1,17.5f,10.5f,0,1000);
        Advance(w,1);
        t.EqualFloat(1000,victim.Hp,"断电光棱塔不攻击");
        Place(w,PowerPlant,1,1);
        Advance(w,1);
        t.Check(w.PrismRays.Count==2&&w.PrismRays.Any(r=>r.Support)&&victim.Hp<880,"光棱塔接力增伤");
        Advance(w,6);
        t.Equal(0,w.PrismRays.Count,"光束正常消退");

        w=new GameWorld(48,48);
        Place(w,GrandCannon,10,10);
        Place(w,PowerPlant,1,1);
        var close=w.Spawn("gi",1,13f,11f,0,1000);
        Advance(w,1);
        t.Equal(0,w.Shells.Count,"巨炮不打三格内目标");
        var far=w.Spawn("gi",1,23f,11f,0,1000);
        var near=w.Spawn("gi",1,24f,11f,0,1000);
        Advance(w,1);
        t.Check(w.Shells.Any(s=>s.FiredWeapon=="GrandCannonWeapon"),"巨炮发射实弹");
        Advance(w,23);
        t.Check(far.Hp<1000&&near.Hp<1000&&close.Hp==1000,"巨炮只伤害落点范围内地面目标");

        w=new GameWorld(48,48);
        Place(w,Patriot,10,10);
        Place(w,PowerPlant,1,1);
        var jet=w.Spawn(ProductCatalog.IntruderType,1,19f,10f,2f,1000);
        Advance(w,1);
        t.Equal(0,w.Shells.Count,"爱国者忽略停机飞机");
        jet.TakeOff();
        Advance(w,6);
        t.Check(w.Shells.Any(s=>s.FiredWeapon=="RedEye2"&&s.Target==jet),"导弹跟踪空中飞机");
        Advance(w,20);
        t.Check(jet.Hp<1000,"防空导弹命中");
    }
}
#endif
