using System;
using System.Collections.Generic;
using System.IO;
using Nex.Engine;
using Nex.Engine.Formats;

namespace Nex.App;

/// <summary>
/// 建筑上的循环/特写动画：一组已按阵营色烘好的本体帧加播放节奏，参数取自 art.ini 的
/// ActiveAnim / SpecialAnim（Rate 是每帧毫秒数，前半段是完好态、后半段是受损态）。
/// </summary>
internal sealed class BuildingAnimation
{
    public BuildingAnimation(Texture[] frames, float rate, int healthyCount, bool switchOnDamage = true,
        bool behindBody = false)
    {
        Frames = frames;
        Rate = rate;
        HealthyCount = healthyCount;
        SwitchOnDamage = switchOnDamage;
        BehindBody = behindBody;
    }

    public Texture[] Frames { get; }

    /// <summary>每帧停留的秒数。</summary>
    public float Rate { get; }

    /// <summary>完好时使用的帧数，其余帧是受损版本。</summary>
    public int HealthyCount { get; }

    /// <summary>
    /// 是否按楼体受损程度切换到后半段帧。电厂这类楼的后半段只是同一条动画的另一个相位，
    /// 原版的受损美术在单独的 GAPOWR_AD 里，本工程没接，按受损切换反而会出现「楼没坏、动画却缺一块」，
    /// 所以这类动画固定只播前半段。
    /// </summary>
    public bool SwitchOnDamage { get; }

    /// <summary>
    /// 是否画在楼体下面（art.ini 的 ActiveAnimZAdjust 为负数时动画在楼体之后绘制）。
    /// 雷达的碟座、维修厂吊臂这类部件有一截应该被楼体挡住，压在楼体上会显得飘在半空。
    /// </summary>
    public bool BehindBody { get; }

    /// <summary>按运行时间与建筑编号取当前帧；同一栋建筑每帧结果稳定，不同建筑相位错开。</summary>
    public Texture Frame(float time, bool damaged, int seed)
        => Frames[FrameIndex(time, damaged, seed, Rate, HealthyCount, SwitchOnDamage, Frames.Length)];

    internal static int FrameIndex(float time, bool damaged, int seed, float rate,
        int healthyCount, bool switchOnDamage, int length)
    {
        var start = 0;
        var count = healthyCount;
        if (damaged && switchOnDamage && length > healthyCount)
        {
            start = healthyCount;
            count = length - healthyCount;
        }

        if (count <= 0)
        {
            start = 0;
            count = length;
        }

        return start + (int)(time / rate + seed) % count;
    }
}

/// <summary>
/// 动画素材：只保留原始调色板索引帧，与阵营无关。
/// 某个阵营第一次绘制时再按它的调色板烘成 BuildingAnimation，之后复用缓存。
/// </summary>
internal sealed class BuildingAnimationSource
{
    public BuildingAnimationSource(List<ShpFrame> frames, float rate, int healthyCount,
        bool switchOnDamage = true, bool behindBody = false)
    {
        Frames = frames;
        Rate = rate;
        HealthyCount = healthyCount;
        SwitchOnDamage = switchOnDamage;
        BehindBody = behindBody;
    }

    public List<ShpFrame> Frames { get; }

    public float Rate { get; }

    public int HealthyCount { get; }

    public bool SwitchOnDamage { get; }

    public bool BehindBody { get; }

    internal ShpFrame Frame(float time, bool damaged, int seed) =>
        Frames[BuildingAnimation.FrameIndex(time, damaged, seed, Rate, HealthyCount, SwitchOnDamage, Frames.Count)];

    public BuildingAnimation Build(Palette palette, int canvasWidth, int canvasHeight)
    {
        var textures = new Texture[Frames.Count];
        for (var i = 0; i < textures.Length; i++)
            textures[i] = BuildingArt.Blit(palette, canvasWidth, canvasHeight, Frames[i]);

        return new BuildingAnimation(textures, Rate, Math.Min(HealthyCount, Frames.Count),
            SwitchOnDamage, BehindBody);
    }
}

/// <summary>某个阵营色下烘好的一套建筑贴图，由 BuildingArt 按需生成并缓存。</summary>
internal sealed class BuildingTextures
{
    public Texture[] Frames { get; set; } = Array.Empty<Texture>();

    public Texture?[]? BibFrames { get; set; }

