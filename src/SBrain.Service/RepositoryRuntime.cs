using Microsoft.Data.Sqlite;
using SBrain.Vault;

namespace SBrain.Service;

internal sealed class RepositoryRuntime(
    RepositoryOptions options, InstallationOptions installation, string database, TimeProvider clock, ILogger logger,
    Action revisionChanged)
{
    private readonly string _root = Path.Combine(installation.DataDirectory, "repos", options.Id);
    private readonly Lock _derivedGate = new();
    private readonly Dictionary<string, VaultSearchIndex> _indexes = new(StringComparer.Ordinal);
    private volatile VaultSynchronization? _writer;
    private volatile WorkerFailure? _failure;
    private DerivedRevision? _derived;
    private DerivedRevision? _previous;

    internal string Id => options.Id;
    internal RepositoryOptions Options => options;
    internal string Root => _root;
    internal VaultSynchronization? Writer => _writer;
    internal WorkerFailure? Failure => _failure;

    internal async Task RunAsync(CancellationToken stopping)
    {
        var delaySeconds = Math.Min(installation.SyncIntervalSeconds, installation.SyncRetryMaxSeconds);
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                if (_writer is null)
                {
                    var sync = installation.Synchronization(options);
                    var writer = Directory.Exists(_root)
                        ? new VaultSynchronization(_root, database, sync, Prepare, clock, options.Remote)
                        : VaultSynchronization.Clone(options.Remote, _root, database, sync, Prepare, clock, stopping);
                    EnsurePrepared(writer.Revision, retry: false);
                    _writer = writer;
                    revisionChanged();
                }
                _failure = null;
                delaySeconds = Math.Min(installation.SyncIntervalSeconds, installation.SyncRetryMaxSeconds);
                await _writer.RunAsync(stopping);
            }
            catch (Exception error) when (IsOperational(error))
            {
                var delay = TimeSpan.FromSeconds(delaySeconds);
                var rejected = GitCredentials.IsRejection(error.Message);
                _failure = new(rejected ? GitCredentials.Rejected(options.Credential, error.Message)
                    : GitCredentials.Problem(options, installation.SecretsDirectory) ??
                    GitCredentials.HostKeyProblem(error.Message) ?? "No se pudo conectar o sincronizar el repositorio configurado.", clock.GetUtcNow() + delay, rejected);
                logger.LogWarning("No se pudo iniciar o mantener la sincronización de {Repository} ({ErrorType}).",
                    Id, error.GetType().Name);
                await Task.Delay(delay, clock, stopping);
                delaySeconds = (int)Math.Min(2L * delaySeconds, installation.SyncRetryMaxSeconds);
            }
        }
    }

    private void Prepare(VaultSyncRevisionChange change)
    {
        PrepareOrRecordFailure(change.Current);
        revisionChanged();
    }

    private void PrepareOrRecordFailure(string revision)
    {
        lock (_derivedGate)
        {
            if (_derived is not null && _derived.Commit != revision)
            {
                _previous = _derived;
            }
            try
            {
                var discovered = new VaultDiscoverer().DiscoverRevision(_root, revision);
                var vaults = discovered.Vaults.Select(vault =>
                {
                    if (!_indexes.TryGetValue(vault.Name, out var index))
                    {
                        _indexes.Add(vault.Name, index = new VaultSearchIndex(vault));
                    }
                    var update = index.Update(revision);
                    if (update.Status.Availability != SearchIndexAvailability.Current)
                    {
                        logger.LogWarning("Índice no disponible en {Repository}/{Vault} para {Revision}.",
                            Id, vault.Name, revision);
                    }
                    return new IndexedVault(vault, index, update.Status);
                }).ToArray();
                _derived = new(revision, vaults, discovered.Diagnostics, null);
            }
            catch (Exception error) when (IsOperational(error))
            {
                logger.LogWarning("No se pudo preparar {Repository}@{Revision} ({ErrorType}).",
                    Id, revision, error.GetType().Name);
                _derived = new(revision, [], [], "No se pudo inspeccionar la revisión del repositorio.");
            }
        }
    }

    internal DerivedRevision EnsurePrepared(string revision, bool retry)
    {
        lock (_derivedGate)
        {
            if (_derived?.Commit != revision || retry && (_derived.Error is not null ||
                    _derived.Vaults.Any(vault =>
                        vault.Index.GetStatus(revision).Availability != SearchIndexAvailability.Current)))
            {
                PrepareOrRecordFailure(revision);
            }
            return _derived!;
        }
    }

    internal DerivedRevision? ReadRevision()
    {
        if (Writer is not { } writer)
        {
            return null;
        }
        lock (_derivedGate)
        {
            string revision;
            try
            {
                revision = writer.Revision;
            }
            catch (Exception error) when (IsOperational(error))
            {
                logger.LogWarning("No se pudo leer la revisión actual de {Repository} ({ErrorType}).",
                    Id, error.GetType().Name);
                return null;
            }
            if (_derived is { } derived && derived.Commit == revision)
            {
                return derived;
            }
            if (_previous is { } previous && previous.Commit == revision)
            {
                return previous;
            }
            return new(revision, [], [], "La revisión está cambiando.");
        }
    }

    internal async Task RetryIndexAsync(CancellationToken stopping)
    {
        if (Writer is { } writer)
        {
            try
            {
                await writer.ReadCheckoutAsync(() =>
                    Task.FromResult(EnsurePrepared(writer.Revision, retry: true)), stopping);
            }
            catch (Exception error) when (IsOperational(error))
            {
                logger.LogWarning("No se pudo reintentar el índice de {Repository} ({ErrorType}).",
                    Id, error.GetType().Name);
            }
        }
    }

    internal Task<SearchIndexUpdate> RebuildIndexAsync(string vaultName, CancellationToken cancellationToken)
    {
        var writer = Writer ?? throw new IOException("El repositorio todavía no está disponible.");
        return writer.ReadCheckoutAsync(() =>
        {
            var revision = EnsurePrepared(writer.Revision, retry: false);
            lock (_derivedGate)
            {
                var vault = revision.Vaults.SingleOrDefault(item => item.Vault.Name == vaultName) ??
                    throw new KeyNotFoundException("El vault no está disponible para reconstruir su índice.");
                var updated = vault.Index.Update(revision.Commit, rebuild: true);
                _derived = revision with
                {
                    Vaults = revision.Vaults.Select(item => item == vault ? item with { Status = updated.Status } : item).ToArray()
                };
                if (updated.Status.Availability != SearchIndexAvailability.Current)
                {
                    logger.LogWarning("No se pudo reconstruir el índice de {Repository}/{Vault}.", Id, vaultName);
                }
                return Task.FromResult(updated);
            }
        }, cancellationToken);
    }

    internal static bool IsOperational(Exception error) =>
        error is IOException or UnauthorizedAccessException or SqliteException;
}

internal sealed record WorkerFailure(string Error, DateTimeOffset NextAttempt, bool CredentialRejected = false);

internal sealed record IndexedVault(DiscoveredVault Vault, VaultSearchIndex Index, SearchIndexStatus Status);

internal sealed record DerivedRevision(string Commit, IReadOnlyList<IndexedVault> Vaults,
    IReadOnlyList<VaultDiscoveryDiagnostic> Diagnostics, string? Error);
