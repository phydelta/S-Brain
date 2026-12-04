namespace SBrain.Vault;

public sealed record InspectedVault(
    DiscoveredVault Vault,
    IReadOnlyList<string> MissingRequiredPaths,
    IReadOnlyList<string> UnexpectedEntries)
{
    public string Name => Vault.Name;
    public string RepositoryPath => Vault.RepositoryPath;
    public string FolderPath => Vault.FolderPath;
}
