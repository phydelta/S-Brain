using System.Text.RegularExpressions;

namespace SBrain.Vault;

public sealed class VaultDiscoverer
{
    private static readonly Regex VaultNamePattern =
        new(@"^[a-z0-9]+(-[a-z0-9]+)*$", RegexOptions.CultureInvariant);

    private readonly VaultLoader _loader;

    public VaultDiscoverer()
        : this(new VaultLoader())
    {
    }

    public VaultDiscoverer(VaultLoader loader)
    {
        _loader = loader;
    }

    public VaultDiscoveryResult Discover(string repositoryPath) =>
        DiscoverRepository(repositoryPath);

    public VaultDiscoveryResult DiscoverRepository(string repositoryPath)
    {
        if (string.IsNullOrWhiteSpace(repositoryPath))
        {
            return new VaultDiscoveryResult
            {
                Diagnostics =
                [
                    Diagnostic(
                        repositoryPath ?? string.Empty,
                        string.Empty,
                        "repository",
                        "$",
                        "REPO-014",
                        "La ruta del repositorio es obligatoria.",
                        "invalid_repository")
                ]
            };
        }

        if (!Directory.Exists(repositoryPath))
        {
            return new VaultDiscoveryResult
            {
                Diagnostics =
                [
                    Diagnostic(
                        repositoryPath,
                        string.Empty,
                        "repository",
                        "$",
                        "REPO-014",
                        "El repositorio no existe o no es un directorio.",
                        "invalid_repository")
                ]
            };
        }

        var vaults = new List<DiscoveredVault>();
        var diagnostics = new List<VaultDiscoveryDiagnostic>();

        try
        {
            var directories = Directory.GetDirectories(repositoryPath)
                .OrderBy(Path.GetFileName, StringComparer.Ordinal);

            foreach (var folderPath in directories)
            {
                var name = Path.GetFileName(folderPath);
                var markerPath = Path.Combine(folderPath, "vault.yaml");

                if (!File.Exists(markerPath))
                {
                    continue;
                }

                Add(repositoryPath, name, _loader.LoadFile(markerPath), vaults, diagnostics);
            }
        }
        catch (IOException ex)
        {
            diagnostics.Add(Diagnostic(
                repositoryPath,
                repositoryPath,
                "repository",
                "$",
                "REPO-014",
                $"No se pudo inspeccionar el repositorio: {ex.Message}",
                "read_error"));
        }
        catch (UnauthorizedAccessException ex)
        {
            diagnostics.Add(Diagnostic(
                repositoryPath,
                repositoryPath,
                "repository",
                "$",
                "REPO-014",
                $"Acceso denegado al repositorio: {ex.Message}",
                "read_error"));
        }

        return Result(vaults, diagnostics);
    }

    /// <summary>Descubre los vaults de un commit sin depender del checkout.</summary>
    public VaultDiscoveryResult DiscoverRevision(string repositoryPath, string commit)
    {
        if (!SearchRevision.IsCommit(commit))
        {
            throw new ArgumentException("Se requiere un identificador completo de commit de Git.", nameof(commit));
        }

        var git = new SourceGit(repositoryPath);
        if (git.Text("cat-file", "-t", commit).TrimEnd() != "commit")
        {
            throw new IOException("La revisión del vault no identifica un commit.");
        }

        var files = new VaultGitFiles(repositoryPath, git);
        var vaults = new List<DiscoveredVault>();
        var diagnostics = new List<VaultDiscoveryDiagnostic>();
        foreach (var entry in git.Text("ls-tree", "-dz", commit).Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var name = entry[(entry.IndexOf('\t') + 1)..];
            var marker = files.Read(commit, $"{name}/vault.yaml", out var nonRegular);
            if (nonRegular)
            {
                diagnostics.Add(Diagnostic(repositoryPath, Path.Combine(repositoryPath, name), "vault.yaml", "$",
                    "REPO-019", "El marcador del vault debe ser un fichero regular.", "invalid_type"));
            }
            else if (marker is not null)
            {
                try
                {
                    Add(repositoryPath, name, _loader.LoadText(PageDocument.Utf8.GetString(marker).TrimStart('\uFEFF')),
                        vaults, diagnostics);
                }
                catch (System.Text.DecoderFallbackException)
                {
                    diagnostics.Add(Diagnostic(repositoryPath, Path.Combine(repositoryPath, name), "vault.yaml", "$",
                        "REPO-019", "El marcador del vault no está codificado en UTF-8 válido.", "invalid_encoding"));
                }
            }
        }
        return Result(vaults, diagnostics);
    }

    private static void Add(string repositoryPath, string name, VaultLoadResult marker, List<DiscoveredVault> vaults,
        List<VaultDiscoveryDiagnostic> diagnostics)
    {
        var folder = Path.Combine(repositoryPath, name);
        var validName = name.Length is >= 1 and <= 64 && VaultNamePattern.IsMatch(name);
        if (!validName)
        {
            diagnostics.Add(Diagnostic(repositoryPath, folder, "name", "$.name", "REPO-015",
                "El nombre de la carpeta debe usar letras minúsculas ASCII, dígitos y guiones simples, con 1 a 64 caracteres.",
                "invalid_vault_name"));
        }
        foreach (var error in marker.Errors)
        {
            diagnostics.Add(Diagnostic(repositoryPath, folder, error.Field, error.Path, "REPO-019", error.Message, error.Code));
        }
        if (validName && marker.Config is not null)
        {
            vaults.Add(new(name, repositoryPath, folder, marker.Config));
        }
    }

    private static VaultDiscoveryResult Result(List<DiscoveredVault> vaults, List<VaultDiscoveryDiagnostic> diagnostics) =>
        new()
        {
            Vaults = vaults
                .OrderBy(vault => vault.Name, StringComparer.Ordinal)
                .ThenBy(vault => vault.FolderPath, StringComparer.Ordinal)
                .ToArray(),
            Diagnostics = diagnostics
                .OrderBy(diagnostic => diagnostic.Folder, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Rule, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Field ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Path ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(diagnostic => diagnostic.Code, StringComparer.Ordinal)
                .ToArray()
        };

    private static VaultDiscoveryDiagnostic Diagnostic(
        string repository,
        string folder,
        string? field,
        string? path,
        string rule,
        string message,
        string code) =>
        new(repository, folder, field, path, rule, message, code);
}
