namespace AtbDuel.Characters;

/// <summary>Stable shape identity (content-level key; never an element or combat mechanic by itself).</summary>
public readonly record struct ShapeId(string Value)
{
    public override string ToString() => Value;
}

/// <summary>
/// Display/semantic metadata for a shape. Q1 (2026-12-16): the five built-in shapes are only
/// semantic labels (wood/fire/earth/metal/water); no derived mechanics may be attached to them.
/// </summary>
public sealed record ShapeDefinition(ShapeId Id, string Name, string Symbol, string Color);

/// <summary>
/// Versioned global shape catalog. Extending the catalog produces a new version; the catalog is
/// data/semantics only and imposes no relationship (generation/overcoming) between shapes.
/// </summary>
public sealed class ShapeCatalog
{
    public const int BuiltInVersion = 1;

    private readonly Dictionary<ShapeId, ShapeDefinition> _byId;
    private readonly Dictionary<ShapeId, int> _ordinals;

    private ShapeCatalog(int version, ShapeDefinition[] shapes)
    {
        Version = version;
        Shapes = Array.AsReadOnly(shapes);
        _byId = shapes.ToDictionary(s => s.Id);
        _ordinals = new Dictionary<ShapeId, int>(shapes.Length);
        for (var i = 0; i < shapes.Length; i++)
        {
            _ordinals[shapes[i].Id] = i + 1;
        }
    }

    public int Version { get; }

    public IReadOnlyList<ShapeDefinition> Shapes { get; }

    /// <summary>Built-in catalog: 木 / 火 / 土 / 金 / 水.</summary>
    public static ShapeCatalog Default { get; } = Create(BuiltInVersion,
    [
        new ShapeDefinition(new ShapeId("wood"), "木", "木", "#22c55e"),
        new ShapeDefinition(new ShapeId("fire"), "火", "火", "#ef4444"),
        new ShapeDefinition(new ShapeId("earth"), "土", "土", "#d97706"),
        new ShapeDefinition(new ShapeId("metal"), "金", "金", "#eab308"),
        new ShapeDefinition(new ShapeId("water"), "水", "水", "#3b82f6"),
    ]);

    public static ShapeCatalog Create(int version, IReadOnlyList<ShapeDefinition> shapes)
    {
        if (version < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(version), "Shape catalog version must be at least 1.");
        }

        if (shapes is null || shapes.Count == 0)
        {
            throw new ArgumentException("Shape catalog needs at least one shape.", nameof(shapes));
        }

        var seenIds = new HashSet<ShapeId>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var copy = new ShapeDefinition[shapes.Count];
        for (var i = 0; i < shapes.Count; i++)
        {
            var shape = shapes[i];
            if (shape is null)
            {
                throw new ArgumentException("Shape definition must not be null.", nameof(shapes));
            }

            if (string.IsNullOrWhiteSpace(shape.Id.Value))
            {
                throw new ArgumentException("Shape id is required.", nameof(shapes));
            }

            if (string.IsNullOrWhiteSpace(shape.Name))
            {
                throw new ArgumentException("Shape name is required.", nameof(shapes));
            }

            if (!seenIds.Add(shape.Id))
            {
                throw new ArgumentException("Duplicate shape id: " + shape.Id, nameof(shapes));
            }

            if (!seenNames.Add(shape.Name))
            {
                throw new ArgumentException("Duplicate shape name: " + shape.Name, nameof(shapes));
            }

            copy[i] = shape;
        }

        return new ShapeCatalog(version, copy);
    }

    /// <summary>Catalog extension is a versioned data change, never a code-level rule.</summary>
    public ShapeCatalog WithAdditional(ShapeDefinition shape)
    {
        if (shape is null)
        {
            throw new ArgumentNullException(nameof(shape));
        }

        return Create(Version + 1, [.. Shapes, shape]);
    }

    public bool Contains(ShapeId id) => _byId.ContainsKey(id);

    public bool TryGet(ShapeId id, out ShapeDefinition shape) => _byId.TryGetValue(id, out shape!);

    public ShapeDefinition Get(ShapeId id) =>
        _byId.TryGetValue(id, out var shape)
            ? shape
            : throw new ArgumentException("Unknown shape id: " + id, nameof(id));

    /// <summary>1-based stable ordinal of the shape in this catalog version (backend mapping only).</summary>
    public int OrdinalOf(ShapeId id) =>
        _ordinals.TryGetValue(id, out var ordinal)
            ? ordinal
            : throw new ArgumentException("Unknown shape id: " + id, nameof(id));
}
