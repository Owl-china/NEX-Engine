#if NEX_BETA
using System;
using Nex.App;
using Nex.Core;

namespace Nex.Tests;

/// <summary>环境天气：类型切换、强度过渡与晴天回收。</summary>
internal static class WeatherTests
{
    private readonly record struct TestRegion(int Id, float X, float Y, float Radius, bool Active = true) : IHitRegion
    {
        public (float Left, float Top, float Right, float Bottom) Bounds =>
            (X - Radius, Y - Radius * .5f, X + Radius, Y + Radius * .5f);
        public bool Hit(float x, float y) =>
            Active && MathF.Abs(x-X) < Radius && MathF.Abs((y-Y)*2) < Radius;
    }

    private static void RegionOrder(TestRunner t)
    {
        var regions = new OrderedRegions<TestRegion>();
        var all = new System.Collections.Generic.List<TestRegion>();
        void Add(TestRegion r) { regions.Add(r); all.Add(r); }
        int At(float x, float y) => regions.TryFind(x,y,out var found) ? found.Id : -1;
        int Scan(float x, float y)
        {
            for (int i = all.Count-1; i >= 0; --i) if (all[i].Hit(x,y)) return all[i].Id;
            return -1;
        }

        t.Equal(-1,At(0,0),"无投影区域");
        for (int i = 0; i < 63; ++i) Add(new(i, -128, 256, 7));
        t.Equal(62,At(-128,256),"小集合按相反登记顺序命中");
        Add(new(63, -128, 256, 5, false));
        t.Equal(62,At(-128,256),"首次建索引时跳过不能命中的重叠区");
        Add(new(64, -128, 256, 3));
        t.Equal(64,At(-128,256),"建索引后追加区域");
        t.Equal(62,At(-125,256),"精判保留开区间边缘");
        t.Equal(-1,At(-128,259.5f),"压缩后的纵向边缘");
        regions.Clear();
        all.Clear();
        for (int i = 0; i < 65; ++i) Add(new(i+80, 8064, 256, 3));
        t.Equal(-1,At(-128,256),"等长重建后同桶远点不命中");
        t.Equal(144,At(8064,256),"等长重建后返回新成员");
        Add(new(145, 0, 0, 18000));
        t.Equal(145,At(-16250,-8888),"超出桶周期的区域仍参与查找");
        var random = new Random(250);
        foreach (int count in new[]{ 1, 63, 64, 65, 257, 1024 })
        {
            regions.Clear();
            all.Clear();
            bool same = At(0,0) == -1;
            for (int i=0; i<count; ++i) Add(new(i, random.Next(-2050,2050), random.Next(-1024,1024),
                1+random.NextSingle()*142, i%11!=0));
            for (int i=0; i<2048; ++i)
            {
                var p=all[i%all.Count];
                float x = i%4==0 ? p.X : i%4==1 ? MathF.BitDecrement(p.X+p.Radius) : random.Next(-2192,2192);
                float y = i%4<2 ? p.Y : random.Next(-1100,1100);
                same &= At(x,y)==Scan(x,y);
            }
            t.Check(same, "投影区域候选与逐项逆序扫描一致 " + count);
        }
    }


