using System.Text;

namespace SBrain.Vault;

public sealed partial class VaultSynchronization
{
    public Task<VaultCreation> CreateVaultAsync(string name, string language, string? title = null,
        IEnumerable<string>? otherRepositories = null, CancellationToken cancellationToken = default) =>
        InTurn(() =>
        {
            CheckStorage();
            _git.CheckClean();
            return new VaultRepository(_git.Root, _options, _time, CommitPrepared)
                .Create(name, language, title, otherRepositories);
        }, cancellationToken);

    public Task<SourceRegistrationResult> RegisterSourceAsync(DiscoveredVault vault, SourceRegistration request,
        long maxBytes = SourceRepository.DefaultMaxBytes, CancellationToken cancellationToken = default) =>
        RegisterSourceAsync(vault, request, null, maxBytes, cancellationToken);

    /// <summary>Con <paramref name="idempotency"/>, un reintento dentro del plazo devuelve la fuente ya registrada sin
    /// volver a escribir; el <c>Payload</c> guardado es la clave de cita confirmada.</summary>
    public Task<SourceRegistrationResult> RegisterSourceAsync(DiscoveredVault vault, SourceRegistration request,
        VaultSyncRequest? idempotency, long maxBytes = SourceRepository.DefaultMaxBytes,
        CancellationToken cancellationToken = default) =>
        InTurn(() =>
        {
            var sources = new SourceRepository(_git.Root, maxBytes);
            if (idempotency is not null && _store.Receipt(idempotency.Key, ReceiptCutoff()) is { } receipt)
            {
                if (receipt.Proposal is { } proposal)
                {
                    return ReplayProposedSource(proposal);
                }

                var commit = _store.ResolveRemap(receipt.Revision);
                var source = sources.ReadCatalog(vault).Find(receipt.Payload!);
                return new SourceRegistrationResult(source, commit, null, source is null
                    ? [new("source-not-found", receipt.Payload!, "La fuente registrada con ese request_id ya no está en el catálogo.")]
                    : [], Replayed: true);
            }

            CheckStorage();
            if (request.AgentToken is not null && VaultWritePolicies.Decide(ConfigAt(Revision, vault.Name),
                    VaultWritePolicies.RegisterSource, [], requested: false) is { } reason)
            {
                return ProposeSource(vault, request, reason, idempotency, sources);
            }

            _git.CheckClean();
            _pending = idempotency;
            try
            {
                return sources.Register(vault, request, null, _options, _time, CommitPrepared);
            }
            finally
            {
                _pending = null;
            }
        }, cancellationToken);

    public Task<string?> RegenerateIndexAsync(DiscoveredVault vault, CancellationToken cancellationToken = default) =>
        InTurn(() =>
        {
            CheckStorage();
            _git.CheckClean();
            return new VaultRepository(_git.Root, _options, _time, CommitPrepared).RegenerateIndex(vault);
        }, cancellationToken);

    private string CommitPrepared(string parent, string tree, string message, GitAuthor author, DateTimeOffset date)
    {
        var commit = _git.Commit(tree, parent, message, author, date);
        var receipt = _pending is { } pending
            ? Receipt(pending with { Payload = VaultCommitMessage.Trailer(VaultCommitMessage.Trailers(_git.Git, message), "Source") },
                VaultSyncWriteOutcome.Confirmed, commit, null)
            : null;
        Activate(parent, commit, State(), worktreePrepared: true, receipt: receipt,
            decision: _pendingDecision is { } decision ? decision with { Commit = commit } : null);
        Wake();
        return commit;
    }

    public Task<VaultSyncWriteResult> WriteAsync(VaultSyncWrite write, VaultSyncValidator validate,
        CancellationToken cancellationToken = default) => WriteAsync(write, validate, null, cancellationToken);

    /// <summary>Con <paramref name="idempotency"/>, un reintento en las 24 horas siguientes devuelve el resultado
    /// confirmado o el conflicto guardado sin volver a validar, confirmar ni registrar nada.</summary>
    public Task<VaultSyncWriteResult> WriteAsync(VaultSyncWrite write, VaultSyncValidator validate,
        VaultSyncRequest? idempotency, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(write);
        ArgumentNullException.ThrowIfNull(validate);
        return InTurn(() => Replay(idempotency) ?? Write(write, validate, idempotency), cancellationToken);
    }

