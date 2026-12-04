namespace SBrain.Vault;

public sealed record VaultDiscoveryResult
{
    public IReadOnlyList<DiscoveredVault> Vaults { get; init; } = [];
    public IReadOnlyList<VaultDiscoveryDiagnostic> Diagnostics { get; init; } = [];
    public IReadOnlyList<DiscoveredVault> ValidVaults => Vaults;
}
