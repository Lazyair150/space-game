namespace AtbDuel.Characters;

/// <summary>
/// 武器与技能共用的目标模式定义（G3）：内容层只维护这一份目标模式语义，
/// 由武器与技能等级各自投影而来，Authority 编译期据此单点生成内核
/// <c>TargetingPattern</c>。旧字段（TargetSide / CanSelectTargetsBehindUnits）
/// 只在此兼容入口读取一次，业务代码不再同时读取新旧字段。
/// </summary>
public sealed record TargetPatternDefinition(
    int Reach,
    int Width,
    PatternAffectedSide Affected,
    bool AllowSelf,
    PatternBlockerRule Blocker,
    bool RequiresOccupant,
    bool CenterAnchored,
    bool LegacyUnitSelection)
{
    /// <summary>旧内容兼容状态判定：未声明任何新形式字段时固化旧式单位选择路径。</summary>
    public static bool IsLegacyContentPattern(
        PatternAffectedSide? declaredAffected, int width, bool requiresOccupant, bool centerAnchored)
        => declaredAffected is null && width == 1 && requiresOccupant && !centerAnchored;

    public static TargetPatternDefinition FromWeapon(WeaponDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return new(
            definition.Range,
            definition.PatternWidth,
            definition.EffectiveAffected,
            AllowSelf: false,
            definition.EffectiveBlocker,
            definition.RequiresOccupant,
            definition.CenterAnchored,
            IsLegacyContentPattern(definition.Affected, definition.PatternWidth, definition.RequiresOccupant, definition.CenterAnchored));
    }

    public static TargetPatternDefinition FromSkillTier(SkillPowerTierDefinition tier)
    {
        ArgumentNullException.ThrowIfNull(tier);
        return new(
            tier.Range,
            tier.PatternWidth,
            tier.EffectiveAffected,
            tier.AllowSelf,
            tier.EffectiveBlocker,
            tier.RequiresOccupant,
            tier.CenterAnchored,
            IsLegacyContentPattern(tier.Affected, tier.PatternWidth, tier.RequiresOccupant, tier.CenterAnchored));
    }
}