    private VaultSyncWriteResult? Replay(VaultSyncRequest? idempotency)
    {
        if (idempotency is null || _store.Receipt(idempotency.Key, ReceiptCutoff()) is not { } receipt)
        {
            return null;
        }

        if (receipt.Proposal is { } proposal)
        {
            return new(VaultSyncWriteOutcome.Proposed, Revision, Replayed: true, Payload: receipt.Payload, ProposalId: proposal);
        }

        return receipt.Outcome == VaultSyncWriteOutcome.Conflict
            ? new(VaultSyncWriteOutcome.Conflict, Revision, receipt.Conflict, _store.Conflict(receipt.Conflict!)?.Files,
                Replayed: true, Payload: receipt.Payload)
            : new(receipt.Outcome, _store.ResolveRemap(receipt.Revision), Replayed: true, Payload: receipt.Payload);
    }

    private static bool SamePage(IReadOnlyDictionary<string, SyncBlob> one, IReadOnlyDictionary<string, SyncBlob> other,
        string vault, string page)
    {
        KeyValuePair<string, SyncBlob>[] Find(IReadOnlyDictionary<string, SyncBlob> tree) => tree.Where(item =>
            item.Key.StartsWith($"{vault}/wiki/", StringComparison.Ordinal) &&
            item.Key.EndsWith($"/{page}.md", StringComparison.Ordinal)).OrderBy(item => item.Key, StringComparer.Ordinal).ToArray();
        return Find(one).SequenceEqual(Find(other));
    }

    private DateTimeOffset ReceiptCutoff() => _time.GetUtcNow() - VaultSyncRequest.Retention;

    private VaultSyncReceipt Receipt(VaultSyncRequest request, VaultSyncWriteOutcome outcome, string revision,
        string? conflict, string? proposal = null) =>
        new(request.Key, outcome, revision, conflict, request.Payload, _time.GetUtcNow(), proposal);

    public Task<VaultSyncWriteResult> ResolveAsync(string id, string openedAt, IReadOnlyList<VaultSyncChoice> choices,
        VaultSyncValidator validate, bool confirmDiscard = false, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(validate);
        return InTurn(() => Resolve(id, openedAt, choices, validate, confirmDiscard), cancellationToken);
    }

