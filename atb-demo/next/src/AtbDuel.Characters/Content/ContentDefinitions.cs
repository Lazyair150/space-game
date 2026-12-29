namespace AtbDuel.Characters;

/// <summary>武器类别目录项。类别属于内容数据，不是内核常量。</summary>
/// <summary>
/// 武器类别的连招默认值。武器内容显式提供 hitCount / segmentMultipliers 时覆盖对应默认值；
/// 未提供时继承类别默认值。类别默认值只描述该类别武器的常见连招，不限制单件武器的自定义配置。
/// </summary>
public sealed record WeaponCategoryDefinition(
    string Id,
    string Name,
    string? Note = null,
    int? DefaultHitCount = null,
    IReadOnlyList<int>? DefaultSegmentMultipliersBasisPoints = null);

/// <summary>
/// 武器与技能等级共用的目标选择词汇。
/// 武器 Random 表示每个攻击段独立从当前存活合法目标中随机选一名；
/// 配合 HitCount 可形成多段随机分配，允许重复命中存活目标。
/// </summary>
public enum WeaponTargetMode
{
    Single = 0,
    Group = 1,
    Random = 2,
}

/// <summary>
/// 受影响阵营：Enemy/Ally 对应旧 TargetSide；Both 表示友伤或同时作用于双方的攻击形式。
/// 回复与增益技能通常取 Ally 并按需 AllowSelf；无差别范围伤害取 Both。
/// </summary>
public enum PatternAffectedSide
{
    Enemy = 0,
    Ally = 1,
    Both = 2,
}

/// <summary>
/// 射线阻拦规则，与 <see cref="PatternAffectedSide"/> 正交：
/// None 允许越过前排占位单位；FirstUnit 遇到首个活着的占位单位即截断射线，
/// 友军与冻结单位同样阻挡，尸体不挡刀。旧字段 CanSelectTargetsBehindUnits
/// 仅在加载与兼容投影时映射到该枚举。
/// </summary>
public enum PatternBlockerRule
{
    None = 0,
    FirstUnit = 1,
}

/// <summary>
/// 伤害通道词汇。Strike 和 Slash 是两种物理通道，由
/// 物理甲池抵扣；其余五种通道暂时复用 JAR 形状 ID（wood/fire/earth/
/// metal/water）作为元素通道集合，并由法术甲池抵扣。
/// 通道身份是稳定的数据键；名称及最终元素语义由内容定义。
/// </summary>
public enum DamageChannel
{
    Strike = 0,
    Slash = 1,
    Wood = 2,
    Fire = 3,
    Earth = 4,
    Metal = 5,
    Water = 6,
}

public enum ArmorLayer
{
    Physical = 0,
    Magic = 1,
}

public enum WeaponAttackKind
{
    Physical = 0,
    Magic = 1,
}

/// <summary>武器/技能攻击属性修正等级；各等级的实际基点系数由内容平衡表提供。</summary>
public enum AttackAttributeGrade
{
    S = 0,
    A = 1,
    B = 2,
    C = 3,
    D = 4,
    E = 5,
}

/// <summary>
/// 一个攻击属性等级到属性修正系数的映射。系数使用基点表示，
/// 与现有 AttributeCoefficientBasisPoints 使用同一数值尺度。
/// 具体映射由平衡阶段提供；架构代码不预设等级百分比。
/// </summary>
public sealed record AttackAttributeGradeDefinition(
    AttackAttributeGrade Grade,
    int AttributeCoefficientBasisPoints);

public static class DamageChannelRules
{
    /// <summary>抗性使用定点基点表示；10000 = 1.00（基线 k_c = 1）。</summary>
    public const int ResistanceScale = 10000;
    public const int BaselineResistance = ResistanceScale;
    public const int MaxChannelCount = 7;

    public static ArmorLayer LayerOf(DamageChannel channel)
        => channel is DamageChannel.Strike or DamageChannel.Slash
            ? ArmorLayer.Physical
            : ArmorLayer.Magic;

    public static bool IsPhysical(DamageChannel channel) => LayerOf(channel) == ArmorLayer.Physical;

