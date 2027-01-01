using System;

namespace Nex.Core;

/// <summary>地图上的建筑：占据一组菱形格，矩形的左上角为 (X, Y)。</summary>
public sealed class Structure : IDamageable
{
    public Structure(int id, string type, int owner, int x, int y, int width, int height, float maxHp)
    {
        Id = id;
        Type = type;
        Owner = owner;
        X = x;
        Y = y;
        Width = width;
        Height = height;
        MaxHp = maxHp;
        Hp = maxHp;
    }

    public int Id { get; }

    public string Type { get; }

    public int Owner { get; private set; }
#if NEX_BETA
    public bool PrimaryExit { get; internal set; }
#endif

    /// <summary>
    /// 工程师进入敌方建筑后转移归属。集结点属于原主人，一并清掉；
    /// 生产队列与维修状态由世界层处理。
    /// </summary>
    public void Capture(int owner)
    {
        Owner = owner;
        HasRally = false;
#if NEX_BETA
        PrimaryExit = false;
        LastAim = -100;
#endif
        RallyX = 0f;
        RallyY = 0f;
        // 易主后充能作废，新主人要从零开始
        SuperWeaponCharge = 0f;
    }

    public int X { get; }

    public int Y { get; }

    public int Width { get; }

    public int Height { get; }

    public float MaxHp { get; private set; }
#if NEX_BETA
    internal int? MissionArmor {get;private set;}
    private System.Collections.Generic.IReadOnlyDictionary<string,WarheadRule>? missionHeads;
    public void ConfigureMissionSite(int strength,string? armor,
        System.Collections.Generic.IReadOnlyDictionary<string,WarheadRule> overrides)
    {
        if(strength>0){Hp=MaxHp=strength;}
        if(armor!=null && BattleRules.Active is {} rules)
            MissionArmor=rules.Row("NexUnitArmor").Int(armor,GameWorld.ArmorFor(this),1,UnitRules.ArmorCount);
        missionHeads=overrides;
    }
    internal WarheadRule MissionHead(WarheadRule fallback)=>
        missionHeads!=null && missionHeads.TryGetValue(fallback.Name,out var rule)?rule:fallback;
#endif

    public float Hp { get; private set; }

    /// <summary>施工进度（0~1），1 表示已完工。</summary>
    public float BuildProgress { get; private set; } = 1f;
#if NEX_BETA
    // 仅标记侧栏成品的实际落地时刻，渲染和拾取共用。与施工、打包和通电无关。
    public float? SidebarPlacedAt { get; internal set; }
    internal float DeploymentIntegrity { get; private set; } = 1f;
    internal void InheritDeploymentHealth(float ratio)
    {
        DeploymentIntegrity = Math.Clamp(ratio, 0f, 1f);
        Hp *= DeploymentIntegrity;
    }
#endif

    /// <summary>
    /// 施工总时长（秒）。放置时从建筑目录抄一份；
    /// 基地车展开出来的主建筑会改成建造动画的长度，让 Buildup 播完正好完工。
    /// </summary>
    public float BuildSeconds { get; private set; } = 20f;

#if NEX_BETA
    public bool IsUnderConstruction => BuildProgress < 1f || CommissionLeft > 0;
    public float CommissionLeft { get; internal set; }
    internal int GrantedValue { get; set; }
    public int CommissionCost { get; internal set; } = -1;
    public bool SiteHeld { get; internal set; }
    public bool FactoryHeld { get; internal set; }
    public bool Isolated { get; internal set; }
    public bool Shed { get; internal set; }
    public bool Disconnected => Isolated || Shed;
    public int CircuitPriority { get; internal set; } = 1;
    public bool Upgraded { get; internal set; }
    public float UpgradeLeft { get; internal set; }
    public int PreviousOwner { get; internal set; } = -1;
#else
    public bool IsUnderConstruction => BuildProgress < 1f;
#endif

    /// <summary>正在打包回基地车：施工进度反向走到 0，走完由世界层换成基地车。</summary>
    public bool IsPacking { get; private set; }

    /// <summary>打包完成后基地车要开去的格子。</summary>
    public float PackTargetX { get; private set; }

    public float PackTargetY { get; private set; }

    public float CenterX => X + Width / 2f;

    public float CenterY => Y + Height / 2f;

    public bool IsDead => Hp <= 0f;

    /// <summary>
    /// 超级武器充能进度（0~1）。只对天气控制机一类带 SuperWeapon 的建筑有意义，
    /// 建成后由世界层按电力状态推进，释放一次后清零重新充能。
    /// </summary>
    // Avoid loss of whole frames when summing 600 seconds of small deltas.
    private double _charge;
    public float SuperWeaponCharge { get => (float)_charge; private set=>_charge=value; }
#if NEX_BETA
    internal void CopyCharge(Structure reference) => _charge=reference._charge;
#endif

    /// <summary>超级武器是否已经充能完毕、可以释放。</summary>
    public bool IsSuperWeaponReady => SuperWeaponCharge >= 1f;

    /// <summary>推进超级武器充能，超出 1 后停在 1。</summary>
    public void AdvanceSuperWeapon(float amount)
        => _charge = Math.Min(1d, _charge + amount);

    /// <summary>释放后清空充能，重新开始计时。</summary>
    public void ResetSuperWeapon() => SuperWeaponCharge = 0f;

    /// <summary>防御建筑的射击冷却（秒），归零后才能再打一发；非防御建筑不使用。</summary>
    public float DefenseCooldown { get; set; }
#if NEX_BETA
    public float AimX { get; internal set; }
    public float AimY { get; internal set; }
    public float LastAim { get; internal set; } = -100;
#endif

