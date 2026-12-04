namespace SBrain.Vault;

public sealed record VaultStructureInspectionResult
{
    public IReadOnlyList<InspectedVault> Vaults { get; init; } = [];
    public IReadOnlyList<VaultDiscoveryDiagnostic> Diagnostics { get; init; } = [];
    public IReadOnlyList<InspectedVault> InspectedVaults => Vaults;
    public IReadOnlyList<InspectedVault> Structures => Vaults;
}
