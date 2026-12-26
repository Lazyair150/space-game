namespace AtbDuel.Characters;

/// <summary>
/// Stable identity of one player-owned character individual. This is distinct from the shared
/// RoleCoreDefinition it references and from the battle-local UnitId used by Authority.
/// </summary>
public readonly record struct CharacterInstanceId(string Value) : IConceptIdentity
{
    public ConceptKind Kind => ConceptKind.Character;

    public override string ToString() => Value;
}

/// <summary>
/// Persistent character individual: a unique identity and display name referencing a shared role
/// definition. Match roster slots reference this identity; they do not create another individual.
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
            or { PhysicalAttack: < 0 } or { MagicAttack: < 0 })
            throw new ArgumentException("Character instance profile contains invalid intrinsic values.", nameof(Profile));
        return this;
    }
}
