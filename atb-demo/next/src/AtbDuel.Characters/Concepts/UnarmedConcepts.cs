namespace AtbDuel.Characters;

/// <summary>
/// 战斗单位没有当前武器时，在徒手能力规则下应如何行动。
/// NoAttack 会让武器缺席真正生效：普通攻击行动
/// 将被判定为非法，而不是静默回退到虚构武器。
/// </summary>
public enum UnarmedMode
{
    NoAttack = 0,
    BasicStrike = 1,
}

/// <summary>
/// 环境/规则概念：单位没有当前武器时授予的徒手攻击能力。
/// 替换该概念即可改变徒手战斗规则，而无需添加
/// 隐藏武器个体或修改内核行动管线。
/// </summary>
public sealed record UnarmedDefinition
{
    public UnarmedDefinition(
        string id,
        UnarmedMode mode,
        int damagePerHit = 1,
        int range = 1,
        int hitCount = 1)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Unarmed concept id is required.", nameof(id));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), "Unknown unarmed mode.");
        if (damagePerHit < 0 || range < 0 || hitCount < 1)
            throw new ArgumentOutOfRangeException(nameof(damagePerHit), "Unarmed strike parameters are invalid.");

        Id = id;
        Mode = mode;
        DamagePerHit = mode == UnarmedMode.BasicStrike ? damagePerHit : 0;
        Range = mode == UnarmedMode.BasicStrike ? range : 0;
        HitCount = mode == UnarmedMode.BasicStrike ? hitCount : 0;
    }

    public string Id { get; }
    public UnarmedMode Mode { get; }
    public int DamagePerHit { get; }
    public int Range { get; }
    public int HitCount { get; }

    public static UnarmedDefinition Standard { get; } = new("unarmed-basic", UnarmedMode.BasicStrike, 1, 1, 1);

    /// <summary>不授予徒手能力：未装备武器的单位不能执行普通攻击。</summary>
    public static UnarmedDefinition None { get; } = new("unarmed-none", UnarmedMode.NoAttack);

    public string Signature => $"{Id}:{Mode}:{DamagePerHit}:{Range}:{HitCount}";
}