    /// <summary>施工动画帧（art.ini 的 Buildup），进度从头到尾播一遍，末帧就是完工的外形。</summary>
    public Texture[]? BuildupFrames { get; set; }

    public List<BuildingAnimation> Animations { get; } = new();

    /// <summary>门下件（art.ini 的 UnderDoorAnim）：战车工厂大门内侧的暗部，垫在本体下面把门洞填满。</summary>
    public BuildingAnimation? UnderDoorAnimation { get; set; }

    public BuildingAnimation? SpecialAnimation { get; set; }
}

/// <summary>
/// 建筑美术集：本体帧（未损 / 受损 / 重损）、阴影帧、Bib 混凝土基座与动画，
/// 全部直接取自原版 SHP。
/// 原版建筑 SHP 的帧数是本体帧的两倍，后半段是预先裁掉被本体挡住部分的阴影残片，
/// 且阴影像素是单色索引（在 unittem.pal 里索引 1 是蓝色），因此阴影必须单独涂黑。
/// 帧数据保留为调色板索引，阵营色在绘制时才换纹理，因此支持任意多的玩家配色。
/// </summary>
internal sealed class BuildingArt
{
    private readonly Dictionary<int, BuildingTextures> _textures = new();

    private BuildingArt()
    {
    }

    public int CanvasWidth { get; private set; } = 1;

    public int CanvasHeight { get; private set; } = 1;

    /// <summary>本体帧索引数据，索引 0/1/2 对应未损、受损、重损。</summary>
    public List<ShpFrame> Frames { get; private set; } = new();
#if NEX_BETA
    private PixelCoverage? _disguiseMask;
    internal PixelCoverage DisguiseMask(Palette palette)
    {
        var f = Frames[0];
        return _disguiseMask ??= new(CanvasWidth, CanvasHeight, palette.Blit(
            f.Pixels, f.Width, f.Height, CanvasWidth, CanvasHeight, f.X, f.Y));
    }
#endif

    /// <summary>Bib 混凝土基座帧（art.ini 的 BibShape），原版只有精炼厂与战车工厂有。</summary>
    public List<ShpFrame>? BibFrames { get; private set; }

    /// <summary>与本体帧同索引的阴影贴图（纯黑剪影），与阵营色无关，只烘一次。</summary>
    public Texture?[] Shadows { get; private set; } = Array.Empty<Texture?>();

    public Texture?[]? BibShadows { get; private set; }

    /// <summary>
    /// 原版施工动画帧（art.ini 的 Buildup，素材名一般是 GAxxxMK）。
    /// 前半是建造过程的本体帧，后半是配套阴影帧；施工中按建造进度依次播放。
    /// </summary>
    public List<ShpFrame>? BuildupFrames { get; private set; }

    public Texture?[]? BuildupShadows { get; private set; }

    /// <summary>
    /// Buildup 末帧的黑色剪影。建造动画比建造时间短，动画播完后楼体停在末帧；
    /// 用这张剪影压一层暗色，看上去就像工地停了电，等建造时间走完再恢复配色。
    /// </summary>
    public Texture? BuildupEndDark { get; private set; }

    /// <summary>
    /// Bib 混凝土坡道最底端尖点在画布里的坐标：横坐标取最低一行像素的中点，纵坐标取最低一行。
    /// 精炼厂与战争工厂的门口坡道就落在这个点上，摆建筑时用它去压占地最下端的顶点，
    /// 楼才会和自己的格子对齐，而不是按本体包围盒居中后让坡道悬空、偏出格子。
    /// </summary>
    public float BibTipX { get; private set; }

    public float BibTipY { get; private set; }

    /// <summary>是否有可用的 Bib 基座；只有带基座的建筑才按坡道对齐占地。</summary>
    public bool HasBib => BibFrames is { Count: > 0 } && BibTipY > 0f;

    /// <summary>
    /// 画布底边到本体最低一行不透明像素的距离（1 倍像素）。
    /// 原版作战实验室（84px）、海军船坞（79px）的画布下方留了大片空白，
    /// 若直接把画布底边压到占地南角，楼体会悬在半空；落地时要按这段留白把画布整体下移。
    /// </summary>
    public int GroundInsetY { get; private set; }

