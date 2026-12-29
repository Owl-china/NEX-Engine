#if NEX_BETA
using System;
using System.IO;
using System.Linq;
using Nex.App;
using Nex.Core;
using Nex.Engine.Formats;

namespace Nex.Tests;

internal static class MountainBindingTests
{
    private static GameWorld NewWorld() => new(FrontierMap.Width, FrontierMap.Width);

    // 独立从资产原始字节找最高点，再反投影到当前摆放的位置，不用场景中心代替山峰。
    private static (float X,float Y,float Z) Peak(MountainPlacement site)
    {
        var dem = site.Asset.Heights;
        int best = 0, raw = 0;
        for (int i=0; i<256*256; i++)
        {
            int z = dem[2*i] + dem[2*i+1]*256;
            if (z>raw) (best,raw)=(i,z);
        }
        float u = (best%256 - 127.6f) * 8.125f * site.ScaleX / 60;
        float v = (best/256 - 127.6f) * 8.125f * site.ScaleY / 60;
        return (site.X+u+v, site.Y+v-u, raw*.8660254f*site.ScaleY/(64*30));
    }

    internal static void Run(TestRunner t)
    {
        var (mx,my) = FrontierMap.Mountain;
        var (vx,vy) = FrontierMap.Volcano;
        var defaults = new MountainFlightRules();
        var custom = defaults.Apply(UnitRules.ParseSections("[MountainFlight]\nClearance=6\nGradient=.42\n" +
            "LandingHeight=0\nProfileThreshold=.11")).Apply(UnitRules.ParseSections("[MountainFlight]\nGradient=NaN\n"));
        t.Check(defaults.Clearance==3.6f && custom is {Clearance:6,Gradient:.42f,LandingHeight:0,ProfileThreshold:.11f},
            "山体飞行参数分层合并，非数值回退，不污染上一局");
        var bounded = custom.Apply(UnitRules.ParseSections("[MountainFlight]\nClearance=-1\nGradient=99\nLandingHeight=4\nProfileThreshold=-1"));
        t.Check(bounded is {Clearance:1,Gradient:.8f,LandingHeight:1,ProfileThreshold:0},"山体飞行参数限幅");

        for (int id=0; id<LabRanges.Count; id++)
        {
            var asset = new MountainAsset(id);
            var world = NewWorld();
            var terrain = new RangeFlightTerrain(world);
            t.Check(world.FlightTerrain==null && terrain.Sample(mx,my)==(0,0), $"只读素材 {id} 不会生成山体");
            var a = new MountainPlacement(asset,mx,my,.35f,.35f,0);
            var b = new MountainPlacement(asset,vx,vy,.70f,.70f,0);
            terrain.Place(a);
            terrain.Place(b);
            var pa = Peak(a); var pb = Peak(b);
            var sa = terrain.Sample(pa.X,pa.Y); var sb = terrain.Sample(pb.X,pb.Y);
            t.Check(MathF.Abs(sa.Surface-pa.Z)<.002f && MathF.Abs(sb.Surface-pb.Z)<.002f &&
                MathF.Abs(sb.Surface-2*sa.Surface)<.003f && sa.Minimum>sa.Surface+2 && sb.Minimum>sb.Surface+2,
                $"素材 {id} 双锚点和同比缩放，峰顶实高与避障高度分开");
            t.Check(!terrain.CanLand(pa.X,pa.Y) && !terrain.CanLand(pb.X,pb.Y) &&
                terrain.CanLand(99,99) && terrain.Sample(99,99)==(0,0) && terrain.Count==2,
                $"素材 {id} 两处山峰禁降，中间无虚假山体");
            var crash = world.SampleCrashSurface(pb.X,pb.Y);
            t.Check(crash.Kind==CrashSurfaceKind.Mountain && MathF.Abs(crash.Height-pb.Z)<.002f &&
                crash.Height<sb.Minimum, $"素材 {id} 接触面使用原始高度");
            terrain.Place(b);
            t.Check(terrain.Sample(pb.X,pb.Y)==sb && terrain.ProfileCount==2,
                $"素材 {id} 重叠处不叠高，重复摆放复用净空场");
        }

        var cone = new MountainAsset(FrontierVolcano.MountainId);
        var snow = new MountainAsset(2);
        var scene = NewWorld();
        var heli = scene.Spawn(ProductCatalog.NightHawkType,Scenario.PlayerOwner,vx-25,vy+25,4);
        var ranges = new RangeFlightTerrain(scene);
        var snowSite = new MountainPlacement(snow,mx,my,.62f,.62f,0);
        var ventSite = new MountainPlacement(cone,vx,vy,.6f,.6f,0);
        ranges.Place(snowSite);
        ranges.Place(ventSite);
        var plane = scene.Spawn(ProductCatalog.IntruderType,Scenario.PlayerOwner,mx-30,my+30,5);
        t.Check(heli.FlightTerrain==ranges && plane.FlightTerrain==ranges && scene.FlightTerrain==ranges,
            "先出生和后出生的飞行器共用本局山体");
        var p = Peak(ventSite);
        var higher = new RangeFlightTerrain(NewWorld(),custom);
        higher.Place(ventSite);
        t.Check(ranges.Sample(p.X,p.Y).Surface==higher.Sample(p.X,p.Y).Surface &&
            higher.Sample(p.X,p.Y).Minimum>ranges.Sample(p.X,p.Y).Minimum+2 &&
            higher.CanLand(99,99),"INI 提高净空会提前爬升，贴图高度、接触表面和平地不变");
        var ember = FrontierVolcano.Load()!;
        float s = new FrontierRules().Apply(ember.Sections).VolcanoScale*.01f;
        var emberSite = new MountainPlacement(cone,ember.Peak.X,ember.Peak.Y,s,s,4);
        var battle = NewWorld();
        battle.SetTileLevels(Enumerable.Repeat((byte)4,battle.Width*battle.Height).ToArray());
        var main = new RangeFlightTerrain(battle);
        main.Place(emberSite);
        var q = Peak(emberSite);
        t.Check(MathF.Abs(battle.SampleCrashSurface(q.X,q.Y).Top-(2+q.Z))<.002f &&
            main.Sample(vx,vy)==(0,0) && main.Sample(mx,my)==(0,0) && main.Count==1,
            "烬冠主峰带入独立锚点和地基高程，不重复抬升、不残留普通前哨山体");

        plane.SetBodyAngle(-MathF.PI/4);
        plane.TakeOff();
        plane.MoveTo(mx+36,my-36);
        float max=0, closest=100, maxStep=0;
        for(int frame=0;frame<2800 && plane.X<mx+21;frame++)
        {
            float before=plane.Altitude;
            plane.Update(1f/60);
            if(plane.X<mx-18)continue;
            max=MathF.Max(max,plane.Altitude);
            closest=MathF.Min(closest,plane.Altitude-plane.TerrainBelow);
            maxStep=MathF.Max(maxStep,MathF.Abs(before-plane.Altitude));
        }
        t.Check(plane.X>mx+20 && max>plane.FlightAltitude+1 && closest>1.5f &&
            maxStep<=plane.Speed/60*1.1f && MathF.Abs(plane.Altitude-plane.FlightAltitude)<.01f,
            $"前哨越雪山后恢复巡航，峰值 {max:F2} 净空 {closest:F2} 步长 {maxStep:F3}");
        heli.TakeOff();
        heli.MoveTo(vx,vy);
        for(int i=0;i<2200;i++)heli.Update(1f/60);
        t.Check(heli.TerrainBelow>2 && heli.Altitude>heli.FlightAltitude+2 && !heli.ToggleHelicopterLanding(),
            "前哨火山实际悬停升高、无法落进喷口");

        VerifyClouds(t, scene, ranges, ventSite);
        VerifySeams(t, cone, snow, custom);
        VerifyPeaks(t);
        string Broken(string path) => LabRanges.Asset(path.EndsWith(".dem",StringComparison.Ordinal) ? "0.mask" : path);
        t.Check(SkirmishMountains.Load("tem",75,Broken,88)==null,"残缺的高度图不可生成仅有画面的山峰");
    }