    /// <summary>元素通道当前暂时锚定到 JAR 形状目录 ID。</summary>
    public static ShapeId? ShapeOf(DamageChannel channel) => channel switch
    {
        DamageChannel.Wood => new ShapeId("wood"),
        DamageChannel.Fire => new ShapeId("fire"),
        DamageChannel.Earth => new ShapeId("earth"),
        DamageChannel.Metal => new ShapeId("metal"),
        DamageChannel.Water => new ShapeId("water"),
        _ => null,
    };

    public static bool TryFromShape(ShapeId shape, out DamageChannel channel)
    {
        switch (shape.Value)
        {
            case "wood": channel = DamageChannel.Wood; return true;
            case "fire": channel = DamageChannel.Fire; return true;
            case "earth": channel = DamageChannel.Earth; return true;
            case "metal": channel = DamageChannel.Metal; return true;
            case "water": channel = DamageChannel.Water; return true;
            default: channel = default; return false;
        }
    }

    public static IReadOnlyList<DamageChannel> All { get; } =
    [
        DamageChannel.Strike,
        DamageChannel.Slash,
        DamageChannel.Wood,
        DamageChannel.Fire,
        DamageChannel.Earth,
        DamageChannel.Metal,
        DamageChannel.Water,
    ];

    public static int IndexOf(DamageChannel channel) => (int)channel;
}

/// <summary>武器每段伤害面板中的一项通道贡献。</summary>
public sealed record WeaponDamageComponent(DamageChannel Channel, int Amount);

/// <summary>防具提供的一项加算抗性，使用基点表示（1000 = +0.10）。</summary>
public sealed record ChannelResistance(DamageChannel Channel, int BonusBasisPoints);

/// <summary>
/// 防具定义：提供基础物理/法术甲池，以及各通道的 k_c 加成。
/// 一件防具只能覆盖一个层级（物理或法术）中的 1–3 个通道；
/// 同一件防具不能混合两个层级。
/// </summary>
public sealed record ArmorDefinition(
    string Id,
    string Name,
    int PhysicalArmor,
    int MagicArmor,
    IReadOnlyList<ChannelResistance>? ChannelResistances = null,
    string? Note = null) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Armor;

    public string DefinitionId => Id;

    public int BonusBasisPointsFor(DamageChannel channel)
    {
        if (ChannelResistances is null)
        {
            return 0;
        }

        var total = 0;
        foreach (var entry in ChannelResistances)
        {
            if (entry.Channel == channel)
            {
                total += entry.BonusBasisPoints;
            }
        }

        return total;
    }
}

