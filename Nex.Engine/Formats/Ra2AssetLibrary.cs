using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Nex.Engine.Formats;

/// <summary>
/// 原版素材访问层：打开 ra2.mix，并在其嵌套的各个子包中按名字查找文件。
/// 全部解析逻辑自研，不依赖任何第三方工具。
/// </summary>
public sealed class Ra2AssetLibrary : IDisposable
{
    /// <summary>
    /// 按查找顺序排列的素材子包。前一组在 ra2.mix 里；后一组是 YR 新增的三个剧场
    /// （沙漠 / 月球 / 新城市），只存在于 ra2md.mix，缺了它们这些剧场的地图只能退回温带。
    /// </summary>
    private static readonly string[] NestedNames =
    {
        "conquer.mix", "temperat.mix", "tem.mix", "generic.mix", "local.mix", "neutral.mix",
        "isogen.mix", "isotemp.mix", "isosnow.mix", "isourb.mix", "snow.mix", "sno.mix",
        "urban.mix", "urb.mix", "cameo.mix", "load.mix", "multi.mix", "cache.mix",
        "sidec01.mix", "sidec02.mix",
        "desert.mix", "isodes.mix", "lunar.mix", "isolun.mix", "urbann.mix", "isourbmd.mix",
    };

    private readonly MixArchive _root;
    private readonly Dictionary<string, MixArchive?> _archives = new();
    private readonly Dictionary<string, MixArchive?> _owners = new();

    /// <summary>
    /// YR 补充素材根包（ra2md.mix）。机器人坦克与战斗要塞的体素在它内嵌的 localmd.mix 里，
    /// 沙漠 / 月球 / 新城市三个剧场的地形子包（desert/isodes/lunar/isolun/urbann）也挂在它下面。
    /// 通用查找链会跳过它自带的 rulesmd.ini / artmd.ini，避免改变已有的规则与美术映射。
    /// </summary>
    private MixArchive? _yrRoot;
    private MixArchive? _yrAssets;
    private bool _yrRootOpened;
    private bool _yrAssetsOpened;

#if NEX_BETA
    /// <summary>
    /// 客户端界面的原版素材分散在三个独立根包里：language.mix / langmd.mix 放界面与语言资源，
    /// expandmd01.mix 放 YR 的遭遇战设置界面（mpyscrnl.shp 等）。通用查找链在根包与
    /// 各嵌套子包都没命中时再翻它们，不影响原有素材的归属。
    /// </summary>
    private static readonly string[] ExtraRootNames = { "language.mix", "langmd.mix", "expandmd01.mix" };

    private MixArchive?[]? _extraRoots;
    private bool _extraRootsOpened;

    private MixArchive?[] GetExtraRoots()
    {
        if (_extraRootsOpened)
            return _extraRoots ?? Array.Empty<MixArchive>();

        _extraRootsOpened = true;
        var roots = new MixArchive?[ExtraRootNames.Length];
        for (var i = 0; i < ExtraRootNames.Length; i++)
        {
            var path = Path.Combine(GameDirectory, ExtraRootNames[i]);
            if (!File.Exists(path))
                continue;

            try
            {
                roots[i] = MixArchive.OpenFile(path);
            }
            catch
            {
                // 语言包损坏时跳过，界面退回矢量绘制
                roots[i] = null;
            }
        }

        _extraRoots = roots;
        return roots;
    }
#endif

    // 解析结果缓存：同名素材可能被多处引用（例如防御工事的探测与正式载入各读一次），
    // 缓存后同一份 SHP/调色板只从 MIX 里读一次、只解析一次。
    // 这些对象在载入阶段创建后即只读，多处共享是安全的。
    private readonly Dictionary<string, ShpFile?> _shpCache = new();
    private readonly Dictionary<string, Palette?> _paletteCache = new();
    private readonly Dictionary<string, NexTiles> _ground = new(StringComparer.OrdinalIgnoreCase);
    internal NexTiles Ground(string extension)
    {
        extension = extension.ToLowerInvariant();
        if (!_ground.TryGetValue(extension,out var pack))
        {
            var dir = Path.GetFullPath(Path.Combine(GameDirectory,"..","terrain","NexTiles"));
            _ground.Add(extension,pack=new NexTiles(dir,extension));
        }
        return pack;
    }

    public IEnumerable<string> GroundNames()
    {
        foreach(var ext in NexTiles.Extensions)
            foreach(var name in Ground(ext).Names)
                yield return name;
    }

    private readonly Dictionary<string, TmpFile?> _tmpCache = new();
    private readonly Dictionary<string, VxlFile?> _vxlCache = new();
    private readonly Dictionary<string, HvaFile?> _hvaCache = new();
    private readonly Dictionary<string, VplFile?> _vplCache = new();

    public string GameDirectory { get; }

    private Ra2AssetLibrary(string gameDirectory, MixArchive root)
    {
        GameDirectory = gameDirectory;
        _root = root;
        _archives[string.Empty] = root;
    }

