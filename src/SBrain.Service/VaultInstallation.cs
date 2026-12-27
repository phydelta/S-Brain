using SBrain.Vault;

namespace SBrain.Service;

internal sealed class VaultInstallation : BackgroundService
{
    private readonly RepositoryRuntime[] _repositories;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _retry;
    private readonly InstallationLint _lint;
    private readonly IMermaidValidator? _mermaid;
    private volatile bool _ready;

    public VaultInstallation(InstallationOptions options, InstallationState state, TimeProvider clock,
        ILogger<VaultInstallation> logger, IMermaidValidator? mermaid = null)
    {
        _clock = clock;
        _mermaid = mermaid;
        _retry = TimeSpan.FromSeconds(options.SyncIntervalSeconds);
        _repositories = options.Repositories.Select(repository =>
            new RepositoryRuntime(repository, options, state.Database, clock, logger,
                NotifyChange)).ToArray();
        _lint = new(_repositories, state, options, clock, mermaid, logger);
    }

    internal bool Ready => _ready;
    internal IReadOnlyList<RepositoryRuntime> Repositories => _repositories;
    internal InstallationLint Lint => _lint;

    private void NotifyChange() => _lint.RevisionsChanged();

    internal async Task<IReadOnlyList<RepositoryStatus>> StatusAsync(CancellationToken cancellationToken) =>
        await Task.WhenAll(_repositories.Select(repository => StatusAsync(repository, cancellationToken)));

    internal async Task<RepositoryStatus> StatusAsync(RepositoryRuntime repository, CancellationToken cancellationToken)
    {
        var writer = repository.Writer;
        var sync = writer is null ? null : await writer.GetStatusAsync(cancellationToken);
        var derived = repository.ReadRevision();
        var lint = _lint.Status;
        var indexes = derived?.Vaults.ToDictionary(vault => vault.Vault.Name,
            vault => vault.Index.GetStatus(derived.Commit), StringComparer.Ordinal);
        var failure = repository.Failure;
        var phase = failure is not null ? "unavailable" : sync?.Phase.ToString().ToLowerInvariant() ?? "initializing";
        return new RepositoryStatus(repository.Id, phase, derived?.Commit, failure?.Error ?? derived?.Error, sync,
            failure?.NextAttempt ?? sync?.NextAttempt,
            sync?.OldestUnpublished is { } oldest ? _clock.GetUtcNow() - oldest : null,
            indexes, lint.Snapshot?.Commits.GetValueOrDefault(repository.Id), lint.Snapshot?.ComputedAt, lint.Error);
    }

    internal Task<VaultSyncStatus> SynchronizeAsync(string repositoryId, CancellationToken cancellationToken) =>
        GetWriter(repositoryId).SyncNowAsync(cancellationToken);

    /// <summary>Crea un vault en un repositorio (REPO-021, VAULT-006) sin tocar la configuración. La unicidad del
    /// nombre se comprueba también en los clones de los demás repositorios (REPO-016).</summary>
    internal Task<VaultCreation> CreateVaultAsync(string repositoryId, string name, string language, string? title,
        CancellationToken cancellationToken) =>
        GetWriter(repositoryId).CreateVaultAsync(name, language, title,
            _repositories.Where(repository => repository.Id != repositoryId).Select(repository => repository.Root),
            cancellationToken);

    internal Task<string?> BundlePendingAsync(string repositoryId, CancellationToken cancellationToken) =>
        GetWriter(repositoryId).BundlePendingAsync(cancellationToken);

    internal Task<string> AdoptRemoteAsync(string repositoryId, bool confirmed,
        CancellationToken cancellationToken) =>
        GetWriter(repositoryId).AdoptRemoteAsync(confirmed, cancellationToken);

    internal Task<SearchIndexUpdate> RebuildIndexAsync(string repositoryId, string vault, CancellationToken cancellationToken) =>
        GetRepository(repositoryId).RebuildIndexAsync(vault, cancellationToken);

    internal Task<VaultSyncWriteResult> WriteAsync(string repositoryId, VaultSyncWrite write,
        CancellationToken cancellationToken) =>
        GetWriter(repositoryId).WriteAsync(write, Validator(repositoryId), cancellationToken);

    /// <summary>Acumula los errores previos del conjunto con los del candidato: cualquier error deja la escritura
    /// como no válida, sin commit ni conflicto (ING-028).</summary>
    internal Task<VaultSyncWriteResult> WriteAsync(string repositoryId, VaultChangeSet set,
        CancellationToken cancellationToken) => WriteAsync(repositoryId, set, null, cancellationToken);

    /// <param name="request">Clave de <c>request_id</c> (MCP-018): la idempotencia vive en el estado SQLite del
    /// repositorio, junto al commit que confirma, y no en el adaptador MCP.</param>
    internal Task<VaultSyncWriteResult> WriteAsync(string repositoryId, VaultChangeSet set, VaultSyncRequest? request,
        CancellationToken cancellationToken)
    {
        var validate = Validator(repositoryId);
        return GetWriter(repositoryId).WriteAsync(set.Write, set.Errors.Count == 0 ? validate
            : (operation, candidate, paths) => [.. set.Errors, .. validate(operation, candidate, paths)], request,
            cancellationToken);
    }

