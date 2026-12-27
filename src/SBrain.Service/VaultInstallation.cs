using SBrain.Vault;

namespace SBrain.Service;

internal sealed class VaultInstallation : BackgroundService
{
    /// <summary>Un cambio se aplica tras leerlo igual dos veces seguidas: como mucho, 30 segundos (DEP-028).</summary>
    internal static readonly TimeSpan ReloadInterval = TimeSpan.FromSeconds(15);

    /// <summary>Mensaje de <c>storage-full</c> (NFR-026, MCP-016).</summary>
    internal const string StorageFull = "El espacio libre del volumen de datos está por debajo de la reserva: " +
        "se puede seguir leyendo, pero no se admiten escrituras hasta que se libere espacio.";

    private readonly InstallationOptions _options;
    private readonly InstallationState _state;
    private readonly ILogger _logger;
    private readonly Dictionary<string, Worker> _workers = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource _failed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile RepositoryRuntime[] _repositories;
    private volatile string[] _unsaved = [];
    private readonly TimeProvider _clock;
    private readonly TimeSpan _retry;
    private readonly InstallationLint _lint;
    private readonly IMermaidValidator? _mermaid;
    private readonly IVolumeSpace _volume;
    private readonly VaultProposalStore _proposals;
    private readonly SemanticLint _semantic;
    private readonly SearchStatistics _searches;
    private volatile bool _ready;

    public VaultInstallation(InstallationOptions options, InstallationState state, TimeProvider clock,
        ILogger<VaultInstallation> logger, IMermaidValidator? mermaid = null, IVolumeSpace? volume = null)
    {
        _volume = volume ?? new VolumeSpace();
        (_options, _state, _logger) = (options, state, logger);
        _clock = clock;
        _mermaid = mermaid;
        _proposals = new(state.Database);
        _semantic = new(state.Database, clock);
        _searches = new(state.Database, clock);
        _retry = TimeSpan.FromSeconds(options.SyncIntervalSeconds);
        _repositories = options.Repositories.Select(Create).ToArray();
        _lint = new(() => _repositories, state, options, clock, mermaid, logger, StorageProblem);
    }

    private RepositoryRuntime Create(RepositoryOptions repository) =>
        new(repository, _options, _state.Database, _clock, _logger, NotifyChange, StorageProblem);

