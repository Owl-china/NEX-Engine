using System;
using System.Globalization;
using System.IO;
using Nex.App;
using Nex.Engine;
using Nex.Engine.Formats;

try
{
    // --map <序号>：按遭遇战地图列表取一张原版地图开局，0 表示用内置沙盘；
    // 序号前加 c 表示从战役地图列表取（如 --map c1）
#if NEX_BETA
    if (args.Length>1 && args[0]=="--media-check")
    {
        MediaCheck.Run(args[1]);
        return;
    }
#endif
    var mapOrdinal = 0;
    var campaignMap = false;
    var mapOption = ReadOption(args, "--map");
    if (!string.IsNullOrEmpty(mapOption))
    {
        var text = mapOption.Trim();
        if (text.StartsWith("c", StringComparison.OrdinalIgnoreCase))
        {
            campaignMap = true;
            text = text[1..];
        }

        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out mapOrdinal);
    }

    var revealMap = ReadOption(args, "--reveal") is "1" or "true";

    // 诊断模式：只验证自研格式解析，不开窗口
    if (ReadOption(args, "--mapini") is { } mixName)
    {
        var directory = Ra2AssetLibrary.FindGameDirectory()!;
        var ordinal = int.TryParse(ReadOption(args, "--index"), out var parsedIndex) ? parsedIndex : 1;
        using var mix = MixArchive.OpenFile(Path.Combine(directory, mixName));
        var result = new System.Text.StringBuilder();
        var index = 0;
        foreach (var entry in mix.Index)
        {
            var data = mix.ReadEntry(entry.Value);
            var parsed = MapFile.TryParse(data);
            if (parsed is null)
                continue;

            index++;
            if (index != ordinal)
                continue;

            var ini = MapIni.Parse(data);
            foreach (var sectionName in new[] { "Basic", "Map", "Structures", "Units", "Infantry", "Terrain", "Overlay" })
            {
                var section = ini.Get(sectionName);
                if (section is null)
                    continue;

                result.AppendLine($"[{sectionName}] count={section.Pairs.Count}");
                var shown = 0;
                foreach (var pair in section.Pairs)
                {
                    result.AppendLine($"  {pair.Key}={Cut(pair.Value, 240)}");
                    if (++shown >= 10)
                        break;
                }
            }

            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "mapini.txt"), result.ToString());
            return;
        }

        return;
    }

    if (ReadOption(args, "--shpdump") is { } shpPath)
    {
        var paletteName = ReadOption(args, "--palname")!;
        var outputDirectory = ReadOption(args, "--out")!;
        using var library = Ra2AssetLibrary.Open(Ra2AssetLibrary.FindGameDirectory()!);
        var shpData = File.Exists(shpPath) ? File.ReadAllBytes(shpPath) : library.ReadFile(shpPath)!;
        var shp = ShpFile.Parse(shpData);
        var palette = library.LoadPalette(paletteName)!;
        for (var i = 0; i < shp.Frames.Count; i++)
        {
            var frame = shp.Frames[i];
            var rgba = palette.Blit(frame.Pixels, frame.Width, frame.Height,
                shp.CanvasWidth, shp.CanvasHeight, frame.X, frame.Y);
            PngWriter.Save(Path.Combine(outputDirectory, $"frame{i}.png"),
                shp.CanvasWidth, shp.CanvasHeight, rgba);
        }
        return;
    }

    if (args.Length > 0 && args[0] == "--probe")
    {
        var reportPath = Path.Combine(AppContext.BaseDirectory, "probe.log");
        File.WriteAllText(reportPath, ProbeReport.Run());
        return;
    }

    // 地图探测：扫描 MIX 里的地图 INI，核对 [Map] 尺寸与 [IsoMapPack5] 数据形态
    if (args.Length > 1 && args[0] == "--mapprobe")
    {
        var mixPath = args[1];
        var nested = args.Length > 2 ? args[2] : null;
        var reportPath = Path.Combine(AppContext.BaseDirectory, "mapprobe.log");
        File.WriteAllText(reportPath, MapProbe.Run(mixPath, nested));
        return;
    }

    // 地图地形预览：把地图瓦片按候选投影烘成 PNG，并列出 MIX 里的地图
    if (args.Length > 2 && args[0] == "--mappreview")
    {
        var mixPath = args[1];
        var index = args.Length > 2 ? int.Parse(args[2], CultureInfo.InvariantCulture) : 0;
        var prefix = args.Length > 3 ? args[3] : Path.Combine(AppContext.BaseDirectory, "map");
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "mappreview.log"),
            MapPreview.Run(mixPath, index, prefix));
        return;
    }

    // 生成测试模型：把程序拼的载具导出成 GLB，用来验证 mesh 素材管线
    if (args.Length > 0 && args[0] == "--meshgen")
    {
        var meshPath = args.Length > 1
            ? args[1]
            : Path.Combine(AppContext.BaseDirectory, "demo_tank.glb");

        MeshScene.CreateDemoTank().SaveGlb(meshPath);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "meshgen.log"), meshPath);
        return;
    }

    // 预览模式：把 mesh 烘焙出的 8 个朝向拼成图，不开窗口
    if (args.Length > 0 && args[0] == "--meshprobe")
    {
        var probePath = args.Length > 1
            ? args[1]
            : Path.Combine(AppContext.BaseDirectory, "mesh_probe.bmp");

        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "meshprobe.log"), MeshProbe.Save(probePath));
        return;
    }