    /// <summary>常驻循环动画（ActiveAnim 系列），按登记顺序叠加。</summary>
    public List<BuildingAnimationSource> Animations { get; } = new();

    /// <summary>门下件（UnderDoorAnim）：画在本体之前，用来补齐大门处的透明洞。</summary>
    public BuildingAnimationSource? UnderDoorAnimation { get; set; }

    /// <summary>特写动画（SpecialAnim），例如精炼厂卸矿时才播放。</summary>
    public BuildingAnimationSource? SpecialAnimation { get; set; }

    /// <summary>
    /// 门动画在 Animations 里的下标（苏军战车工厂的 NAWEAP_A）：
    /// 平时停在首帧（门关），出厂单位时整段播一遍，开门-出车-关门。
    /// -1 表示这座楼没有门动画。
    /// </summary>
    public int DoorAnimationIndex { get; set; } = -1;

    /// <summary>画布顶部到第一行不透明像素的行数，血条与烟要贴着建筑本体。</summary>
    public int TopInset { get; private set; }

    /// <summary>
    /// 本体在画布里的横向偏心（像素）：正值表示美术重心偏向画布中心右侧。
    /// 原版建筑 SHP 的画布是按整栋楼连同动画部件一起铺开的，本体并不一定居中，
    /// 摆到地图上时要先把这个偏心抵消掉，楼才会正好压在自己的格子上。
    /// </summary>
    public float AnchorOffsetX { get; private set; }

    /// <summary>
    /// 精炼厂：GAREFN + GAREFNBB 基座 + GAREFNL1/2/3 钻机 + GAREFNOR 卸矿，
    /// 施工动画用 GAREFNMK。
    /// 素材名按 art.ini 的 NewTheater 规则换成当前剧场的版本：本体温带用 generic.mix 里的 gg*，
    /// 雪地用 snow.mix 里的 ga*；施工动画则是真正的剧场版本 gt* / ga* / gu*。
    /// </summary>
    public static BuildingArt Refinery(Ra2AssetLibrary library, char artLetter, char buildupLetter)
    {
        var art = Load(library, TheaterShp(library, "garefn", artLetter),
            TheaterShp(library, "garefnbb", artLetter),
            TheaterShp(library, "garefnmk", buildupLetter));

        // 三层钻机叠在一起同时转动，缺了它们精炼厂右下角就是一块空洞
        AddAnimation(art, library, TheaterShp(library, "garefnl1", artLetter), 0.20f);
        AddAnimation(art, library, TheaterShp(library, "garefnl2", artLetter), 0.20f);
        AddAnimation(art, library, TheaterShp(library, "garefnl3", artLetter), 0.20f);

        art.SpecialAnimation = TryAnimation(library, TheaterShp(library, "garefnor", artLetter), 0.20f);
        return art;
    }

    /// <summary>
    /// 电厂：GAPOWR 无基座。GAPOWR_A 的 16 个动画帧里前 8 帧是完好态、后 8 帧是受损态，
    /// 按「前半完好 / 后半受损」切分，完好的楼不会再闪出缺块掉板的帧。
    /// </summary>
    public static BuildingArt PowerPlant(Ra2AssetLibrary library, char artLetter, char buildupLetter)
    {
        var art = Load(library, TheaterShp(library, "gapowr", artLetter), null,
            TheaterShp(library, "gapowrmk", buildupLetter));
        AddAnimation(art, library, TheaterShp(library, "gapowr_a", artLetter), 0.22f,
            damagedSecondHalf: true);
        return art;
    }

    /// <summary>
    /// 战车工厂：GAWEAP + GAWEAPBB 基座 + GAWEAP_A 内部动画 + GAWEAP_B 门口动画，
    /// 门下件 GAWEAP_1 补大门内侧，施工动画 GAWEAPMK。
    /// </summary>
    public static BuildingArt WarFactory(Ra2AssetLibrary library, char artLetter, char buildupLetter)
    {
        var art = Load(library, TheaterShp(library, "gaweap", artLetter),
            TheaterShp(library, "gaweapbb", artLetter),
            TheaterShp(library, "gaweapmk", buildupLetter));
        AddAnimation(art, library, TheaterShp(library, "gaweap_a", artLetter), 0.20f,
            damagedSecondHalf: true);
        // 门口动画与门下件是一次性的开门/关门段，不能按前后半切分
        AddAnimation(art, library, TheaterShp(library, "gaweap_b", artLetter), 0.40f);
        art.UnderDoorAnimation = TryAnimation(library,
            TheaterShp(library, "gaweap_1", artLetter), 0.20f);
        return art;
    }

