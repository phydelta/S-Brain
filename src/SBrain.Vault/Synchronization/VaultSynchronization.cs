using System.Collections.Concurrent;
using System.Threading.Channels;

namespace SBrain.Vault;

/// <summary>Escritor y sincronizador de un clon dedicado. Las lecturas se fijan a <see cref="Revision"/>.</summary>
public sealed partial class VaultSynchronization
{
    private static readonly ConcurrentDictionary<string, RepositoryGate> Writers =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, object> Cloners = new(Writers.Comparer);

    private sealed class RepositoryGate
    {
        internal readonly SemaphoreSlim Writer = new(1);
        internal readonly SemaphoreSlim Remote = new(1);
        internal readonly Channel<bool> Wake = Channel.CreateBounded<bool>(1);
        internal int Publish;
        internal int Running;
    }

    private readonly VaultSyncGit _git;
    private readonly VaultSyncStore _store;
    private readonly VaultSyncOptions _options;
    private readonly TimeProvider _time;
    private readonly string _bundles;
    private readonly Action<VaultSyncRevisionChange>? _prepareRevision;
    private readonly RepositoryGate _gate;
    // Solo se usa dentro del turno exclusivo de escritura.
    private VaultSyncRequest? _pending;
    private volatile bool _closed;
    private volatile StoragePause? _pause;

    /// <summary>Sincronización en espera por falta de espacio. Solo está en memoria: guardarla sería otra escritura.</summary>
    private sealed record StoragePause(string Error, DateTimeOffset NextAttempt);

    public VaultSynchronization(string repositoryPath, string stateDatabase, VaultSyncOptions options,
        Action<VaultSyncRevisionChange>? prepareRevision = null, TimeProvider? timeProvider = null,
        string? expectedRemote = null)
    {
        Validate(options);
        _options = options;
        VaultRemoteAccess.Register(repositoryPath, options.Access);
        _git = new VaultSyncGit(repositoryPath, options);
        if (expectedRemote is not null)
        {
            var actual = _git.Git.Text("config", "--get", $"remote.{options.Remote}.url").TrimEnd('\r', '\n');
            if (!string.Equals(actual, expectedRemote, StringComparison.Ordinal))
            {
                throw new IOException("El remoto del clon no coincide con la configuración de la instalación.");
            }
        }
        _time = timeProvider ?? TimeProvider.System;
        _prepareRevision = prepareRevision;
        var (database, data, clone) = StateLocation(_git.Root, stateDatabase);
        _bundles = Path.Combine(data, "bundles");
        _gate = Writers.GetOrAdd(_git.GitDirectory, _ => new RepositoryGate());
        _gate.Writer.Wait();
        try
        {
            _store = new VaultSyncStore(database, clone, options);
            var state = _store.Read();
            var isNew = _git.IsNew;
            if (state is null || isNew)
            {
                var upstream = _git.TrackingRevision ??
                    throw new IOException("Falta la revisión inicial del remoto; use un clon del repositorio configurado.");
                if (state is null)
                {
                    _store.Initialize(new(upstream), clone, options);
                }
                else
                {
                    Restore(state, upstream);
                }
            }

            if (isNew)
            {
                _git.ClearNew();
            }

            Recover();
        }
        finally
        {
            _gate.Writer.Release();
        }
    }

