#if NEX_BETA
using System;
using System.Numerics;
using Nex.Engine;
using Nex.Engine.Formats;
using Nex.Core;

namespace Nex.Tests;

/// <summary>海面波浪：天气联动、浪势过渡、潮汐范围与浪面幅度。</summary>
internal static class SeaWaveTests
{
    private static void CheckStormDepth(TestRunner t)
    {
        var world = new GameWorld(56,56);
        world.FillTerrain(1,1,54,54,TerrainType.Water);
        var water = new WaterDepthMap(world);
        var sea = new SeaWaves();
        var shape = new HullProfile(.85f,.32f,1f);
        var pos = new Vector2(27.5f,28.5f);
        float Gain(float x, float y)
        {
            int i=(int)x, j=(int)y;
            return sea.StormGain(water,i,j,x-i,y-j,water.DepthAt(x,y));
        }
        foreach (var weather in Enum.GetValues<WeatherType>())
        {
            sea.SnapToTarget(weather,1);
            if (weather is not (WeatherType.Storm or WeatherType.Blizzard or WeatherType.Sandstorm))
            {
                t.Check(Gain(27,28)==1f, weather+" 不额外放大深海浪");
                continue;
            }
            t.Check(Gain(27,28)==1.6f && Gain(0,28)==1f, weather+" 普通地图远洋增幅与陆地边界");
            bool shallow=false, mid=false, continuous=true;
            for (int i=1;i<27;i++)
            {
                if (water.KindAt(i,28)==WaterKind.Shallow)
                {
                    shallow=true;
                    continuous &= Gain(i+.5f,28.5f)==1;
                }
                mid |= Gain(i+.5f,28.5f)==1.3f;
                continuous &= MathF.Abs(Gain(i+.9999f,28.5f)-Gain(i+1,28.5f))<1e-5f;
            }
            t.Check(shallow && mid && continuous, weather+" 普通地图浅海保留原浪，中海增幅，跨格连续");
            bool exact=true, mixed=false;
            for (int x=1;x<=28;x++)
            {
                var tile=water[x,28];
                float? fixedGain=sea.UniformStormGain(water,x,28,tile);
                if (!fixedGain.HasValue) { mixed=true; continue; }
                for (int n=4;n<=16;n*=2)
                for (int j=0;j<=n;j++)
                for (int i=0;i<=n;i++)
                {
                    float u=i/(float)n,v=j/(float)n;
                    exact &= fixedGain.Value==sea.StormGain(water,x,28,u,v,tile.Depth(u,v));
                }
            }
            var deepTile=water[27,28];
            t.Check(exact && mixed && sea.UniformStormGain(water,27,28,deepTile)==1.6f &&
                sea.UniformStormGain(water,27,28,deepTile with { Left=0 })==null &&
                sea.UniformStormGain(water,-1,28,deepTile)==1,weather+" 整格增幅与三档网格一致，干角和混合海区回退");
            float sounding=0;
            sea.StormSounding=(_,_,_,_,_)=>sounding;
            t.Check(sea.UniformStormGain(water,27,28,deepTile)==null,weather+" 自定义测深仍逐点调用");
            float last=1;
            for(int i=0;i<=1000;i++)
            {
                sounding=i*.001f;
                float gain=Gain(27,28);
                continuous &= gain>=last && gain-last<.007f && (i>104 || gain==1);
                last=gain;
            }
            t.Check(continuous && last==1.6f, weather+" 综合试验场从浅海到深海连续增强");
            var response = new[]{new HullResponse(),new HullResponse(),new HullResponse()};
            var heave = new double[3];
            var roll = new double[3];
            var pitch = new double[3];
            bool baseline=true;
            for(int frame=0;frame<180;frame++)
            {
                sea.Update(1f/30,weather,1);
                sea.UpdateWind(1f/30,3,1);
                var original=sea.SampleHull(pos,.42f,shape);
                for(int band=0;band<3;band++)
                {
                    sounding=band==0?.08f:band==1?.21f:.9f;
                    var hull=sea.SampleHull(pos,.42f,shape,water);
                    if(band==0) baseline &= original==hull;
                    var m=response[band].Step(hull,shape,1f/30,1,0,0,false,0);
                    heave[band]+=m.Heave*m.Heave;
                    roll[band]+=m.Roll*m.Roll;
                    pitch[band]+=m.Pitch*m.Pitch;
                }
            }
            static bool Increasing(double[] m) => m[2]>m[1] && m[1]>m[0] && m[0]>0;
            t.Check(baseline && Increasing(heave) && Increasing(roll) && Increasing(pitch),
                weather+" 逐帧保留浅海姿态，中海与深海升沉、横摇、纵摇增强");
            double middle=Math.Sqrt(heave[1]/heave[0]), deep=Math.Sqrt(heave[2]/heave[0]);
            t.Check(Math.Abs(middle-1.3)<.0001 && Math.Abs(deep-1.6)<.0001, weather+" 舰体升沉与浪幅比例一致");
            Console.WriteLine($"{weather} 舰船升沉均方根倍数  1.00 / {middle:F3} / {deep:F3}");
            sea.StormSounding=null;
            sea.SnapToTarget(weather,0);
            t.Check(Gain(27,28)==1,weather+" 强度为零时恢复原浪");
        }
        sea.SnapToTarget(WeatherType.Clear,0);
        sea.Update(1,WeatherType.Storm,1);
        t.Check(Gain(27,28)==1.3f,"风暴开始时增幅逐渐建立");
        sea.Update(1,WeatherType.Blizzard,1);
        sea.Update(.5f,WeatherType.Sandstorm,1);
        t.Check(Gain(27,28)==1.6f,"风暴类型切换保持深海增幅");
        sea.Update(1,WeatherType.Rainstorm,1);
        t.Check(Gain(27,28)==1.3f,"风暴结束时增幅逐渐消退");
        sea.Update(1,WeatherType.Rainstorm,1);
        t.Check(Gain(27,28)==1,"暴雨恢复原浪");
        t.Check(MathF.Abs(SeaWaves.CombineHeight(.5f,.2f,1.6f)-1f)<1e-6f &&
            SeaWaves.CombineHeight(1,0,1.6f)==1.6f && SeaWaves.CombineHeight(-1,0,1.6f)==-1.6f,
            "深海不放大船尾扰动，浪峰和浪谷保留对称增幅");
    }

