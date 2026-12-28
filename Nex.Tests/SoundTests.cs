#if NEX_BETA
using System;
using System.Linq;
using Nex.Core;
using Nex.Engine.Formats;
using Nex.App;

namespace Nex.Tests;

/// <summary>
/// 音效包解析与解码：audio.idx 的条目布局、IMA ADPCM 的块头与半字节顺序、
/// 未压缩 16 位 PCM 的兜底路径。合成数据，不依赖游戏素材。
/// </summary>
internal static class SoundTests
{
    public static void Run(TestRunner t)
    {
        ParsesIndexEntries(t);
        DecodesImaLowNibbleFirst(t);
        DecodesImaChunkHeader(t);
        DecodesUncompressedPcm(t);
        RejectsEmptyData(t);
        MapsTypeSounds(t);
        ProducesDeathCue(t);
        ChecksBattleSound(t);
        ChecksEngineState(t);
        ChecksNavalAudio(t);
    }

    private static void ChecksNavalAudio(TestRunner t)
    {
        static string? Boom(float height,TerrainType terrain=TerrainType.Water,bool special=false) =>
            NavalAudio.Explosion(new Effect(EffectKind.Explosion,3,3,1.9f,1)
                {Altitude=height,PowerLayer=special},terrain);
        t.Check(Boom(0)==WaterImpact.HeavyBlast && Boom(-.25f)==WaterImpact.DepthBlast,
            "没有炮弹记录时也按爆点高度区分水面和水下");
        t.Check(Boom(0,TerrainType.Clear)=="Explosion14" && Boom(1)=="Explosion14" &&
            Boom(0,special:true)=="Explosion14","陆地、飞越海面和超级武器保留原本的爆炸声");
        var config=new NavalAudio().Read(UnitRules.ParseSections(
            "[NavalAudio]\nDepth=0\nAirProgress=.70\nLargeRate=.8\nFlood=8\nRepeatSeconds=.25\n"));
        var clips=new System.Collections.Generic.Dictionary<string,(SoundClip[] Clips,float Gain,float Guard)>();
        config.Register((id,set,gain,guard)=>clips.Add(id,(set,gain,guard)));
        t.Check(clips.Count==12 && clips.Values.All(v=>v.Clips.Length==3 && v.Guard==.25f &&
            v.Clips.All(c=>c.Samples.Length>16000 && c.Samples.Any(x=>Math.Abs((int)x)>4000)) &&
            v.Clips.Select(c=>c.Samples).Distinct().Count()==3) &&
            clips.Values.SelectMany(v=>v.Clips).Select(c=>c.Samples).Distinct().Count()==18,
            "三套沉船与海爆音效共十八段有效采样，大小船和弹药档位共享数据");
        var light=clips[NavalAudio.Name(FloodCue.Flood,false)];
        var heavy=clips[NavalAudio.Name(FloodCue.Flood,true)];
        t.Check(heavy.Clips.All(c=>c.SampleRate==17640) &&
            heavy.Clips.Select(c=>c.Samples).SequenceEqual(light.Clips.Select(c=>c.Samples)) &&
            light.Gain==1 && clips[WaterImpact.DepthBlast].Gain==0,"大船降调共用采样，各层可独立静音和限幅");
        for(int i=1;i<=3;i++)
        {
            var locked=config.Read(UnitRules.ParseSections($"[NavalAudio]\nStyle={i}\n"));
            int matches=0;
            locked.Register((id,set,gain,guard)=>
            {
                if(set.Length==1 && set[0].Samples.SequenceEqual(clips[id].Clips[i-1].Samples))matches++;
            });
            t.Check(matches==12,$"固定第 {i} 款时仅装载对应的沉船与海爆采样");
        }
        var rotation=new NavalAudio.Rotation();
        var sequence=Enumerable.Range(0,300).Select(_=>rotation.Take()).ToArray();
        t.Check(sequence.Chunk(3).All(group=>group.Order().SequenceEqual(new[]{1,2,3})) &&
            sequence.Zip(sequence.Skip(1)).All(p=>p.First!=p.Second),"沉船三款轮换不遗漏，换组时也不连播同一款");
        var seen=FloodCue.None;
        FloodCue Step(float t,float depth,bool submerged=false)=>config.Advance(ref seen,t,depth,.4f,submerged);
        t.Check(Step(.12f,.02f)==FloodCue.Strain && Step(.25f,.04f)==0 &&
            Step(.45f,.61f)==FloodCue.Flood && Step(.68f,1)==0 && Step(.71f,1.5f)==FloodCue.Air &&
            Step(1,3)==FloodCue.Keel && Step(1,3)==0,"入水、没顶、排气、触底各触发一次，调节排气进度生效");
        seen=0;
        t.Check(Step(.45f,1,true)==0 && Step(1,3,true)==(FloodCue.Air|FloodCue.Keel),
            "深潜艇不补播水面浪涌，跨过节点仍保留排气和触底");
    }

