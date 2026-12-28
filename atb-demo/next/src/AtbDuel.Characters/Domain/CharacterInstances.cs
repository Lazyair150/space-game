namespace AtbDuel.Characters;

/// <summary>
/// 一个玩家所拥有角色个体的稳定身份。它不同于所引用的共享
/// RoleCoreDefinition，也不同于 Authority 在单场战斗中使用的 UnitId。
/// </summary>
public readonly record struct CharacterInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Character;

    public override string ToString() => Value;
}

/// <summary>
/// 可持久化的角色个体：以唯一身份和显示名称引用共享角色模板。
/// 对局阵容槽位只引用该个体身份，不会因此创建新的角色个体。
/// </summary>
public sealed record CharacterInstance(
    CharacterInstanceId Id,
    string RoleDefinitionId,
    string Name,
    CharacterInstanceProfile? Profile = null)
{
    public CharacterInstance Validate()
    {
        if (string.IsNullOrWhiteSpace(Id.Value))
            throw new ArgumentException("Character instance identity is required.", nameof(Id));
        if (string.IsNullOrWhiteSpace(RoleDefinitionId))
            throw new ArgumentException("Character role definition identity is required.", nameof(RoleDefinitionId));
        if (string.IsNullOrWhiteSpace(Name) || Name.Length > 48)
            throw new ArgumentException("Character name must contain 1 to 48 characters.", nameof(Name));
        if (Profile is { MaxHp: <= 0 } or { BaseTick: <= 0 } or { SkillSlotCapacity: < 0 }
            or { PhysicalAttack: < 0 } or { MagicAttack: < 0 }
            or { PhysicalArmor: < 0 } or { MagicArmor: < 0 })
            throw new ArgumentException("Character instance profile contains invalid intrinsic values.", nameof(Profile));
        if (Profile?.ChannelResistanceBasisPoints is { } resistances
            && (resistances.Count != DamageChannelRules.MaxChannelCount || resistances.Any(value => value <= 0)))
            throw new ArgumentException("Character instance channel resistance profile is invalid.", nameof(Profile));
        return this;
    }
}