    private static void VerifySeams(TestRunner t,MountainAsset cone,MountainAsset snow,MountainFlightRules custom)
    {
        var a=new MountainPlacement(cone,96.25f,96.5f,.63f,.63f,0);
        var b=new MountainPlacement(snow,100.75f,96,.35f,.35f,0);
        var onlyA=new RangeFlightTerrain(NewWorld(),custom);
        var onlyB=new RangeFlightTerrain(NewWorld(),custom);
        var both=new RangeFlightTerrain(NewWorld(),custom);
        onlyA.Place(a);
        onlyB.Place(b);
        both.Place(b);
        both.Place(a);
        bool same=true, continuous=true, overlap=false, approach=false;
        for(int x=32;x<=160;x+=8)
        for(int y=32;y<=160;y++)
        {
            var left=onlyA.Sample(x,y);
            var right=onlyB.Sample(x,y);
            var combined=both.Sample(x,y);
            same &= combined==(MathF.Max(left.Surface,right.Surface),MathF.Max(left.Minimum,right.Minimum));
            overlap |= left.Surface>0 && right.Surface>0;
            approach |= combined.Surface==0 && combined.Minimum>0;
            continuous &= MathF.Abs(both.Sample(x-.001f,y).Minimum-both.Sample(x+.001f,y).Minimum)<.004f;
        }
        t.Check(same && overlap && approach && continuous,"双峰交界逐点取高，分块边界保留提前爬升坡");
        var strict=new RangeFlightTerrain(NewWorld(),custom with {LandingHeight=0});
        var loose=new RangeFlightTerrain(NewWorld(),custom with {LandingHeight=1});
        var small=new MountainPlacement(snow,80,80,.05f,.05f,0);
        strict.Place(small);
        loose.Place(small);
        var p=Peak(small);
        t.Check(!strict.CanLand(p.X,p.Y) && loose.CanLand(p.X,p.Y) &&
                strict.Sample(p.X,p.Y)==loose.Sample(p.X,p.Y),"禁降阈值只改变降落判定，不改变实体或净空高度");
        loose.World.FillTerrain(41,41,1,1,TerrainType.Rock);
        t.Check(!loose.CanLand(41.5f,41.5f) && loose.CanLand(42.5f,42.5f),"禁降查询使用落点所在格，不将奇数格心四舍五入到邻格");
        var edge=new RangeFlightTerrain(NewWorld(),custom with {ProfileThreshold=.25f});
        edge.Place(small with {ScaleX=.01f,ScaleY=.01f});
        var peak=Peak(edge[0]);
        var low=edge.Sample(peak.X,peak.Y);
        t.Check(low.Surface>0 && low.Minimum==0,"避障噪声阈值不抹去小山丘的真实高度");
    }