/// <summary>
/// 静态武器模板只携带共享属性；具体且归属明确的
/// 武器是独立的 WeaponInstance 个体，并引用该模板。武器可以
/// 在不同阵容成员之间重复使用模板，也可以在同一角色的两个武器槽中重复使用模板。
/// <para>
/// 普通攻击语义：<see cref="TargetMode"/> 决定目标选择方式。
/// Single = 使用行动指定的单个目标；Group = 每段分别攻击射程内所有合法敌人；
/// Random = 每段从当前存活合法敌人中随机选择一名。
/// <see cref="HitCount"/> 是一次普攻产生的独立攻击段数。
/// Random 与 HitCount 组合时构成多段随机分配：每段重新建立候选集合，
/// 允许重复命中仍存活的目标；目标死亡后不再进入后续候选集合。
/// 射线阻挡由 <see cref="Blocker"/>（或旧兼容字段 <see cref="CanSelectTargetsBehindUnits"/>）声明，与受影响阵营正交：
/// FirstUnit 遇到首个活着的占位单位即截断射线，友军与冻结单位同样阻挡，尸体不挡刀；None 允许越过前排任意占位单位。
/// 该语义不从射程、AttackKind（物理/法术）或 TargetMode（单体/群体/随机）推断。
/// 每段伤害来自 <see cref="DamagePanel"/>：各通道分量之和构成基础伤害 B，
/// 并按 r_c = amount_c / B 的比例分配，再乘以持有者对应的物理或法术攻击
/// 及相应基点系数进行缩放。
/// </para>
/// </summary>
public sealed record WeaponDefinition(
    string Id,
    string Name,
    string Category,
    int HitCount,
    int Range,
    WeaponTargetMode TargetMode,
    int TickModifier,
    IReadOnlyList<WeaponDamageComponent>? DamagePanel = null,
    WeaponAttackKind AttackKind = WeaponAttackKind.Physical,
    int PhysicalCoefficientBasisPoints = 500,
    int MagicCoefficientBasisPoints = 0,
    string? Note = null,
    int SkillSlotCapacity = 1,
    IReadOnlyList<int>? SegmentMultipliersBasisPoints = null,
    bool HitCountInheritedFromCategory = false,
    bool SegmentMultipliersInheritedFromCategory = false,
    bool CanSelectTargetsBehindUnits = true,
    AttackAttributeGrade? AttributeGrade = null,
    int PatternWidth = 1,
    PatternAffectedSide? Affected = null,
    bool RequiresOccupant = true,
    bool CenterAnchored = false,
    PatternBlockerRule? Blocker = null) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Weapon;

    public string DefinitionId => Id;

    /// <summary>受影响阵营缺省推导为敌方，保证旧内容语义与旧回放不变。</summary>
    public PatternAffectedSide EffectiveAffected => Affected ?? PatternAffectedSide.Enemy;

    /// <summary>射线阻拦规则：显式 Blocker 优先，否则由旧字段 CanSelectTargetsBehindUnits 兼容映射。</summary>
    public PatternBlockerRule EffectiveBlocker
        => Blocker ?? (CanSelectTargetsBehindUnits ? PatternBlockerRule.None : PatternBlockerRule.FirstUnit);

    /// <summary>是否以中心格为锚：仅由内容显式声明，与宽度/受影响阵营/占位要求正交。</summary>
    public bool EffectiveCenterAnchored => CenterAnchored;

    /// <summary>每段连击倍率 μ（基点，10000 = 1.00）；null 表示所有倍率均为 1.00。</summary>
    public IReadOnlyList<int> SegmentMultipliers => SegmentMultipliersBasisPoints is { Count: > 0 }
        ? SegmentMultipliersBasisPoints
        : Enumerable.Repeat(10000, Math.Max(1, HitCount)).ToArray();

    /// <summary>每段伤害通道面板；null 在校验前会规范化为空面板。</summary>
    public IReadOnlyList<WeaponDamageComponent> Panel => DamagePanel ?? [];

    /// <summary>每段基础伤害 B：所有通道面板数值之和。</summary>
    public int BaseDamage
    {
        get
        {
            var total = 0;
            foreach (var component in Panel)
            {
                total += component.Amount;
            }

            return total;
        }
    }

    /// <summary>供投影和旧版显示使用的兼容性摘要：每段基础伤害。</summary>
    public int DamagePerHit => BaseDamage;
}

public enum SkillEffect
{
    Damage = 0,
    Heal = 1,
}

/// <summary>Physical or magic character attribute used to scale a skill's entire damage panel.</summary>
public enum SkillAttackKind
{
    Physical = 0,
    Magic = 1,
}

public enum SkillTargetSide
{
    Enemy = 0,
    Ally = 1,
}

