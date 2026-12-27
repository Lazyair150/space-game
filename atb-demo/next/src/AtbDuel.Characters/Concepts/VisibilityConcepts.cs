namespace AtbDuel.Characters;

/// <summary>战斗开始时，单位的哪些武器身份对外公开。</summary>
public enum InitialWeaponVisibility
{
    /// <summary>当前武器公开；备用武器在规则揭示前保持隐藏。</summary>
    CurrentOnly = 0,

    /// <summary>当前武器和备用武器身份从战斗开始时就全部公开。</summary>
    All = 1,

    /// <summary>在揭示规则公开之前，两把武器的身份都不公开。</summary>
    None = 2,
}

/// <summary>
/// 环境概念：可见性。描述对局过程中如何公开武器身份信息：
/// 哪些武器槽在开始时公开、武器是否会在
/// 用于攻击时公开，以及切换武器是否会公开
/// 参与切换的武器身份。内核会将最终揭示状态保存在对局中，只有在
/// 发生揭示触发器时才查询该概念；随后投影层会对非拥有者
/// 视图和事件负载隐藏仍未揭示的身份。替换该概念可以改变信息公开
/// 规则，而无需修改内核流程、命令处理或投影代码。
/// </summary>
public sealed class VisibilityDefinition
{
    public VisibilityDefinition(
        string id,
        InitialWeaponVisibility initialWeapons = InitialWeaponVisibility.CurrentOnly,
        bool revealOnSwitch = true,
        bool revealOnUse = true)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new ArgumentException("Visibility id is required.", nameof(id));
        if (!Enum.IsDefined(initialWeapons))
            throw new ArgumentOutOfRangeException(
                nameof(initialWeapons),
                $"Unknown initial weapon visibility '{initialWeapons}'.");

        Id = id;
        InitialWeapons = initialWeapons;
        RevealOnSwitch = revealOnSwitch;
        RevealOnUse = revealOnUse;
    }

    public string Id { get; }

    /// <summary>战斗开始时公开可知的武器身份范围。</summary>
    public InitialWeaponVisibility InitialWeapons { get; }

    /// <summary>切换武器时是否公开切入和切出的武器身份。</summary>
    public bool RevealOnSwitch { get; }

    /// <summary>使用当前武器攻击时是否公开该武器身份。</summary>
    public bool RevealOnUse { get; }

    /// <summary>基线公开规则：当前武器公开、备用武器隐藏；使用和切换都会触发揭示。</summary>
    public static VisibilityDefinition Standard { get; } =
        new("standard", InitialWeaponVisibility.CurrentOnly, revealOnSwitch: true, revealOnUse: true);
}
