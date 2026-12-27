namespace SBrain.Vault;

public sealed record VaultValidationError(
    string Field,
    string Path,
    string Message,
    string Code)
{
    /// <summary>Línea del fichero, desde uno, si se conoce (UI-049).</summary>
    public int? Line { get; init; }
}
