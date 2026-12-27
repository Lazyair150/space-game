namespace AtbDuel.Characters;

/// <summary>已结算的伤害事件如何作用于甲池和真实 HP。</summary>
public enum SettlementMode
{
    /// <summary>标准规则：先计算通道抗性，再依次由甲池吸收，溢出部分扣减真实 HP。</summary>
    ArmorAbsorption = 0,

    /// <summary>直接 HP 规则：所有通道伤害均绕过护甲和抗性，直接作用于真实 HP。</summary>
    DirectHp = 1,
}

/// <summary>
/// 规则策略概念：伤害结算。内核通过已编译策略处理武器和技能效果；
/// 替换该概念即可改变伤害落地方式，而无需
/// 修改行动定义或结算流程。
/// </summary>
public sealed class SettlementDefinition
{
    public SettlementDefinition(string id, SettlementMode mode)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Settlement id is required.", nameof(id));
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), $"Unknown settlement mode '{mode}'.");

        Id = id;
        Mode = mode;
    }

    public string Id { get; }
    public SettlementMode Mode { get; }

    public static SettlementDefinition Standard { get; } = new("armor-absorption", SettlementMode.ArmorAbsorption);

    public static SettlementDefinition DirectHp { get; } = new("direct-hp", SettlementMode.DirectHp);
}