    internal Task<SourceRegistrationResult> RegisterSourceAsync(string repositoryId, DiscoveredVault vault,
        SourceRegistration registration, VaultSyncRequest? request, long maxBytes, CancellationToken cancellationToken) =>
        GetWriter(repositoryId).RegisterSourceAsync(vault, registration, request, maxBytes, cancellationToken);

    internal Task<VaultSyncWriteResult> ResolveAsync(string repositoryId, string conflictId, string openedAt,
        IReadOnlyList<VaultSyncChoice> choices, bool confirmDiscard, CancellationToken cancellationToken) =>
        GetWriter(repositoryId).ResolveAsync(conflictId, openedAt, choices, Validator(repositoryId),
            confirmDiscard, cancellationToken);

    private RepositoryRuntime GetRepository(string id) =>
        _repositories.FirstOrDefault(repository => repository.Id == id) ??
        throw new KeyNotFoundException("No hay un repositorio configurado con ese identificador.");

    private VaultSynchronization GetWriter(string id) =>
        GetRepository(id).Writer ?? throw new IOException("El repositorio todavía no está disponible.");

    private VaultSyncValidator Validator(string id)
    {
        var current = GetRepository(id);
        return (operation, candidate, paths) =>
        {
            var known = ReadVaults();
            if (known.GroupBy(revision => revision.Vault.Name, StringComparer.Ordinal).Any(group => group.Count() > 1))
            {
                return ["La instalación contiene nombres de vault duplicados."];
            }
            return VaultCandidateValidation.Validate(current.Root, operation, candidate, paths, known, _mermaid);
        };
    }

    internal VaultRevision[] ReadVaults() => _repositories.Select(repository => repository.ReadRevision())
        .OfType<DerivedRevision>().Where(revision => revision.Error is null)
        .SelectMany(revision => revision.Vaults.Select(vault => new VaultRevision(vault.Vault, revision.Commit)))
        .OrderBy(revision => revision.Vault.Name, StringComparer.Ordinal).ToArray();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var work = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var workers = _repositories.Select(repo => Task.Run(() => repo.RunAsync(work.Token), work.Token))
            .Append(RepairAsync(work.Token)).Append(Task.Run(() => _lint.RunAsync(work.Token), work.Token)).ToArray();
        _ready = true;
        try
        {
            await await Task.WhenAny(workers);
        }
        finally
        {
            _ready = false;
            await work.CancelAsync();
            try
            {
                await Task.WhenAll(workers);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
        }
    }

    private async Task RepairAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_retry, _clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await Task.WhenAll(_repositories.Select(repository =>
                Task.Run(() => repository.RetryIndexAsync(stoppingToken), stoppingToken)));
        }
    }

    internal VaultSearchResult Search(VaultSearchRequest request) => Search(request, _ => request.Offset, out _);

    internal VaultSearchResult Search(VaultSearchRequest request, Func<string, int?> readOffset, out string version)
    {
        var available = new List<VaultSearchTarget>();
        version = "";
        foreach (var repository in _repositories)
        {
            var snapshot = repository.ReadRevision();
            if (snapshot is null || snapshot.Error is not null)
            {
                if (request.Vaults is null)
                {
                    return new([], false, new("vault-unavailable", "No se conocen todos los vaults de la instalación."));
                }
                continue;
            }
            available.AddRange(snapshot.Vaults.Select(vault => new VaultSearchTarget(vault.Index, snapshot.Commit)));
        }
        var duplicate = available.GroupBy(target => target.Index.Vault, StringComparer.Ordinal)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        if (request.Vaults is null ? duplicate.Count > 0 : request.Vaults.Any(duplicate.Contains))
        {
            return new([], false, new("vault-unavailable", "La instalación contiene nombres de vault duplicados."));
        }
        available.RemoveAll(target => duplicate.Contains(target.Index.Vault));
        version = string.Join('\n', available
            .Where(target => request.Vaults is null || request.Vaults.Contains(target.Index.Vault, StringComparer.Ordinal))
            .OrderBy(target => target.Index.Vault, StringComparer.Ordinal).Select(target => $"{target.Index.Vault}:{target.Commit}"));
        return readOffset(version) is { } offset ? VaultSearch.Query(available, request with { Offset = offset })
            : new([], false, new("invalid-arguments", "El cursor no es válido para esta búsqueda o revisión."));
    }
}

internal sealed record RepositoryStatus(string Repository, string Phase, string? Revision, string? Error, VaultSyncStatus? Sync,
    DateTimeOffset? NextAttempt, TimeSpan? PendingAge, IReadOnlyDictionary<string, SearchIndexStatus>? Indexes, string? LintRevision,
    DateTimeOffset? LintCompletedAt, string? LintError);
