#if NEX_BETA
using Nex.App;
using Nex.Engine;
namespace Nex.Tests;

internal static class WeatherLabClockTests
{
    public static void Run(TestRunner t)
    {
        var clock=new WeatherLabClock();
        clock.Reset(null);
        t.Check(!clock.Locked && clock.Minute==720, "实验室从自动正午开始");
        clock.Advance(10);
        t.Check(clock.Minute==780, "按原昼夜周期行进");
        clock.Toggle();
        clock.Advance(30);
        t.Check(clock.Locked && clock.Minute==780, "锁定不走时");
        clock.Set(17*60);
        t.EqualFloat(DayNightCycle.PhaseOfHour(17),clock.Phase,"斜阳时刻");
        clock.Toggle();
        clock.Advance(10);
        t.Check(!clock.Locked && clock.Minute==1080, "从锁定点恢复昼夜");
        clock.Set(30);
        clock.Step(-60);
        t.Check(clock.Minute==1410 && clock.Locked, "退一小时跨午夜并锁定");
        clock.Step(60);
        t.Check(clock.Minute==30, "进一小时跨午夜");
        clock.Seek(.75f);
        t.Check(clock.Minute==1080, "时间条四分之三刻度对应十八点");
        clock.Seek(-1);
        t.Check(clock.Minute==0, "时间条左端");
        clock.Seek(1.4f);
        t.Check(clock.Minute==1435, "时间条右端");
        clock.Toggle();
        clock.Advance(DayNightCycle.DayLengthSeconds);
        t.Check(clock.Minute==1435,"完整昼夜回到起点");
        clock.Reset(22);
        clock.Advance(50);
        t.Check(clock.Locked && clock.Minute==1320,"保留抓图固定时刻");
        clock.Reset(null);
        t.Check(!clock.Locked && clock.Minute==720,"退出重进释放时间锁");
    }
}
#endif