    /// <summary>兵营：GAPILE 无基座，GAPILE_A 的 32 帧前 16 帧完好、后 16 帧受损，施工动画 GAPILEMK。</summary>
    public static BuildingArt Barracks(Ra2AssetLibrary library, char artLetter, char buildupLetter)
    {
        var art = Load(library, TheaterShp(library, "gapile", artLetter), null,
            TheaterShp(library, "gapilemk", buildupLetter));
        AddAnimation(art, library, TheaterShp(library, "gapile_a", artLetter), 0.10f,
            damagedSecondHalf: true);
        return art;
    }

    /// <summary>
    /// 基地主建筑：盟军 GACNST / 苏军 NACNST 共用这套加载流程，由基地车展开而来，原版没有基座。
    /// 本体带一条吊臂循环动画（ActiveAnim，前半完好 / 后半受损）；
    /// 苏军那座还多一条常驻待机动画（IdleAnim=NACNST_C）。
    /// 施工动画是 xxxCNSTMK（58 / 62 帧，比别的楼长）。
    /// </summary>
    public static BuildingArt ConstructionYard(Ra2AssetLibrary library, char artLetter, char buildupLetter,
        string stem = "gacnst", string? idleStem = null)
    {
        var art = Load(library, TheaterShp(library, stem, artLetter), null,
            TheaterShp(library, stem + "mk", buildupLetter));
        AddAnimation(art, library, TheaterShp(library, stem + "_a", artLetter), 0.20f,
            damagedSecondHalf: true);

        if (idleStem is not null)
            AddAnimation(art, library, TheaterShp(library, idleStem, artLetter), 0.20f);

        return art;
    }

    /// <summary>
    /// 作战实验室：GATECH 本体 + GATECHMK 施工动画，
    /// 外加 art.ini 里 ActiveAnim=GATECH_A 的雷达/器械循环（Rate=250ms，12 帧一段）。
    /// </summary>
    public static BuildingArt BattleLab(Ra2AssetLibrary library, char artLetter, char buildupLetter)
    {
        var art = Load(library, TheaterShp(library, "gatech", artLetter), null,
            TheaterShp(library, "gatechmk", buildupLetter));
        AddAnimation(art, library, TheaterShp(library, "gatech_a", artLetter), 0.25f,
            damagedSecondHalf: true);
        return art;
    }

    /// <summary>
    /// 天气控制机（GAWEAT / Image=GAWETH）：本体 GGWETH + 施工动画 GAWETHMK。
    /// SuperAnim 的四段充能器械是分开的四个角，整段常驻反而突兀，充能状态改由 UI 面板表达。
    /// </summary>
    public static BuildingArt WeatherControl(Ra2AssetLibrary library, char artLetter, char buildupLetter)
        => Load(library, TheaterShp(library, "gaweth", artLetter), null,
            TheaterShp(library, "gawethmk", buildupLetter));

    /// <summary>
    /// 空军指挥部：GAAIRC 本体 + GAAIRCBB 基座 + GAAIRCMK 施工动画。
    /// art.ini 里挂了三条 ActiveAnim（雷达、两段机库门，都是 Rate=220ms）：
    /// GAAIRC_A 4 帧完好、GAAIRC_B 6 帧、GAAIRC_C 8 帧。
    /// </summary>
    public static BuildingArt Airfield(Ra2AssetLibrary library, char artLetter, char buildupLetter)
    {
        var art = Load(library, TheaterShp(library, "gaairc", artLetter),
            TheaterShp(library, "gaaircbb", artLetter),
            TheaterShp(library, "gaaircmk", buildupLetter));
        AddAnimation(art, library, TheaterShp(library, "gaairc_a", artLetter), 0.22f,
            damagedSecondHalf: true);
        AddAnimation(art, library, TheaterShp(library, "gaairc_b", artLetter), 0.22f,
            damagedSecondHalf: true);
        AddAnimation(art, library, TheaterShp(library, "gaairc_c", artLetter), 0.22f,
            damagedSecondHalf: true);
        return art;
    }