    /// <summary>Crea el clon. Si la base ya tiene estado del repositorio, porque se ha restaurado una copia o se ha perdido
    /// el clon, lo conserva y lo ajusta al clon nuevo (DEP-043, NFR-035).</summary>
    public static VaultSynchronization Clone(string remote, string repositoryPath, string stateDatabase,
        VaultSyncOptions options, Action<VaultSyncRevisionChange>? prepareRevision = null, TimeProvider? timeProvider = null,
        CancellationToken cancellationToken = default)
    {
        Validate(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(remote);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(repositoryPath));
        var parent = Directory.GetParent(root)?.FullName ??
            throw new ArgumentException("Indique una ruta para el clon dentro del volumen de datos.", nameof(repositoryPath));
        var (database, _, clone) = StateLocation(root, stateDatabase);
        lock (Cloners.GetOrAdd(database + '\0' + options.Id, _ => new object()))
        {
            // Dentro del turno: otra alta simultánea puede haberlo creado, y al fallar se borraría.
            if (Directory.Exists(root) || File.Exists(root))
            {
                throw new IOException("Ya existe una entrada en la ruta del clon.");
            }

            // Rechaza el estado de otra rama o de un clon en otra ruta antes de crear nada.
            _ = new VaultSyncStore(database, clone, options);
            CheckStorage(options);
            Directory.CreateDirectory(parent);
            var git = new SourceGit(parent, skipSmudge: true, access: options.Access);
            try
            {
                git.Run(["clone", "--no-tags", "--single-branch", "--config", "core.autocrlf=false",
                    "--config", $"{VaultSyncGit.NewKey}=true", "--branch", options.Branch,
                    "--origin", options.Remote, "--", remote, root], cancellationToken: cancellationToken);
                new SourceGit(root).Run(["lfs", "install", "--local", "--skip-repo"]);
            }
            catch
            {
                // Un clon interrumpido se tomaría después por uno completo. Lo ha creado esta llamada y no tiene nada propio.
                DeleteIncomplete(root);
                throw;
            }
            return new(root, database, options, prepareRevision, timeProvider);
        }
    }