    /// <param name="propose">Propuesta en la que queda la escritura si es válida, en lugar de confirmarse. No comprueba
    /// la base: un choque se descubre al aprobarla (SYNC-006, SYNC-033).</param>
    private VaultSyncWriteResult Write(VaultSyncWrite write, VaultSyncValidator validate, VaultSyncRequest? idempotency = null,
        (VaultProposal Proposal, VaultOperationRequest Request)? propose = null)
    {
        CheckStorage();
        var head = Revision;
        if (write.Commit.Operation is VaultSyncOperation.CreateVault or VaultSyncOperation.RegisterSource)
        {
            throw new ArgumentException("Use la operación tipada de creación del vault o registro de fuente.", nameof(write));
        }

        if (write.Commit.Operation == VaultSyncOperation.Review && (write.Files.Count != 0 || write.Log?.Count > 0))
        {
            throw new ArgumentException("Una revisión no lleva cambios de ficheros.", nameof(write));
        }

        var message = VaultCommitMessage.Format(write.Commit);
        var now = _time.GetLocalNow();
        var author = VaultCommitMessage.Author(write.Commit, _options) with { Date = now };
        var current = _git.Tree(head);
        var baseRevision = Translate(write.Base, head);
        var basis = baseRevision is null ? null : _git.Tree(baseRevision);
        if (write.Commit.Operation == VaultSyncOperation.Review)
        {
            // Solo se da por revisado lo que el propietario tenía delante.
            if (basis is null || !SamePage(basis, current, write.Commit.Vault, write.Commit.Page!))
            {
                return new(VaultSyncWriteOutcome.Stale, head);
            }
        }
        var incoming = Incoming(write, basis);

        var logs = write.Log ?? [];
        if (logs.Any(log => !InScope(write.Commit, $"{log.Vault}/{VaultFiles.Log}")))
        {
            throw new ArgumentException("Hay una entrada de log fuera del ámbito de la operación.", nameof(write));
        }

        var vaults = write.Commit.Operation == VaultSyncOperation.Review ? [] : OperationVaults(write.Commit);
        var candidateBase = baseRevision ?? head;
        var errors = ValidateCandidate(candidateBase, incoming, vaults, logs, write.Commit, validate, out var candidate);
        if (errors.Count > 0)
        {
            return new(VaultSyncWriteOutcome.Invalid, head, Errors: errors);
        }

        var collisions = Collisions(basis, current, incoming);
        if (collisions.Count > 0 && propose is null)
        {
            var origin = write.Commit.Proposal is not null ? VaultSyncConflictOrigin.Proposal : VaultSyncConflictOrigin.AgentWrite;
            var conflict = MakeConflict(write.Commit.Vault, write.Base, origin, write.Commit, null, message, author,
                VaultCommitMessage.Trailers(_git.Git, message), basis, current, incoming, collisions, logs, null, 0, now);
            if (write.Commit.Actor == VaultSyncActor.Owner && write.Commit.Proposal is null)
            {
                return new(VaultSyncWriteOutcome.Stale, head, Files: conflict.Files);
            }

            _store.Save(conflict, idempotency is null ? null
                : Receipt(idempotency, VaultSyncWriteOutcome.Conflict, head, conflict.Id));
            return new(VaultSyncWriteOutcome.Conflict, head, conflict.Id, conflict.Files, Payload: idempotency?.Payload);
        }

        if (candidateBase != head && collisions.Count == 0)
        {
            errors = ValidateCandidate(head, PreserveModes(incoming, basis!, current), vaults, logs, write.Commit, validate,
                out candidate);
            if (errors.Count > 0)
            {
                return new(VaultSyncWriteOutcome.Invalid, head, Errors: errors);
            }
        }

        if (write.Commit.Operation != VaultSyncOperation.Review && collisions.Count == 0 &&
            VaultSyncGit.Changed(current, _git.Tree(candidate)).Length == 0)
        {
            return new(VaultSyncWriteOutcome.Unchanged, head);
        }

        if (propose is var (proposal, request))
        {
            _store.Save(proposal, request, idempotency is null ? null
                : Receipt(idempotency, VaultSyncWriteOutcome.Proposed, head, null, proposal.Id));
            return new(VaultSyncWriteOutcome.Proposed, head, Payload: idempotency?.Payload, ProposalId: proposal.Id);
        }

        var commit = _git.Commit(candidate, head, message, author, now);
        Activate(head, commit, State(), receipt: idempotency is null ? null
            : Receipt(idempotency, VaultSyncWriteOutcome.Confirmed, commit, null));
        Wake();
        return new(VaultSyncWriteOutcome.Confirmed, commit, Payload: idempotency?.Payload, Operation: write.Commit);
    }