    private static void CheckSubmarineMotion(TestRunner t)
    {
        var world = new GameWorld(48, 48);
        world.FillTerrain(1, 1, 46, 46, TerrainType.Water);
        var map = new WaterDepthMap(world);
        float near = SubmarineMotion.DepthFactor(map, new(1.5f, 24));
        float far = SubmarineMotion.DepthFactor(map, new(24, 24));
        t.Check(near < far && near >= 0 && far <= 1, "近岸与深海的潜深采样");
        var wave = new ShipMotion(.2f, .03f, .04f, .01f, .05f, 1, 0);
        var surface = SubmarineMotion.Apply(wave, 0, far, false);
        var deep = SubmarineMotion.Apply(wave, 1, far, true);
        t.Check(surface == SubmarineMotion.Apply(wave, 0, near, true) &&
            MathF.Abs(surface.Heave - .13f) < .001f && surface.Roll == wave.Roll, "半潜吃水随波且不随海床变化");
        t.Check(deep.Heave < SubmarineMotion.Apply(wave, 1, near, true).Heave &&
            deep.Roll < wave.Roll * .1f && deep == SubmarineMotion.Apply(wave, 1, far, false), "深潜压低艇身并衰减摇摆");
        var up = SubmarineMotion.Apply(wave, .5f, far, false);
        var down = SubmarineMotion.Apply(wave, .5f, far, true);
        t.Check(up.Pitch > 0 && down.Pitch < 0 && up.Heave == down.Heave, "反向改变纵倾但不跳深度");
        t.Check(SubmarineMotion.CrossedSurface(-.41f, -.4f, false) && !SubmarineMotion.CrossedSurface(-.4f, -.38f, false)
            && SubmarineMotion.CrossedSurface(-.21f, -.22f, true) && !SubmarineMotion.CrossedSurface(-.22f, -.25f, true),
            "入水与破水各触发一次波峰");
    }

    private static void CheckWaterGrid(TestRunner t)
    {
        // 用 GPU 的字节偏移读回两层数据，避免调整字段顺序后泡沫误用海水颜色。
        var vertex = new WaterVertex(1, 2, 3, 4, 5, 0xabcdef12u, 6, 7, 0x80302010u);
        var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(new[] { vertex }.AsSpan());
        t.Check(bytes.Length == 36 && BitConverter.ToSingle(bytes[8..]) == 3 &&
            BitConverter.ToSingle(bytes[12..]) == 4 && BitConverter.ToSingle(bytes[16..]) == 5 &&
            BitConverter.ToUInt32(bytes[20..]) == vertex.Color, "海面顶点步长、深度、纹理坐标和颜色");
        t.Check(BitConverter.ToSingle(bytes[24..]) == 6 && BitConverter.ToSingle(bytes[28..]) == 7 &&
            BitConverter.ToUInt32(bytes[32..]) == vertex.FoamColor, "白沫复用位置，保留独立的纹理坐标和颜色");
        // ProjectOcean 用字节地址访问混合批次，字段重排也会改变着色器读取的含义。
        static ReadOnlySpan<byte> Layout<T>(T value) where T : unmanaged =>
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(new[] { value }.AsSpan());
        var tileData = Layout(new OceanTile(new(3,4,5,6), new(7,8,9,10), new(-1,11,12,13), new(14,15)));
        t.Check(tileData.Length == 56 && BitConverter.ToSingle(tileData[16..]) == 7 &&
            BitConverter.ToSingle(tileData[32..]) == -1 && BitConverter.ToSingle(tileData[48..]) == 14,
            "综合试验场水格的深度、图层索引与海床坐标偏移");
        var carrier = Layout(new OceanCarrier(1,2,3,0x12345678u,5,6,7,8));
        t.Check(carrier.Length == 32 && BitConverter.ToUInt32(carrier[12..]) == 0x12345678u &&
            BitConverter.ToSingle(carrier[20..]) == 6 && BitConverter.ToSingle(carrier[28..]) == 8,
            "综合试验场周期波场颜色、白沫与海床纹理偏移");
        var local = Layout(new LocalWater(vertex,new(11,12,13,14),new(15,16,17,18)));
        t.Check(local.Length == 68 && local[..36].SequenceEqual(bytes) &&
            BitConverter.ToSingle(local[36..]) == 11 && BitConverter.ToSingle(local[52..]) == 15,
            "特效水格保持原水面顶点和两个海床层的布局");
        foreach (int n in new[]{4,8,16})
        {
            int count=WaterGrid.Get(n).VerticesPerTile;
            var surface=new WaterVertex[count];
            var ground=new Vector4[count];
            var layer=new Vector4[count];
            surface[count-1]=vertex;
            ground[count-1]=new(7,8,9,10);
            layer[0]=new(11,12,13,14);
            foreach(int mask in new[]{0,1,2,3})
            {
                bool a=(mask&1)!=0,b=(mask&2)!=0;
                var buffer=new byte[LocalWater.Size(count,a,b)];
                LocalWater.Pack(buffer,surface,a?ground:default,b?layer:default);
                t.Check(buffer.Length==(36+(a?16:0)+(b?16:0))*count &&
                    buffer.AsSpan((count-1)*36,36).SequenceEqual(bytes) &&
                    (!a || BitConverter.ToSingle(buffer,count*52-16)==7) &&
                    (!b || BitConverter.ToSingle(buffer,count*(a?52:36))==11),
                    $"混合水面只上传可见层、着色器偏移不越界 {n} / {mask}");
            }
        }
        var view = Layout(new OceanView(default,default,default,new(1,2,3,4),new(5,6,7,8)));
        t.Check(view.Length == 80 && BitConverter.ToSingle(view[56..]) == 3 &&
            BitConverter.ToSingle(view[64..]) == 5 && SeaWaves.RenderSine.Length == 65536 &&
            SeaWaves.Steps == 16 && SeaWaves.Grid == 256 && SeaWaves.HeightScale == .49f,
            "投影常量、世界网格比例与 GPU 正弦表周期一致");
        foreach (int n in new[] { 4, 8, 16 })
        {
            var grid = WaterGrid.Get(n);
            int capacity = Nex.App.OceanMesh.ProjectionCapacity(n);
            var near = WaterGrid.Get(SeaWaves.Steps);
            int batches = n == 4 ? 8 : n == 8 ? 3 : 1;
            t.Check(capacity == batches * WaterGrid.BatchSize &&
                capacity * grid.VerticesPerTile <= WaterGrid.BatchSize * near.VerticesPerTile &&
                capacity * grid.IndicesPerTile <= WaterGrid.BatchSize * near.IndicesPerTile,
                $"海面 {n} 档跨批投影保留完整提交批次，顶点和 CPU 白沫索引不越界");
            var faces = grid.Faces;
            t.Check(ReferenceEquals(grid, WaterGrid.Get(n)) && faces.Length == WaterGrid.BatchSize * n * n * 6,
                $"海面 {n} 档索引缓存及三角形数量");
            bool ok = true;
            for (int p = 0; p < faces.Length; p += 6)
            {
                int square = p / 6, tile = square / (n * n);
                int corner = tile * (n + 1) * (n + 1) + (square / n % n) * (n + 1) + square % n;
                ok &= faces[p] == corner && faces[p + 1] == corner + 1 && faces[p + 2] == corner + n + 1
                    && faces[p + 3] == corner + 1 && faces[p + 4] == corner + n + 2 && faces[p + 5] == corner + n + 1;
            }
            t.Check(ok && faces[^2] == WaterGrid.BatchSize * grid.VerticesPerTile - 1,
                $"海面 {n} 档每格绕序与跨 16 位的索引边界");
        }
    }