    /// <summary>
    /// 海军船坞：GAYARD 本体 + GAYARDMK 施工动画，外加 art.ini 里 IdleAnim=GAYARD_A 的
    /// 吊臂待机循环（60 帧 = 30 帧本体 + 30 帧影子，前 15 帧完好、后 15 帧受损，Rate=200ms）。
    /// </summary>
    public static BuildingArt NavalYard(Ra2AssetLibrary library, char artLetter, char buildupLetter)
    {
        var art = Load(library, TheaterShp(library, "gayard", artLetter), null,
            TheaterShp(library, "gayardmk", buildupLetter));
        AddAnimation(art, library, TheaterShp(library, "gayard_a", artLetter), 0.20f,
            damagedSecondHalf: true);
        return art;
    }

    /// <summary>
    /// 通用科技建筑：按素材名拼出 本体 / 可选 Bib 基座 / 施工动画，
    /// 可选再挂一条 ActiveAnim 循环（例如矿石精炼器的搅拌机、间谍卫星的雷达）。
    /// 包内缺少本体素材时返回 null，建造按钮退化成空槽，不影响整局加载。
    /// </summary>
    public static BuildingArt? TechBuilding(Ra2AssetLibrary library, string stem,
        char artLetter, char buildupLetter, bool bib = false, bool activeAnim = false, float rate = 0.2f,
        bool doorAnim = false, bool underDoor = false, bool activeAnimBehindBody = false,
        string? idleStem = null, bool activeAnimSecondHalfDamaged = false)
    {
        var name = TheaterShp(library, stem, artLetter);
        if (library.LoadShp(name) is null)
            return null;

        var art = Load(library, name,
            bib ? TheaterShp(library, stem + "bb", artLetter) : null,
            TheaterShp(library, stem + "mk", buildupLetter));

        if (activeAnim)
        {
            AddAnimation(art, library, TheaterShp(library, stem + "_a", artLetter), rate,
                behindBody: activeAnimBehindBody, damagedSecondHalf: activeAnimSecondHalfDamaged);

            // 门动画就是这条 ActiveAnim：记下它的下标，渲染层据此改成「出厂时播一次」
            if (doorAnim && art.Animations.Count > 0)
                art.DoorAnimationIndex = art.Animations.Count - 1;
        }

        // 门下件：驻车工厂大门内侧的暗部，垫在本体下面填掉门洞
        if (underDoor)
            art.UnderDoorAnimation = TryAnimation(library, TheaterShp(library, stem + "_1", artLetter), rate);

        // 待机动画（art.ini 的 IdleAnim）：维修厂吊臂这类一直循环的部件
        if (idleStem is not null)
            AddAnimation(art, library, TheaterShp(library, idleStem, artLetter), rate,
                damagedSecondHalf: activeAnimSecondHalfDamaged);

        return art;
    }

    /// <summary>
    /// 防御工事（碉堡、机枪塔、围墙）：只有本体帧与预烘阴影，没有循环动画；
    /// 碉堡有施工动画 GAPILLMK，机枪塔与围墙原版没有 Buildup，施工时退回逐层显露。
    /// 包内缺少该素材时返回 null，界面会退化成只有造价与空槽。
    /// </summary>
    public static BuildingArt? Defense(Ra2AssetLibrary library, string stem, char artLetter, char buildupLetter)
    {
        var name = TheaterShp(library, stem, artLetter);
        return library.LoadShp(name) is null
            ? null
            : Load(library, name, null, TheaterShp(library, stem + "mk", buildupLetter));
    }

    /// <summary>
    /// art.ini 的 NewTheater：把素材名的第二个字母换成剧场字母。
    /// 本体与施工动画用的字母不一样（本体是通用的 gg*，Buildup 是真正的剧场版 gt* / ga* / gu*），
    /// 所以由调用方分别传入。
    /// 个别建筑（例如围墙）没有剧场变体，目标文件缺失时退回原名，避免美术整个丢失。
    /// </summary>
    internal static string TheaterShp(Ra2AssetLibrary library, string stem, char theaterLetter)
    {
        if (stem.Length < 2)
            return stem + ".shp";

        var candidate = stem[0].ToString() + theaterLetter + stem.Substring(2);
        return (library.Contains(candidate + ".shp") ? candidate : stem) + ".shp";
    }