    private static void ChecksBattleSound(TestRunner t)
    {
        static float Gain(float x, float z) => BattleSound.Gain(x, 0, 1200, 900, z);
        t.EqualFloat(0, Gain(0, .5f), "拉到最远静音");
        t.EqualFloat(0, BattleSound.Gain(0, 0, 1400, 1080, .85f, .85f), "小地图缩放下限也能静音");
        t.EqualFloat(1, Gain(0, 1.25f), "近景中心满音量");
        t.Check(Gain(0, .7f) < Gain(0, 1) && Gain(0, 1) < Gain(0, 1.2f), "放大时逐步恢复");
        t.Check(Gain(0, 1) > Gain(250, 1) && Gain(250, 1) > Gain(500, 1), "横移逐步减弱");
        t.EqualFloat(0, Gain(-610, 2), "移出左侧视口静音");
        t.EqualFloat(0, BattleSound.Gain(0, 460, 1200, 900, 2), "移出下边缘静音");
        t.EqualFloat(0, BattleSound.Gain(800, 0, 4000, 2100, 1), "超宽屏也有听距上限");
        t.Equal("BlackOpsMoveLoop", UnitSounds.MoveLoop("shad"), "夜鹰用旋翼声");
        t.Equal("SeigeChopperMoveLoop", UnitSounds.MoveLoop("schp"), "武装直升机专用旋翼声");
        t.Equal("OspreyDie", UnitSounds.Death("asw"), "反潜机不能使用舰船音效");
        t.Equal("IntruderAttackCommand", UnitSounds.Attack("orca_cv"), "舰载机攻击回应");
        t.Equal("PrismTankAttack", WeaponSounds.ForWeapon("Comet", false), "光棱坦克武器音效");
        t.Equal("RhinoTankAttack", WeaponSounds.ForWeapon("HTNKWeapon", false), "犀牛武器别名");
        t.Equal("BlackOpsAttack", WeaponSounds.ForWeapon("HindGun", false), "直升机开火不能播指令语音");
    }

    private static void ChecksEngineState(TestRunner t)
    {
        var world = new GameWorld(64, 64);
        var tank = world.Spawn("gtnk", Scenario.PlayerOwner, 8.5f, 8.5f, 2f);
        var starts = new DriveStarts();
        int count = 0;
        void Step()
        {
            world.Update(.05f);
            starts.BeginFrame();
            if (starts.Started(tank)) count++;
        }
        tank.MoveTo(44.5f, 8.5f);
        for (int i = 0; i < 80; ++i) Step();
        t.Equal(1, count, "长途行驶只响一次");
        tank.MoveTo(48.5f, 10.5f);
        for (int i = 0; i < 40; ++i) Step();
        t.Equal(1, count, "行驶时换目标和镜头返回不补播");
        tank.Stop();
        Step();
        tank.MoveTo(52.5f, 10.5f);
        for (int i = 0; i < 50; ++i) Step();
        t.Equal(2, count, "停车后再次起步");

        foreach (var type in new[] { "shad", "orca" })
        {
            var plane = new Unit(200, type, 0, 5, 5, 5);
            plane.ConfigureAircraft(3, 1, 0);
            plane.ConfigureHelicopter(type == "shad");
            t.Check(!BattleSound.EngineRunning(plane), type + " 停机静音");
            plane.TakeOff();
            for (int i = 0; i < 100; ++i) plane.Update(.05f);
            t.Check(BattleSound.EngineRunning(plane), type + " 非移动状态仍有飞行声");
            t.Check(!starts.Started(plane), type + " 不触发地面起步");
            if (plane.IsHelicopter)
            {
                plane.ToggleHelicopterLanding();
                for (int i = 0; i < 300; ++i) plane.Update(.05f);
                t.Check(!BattleSound.EngineRunning(plane), "直升机落地停桨静音");
                plane.ToggleHelicopterLanding();
                for (int i = 0; i < 80; ++i) plane.Update(.05f);
                t.Check(BattleSound.EngineRunning(plane), "直升机复飞恢复旋翼声");
            }
            plane.TakeDamage(99999);
            t.Check(!BattleSound.EngineRunning(plane), type + " 被击毁停止循环");
        }
    }