    private static void WindClips(TestRunner t)
    {
        var weather = new WeatherState { WindDirection = 6 };
        weather.Set(WeatherType.Wind, .85f);
        weather.SnapToTarget();
        var sea = new SeaWaves();
        sea.Update(5f, weather);
        var start = sea.MovingSurface.ToArray();
        sea.Update(0f, weather);
        t.Check(sea.MovingSurface.SequenceEqual(start), "暂停后风浪保持逐点一致");
        var baseline = new SeaWaves();
        baseline.Update(5f, WeatherType.Wind, .85f);
        var original = baseline.MovingSurface;
        float activity = sea.WindActivity;
        float carrier = 1f - .58f * activity * activity * (3f - 2f * activity);
        float halfPeriod = 0;
        for (int y = 0; y < SeaWaves.Grid / 2; y++)
        for (int x = 0; x < SeaWaves.Grid; x++)
        {
            int p = SeaWaves.Index(x, y);
            int q = SeaWaves.Index(x + SeaWaves.Grid / 2, y + SeaWaves.Grid / 2);
            halfPeriod += MathF.Abs(start[p] - start[q] - carrier * (original[p] - original[q]));
        }
        t.Check(halfPeriod * 2 / start.Length > .05f, "斜向风浪在半个周期外没有重复同一片浪头");
        Span<float> mix = stackalloc float[5];
        int leaders = 0;
        bool steady = true;
        for (int i = 0; i < 90; i++)
        {
            SeaWaves.WindMix(i, sea.Strength, mix);
            float power = 0;
            int index = 0;
            for (int j = 0; j < mix.Length; j++)
            {
                power += mix[j] * mix[j];
                if (mix[j] > mix[index]) index = j;
            }
            leaders |= 1 << index;
            steady &= Math.Abs(power - 1f) < .0001f;
        }
        t.Check(steady && BitOperations.PopCount((uint)leaders) >= 3,
            "恒定风向和风力下至少三种主浪轮换，混合功率稳定");
        sea.Update(7f, weather);
        float delta = 0;
        var next = sea.MovingSurface;
        for (int i = 0; i < start.Length; i++) delta += MathF.Abs(next[i] - start[i]);
        t.Check(delta / next.Length > .06f, "持续刮风时浪形有明显变化");
        t.EqualFloat(sea.LayerAt(112, 48, next[SeaWaves.Index(112, 48)]).Height,
            sea.HeightAt(7, 3), "风浪渲染与舰船采样同一浪面");
        weather.Set(WeatherType.Clear, 0f);
        sea.Update(18f, weather);
        baseline.Update(7f, WeatherType.Wind, .85f);
        baseline.Update(18f, WeatherType.Clear, 0);
        t.Check(sea.WindActivity == 0 && sea.MovingSurface.SequenceEqual(baseline.MovingSurface),
            "风停后完整恢复原海面");
    }

    private static void TidalShore(TestRunner t)
    {
        SeaWaves At(float time, WeatherType weather = WeatherType.Clear)
        {
            var waves = new SeaWaves();
            waves.Update(time, weather, 1);
            return waves;
        }
        var high = At(23);
        var low = At(77);
        var ebb = At(51);
        var flood = At(102);
        t.Check(high.Tide > .8f && low.Tide < -.65f &&
            ebb.TideRate < -.03f && flood.TideRate > .03f, "潮位经历满潮、落潮、低潮和涨潮");
        t.EqualFloat(ebb.Tide, At(51, WeatherType.Storm).Tide, "风力变化不重置潮时");
        var covered = high.ShoreAt(0,0,-.19f,1,1,0);
        var dry = low.ShoreAt(0,0,.36f,1,1,0);
        t.Check(covered.Immersion > .9f && dry.Immersion == 0, "涨潮漫过内滩，退潮后外滩露出");
        var narrow = low.ShoreAt(0,0,.36f,1,0,0);
        t.Check(narrow.Immersion > .7f, "窄河保留水道");
        t.Check(high.ShoreAt(0,0,0,0,1,0).Coverage == 0, "固定岸角不会被涨潮覆盖");
        var trace = ebb.ShoreAt(0,0,0,1,1,0);
        t.Check(trace.Wetness > .8f && low.ShoreAt(0,0,0,1,1,0).Wetness < .1f,
            "落潮后的湿痕逐渐变干");
        ebb.Update(0, WeatherType.Storm, 1);
        t.Check(ebb.ShoreAt(0,0,0,1,1,0) == trace, "暂停时水线和湿痕保持原位");
        var live = new SeaWaves();
        var previous = live.ShoreAt(2,3,0,1,1,0);
        float maxJump = 0;
        int cycles = 0;
        for (int i=0; i<2400; i++)
        {
            live.Update(.05f, WeatherType.Clear, 1);
            var next = live.ShoreAt(2,3,0,1,1,0);
            if (previous.Pulse < 0 && next.Pulse >= 0) cycles++;
            maxJump = MathF.Max(maxJump, MathF.Abs(next.Reach - previous.Reach));
            previous = next;
        }
        t.Check(cycles is 21 or 22, "两分钟内拍岸浪往返约21次，独立于大潮周期");
        t.Check(maxJump < .012f, "连续两个潮向转换时水线平滑");
    }

