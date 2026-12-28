#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

internal static class PowerMeterTests
{
    public static void Run(TestRunner t)
    {
        var defaults=new PowerMeterRules();
        var fast=defaults.Apply(UnitRules.ParseSections("[AlliedPowerMeter]\nRangeMW=750\nTravelMs=0\nWarningMs=-20\nTrailMs=5000"))
            .Apply(UnitRules.ParseSections("[AlliedPowerMeter]\nRangeMW=invalid\nHeadroomMW=250"));
        t.Check(fast.RangeMW==750&&fast.TravelMs==0&&fast.WarningMs==0&&fast.TrailMs==3000&&fast.HeadroomMW==250,
            "电力条配置覆盖、无效值和范围");
        var standard=new GridReading(400,85,true,false);
        var low=new GridReading(400,385,true,false);
        var over=new GridReading(400,485,false,false);
        var drill=new GridReading(400,85,false,true);
        var bar=new AlliedPowerMeter();
        bar.Step(standard,0,fast,true);
        t.Check(bar.Range==750&&bar.Output==400&&bar.Demand==85&&!bar.Moving,"关闭升降立即显示");
        bar.Step(standard,1,defaults,true);
        bar.Step(low,.26f,defaults,true);
        t.Check(Math.Abs(bar.Demand-235)<.01f&&bar.Output==400&&bar.Grid==low,"动画中提示使用真实读数");
        float before=bar.Demand;
        bar.Step(standard,0,defaults,true);
        t.Check(bar.Demand==before,"反向切换不跳变");
        bar.Step(standard,1,defaults,true);
        t.Check(bar.Demand==85&&bar.Trail==0&&bar.Range==500,"动画结束无漂移和残影");
        bar.Step(over,.7f,defaults,true);
        t.Check(bar.Range==585&&bar.Grid.Balance==-85&&bar.Output==400,"供电不足保留真实发电上限");
        bar.Step(drill,.7f,defaults,true);
        t.Check(bar.Output==0&&bar.Grid.Production==400&&bar.Demand==85,"停电保持负载及额定产量");
        bar.Step(standard,.1f,defaults,true);
        bar.Step(drill,.6f,defaults,true);
        t.Check(bar.Output==0&&!bar.Moving,"复电时再次停电");
        float last=0;
        for(int i=399;i<1001;i++)
        {
            bar.Step(new(i,85,true,false),1,defaults,true);
            float shown=bar.Output/bar.Range;
            if(shown<last)t.Fail("产量增长时量程跳变 "+i);
            last=shown;
        }
        t.Check(AlliedPowerMeter.Cell(0,60,15,24)==3&&AlliedPowerMeter.Cell(15,60,15,24)==2&&
            AlliedPowerMeter.Cell(24,60,15,24)==1&&AlliedPowerMeter.Cell(60,60,15,24)==0,"原版暗绿黄红帧分段");
        t.Check(AlliedPowerMeter.Cell(40,40,50,60)==0&&AlliedPowerMeter.Cell(0,0,0,0)==0,"缺口不伪造发电量");
        var radar=new AlliedRadarRules();
        t.Check(radar.InReserve(400,340)&&!radar.InReserve(400,339)&&!radar.InReserve(0,0),"低电临界值与雷达一致");
        for(int i=1;i<=5;i++)
        {
            int layers=GraphicsQuality.Resolve((QualityLevel)i,0,1920,1080).ConsoleLightLayers;
            var meter=new AlliedPowerMeter();
            meter.Step(standard,.13f,defaults,layers>0);
            t.Check(meter.Moving==(i>1)&&meter.Grid.Supply==400&&meter.Grid.Load==85,"画质只影响显示 "+i);
            meter.Step(standard,1,defaults,true);
            meter.Step(low,0,defaults,false);
            t.Check(meter.Demand==385&&meter.Trail==0,"精简动效立即到位 "+i);
            t.Check(AlliedPowerMeter.Pulse(.5f,0,layers)==0&&
                (AlliedPowerMeter.Pulse(.5f,1000,layers)>.9f)==(i>1),"预警亮度及禁用 "+i);
        }
    }
}
#endif