    public static void Run(TestRunner t)
    {
        RegionOrder(t);
        {
            float AfterRain(WeatherType rain, float strength = 1) => RainPools.Advance(0,rain,strength,8,1);
            float light = AfterRain(WeatherType.LightRain), rain = AfterRain(WeatherType.Rain);
            float heavy = AfterRain(WeatherType.HeavyRain), storm = AfterRain(WeatherType.Rainstorm);
            t.Check(0 < light && light < rain && rain < heavy && heavy < storm && storm < 1, "同样八秒，雨越大积水越快");
            t.Check(AfterRain(WeatherType.Rain,.5f) < rain, "同类降雨中强度影响积水");
            t.EqualFloat(0,AfterRain(WeatherType.Rain,0), "强度为零不会积水");
            t.EqualFloat(0,AfterRain(WeatherType.Clear), "晴天不积水");
            float stepped = 0;
            for (int i=0;i<480;i++) stepped = RainPools.Advance(stepped,WeatherType.HeavyRain,1,1f/60,1);
            t.Check(Math.Abs(heavy-stepped) < .0001f, "积水与帧率无关");
            float rest = RainPools.Advance(storm,WeatherType.Clear,0,3,1);
            t.Check(rest > 0 && rest < storm, "雨停后水塘逐渐缩小");
            t.Check(RainPools.Advance(storm,WeatherType.Heat,1,3,1) < rest, "炎热天气排水更快");
            t.EqualFloat(0,RainPools.Advance(rest,WeatherType.Clear,0,60,1), "积水最终干涸");

            var ground = new GameWorld(10,10);
            var z = new byte[11,11];
            float Radius() => RainPools.Clearance(ground,null,z,4,4);
            t.Check(Radius() > 120, "平地允许形成小水塘");
            ground.FillTerrain(5,4,1,1,TerrainType.Water);
            t.Check(Radius() > 20 && Radius() < 22, "岸边积水限制在陆地一侧");
            t.EqualFloat(0,RainPools.Clearance(ground,null,z,5,4), "水面没有额外水洼");
            ground.FillTerrain(4,4,1,1,TerrainType.Rock);
            t.EqualFloat(0,Radius(), "石壁不积水");
            ground.FillTerrain(4,4,1,1,TerrainType.Clear);
            z[4,4] = 1;
            t.EqualFloat(0,Radius(), "斜坡上不出现平面水塘");
            z[4,4] = 0;
            t.EqualFloat(0,RainPools.Clearance(ground,new bool[100],z,4,4), "地图外没有积水");
        }

        {
            var step = new RainPools.Stride();
            bool Move(float x,float y,float time,bool foot = true) =>
                step.Advance(x,y,time,foot,out _,out _,out _,out _);
            t.Check(!Move(0,0,0) && !Move(0,0,.1f), "初次绘制或原地不溅水");
            t.Check(!Move(5,0,.15f), "尚未迈满一步不重复溅水");
            t.Check(step.Advance(7,0,.2f,true,out float dx,out float dy,out int side,out float slow) &&
                dx == 1 && dy == 0 && side == 1, "首步沿移动方向落水");
            t.Check(step.Advance(7,7,.25f,true,out dx,out dy,out side,out float fast) &&
                dx == 0 && dy == 1 && side == -1 && fast > slow, "换脚转向，速度越高水花越大");
            t.Check(!Move(80,7,.35f) && !Move(90,7,1), "传送或离开视野后不连出水痕");
            t.Check(step.Advance(95,7,1.1f,false,out _,out _,out side,out _) && side == 0,
                "车辆按更短间距采样双侧水花");
            byte[] mask = { 0, 255, 255, 0, 0, 0, 0, 255 };
            bool Wet(int shape,float u,float v) => RainPools.InWater(mask,2,2,2,shape,u,v);
            t.Check(Wet(0,.75f,.25f) && !Wet(0,.25f,.25f) && !Wet(0,.75f,.75f), "泥岸和水面按不规则轮廓区分");
            t.Check(!Wet(0,1,.25f) && !Wet(0,-.1f,.25f) && Wet(1,.75f,.75f), "水波不会跨到图集邻块");
        }
        var noon = CloudLight.At(WeatherType.Clear, 1, 0);
        t.Check(noon.Shadow > 0 && noon.Shafts > 0, "晴朗正午有云影和穿云光");
        t.Equal(default(CloudLight), CloudLight.At(WeatherType.Clear, 1, .5f), "天气控制机遮住日光");
        foreach (var sky in Enum.GetValues<WeatherType>())
        {
            t.Equal(default(CloudLight), CloudLight.At(sky, 0, 0), $"夜间无日照：{sky}");
            if (sky != WeatherType.Clear)
                t.Equal(default(CloudLight), CloudLight.At(sky, 1, 0), $"非晴天关闭云影和穿云光：{sky}");
        }

        var weather = new WeatherState();
        t.Equal(WeatherType.Clear, weather.Type, "开局是晴天");
        t.EqualFloat(0f, weather.Intensity, "晴天没有降水强度");
        t.Check(!weather.IsActive, "晴天不激活降水");

        // 切到下雨：类型立即生效，强度从零开始爬升
        weather.Set(WeatherType.Rain, 0.8f);
        t.Equal(WeatherType.Rain, weather.Type, "切换后类型是下雨");
        t.EqualFloat(0f, weather.Intensity, "切换瞬间强度从零开始");
        t.Equal(default(CloudLight), CloudLight.At(weather.Type, 1, 0), "切到雨天的第一帧就关闭云影和穿云光");
        t.EqualFloat(0.8f, weather.TargetIntensity, "目标强度按参数记录");

        for (var i = 0; i < 60; i++)
            weather.Update(1f / 60f);
        t.Check(weather.Intensity > 0.4f && weather.Intensity < 0.8f, "一秒后强度爬升过半");

        for (var i = 0; i < 180; i++)
            weather.Update(1f / 60f);
        t.EqualFloat(0.8f, weather.Intensity, "强度最终停在目标值");

        // 同类型只改目标：不会重新从零淡入
        weather.Set(WeatherType.Rain, 0.4f);
        t.EqualFloat(0.8f, weather.Intensity, "同类型切换不重置强度");
        for (var i = 0; i < 120; i++)
            weather.Update(1f / 60f);
        t.EqualFloat(0.4f, weather.Intensity, "同类型可以平滑削弱");

        // 换类型：强度清零再爬升，避免雨丝直接变成雪花
        weather.Set(WeatherType.Snow);
        t.Equal(WeatherType.Snow, weather.Type, "切换后类型是下雪");
        t.EqualFloat(0f, weather.Intensity, "换类型时强度清零");

        // 直接命令晴天：先淡出，归零后类型回到 Clear
        for (var i = 0; i < 60; i++)
            weather.Update(1f / 60f);
        weather.Set(WeatherType.Clear, 0f);
        t.Equal(WeatherType.Snow, weather.Type, "淡出途中仍保留原类型");
        t.Equal(default(CloudLight), CloudLight.At(weather.Type, 1, 0), "雪未完全停时不提前出现云影和穿云光");
        for (var i = 0; i < 120; i++)
            weather.Update(1f / 60f);
        t.Equal(WeatherType.Clear, weather.Type, "强度归零后回到晴天");
        t.Equal(noon, CloudLight.At(weather.Type, 1, 0), "收晴后恢复云影和穿云光");
        t.EqualFloat(0f, weather.Intensity, "晴天强度为零");

        // 强度夹取到 0~1；SnapToTarget 供抓帧与脚本直接到位
        weather.Set(WeatherType.Storm, 5f);
        t.EqualFloat(1f, weather.TargetIntensity, "超过 1 的强度被夹取");
        weather.SnapToTarget();
        t.EqualFloat(1f, weather.Intensity, "直接走完过渡到满强度");

        // 刮风与暴风雨：同样走类型切换 + 强度过渡
        weather.Set(WeatherType.Wind, 0.6f);
        weather.SnapToTarget();
        t.Equal(WeatherType.Wind, weather.Type, "刮风类型生效");
        t.EqualFloat(0.6f, weather.Intensity, "刮风强度到位");
        bool steady = true;
        for (int i = 0; i < 1200; i++)
        {
            weather.Update(.05f);
            steady &= weather.Type == WeatherType.Wind && weather.Intensity == .6f;
        }
        t.Check(steady, "持续刮风一分钟不变化、不停歇");

        weather.Set(WeatherType.Storm, 1f);
        t.Equal(WeatherType.Storm, weather.Type, "暴风雨类型生效");
        weather.SnapToTarget();
        t.EqualFloat(1f, weather.Intensity, "暴风雨强度到位");
        weather.Update(11f);
        t.EqualFloat(1f, weather.Intensity, "暴风雨风力保持稳定");

        weather.Set(WeatherType.Sandstorm, 1f);
        weather.SnapToTarget();
        t.Equal(WeatherType.Sandstorm, weather.Type, "沙尘暴类型生效");

        // 雾霾：没有降水也没有风，只按地形高度叠雾，同样走类型切换 + 强度过渡
        weather.Set(WeatherType.Smog, 0.9f);
        t.Equal(WeatherType.Smog, weather.Type, "雾霾类型生效");
        weather.SnapToTarget();
        t.EqualFloat(0.9f, weather.Intensity, "雾霾强度到位");

        // 候选表是各地形的全天并集。实际出现还会检查当地时钟和水面。
        static bool Allows(string extension, WeatherType type)
        {
            foreach (var candidate in WeatherRules.ForTheater(extension))
                if (candidate == type)
                    return true;

            return false;
        }

        t.Check(Allows(".tem", WeatherType.Rain), "温带会下雨");
        t.Check(Allows(".tem", WeatherType.Wind), "温带会刮风");
        t.Check(Allows(".tem", WeatherType.Snow), "温带夜间可下雪");
        t.Check(Allows(".tem", WeatherType.LightSnow), "温带夜间可下小雪");
        t.Check(!Allows(".tem", WeatherType.Sandstorm), "温带没有沙尘暴");
        t.Check(Allows(".urb", WeatherType.Rain), "城市会下雨");
        t.Check(Allows(".urb", WeatherType.Wind), "城市会刮风");
        t.Check(Allows(".tem", WeatherType.LightRain), "温带会下小雨");
        t.Check(Allows(".tem", WeatherType.HeavyRain), "温带会下大雨");
        t.Check(Allows(".tem", WeatherType.Rainstorm), "温带会下暴雨");
        t.Check(Allows(".urb", WeatherType.Rainstorm), "城市会下暴雨");
        t.Check(Allows(".sno", WeatherType.LightRain), "雪地午间可下小雨");

        // 雨势分级：小雨 0 到暴雨 3，暴风雨按暴雨
        t.Equal(0, WeatherRules.RainLevel(WeatherType.LightRain), "小雨是 0 级");
        t.Equal(1, WeatherRules.RainLevel(WeatherType.Rain), "中雨是 1 级");
        t.Equal(2, WeatherRules.RainLevel(WeatherType.HeavyRain), "大雨是 2 级");
        t.Equal(3, WeatherRules.RainLevel(WeatherType.Rainstorm), "暴雨是 3 级");
        t.Equal(3, WeatherRules.RainLevel(WeatherType.Storm), "暴风雨按暴雨级");
        t.Equal(-1, WeatherRules.RainLevel(WeatherType.Snow), "雪不是降雨");
        t.Check(Allows(".sno", WeatherType.Snow), "雪地会下雪");
        t.Check(Allows(".sno", WeatherType.LightSnow), "雪地会下小雪");
        t.Check(Allows(".sno", WeatherType.HeavySnow), "雪地会下大雪");
        t.Check(Allows(".sno", WeatherType.Blizzard), "雪地会下暴雪");

        // 雪势分级：小雪 0 到暴雪 3
        t.Equal(0, WeatherRules.SnowLevel(WeatherType.LightSnow), "小雪是 0 级");
        t.Equal(1, WeatherRules.SnowLevel(WeatherType.Snow), "中雪是 1 级");
        t.Equal(2, WeatherRules.SnowLevel(WeatherType.HeavySnow), "大雪是 2 级");
        t.Equal(3, WeatherRules.SnowLevel(WeatherType.Blizzard), "暴雪是 3 级");
        t.Equal(-1, WeatherRules.SnowLevel(WeatherType.Rain), "雨不是降雪");

        // 雾霾：温带 / 城市会起霾，雪地与沙漠不会；既不算降雨也不算降雪
        t.Check(Allows(".tem", WeatherType.Smog), "温带会起雾霾");
        t.Check(Allows(".urb", WeatherType.Smog), "城市会起雾霾");
        t.Check(Allows(".sno", WeatherType.Smog), "雪地清晨偶有雾霾");
        t.Check(!Allows(".des", WeatherType.Smog), "沙漠没有雾霾");
        t.Equal(-1, WeatherRules.RainLevel(WeatherType.Smog), "雾霾不是降雨");
        t.Equal(-1, WeatherRules.SnowLevel(WeatherType.Smog), "雾霾不是降雪");

        // 极热：只有画面热浪折射，既不算降雨也不算降雪，温带夏日也有低概率出现
        t.Equal(-1, WeatherRules.RainLevel(WeatherType.Heat), "极热不是降雨");
        t.Equal(-1, WeatherRules.SnowLevel(WeatherType.Heat), "极热不是降雪");
        t.Check(!Allows(".tem", WeatherType.Heat), "温带不再自动出现极热");

        // 极光：雪地专属的极夜天象，既不是降雨也不是降雪，同样走类型切换 + 强度过渡
        weather.Set(WeatherType.Aurora, 0.9f);
        t.Equal(WeatherType.Aurora, weather.Type, "极光类型生效");
        weather.SnapToTarget();
        t.EqualFloat(0.9f, weather.Intensity, "极光强度到位");
        t.Equal(-1, WeatherRules.RainLevel(WeatherType.Aurora), "极光不是降雨");
        t.Equal(-1, WeatherRules.SnowLevel(WeatherType.Aurora), "极光不是降雪");
        t.Check(Allows(".sno", WeatherType.Aurora), "雪地会出现极光");
        t.Check(!Allows(".tem", WeatherType.Aurora), "温带没有极光");
        t.Check(!Allows(".des", WeatherType.Aurora), "沙漠没有极光");
        t.Check(!Allows(".lun", WeatherType.Aurora), "月球没有极光");

        // 冰雹：温带与雪地的固态降水，既不算降雨也不算降雪
        weather.Set(WeatherType.Hail, 0.9f);
        t.Equal(WeatherType.Hail, weather.Type, "冰雹类型生效");
        weather.SnapToTarget();
        t.EqualFloat(0.9f, weather.Intensity, "冰雹强度到位");
        t.Equal(-1, WeatherRules.RainLevel(WeatherType.Hail), "冰雹不是降雨");
        t.Equal(-1, WeatherRules.SnowLevel(WeatherType.Hail), "冰雹不是降雪");
        t.Check(Allows(".tem", WeatherType.Hail) && Allows(".sno", WeatherType.Hail), "温带与雪地会落冰雹");
        t.Check(!Allows(".des", WeatherType.Hail), "沙漠没有冰雹");

        // 酸雨：借用中雨粒子与水花的腐蚀性降雨，只在温带与城市出现
        weather.Set(WeatherType.AcidRain, 0.9f);
        t.Equal(WeatherType.AcidRain, weather.Type, "酸雨类型生效");
        weather.SnapToTarget();
        t.EqualFloat(0.9f, weather.Intensity, "酸雨强度到位");
        t.Equal(1, WeatherRules.RainLevel(WeatherType.AcidRain), "酸雨按中雨渲染");
        t.Equal(-1, WeatherRules.SnowLevel(WeatherType.AcidRain), "酸雨不是降雪");
        t.Check(!Allows(".tem", WeatherType.AcidRain) && !Allows(".urb", WeatherType.AcidRain) &&
            Allows(".vol",WeatherType.AcidRain),"酸雨转入火山地形");
        t.Check(!Allows(".sno", WeatherType.AcidRain), "雪地没有酸雨");

        t.Check(Allows(".sno", WeatherType.Wind), "雪地会刮风");
        t.Check(Allows(".sno", WeatherType.Rain), "雪地午间可下中雨");
        t.Check(!Allows(".des", WeatherType.Snow)
            && Allows(".des", WeatherType.Sandstorm)
            && Allows(".des", WeatherType.Heat) && Allows(".des", WeatherType.DustDevil)
            && Allows(".des", WeatherType.FireWhirl), "沙漠允许沙尘、热浪与干热旋风");
        t.Equal(0, WeatherRules.ForTheater(".lun").Count, "月球没有天气");

        // 自动排程：随机等待后开始一场限定天气，持续时间到了再发一次收晴请求
        var snowSchedule = new WeatherScheduler(seed: 7);
        WeatherRequest? snowStart = null;
        for (var i = 0; i < 60 * 120 && snowStart is null; i++)
            snowStart = snowSchedule.Update(1f / 60f, ".sno");

        t.Check(snowStart is not null, "雪地两分钟内会排到天气");
        t.Check(snowStart!.Value.Type is WeatherType.Wind or WeatherType.Aurora or WeatherType.Hail
                or WeatherType.Waterspout or WeatherType.ElectromagneticStorm or WeatherType.Tornado
                or WeatherType.LightRain or WeatherType.Rain or WeatherType.Smog
                || WeatherRules.SnowLevel(snowStart.Value.Type) >= 0,
            "雪地仅出现雪地剧场的天气");
        t.Check(snowStart.Value.Intensity > 0f && snowStart.Value.Intensity <= 1f, "排程强度在 0~1");

        var desertSchedule = new WeatherScheduler(seed: 3);
        WeatherRequest? desertStart = null;
        var cleared = false;
        for (var i = 0; i < 60 * 300; i++)
        {
            var request = desertSchedule.Update(1f / 60f, ".des");
            if (request is not { } value)
                continue;

            if (desertStart is null)
            {
                desertStart = value;
                t.Check(value.Type is WeatherType.Sandstorm or WeatherType.Heat or WeatherType.DustDevil
                    or WeatherType.FireWhirl or WeatherType.Tornado or WeatherType.Waterspout or WeatherType.Wind
                    or WeatherType.LightRain or WeatherType.Rain or WeatherType.HeavyRain, "沙漠允许少量降雨和水陆风柱，禁电磁风暴");
            }
            else if (value.Type == WeatherType.Clear)
            {
                cleared = true;
                break;
            }
        }

        t.Check(desertStart is not null && cleared, "天气到时自动收晴");

        // 世界层接口：切换后由 GameWorld.Update 推进强度
        var world = new GameWorld(64, 64);
        world.SetWeather(WeatherType.Rain, 1f);
        for (var i = 0; i < 120; i++)
            world.Update(1f / 60f);
        t.Equal(WeatherType.Rain, world.Weather.Type, "世界层天气类型");
        t.Check(world.Weather.Intensity > 0.9f, "世界层推进天气强度");

        WeatherDamagesUnits(t);
        WeatherEventTests.Run(t);
        ExtremeWarnings(t);
        SightAndWaves(t);
    }