    private VaultSyncWriteResult Resolve(string id, string openedAt, IReadOnlyList<VaultSyncChoice> choices,
        VaultSyncValidator validate, bool confirmDiscard)
    {
        CheckStorage();
        var head = Revision;
        var conflict = _store.Conflict(id) ?? throw new KeyNotFoundException($"No existe el conflicto '{id}'.");
        if (conflict.Resolution is not null)
        {
            throw new InvalidOperationException("El conflicto ya está resuelto.");
        }

        var byPath = new Dictionary<string, VaultSyncChoice>(StringComparer.Ordinal);
        foreach (var choice in choices)
        {
            if (!Enum.IsDefined(choice.Kind) || !byPath.TryAdd(choice.Path, choice) ||
                !conflict.Files.Any(file => file.Collides && file.Path == choice.Path) ||
                (choice.Kind == VaultSyncChoiceKind.Edited && VaultSyncGit.Raw(choice.Path) is not null) ||
                (choice.Kind != VaultSyncChoiceKind.Edited && choice.Content is not null))
            {
                return new(VaultSyncWriteOutcome.Invalid, head, id, Errors: [$"Elección no válida para '{choice.Path}'."], Choices: choices);
            }
        }

        if (conflict.Files.Count(file => file.Collides) != byPath.Count)
        {
            return new(VaultSyncWriteOutcome.Invalid, head, id,
                Errors: ["Elija una versión para cada fichero en conflicto."], Choices: choices);
        }

        var current = _git.Tree(head);
        var baseRevision = Translate(openedAt, head);
        var opening = baseRevision is null ? null : _git.Tree(baseRevision);
        if (opening is null || conflict.Files.Any(file =>
                !PathStateEqual(opening, current, file.Path)))
        {
            return new(VaultSyncWriteOutcome.Stale, head, id,
                conflict.Files.Select(file => file with { Current = Version(current, file.Path) }).ToArray(),
                Choices: choices);
        }

        var rename = conflict.Operation ?? (conflict.Message.StartsWith("rename(", StringComparison.Ordinal)
            ? ReadOperation(conflict.Message, conflict.Vault) : null);
        if (rename is { Operation: VaultSyncOperation.Rename } && Late(conflict, rename, current) is { Count: > 0 } late)
        {
            var files = conflict.Files.Select(file => late.Contains(file.Path)
                ? file with { Current = Version(current, file.Path), Collides = true } : file).ToArray();
            _store.Save(conflict with { Files = files });
            return new(VaultSyncWriteOutcome.Stale, head, id,
                files.Select(file => file with { Current = Version(current, file.Path) }).ToArray(), Choices: choices);
        }

        var now = _time.GetLocalNow();
        if ((choices.Count != 0 || confirmDiscard) && choices.All(choice => choice.Kind == VaultSyncChoiceKind.Current))
        {
            if (!confirmDiscard)
            {
                return new(VaultSyncWriteOutcome.ConfirmationRequired, head, id, Choices: choices);
            }

            _store.Save(conflict with { Resolution = new(now, null, choices) },
                decision: Decided(conflict, VaultProposalState.Rejected, now));
            return new(VaultSyncWriteOutcome.Discarded, head, id);
        }

        var incoming = new Dictionary<string, SyncBlob?>(StringComparer.Ordinal);
        foreach (var file in conflict.Files)
        {
            var choice = byPath.GetValueOrDefault(file.Path);
            switch (choice?.Kind)
            {
                case VaultSyncChoiceKind.Current:
                    break;
                case VaultSyncChoiceKind.Edited:
                    incoming.Add(file.Path, choice.Content is null ? null :
                        _git.Blob(choice.Content, current.GetValueOrDefault(file.Path)?.Mode is "100755" ? "100755" : "100644"));
                    break;
                default:
                    try
                    {
                        incoming.Add(file.Path, file.Incoming is null ? null : _git.Restore(file.Incoming, file.Path));
                    }
                    catch (IOException error) when (file.Incoming?.Unavailable is not null)
                    {
                        return new(VaultSyncWriteOutcome.Invalid, head, id, Errors: [error.Message], Choices: choices);
                    }

                    break;
            }
        }

        var operation = conflict.Operation ?? ReadOperation(conflict.Message, conflict.Vault);
        var errors = ValidateCandidate(head, incoming, Vaults(conflict.Files.Select(file => file.Path)).Concat(OperationVaults(operation)),
            conflict.Log, operation, validate, out var tree);
        if (errors.Count > 0)
        {
            return new(VaultSyncWriteOutcome.Invalid, head, id, Errors: errors, Choices: choices);
        }

        var author = new GitAuthor(conflict.AuthorName, conflict.AuthorEmail, conflict.AuthorDate);
        var commit = _git.Commit(tree, head, VaultCommitMessage.Resolved(conflict.Message, id), author, now);
        Activate(head, commit, State(), conflicts: [conflict with { Resolution = new(now, commit, choices) }],
            decision: Decided(conflict, VaultProposalState.Approved, now, commit));
        Wake();
        return new(VaultSyncWriteOutcome.Confirmed, commit, id, Operation: operation with { Conflict = id });
    }