    /// <summary>Motivo para rechazar una escritura (NFR-026), o <c>null</c> si hay espacio. Se mide cada vez, para volver a
    /// escribir en cuanto se libera. Si no se puede medir, se admite: el aviso de la web tampoco tiene el dato.</summary>
    internal string? StorageProblem()
    {
        try
        {
            var (free, total) = _volume.Read(_options.DataDirectory);
            return free < _options.StorageReserveBytes(total) ? StorageFull : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
        {
            _logger.LogWarning("No se pudo medir el espacio libre del volumen de datos ({ErrorType}).", error.GetType().Name);
            return null;
        }
    }

    internal bool Ready => _ready;
    internal IReadOnlyList<RepositoryRuntime> Repositories => _repositories;
    internal InstallationLint Lint => _lint;

    /// <summary>Propuestas de toda la instalación, también las de repositorios no disponibles o retirados (PERM-025).</summary>
    internal VaultProposalStore Proposals => _proposals;

    /// <summary>Hallazgos y cierres del lint semántico (LINT-027).</summary>
    internal SemanticLint Semantic => _semantic;

    /// <summary>Búsquedas de los últimos 30 días (SRCH-027).</summary>
    internal IReadOnlyList<SearchUsage> SearchUsage() => _searches.Read();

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

    /// <summary>Escritura del propietario: no se le aplica la política (PERM-002). Acumula los errores previos del
    /// conjunto con los del candidato: cualquier error deja la escritura como no válida (ING-028).</summary>
    internal Task<VaultSyncWriteResult> WriteAsync(string repositoryId, VaultChangeSet set,
        CancellationToken cancellationToken)
    {
        var validate = Validator(repositoryId);
        return GetWriter(repositoryId).WriteAsync(set.Write, set.Errors.Count == 0 ? validate
            : (operation, candidate, paths) => [.. set.Errors, .. validate(operation, candidate, paths)], cancellationToken);
    }

    /// <summary>Escritura de un agente: se confirma o queda como propuesta según la política del vault (PERM-008).</summary>
    /// <param name="request">Clave de <c>request_id</c> (MCP-018): la idempotencia vive en el estado SQLite del
    /// repositorio, junto al commit o la propuesta, y no en el adaptador MCP.</param>
    /// <param name="expected">Referencias entrantes que se confirmaron, en un borrado o una retirada (MCP-033).</param>
    internal async Task<VaultSyncWriteResult> SubmitAsync(string repositoryId, VaultOperationRequest operation,
        VaultSyncRequest? request, CancellationToken cancellationToken,
        IReadOnlyList<VaultIncomingReference>? expected = null)
    {
        var result = await CompleteAsync(repositoryId, await GetWriter(repositoryId).SubmitAsync(operation, Validator(repositoryId),
            request, cancellationToken, ReadVaults, expected));
        if (result is not { Outcome: VaultSyncWriteOutcome.Confirmed, Replayed: true, Payload: { } payload } ||
            operation.Operation != VaultWritePolicies.RenamePage)
        {
            return result;
        }
        // Un reintento no repite la reescritura de los demás repositorios, pero tampoco da por hecha la que falló.
        var pending = VaultContentOperations.CountReferences(ReadVaults(), operation.Vault, operation.Slug!).Keys
            .Where(vault => payload.Contains(vault + ":", StringComparison.Ordinal)).ToArray();
        return pending.Length == 0 ? result : result with { Incomplete = pending };
    }

    /// <summary>Repositorios cuyas páginas no se pueden leer ahora. Mientras haya alguno no se renombra, borra ni retira: no
    /// se conocen todas las referencias entrantes (VAULT-019, BIN-014).</summary>
    internal IReadOnlyList<string> UnreadableRepositories() => _repositories
        .Where(repository => repository.ReadRevision() is not { Error: null }).Select(repository => repository.Id).ToArray();

    /// <summary>Renombra, borra o retira por orden del propietario.</summary>
    /// <param name="expected">Referencias que se le enseñaron: si han cambiado, el resultado es <c>Stale</c>.</param>
    internal async Task<VaultSyncWriteResult> ExecuteAsync(string repositoryId, VaultOperationRequest operation,
        IReadOnlyList<VaultIncomingReference> expected, CancellationToken cancellationToken) =>
        await CompleteAsync(repositoryId, await GetWriter(repositoryId).ExecuteAsync(operation, Validator(repositoryId),
            ReadVaults, expected, cancellationToken));

    /// <summary>Si un <c>request_id</c> ya tiene un resultado que repetir (MCP-018).</summary>
    internal Task<bool> HasResultAsync(string repositoryId, VaultSyncRequest request, CancellationToken cancellationToken) =>
        GetWriter(repositoryId).HasResultAsync(request, cancellationToken);

    /// <summary>Tras confirmar un renombrado, reescribe los enlaces de los demás repositorios, con un commit en cada uno
    /// (VAULT-018). Va uno detrás de otro y fuera del turno del primero, para que dos renombrados no se bloqueen entre sí.
    /// Lo que falle queda como enlaces rotos y se informa; el renombrado ya está hecho y no se puede deshacer.</summary>
    private async Task<VaultSyncWriteResult> CompleteAsync(string repositoryId, VaultSyncWriteResult result)
    {
        if (result is not { Outcome: VaultSyncWriteOutcome.Confirmed, Replayed: false,
                Operation: { Operation: VaultSyncOperation.Rename, Scope: null, From: { } from, Page: { } page } rename } || from == page)
        {
            return result;
        }
        var incomplete = new List<string>();
        // Al resolver un conflicto, el propietario pudo dejar la página con su nombre anterior.
        if (ReadVaults().FirstOrDefault(item => item.Vault.Name == rename.Vault) is { } renamed &&
            VaultContentOperations.Exists(renamed, from))
        {
            return result;
        }
        foreach (var repository in _repositories.Where(repository => repository.Id != repositoryId))
        {
            var vaults = ReadVaults();
            var pending = vaults.Where(item => item.Vault.RepositoryPath == repository.Root).Select(item => item.Vault.Name).ToArray();
            string? problem;
            try
            {
                // Si mientras tanto se ha vuelto a renombrar o se ha borrado, no se escriben enlaces a un nombre que ya no existe.
                if (vaults.FirstOrDefault(item => item.Vault.Name == rename.Vault) is { } target &&
                    !VaultContentOperations.Exists(target, page))
                {
                    throw new InvalidOperationException("La página renombrada ya no existe.");
                }
                // Sin el token de la petición: el primer commit ya está hecho aunque el cliente se haya ido.
                var written = await GetWriter(repository.Id).RewriteReferencesAsync(rename, Validator(repository.Id),
                    CancellationToken.None);
                problem = written.Outcome is VaultSyncWriteOutcome.Confirmed or VaultSyncWriteOutcome.Unchanged ? null
                    : string.Join(' ', written.Errors ?? [written.Outcome.ToString()]);
            }
            catch (Exception error) when (RepositoryRuntime.IsOperational(error) ||
                error is InvalidOperationException or ArgumentException or KeyNotFoundException)
            {
                problem = error.GetType().Name;
            }
            if (problem is not null)
            {
                // De un repositorio sin preparar no se conocen los vaults.
                incomplete.AddRange(pending.Length > 0 ? pending : [repository.Id]);
                _logger.LogWarning("No se reescribieron en {Repository} los enlaces de un renombrado: {Problem}", repository.Id, problem);
            }
        }
        return incomplete.Count == 0 ? result : result with { Incomplete = incomplete };
    }

    internal async Task<VaultSyncWriteResult> ApproveAsync(VaultProposal proposal, CancellationToken cancellationToken)
    {
        if (proposal.Operation is VaultWritePolicies.RenamePage or VaultWritePolicies.DeletePage or VaultWritePolicies.RetireSource &&
            UnreadableRepositories() is { Count: > 0 } unreadable)
        {
            throw new InvalidOperationException(
                $"No se conocen todas las referencias entrantes: faltan los repositorios {string.Join(", ", unreadable)}.");
        }
        return await CompleteAsync(proposal.Repository, await GetWriter(proposal.Repository).ApproveProposalAsync(proposal.Id,
            Validator(proposal.Repository), _options.RawFileBytes, cancellationToken, ReadVaults));
    }

    internal Task<VaultProposalReview> ReviewAsync(VaultProposal proposal, CancellationToken cancellationToken) =>
        GetWriter(proposal.Repository).ReviewProposalAsync(proposal.Id, Validator(proposal.Repository),
            _options.RawFileBytes, cancellationToken, ReadVaults);

    /// <summary>Rechaza una propuesta (PERM-024). No necesita el repositorio, que puede no estar disponible o haberse
    /// retirado (PERM-025); si tiene escritor, se hace en su turno para no cruzarse con una aprobación.</summary>
    /// <returns>Falso si ya estaba decidida.</returns>
    internal Task<bool> RejectAsync(VaultProposal proposal, string? reason, CancellationToken cancellationToken)
    {
        if (StorageProblem() is { } problem)
        {
            throw new StorageFullException(problem);
        }
        return Writer(proposal.Repository) is { } writer
            ? writer.RejectProposalAsync(proposal.Id, reason, cancellationToken)
            : Task.FromResult(_proposals.Reject(proposal.Id, reason, _clock.GetUtcNow()));
    }

    /// <summary>Propuestas abiertas cuyos ficheros han cambiado desde su versión base (PERM-018), de los repositorios
    /// disponibles: de los demás no se sabe, y su propuesta no aparece en el resultado (PERM-025).</summary>
    internal async Task<IReadOnlyDictionary<string, bool>> ChangedAsync(IEnumerable<VaultProposal> proposals,
        CancellationToken cancellationToken)
    {
        var changed = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var group in proposals.Where(proposal => proposal.IsOpen).GroupBy(proposal => proposal.Repository))
        {
            if (Writer(group.Key) is { } writer)
            {
                try
                {
                    var ids = await writer.ChangedProposalsAsync(group.ToArray(), cancellationToken);
                    foreach (var proposal in group)
                    {
                        changed[proposal.Id] = ids.Contains(proposal.Id);
                    }
                }
                catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException)
                {
                    // El fallo de un repositorio no impide ver las propuestas de los demás.
                }
            }
        }
        return changed;
    }

    /// <summary>Escritor del repositorio, o <c>null</c> si no está disponible.</summary>
    internal VaultSynchronization? Writer(string repositoryId) =>
        _repositories.FirstOrDefault(repository => repository.Id == repositoryId)?.Writer;

    internal Task<SourceRegistrationResult> RegisterSourceAsync(string repositoryId, DiscoveredVault vault,
        SourceRegistration registration, VaultSyncRequest? request, long maxBytes, CancellationToken cancellationToken) =>
        GetWriter(repositoryId).RegisterSourceAsync(vault, registration, request, maxBytes, cancellationToken);

    internal async Task<VaultSyncWriteResult> ResolveAsync(string repositoryId, string conflictId, string openedAt,
        IReadOnlyList<VaultSyncChoice> choices, bool confirmDiscard, CancellationToken cancellationToken) =>
        await CompleteAsync(repositoryId, await GetWriter(repositoryId).ResolveAsync(conflictId, openedAt, choices,
            Validator(repositoryId), confirmDiscard, cancellationToken));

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
        foreach (var repository in _repositories)
        {
            Start(repository, work.Token);
        }
        List<Task> tasks = [RepairAsync(work.Token), Task.Run(() => _lint.RunAsync(work.Token), work.Token)];
        if (_options.RepositoriesFile is { } file)
        {
            tasks.Add(Task.Run(() => ReloadAsync(file, work.Token), work.Token));
        }
        _ready = true;
        try
        {
            await await Task.WhenAny(tasks.Append(_failed.Task));
        }
        finally
        {
            _ready = false;
            await work.CancelAsync();
            try
            {
                // La recarga cambia los trabajadores: se espera antes de leerlos.
                try
                {
                    await Task.WhenAll(tasks);
                }
                finally
                {
                    await Task.WhenAll(_workers.Values.Select(worker => worker.Task));
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
            }
        }
    }

    private sealed record Worker(CancellationTokenSource Stop, Task Task);

    private void Start(RepositoryRuntime repository, CancellationToken stopping)
    {
        var stop = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        var task = Task.Run(() => repository.RunAsync(stop.Token), stop.Token);
        _workers[repository.Id] = new(stop, task);
        // Un fallo que no es operativo para la instalación, como antes de poder cambiar los repositorios.
        _ = task.ContinueWith(failed => _failed.TrySetException(failed.Exception!.InnerExceptions), CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }

    private async Task ReloadAsync(string file, CancellationToken stopping)
    {
        // También al arrancar: el repositorio pudo retirarse con el servicio parado.
        var settled = PreserveRetired();
        IReadOnlyList<RepositoryOptions>? candidate = null;
        using var timer = new PeriodicTimer(ReloadInterval, _clock);
        while (await timer.WaitForNextTickAsync(stopping))
        {
            var read = ReadRepositories(file);
            if (read is null || read.SequenceEqual(_repositories.Select(repository => repository.Options)))
            {
                candidate = null;
            }
            // Un fichero a medio escribir puede ser válido y faltarle repositorios: se espera a verlo igual otra vez.
            else if (candidate is null || !read.SequenceEqual(candidate))
            {
                candidate = read;
            }
            else
            {
                await ApplyAsync(read, stopping);
                (candidate, settled) = (null, false);
            }
            if (!settled)
            {
                settled = PreserveRetired();
            }
        }
    }

    /// <summary>La configuración nueva, o <c>null</c> si no es válida: sigue la anterior y la web muestra los errores
    /// (<see cref="ServiceSignalSource"/>).</summary>
    private static IReadOnlyList<RepositoryOptions>? ReadRepositories(string file)
    {
        try
        {
            return InstallationOptions.LoadRepositories(file);
        }
        catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private async Task ApplyAsync(IReadOnlyList<RepositoryOptions> configuration, CancellationToken stopping)
    {
        var previous = _repositories;
        var next = configuration.Select(options =>
            previous.FirstOrDefault(repository => repository.Options == options) ?? Create(options)).ToArray();
        _repositories = next;
        await Task.WhenAll(previous.Except(next).Select(StopAsync));
        foreach (var repository in next.Except(previous))
        {
            Start(repository, stopping);
        }
        _lint.RevisionsChanged();
        _logger.LogInformation("Aplicada la configuración de repositorios: {Repositories}.",
            string.Join(", ", next.Select(repository => repository.Id)));
    }

    private async Task StopAsync(RepositoryRuntime repository)
    {
        if (_workers.Remove(repository.Id, out var worker))
        {
            await worker.Stop.CancelAsync();
            await worker.Task.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            worker.Stop.Dispose();
        }
        repository.Writer?.Close();
    }

    /// <summary>Guarda en un bundle los commits sin publicar de los clones que ya no usa la configuración, y avisa de
    /// ellos (REPO-012, SYNC-022). El clon no se borra: volver a añadir el repositorio lo recupera.</summary>
    /// <returns>Falso si algún clon no se pudo revisar y hay que reintentarlo.</returns>
    private bool PreserveRetired()
    {
        var unsaved = new List<string>();
        var settled = true;
        try
        {
            var retired = _state.Retired();
            var configured = _repositories.ToDictionary(repository => repository.Id, repository => repository.Options,
                StringComparer.Ordinal);
            foreach (var clone in VaultSynchronization.Registered(_state.Database))
            {
                var current = configured.GetValueOrDefault(clone.Id);
                try
                {
                    if (!Directory.Exists(clone.Path))
                    {
                        // Tras restaurar una copia, el aviso de uno que vuelve a estar configurado acaba al clonarlo.
                        settled &= current is null || !retired.ContainsKey(clone.Id);
                        continue;
                    }
                    if (current is not null && RepositoryRuntime.Matches(VaultSynchronization.ReadTarget(clone.Path), current))
                    {
                        if (retired.ContainsKey(clone.Id))
                        {
                            _state.ForgetRetired(clone.Id);
                        }
                    }
                    else if (!retired.ContainsKey(clone.Id))
                    {
                        var repository = new VaultSynchronization(clone.Path, _state.Database,
                            _options.Synchronization(new(clone.Id, "", clone.Branch)) with { Access = null }, timeProvider: _clock);
                        var bundle = repository.BundlePendingAsync().GetAwaiter().GetResult();
                        _state.RecordRetired(clone.Id, bundle, repository.ListConflicts().Count, _clock.GetUtcNow());
                        if (bundle is not null)
                        {
                            _logger.LogWarning("{Repository} se ha retirado con commits sin publicar; se conservan en {Bundle}.",
                                clone.Id, bundle);
                        }
                    }
                }
                catch (Exception error) when (RepositoryRuntime.IsOperational(error) ||
                    error is InvalidOperationException or ArgumentException)
                {
                    settled = false;
                    if (current is not null)
                    {
                        // Sigue configurado: de lo que impide leer su clon ya informa su propio estado.
                        continue;
                    }
                    unsaved.Add(clone.Id);
                    _logger.LogWarning("No se pudo revisar el clon retirado de {Repository} ({ErrorType}); se reintentará.",
                        clone.Id, error.GetType().Name);
                }
            }
        }
        catch (Exception error) when (RepositoryRuntime.IsOperational(error))
        {
            _logger.LogWarning("No se pudieron revisar los repositorios retirados ({ErrorType}); se reintentará.",
                error.GetType().Name);
            return false;
        }
        _unsaved = [.. unsaved];
        return settled;
    }

    /// <summary>Repositorios retirados de los que hay que avisar. El aviso acaba al volver a añadir el repositorio o, si
    /// solo tenía commits sin publicar, cuando el propietario se lleva el bundle.</summary>
    internal IReadOnlyList<RetiredSignal> Retired() => _unsaved.Select(id => new RetiredSignal(id, null, Unsaved: true))
        .Concat(_state.Retired().Values.OrderBy(item => item.Id, StringComparer.Ordinal)
            .Select(item => File.Exists(item.Bundle) ? item : item with { Bundle = null })
            .Where(item => item.Bundle is not null || item.Conflicts > 0))
        .ToArray();

    private async Task RepairAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(_retry, _clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await Task.WhenAll(_repositories.Select(repository =>
                Task.Run(() => repository.RetryIndexAsync(stoppingToken), stoppingToken)));
        }
    }

    /// <param name="count">Falso en las sugerencias mientras se escribe, que no son búsquedas completas (SRCH-027).</param>
    internal VaultSearchResult Search(VaultSearchRequest request, bool count = true) =>
        Search(request, _ => request.Offset, out _, count);

    internal VaultSearchResult Search(VaultSearchRequest request, Func<string, int?> readOffset, out string version,
        bool count = true)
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
        if (readOffset(version) is not { } offset)
        {
            return new([], false, new("invalid-arguments", "El cursor no es válido para esta búsqueda o revisión."));
        }
        var result = VaultSearch.Query(available, request with { Offset = offset });
        // Pasar de página sigue siendo la misma búsqueda.
        if (count && offset == 0 && result.Error is null)
        {
            try
            {
                _searches.Record(available.Select(target => target.Index.Vault)
                    .Where(name => request.Vaults is null || request.Vaults.Contains(name, StringComparer.Ordinal)).ToArray(),
                    result.Results.Count == 0);
            }
            catch (Microsoft.Data.Sqlite.SqliteException error)
            {
                // Una estadística que no se puede guardar no impide buscar.
                _logger.LogWarning("No se pudo contar una búsqueda ({ErrorType}).", error.GetType().Name);
            }
        }
        return result;
    }
}

internal sealed record RepositoryStatus(string Repository, string Phase, string? Revision, string? Error, VaultSyncStatus? Sync,
    DateTimeOffset? NextAttempt, TimeSpan? PendingAge, IReadOnlyDictionary<string, SearchIndexStatus>? Indexes, string? LintRevision,
    DateTimeOffset? LintCompletedAt, string? LintError);