    private static void ExtremeWarnings(TestRunner t)
    {
        var seen = new System.Collections.Generic.HashSet<WeatherType>();
        foreach (var theater in new[] { ".tem", ".sno", ".des", ".vol", ".lun" })
        {
            var schedule = new WeatherScheduler(42);
            (WeatherType Main, WeatherMembers Members)? warned = null;
            int ticks = 0;
            WeatherRequest? previous=null;
            bool valid = true;
            for (int i = 0; i < 60 * 28000; i++)
            {
                var request = schedule.Update(1f / 60f, theater, hour:14);
                if (schedule.Warning is { } warning)
                {
                    warned ??= (warning.Type,warning.Members);
                    valid &= request is null && (warning.Type,warning.Members) == warned && warning.SecondsRemaining == 15 - ticks / 60;
                    ticks++;
                }
                else if (request is { } next)
                {
                    // A shorter companion can finish without starting another storm.
                    bool continued=previous is {} ongoing && ongoing.Type==next.Type &&
                        ongoing.Members!=next.Members && ongoing.Members!=default;
                    if(continued)valid&=ticks==0 && previous!.Value.Intensity==next.Intensity;
                    else if (WeatherRules.IsExtreme(next.Type) || WeatherRules.IsExtreme(next.Members.A) ||
                             WeatherRules.IsExtreme(next.Members.B) || WeatherRules.IsExtreme(next.Members.C))
                    {
                        valid &= ticks == 900 && warned == (next.Type,next.Members);
                        if(WeatherRules.IsExtreme(next.Type))seen.Add(next.Type);
                        for(int j=0;j<WeatherMembers.Capacity;j++)
                            if(WeatherRules.IsExtreme(next.Members[j]))seen.Add(next.Members[j]);
                    }
                    else valid &= ticks == 0;
                    previous=next;
                    warned = null;
                    ticks = 0;
                }
                else valid &= ticks == 0;
                if (theater == ".lun") valid &= request is null && schedule.Warning is null;
            }
            t.Check(valid, $"{theater} 只有极端天气提前 900 帧预警，倒数到 1 后按预告切换");
        }
        t.Equal(9, seen.Count, "九种极端天气均可在自动对局中预警并出现");
        var first = new WeatherScheduler(3);
        for (var i = 0; i < 12000 && first.Warning == null; i++) first.Update(.25f, ".des");
        t.Check(first.Warning != null, "切图前有预警");
        first.Update(0, ".lun");
        t.Check(first.Warning == null, "切换到月球后预警消失");
        for (var i = 0; i < 12000 && first.Warning == null; i++) first.Update(.25f, ".des");
        first.Reset();
        t.Check(first.Warning == null, "重新开局清空预警");
    }

