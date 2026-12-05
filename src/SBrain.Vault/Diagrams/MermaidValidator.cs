using System.Text.Json;

namespace SBrain.Vault;

public interface IMermaidValidator
{
    MermaidValidation Validate(string source);
}

public enum MermaidValidationStatus
{
    Valid,
    Invalid,
    TooLarge,
    TimedOut,
    Unavailable
}

public sealed record MermaidValidation(
    MermaidValidationStatus Status,
    string? Message = null,
    string? DiagramType = null,
    string? AccessibleTitle = null,
    string? AccessibleDescription = null);

public sealed record MermaidBlock(
    int Line,
    int Column,
    string Source,
    MermaidValidation Validation,
    string AccessibleTitle,
    string AccessibleDescription);

public static class MermaidEngine
{
    public const int DefaultMaxCharacters = 50_000;
    public static TimeSpan DefaultTimeout { get; } = TimeSpan.FromSeconds(5);
    public static string Version { get; } = ReadVersion();

    /// <summary>Reinspecciona todos los vaults suministrados si cambia la versión, sin escribir en ellos.</summary>
    public static IReadOnlyList<VaultPageCatalog> InspectAfterUpgrade(
        string? previousVersion, IEnumerable<VaultPages> vaults)
    {
        ArgumentNullException.ThrowIfNull(vaults);
        return previousVersion == Version ? [] : Array.AsReadOnly(vaults.Select(vault => vault.Inspect()).ToArray());
    }

    private static string ReadVersion()
    {
        using var manifest = typeof(MermaidEngine).Assembly.GetManifestResourceStream("SBrain.Mermaid.Package")
            ?? throw new InvalidOperationException("No se encuentra el manifiesto del motor Mermaid.");
        using var json = JsonDocument.Parse(manifest);
        return json.RootElement.GetProperty("dependencies").GetProperty("mermaid").GetString()
            ?? throw new InvalidOperationException("No se encuentra la versión fijada de Mermaid.");
    }
}