#if NEX_BETA
    // 开发预览：把一辆载具的车体 / 炮塔 / 炮管按全部朝向拼成一张对照图，不开窗口
    if (args.Length > 0 && args[0] == "--vxlprobe")
    {
        var vxlNames = args.Length > 1
            ? args[1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : new[] { "gtnk.vxl", "gtnktur.vxl", "gtnkbarl.vxl" };

        var probeName = args.Length > 2 ? args[2] : "gtnk";
        var probePath = Path.Combine(AppContext.BaseDirectory, $"vxl_{probeName}.bmp");
        var voxelScale = args.Length > 3
            ? float.Parse(args[3], CultureInfo.InvariantCulture)
            : 0.6f;

        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "vxlprobe.log"),
            VxlProbe.Run(vxlNames, probePath, voxelScale));
        return;
    }

    // 开发工具：从 MIX 里按名字提取素材（MOD 的 vxl/hva 常只在 expandmd 里，引擎运行时读不到）
    if (args.Length > 2 && args[0] == "--mixextract")
    {
        var mixPath = args[1];
        var names = args[2].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var outDir = args.Length > 3 ? args[3] : Path.GetDirectoryName(mixPath)!;

        Directory.CreateDirectory(outDir);
        using var mix = Nex.Engine.Formats.MixArchive.OpenFile(mixPath);

        foreach (var name in names)
        {
            var data = mix.ReadFile(name);
            if (data is null)
            {
                Console.WriteLine($"miss {name}");
                continue;
            }

            var target = Path.Combine(outDir, name);
            File.WriteAllBytes(target, data);
            Console.WriteLine($"ok   {name} {data.Length} bytes");
        }

        return;
    }
    // 开发工具：核对音效包索引与解码结果（只读不播）
    if (args.Length > 1 && args[0] == "--soundprobe")
    {
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "soundprobe.log"), SoundProbe.Run(args));
        return;
    }

