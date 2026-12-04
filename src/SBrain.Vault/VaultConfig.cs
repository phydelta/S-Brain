namespace SBrain.Vault;

public enum VaultWritePolicy
{
    Direct,
    Propose
}

public sealed record VaultPolicy(
    IReadOnlyDictionary<string, VaultWritePolicy> Operations,
    IReadOnlyDictionary<string, VaultWritePolicy> PageTypes);

public sealed record VaultLintException(
    string Rule,
    string Path,
    string? Item,
    string Reason);

public sealed record VaultLint(IReadOnlyList<VaultLintException> Exceptions);

public sealed record VaultConfig(
    int Version,
    string Language,
    string? Title,
    VaultPolicy? Policy,
    VaultLint? Lint);