    private static void WindSwell(TestRunner t)
    {
        var east = new SeaWaves();
        var west = new SeaWaves();
        for (int i = 0; i < 80; i++)
        {
            east.Update(.05f, WeatherType.Storm, 1);
            west.Update(.05f, WeatherType.Storm, 1);
            east.UpdateWind(.05f, 2, 1);
            west.UpdateWind(.05f, 6, 1);
        }
        var h = east.HeightAt(1, 2);
        t.Check(MathF.Abs(west.HeightAt(1, 2) - h) > .01f, "相反的风向推动不同的涌浪");
        t.Check(MathF.Abs(east.HeightAt(15.9999f, -14) - east.HeightAt(16.0001f, -14)) < .001f,
            "风浪跨16格边界连续且不强制平铺");
        east.UpdateWind(0, 6, 1);
        t.EqualFloat(h, east.HeightAt(1, 2), "暂停时换向不会瞬移");
        east.UpdateWind(.01f, 6, 1);
        t.Check(MathF.Abs(east.HeightAt(1, 2) - h) < .005f, "反向风浪逐渐建立");
    }

    private static void Motion(TestRunner t)
    {
        var rot = VehiclePose.Rotation(2.5f, .6f, -1.1f);
        var p = new Vector3(1, 2, 3);
        var q = new Vector3(-2, 0, .5f);
        t.EqualFloat(Vector3.Distance(p, q), Vector3.Distance(Vector3.Transform(p, rot),
            Vector3.Transform(q, rot)), "转弯、压坡和抬头同时发生时机身不变形");
        t.EqualFloat(1, VehiclePose.DeckBlend(0, .5f), "着舰后跟随母舰");
        t.EqualFloat(.5f, VehiclePose.DeckBlend(.625f, 1), "离舰平滑混合");
        t.EqualFloat(0, VehiclePose.DeckBlend(1.3f, 0), "升空不再跟随母舰");
        t.EqualFloat(0, VehiclePose.DeckBlend(0, 3), "远距离低空不吸附到甲板");
        var small = HullProfile.FromDimensions(1, .6f, 2);
        var large = HullProfile.FromDimensions(6, 2, 18);
        t.Check(small.Mass < large.Mass && small.Length < large.Length && small.Beam < large.Beam,
            "大舰的取样范围和惯量更大");
        var sea = new SeaWaves();
        sea.SnapToTarget(WeatherType.Storm, 1);
        var a = sea.SampleHull(new Vector2(17, 15), 0, large);
        var b = sea.SampleHull(new Vector2(17, 15), MathF.PI, large);
        t.Check(MathF.Abs(a.Pitch + b.Pitch) < .001f && MathF.Abs(a.Roll + b.Roll) < .001f
            && MathF.Abs(a.Pitch) + MathF.Abs(a.Roll) > .001f, "舰艏掉头时同一浪面在局部坐标中的倾角反向");
        var flat = new ShipMotion(0, 0, 0, 0, 0, 1, 0);
        ShipMotion Impact(HullProfile shape, float side) =>
            new HullResponse().Step(flat, shape, .05f, .8f, .2f, side * MathF.PI / 2, false, 0);
        var right = Impact(small, 1);
        t.Check(right.Roll * Impact(small, -1).Roll < 0, "左右舷中弹横摇方向相反");
        t.Check(MathF.Abs(right.Roll) > MathF.Abs(Impact(large, 1).Roll), "大舰受到同样冲击时角响应更小");
        var hull = new HullResponse();
        hull.Step(flat, large, .03f, .2f, .8f, 1.57f, false, 0);
        for (int i = 0; i < 150; i++) hull.Step(flat, large, .02f, .2f, 0, 0, false, 0);
        t.Check(hull.Current.Roll < -.08f && hull.Flooding == 0, "带伤侧倾但不下沉");
        for (int i = 0; i < 150; i++) hull.Step(flat, large, .02f, 1, 0, 0, false, 0);
        t.Check(MathF.Abs(hull.Current.Roll) < .001f, "修复后逐步回正");
        var dinghy=new HullResponse();
        for(int i=0;i<250;i++)
        {
            hull.Step(flat,large,.02f,0,0,0,true,0);
            dinghy.Step(flat,small,.02f,0,0,0,true,0);
        }
        t.Check(dinghy.Flooding==1 && hull.Flooding is >0 and <1,"小艇沉完时大型舰船仍在下沉");
        var timing=new ShipSinking();
        t.Check(timing.Duration(HullProfile.FromDimensions(3,1,5))>timing.Duration(HullProfile.FromDimensions(3,1,2))
            && timing.Duration(HullProfile.FromDimensions(3,1,5))<timing.Duration(HullProfile.FromDimensions(5,1,5)),
            "同水线面积时重量越大沉没越慢，同重量时水线越大沉没越慢");
        var tuning=timing.Read(UnitRules.ParseSections("[ShipSinking]\nMinSeconds=1\nMaxSeconds=3\n"));
        t.Check(tuning.Duration(large)==3 && timing.Duration(large)>3,"INI 调整沉没时长上限生效");
        t.Check(tuning.Read(UnitRules.ParseSections("[ShipSinking]\nMinSeconds=8")).Duration(large)==8,
            "仅覆盖沉没下限时，时长上限同步保持有效");
        for (int i=0;i<500 && hull.Flooding<1;i++) hull.Step(flat,large,.02f,0,0,0,true,0);
        t.Check(hull.Flooding == 1 && hull.Current.Heave < -3 && hull.Current.Roll < -1,
            "沉没动画保留受击方位并在有限时间内完成");
        float bottom=timing.BedDepth(5);
        hull.RestOnBed(bottom,-.4f);
        t.Check(MathF.Abs(hull.Current.Heave-.4f+bottom)<.001f &&
            hull.Current.Surge==0 && hull.Current.Sway==0 && hull.Current.Pitch==0,
            "触底时以当前模型最低点支承，停止随浪漂移和纵倾");
        t.Check(timing.BedDepth(2)<bottom && bottom<timing.BedDepth(12),"浅中深海依次降低残骸落点");
        var wreck=timing.Read(UnitRules.ParseSections("[ShipSinking]\nWreckLimit=0\nBedDepthScale=.4\nUnderwaterOpacity=0\n"));
        t.Check(wreck.WreckLimit==0 && wreck.UnderwaterOpacity==0 && wreck.BedDepth(5)>bottom,
            "沉船可见度、残骸上限、海床深度均可由规则层覆盖");
        var effects=timing.Read(UnitRules.ParseSections("[ShipSinking]\nBubbles=4\nRipples=0\nSurge=.5\n"));
        t.Check(effects.Bubbles==2 && effects.Ripples==0 && effects.Surge==.5f,"沉船排气、细纹和浪涌可单独调节");
        var basin=new GameWorld(24,24);
        basin.FillTerrain(0,0,24,24,TerrainType.Water);
        var depthMap=new WaterDepthMap(basin);
        var rippleField=new WakeField();
        rippleField.Begin(0,depthMap);
        rippleField.FloodRipple(new(10,10),Vector2.UnitX,.8f,1,0);
        rippleField.Begin(.5f,depthMap);
        var crest=rippleField.At(10.415f,10);
        t.Check(crest.Ripple>0 && crest.Foam>0 && crest.Height==0,"沉船余波脱离船体向外传递，不影响其他舰船浮力");
        rippleField.Begin(2,depthMap);
        t.Check(rippleField.TileCount==0,"停止排水后余纹消散");
    }