    private static void DeleteIncomplete(string root)
    {
        try
        {
            if (Directory.Exists(root))
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                }
                Directory.Delete(root, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Clones registrados en la base de estado, estén o no en la configuración actual.</summary>
    internal static IReadOnlyList<VaultSyncClone> Registered(string stateDatabase)
    {
        var data = Path.GetDirectoryName(Path.GetFullPath(stateDatabase))!;
        return VaultSyncStore.Registered(stateDatabase)
            .Select(clone => new VaultSyncClone(clone.Id, clone.Branch, Path.GetFullPath(clone.Clone, data))).ToArray();
    }

    /// <summary>Remoto y rama con los que se creó un clon.</summary>
    internal static (string Remote, string Branch) ReadTarget(string repositoryPath, string remote = "origin")
    {
        var git = new SourceGit(repositoryPath);
        var branch = git.Text("symbolic-ref", "HEAD").Trim();
        return (git.Text("config", "--get", $"remote.{remote}.url").TrimEnd('\r', '\n'),
            branch.StartsWith("refs/heads/", StringComparison.Ordinal) ? branch["refs/heads/".Length..] : branch);
    }

    /// <summary>Cambia la dirección del mismo repositorio remoto, por ejemplo de HTTPS a SSH.</summary>
    internal static void SetRemote(string repositoryPath, string url, string remote = "origin") =>
        new SourceGit(repositoryPath).Run(["remote", "set-url", remote, url]);

    /// <summary>Deja de admitir operaciones en esta instancia, porque el repositorio se retira o se abre con otra
    /// configuración: ninguna escritura que llegara tarde queda fuera de lo que se conserva al retirarlo.</summary>
    internal void Close() => _closed = true;

    private static (string Database, string Directory, string Clone) StateLocation(string root, string stateDatabase)
    {
        var database = Path.GetFullPath(stateDatabase);
        var relative = Path.GetRelativePath(root, database);
        if (relative != ".." && !relative.StartsWith($"..{Path.DirectorySeparatorChar}", VaultSyncGit.PathComparison))
        {
            throw new ArgumentException("La base de estado debe estar fuera del clon de contenido.", nameof(stateDatabase));
        }

        var data = Path.GetDirectoryName(database)!;
        Directory.CreateDirectory(data);
        return (database, data, Path.GetRelativePath(data, root));
    }

    public string Revision => _git.Revision;

    public byte[]? ReadFile(string revisionOrTree, string path)
    {
        CheckPath(path);
        if (!IsId(revisionOrTree))
        {
            throw new ArgumentException("Indique una revisión o un árbol Git completo.", nameof(revisionOrTree));
        }

        if (VaultSyncGit.Raw(path) is not null && _git.Tree(revisionOrTree).GetValueOrDefault(path) is { Mode: "100644" or "100755" } blob)
        {
            return _git.Version(blob, path)!.Content;
        }

        return _git.Files.Read(revisionOrTree, path);
    }

    public VaultSyncConflict? ReadConflict(string id) => _store.Conflict(id);

    /// <summary>
    /// Un conflicto para abrirlo y resolverlo (UI-053, SYNC-035). Si está abierto, la versión actual de cada fichero se
    /// lee en la revisión que se devuelve, en el mismo turno: lo guardado al crearlo puede estar superado por escrituras
    /// posteriores (SYNC-032), y resolver con esa revisión detecta cualquier cambio desde lo que se ha enseñado. Uno
    /// resuelto se devuelve tal como quedó.
    /// </summary>
    public Task<VaultSyncOpenedConflict?> OpenConflictAsync(string id, CancellationToken cancellationToken = default) =>
        InTurn(() =>
        {
            if (_store.Conflict(id) is not { } conflict)
            {
                return null;
            }

            var head = Revision;
            if (conflict.Resolution is not null)
            {
                return new VaultSyncOpenedConflict(conflict, head);
            }

            var tree = _git.Tree(head);
            return new VaultSyncOpenedConflict(conflict with
            {
                Files = conflict.Files.Select(file => file with { Current = Version(tree, file.Path) }).ToArray()
            }, head);
        }, cancellationToken);

    public IReadOnlyList<string> ListConflicts(bool onlyOpen = true) => _store.ConflictIds(onlyOpen);

    public Task<VaultSyncStatus> GetStatusAsync(CancellationToken cancellationToken = default) =>
        InTurn(() => Status(State()), cancellationToken, closed: true);

    /// <summary>Fija el checkout para una inspección local que no vuelve a pedir el turno.</summary>
    public async Task<T> ReadCheckoutAsync<T>(Func<Task<T>> inspect, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(inspect);
        await _gate.Writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            CheckOpen();
            return await inspect().ConfigureAwait(false);
        }
        finally
        {
            _gate.Writer.Release();
        }
    }

    public async Task<VaultSyncStatus> SyncNowAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            return await Synchronize(force: true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Wake.Writer.TryWrite(true);
        }
    }

    /// <summary>Arranca con una sincronización y mantiene el sondeo hasta que se cancela.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _gate.Running, 1) != 0)
        {
            throw new InvalidOperationException("El sondeo de este repositorio ya se está ejecutando.");
        }