    public static Ra2AssetLibrary Open(string gameDirectory)
    {
        var path = Path.Combine(gameDirectory, "ra2.mix");
        if (!File.Exists(path))
            throw new FileNotFoundException("找不到 ra2.mix", path);

        return new Ra2AssetLibrary(gameDirectory, MixArchive.OpenFile(path));
    }

    /// <summary>从程序位置定位项目内的 YR 资源。独立构建也可用 RA2_DIR 或程序旁的资源。</summary>
    public static string? FindGameDirectory()
    {
        // Nex.Game/bin/Beta/net10.0 和 Alpha/bin/Alpha/net10.0 均在项目根目录下四层。
        var baseDir = new DirectoryInfo(AppContext.BaseDirectory);
        var directory = baseDir;
        for (var depth = 0; depth <= 4 && directory is not null; depth++, directory = directory.Parent)
        {
            var assets = Path.Combine(directory.FullName, "assets", "YR");
            if (File.Exists(Path.Combine(assets, "ra2.mix")))
                return assets;
        }

        var fromEnvironment = Environment.GetEnvironmentVariable("RA2_DIR");
        if (!string.IsNullOrWhiteSpace(fromEnvironment) && File.Exists(Path.Combine(fromEnvironment, "ra2.mix")))
            return fromEnvironment;

        return File.Exists(Path.Combine(baseDir.FullName, "ra2.mix")) ? baseDir.FullName : null;
    }

    /// <summary>只查索引，不读取文件内容；用于探测瓦片变体是否存在。</summary>
    public bool Contains(string name) =>
#if NEX_BETA
        Media.CanSupply(name) ||
#endif
        FindOwner(name) is not null;

#if NEX_BETA
    private MediaCatalog? _media;
    public MediaCatalog Media => _media ??= MediaCatalog.Open(GameDirectory);
#endif

    /// <summary>在根包与所有嵌套子包中查找文件内容，找不到则返回 null。</summary>
    public byte[]? ReadFile(string name)
    {
#if NEX_BETA
        // 保留原有 MIX 与规则覆盖次序。包内缺失的美术由本地完整索引补齐。
        if (name.Contains('/')) return Media.Read(name);
        if (Media.CanSupply(name) && ReadLooseFile(name) is { } replacement) return replacement;
#endif
        var owner = FindOwner(name);
#if NEX_BETA
        if (owner is null && Media.CanSupply(name)) return Media.Read(name);
#endif
        return owner?.ReadFile(name);
    }

    public ShpFile? LoadShp(string name)
    {
        if (_shpCache.TryGetValue(name, out var cached))
            return cached;

        var data = ReadFile(name);
        ShpFile? shp;
        try
        {
            shp = data is null ? null : ShpFile.Parse(data);
        }
        catch (InvalidDataException exception)
        {
            // 报错必须带上文件名：素材里只要有一份坏掉的 SHP，
            // 光看「未知的帧格式 N」根本判断不出该换哪个文件
            throw new InvalidDataException($"{name}：{exception.Message}", exception);
        }

        _shpCache[name] = shp;
        return shp;
    }

    public Palette? LoadPalette(string name)
    {
        if (_paletteCache.TryGetValue(name, out var cached))
            return cached;

        // 和原版一致：放在游戏目录根上的同名文件覆盖 mix 里的内容。
        // 沙漠 / 月球剧场的 isodes.pal、isolun.pal 在部分安装里没有打进 mix，
        // 把文件丢到游戏目录即可生效
        var data = ReadLooseFile(name) ?? ReadFile(name);
        var palette = data is null ? null : Palette.Load(data);
        _paletteCache[name] = palette;
        return palette;
    }

    /// <summary>
    /// 优先读游戏目录下的松散文件，实现原版「放在根目录里的同名文件覆盖 mix 内容」的规则。
    /// 只接受纯文件名，防止 ini 里写相对路径把读取引到素材目录之外。
    /// </summary>
    private byte[]? ReadLooseFile(string name)
    {
        if (string.IsNullOrWhiteSpace(GameDirectory))
            return null;

        var fileName = Path.GetFileName(name);
        if (string.IsNullOrWhiteSpace(fileName))
            return null;

        var path = Path.Combine(GameDirectory, fileName);
        return File.Exists(path) ? File.ReadAllBytes(path) : null;
    }

    /// <summary>体素/动画/明暗表优先查松散文件，找不到再回到 mix 里找；YR 独有模型再查 localmd。</summary>
    private byte[]? ReadLooseOrPacked(string name) =>
        ReadLooseFile(name) ?? ReadFile(name) ?? ReadYrPacked(name);

