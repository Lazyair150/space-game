using AtbDuel.Characters;
using AtbDuel.Kernel;

namespace AtbDuel.Authority;

/// <summary>
/// Single compilation point from the public visibility environment concept to the kernel's
/// internal visibility layout. Kernel flow only reads the compiled layout, never the public model.
/// </summary>
internal static class VisibilityCompiler
{
    public static VisibilityLayout ToKernel(VisibilityDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var (currentRevealed, reserveRevealed) = definition.InitialWeapons switch
        {
            InitialWeaponVisibility.CurrentOnly => (true, false),
            InitialWeaponVisibility.All => (true, true),
            InitialWeaponVisibility.None => (false, false),
            _ => throw new ArgumentOutOfRangeException(
                nameof(definition),
                "Unknown initial weapon visibility."),
        };
        return new VisibilityLayout(
            definition.Id,
            currentRevealed,
            reserveRevealed,
            definition.RevealOnSwitch,
            definition.RevealOnUse);
    }
}