    /// <summary>铁幕护盾生效期间免疫一切伤害。</summary>
    public bool IsInvulnerable { get; set; }

    /// <summary>是否已设置生产集结点（用右键给工厂指定出厂后要走到的位置）。</summary>
    public bool HasRally { get; private set; }

    /// <summary>集结点（地图格坐标，可为小数）。仅 HasRally 为 true 时有效。</summary>
    public float RallyX { get; private set; }

    public float RallyY { get; private set; }

    public bool Contains(int tx, int ty) => tx >= X && tx < X + Width && ty >= Y && ty < Y + Height;

    /// <summary>
    /// 是否带门口格：精炼厂与战争工厂占地最右下角那一格是门口，
    /// 建筑本体在这一格上画了混凝土坡道，载具与步兵可以从这里进出。
    /// </summary>
    public bool HasDoor
    {
        get
        {
#if NEX_BETA
            // β：苏军战争工厂的正门也在这里登记，单位才能从大门里开出来
            return Type == BuildingCatalog.Refinery || Type == BuildingCatalog.WarFactory
                || Type == BuildingCatalog.SovietWarFactory;
#else
            return Type == BuildingCatalog.Refinery || Type == BuildingCatalog.WarFactory;
#endif
        }
    }

    /// <summary>门口格横坐标（占地最右列）。</summary>
    public int DoorX => X + Width - 1;

    /// <summary>门口格纵坐标（占地最下行）。</summary>
    public int DoorY => Y + Height - 1;

    /// <summary>该格是否是本建筑的门口格。</summary>
    public bool IsDoorCell(int tx, int ty) => HasDoor && tx == DoorX && ty == DoorY;

    /// <summary>设置集结点：之后出厂的单位会主动走到这里，而不是停在厂房下方。</summary>
    public void SetRally(float x, float y)
    {
        HasRally = true;
        RallyX = x;
        RallyY = y;
    }

    /// <summary>开工：耐久只先给一成，施工期间随进度回升，被打掉的部分不会自动复原。</summary>
    public void BeginConstruction()
    {
        BuildProgress = 0f;
        Hp = MaxHp * 0.1f;
    }

    /// <summary>改施工总时长：基地车展开时用建造动画的长度当工期，而不是建筑目录里的正常工期。</summary>
    public void SetBuildSeconds(float seconds) => BuildSeconds = MathF.Max(0.01f, seconds);

    /// <summary>
    /// 施工动画的起步偏移（秒）：基地车展开时跳过 Buildup 开头那段静止等待，
    /// 动画仍按原速播放，只是从更靠后的帧开始。
    /// </summary>
    public float BuildupSkipSeconds { get; private set; }

    public void SetBuildupSkipSeconds(float seconds) => BuildupSkipSeconds = MathF.Max(0f, seconds);

    /// <summary>
    /// 开始打包：从完工状态倒放建造动画。seconds 是倒放一遍的时长，
    /// target 是打包完成后基地车要开去的格子。
    /// </summary>
    public void BeginPacking(float seconds, float targetX, float targetY)
    {
        IsPacking = true;
        BuildSeconds = MathF.Max(0.01f, seconds);
        // 打包要倒放整段动画，把展开时跳过的开头补回来
        BuildupSkipSeconds = 0f;
        PackTargetX = targetX;
        PackTargetY = targetY;
    }

    /// <summary>倒放打包动画：施工进度往回退，退到 0 表示打包完成。</summary>
    public bool AdvancePacking(float delta)
    {
        if (!IsPacking)
            return false;

        BuildProgress = MathF.Max(0f, BuildProgress - delta / MathF.Max(0.01f, BuildSeconds));
        return BuildProgress <= 0f;
    }

    /// <summary>推进施工。progressDelta 之外的耐久恢复按总耐久的 90% 分摊到整个工期。</summary>
    public void AdvanceConstruction(float delta, float totalSeconds)
    {
        if (!IsUnderConstruction)
            return;

        var previous = BuildProgress;
        BuildProgress = MathF.Min(1f, BuildProgress + delta / MathF.Max(0.01f, totalSeconds));

#if NEX_BETA
        // 按已建比例重新计算耐久上限，保留施工期间尚未修复的伤害。
        if (DeploymentIntegrity < 1f || BattleRules.Active?.Options.Has("KeepConstructionDamage",true) != false)
        {
            float constructionHp = MaxHp * DeploymentIntegrity;
            float missing = Math.Max(0f, constructionHp * (.1f + .9f * previous) - Hp);
            Hp = Math.Clamp(constructionHp * (.1f + .9f * BuildProgress) - missing, 0f, MaxHp);
            return;
        }
#endif
        Hp = MathF.Min(MaxHp, Hp + MaxHp * (BuildProgress - previous) * 0.9f);

        // 完工那一刻补满，之后才计入电力与生产
        if (!IsUnderConstruction)
            Hp = MaxHp;
    }

    /// <summary>恢复耐久（维修逐帧调用），不会超过上限。</summary>
    public void Heal(float amount)
    {
        if (IsDead)
            return;

        Hp = MathF.Min(MaxHp, Hp + amount);
    }

    /// <summary>建筑不播放死亡动画，血量归零即判定摧毁。</summary>
    public void TakeDamage(float amount)
    {
        if (IsDead || IsInvulnerable)
            return;

        Hp -= amount;
        if (Hp < 0f)
            Hp = 0f;
    }
}