        try
        {
            var status = await Synchronize(force: true, cancellationToken).ConfigureAwait(false);
            while (!cancellationToken.IsCancellationRequested)
            {
                using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                var delay = status.NextAttempt is { } attempt
                    ? Task.Delay(MaxZero(attempt - _time.GetUtcNow()), _time, timer.Token)
                    : Task.Delay(Timeout.InfiniteTimeSpan, _time, timer.Token);
                var changed = _gate.Wake.Reader.WaitToReadAsync(timer.Token).AsTask();
                await Task.WhenAny(delay, changed).ConfigureAwait(false);
                await timer.CancelAsync().ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                while (_gate.Wake.Reader.TryRead(out _))
                {
                }

                status = await Synchronize(force: false, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
        finally
        {
            Volatile.Write(ref _gate.Running, 0);
        }
    }

    public async Task<string> AdoptRemoteAsync(bool confirmed, CancellationToken cancellationToken = default)
    {
        await _gate.Remote.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            CheckStorage();
            if (!confirmed || State().Phase != VaultSyncPhase.Stopped)
            {
                throw new InvalidOperationException("La adopción requiere una sincronización detenida y confirmación del propietario.");
            }

            var received = await Task.Run(() => _git.Fetch(cancellationToken), cancellationToken).ConfigureAwait(false);
            return await InTurn(() =>
            {
                var bundle = _git.Bundle(_bundles, _time.GetLocalNow());
                Integrate(State() with
                {
                    Published = null, PushInFlight = null, LastBundle = bundle, Phase = VaultSyncPhase.Ok,
                    Error = null, Failures = 0, NextAttempt = _time.GetUtcNow()
                }, received, adoption: true);
                Wake();
                return bundle;
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Remote.Release();
        }
    }

    /// <summary>Conserva la rama antes de retirar un repositorio con commits aún no publicados.</summary>
    public Task<string?> BundlePendingAsync(CancellationToken cancellationToken = default) =>
        InTurn(() =>
        {
            CheckStorage();
            var state = State();
            if (_git.Pending(state.Upstream, Revision).Length == 0)
            {
                return null;
            }

            var bundle = _git.Bundle(_bundles, _time.GetLocalNow());
            _store.Save(state with { LastBundle = bundle });
            return bundle;
        }, cancellationToken);

    private async Task<VaultSyncStatus> Synchronize(bool force, CancellationToken cancellationToken)
    {
        await _gate.Remote.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var active = Interlocked.Exchange(ref _gate.Publish, 0) != 0;
            var current = await InTurn(() =>
            {
                var state = State();
                if (state.Phase == VaultSyncPhase.Stopped ||
                    (!force && state.NextAttempt > _time.GetUtcNow() &&
                    (state.Phase == VaultSyncPhase.Retrying || !active)))
                {
                    return Status(state);
                }

                return null;
            }, cancellationToken).ConfigureAwait(false);
            if (current is not null)
            {
                return current;
            }

            // Recibir del remoto también escribe en el clon y en la base; lo pendiente se publica al recuperar espacio.
            _pause = _options.StorageProblem?.Invoke() is { } problem
                ? new(problem, _time.GetUtcNow().AddSeconds(_options.IntervalSeconds)) : null;
            return _pause is null
                ? await Exchange(cancellationToken).ConfigureAwait(false)
                : await InTurn(() => Status(State()), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Remote.Release();
        }
    }

    private async Task<VaultSyncStatus> Exchange(CancellationToken cancellationToken)
    {
        string received;
        try
        {
            received = await Task.Run(() => _git.Fetch(cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        catch (SourceGitException error)
        {
            return await InTurn(() => Retry(State(), error.Message), cancellationToken).ConfigureAwait(false);
        }

        while (true)
        {
            var (local, status) = await InTurn(() => PreparePush(received), cancellationToken).ConfigureAwait(false);
            if (status is not null)
            {
                return status;
            }

            try
            {
                await Task.Run(() => _git.Publish(local!, received, cancellationToken), cancellationToken).ConfigureAwait(false);
                return await InTurn(() => Success(State() with { Upstream = local!, Published = local }),
                    CancellationToken.None).ConfigureAwait(false);
            }
            catch (SourceGitException publishError)
            {
                string refreshed;
                try
                {
                    refreshed = await Task.Run(() => _git.Fetch(cancellationToken), cancellationToken).ConfigureAwait(false);
                }
                catch (SourceGitException fetchError)
                {
                    return await InTurn(() => Retry(State(), $"{publishError.Message}\n{fetchError.Message}"),
                        cancellationToken).ConfigureAwait(false);
                }

                if (refreshed == received)
                {
                    return await InTurn(() => Retry(State(), publishError.Message), cancellationToken).ConfigureAwait(false);
                }

                received = refreshed;
            }
        }
    }

    private (string? Local, VaultSyncStatus? Status) PreparePush(string received)
    {
        var state = State();
        if (state.PushInFlight is { } attempted &&
            (_git.Ancestor(attempted, received) || _git.TrackingRevision == attempted))
        {
            state = state with { Published = attempted, PushInFlight = null };
            _store.Save(state);
        }

        if (state.Published is { } published && !_git.Ancestor(published, received))
        {
            state = state with
            {
                Phase = VaultSyncPhase.Stopped, NextAttempt = null,
                Error = $"La rama remota ya no contiene el último commit publicado ({published})."
            };
            _store.Save(state);
            return (null, Status(state));
        }

        state = Integrate(state, received);
        var local = Revision;
        if (local == received)
        {
            return (null, Success(state));
        }

        _store.Save(state with { PushInFlight = local });
        return (local, null);
    }

    private VaultSyncStatus Success(SyncState state)
    {
        var now = _time.GetUtcNow();
        state = state with
        {
            Phase = VaultSyncPhase.Ok, LastSuccess = now, NextAttempt = now.AddSeconds(_options.IntervalSeconds),
            Error = null, Failures = 0, PushInFlight = null
        };
        _store.Save(state);
        return Status(state);
    }

    private SyncState Integrate(SyncState state, string remote, bool adoption = false)
    {
        var old = Revision;
        var pending = _git.Pending(state.Upstream, old);
        if (!adoption && (old == remote || _git.Ancestor(state.Upstream, remote) && _git.Ancestor(remote, old)))
        {
            var observed = state with { Upstream = remote };
            _store.Save(observed);
            return observed;
        }

        var current = remote;
        var remaps = new Dictionary<string, string>(StringComparer.Ordinal);
        var conflicts = new List<VaultSyncConflict>();
        var withdrawn = new HashSet<string>(StringComparer.Ordinal);
        var batch = Guid.NewGuid().ToString("N");
        var now = _time.GetLocalNow();
        foreach (var original in pending.Where(revision => !_git.Ancestor(revision, remote)))
        {
            var info = _git.CommitInfo(original);
            var parentTree = _git.Tree(info.Parent);
            var originalTree = _git.Tree(original);
            var currentTree = _git.Tree(current);
            var changed = VaultSyncGit.Changed(parentTree, originalTree);
            if (changed.Length == 0 && VaultCommitMessage.Trailer(info.Trailers, "Reviewed") is { } reviewed &&
                VaultCommitMessage.Vault(info.Trailers) is { } reviewedVault &&
                !SamePage(parentTree, currentTree, reviewedVault, reviewed))
            {
                // El propietario revisó otra versión: la que llega del remoto no queda revisada (FM-021).
                remaps.Add(original, current);
                continue;
            }
            var paths = changed.Where(path => !Generated(path)).ToArray();
            var incoming = paths.ToDictionary(path => path, originalTree.GetValueOrDefault, StringComparer.Ordinal);
            var collisions = Collisions(parentTree, currentTree, incoming);
            collisions.UnionWith(paths.Where(withdrawn.Contains));
            var vault = VaultCommitMessage.Vault(info.Trailers) ?? Vaults(paths).FirstOrDefault() ?? _options.Id;
            var logs = AppendedLogs(parentTree, originalTree);
            string? obstruction = null;
            if (collisions.Count == 0)
            {
                try
                {
                    var tree = changed.Length == 0 ? _git.WriteTree(current, incoming) :
                        Apply(current, PreserveModes(incoming, parentTree, currentTree),
                            Vaults(paths).Concat(info.Trailers.Where(tag => tag.Key == "S-Brain-Vault").Select(tag => tag.Value)),
                            logs, info.Parent, originalTree);
                    var next = _git.Commit(tree, current, info.Message, info.Author, now);
                    if (original != next)
                    {
                        remaps.Add(original, next);
                    }

                    current = next;
                    continue;
                }
                catch (GeneratedFileObstructed error)
                {
                    obstruction = error.Message;
                }
            }

            conflicts.Add(MakeConflict(vault, info.Parent, VaultSyncConflictOrigin.Sync, null, original, info.Message,
                info.Author, info.Trailers, parentTree, currentTree, incoming, collisions, logs, batch, conflicts.Count, now)
                with { Obstruction = obstruction });
            withdrawn.UnionWith(paths);
        }

        var updated = state with { Upstream = remote };
        Activate(old, current, updated, remaps, conflicts);
        return updated;
    }

    private VaultSyncStatus Retry(SyncState state, string error)
    {
        var failures = Math.Min(state.Failures + 1, 31);
        var seconds = Math.Min((long)_options.IntervalSeconds << (failures - 1), _options.RetryMaxSeconds);
        state = state with
        {
            Phase = VaultSyncPhase.Retrying, Failures = failures, Error = error,
            NextAttempt = _time.GetUtcNow().AddSeconds(seconds)
        };
        _store.Save(state);
        return Status(state);
    }

    private VaultSyncStatus Status(SyncState state)
    {
        var pending = _git.Pending(state.Upstream, Revision);
        DateTimeOffset? oldest = pending.Length > 0 ? pending.Min(_git.Date) : null;
        // Una pausa vencida no cuenta: el sondeo la tomaría por un intento pendiente y no esperaría al guardado.
        var pause = state.Phase != VaultSyncPhase.Stopped && _pause is { } active && active.NextAttempt > _time.GetUtcNow()
            ? active : null;
        return new(pause is null ? state.Phase : VaultSyncPhase.Retrying, state.LastSuccess,
            pause?.NextAttempt ?? state.NextAttempt, pause?.Error ?? state.Error, pending, oldest,
            _store.ConflictIds(true), state.Phase == VaultSyncPhase.Stopped || _time.GetUtcNow() - oldest > TimeSpan.FromMinutes(10),
            state.LastBundle);
    }

    private void Activate(string previous, string current, SyncState state,
        IReadOnlyDictionary<string, string>? remaps = null, IReadOnlyList<VaultSyncConflict>? conflicts = null,
        bool worktreePrepared = false, VaultSyncReceipt? receipt = null, VaultProposalDecision? decision = null)
    {
        if (!worktreePrepared)
        {
            _git.CheckClean();
        }

        Prepare(previous, current);
        var transition = new SyncTransition(previous, current, state, remaps ?? new Dictionary<string, string>(),
            conflicts ?? [], receipt, decision);
        _store.Plan(transition);
        if (worktreePrepared && previous != current)
        {
            _git.Git.Run(["update-ref", "-m", "S-Brain: escritura", _git.Branch, current, previous]);
        }
        else
        {
            _git.Move(previous, current);
        }

        _store.Finish(transition);
    }

    private void Prepare(string previous, string current)
    {
        if (previous != current && _prepareRevision is not null)
        {
            _prepareRevision(new(previous, current, VaultSyncGit.Changed(_git.Tree(previous), _git.Tree(current))));
        }
    }

    private void Recover()
    {
        if (_store.Transition() is not { } change)
        {
            return;
        }

        var local = Revision;
        if (local == change.Old)
        {
            Prepare(local, change.New);
            _git.Move(local, change.New);
        }
        else if (local != change.New)
        {
            throw new IOException("La rama del clon cambió fuera de S-Brain durante una transición pendiente.");
        }

        _store.Finish(change);
    }

    /// <summary>Ajusta a un clon recién creado el estado de otro que ya no existe (NFR-035). Los commits que solo estaban
    /// en aquel se han perdido: no se conserva nada que los dé por hechos, pero sí las versiones guardadas en conflictos
    /// (ALC-042). Se puede repetir tras una interrupción.</summary>
    private void Restore(SyncState state, string upstream)
    {
        var (commits, resolved, approved) = _git.History(Revision);
        if (_store.Transition() is { } change)
        {
            var kept = commits.Contains(change.New);
            state = kept ? change.State : state;
            _store.Finish(kept ? change : new(change.Old, change.New, state, new Dictionary<string, string>(),
                change.Conflicts.Where(conflict => conflict.Resolution is null).ToArray()));
        }

        var conflicts = _store.ConflictIds(onlyOpen: false).Select(id => _store.Conflict(id)!).ToArray();
        // El commit que resolvió un conflicto pudo salir de la rama: entonces lo conserva otro conflicto.
        var withdrawn = conflicts.Select(conflict => conflict.WithdrawnCommit).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var reopened = conflicts
            .Where(conflict => conflict.Resolution?.Commit is { } commit && !resolved.Contains(conflict.Id) &&
                !withdrawn.Contains(commit) && !withdrawn.Contains(_store.ResolveRemap(commit)))
            .Select(conflict => conflict with { Resolution = null }).ToArray();
        var lostApprovals = _store.Proposals.List()
            .Where(proposal => proposal.Repository == _options.Id && proposal.Commit is { } commit &&
                !approved.Contains(proposal.Id) && !withdrawn.Contains(commit) && !withdrawn.Contains(_store.ResolveRemap(commit)))
            .Select(proposal => proposal.Id).ToArray();
        var lost = _store.Receipts().Where(receipt =>
            receipt.Outcome is not (VaultSyncWriteOutcome.Conflict or VaultSyncWriteOutcome.Proposed) &&
            !commits.Contains(_store.ResolveRemap(receipt.Revision))).Select(receipt => receipt.Key).ToArray();
        // Sin el último publicado en el remoto no hay nada que proteger: el clon nuevo no tiene commits propios (SYNC-020).
        var published = new[] { state.PushInFlight, state.Published }.FirstOrDefault(commit => commit is not null && commits.Contains(commit));
        _store.Restore(new(upstream, published, LastSuccess: state.LastSuccess,
            LastBundle: File.Exists(state.LastBundle) ? state.LastBundle : null), reopened, lost, lostApprovals);
    }

    private async Task<T> InTurn<T>(Func<T> action, CancellationToken cancellationToken, bool closed = false)
    {
        await _gate.Writer.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!closed)
            {
                CheckOpen();
            }
            return await Task.Run(() =>
            {
                Recover();
                return action();
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Writer.Release();
        }
    }

    private void CheckOpen()
    {
        if (_closed)
        {
            throw new IOException("La configuración del repositorio ha cambiado o se ha retirado; repita la operación.");
        }
    }

    private void CheckStorage() => CheckStorage(_options);

    private static void CheckStorage(VaultSyncOptions options)
    {
        if (options.StorageProblem?.Invoke() is { } problem)
        {
            throw new StorageFullException(problem);
        }
    }

    private void Wake()
    {
        Volatile.Write(ref _gate.Publish, 1);
        _gate.Wake.Writer.TryWrite(true);
    }

    private SyncState State() => _store.Read() ?? throw new IOException("Falta el estado de sincronización del repositorio.");

    private static TimeSpan MaxZero(TimeSpan time) => time < TimeSpan.Zero ? TimeSpan.Zero : time;

    private static bool IsId(string revision) => revision.Length is 40 or 64 && revision.All(char.IsAsciiHexDigit);

    private static void Validate(VaultSyncOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!PageNames.IsValid(options.Id, 64) || !SourcePaths.IsPortableSegment(options.Id) ||
            string.IsNullOrWhiteSpace(options.Branch) || options.Branch.StartsWith('-') ||
            string.IsNullOrWhiteSpace(options.Remote) || options.Remote.StartsWith('-') ||
            options.Remote.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('-' or '_' or '.')) ||
            options.IntervalSeconds is < 15 or > 3600 || options.RetryMaxSeconds < 1 ||
            string.IsNullOrWhiteSpace(options.OwnerName) || string.IsNullOrWhiteSpace(options.OwnerEmail))
        {
            throw new ArgumentException("La configuración de sincronización no es válida.", nameof(options));
        }
    }
}
