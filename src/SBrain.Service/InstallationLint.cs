using System.Threading.Channels;
using SBrain.Vault;

namespace SBrain.Service;

internal sealed class InstallationLint(
    Func<RepositoryRuntime[]> configured, InstallationState state, InstallationOptions options, TimeProvider clock,
    IMermaidValidator? mermaid, ILogger logger, Func<string?> storageProblem)
{
    private const string MermaidComponent = "mermaid";
    private const string LintComponent = "lint-service";
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(1);
    private readonly Lock _pendingGate = new();
    private TaskCompletionSource<LintRunResult>? _pending;
    private volatile LintRunResult? _lastAttempt;

    internal void RevisionsChanged() => _wake.Writer.TryWrite(true);

    /// <summary>Último resultado. Si incluye un repositorio que ya no está configurado, no se ofrece: hay que
    /// recalcularlo sin él (REPO-012).</summary>
    internal LintRunResult Status
    {
        get
        {
            var status = _lastAttempt ?? Engine([]).ReadStatus();
            var ids = configured().Select(repository => repository.Id).ToHashSet(StringComparer.Ordinal);
            return status.Snapshot?.Commits.Keys.All(ids.Contains) == false ? status with { Snapshot = null } : status;
        }
    }

    private DeterministicLint Engine(RepositoryRuntime[] repositories) => DeterministicLint.ForInstallation(
        repositories.Select(repository => new LintRepository(repository.Id, repository.Root)),
        state.Database, mermaid, clock: clock);

    internal Task<LintRunResult> RequestAsync(CancellationToken cancellationToken)
    {
        lock (_pendingGate)
        {
            _pending ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
            _wake.Writer.TryWrite(true);
            return _pending.Task.WaitAsync(cancellationToken);
        }
    }

    /// <summary>Resultado del lint sobre un commit recién confirmado. El lint va aparte de la escritura: se le da un momento.</summary>
    /// <returns><c>null</c> si falla o no llega a evaluarlo.</returns>
    internal async Task<LintSnapshot?> EvaluatedAsync(string repository, string commit)
    {
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(100);
            var status = Status;
            if (status.Snapshot is { } snapshot && snapshot.Commits.GetValueOrDefault(repository) == commit)
            {
                return snapshot;
            }
            if (status.Error is not null)
            {
                return null;
            }
        }
        return null;
    }

    internal async Task RunAsync(CancellationToken stopping)
    {
        var fullInterval = TimeSpan.FromHours(options.LintFullIntervalHours);
        var retry = TimeSpan.FromSeconds(options.SyncIntervalSeconds);
        try
        {
            var delay = TimeSpan.Zero;
            while (!stopping.IsCancellationRequested)
            {
                using var tick = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                var timer = Task.Delay(delay > TimeSpan.FromDays(30) ? TimeSpan.FromDays(30) : delay, clock, tick.Token);
                var signaled = _wake.Reader.WaitToReadAsync(tick.Token).AsTask();
                await Task.WhenAny(signaled, timer);
                await tick.CancelAsync();
                stopping.ThrowIfCancellationRequested();
                while (_wake.Reader.TryRead(out _))
                {
                }

                var repositories = configured();
                TaskCompletionSource<LintRunResult>? requested;
                lock (_pendingGate)
                {
                    requested = _pending;
                }
                var status = Status;
                var due = status.Snapshot?.ComputedAt.Add(fullInterval) ?? clock.GetUtcNow();
                var mermaidPrior = state.ReadVersion(MermaidComponent);
                var lintVersion = $"{ServiceVersion.System}/{MermaidEngine.Version}";
                var force = requested is not null || status.Error is not null || clock.GetUtcNow() >= due ||
                    state.ReadVersion(LintComponent) != lintVersion || mermaidPrior != MermaidEngine.Version;
                var writers = repositories.Select(repository => repository.Writer).OfType<VaultSynchronization>().ToArray();
                if (writers.Length != repositories.Length)
                {
                    _lastAttempt = status with { Error = storageProblem() ?? "Falta al menos un clon para el lint de la instalación.",
                        FailedAt = clock.GetUtcNow() };
                    Complete(requested, _lastAttempt);
                    delay = retry;
                    continue;
                }

                var mermaidComplete = mermaidPrior == MermaidEngine.Version;
                try
                {
                    var result = await ReadAll(0);
                    _lastAttempt = result;
                    if (result.Error is null)
                    {
                        if (state.ReadVersion(LintComponent) != lintVersion)
                        {
                            state.WriteVersion(LintComponent, lintVersion);
                        }
                        if (mermaidComplete && mermaidPrior != MermaidEngine.Version)
                        {
                            state.WriteVersion(MermaidComponent, MermaidEngine.Version);
                        }
                    }
                    else
                    {
                        logger.LogWarning("No se completó el lint determinista de la instalación.");
                    }
                }
                catch (Exception error) when (RepositoryRuntime.IsOperational(error))
                {
                    _lastAttempt = status with { Error = error is StorageFullException ? error.Message
                            : "No se pudo inspeccionar o guardar el estado de lint.",
                        FailedAt = clock.GetUtcNow() };
                    logger.LogWarning("No se completó la inspección de la instalación ({ErrorType}).", error.GetType().Name);
                }
                Complete(requested, _lastAttempt);
                delay = _lastAttempt.Error is null && mermaidComplete
                    ? TimeSpan.FromTicks(Math.Max(0,
                        ((_lastAttempt.Snapshot?.ComputedAt ?? clock.GetUtcNow()).Add(fullInterval) - clock.GetUtcNow()).Ticks))
                    : retry;

                Task<LintRunResult> ReadAll(int index) => index < writers.Length
                    ? writers[index].ReadCheckoutAsync(() => ReadAll(index + 1), stopping)
                    : Task.FromResult(Evaluate());

                LintRunResult Evaluate()
                {
                    stopping.ThrowIfCancellationRequested();
                    var unchanged = repositories.Select((repository, index) => (repository.Id, writers[index].Revision))
                        .All(pair => status.Snapshot?.Commits.GetValueOrDefault(pair.Id) == pair.Revision);
                    if (!force && unchanged)
                    {
                        return status;
                    }
                    if (storageProblem() is { } problem)
                    {
                        throw new StorageFullException(problem);
                    }
                    if (!mermaidComplete)
                    {
                        mermaidComplete = InspectMermaid(mermaidPrior, repositories, writers);
                        if (!mermaidComplete)
                        {
                            logger.LogWarning("La revalidación de Mermaid no se ha completado; se reintentará.");
                        }
                    }
                    return Engine(repositories).Run();
                }
            }
        }
        finally
        {
            lock (_pendingGate)
            {
                _pending?.TrySetCanceled(stopping);
                _pending = null;
            }
        }
    }

    private bool InspectMermaid(string? prior, RepositoryRuntime[] repositories, VaultSynchronization[] writers)
    {
        var discovered = repositories.Select((repository, index) =>
            new VaultDiscoverer().DiscoverRevision(repository.Root, writers[index].Revision)).ToArray();
        var all = discovered.SelectMany(result => result.Vaults).ToArray();
        var unique = all.GroupBy(vault => vault.Name, StringComparer.Ordinal)
            .Where(names => names.Count() == 1).ToDictionary(names => names.Key, names => names.Single(), StringComparer.Ordinal);
        var sources = new Dictionary<string, SourceCatalog>(StringComparer.Ordinal);
        var catalogs = MermaidEngine.InspectAfterUpgrade(prior, all.Select(vault =>
            new VaultPages(vault, (name, key) =>
            {
                if (!unique.TryGetValue(name, out var sourceVault))
                {
                    return false;
                }
                if (!sources.TryGetValue(name, out var catalog))
                {
                    sources.Add(name, catalog = new SourceRepository(sourceVault.RepositoryPath).ReadCatalog(sourceVault));
                }
                return catalog.Find(key) is not null;
            }, unique.Values.Where(other => other.Name != vault.Name), mermaid)));
        return discovered.All(result => result.Diagnostics.Count == 0) &&
            catalogs.All(catalog => catalog.Diagnostics.All(diagnostic =>
                    diagnostic.Code is not ("scan_error" or "read_error" or "invalid_encoding" or "linked_entry")) &&
                catalog.Pages.SelectMany(page => page.MermaidBlocks).All(block =>
                    block.Validation.Status is not (MermaidValidationStatus.TimedOut or MermaidValidationStatus.Unavailable)));
    }

    private void Complete(TaskCompletionSource<LintRunResult>? requested, LintRunResult result)
    {
        lock (_pendingGate)
        {
            if (requested is not null && ReferenceEquals(requested, _pending))
            {
                requested.TrySetResult(result);
                _pending = null;
            }
        }
    }
}