    private static void VerifyClouds(TestRunner t,GameWorld world,RangeFlightTerrain terrain,MountainPlacement cone)
    {
        var sky=new WeatherOverlay();
        sky.SetView(world,0,0,1);
        float x=cone.ProjectedX+30, y=cone.ProjectedY+15;
        var buf=new float[96*96];
        void Read(float u,float v)=>sky.SampleCloudTerrain(u-480,v-480,10,96,96,buf);
        Read(x,y);
        var original=buf.ToArray();
        float high=original.Max();
        terrain.Place(cone);
        Read(x,y);
        t.Check(high>Peak(cone).Z*20 && high<=Peak(cone).Z*30+.01f && original.SequenceEqual(buf),
            "前哨云影取当前山峰高度，重叠处不重复抬高");
        Read(x+9000,y+9000);
        t.Check(buf.All(f=>f==0),"镜头离开后不显示虚假山脊");
        Read(x,y);
        t.Check(original.SequenceEqual(buf),"折返后投影仍与实际山体对齐");
        sky.SetView(NewWorld(),0,0,1);
        Read(x,y);
        t.Check(buf.All(f=>f==0),"换局后同一地点没有旧高度");
    }

    private static void VerifyPeaks(TestRunner t)
    {
        // 在前哨格网上构造一段有高度的岩台，直接走正式小山峰放置和烘焙登记路径。
        var (mx,my)=FrontierMap.Mountain;
        var world=NewWorld();
        var tiles=from y in Enumerable.Range(0,FrontierMap.Width)
                  from x in Enumerable.Range(0,FrontierMap.Width)
                  where FrontierVolcano.OnMap(x,y)
                  select new MapTileEntry{X=(short)x,Y=(short)y,Level=4};
        var map=MapFile.CreateTerrain(FrontierMap.DisplayName,"SNOW",FrontierMap.Size,FrontierMap.Size,tiles);
        world.SetTileLevels(Enumerable.Repeat((byte)4,world.Width*world.Height).ToArray());
        world.FillTerrain(mx-8,my-8,17,17,TerrainType.Rock);
        var terrain=new RangeFlightTerrain(world);
        using var view=new TemperateView(Palette.Load(new byte[768]),null,"sno",new(),null);
        view.UseSkirmishMountains("sno",75,terrain,map,0,88);
        t.Check(world.FlightTerrain==null && view.SkirmishPeakCount==0,"岩壁材质自身不制造山峰");
        view.UseSkirmishMountains("sno",75,terrain,map,6,88);
        t.Check(terrain.Count==6 && terrain.Count==view.SkirmishPeakCount && world.FlightTerrain==terrain,
            "可见完整山峰与已经登记的高度一一对应");
        var atlas=SkirmishMountains.Load("sno",75,LabRanges.Asset,88)!;
        var sites=SkirmishMountainSites.Find(world,map,atlas.Peaks,6);
        bool aligned=true;
        for(int i=0; i<sites.Count; i++)
        {
            var site=sites[i];
            var placed=terrain[i];
            var a=placed.Asset;
            float x=placed.ProjectedX + a.Left * placed.ScaleX;
            float y=placed.ProjectedY + a.Top * placed.ScaleY;
            var p=Peak(placed);
            aligned &= MathF.Abs(x-(site.X-site.Peak.Width/2))<.002f &&
                       MathF.Abs(y-(site.Y-site.Peak.Height/2))<.002f &&
                       terrain.Sample(p.X,p.Y).Surface>=p.Z-.002f &&
                       placed.BaseLevel==site.Cell.Level && placed.Asset.Id==site.Peak.Asset.Id;
        }
        t.Check(aligned && sites.Count>0,"裁切、取整和岩台级差反算后，小山峰与原图逐座对齐");
    }
}
#endif