/// <summary>
/// 技能中一个完整定义的效果等级（Lv.1/Lv.2/Lv.3）。每个等级都有自己的
/// 完整效果语义，以及激活该等级所需的最低 JAR 总量。不存在
/// 难度键、技能个体等级或按订单覆盖效果。射线阻挡由 <see cref="Blocker"/>（或旧兼容字段
/// <see cref="CanSelectTargetsBehindUnits"/>）按技能等级独立声明，与受影响阵营正交：
/// FirstUnit 遇到首个活着的占位单位即截断射线，友军与冻结单位同样阻挡，尸体不挡刀；None 允许穿过。
/// 它不由 Range、AttackKind 或 TargetMode 推断。
/// </summary>
public sealed record SkillPowerTierDefinition(
    int Level,
    int MinimumTotalJars,
    int Value,
    int MaxTargets,
    int Range,
    SkillEffect Effect,
    SkillTargetSide TargetSide,
    WeaponTargetMode TargetMode,
    bool AllowSelf,
    IReadOnlyList<SkillEffectComponent>? Effects = null,
    SkillAttackKind? AttackKind = null,
    int AttributeCoefficientBasisPoints = 0,
    int HitCount = 1,
    IReadOnlyList<int>? SegmentMultipliersBasisPoints = null,
    bool CanSelectTargetsBehindUnits = true,
    AttackAttributeGrade? AttributeGrade = null,
    int PatternWidth = 1,
    PatternAffectedSide? Affected = null,
    bool RequiresOccupant = true,
    bool CenterAnchored = false,
    PatternBlockerRule? Blocker = null)
{
    /// <summary>受影响阵营缺省由 TargetSide 推导，保证旧内容语义与旧回放不变。</summary>
    public PatternAffectedSide EffectiveAffected => Affected
        ?? (TargetSide == SkillTargetSide.Enemy ? PatternAffectedSide.Enemy : PatternAffectedSide.Ally);

    /// <summary>射线阻拦规则：显式 Blocker 优先，否则由旧字段 CanSelectTargetsBehindUnits 兼容映射。</summary>
    public PatternBlockerRule EffectiveBlocker
        => Blocker ?? (CanSelectTargetsBehindUnits ? PatternBlockerRule.None : PatternBlockerRule.FirstUnit);

    /// <summary>是否以中心格为锚：仅由内容显式声明，与宽度/受影响阵营/占位要求正交。</summary>
    public bool EffectiveCenterAnchored => CenterAnchored;

    /// <summary>
    /// 当前等级的规范效果列表。新内容应填写 <see cref="Effects"/>；旧版
    /// 单值等级会规范化为一个直接 HP 分量（正数表示伤害，负数表示治疗，
    /// 不指定通道），使内核统一使用 Effect[] 路径。
    /// </summary>
    public IReadOnlyList<SkillEffectComponent> EffectiveEffects => Effects is { Count: > 0 }
        ? Effects
        : [new SkillEffectComponent(null, Effect == SkillEffect.Heal ? -Value : Value)];

    public int SegmentMultiplier(int segmentIndex)
        => SegmentMultipliersBasisPoints is { Count: > 0 } values
            && segmentIndex >= 0 && segmentIndex < values.Count
                ? values[segmentIndex]
                : 10000;
}

/// <summary>
/// 一个统一效果条目：使用带符号的数值（正数为伤害，负数为治疗）。通道为 null
/// 表示直接 HP 模式（真实伤害或治疗）；非 null 通道会经过对应的
/// 甲池和 k_c 计算。这是内容侧与结算 Effect[] 模型对应的数据结构。
/// </summary>
public sealed record SkillEffectComponent(DamageChannel? Channel, int Amount);

/// <summary>
/// 共享技能模板。效果明确划分为三个等级（Lv.1、Lv.2、Lv.3），
/// JAR 阈值严格递增；具体 SkillInstance 个体拥有自己的订单槽，
/// 交付订单所配置的 JAR 总量决定触发的效果等级。
/// <para>
/// <see cref="ExclusiveRoleIds"/> 是角色专属技能唯一的归属约束入口：
/// null 或空列表表示通用技能，任何角色都可安装；非空列表表示
/// 允许安装该技能的角色模板（多个角色可以共享同一个专属技能）。
/// 只有 Character 类型的技能可以声明专属角色。
/// </para>
/// </summary>
public sealed record SkillDefinition(
    string Id,
    string Name,
    string Category,
    SkillKind Kind = SkillKind.Weapon,
    string? Note = null,
    IReadOnlyList<SkillPowerTierDefinition>? PowerTiers = null,
    IReadOnlyList<string>? ExclusiveRoleIds = null) : IConceptTemplate
{
    // SkillDefinition.Kind 表示安装类别（武器/角色），因此模板
    // 显式实现该属性，以区分两套词汇。
    ConceptKind IConceptTemplate.Kind => ConceptKind.Skill;

    public string DefinitionId => Id;
}

public enum ProducerOutputKind
{
    Liquid = 0,
    Jar = 1,
    EmptyJar = 2,
}

/// <summary>
/// 生产器模块定义。数值属于内容参数；具体机制负责生产器的
/// 累积、缓冲，以及向所属角色资源域交付资源。
/// </summary>
public sealed record ProducerModuleDefinition(
    string DefinitionId,
    int IntervalTicks,
    ProducerOutputKind OutputKind,
    int AmountPerCycle,
    int BufferCapacity,
    ShapeId? Shape,
    LiquidKind Liquid) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Module;
}

public enum WorkbenchSlot
{
    Main = 0,
    Secondary = 1,
}