    private static void WakeRows(TestRunner t)
    {
        var small = new WakeField();
        var large = new WakeField();
        var shape = new HullProfile(1.1f, .34f, 1.3f);
        foreach (var field in new[] { small, large })
        {
            field.Begin(0);
            for (int i = 0; i < 32; i++)
            {
                var p = new Vector2(i % 5 - 2.3f, i % 11 - 5.1f);
                field.Displace(p, i * .51f, shape, 2, .14f, 0, true);
                field.EmitShortWave(p, Vector2.Normalize(new Vector2(.12f, 1)), 1.65f, .7f, 0);
            }
        }
        // 远处波包只增加调度负载，视野内两组应逐顶点相同。
        for (int i = 0; i < 300; i++)
            large.EmitShortWave(new Vector2(200, 200), Vector2.UnitY, 1, 1, 0);
        for (int frame = 1; frame <= 6; frame++)
        {
            var view = new WakeField.View(Vector2.Zero, 40, 40, frame % 2 == 0);
            small.Begin(frame * .17f, null, view);
            large.Begin(frame * .17f, null, view);
            int seen = 0;
            bool same = small.TileCount > 0 && small.TileCount == large.TileCount;
            for (int y = -16; y <= 16; y++)
            for (int x = -16; x <= 16; x++)
            {
                var a = small.Tile(x, y);
                var b = large.Tile(x, y);
                if (a == null) continue;
                seen++;
                same &= b != null && a.Steps == b.Steps &&
                    System.Runtime.InteropServices.MemoryMarshal.AsBytes(a.Cells.AsSpan()).SequenceEqual(
                        System.Runtime.InteropServices.MemoryMarshal.AsBytes(b.Cells.AsSpan()));
            }
            t.Check(same && seen == small.TileCount, $"尾浪近远景跨分区逐点一致，第 {frame} 帧");
        }
        large.Reset();
        large.Begin(.5f);
        t.Check(large.TileCount == 0, "重置后不保留波包和分区任务");
    }

    public static void Run(TestRunner t)
    {
        WaterTiles(t);
        LittoralTests.Run(t);
        Motion(t);
        CheckWaterGrid(t);
        CheckSubmarineMotion(t);
        CheckStormDepth(t);
        CheckBreakers(t);
        WakeRows(t);
        t.Check(System.Runtime.InteropServices.Marshal.SizeOf<WaterOverlayVertex>() == 24 &&
            BitConverter.ToUInt32(System.Runtime.InteropServices.MemoryMarshal.AsBytes(
                new WaterOverlayVertex[] { new(1, 2, 3, 4, 5, 0x12345678) }.AsSpan())[20..]) == 0x12345678,
            "海床、岸冰顶点与精灵管线布局相同");
        foreach (int steps in new[] { 4, 8 })
        {
            var patch = new WakeField.Patch { Steps = steps };
            for (int i = 0; i < patch.Cells.Length; i++)
                patch.Cells[i] = new() { Height = .1f*i, Foam = .21f*i, Ripple = -.033f*i,
                    Bubbles = .13f*i, Bow = new Vector3(i, i*.012f, -i) };
            foreach (int n in new[] { 4, 8, 16 })
            {
                bool matches = true;
                for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n; i++)
                {
                    var old = patch.Sample(i/(float)n,j/(float)n);
                    var current = patch.SampleGrid(i,j,n);
                    matches &= old.Height == current.Height && old.Foam == current.Foam &&
                        old.Ripple == current.Ripple && old.Bubbles == current.Bubbles && old.Bow == current.Bow;
                }
                t.Check(matches, $"尾浪 {steps} 到海面 {n} 网格的整点、边界与插值一致");
            }
        }
        WindSwell(t);
        TidalShore(t);
        WindClips(t);
        SwellTests.Run(t);
        // 晴天：海面只有很轻的余涌，不是一块死板的玻璃
        var sea = new SeaWaves();
        sea.Update(1f / 60f, WeatherType.Clear, 0f);
        t.Check(sea.Strength > 0.05f && sea.Strength < 0.25f, "晴天海面只有很轻的余涌");

        // 雨越大浪越大，暴风雨封顶
        t.Check(SeaWaves.TargetStrength(WeatherType.Rain, 1f) > SeaWaves.TargetStrength(WeatherType.LightRain, 1f),
            "中雨浪比小雨大");
        t.Check(SeaWaves.TargetStrength(WeatherType.HeavyRain, 1f) > SeaWaves.TargetStrength(WeatherType.Rain, 1f),
            "大雨浪比中雨大");
        t.Check(SeaWaves.TargetStrength(WeatherType.Rainstorm, 1f) > SeaWaves.TargetStrength(WeatherType.HeavyRain, 1f),
            "暴雨浪比大雨大");
        t.Check(SeaWaves.TargetStrength(WeatherType.Storm, 1f) > SeaWaves.TargetStrength(WeatherType.Rainstorm, 1f),
            "暴风雨浪最大");
        t.EqualFloat(1f, SeaWaves.TargetStrength(WeatherType.Storm, 1f), "暴风雨满强度时浪势封顶");