    /// <summary>Ficheros de un renombrado que no chocaban y han cambiado desde que se guardó el conflicto. Su versión
    /// entrante es la página de entonces con los enlaces reescritos: tomarla sin preguntar perdería esos cambios. Si es la
    /// página renombrada, también hay que decidir la nueva, que lleva su texto.</summary>
    private HashSet<string> Late(VaultSyncConflict conflict, VaultSyncCommit operation, IReadOnlyDictionary<string, SyncBlob> current)
    {
        static (string?, string?) State(VaultSyncVersion? version) => (version?.Mode, version?.ObjectId);
        var late = conflict.Files.Where(file => !file.Collides && Version(current, file.Path) is var now &&
            State(now) != State(file.Current) && State(now) != State(file.Incoming)).Select(file => file.Path)
            .ToHashSet(StringComparer.Ordinal);
        if (conflict.Files.Any(file => file.Incoming is null && late.Contains(file.Path)))
        {
            late.UnionWith(conflict.Files.Where(file => file.Incoming is not null && file.Base is null &&
                Path.GetFileNameWithoutExtension(file.Path) == operation.Page).Select(file => file.Path));
        }

        return late;
    }

    /// <summary>Resolver el conflicto de una propuesta la decide (SYNC-033). Uno de sincronización no: ya estaba aprobada.</summary>
    private static VaultProposalDecision? Decided(VaultSyncConflict conflict, VaultProposalState state, DateTimeOffset at,
        string? commit = null) =>
        conflict is { Origin: VaultSyncConflictOrigin.Proposal, Proposal: { } id } ? new(id, state, at, commit) : null;

    private Dictionary<string, SyncBlob?> Incoming(VaultSyncWrite write, IReadOnlyDictionary<string, SyncBlob>? basis)
    {
        var incoming = new Dictionary<string, SyncBlob?>(StringComparer.Ordinal);
        foreach (var edit in write.Files)
        {
            CheckPath(edit.Path);
            if (Generated(edit.Path) || !InScope(write.Commit, edit.Path) ||
                !incoming.TryAdd(edit.Path, edit.Content is null ? null
                    : _git.Blob(edit.Content, basis?.GetValueOrDefault(edit.Path)?.Mode is "100755" ? "100755" : "100644",
                        VaultSyncGit.Raw(edit.Path))))
            {
                throw new ArgumentException($"Ruta duplicada, generada o fuera del ámbito: '{edit.Path}'.", nameof(write));
            }
        }

        return incoming;
    }

    private IReadOnlyList<string> ValidateCandidate(string parent, IReadOnlyDictionary<string, SyncBlob?> edits,
        IEnumerable<string> vaults, IReadOnlyList<VaultSyncLogEntry> logs, VaultSyncCommit operation,
        VaultSyncValidator validate, out string candidate)
    {
        var original = _git.Tree(parent);
        var errors = edits.Where(edit => edit.Value is not null && HasObstruction(original, edit.Key, edits))
            .Select(edit => $"La ruta '{edit.Key}' coincide con un fichero padre o un directorio existente.").ToArray();
        if (errors.Length != 0)
        {
            candidate = parent;
            return errors;
        }

        try
        {
            candidate = Apply(parent, edits, vaults, logs);
        }
        catch (GeneratedFileObstructed error)
        {
            candidate = parent;
            return [error.Message];
        }

        return validate(operation, candidate, edits.Keys.ToArray());
    }

