using AtbDuel.ResourceWorld.Contracts;

namespace AtbDuel.V3Integration;

/// <summary>
/// Explicit compatibility gate for the embedded v3 runtime. Upgrading the referenced v3
/// assemblies without reviewing this pin must fail loudly instead of silently changing
/// embedded world behavior (v3 API version governance is surface-locked by v3 tests).
/// </summary>
public static class V3IntegrationCompatibility
{
    public const string SupportedV3ApiVersion = "1.0.0-preview.25";

    public static string CurrentV3ApiVersion => V3ApiVersion.Version;

    public static bool IsCompatible(string? v3ApiVersion)
        => string.Equals(v3ApiVersion, SupportedV3ApiVersion, StringComparison.Ordinal);

    public static void EnsureCompatible(string? v3ApiVersion)
    {
        if (!IsCompatible(v3ApiVersion))
        {
            throw new InvalidOperationException(
                $"V3 runtime API version '{v3ApiVersion ?? "(null)"}' is not supported by this integration; " +
                $"expected '{SupportedV3ApiVersion}'. Review the v3 contract/semantics before updating the pin.");
        }
    }

    public static void EnsureCurrentRuntimeCompatible() => EnsureCompatible(V3ApiVersion.Version);
}