        // 天气硬切时浪势平滑爬升，不会在一帧之内翻脸
        for (var i = 0; i < 30; i++)
            sea.Update(1f / 60f, WeatherType.Storm, 1f);
        t.Check(sea.Strength > 0.1f && sea.Strength < 1f, "半秒内浪势只涨一部分");
        for (var i = 0; i < 600; i++)
            sea.Update(1f / 60f, WeatherType.Storm, 1f);
        t.EqualFloat(1f, sea.Strength, "浪势最终到达暴风雨满值");

        // 浪面高度有界；暴风雨的浪明显比晴天大；潮汐始终落在 -1~1 且会起落
        var storm = new SeaWaves();
        storm.SnapToTarget(WeatherType.Storm, 1f);
        var calm = new SeaWaves();
        calm.SnapToTarget(WeatherType.Clear, 0f);

        var stormMax = 0f;
        var calmMax = 0f;
        var bounded = true;
        var crestValid = true;
        var tideMin = 1f;
        var tideMax = -1f;

        for (var step = 0; step < 900; step++)
        {
            storm.Update(0.1f, WeatherType.Storm, 1f);
            calm.Update(0.1f, WeatherType.Clear, 0f);

            for (var y = 0f; y < 24f; y += 1.7f)
            {
                for (var x = 0f; x < 24f; x += 1.7f)
                {
                    var stormHeight = MathF.Abs(storm.HeightAt(x, y));
                    stormMax = MathF.Max(stormMax, stormHeight);
                    calmMax = MathF.Max(calmMax, MathF.Abs(calm.HeightAt(x, y)));

                    if (stormHeight > 1f)
                        bounded = false;

                    var crest = storm.CrestAt(x, y);
                    if (crest < 0f || crest > 1f)
                        crestValid = false;
                }
            }

            tideMin = MathF.Min(tideMin, storm.Tide);
            tideMax = MathF.Max(tideMax, storm.Tide);
        }