    /// <summary>取某个归属的贴图；第一次用到该归属才按它的阵营色生成，之后直接复用缓存。</summary>
    public BuildingTextures TexturesFor(int owner, Palette palette)
    {
        if (_textures.TryGetValue(owner, out var cached))
            return cached;

        var textures = new BuildingTextures
        {
            Frames = new Texture[Frames.Count],
        };

        for (var i = 0; i < textures.Frames.Length; i++)
            textures.Frames[i] = Blit(palette, CanvasWidth, CanvasHeight, Frames[i]);

        if (BibFrames is not null)
        {
            textures.BibFrames = new Texture?[BibFrames.Count];
            for (var i = 0; i < textures.BibFrames.Length; i++)
                textures.BibFrames[i] = Blit(palette, CanvasWidth, CanvasHeight, BibFrames[i]);
        }

        if (BuildupFrames is not null)
        {
            textures.BuildupFrames = new Texture[BuildupFrames.Count];
            for (var i = 0; i < textures.BuildupFrames.Length; i++)
                textures.BuildupFrames[i] = Blit(palette, CanvasWidth, CanvasHeight, BuildupFrames[i]);
        }

        foreach (var animation in Animations)
            textures.Animations.Add(animation.Build(palette, CanvasWidth, CanvasHeight));

        if (UnderDoorAnimation is not null)
            textures.UnderDoorAnimation = UnderDoorAnimation.Build(palette, CanvasWidth, CanvasHeight);

        if (SpecialAnimation is not null)
            textures.SpecialAnimation = SpecialAnimation.Build(palette, CanvasWidth, CanvasHeight);

        _textures[owner] = textures;
        return textures;
    }

    private static BuildingArt Load(Ra2AssetLibrary library, string bodyName, string? bibName, string? buildupName)
    {
        var shp = library.LoadShp(bodyName)
            ?? throw new InvalidDataException($"ra2.mix 中找不到 {bodyName}");

        var (body, shadows) = SplitFrames(shp);

        var art = new BuildingArt
        {
            CanvasWidth = shp.CanvasWidth,
            CanvasHeight = shp.CanvasHeight,
            Frames = body,
            TopInset = FindTopInset(shp.CanvasWidth, shp.CanvasHeight, body[0]),
            GroundInsetY = shp.CanvasHeight - FindBottomRow(body[0]),
            AnchorOffsetX = FindHorizontalBias(shp.CanvasWidth, body[0]),
        };

        art.Shadows = new Texture?[body.Count];
        for (var i = 0; i < body.Count && i < shadows.Count; i++)
            art.Shadows[i] = BuildShadowTexture(shp.CanvasWidth, shp.CanvasHeight, shadows[i]);

        if (bibName is not null && library.LoadShp(bibName) is { } bibShp)
        {
            var (bibBody, bibShadows) = SplitFrames(bibShp);

            art.BibFrames = bibBody;
            art.BibShadows = new Texture?[bibBody.Count];
            for (var i = 0; i < bibBody.Count && i < bibShadows.Count; i++)
                art.BibShadows[i] = BuildShadowTexture(bibShp.CanvasWidth, bibShp.CanvasHeight, bibShadows[i]);

            var (tipX, tipY) = FindBottomTip(bibBody[0]);
            art.BibTipX = tipX;
            art.BibTipY = tipY;
        }

        if (buildupName is not null && library.LoadShp(buildupName) is { } buildupShp
            && buildupShp.Frames.Count > 0)
        {
            var (buildupBody, buildupShadows) = SplitFrames(buildupShp);

            art.BuildupFrames = buildupBody;
            art.BuildupShadows = new Texture?[buildupBody.Count];
            for (var i = 0; i < buildupBody.Count && i < buildupShadows.Count; i++)
            {
                art.BuildupShadows[i] = BuildShadowTexture(
                    buildupShp.CanvasWidth, buildupShp.CanvasHeight, buildupShadows[i]);
            }

            // BuildShadowTexture 只是把非透明像素涂黑，拿 Buildup 末帧本体过一遍就得到整栋楼的剪影
            art.BuildupEndDark = BuildShadowTexture(
                buildupShp.CanvasWidth, buildupShp.CanvasHeight, buildupBody[^1]);
        }

        return art;
    }

#if NEX_BETA
    internal void BindAmbient(Ra2AssetLibrary library, IniFile art, string stem, char theater)
    {
        if(Animations.Count!=0 || art.GetSection(stem) is not {} section) return;
        var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var key in new[]{"IdleAnim","ActiveAnim","ActiveAnimTwo","ActiveAnimThree","ActiveAnimFour"})
        {
            var id=MediaRules.Field(section,key);
            if(id==null) continue;
            var rule=art.GetSection(id);
            var image=MediaRules.Field(rule,"Image")??id;
            var file=TheaterShp(library,image,theater);
            if(!seen.Add(file) || !library.Contains(file)) continue;
            var rate=Math.Clamp((rule?.ReadInt("Rate",100)??100)/1000f,0.04f,1f);
            AddAnimation(this,library,file,rate,damagedSecondHalf:MediaRules.Field(section,key+"Damaged")!=null);
        }
    }
