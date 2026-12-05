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
        var inspected = Inspect(discovery);
        if (!Directory.Exists(repositoryPath))
        {
            return inspected;
        }

        var diagnostics = inspected.Diagnostics.ToList();
        CheckRepositoryFile(VaultFiles.Ignore, "VAULT-005", "gitignore-missing", VaultFiles.HasIgnoreRule);
        CheckRepositoryFile(".gitattributes", "BIN-005", "gitattributes-missing",
            bytes => bytes is not null && SourcePaths.HasAttributes(System.Text.Encoding.UTF8.GetString(bytes)));
        return new VaultStructureInspectionResult
        {
            Vaults = inspected.Vaults,
            Diagnostics = diagnostics.OrderBy(diagnostic => diagnostic.Folder, PathComparer)
                .ThenBy(diagnostic => diagnostic.Rule, PathComparer)
                .ThenBy(diagnostic => diagnostic.Path, PathComparer)
                .ThenBy(diagnostic => diagnostic.Code, PathComparer).ToArray()
        };

        void CheckRepositoryFile(string path, string rule, string code, Func<byte[]?, bool> isValid)
        {
            try
            {
                if (!isValid(VaultFiles.Read(repositoryPath, path)))
                {
                    diagnostics.Add(new(repositoryPath, repositoryPath, "repository", path, rule,
                        $"Faltan las reglas obligatorias de '{path}'.", code));
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(new(repositoryPath, repositoryPath, "repository", path, rule,
                    $"No se pudo comprobar '{path}': {error.Message}", "check-failed"));
            }
        }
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

        foreach (var diagnostic in InspectGeneratedFiles(inspected))
        {
            yield return diagnostic;
        }
    }

    private static IReadOnlyList<VaultDiscoveryDiagnostic> InspectGeneratedFiles(InspectedVault inspected)
    {
        var diagnostics = new List<VaultDiscoveryDiagnostic>();
        Check(VaultFiles.Index, "IDX-009", () =>
        {
            if (VaultFiles.Read(inspected.FolderPath, VaultFiles.Index) is { } index &&
                !index.AsSpan().SequenceEqual(VaultIndex.Generate(inspected.Vault)))
            {
                Add(VaultFiles.Index, "IDX-009", "index-stale", "index.md no coincide con el catálogo actual.");
            }
        });
        Check(VaultFiles.Log, "IDX-026", () =>
        {
            if (VaultFiles.Read(inspected.FolderPath, VaultFiles.Log) is { } log && !VaultLog.Read(log).IsValid)
            {
                Add(VaultFiles.Log, "IDX-026", "log-invalid", "log.md no cumple la gramática del registro.");
            }
        });
        Check(VaultFiles.Rules, "SCH-001", () =>
        {
            if (VaultFiles.Read(inspected.FolderPath, VaultFiles.Rules) is { } rules)
            {
                foreach (var diagnostic in VaultRules.ValidateSpecific(rules))
                {
                    var tooLong = diagnostic.Code == "agents-md-too-long";
                    Add(VaultFiles.Rules, tooLong ? "SCH-020" : "SCH-001",
                        tooLong ? diagnostic.Code : "agents-md-invalid", diagnostic.Message);
                }
            }
        });
        Check("schema", "SCH-015", () =>
        {
            var folder = new DirectoryInfo(VaultFiles.SafePath(inspected.FolderPath, "schema"));
            if (folder.Exists)
            {
                foreach (var entry in folder.EnumerateFileSystemInfos().Where(entry => entry.Name != "AGENTS.md"))
                {
                    Add($"schema/{entry.Name}", "SCH-015", "file-not-allowed", "schema/ solo admite AGENTS.md.");
                }
            }
            else if (File.Exists(folder.FullName))
            {
                Add("schema", "SCH-015", "file-not-allowed", "schema debe ser un directorio.");
            }
        });
        return diagnostics;

        void Check(string path, string rule, Action inspect)
        {
            try
            {
                inspect();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Add(path, rule, "check-failed", $"No se pudo comprobar '{path}': {error.Message}");
            }
        }

        void Add(string path, string rule, string code, string message) =>
            diagnostics.Add(new(inspected.RepositoryPath, inspected.FolderPath, "structure", path, rule, message, code));
    }
}