        t.Check(bounded, "浪面高度不超过 1");
        t.Check(stormMax > calmMax * 2f, "暴风雨的浪明显大于晴天");
        t.Check(crestValid, "浪脊强度始终落在 0~1");
        t.Check(tideMin < -0.5f && tideMax > 0.5f, "潮汐在低潮与满潮之间来回起落");
        ModelLoop(t);
        RainTransitions(t);
        ShipMotion(t);
    }

    private static void WaterTiles(TestRunner t)
    {
        var world = new GameWorld(24, 16);
        world.FillTerrain(1, 1, 22, 14, TerrainType.Water);
        world.FillTerrain(6, 7, 1, 1, TerrainType.Rock);
        var map = new WaterDepthMap(world);
        t.Equal(WaterKind.None, map[6, 7].Kind, "岛礁不生成水块");
        t.Equal(WaterKind.Shallow, map[7, 7].Kind, "岛边是浅滩");
        t.Equal(WaterKind.Coastal, map[15, 8].Kind, "五格滩头和浅海以外为近海");
        t.EqualFloat(0f, map[7, 8].Top, "斜接岛角的水面位移归零");
        t.EqualFloat(0f, map[7, 7].Depth(0f, 0.5f), "沿岸共边回到静水位");
        var continuous = true;
        for (var y = 1; y < 14; y++)
        for (var x = 1; x < 22; x++)
        for (var i = 0; i <= SeaWaves.Steps; i++)
        {
            var f = i / (float)SeaWaves.Steps;
            continuous &= map[x, y].Depth(1f, f) == map[x + 1, y].Depth(0f, f)
                && map[x, y].Depth(f, 1f) == map[x, y + 1].Depth(f, 0f);
        }
        t.Check(continuous, "深浅交界与岛角在三档网格密度下均无水深断层");
        foreach (var x in new[] { 7, 15 })
        {
            t.Check(world.IsPassable(x, 7, false, false, true)
                && !world.IsPassable(x, 7, false, false)
                && world.CanPlace(x, 7, 1, 1, needsWater: true), "深浅水保留海军通行与建造规则 " + x);
        }
        var cells = new bool[world.Width * world.Height];
        for (var y = 1; y < 15; y++)
        for (var x = 1; x < 23; x++)
            cells[y * world.Width + x] = true;
        var open = new WaterDepthMap(world, cells);
        t.Equal(WaterKind.Ocean, open[22, 1].Kind, "地图外的空格不产生假岸线");
        world.FillTerrain(0, 0, 24, 16, TerrainType.Clear);
        world.FillTerrain(1, 4, 22, 1, TerrainType.Water);
        var channel = new WaterDepthMap(world);
        t.Equal(WaterKind.Shallow, channel[5, 4].Kind, "单格水道保持浅水");
        t.EqualFloat(0.5f, channel[5, 4].Depth(0.5f, 0.5f), "狭窄水道中间有水深");
        t.EqualFloat(0.5f, channel[5, 4].Depth(1f, 0.5f), "单格水道中线贯通");
        t.EqualFloat(0f, channel[5, 4].Depth(0.5f, 0f), "单格水道侧岸不抬升");
    }

    private static void ModelLoop(TestRunner t)
    {
        var sea = new SeaWaves();
        sea.SnapToTarget(WeatherType.Storm, 1f);
        var period = SeaWaves.Grid / SeaWaves.Steps;
        var start = sea.CarrierHeightAt(-0.125f, 3.75f) / sea.Amplitude;
        t.EqualFloat(start, sea.CarrierHeightAt(period - 0.125f, 3.75f - period) / sea.Amplitude,
            "海面跨负坐标和相邻网格周期连续");
        var sample = sea.Surface[SeaWaves.Index(41, -13)];
        t.EqualFloat(sample, sea.CarrierHeightAt(41f / SeaWaves.Steps, -13f / SeaWaves.Steps),
            "基础网格顶点与基础采样一致");
        sea.Update(SeaWaves.Frames / (SeaWaves.Fps * 1.14f), WeatherType.Storm, 1f);
        t.EqualFloat(start, sea.CarrierHeightAt(-0.125f, 3.75f) / sea.Amplitude, "模型播放一圈后回到首帧");
        var previous = sea.HeightAt(3.3f, 6.7f);
        sea.Update(0f, WeatherType.Clear, 0f);
        t.EqualFloat(previous, sea.HeightAt(3.3f, 6.7f), "暂停时切换天气不会改变浪面");
    }

    private static void RainTransitions(TestRunner t)
    {
        var sea = new SeaWaves();
        var weather = new WeatherState();
        sea.Update(3600f, WeatherType.Clear, 0f);
        var continuous = true;
        var previous = sea.HeightAt(51.5f, 24.5f);
        foreach (var (type, intensity) in new[] {
            (WeatherType.LightRain, 0.6f), (WeatherType.Rain, 0.8f),
            (WeatherType.HeavyRain, 0.9f), (WeatherType.Rainstorm, 1f),
            (WeatherType.Storm, 1f), (WeatherType.Clear, 0f) })
        {
            weather.Set(type, intensity);
            var rising = type != WeatherType.Clear;
            var start = sea.Strength;
            for (var frame = 0; frame < 200; frame++)
            {
                var last = sea.Strength;
                weather.Update(1f / 60f);
                sea.Update(1f / 60f, weather.Type, weather.TargetIntensity);
                var height = sea.HeightAt(51.5f, 24.5f);
                continuous &= MathF.Abs(height - previous) < 0.06f
                    && (rising ? sea.Strength >= last : sea.Strength <= last);
                previous = height;
            }
            t.Check(rising ? sea.Strength > start : sea.Strength < start, $"切换 {type} 时浪势按预期涨落");
            t.EqualFloat(SeaWaves.TargetStrength(type, intensity), sea.Strength, $"{type} 稳定后达到目标浪势");
        }
        t.Check(continuous, "长局切换雨级时浪头连续，升档不倒退");
        t.EqualFloat(sea.Strength, SeaWaves.TargetStrength(WeatherType.Storm, 0f), "降水强度归零回到静浪");
    }

    private static void RigidPose(TestRunner t)
    {
        var rigid = true;
        var deck = true;
        var p = new Vector3(36, 8, 14);
        var q = new Vector3(-23, -5, 2);
        for (var i = 0; i < 360; ++i)
        {
            float angle = i * MathF.Tau / 360;
            var m = new Nex.Core.ShipMotion(0, 0, 0, 0.115f * MathF.Cos(3 * angle),
                0.169f * MathF.Sin(5 * angle), MathF.Cos(angle), MathF.Sin(angle));
            var rot = m.Orientation;
            var a = Vector3.Transform(p, rot);
            var b = Vector3.Transform(q, rot);
            rigid &= MathF.Abs(Vector3.Distance(a, b) - Vector3.Distance(p, q)) < 0.0001f
                && MathF.Abs(Vector3.Dot(Vector3.TransformNormal(Vector3.UnitX, rot),
                    Vector3.TransformNormal(Vector3.UnitZ, rot))) < 0.00001f;
            var aircraft = Matrix4x4.CreateScale(0.6f) * Matrix4x4.CreateTranslation(p) * rot;
            deck &= Vector3.Distance(aircraft.Translation, a) < 1e-5f
                && Vector3.Distance(Vector3.Transform(q, aircraft), Vector3.Transform(p + 0.6f * q, rot)) < 1e-4f;
        }
        t.Check(rigid, "360 个航向下，舰体三维距离与直角保持不变");
        t.Check(deck, "机位与机身各点均在母舰三维坐标系中旋转");
        var pitch = new Nex.Core.ShipMotion(0, 0, 0, .1f, 0, 1, 0).Orientation;
        t.Check(Vector3.Transform(Vector3.UnitX, pitch).Z > 0 && Vector3.Transform(Vector3.UnitZ, pitch).X < 0,
            "抬艏时舰桥顶部沿纵向后移");
        var proj = VoxelSurface.Projection(0, 0, 0, 500);
        var ray = new Vector3(1, 1, 1f / VoxelSurface.Vertical);
        var near = Vector3.Transform(ray, proj);
        var tilted = Vector3.Transform(ray, pitch * proj);
        t.Check(MathF.Abs(near.X) + MathF.Abs(near.Y) < 1e-5f && near.Z > 0 &&
            MathF.Abs(tilted.X) + MathF.Abs(tilted.Y) > 0.1f, "同屏不同深度的点在俯仰后分离");
        var hva = new HvaTransform(0,-1,0,2, 1,0,0,5, 0,0,1,9);
        var actual = Vector3.Transform(new Vector3(2,3,4), VoxelSurface.LimbMatrix(hva, VoxelSprite.VoxelsPerCell));
        t.Check(actual == new Vector3(-1,7,13), "HVA 部件绕局部轴旋转后平移");
        // 一个只有一列、上下相邻两个体素的 VXL，验证外表面和透明体素。
        const int body = 802 + 28;
        const int footer = body + 15;
        var file = new byte[footer + 92];
        "Voxel Animation"u8.CopyTo(file);
        file[16] = file[20] = 1;
        file[28] = 15;
        file[footer + 88] = file[footer + 89] = 1;
        file[footer + 90] = 2;
        file[footer + 91] = 4;
        new byte[] { 0, 2, 1, 10, 2, 20, 2 }.CopyTo(file, body + 8);
        var palette = Palette.Load(new byte[768]);
        VoxelSurface Read() => new(VxlFile.Parse(file).Limbs[0], palette, null, 1f);
        var solid = Read();
        t.Equal(10, solid.FaceCount, "相邻体素剔除内部两个面");
        t.EqualFloat(2f, solid.Extents[7].Z - solid.Extents[0].Z, "体素表面保留真实厚度");
        file[body + 12] = 1;
        t.Equal(10, Read().FaceCount, "保留同色不同法线的分界");
        file[body + 13] = 10;
        t.Equal(6, Read().FaceCount, "同色同法线方块合并为六个面");
        file[body + 12] = 0;
        t.Equal(6, Read().FaceCount, "透明体素不会遮住相邻实体");
        UnitArtRules.LoadFromIni("[CARRIER]\nDeckPad0=0.84,0,0.3\nVoxelDeckPad0=1.34,0,0.541\n");
        t.EqualFloat(0.541f, UnitArtRules.DeckPadsFor("carrier")[0].Height, "三维机位优先使用实体甲板高度");
        UnitArtRules.Reset();
    }

    private static void ShipMotion(TestRunner t)
    {
        var world = new GameWorld(32, 32);
        world.FillTerrain(0, 0, 32, 32, TerrainType.Water);
        var carrier = world.Spawn(ProductCatalog.CarrierType, 0, 10.5f, 12.5f, 1f);
        var destroyer = world.Spawn(ProductCatalog.DestroyerType, 0, 16.5f, 19.5f, 2f);
        var plane = world.SpawnParkedAircraft(ProductCatalog.CarrierIntruderType, carrier);
        var second = world.SpawnParkedAircraft(ProductCatalog.CarrierBlackEagleType, carrier);
        Unit? child = null;
        foreach (var unit in world.Units)
            if (unit.IsSpawned && unit.HomeCarrierId == destroyer.Id)
                child = unit;
        t.Check(plane is { IsDockedOnCarrier: true, IsSpawned: false } && plane.HomeCarrierId == carrier.Id
            && second is { IsDockedOnCarrier: true } && plane.ParkedPadIndex != second.ParkedPadIndex,
            "综合试验场的两架舰载机分占两个机位");
        t.Check(child is { IsDockedOnCarrier: true }, "驱逐舰子机使用同一甲板停靠状态");

        var sea = new SeaWaves();
        sea.SnapToTarget(WeatherType.Storm, 1f);
        // 独立遍历整条水线核算浮力中心。中心点在浪谷时，船首和船尾仍可能被浪峰托住。
        float MeanWaterLevel(Unit ship, float halfLength, float halfBeam)
        {
            var sum = 0f;
            var (s, c) = MathF.SinCos(ship.BodyAngle);
            for (var i = -2; i <= 2; i++)
            for (var j = -1; j <= 1; j++)
            {
                var weight = (1 << (2 - Math.Abs(i))) * (j == 0 ? 2 : 1);
                var f = halfLength * i / 2f;
                var r = halfBeam * j;
                sum += weight * sea.HeightAt(ship.X + f * c - r * s, ship.Y + f * s + r * c);
            }
            return sum * SeaWaves.HeightScale / 40f;
        }
        var follows = true;
        var min = new float[5];
        var max = new float[5];
        var stable = true;
        var last = sea.MotionAt(carrier);
        for (var frame = 0; frame < 900; frame++)
        {
            sea.Update(1f / 60f, WeatherType.Storm, 1f);
            var m = sea.MotionAt(carrier);
            follows &= MathF.Abs(m.Heave - MeanWaterLevel(carrier, 1.38f, 0.47f)) < 1e-5f
                && MathF.Abs(sea.MotionAt(destroyer).Heave - MeanWaterLevel(destroyer, 0.85f, 0.32f)) < 1e-5f;
            stable &= MathF.Abs(m.Orientation.GetDeterminant() - 1f) < 1e-5f && MathF.Abs(m.Offset.X - last.Offset.X) < 0.05f
                && MathF.Abs(m.Offset.Y - last.Offset.Y) < 0.05f;
            last = m;
            var axes = new[] { m.Heave, m.Surge, m.Sway, m.Pitch, m.Roll };
            for (var i = 0; i < axes.Length; i++)
            {
                min[i] = MathF.Min(min[i], axes[i]);
                max[i] = MathF.Max(max[i], axes[i]);
            }
        }
        t.Check(follows, "航母和驱逐舰按各自水线的平均浪高升沉");
        var names = new[] { "升沉", "纵荡", "横荡", "俯仰", "横摇" };
        for (var i = 0; i < names.Length; i++)
            t.Check(min[i] < -0.035f && max[i] > 0.035f, $"航母可双向{names[i]}");
        t.Check(stable, "跨海面动画循环时舰体不跳动、甲板不翻转");
        RigidPose(t);
        t.Check(carrier.X == 10.5f && carrier.Y == 12.5f, "浪高不改变舰船逻辑位置");
        plane!.TakeOff();
        t.Check(!plane.IsDockedOnCarrier && sea.HullOffset(plane) == default, "离舰后不再随船起伏");
        destroyer.ConfigureHover(true);
        t.Check(sea.HullOffset(destroyer) == default, "气垫单位不叠加海浪");
        carrier.TakeDamage(carrier.MaxHp * 2f);
        t.Check(sea.HullOffset(carrier) == default, "残骸不叠加海浪");
    }
    private static void CheckBreakers(TestRunner t)
    {
        var sea=new SeaWaves();
        float max=0,retreat=0,outer=-1,inner=-1,wall=0,spray=0,tempest=0;
        var storm=new SeaWaves();
        for(int i=0;i<300;i++)storm.Update(.05f,WeatherType.Storm,1);
        for(int i=0;i<112;i++)
        {
            SeaWaves.Breaker At(float d,float level=1)=>sea.BreakAt(0,0,new(d,0,0,1),1,0,1,level);
            var near=At(.08f);
            spray=Math.Max(spray,near.Spray);
            tempest=Math.Max(tempest,storm.BreakAt(0,0,new(.08f,0,0,1),1,0,1,1).Spray);
            storm.Update(.05f,WeatherType.Storm,1);
            if(outer<0 && At(.63f).Lift>.015f)outer=sea.Time;
            if(inner<0 && near.Lift>.015f)inner=sea.Time;
            max=Math.Max(max,near.Foam);
            retreat=Math.Max(retreat,At(.36f).Return);
            wall=Math.Max(wall,sea.BreakAt(0,0,default,1,1,.60f,1).Lift);
            sea.Update(.05f,WeatherType.Clear,1);
        }
        t.Check(outer>=0 && inner>outer && max>.5f && retreat>.1f,"浪脊先过浅水再撞岸，破碎后向海回流");
        t.Check(wall>.08f && sea.BreakAt(0,0,default,1,1,0,1)==default,"岸墙水侧起浪，干侧不越墙");
        t.Check(spray>.15f && tempest>spray,"浪头撞岸才溅起水花，暴风雨比晴天更强");
        t.Check(storm.BreakAt(0,0,new(2,0,0,1),1,0,1,1)==default &&
            storm.BreakAt(0,0,new(.08f,0,0,0),1,0,1,1)==default,"拍岸浪不扩散到离岸远处和无遮罩的地面");
        t.Check(sea.BreakAt(0,0,new(.1f,0,0,1),1,0,1,0)==default,"关闭拍岸增强不产生位移和泡沫");
    }
}
#endif