    /// <summary>只在 YR 补充包里找文件；打不开 ra2md.mix 时返回 null。</summary>
    private byte[]? ReadYrPacked(string name) => GetYrAssets()?.ReadFile(name);

#if NEX_BETA
    /// <summary>
    /// 原版音效定义文本：sound.ini 在 ra2.mix 的 local.mix 里，
    /// YR 的 soundmd.ini 在 localmd.mix 里。两者都缺时返回 null，音效模块静默降级。
    /// </summary>
    public (string? Base, string? Yr) ReadSoundDefinitions()
    {
        var baseData = ReadLooseFile("sound.ini") ?? ReadFile("sound.ini");
        var yrData = ReadLooseFile("soundmd.ini") ?? Media.Read("soundmd.ini") ?? ReadYrPacked("soundmd.ini");

        return (baseData is null ? null : Encoding.Latin1.GetString(baseData),
            yrData is null ? null : Encoding.Latin1.GetString(yrData));
    }
#endif

    private MixArchive? GetYrAssets()
    {
        if (_yrAssetsOpened)
            return _yrAssets;

        _yrAssetsOpened = true;
        _yrAssets = OpenNestedSafe(GetYrRoot(), "localmd.mix");
        return _yrAssets;
    }

    /// <summary>ra2md.mix 本身：YR 的沙漠 / 月球 / 新城市剧场子包都嵌在它里面。</summary>
    private MixArchive? GetYrRoot()
    {
        if (_yrRootOpened)
            return _yrRoot;

        _yrRootOpened = true;
        var path = Path.Combine(GameDirectory, "ra2md.mix");
        if (!File.Exists(path))
            return null;

        try
        {
            _yrRoot = MixArchive.OpenFile(path);
        }
        catch
        {
            _yrRoot = null;
        }

        return _yrRoot;
    }

    public VplFile? LoadVpl(string name)
    {
        if (_vplCache.TryGetValue(name, out var cached))
            return cached;

        var data = ReadLooseOrPacked(name);
        var vpl = data is null ? null : VplFile.Parse(data);
        _vplCache[name] = vpl;
        return vpl;
    }

    public TmpFile? LoadTmp(string name)
    {
        if (_tmpCache.TryGetValue(name, out var cached))
            return cached;

        string extension=Path.GetExtension(name).ToLowerInvariant();
        if (!NexTiles.Supported(extension)) return null;
        var tmp = Ground(extension).Load(name);
        _tmpCache[name] = tmp;
        return tmp;
    }

    public VxlFile? LoadVxl(string name)
    {
        if (_vxlCache.TryGetValue(name, out var cached))
            return cached;

        var data = ReadLooseOrPacked(name);
        var vxl = data is null ? null : VxlFile.Parse(data);
        _vxlCache[name] = vxl;
        return vxl;
    }

    public HvaFile? LoadHva(string name)
    {
        if (_hvaCache.TryGetValue(name, out var cached))
            return cached;

        var data = ReadLooseOrPacked(name);
        var hva = data is null ? null : HvaFile.Parse(data);
        _hvaCache[name] = hva;
        return hva;
    }

    private MixArchive? FindOwner(string name)
    {
        if (_owners.TryGetValue(name, out var cached))
            return cached;

        if (_root.Contains(name))
        {
            _owners[name] = _root;
            return _root;
        }

        foreach (var nestedName in NestedNames)
        {
            var nested = GetArchive(nestedName);
            if (nested is null)
                continue;

            if (nested.Contains(name))
            {
                _owners[name] = nested;
                return nested;
            }
        }

#if NEX_BETA
        foreach (var extra in GetExtraRoots())
        {
            if (extra is null || !extra.Contains(name))
                continue;

            _owners[name] = extra;
            return extra;
        }
#endif

        _owners[name] = null;
        return null;
    }

    private MixArchive? GetArchive(string nestedName)
    {
        if (_archives.TryGetValue(nestedName, out var existing))
            return existing;

        // ra2.mix 里没有的子包（沙漠 / 月球 / 新城市剧场）再去 ra2md.mix 里找
        var nested = OpenNestedSafe(_root, nestedName) ?? OpenNestedSafe(GetYrRoot(), nestedName);

        _archives[nestedName] = nested;
        return nested;
    }

    private static MixArchive? OpenNestedSafe(MixArchive? parent, string nestedName)
    {
        if (parent is null)
            return null;

        try
        {
            return parent.OpenNested(nestedName);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>打开可用的嵌套子包列表，供诊断使用。</summary>
    public IEnumerable<(string Name, MixArchive Archive)> OpenNestedArchives()
    {
        foreach (var nestedName in NestedNames)
        {
            var nested = GetArchive(nestedName);
            if (nested is not null)
                yield return (nestedName, nested);
        }
    }

    public MixArchive Root => _root;

    public void Dispose()
    {
#if NEX_BETA
        if (_extraRoots is not null)
            foreach (var root in _extraRoots)
                root?.Dispose();
#endif
        _yrAssets?.Dispose();
        _yrRoot?.Dispose();
        _root.Dispose();
    }
}