    private string Apply(string parent, IReadOnlyDictionary<string, SyncBlob?> edits, IEnumerable<string> vaults,
        IReadOnlyList<VaultSyncLogEntry> logs, string? originalParent = null,
        IReadOnlyDictionary<string, SyncBlob>? originalTree = null)
    {
        var candidate = _git.WriteTree(parent, edits);
        var generated = new Dictionary<string, SyncBlob?>(StringComparer.Ordinal);
        foreach (var name in vaults.Concat(logs.Select(log => log.Vault)).Distinct(StringComparer.Ordinal))
        {
            if (!SourcePaths.IsPortableSegment(name))
            {
                continue;
            }

            var marker = $"{name}/{VaultFiles.Marker}";
            var bytes = _git.Files.Read(candidate, marker, out _);
            if (bytes is null && originalParent is null)
            {
                continue;
            }

            var config = bytes is null ? null : new VaultLoader().LoadText(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')).Config;
            if (config is null && originalParent is not null && _git.Files.Read(originalParent, marker, out _) is { } previous)
            {
                config = new VaultLoader().LoadText(Encoding.UTF8.GetString(previous).TrimStart('\uFEFF')).Config;
            }

            var vault = new DiscoveredVault(name, _git.Root, Path.Combine(_git.Root, name),
                config ?? new VaultConfig(1, "es", null, null, null));
            var indexPath = $"{name}/{VaultFiles.Index}";
            if (config is not null)
            {
                _git.Files.Read(candidate, indexPath, out var blockedIndex);
                if (blockedIndex)
                {
                    throw new GeneratedFileObstructed(indexPath);
                }

                generated[indexPath] = _git.Blob(VaultIndex.Generate(vault, _git.Files.Wiki(candidate, name)));
            }

            var logPath = $"{name}/{VaultFiles.Log}";
            var currentLog = _git.Files.Read(candidate, logPath, out var nonRegular);
            var initialLog = currentLog is null && !nonRegular && originalTree is not null &&
                _git.Files.Read(originalParent, logPath, out _) is null
                ? originalTree.GetValueOrDefault(logPath) : null;
            if (initialLog?.Mode is "100644" or "100755" && logs.All(log => log.Vault != name))
            {
                generated[logPath] = initialLog;
            }

            foreach (var entry in logs.Where(log => log.Vault == name))
            {
                if (nonRegular)
                {
                    throw new GeneratedFileObstructed(logPath);
                }

                currentLog = VaultLog.Append(vault, currentLog, entry.Date, entry.Operation, entry.Title, entry.Fields);
                generated[logPath] = _git.Blob(currentLog);
            }
        }

        return _git.WriteTree(candidate, generated);
    }

    private IReadOnlyList<VaultSyncLogEntry> AppendedLogs(IReadOnlyDictionary<string, SyncBlob> previous,
        IReadOnlyDictionary<string, SyncBlob> original)
    {
        var logs = new List<VaultSyncLogEntry>();
        foreach (var path in VaultSyncGit.Changed(previous, original).Where(path => Generated(path) &&
                     path.EndsWith("/log.md", StringComparison.Ordinal)))
        {
            if (original.GetValueOrDefault(path) is not { Mode: "100644" or "100755" } next)
            {
                throw new IOException($"Se retiró '{path}' de una operación local; no se puede reaplicar el log.");
            }

            var added = _git.BlobBytes(next);
            var name = path[..path.IndexOf('/')];
            var placeholder = new DiscoveredVault(name, _git.Root, Path.Combine(_git.Root, name), new(1, "es", null, null, null));
            if (previous.GetValueOrDefault(path) is { Mode: "100644" or "100755" } prior)
            {
                var bytes = _git.BlobBytes(prior);
                if (!added.AsSpan().StartsWith(bytes))
                {
                    throw new IOException($"La operación local reescribió '{path}' en vez de anexar entradas.");
                }

                var start = bytes.Length;
                while (start < added.Length && added[start] == (byte)'\n')
                {
                    start++;
                }

                added = [.. VaultLog.Initial(placeholder), (byte)'\n', .. added.AsSpan(start)];
            }

            var read = VaultLog.Read(added);
            if (!read.IsValid)
            {
                throw new IOException($"No se pueden interpretar las entradas añadidas localmente en '{path}'.");
            }

            logs.AddRange(read.Entries.Select(entry => new VaultSyncLogEntry(name, entry.Date,
                Enum.Parse<VaultLogOperation>(entry.Operation, ignoreCase: true), entry.Title, entry.Fields)));
        }

        return logs;
    }

    private VaultSyncConflict MakeConflict(string vault, string basis, VaultSyncConflictOrigin origin,
        VaultSyncCommit? operation, string? withdrawn, string message, GitAuthor author,
        IReadOnlyList<KeyValuePair<string, string>> trailers,
        IReadOnlyDictionary<string, SyncBlob>? original, IReadOnlyDictionary<string, SyncBlob> current,
        IReadOnlyDictionary<string, SyncBlob?> incoming, IReadOnlySet<string> collisions, IReadOnlyList<VaultSyncLogEntry> log,
        string? batch, int sequence, DateTimeOffset now)
    {
        var attribution = VaultCommitMessage.Attribution(trailers);
        if (operation is null && VaultCommitMessage.Trailer(trailers, "Operation") is not null)
        {
            operation = ReadOperation(message, vault);
        }

        return new(Guid.NewGuid().ToString("N"), _options.Id, vault, origin, operation, withdrawn,
            message, attribution.Actor, attribution.Token, VaultCommitMessage.Trailer(trailers, "Proposal"), basis, now,
            incoming.Select(edit => new VaultSyncConflictFile(edit.Key, original is null ? null : Version(original, edit.Key),
                Version(current, edit.Key), _git.Version(edit.Value, edit.Key, allowMissingLfs: true),
                collisions.Contains(edit.Key))).ToArray(),
            log, batch, sequence, null, author.Name, author.Email, author.Date ?? now);
    }

    private VaultSyncVersion? Version(IReadOnlyDictionary<string, SyncBlob> tree, string path)
    {
        if (tree.TryGetValue(path, out var file))
        {
            return _git.Version(file, path, allowMissingLfs: true);
        }

        var descendants = tree.Where(pair => pair.Key.StartsWith(path + "/", StringComparison.Ordinal)).ToArray();
        if (descendants.Length == 0)
        {
            return null;
        }

        return new("040000", "", null);
    }

    private VaultSyncCommit ReadOperation(string message, string vault)
    {
        var tags = VaultCommitMessage.Trailers(_git.Git, message);
        string? Tag(string name) => VaultCommitMessage.Trailer(tags, name);
        var type = Tag("Operation") switch
        {
            "write-page" => VaultSyncOperation.WritePage,
            "ingest" => VaultSyncOperation.Ingest,
            "register-source" => VaultSyncOperation.RegisterSource,
            "query" => VaultSyncOperation.Query,
            "rename" => VaultSyncOperation.Rename,
            "delete" => VaultSyncOperation.Delete,
            "retire" => VaultSyncOperation.Retire,
            "add-asset" => VaultSyncOperation.AddAsset,
            "edit-rules" => VaultSyncOperation.EditRules,
            "accept-lint-exception" => VaultSyncOperation.AcceptLintException,
            "create-vault" => VaultSyncOperation.CreateVault,
            "regenerate-index" => VaultSyncOperation.RegenerateIndex,
            "review" => VaultSyncOperation.Review,
            "migrate" => VaultSyncOperation.Migrate,
            _ => throw new IOException("El commit no identifica una operación del catálogo de S-Brain.")
        };
        var actor = VaultCommitMessage.Attribution(tags);
        var paragraphs = message.TrimEnd('\r', '\n').Split("\n\n", StringSplitOptions.None);
        var lead = paragraphs[0];
        var scope = lead[(lead.IndexOf('(') + 1)..lead.IndexOf("): ", StringComparison.Ordinal)];
        var body = paragraphs.Length > 2 ? string.Join("\n\n", paragraphs.Skip(1).SkipLast(1)) : null;
        return new(type, vault, lead[(lead.IndexOf("): ", StringComparison.Ordinal) + 3)..], body,
            Tag("Page") ?? Tag("Reviewed"), Tag("Source"), Tag("From"), Tag("Path"), Tag("Rule"), Tag("Migration"),
            actor.Actor, actor.Token, Tag("Proposal"), tags.Where(tag => tag.Key == "S-Brain-Vault" && tag.Value != vault)
                .Select(tag => tag.Value).ToArray(), type == VaultSyncOperation.Rename && scope != vault ? scope : null);
    }

    private string? Translate(string revision, string local)
    {
        if (!IsId(revision))
        {
            return null;
        }

        var translated = _store.ResolveRemap(revision);
        return _git.TryRevision(translated) is { } known && _git.Ancestor(known, local) ? known : null;
    }

    private static HashSet<string> Collisions(IReadOnlyDictionary<string, SyncBlob>? basis,
        IReadOnlyDictionary<string, SyncBlob> current, IReadOnlyDictionary<string, SyncBlob?> edits) =>
        edits.Where(edit => basis is null ||
                (!PathStateEqual(basis, current, edit.Key) &&
                    (!SameContent(current.GetValueOrDefault(edit.Key), edit.Value) ||
                     edit.Value is null && current.Keys.Any(path => Related(path, edit.Key)))) ||
                edit.Value is not null && HasObstruction(current, edit.Key, edits))
            .Select(edit => edit.Key).ToHashSet(StringComparer.Ordinal);

    private static bool PathStateEqual(IReadOnlyDictionary<string, SyncBlob> first,
        IReadOnlyDictionary<string, SyncBlob> second, string path) =>
        SameContent(first.GetValueOrDefault(path), second.GetValueOrDefault(path)) &&
        first.Where(item => Related(item.Key, path)).SequenceEqual(second.Where(item => Related(item.Key, path)));

    private static bool SameContent(SyncBlob? old, SyncBlob? current) =>
        old == current || old is { Mode: "100644" or "100755" } &&
        current is { Mode: "100644" or "100755" } && old.Oid == current.Oid;

    private static Dictionary<string, SyncBlob?> PreserveModes(IReadOnlyDictionary<string, SyncBlob?> edits,
        IReadOnlyDictionary<string, SyncBlob> basis, IReadOnlyDictionary<string, SyncBlob> current) =>
        edits.ToDictionary(edit => edit.Key, edit =>
        {
            var mode = current.GetValueOrDefault(edit.Key)?.Mode;
            return mode is "100644" or "100755" && edit.Value is { Mode: "100644" or "100755" } updated &&
                (basis.GetValueOrDefault(edit.Key) is not { } before || updated.Mode == before.Mode)
                ? updated with { Mode = mode } : edit.Value;
        }, StringComparer.Ordinal);

    private static bool HasObstruction(IReadOnlyDictionary<string, SyncBlob> tree, string path,
        IReadOnlyDictionary<string, SyncBlob?> edits) =>
        tree.Keys.Any(other => Related(other, path) && (!edits.TryGetValue(other, out var replacement) || replacement is not null)) ||
        edits.Any(edit => edit.Value is not null && Related(edit.Key, path));

    private static bool Related(string first, string second) =>
        first.StartsWith(second + "/", StringComparison.Ordinal) || second.StartsWith(first + "/", StringComparison.Ordinal);

    private static bool Generated(string path) => path.Split('/') is [_, "index.md" or "log.md"];

    private static IEnumerable<string> Vaults(IEnumerable<string> paths) =>
        paths.Where(path => path.Contains('/')).Select(path => path[..path.IndexOf('/')]).Distinct(StringComparer.Ordinal);

    private static string[] OperationVaults(VaultSyncCommit operation) =>
        (operation.Operation == VaultSyncOperation.Migrate ? [] : new[] { operation.Vault }).Concat(operation.AdditionalVaults ?? []).ToArray();

    private static bool InScope(VaultSyncCommit operation, string path) =>
        operation.Operation == VaultSyncOperation.Migrate || OperationVaults(operation).Any(vault => path.StartsWith(vault + "/", StringComparison.Ordinal));

    private static void CheckPath(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Split('/').Any(segment => !SourcePaths.IsPortableSegment(segment)) ||
            path.Split('/').Any(segment => segment.Equals(".kb", StringComparison.OrdinalIgnoreCase) ||
                segment.Equals(".git", StringComparison.OrdinalIgnoreCase)))
        {
            throw new ArgumentException("Use una ruta portable relativa al repositorio y fuera de .git y .kb.", nameof(path));
        }

    }

    private sealed class GeneratedFileObstructed(string path)
        : IOException($"'{path}' no es un fichero regular; no se puede regenerar ni anexar sin borrar la edición externa.");
}
