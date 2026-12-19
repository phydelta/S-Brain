using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Marcador de los recursos de texto de la administración de repositorios: estado, sincronización y creación
/// de vaults (<c>Resources/RepositoriesTexts*.resx</c>, UI-008).</summary>
public sealed class RepositoriesTexts;

/// <summary>
/// Repositorios de la instalación para la web: su estado (UI-055, SYNC-023), sincronizarlos a petición (UI-056,
/// SYNC-011) y crear un vault en uno de ellos (UI-054, REPO-021).
/// </summary>
internal sealed class RepositoryDesk(VaultInstallation installation)
{
    public const int MaxVaultName = 64;
    public const int MaxTitle = 200;

    public async Task<IReadOnlyList<RepositoryView>> StatusAsync(CancellationToken cancellationToken)
    {
        var statuses = await installation.StatusAsync(cancellationToken);
        return installation.Repositories.Select(repository =>
        {
            var status = statuses.First(item => item.Repository == repository.Id);
            var vaults = repository.ReadRevision()?.Vaults.Select(vault => vault.Vault.Name).Order(StringComparer.Ordinal)
                .ToArray() ?? [];
            return new RepositoryView(repository.Id, repository.Options.Remote, repository.Options.Branch, vaults, status);
        }).ToArray();
    }

    /// <summary>Sincroniza un repositorio en el momento, aunque esté esperando un reintento (SYNC-011).</summary>
    public async Task<SyncOutcome> SynchronizeAsync(string repositoryId, CancellationToken cancellationToken)
    {
        try
        {
            var status = await installation.SynchronizeAsync(repositoryId, cancellationToken);
            return new(repositoryId, status.Phase == VaultSyncPhase.Ok && status.LastError is null, status.LastError);
        }
        catch (Exception error) when (IsOperational(error))
        {
            return new(repositoryId, false, error.Message);
        }
    }

    /// <summary>Repositorios en los que se puede crear un vault: configurados y disponibles (UI-054).</summary>
    public IReadOnlyList<string> AvailableRepositories() =>
        installation.Repositories.Where(repository => repository.Writer is not null && repository.Failure is null)
            .Select(repository => repository.Id).ToArray();

    /// <summary>
    /// Motivos de REPO-021 que se pueden comprobar antes de escribir, por campo: el repositorio, el nombre (REPO-015
    /// y REPO-016), el idioma y el título. La carpeta de primer nivel ya ocupada la comprueba el núcleo al crear.
    /// </summary>
    public IReadOnlyList<VaultCreationProblem> Problems(VaultCreationInput input)
    {
        var problems = new List<VaultCreationProblem>();
        if (!AvailableRepositories().Contains(input.Repository, StringComparer.Ordinal))
        {
            problems.Add(new(nameof(input.Repository), "Create_Repository_Invalid"));
        }
        var name = input.Name.Trim();
        if (!PageNames.IsValid(name, MaxVaultName) || !SourcePaths.IsPortableSegment(name))
        {
            problems.Add(new(nameof(input.Name), "Create_Name_Invalid"));
        }
        else if (installation.Repositories.Any(repository =>
                     repository.ReadRevision()?.Vaults.Any(vault => vault.Vault.Name == name) == true))
        {
            problems.Add(new(nameof(input.Name), "Create_Name_Taken"));
        }
        if (input.Language is not ("es" or "en"))
        {
            problems.Add(new(nameof(input.Language), "Create_Language_Invalid"));
        }
        if (Title(input) is { } title && (title.Length > MaxTitle || title != VaultFiles.SingleLine(title) ||
                title.Any(character => char.IsControl(character) && character != '\t')))
        {
            problems.Add(new(nameof(input.Title), "Create_Title_Invalid"));
        }
        return problems;
    }

    /// <summary>Crea el vault con el núcleo (REPO-021, VAULT-006): un commit <c>vault(&lt;nombre&gt;): create</c> que se
    /// publica después. Si el núcleo lo rechaza, devuelve su motivo y no se ha escrito nada.</summary>
    public async Task<VaultCreationOutcome> CreateAsync(VaultCreationInput input, CancellationToken cancellationToken)
    {
        if (Problems(input) is { Count: > 0 } problems)
        {
            return new(null, null, problems, null);
        }
        try
        {
            var created = await installation.CreateVaultAsync(input.Repository, input.Name.Trim(), input.Language,
                Title(input), cancellationToken);
            return new(created.Vault.Name, created.Commit, [], null);
        }
        catch (Exception error) when (error is ArgumentException || IsOperational(error))
        {
            return new(null, null, [], error.Message);
        }
    }

    /// <summary>Fallos de la operación que se enseñan como aviso en lugar de tumbar el circuito: los de git y del
    /// disco, el almacén de estado y un repositorio que no existe o no está disponible.</summary>
    private static bool IsOperational(Exception error) => error is IOException or KeyNotFoundException
        or InvalidOperationException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException;

    private static string? Title(VaultCreationInput input) =>
        string.IsNullOrWhiteSpace(input.Title) ? null : input.Title.Trim();
}

/// <summary>Un repositorio con lo que enseña su estado (UI-055): remoto y rama de la configuración, sus vaults y el
/// estado de la sincronización.</summary>
internal sealed record RepositoryView(string Id, string Remote, string Branch, IReadOnlyList<string> Vaults,
    RepositoryStatus Status)
{
    /// <summary>Commits confirmados que aún no están en el remoto.</summary>
    public int Unpublished => Status.Sync?.Unpublished.Count ?? 0;

    public int OpenConflicts => Status.Sync?.OpenConflicts.Count ?? 0;

    /// <summary>Si el remoto cifra el transporte (SEC-005): SSH, <c>usuario@servidor:ruta</c> o HTTPS.</summary>
    public bool Encrypted => !Remote.StartsWith("http://", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Resultado de pedir una sincronización (UI-056).</summary>
internal sealed record SyncOutcome(string Repository, bool Ok, string? Error);

/// <summary>Datos del formulario de crear un vault (UI-054).</summary>
public sealed class VaultCreationInput
{
    public string Repository { get; set; } = "";
    public string Name { get; set; } = "";
    public string Language { get; set; } = "es";
    public string Title { get; set; } = "";
}

/// <summary>Un motivo de rechazo de un campo, como clave de texto.</summary>
public sealed record VaultCreationProblem(string Field, string Key);

/// <summary>Resultado de crear un vault: el vault y su commit, o los motivos del rechazo (los de la web por campo y el
/// del núcleo, ya redactado).</summary>
public sealed record VaultCreationOutcome(string? Vault, string? Commit, IReadOnlyList<VaultCreationProblem> Problems,
    string? Error)
{
    public bool Created => Vault is not null;
}