#endif
    private static void AddAnimation(BuildingArt art, Ra2AssetLibrary library, string name,
        float rate, int healthyCount = int.MaxValue, bool switchOnDamage = true, bool behindBody = false,
        bool damagedSecondHalf = false)
    {
        var animation = TryAnimation(library, name, rate, healthyCount, switchOnDamage, behindBody,
            damagedSecondHalf);
        if (animation is not null)
            art.Animations.Add(animation);
    }

    internal static BuildingAnimationSource? TryAnimation(Ra2AssetLibrary library, string name,
        float rate, int healthyCount = int.MaxValue, bool switchOnDamage = true, bool behindBody = false,
        bool damagedSecondHalf = false)
    {
        var shp = library.LoadShp(name);
        if (shp is null || shp.Frames.Count == 0)
            return null;

        var (body, _) = SplitFrames(shp);

        // 原版建筑的 ActiveAnim 基本都是「前半段完好、后半段受损」两条循环烘在同一个 SHP 里
        // （art.ini 用 ActiveAnimDamaged 指到后半段）。整段循环会让完好的楼每隔一会儿
        // 闪出缺块、掉板的受损外观，所以按前后半切开：完好只播前半段，楼体受损后才播后半段。
        // 帧数太少（2~3 帧的部件动画）或一次性的门动画不能切，由调用方不传这个开关。
        var healthy = damagedSecondHalf && body.Count >= 4
            ? body.Count / 2
            : Math.Min(healthyCount, body.Count);
        return new BuildingAnimationSource(body, rate, healthy, switchOnDamage, behindBody);
    }

    /// <summary>
    /// 拆出本体帧与阴影帧。判断依据是后半段帧是否全为单色：阴影帧实测只有一种索引，
    /// 而本体帧颜色丰富；不满足这个特征的 SHP 当作全部是本体帧。
    /// </summary>
    private static (List<ShpFrame> Body, List<ShpFrame> Shadows) SplitFrames(ShpFile shp)
    {
        var all = shp.Frames;
        var half = all.Count / 2;

        var body = new List<ShpFrame>(all.Count);
        if (half <= 0 || !LooksLikeShadow(all, half))
        {
            for (var i = 0; i < all.Count; i++)
                body.Add(all[i]);

            return (body, new List<ShpFrame>());
        }

        var shadows = new List<ShpFrame>(half);
        for (var i = 0; i < half; i++)
        {
            body.Add(all[i]);
            shadows.Add(all[half + i]);
        }

        return (body, shadows);
    }

    private static bool LooksLikeShadow(IReadOnlyList<ShpFrame> frames, int start)
    {
        for (var i = start; i < frames.Count; i++)
        {
            var frame = frames[i];
            if (frame.Width == 0 || frame.Height == 0)
                continue;

            byte value = 0;
            foreach (var pixel in frame.Pixels)
            {
                if (pixel == 0)
                    continue;

                if (value == 0)
                {
                    value = pixel;
                    continue;
                }

                if (pixel != value)
                    return false;
            }
        }

        return true;
    }

    /// <summary>按调色板把一帧索引数据烘成整张画布的 RGBA 贴图。</summary>
    internal static Texture Blit(Palette palette, int canvasWidth, int canvasHeight, ShpFrame frame)
    {
        var rgba = palette.Blit(frame.Pixels, frame.Width, frame.Height,
            canvasWidth, canvasHeight, frame.X, frame.Y);

        return Texture.FromPixels(canvasWidth, canvasHeight, rgba);
    }

    /// <summary>
    /// 把阴影帧画成纯黑剪影（透明度留给绘制阶段控制）。
    /// 阴影帧的像素值是单色索引，绝不能走调色板，否则会变成蓝色残片。
    /// </summary>
    private static Texture? BuildShadowTexture(int canvasWidth, int canvasHeight, ShpFrame frame)
    {
        if (frame.Width == 0 || frame.Height == 0)
            return null;

        var rgba = new byte[canvasWidth * canvasHeight * 4];

        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                if (frame.Pixels[y * frame.Width + x] == 0)
                    continue;

                var targetX = frame.X + x;
                var targetY = frame.Y + y;
                if (targetX < 0 || targetY < 0 || targetX >= canvasWidth || targetY >= canvasHeight)
                    continue;

                rgba[(targetY * canvasWidth + targetX) * 4 + 3] = 255;
            }
        }

        return Texture.FromPixels(canvasWidth, canvasHeight, rgba);
    }