#endif

    // 把 OBJ（c4d 之类导出的通用网格）转成 GLB，走 mesh 素材管线
    if (args.Length > 0 && args[0] == "--obj2glb")
    {
        if (args.Length < 2)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "obj2glb.log"), "用法：--obj2glb <输入.obj> [输出.glb]");
            return;
        }

        var objPath = args[1];
        var glbPath = args.Length > 2
            ? args[2]
            : Path.ChangeExtension(objPath, ".glb");

        var objScene = ObjFile.Load(objPath);
        File.WriteAllBytes(glbPath, objScene.ToGlb());

        var report = $"OBJ：{objPath}{Environment.NewLine}"
            + $"部件：{objScene.Parts.Count}{Environment.NewLine}"
            + $"三角形：{TriangleCount(objScene)}{Environment.NewLine}"
            + $"输出：{glbPath}{Environment.NewLine}";
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "obj2glb.log"), report);
        return;
    }

    // 离线烘焙：把 Blender 导出的逐帧 OBJ 变成 8 向动作图集（PNG + JSON 清单）
    if (args.Length > 0 && args[0] == "--bakeanim")
    {
        if (args.Length < 4)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "bakeanim.log"),
                "用法：--bakeanim <动作根目录> <输出目录> <单位类型> [偏航角度] [贴图.png] [目标格数]");
            return;
        }

        var yawDegrees = args.Length > 4
            ? float.Parse(args[4], CultureInfo.InvariantCulture)
            : 0f;
        var texturePath = args.Length > 5 ? args[5] : null;
        var targetCells = args.Length > 6
            ? float.Parse(args[6], CultureInfo.InvariantCulture)
            : 1f;

        var report = AnimBaker.Run(args[1], args[2], args[3], yawDegrees, texturePath, targetCells);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "bakeanim.log"), report);
        return;
    }

    // 离线拼图：把 C4D 渲染出来的逐帧 PNG 拼成 8 向动作图集（PNG + JSON 清单）
    if (args.Length > 0 && args[0] == "--c4datlas")
    {
        if (args.Length < 4)
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "c4datlas.log"),
                "用法：--c4datlas <渲染根目录> <输出目录> <单位类型> [目标格数] [偏航偏移角度]");
            return;
        }

        var targetCells = args.Length > 4
            ? float.Parse(args[4], CultureInfo.InvariantCulture)
            : 1f;
        var yawOffset = args.Length > 5
            ? float.Parse(args[5], CultureInfo.InvariantCulture)
            : 0f;

        var report = C4DAtlasBaker.Run(args[1], args[2], args[3], targetCells, yawOffset);
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "c4datlas.log"), report);
        return;
    }

    // 无头模拟：只推进世界逻辑，用来验证 AI、采矿与寻路
    if (args.Length > 0 && args[0] == "--sim")
    {
        var seconds = args.Length > 1
            ? float.Parse(args[1], CultureInfo.InvariantCulture)
            : 120f;

        var reportPath = Path.Combine(AppContext.BaseDirectory, "sim.log");
        File.WriteAllText(reportPath, SimulationReport.Run(seconds));
        return;
    }

    // --crashshots 目录 A/B/C/D/F/G/H/I/J/K [--f22 目录 | --aircraft 类型]
    if (args.Length > 2 && args[0] == "--crashshots")
    {
        if(!Nex.Core.FlightCrashSystem.TryMode(args[2],out var selected))
            throw new ArgumentException("有效坠机编号为 A B C D F G H I J K");
        if (args.Length != 3 && (args.Length != 5 || (args[3] != "--f22" && args[3] != "--aircraft")))
            throw new ArgumentException("抓帧可选参数为 --f22 模型目录 或 --aircraft 飞机类型");
        var crashShotDir=args[1];
        Directory.CreateDirectory(crashShotDir);
        var crashDemo = new Ra2Game(stayBehind:true, crashShotDirectory:crashShotDir,
            crashDemoMode:(int)selected, crashModelFolder:ReadOption(args,"--f22"),
            crashType:ReadOption(args,"--aircraft"));
        crashDemo.Run();
        return;
    }

    // 抓帧模式：窗口沉到最底层不抢焦点，渲染若干帧后把画面写成 BMP
    if (args.Length > 0 && args[0] == "--shot")
    {
        var shotPath = args.Length > 1
            ? args[1]
            : Path.Combine(AppContext.BaseDirectory, "shot.bmp");

        var shotFrame = args.Length > 2
            ? int.Parse(args[2], CultureInfo.InvariantCulture)
            : 300;

        // 可选第 4 参数：锁定一天中的时刻（0~24 小时），用于抓夜景帧；
        // 后面还可能跟 --mode 等其他参数，非数字时按“不锁时刻”处理
        float? shotHour = null;
        if (args.Length > 3 && float.TryParse(args[3], NumberStyles.Float, CultureInfo.InvariantCulture,
                out var parsedHour))
            shotHour = parsedHour;

        var shotGame = new Ra2Game(shotPath, shotFrame, stayBehind: true, shotHour, ReadOption(args, "--mode"),
            ReadOption(args, "--faction"), ReadOption(args, "--difficulty"), mapOrdinal, campaignMap, revealMap,
            ReadOption(args, "--weather"));
#if NEX_BETA
        shotGame.ConfigureFrontier(ReadOption(args,"--layout"));
        shotGame.ConfigureNavalTrial(ReadOption(args,"--naval"));
        shotGame.ConfigurePowers(ReadOption(args,"--variant"),ReadOption(args,"--weapon"),null);
#endif
        shotGame.Run();
        return;
    }

    var game = new Ra2Game(
#if NEX_BETA
        stayBehind: ReadOption(args,"--mode")=="superpowers" && ReadOption(args,"--power-movie")!=null,
#endif
        launchMode: ReadOption(args, "--mode"), faction: ReadOption(args, "--faction"),
        difficulty: ReadOption(args, "--difficulty"), mapOrdinal: mapOrdinal,
        campaignMap: campaignMap, revealMap: revealMap, weather: ReadOption(args, "--weather"));
#if NEX_BETA
    game.ConfigureFrontier(ReadOption(args,"--layout"));
    game.ConfigureNavalTrial(ReadOption(args,"--naval"));
    game.ConfigurePowers(ReadOption(args,"--variant"),ReadOption(args,"--weapon"),ReadOption(args,"--power-movie"));
#endif
    game.Run();
}
catch (Exception exception)
{
    // 无控制台的宿主，异常写入文件便于排查
    File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "crash.log"), exception.ToString());
}

/// <summary>读取 --键 值 形式的命令行参数；没有时返回 null。</summary>
static string? ReadOption(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
        if (args[i] == name)
            return args[i + 1];

    return null;
}

/// <summary>诊断输出里截断过长的字段。</summary>
static string Cut(string value, int max)
    => value.Length <= max ? value : value[..max] + "…";

/// <summary>统计一块场景里的三角形总数，给 --obj2glb 的输出报告用。</summary>
static int TriangleCount(MeshScene scene)
{
    var total = 0;
    foreach (var part in scene.Parts)
        total += part.Indices.Length / 3;

    return total;
}