/// <summary>工作台模块定义，对应安装在 Main/Secondary 槽位中的既有资源域工作台。</summary>
public sealed record WorkbenchModuleDefinition(
    string DefinitionId,
    WorkbenchSlot Slot,
    int JarCapacity,
    int LiquidCapacity,
    IReadOnlyList<ShapeId> MainShapes,
    IReadOnlyList<ShapeId> ExtraShapes,
    IReadOnlyList<LiquidKind> AcceptedLiquids,
    LiquidKind StoredLiquidType,
    int StoredLiquidCount) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Module;
}

public enum OrderType
{
    A = 0,
    B = 1,
}

public sealed record OrderRequirement(ShapeId Shape, LiquidKind Liquid, int Count);

/// <summary>
/// 角色资源域执行器使用的资源订单配方。当前规则下，订单
/// 个体属于一个具体 SkillInstance，并携带玩家配置的资源需求；
/// 此记录是传递给资源域后端的运行时配方实例（同时也是编辑器可提供的
/// 可选内容订单预设的数据形状）。
/// </summary>
public sealed record OrderModuleDefinition(
    string DefinitionId,
    OrderType Type,
    IReadOnlyList<OrderRequirement> Requirements) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Module;
}

/// <summary>
/// 一个角色模板的资源域本体参数及工厂默认模块模板。
/// 运行时模块个体会在编译阶段根据准备配置为每个单位创建；该模板
/// 不拥有运行时状态，也不拥有订单配置。
/// </summary>
public sealed record RoleWorldConstructDefinition(
    ShapeId Shape,
    LiquidKind Liquid,
    int ResourceZoneInitialCapacity,
    ProducerModuleDefinition Producer,
    WorkbenchModuleDefinition Workbench);

/// <summary>用于预填准备编辑器的工厂默认装配引用。</summary>
public sealed record RoleConstructDefaults(
    IReadOnlyList<string> ProducerIds,
    string WorkbenchId,
    string CurrentWeaponId,
    string ReserveWeaponId,
    IReadOnlyList<string>? ArmorIds = null);

/// <summary>
/// 角色模板：公开战斗卡属性、可选的内嵌资源世界参数，
/// 以及编辑器默认装配引用。角色未启用资源系统时，<see cref="World"/> 为 null；
/// 这是合法的角色形态，不代表字段缺失。角色模板不拥有任何角色
/// 个体、武器个体、技能、订单个体、模块运行时状态或资源库存。
/// </summary>
public sealed record RoleCoreDefinition(
    string Id,
    string Name,
    int MaxHp,
    int BaseTick,
    IReadOnlyList<string> WeaponCategories,
    RoleWorldConstructDefinition? World,
    string Persona,
    RoleConstructDefaults? Defaults = null,
    int SkillSlotCapacity = 1,
    int PhysicalAttack = 0,
    int MagicAttack = 0,
    int PhysicalArmor = 0,
    int MagicArmor = 0,
    IReadOnlyList<int>? ChannelResistanceBasisPoints = null) : IConceptTemplate
{
    public ConceptKind Kind => ConceptKind.Character;

    public string DefinitionId => Id;

    public ShapeId? Shape => World?.Shape;

    public LiquidKind? Liquid => World?.Liquid;

    public int? ResourceZoneInitialCapacity => World?.ResourceZoneInitialCapacity;
}

/// <summary>版本化内容包 v2（第二部分）：共享模板与目录。</summary>
public sealed record CharacterContentPack(
    string PackId,
    string Version,
    ShapeCatalog Shapes,
    IReadOnlyList<RoleCoreDefinition> Roles,
    IReadOnlyList<WeaponCategoryDefinition> WeaponCategories,
    IReadOnlyList<WeaponDefinition> Weapons,
    IReadOnlyList<SkillDefinition> Skills,
    IReadOnlyList<ProducerModuleDefinition>? ProducerLibrary = null,
    IReadOnlyList<WorkbenchModuleDefinition>? WorkbenchLibrary = null,
    IReadOnlyList<OrderModuleDefinition>? OrderLibrary = null,
    IReadOnlyList<ArmorDefinition>? ArmorLibrary = null,
    IReadOnlyList<AttackAttributeGradeDefinition>? AttackAttributeGrades = null);
