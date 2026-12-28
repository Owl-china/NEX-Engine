#if NEX_BETA
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class AlliedRadarTests
{
    public static void Run(TestRunner t)
    {
        var rules=new AlliedRadarRules();
        var changes=rules.Apply(UnitRules.ParseSections("[AlliedRadar]\nStorm=Sand\nFirstForMs=0\nRefreshMs=1\nEnabled=no"))
            .Apply(UnitRules.ParseSections("[AlliedRadar]\nStorm=??\nReservePct=120"));
        t.Check(changes.Weather(WeatherType.Storm)==RadarFeed.Sand && rules.Weather(WeatherType.Storm)==RadarFeed.Storm &&
            changes.RefreshMs==100&&changes.ReservePct==100&&!changes.Enabled,"雷达分层加载、错误值、边界和关闭");
        var s=new AlliedRadarSignal();
        var power=new RadarPower();
        var sky=new WeatherState();
        void Weather(WeatherType type,float strength=1)
        {
            sky.Set(type,strength);
            sky.SnapToTarget();
        }
        void Step(float dt,bool station=true,bool grid=true,int load=30,bool jam=false,int frames=33)
        {
            power.Update(dt,station&&grid);
            s.Update(rules,dt,power,frames,grid,100,load,sky,jam);
        }
        Step(0,false);
        t.Check(s.Feed==RadarFeed.Standby&&!s.Online,"从未建站时待机");
        Step(.1f);
        t.Check(s.Feed==RadarFeed.Boot&&!s.Online,"开机不提前显示坐标");
        Step(3.4f);
        t.Check(s.Online&&s.Feed==RadarFeed.Online,"自检结束");
        Weather(WeatherType.Rainstorm);
        Step(.1f);
        t.Check(s.Feed==RadarFeed.Rain&&s.Online,"暴雨保持定位");
        Weather(WeatherType.Sandstorm);
        Step(.1f);
        t.Check(s.Feed==RadarFeed.Sand&&s.Online,"沙尘保持定位");
        Weather(WeatherType.Storm);
        Step(0);Step(1.5f);
        t.Check(!s.Online,"首次雷暴失锁");
        Step(.95f);
        t.Check(s.Online,"雷暴重锁");
        Step(1.23f);
        t.Check(!s.Online,"第二次失锁");
        Step(.4f);
        t.Check(s.Online,"第二次恢复");
        Weather(WeatherType.Storm,.1f);
        Step(2);
        t.Check(s.Online,"低强度雷暴不掉线");
        Weather(WeatherType.ElectromagneticStorm);
        Step(0);
        t.Check(!s.Online&&s.Feed==RadarFeed.Jammed,"电磁压制");
        Weather(WeatherType.Clear);
        Step(0,jam:true);
        t.Check(!s.Online&&s.Feed==RadarFeed.Jammed,"手动干扰");
        Step(.1f,load:85);
        t.Check(s.Online&&s.Feed==RadarFeed.Reserve,"供电临界值");
        Step(.1f,grid:false,jam:true);
        t.Check(!s.Online&&s.Feed==RadarFeed.Blackout&&s.WasLive,"断电优先，保留最后回波");
        Step(.4f);Step(.2f,grid:false);Step(1);
        t.Check(!s.Online&&s.Feed==RadarFeed.Boot&&s.Ms==1000,"自检再断电，重新计时");
        Step(3);Step(.2f,station:false);
        t.Check(!s.Online&&s.Feed==RadarFeed.Destroyed,"失站后等待重建");
        for(int i=1;i<=5;i++)
        {
            var q=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080);
            Step(.1f,frames:0);
            t.Check(q.ConsoleLightLayers==i-1&&!s.Online,"五档缺动画素材保留上线等待 "+i);
            Step(4,frames:0);
            t.Check(s.Online,"缺素材回退后恢复 "+i);
            Step(.1f,station:false);
        }
        rules=changes with { Enabled=true, BootMs=0, ReservePct=0 };
        Weather(WeatherType.Storm);
        Step(2,frames:0);
        t.Check(s.Feed==RadarFeed.Sand&&s.Online,"INI 更改天气映射生效");
    }
}
#endif
