namespace AtbDuel.Characters;

/// <summary>
/// Identity kinds in the concept layer. Every individual has exactly one kind, and each kind
/// has its own typed identity struct (law L7: template ids, individual ids, seats and
/// match-local handles never share a type).
/// </summary>
public enum ConceptKind
{
    Character = 0,
    Weapon = 1,
    Armor = 2,
    Skill = 3,
    Module = 4,
}

/// <summary>
/// Five-facet metamodel, identity facet: a stable handle to one concrete individual.
/// Implemented by the typed identity structs (never by templates or context handles).
/// </summary>
public interface IConceptIdentity
{
    ConceptKind Kind { get; }

    string Value { get; }
}

/// <summary>
/// Five-facet metamodel, template facet: a read-only shared definition that describes what a
/// kind of thing is. Templates never hold runtime state and never enter a context (law L1/L3).
/// </summary>
public interface IConceptTemplate
{
    ConceptKind Kind { get; }

    string DefinitionId { get; }
}

/// <summary>
/// Typed handle to a concept individual. A handle carries identity only: it never copies
/// state or derived attributes across layers (law L3/L6).
/// </summary>
public readonly record struct ConceptRef(ConceptKind Kind, string InstanceId, string? DefinitionId = null)
{
    public static ConceptRef Of(IConceptIdentity identity, string? definitionId = null)
        => new(identity.Kind, identity.Value, definitionId);

    public override string ToString() => $"{Kind}:{InstanceId}";
}
