#if NEX_BETA
namespace Nex.Core;

/// <summary>
/// 强制攻击地面时的落点：只提供一个位置，没有血量，也不会被打死。
/// 单位对它开火走的是原来的攻击状态机，炮弹落到这一格炸开，
/// 用于 Ctrl + 左键的强制开火（包括对友军与空地）。
/// </summary>
public sealed class GroundTarget : IDamageable
{
    // 地面目标没有真实编号，用负数避开单位与建筑的 Id，方便日志区分
    private static int _nextId = -1;

    public GroundTarget(float centerX, float centerY)
    {
        CenterX = centerX;
        CenterY = centerY;
        Id = _nextId--;
    }

    public int Id { get; }

    public string Type => "ground";

    /// <summary>不属于任何一方，这样友军单位也能被强制攻击而不触发误伤以外的逻辑。</summary>
    public int Owner => -1;

    public float CenterX { get; }

    public float CenterY { get; }

    public float Hp => 0f;

    public float MaxHp => 0f;

    /// <summary>永远不算阵亡：一旦判死，单位打完一炮就会自行收手。</summary>
    public bool IsDead => false;

    public void TakeDamage(float amount)
    {
        // 地面不吃伤害
    }

    public void Heal(float amount)
    {
        // 地面不吃治疗
    }
}
#endif