    private static void SightAndWaves(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        world.Spawn("gi", Scenario.PlayerOwner, 4.5f, 4.5f, 2f).CanRetreat = false;
        var power = BuildingCatalog.Get(BuildingCatalog.PowerPlant);
        var building = world.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.PlayerOwner,
            24, 24, power.Width, power.Height, 0, true) ?? throw new InvalidOperationException();
        var calm = SeaWaves.TargetStrength(WeatherType.Clear, 0);
        foreach (var type in Enum.GetValues<WeatherType>())
        {
            bool storm = type is WeatherType.Storm or WeatherType.Blizzard or WeatherType.Sandstorm;
            bool reduced = storm || type == WeatherType.Smog;
            t.Equal(storm || type is WeatherType.AcidRain or WeatherType.Hail or WeatherType.Tornado
                    or WeatherType.FireWhirl or WeatherType.Waterspout or WeatherType.ElectromagneticStorm,
                WeatherRules.IsExtreme(type), $"{type} 极端天气分类");
            world.SetWeather(type, .8f);
            world.Weather.SnapToTarget();
            world.Fog.Recompute(world, Scenario.PlayerOwner);
            t.Check(world.Fog.IsVisible(8, 4) && world.Fog.IsVisible(9, 4) == !reduced
                && world.Fog.IsVisible(10, 4) == !reduced && !world.Fog.IsVisible(11, 4),
                $"{type} 单位视野按天气在 4 格和 6 格间切换");
            t.Check(world.Fog.IsVisible(building.CenterX + 7f, building.CenterY), $"{type} 建筑视野不变");
            float expected = type switch
            {
                WeatherType.LightRain => .2f,
                WeatherType.Wind or WeatherType.Rain => .4f,
                WeatherType.HeavyRain => .6f,
                WeatherType.Rainstorm => .8f,
                WeatherType.Tornado => .75f, WeatherType.Waterspout => .9f,
                WeatherType.DustDevil or WeatherType.FireWhirl => .1f,
                WeatherType.ElectromagneticStorm => .24f,
                _ => storm ? 1f : calm,
            };
            var sea = new SeaWaves();
            sea.Update(5f, world.Weather);
            t.EqualFloat(expected, sea.Strength, $"{type} 不受随机降水强度干扰的浪势");
        }
        world.SetWeather(WeatherType.Storm);
        world.Update(.5f);
        world.SetWeather(WeatherType.Smog);
        world.Update(.5f);
        t.Equal(FogState.Explored, world.Fog.StateAt(10, 4), "天气收缩视野保留探索记录");
        t.Check(world.Fog.IsVisible(8, 4), "连续恶劣天气不叠加扣减");
        world.SetWeather(WeatherType.Clear);
        world.Update(2f);
        t.Check(world.Fog.IsVisible(10, 4), "天气消失后恢复原有视野");
    }

    /// <summary>
    /// 酸雨缓慢腐蚀步兵与建筑、放过载具；冰雹只砸飞行中的直升机，停在地面的不受影响。
    /// </summary>
    private static void WeatherDamagesUnits(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        var infantry = world.Spawn("gi", Scenario.PlayerOwner, 6.5f, 6.5f, 2.4f);
        var vehicle = world.Spawn("mtnk", Scenario.PlayerOwner, 9.5f, 9.5f, 2.4f);
        var heli = world.Spawn("shad", Scenario.PlayerOwner, 12.5f, 12.5f, 2.4f);

        var definition = BuildingCatalog.Get(BuildingCatalog.PowerPlant);
        var structure = world.PlaceStructure(BuildingCatalog.PowerPlant, Scenario.PlayerOwner,
            20, 20, definition.Width, definition.Height, 0, true)
            ?? throw new InvalidOperationException("无法放置电厂");

        world.SetWeather(WeatherType.AcidRain, 1f);
        world.Weather.SnapToTarget();
        for (var i = 0; i < 60; i++)
            world.Update(1f / 60f);

        t.Check(infantry.Hp < infantry.MaxHp, "酸雨会腐蚀步兵");
        t.Check(MathF.Abs(vehicle.Hp - vehicle.MaxHp) < 0.01f, "酸雨不伤载具");
        t.Check(structure.Hp < structure.MaxHp, "酸雨会腐蚀建筑");

        world.SetWeather(WeatherType.Hail, 1f);
        world.Weather.SnapToTarget();
        var heliHp = heli.Hp;
        var infantryHp = infantry.Hp;
        var vehicleHp = vehicle.Hp;
        for (var i = 0; i < 60; i++)
            world.Update(1f / 60f);

        t.Check(infantry.Hp < infantryHp, "冰雹会砸伤步兵");
        t.Check(MathF.Abs(vehicle.Hp - vehicleHp) < 0.01f, "冰雹不伤载具");

        // 夜鹰是直升机，出厂就在空中悬停；真飞着才吃冰雹，停在地面的则被遮挡
        if (heli.IsAirborne)
            t.Check(heli.Hp < heliHp, "飞行中的直升机被冰雹砸伤");
        else
            t.Check(MathF.Abs(heli.Hp - heliHp) < 0.01f, "停在地面的直升机不受冰雹影响");
    }
}
#endif
