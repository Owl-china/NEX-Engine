namespace Nex.Core;

/// <summary>
/// 可被攻击的目标（单位与建筑共用）：只要提供中心点、血量与受伤入口，
/// 战斗单位就不需要区分自己打的是兵还是楼。
/// </summary>
public interface IDamageable
{
    int Id { get; }

    /// <summary>单位类型或建筑类型，用于日志与选择逻辑。</summary>
    string Type { get; }

    int Owner { get; }

    /// <summary>目标在地图上的中心坐标（格），炮弹朝这里飞。</summary>
    float CenterX { get; }

    float CenterY { get; }

    float Hp { get; }

    float MaxHp { get; }

    bool IsDead { get; }

    void TakeDamage(float amount);

    /// <summary>恢复耐久（建筑维修用），不会超过上限。</summary>
    void Heal(float amount);
}