    /// <summary>世界层要在单位阵亡那一帧产出语音事件，渲染层取走后队列必须清空。</summary>
    private static void ProducesDeathCue(TestRunner t)
    {
        var world = new GameWorld(16, 16);
        var victim = world.Spawn("cons", Scenario.EnemyOwner, 5.5f, 5.5f, 2f);

        world.ClearSoundCues();
        victim.TakeDamage(9999f);
        world.Update(0.05f);

        t.Check(world.SoundCues.Any(c => c.Name == "ConscriptDie" && c.Position == (5.5f, 5.5f)), "动员兵阵亡产出语音事件");
        t.Check(!world.SoundCues.Any(c => c.Name == "GIDie"), "阵亡事件按兵种区分");

        world.ClearSoundCues();
        t.Equal(0, world.SoundCues.Count, "事件被取走后队列清空");
    }

    /// <summary>音效表：每个类型都有选中 / 阵亡 / 引擎声，没登记的类型要有兜底。</summary>
    private static void MapsTypeSounds(TestRunner t)
    {
        t.Equal("GISelect", UnitSounds.Select("gi"), "选中语音");
        t.Equal("GIDie", UnitSounds.Death("gi"), "盟军步兵阵亡音效");
        t.Equal("ConscriptDie", UnitSounds.Death("cons"), "苏军步兵阵亡音效");
        t.Equal("GenVehicleDie", UnitSounds.Death("gtnk"), "载具阵亡音效");
        t.Equal("GenVehicleDie", UnitSounds.Death("unknown_type"), "未知类型阵亡回退到载具爆炸");
        t.Equal("GrizzlyTankMoveStart", UnitSounds.MoveLoop("gtnk"), "坦克移动引擎声");
        t.Equal("IntruderMoveLoop", UnitSounds.MoveLoop("orca"), "飞机旋翼声");
        t.Check(UnitSounds.MoveLoop("gi") is null, "步兵没有引擎声");
        t.Equal("GIDeploy", UnitSounds.Deploy("gi", true), "步兵部署音效");
        t.Equal("GIUndeploy", UnitSounds.Deploy("gi", false), "步兵收起音效");
        t.Equal("GIAttack", WeaponSounds.ForWeapon("M60", true), "武器开火音效");
        t.Equal("GrizzlyTankAttack", WeaponSounds.ForWeapon("unknown_weapon", false), "未知武器回退");
    }

    /// <summary>12 字节文件头 + 每条 36 字节：名字 16、偏移、长度、采样率、标志、块大小。</summary>
    private static void ParsesIndexEntries(TestRunner t)
    {
        var data = new byte[12 + 36 * 2];
        data[0] = (byte)'G';
        data[1] = (byte)'A';
        data[2] = (byte)'B';
        data[3] = (byte)'A';
        BitConverter.GetBytes(2).CopyTo(data, 8);

        WriteEntry(data, 12, "igisea", 1024, 8192, 22050, 12, 512);
        WriteEntry(data, 48, "gtest", 0, 100, 11025, 6, 0);

        var entries = SoundBag.ParseIndex(data);
        t.Equal(2, entries.Count, "音效索引条目数");

        t.Equal("igisea", entries[0].Name, "音效索引名字");
        t.Equal(1024L, entries[0].Offset, "音效索引偏移");
        t.Equal(8192, entries[0].Size, "音效索引长度");
        t.Equal(22050, entries[0].SampleRate, "音效索引采样率");
        t.Equal(12, entries[0].Flags, "音效索引标志");
        t.Equal(512, entries[0].ChunkSize, "音效索引块大小");

        t.Equal("gtest", entries[1].Name, "未压缩条目名字");
        t.Equal(0, entries[1].ChunkSize, "未压缩条目块大小为 0");
    }

