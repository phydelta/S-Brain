namespace SBrain.Vault;

public sealed class VaultStructureInspector
{
    private static readonly StringComparer PathComparer = StringComparer.Ordinal;

    private static readonly HashSet<string> AllowedRootEntries =
        new(PathComparer)
        {
            "vault.yaml",
            "index.md",
            "log.md",
            "schema",
            "wiki",
            "raw",
            ".kb"
        };

    public VaultStructureInspectionResult InspectRepository(string repositoryPath)
    {
        var discovery = new VaultDiscoverer().DiscoverRepository(repositoryPath);
        return Inspect(discovery);
    }

    public VaultStructureInspectionResult Inspect(VaultDiscoveryResult discovery)
    {
        ArgumentNullException.ThrowIfNull(discovery);

        var inspected = discovery.Vaults
            .Select(InspectSingle)
            .Where(result => result is not null)
            .Cast<InspectedVault>()
            .OrderBy(vault => vault.Name, PathComparer)
            .ThenBy(vault => vault.FolderPath, PathComparer)
            .ToArray();

        var diagnostics = discovery.Diagnostics
            .Concat(inspected.SelectMany(InspectDiagnostics))
            .OrderBy(diagnostic => diagnostic.Repository, PathComparer)
            .ThenBy(diagnostic => diagnostic.Folder, PathComparer)
            .ThenBy(diagnostic => diagnostic.Rule, PathComparer)
            .ThenBy(diagnostic => diagnostic.Path ?? string.Empty, PathComparer)
            .ThenBy(diagnostic => diagnostic.Code, PathComparer)
            .ToArray();

        return new VaultStructureInspectionResult
        {
            Vaults = inspected,
            Diagnostics = diagnostics
        };
    }

    public VaultStructureInspectionResult Inspect(IReadOnlyList<DiscoveredVault> vaults)
    {
        ArgumentNullException.ThrowIfNull(vaults);

        var inspected = vaults
            .Select(InspectSingle)
            .Where(result => result is not null)
            .Cast<InspectedVault>()
            .OrderBy(vault => vault.Name, PathComparer)
            .ThenBy(vault => vault.FolderPath, PathComparer)
            .ToArray();

        var diagnostics = inspected
            .SelectMany(InspectDiagnostics)
            .OrderBy(diagnostic => diagnostic.Repository, PathComparer)
            .ThenBy(diagnostic => diagnostic.Folder, PathComparer)
            .ThenBy(diagnostic => diagnostic.Rule, PathComparer)
            .ThenBy(diagnostic => diagnostic.Path ?? string.Empty, PathComparer)
            .ThenBy(diagnostic => diagnostic.Code, PathComparer)
            .ToArray();

        return new VaultStructureInspectionResult
        {
            Vaults = inspected,
            Diagnostics = diagnostics
        };
    }

    public VaultStructureInspectionResult Inspect(IEnumerable<DiscoveredVault> vaults)
    {
        ArgumentNullException.ThrowIfNull(vaults);
        return Inspect(vaults.ToArray());
    }

    public VaultStructureInspectionResult Inspect(DiscoveredVault vault)
    {
        ArgumentNullException.ThrowIfNull(vault);
        return Inspect([vault]);
    }

    public VaultStructureInspectionResult InspectVault(DiscoveredVault vault) =>
        Inspect(vault);

    private static InspectedVault? InspectSingle(DiscoveredVault vault)
    {
        if (string.IsNullOrWhiteSpace(vault.FolderPath) || !Directory.Exists(vault.FolderPath))
        {
            return null;
        }

        var missing = new List<string>();
        AddMissingFile(missing, vault.FolderPath, "index.md");
        AddMissingFile(missing, vault.FolderPath, "log.md");
        AddMissingFile(missing, vault.FolderPath, "schema/AGENTS.md");

        var unexpectedEntries = new List<string>();
        try
        {
            foreach (var entry in Directory.EnumerateFileSystemEntries(vault.FolderPath))
            {
                var name = Path.GetFileName(entry);
                if (!AllowedRootEntries.Contains(name))
                {
                    unexpectedEntries.Add(name);
                }
            }
        }
        catch (IOException)
        {
            // The vault is left out of the inspected results below by its caller.
        }
        catch (UnauthorizedAccessException)
        {
            // The vault is left out of the inspected results below by its caller.
        }

        return new InspectedVault(
            vault,
            missing
                .OrderBy(path => path, PathComparer)
                .ToArray(),
            unexpectedEntries
                .OrderBy(path => path, PathComparer)
                .ToArray());
    }

    private static void AddMissingFile(List<string> missing, string vaultPath, string relativePath)
    {
        var fullPath = Path.Combine(vaultPath, relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(fullPath))
        {
            missing.Add(relativePath);
        }
    }

    private static IEnumerable<VaultDiscoveryDiagnostic> InspectDiagnostics(InspectedVault inspected)
    {
        foreach (var missing in inspected.MissingRequiredPaths)
        {
            yield return new VaultDiscoveryDiagnostic(
                inspected.RepositoryPath,
                inspected.FolderPath,
                "structure",
                missing,
                "VAULT-001",
                $"Falta el fichero obligatorio '{missing}'.",
                "required-file-missing");
        }

        foreach (var unexpected in inspected.UnexpectedEntries)
        {
            yield return new VaultDiscoveryDiagnostic(
                inspected.RepositoryPath,
                inspected.FolderPath,
                "root",
                unexpected,
                "VAULT-002",
                $"La entrada raíz '{unexpected}' no está prevista.",
                "unexpected-entry");
        }
    }
}