#if NEX_BETA
    // Some theaters store the entire building in SuperAnim and leave the body SHP blank.
    internal void SetPoseBounds(ShpFrame idle)
    {
        if(idle.Width<=0 || idle.Height<=0)return;
        TopInset=FindTopInset(CanvasWidth,CanvasHeight,idle);
        GroundInsetY=CanvasHeight-FindBottomRow(idle);
        AnchorOffsetX=FindHorizontalBias(CanvasWidth,idle);
    }
#endif

    /// <summary>画布顶部到第一行不透明像素的行数。透明度只取决于索引是否为 0，与调色板无关。</summary>
    private static int FindTopInset(int canvasWidth, int canvasHeight, ShpFrame frame)
    {
        for (var y = 0; y < canvasHeight; y++)
        {
            var localY = y - frame.Y;
            if (localY < 0 || localY >= frame.Height)
                continue;

            var row = localY * frame.Width;
            for (var x = 0; x < frame.Width; x++)
                if (frame.Pixels[row + x] != 0)
                    return y;
        }

        return 0;
    }

    /// <summary>一帧不透明像素的最低一行；整帧全透明时返回画布底边。</summary>
    private static int FindBottomRow(ShpFrame frame)
    {
        for (var y = frame.Height - 1; y >= 0; y--)
        {
            var row = y * frame.Width;
            for (var x = 0; x < frame.Width; x++)
                if (frame.Pixels[row + x] != 0)
                    return frame.Y + y;
        }

        return frame.Y;
    }

    /// <summary>本体横向重心相对画布中心的偏移：包围盒水平中心减去画布中心。</summary>
    private static float FindHorizontalBias(int canvasWidth, ShpFrame frame)
    {
        var left = int.MaxValue;
        var right = int.MinValue;

        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                if (frame.Pixels[y * frame.Width + x] == 0)
                    continue;

                var absoluteX = frame.X + x;
                if (absoluteX < left) left = absoluteX;
                if (absoluteX > right) right = absoluteX;
            }
        }

        if (right < 0)
            return 0f;

        return (left + right) / 2f - canvasWidth / 2f;
    }

    /// <summary>
    /// 一帧不透明像素的最底端尖点：最低那一行像素的横向中点与行坐标。
    /// 混凝土坡道在画面里收成一个尖角，这个尖角就是建筑与地面接触的位置。
    /// </summary>
    private static (float X, float Y) FindBottomTip(ShpFrame frame)
    {
        var bottom = int.MinValue;
        var left = int.MaxValue;
        var right = int.MinValue;

        for (var y = 0; y < frame.Height; y++)
        {
            for (var x = 0; x < frame.Width; x++)
            {
                if (frame.Pixels[y * frame.Width + x] == 0)
                    continue;

                var absoluteX = frame.X + x;
                var absoluteY = frame.Y + y;

                // 每找到更低的一行就重新收窄区间，最终只剩最底行的左右端点
                if (absoluteY > bottom)
                {
                    bottom = absoluteY;
                    left = absoluteX;
                    right = absoluteX;
                }
                else if (absoluteY == bottom)
                {
                    if (absoluteX < left) left = absoluteX;
                    if (absoluteX > right) right = absoluteX;
                }
            }
        }

        if (bottom < 0)
            return (0f, 0f);

        return ((left + right) / 2f, bottom);
    }
}