    /// <summary>
    /// 块头 4 字节（初始采样 + 步进索引 + 保留）后面每字节两个半字节，低半字节在前。
    /// 初始 1000、索引 0（步长 7）：低半字节 0 不改变采样，高半字节 1 加 1。
    /// </summary>
    private static void DecodesImaLowNibbleFirst(TestRunner t)
    {
        var data = new byte[] { 0xE8, 0x03, 0x00, 0x00, 0x10 };
        var clip = SoundBag.Decode(data, 22050, 512);

        if (clip is null)
        {
            t.Fail("IMA 解码结果为空");
            return;
        }

        t.Equal(3, clip.Samples.Length, "IMA 单块采样数");
        t.Equal((short)1000, clip.Samples[0], "IMA 初始采样");
        t.Equal((short)1000, clip.Samples[1], "IMA 低半字节");
        t.Equal((short)1001, clip.Samples[2], "IMA 高半字节");
        t.Equal(22050, clip.SampleRate, "IMA 采样率沿用条目");
    }

    /// <summary>每块开头都有独立块头，最后一块不足块大小时按实际长度解。</summary>
    private static void DecodesImaChunkHeader(TestRunner t)
    {
        var data = new byte[512 + 4];
        data[0] = 0x10;
        data[1] = 0x00;
        data[2] = 0x00;
        data[512] = 0x20;
        data[513] = 0x00;
        data[514] = 0x00;

        var clip = SoundBag.Decode(data, 22050, 512);
        if (clip is null)
        {
            t.Fail("IMA 分块解码结果为空");
            return;
        }

        // 第一块：1 + (512-4)*2 = 1017 个采样；第二块只有 4 字节，只剩块头那 1 个
        t.Equal(1018, clip.Samples.Length, "IMA 分块采样总数");
        t.Equal((short)16, clip.Samples[0], "IMA 第一块初始采样");
        t.Equal((short)32, clip.Samples[1017], "IMA 第二块初始采样");
    }

    /// <summary>ChunkSize 为 0 的条目是未压缩的 16 位小端 PCM。</summary>
    private static void DecodesUncompressedPcm(TestRunner t)
    {
        var data = new byte[] { 0x10, 0x00, 0xF0, 0xFF };
        var clip = SoundBag.Decode(data, 11025, 0);

        if (clip is null)
        {
            t.Fail("PCM 解码结果为空");
            return;
        }

        t.Equal(2, clip.Samples.Length, "PCM 采样数");
        t.Equal((short)16, clip.Samples[0], "PCM 正整数采样");
        t.Equal((short)-16, clip.Samples[1], "PCM 负整数采样");
        t.Equal(11025, clip.SampleRate, "PCM 采样率沿用条目");
    }

    private static void RejectsEmptyData(TestRunner t)
    {
        t.Check(SoundBag.Decode(Array.Empty<byte>(), 22050, 512) is null, "空数据不产生采样");
        t.Check(SoundBag.ParseIndex(Array.Empty<byte>()).Count == 0, "空索引不产生条目");
    }

    private static void WriteEntry(byte[] data, int offset, string name, uint bagOffset, uint size,
        uint sampleRate, uint flags, uint chunkSize)
    {
        var nameBytes = System.Text.Encoding.ASCII.GetBytes(name);
        Array.Copy(nameBytes, 0, data, offset, Math.Min(16, nameBytes.Length));
        BitConverter.GetBytes(bagOffset).CopyTo(data, offset + 16);
        BitConverter.GetBytes(size).CopyTo(data, offset + 20);
        BitConverter.GetBytes(sampleRate).CopyTo(data, offset + 24);
        BitConverter.GetBytes(flags).CopyTo(data, offset + 28);
        BitConverter.GetBytes(chunkSize).CopyTo(data, offset + 32);
    }
}
#endif
