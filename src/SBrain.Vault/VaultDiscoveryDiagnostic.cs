namespace SBrain.Vault;

public sealed record VaultDiscoveryDiagnostic(
    string Repository,
    string Folder,
    string? Field,
    string? Path,
    string Rule,
    string Message,
    string Code)
{
    public string RepositoryPath => Repository;
    public string FolderPath => Folder;
}
