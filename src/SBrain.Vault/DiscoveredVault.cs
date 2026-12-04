namespace SBrain.Vault;

public sealed record DiscoveredVault(
    string Name,
    string RepositoryPath,
    string FolderPath,
    VaultConfig Config);
