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

                var nameIsValid = name.Length is >= 1 and <= 64 &&
                                  VaultNamePattern.IsMatch(name);

                if (!nameIsValid)
                {
                    diagnostics.Add(Diagnostic(
                        repositoryPath,
                        folderPath,
                        "name",
                        "$.name",
                        "REPO-015",
                        "El nombre de la carpeta debe usar letras minúsculas ASCII, dígitos y guiones simples, con 1 a 64 caracteres.",
                        "invalid_vault_name"));
                }

                var marker = _loader.LoadFile(markerPath);
                if (!marker.IsValid)
                {
                    foreach (var error in marker.Errors)
                    {
                        diagnostics.Add(Diagnostic(
                            repositoryPath,
                            folderPath,
                            error.Field,
                            error.Path,
                            "REPO-019",
                            error.Message,
                            error.Code));
                    }
                }
                else if (nameIsValid)
                {
                    vaults.Add(new DiscoveredVault(
                        name,
                        repositoryPath,
                        folderPath,
                        marker.Config!));
                }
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

        return new VaultDiscoveryResult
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
    }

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
