using System.Security.Cryptography;
using System.Text;

namespace SBrain.Vault;

public sealed partial class VaultSynchronization
{
    // Solo se usa dentro del turno exclusivo de escritura, como _pending.
    private VaultProposalDecision? _pendingDecision;

    /// <summary>Escritura de un agente: la política del vault en este momento decide si se confirma o se guarda entera
    /// como propuesta (PERM-008, PERM-010). Se valida igual en los dos casos (PERM-014).</summary>
    /// <param name="vaults">Vaults de la instalación, para las operaciones que dependen de las páginas de los demás. Sin él,
    /// solo cuentan los de este repositorio.</param>
    /// <param name="expected">Referencias entrantes que se confirmaron: si ya no son esas, el resultado es
    /// <see cref="VaultSyncWriteOutcome.Stale"/> y no se escribe nada (MCP-033).</param>
    public Task<VaultSyncWriteResult> SubmitAsync(VaultOperationRequest request, VaultSyncValidator validate,
        VaultSyncRequest? idempotency = null, CancellationToken cancellationToken = default,
        Func<IReadOnlyList<VaultRevision>>? vaults = null, IReadOnlyList<VaultIncomingReference>? expected = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(validate);
        return InTurn(() =>
        {
            if (Replay(idempotency) is { } replay)
            {
                return replay;
            }

            var head = Revision;
            var prepared = Prepare(request, head, vaults);
            if (Differs(prepared, expected))
            {
                return new(VaultSyncWriteOutcome.Stale, head);
            }
            var key = idempotency is null ? null : idempotency with { Payload = prepared.Payload };
            var reason = VaultWritePolicies.Decide(ConfigAt(head, request.Vault), request.Operation,
                Touched(head, prepared.Set.Write), request.Propose);
            var proposal = reason is { } why ? NewProposal(request, why, prepared.Summary,
                prepared.Set.Write.Files.Select(file => VaultPaths.Relative(request.Vault, file.Path))
                    .Concat(prepared.OtherRepositories.Select(file => file.Path))) : null;
            return Write(prepared.Set.Write, Accumulate(prepared.Set.Errors, validate), key,
                proposal is null ? null : (proposal, request with { Path = prepared.Path ?? request.Path })) with
            {
                Payload = prepared.Payload
            };
        }, cancellationToken);
    }

    /// <summary>Renombra, borra o retira por orden del propietario: no se le aplica la política (PERM-002).</summary>
    public Task<VaultSyncWriteResult> ExecuteAsync(VaultOperationRequest request, VaultSyncValidator validate,
        Func<IReadOnlyList<VaultRevision>>? vaults = null, IReadOnlyList<VaultIncomingReference>? expected = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(validate);
        if (!VaultContentOperations.Handles(request.Operation))
        {
            throw new ArgumentException($"'{request.Operation}' no renombra, borra ni retira.", nameof(request));
        }
        return InTurn(() =>
        {
            var head = Revision;
            var prepared = Prepare(request, head, vaults, owner: true);
            return Differs(prepared, expected) ? new(VaultSyncWriteOutcome.Stale, head)
                : Write(prepared.Set.Write, Accumulate(prepared.Set.Errors, validate)) with { Payload = prepared.Payload };
        }, cancellationToken);
    }

    /// <summary>Completa en este repositorio un renombrado ya confirmado en otro: reescribe los enlaces de todos sus vaults
    /// en un solo commit con la misma primera línea (VAULT-018, SYNC-038). No añade entradas de log (IDX-017).</summary>
    public Task<VaultSyncWriteResult> RewriteReferencesAsync(VaultSyncCommit rename, VaultSyncValidator validate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(rename);
        ArgumentNullException.ThrowIfNull(validate);
        return InTurn(() =>
        {
            var head = Revision;
            var pages = VaultReferenceScan.Rewrite(OwnVaults(head), rename.Vault, rename.From!, rename.Page!).ToArray();
            var names = pages.Select(page => page.Vault).Distinct(StringComparer.Ordinal).ToArray();
            return names.Length == 0 ? new(VaultSyncWriteOutcome.Unchanged, head)
                : Write(new(head, rename with { Vault = names[0], AdditionalVaults = names[1..], Scope = rename.Vault },
                    pages.Select(page => new VaultSyncEdit($"{page.Vault}/{page.Path}", page.Content)).ToArray()), validate);
        }, cancellationToken);
    }

    /// <summary>Si hay un resultado guardado para el reintento: repetirlo no necesita nada más (MCP-018).</summary>
    public Task<bool> HasResultAsync(VaultSyncRequest idempotency, CancellationToken cancellationToken = default) =>
        InTurn(() => _store.Receipt(idempotency.Key, ReceiptCutoff()) is not null, cancellationToken);

    private VaultOperationChanges.Prepared Prepare(VaultOperationRequest request, string head,
        Func<IReadOnlyList<VaultRevision>>? vaults, bool owner = false) =>
        VaultContentOperations.Handles(request.Operation)
            ? VaultContentOperations.Prepare(request, _git.Root, [.. OwnVaults(head), .. (vaults?.Invoke() ?? [])
                .Where(item => !VaultSyncGit.PathEquals(item.Vault.RepositoryPath, _git.Root))], Today(), owner)
            : VaultOperationChanges.Prepare(request, _git.Root, head, Today());

    private VaultRevision[] OwnVaults(string head) => new VaultDiscoverer().DiscoverRevision(_git.Root, head).Vaults
        .Select(vault => new VaultRevision(vault, head)).ToArray();

    private static bool Differs(VaultOperationChanges.Prepared prepared, IReadOnlyList<VaultIncomingReference>? expected) =>
        expected is not null && prepared.References is { } references && !references.ToHashSet().SetEquals(expected);

    /// <summary>Aprueba una propuesta pendiente (PERM-021 a PERM-023): la vuelve a preparar y validar sobre la versión
    /// actual; si no es válida, sigue como estaba; si alguno de sus ficheros ha cambiado, pasa a conflicto; si no, se
    /// confirma. Repetirlo sobre una ya aprobada devuelve su commit.</summary>
    public Task<VaultSyncWriteResult> ApproveProposalAsync(string id, VaultSyncValidator validate,
        long maxBytes = SourceRepository.DefaultMaxBytes, CancellationToken cancellationToken = default,
        Func<IReadOnlyList<VaultRevision>>? vaults = null)
    {
        ArgumentNullException.ThrowIfNull(validate);
        return InTurn(() => Approve(id, validate, maxBytes, vaults), cancellationToken);
    }

    public Task<bool> RejectProposalAsync(string id, string? reason, CancellationToken cancellationToken = default) =>
        InTurn(() =>
        {
            CheckStorage();
            Owned(id);
            return _store.Proposals.Reject(id, reason, _time.GetUtcNow());
        }, cancellationToken);

    /// <summary>Compara una propuesta con la versión actual y dice si se podría aprobar (PERM-019).</summary>
    public Task<VaultProposalReview> ReviewProposalAsync(string id, VaultSyncValidator validate,
        long maxBytes = SourceRepository.DefaultMaxBytes, CancellationToken cancellationToken = default,
        Func<IReadOnlyList<VaultRevision>>? vaults = null)
    {
        ArgumentNullException.ThrowIfNull(validate);
        return InTurn(() =>
        {
            var proposal = Owned(id);
            var request = _store.Proposals.Request(id)!;
            var head = Revision;
            var current = _git.Tree(head);
            var changed = ChangedPaths(proposal, head, current);
            if (request.Operation == VaultWritePolicies.RegisterSource)
            {
                var errors = Register(request, maxBytes, id, checkOnly: true).Errors;
                return new VaultProposalReview(request.Changes.Select(change => new VaultProposalFile(change.Path,
                        _git.Version(current.GetValueOrDefault($"{request.Vault}/{change.Path}"),
                            $"{request.Vault}/{change.Path}", allowMissingLfs: true)?.Content,
                        change.Content, changed.Contains(change.Path))).ToArray(),
                    errors.Select(Describe).ToArray());
            }

            var prepared = Prepare(request, head, vaults);
            var write = prepared.Set.Write;
            var incoming = Incoming(write, current);
            // Los ficheros son los de la petición y en su orden: al prepararla se omite un recurso que ya existe.
            var canonical = write.Files.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);
            var files = request.Changes.Count > 0
                ? request.Changes.Select(change => (change.Path, Content: (byte[]?)(canonical.GetValueOrDefault($"{request.Vault}/{change.Path}") ?? change.Content)))
                : write.Files.Select(file => (Path: VaultPaths.Relative(request.Vault, file.Path), file.Content));
            return new VaultProposalReview(files.Select(file => new VaultProposalFile(file.Path,
                    _git.Version(current.GetValueOrDefault(VaultPaths.Full(request.Vault, file.Path)),
                        VaultPaths.Full(request.Vault, file.Path), allowMissingLfs: true)?.Content,
                    file.Content, changed.Contains(file.Path))).Concat(prepared.OtherRepositories).ToArray(),
                ValidateCandidate(head, incoming, OperationVaults(write.Commit), write.Log ?? [], write.Commit,
                    Accumulate(prepared.Set.Errors, validate), out _), prepared.References);
        }, cancellationToken);
    }

    /// <summary>Identificadores de las propuestas dadas cuyos ficheros han cambiado desde su versión base (PERM-018).</summary>
    public Task<IReadOnlySet<string>> ChangedProposalsAsync(IReadOnlyList<VaultProposal> proposals,
        CancellationToken cancellationToken = default) =>
        InTurn<IReadOnlySet<string>>(() =>
        {
            var head = Revision;
            var current = _git.Tree(head);
            return proposals.Where(proposal => ChangedPaths(proposal, head, current).Count > 0)
                .Select(proposal => proposal.Id).ToHashSet(StringComparer.Ordinal);
        }, cancellationToken);

    private VaultSyncWriteResult Approve(string id, VaultSyncValidator validate, long maxBytes,
        Func<IReadOnlyList<VaultRevision>>? vaults)
    {
        CheckStorage();
        var proposal = Owned(id);
        if (proposal.State == VaultProposalState.Approved)
        {
            return new(VaultSyncWriteOutcome.Confirmed, proposal.Commit!, Replayed: true, ProposalId: id);
        }
        if (proposal.State != VaultProposalState.Pending)
        {
            throw new InvalidOperationException("Solo se puede aprobar una propuesta pendiente.");
        }

        var head = Revision;
        var request = _store.Proposals.Request(id)!;
        if (request.Operation == VaultWritePolicies.RegisterSource)
        {
            _pendingDecision = new(id, VaultProposalState.Approved, _time.GetUtcNow());
            try
            {
                var registered = Register(request, maxBytes, id, checkOnly: false);
                return registered.Commit is { } added
                    ? new(VaultSyncWriteOutcome.Confirmed, added, ProposalId: id)
                    : new(VaultSyncWriteOutcome.Invalid, head, Errors: registered.Errors.Select(Describe).ToArray(), ProposalId: id);
            }
            finally
            {
                _pendingDecision = null;
            }
        }

        var prepared = Prepare(request, head, vaults);
        var write = prepared.Set.Write with { Commit = prepared.Set.Write.Commit with { Proposal = id } };
        var current = _git.Tree(head);
        var logs = write.Log ?? [];
        var incoming = Incoming(write, current);
        var errors = ValidateCandidate(head, incoming, OperationVaults(write.Commit), logs, write.Commit,
            Accumulate(prepared.Set.Errors, validate), out var candidate);
        if (errors.Count > 0)
        {
            return new(VaultSyncWriteOutcome.Invalid, head, Errors: errors, ProposalId: id);
        }

        var message = VaultCommitMessage.Format(write.Commit);
        var now = _time.GetLocalNow();
        var author = VaultCommitMessage.Author(write.Commit, _options) with { Date = now };
        var basis = Translate(write.Base, head) is { } known ? _git.Tree(known) : null;
        // Más estricto que una escritura: basta con que un fichero haya cambiado, aunque ya tenga el contenido propuesto
        // (PERM-022). Así una propuesta repetida, o ya confirmada antes de restaurar el estado, no se confirma otra vez.
        var collisions = Collisions(basis, current, incoming);
        collisions.UnionWith(ChangedPaths(proposal, head, current).Select(path => VaultPaths.Full(proposal.Vault, path))
            .Where(incoming.ContainsKey));
        if (collisions.Count > 0)
        {
            var conflict = MakeConflict(write.Commit.Vault, write.Base, VaultSyncConflictOrigin.Proposal, write.Commit, null,
                message, author, VaultCommitMessage.Trailers(_git.Git, message), basis, current, incoming, collisions, logs,
                null, 0, now);
            _store.Save(conflict, decision: new(id, VaultProposalState.Conflict, now, Conflict: conflict.Id));
            return new(VaultSyncWriteOutcome.Conflict, head, conflict.Id, conflict.Files, ProposalId: id);
        }

        if (VaultSyncGit.Changed(current, _git.Tree(candidate)).Length == 0)
        {
            return new(VaultSyncWriteOutcome.Unchanged, head, ProposalId: id);
        }

        var commit = _git.Commit(candidate, head, message, author, now);
        Activate(head, commit, State(), decision: new(id, VaultProposalState.Approved, now, commit));
        Wake();
        return new(VaultSyncWriteOutcome.Confirmed, commit, ProposalId: id, Operation: write.Commit);
    }

    /// <summary>Guarda como propuesta el registro de una fuente que ya se ha comprobado.</summary>
    private SourceRegistrationResult ProposeSource(DiscoveredVault vault, SourceRegistration registration,
        VaultProposalReason reason, VaultSyncRequest? idempotency, SourceRepository sources)
    {
        using var buffer = new MemoryStream();
        registration.Content.CopyTo(buffer);
        buffer.Position = 0;
        var check = sources.Register(vault, registration with { Content = buffer }, null, _options, _time, null, checkOnly: true);
        if (check.Source is not { } source)
        {
            return check;
        }

        var head = Revision;
        var request = new VaultOperationRequest(VaultWritePolicies.RegisterSource, vault.Name, head, registration.AgentToken!)
        {
            OriginalName = registration.OriginalName, Name = registration.CiteKey, Folder = registration.Folder,
            Note = registration.IngestNote,
            Changes = [new(VaultChangeAction.RegisterSource, source.Path, buffer.ToArray())]
        };
        var proposal = NewProposal(request, reason, source.Path, [source.Path]);
        _store.Save(proposal, request, idempotency is null ? null
            : Receipt(idempotency with { Payload = source.CiteKey }, VaultSyncWriteOutcome.Proposed, head, null, proposal.Id));
        return check with { ProposalId = proposal.Id };
    }

    /// <summary>Repite la respuesta de un registro que quedó como propuesta (MCP-018).</summary>
    private SourceRegistrationResult ReplayProposedSource(string id)
    {
        var proposal = Owned(id);
        var content = _store.Proposals.Request(id)!.Changes.Single();
        var name = Path.GetFileNameWithoutExtension(content.Path);
        var extension = SourcePaths.Extension(content.Path);
        return new(new(proposal.Vault, name, content.Path, extension, content.Content.LongLength,
                Convert.ToHexStringLower(SHA256.HashData(content.Content)), !SourcePaths.IsText(extension), proposal.CreatedAt, null),
            null, null, [], Replayed: true, ProposalId: id);
    }

    private SourceRegistrationResult Register(VaultOperationRequest request, long maxBytes, string proposal, bool checkOnly)
    {
        if (ConfigAt(Revision, request.Vault) is not { } config)
        {
            return new(null, null, null, [new("vault-invalid", $"{request.Vault}/{VaultFiles.Marker}", "Falta un marcador válido.")]);
        }

        if (!checkOnly)
        {
            _git.CheckClean();
        }

        using var content = new MemoryStream(request.Changes.Single().Content, writable: false);
        return new SourceRepository(_git.Root, maxBytes).Register(
            new(request.Vault, _git.Root, Path.Combine(_git.Root, request.Vault), config),
            new(request.OriginalName!, content, request.Folder, request.Name, request.Note, request.Token), null, _options, _time,
            CommitPrepared, checkOnly, proposal);
    }

    private VaultProposal Owned(string id) =>
        _store.Proposals.Find(id) is { } proposal && proposal.Repository == _options.Id ? proposal
            : throw new KeyNotFoundException($"No existe la propuesta '{id}' en el repositorio.");

    private VaultProposal NewProposal(VaultOperationRequest request, VaultProposalReason reason, string summary,
        IEnumerable<string> paths) =>
        new(Guid.NewGuid().ToString("N"), _options.Id, request.Vault, request.Operation, request.Base, paths.ToArray(),
            VaultFiles.SingleLine(summary), reason, VaultProposalState.Pending, request.Token, _time.GetUtcNow());

    private HashSet<string> ChangedPaths(VaultProposal proposal, string head, IReadOnlyDictionary<string, SyncBlob> current)
    {
        var basis = Translate(proposal.Base, head) is { } known ? _git.Tree(known) : null;
        return proposal.Paths.Where(path => basis is null || !PathStateEqual(basis, current, VaultPaths.Full(proposal.Vault, path)))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Tipos de las páginas que toca la escritura, antes y después del cambio (PERM-007). Las que un renombrado
    /// solo reescribe no cuentan.</summary>
    private IEnumerable<PageType> Touched(string head, VaultSyncWrite write)
    {
        var prefix = write.Commit.Vault + "/";
        foreach (var file in write.Files.Where(file => file.Path.StartsWith(prefix + "wiki/", StringComparison.Ordinal) &&
                     (write.Commit.Operation != VaultSyncOperation.Rename ||
                         Path.GetFileNameWithoutExtension(file.Path) is var slug && (slug == write.Commit.From || slug == write.Commit.Page))))
        {
            foreach (var content in new[] { _git.Files.Read(head, file.Path), file.Content })
            {
                if (content is not null && PageDocument.Parse(file.Path[prefix.Length..], Encoding.UTF8.GetString(content),
                        write.Commit.Vault).Frontmatter.Type is { } type)
                {
                    yield return type;
                }
            }
        }
    }

    private VaultConfig? ConfigAt(string revision, string vault) =>
        PageNames.IsValid(vault, 64) && _git.Files.Read(revision, $"{vault}/{VaultFiles.Marker}", out _) is { } bytes
            ? new VaultLoader().LoadText(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')).Config : null;

    private DateOnly Today() => DateOnly.FromDateTime(_time.GetLocalNow().DateTime);

    private static VaultSyncValidator Accumulate(IReadOnlyList<string> errors, VaultSyncValidator validate) =>
        errors.Count == 0 ? validate
            : (operation, candidate, paths) => [.. errors, .. validate(operation, candidate, paths)];

    private static string Describe(SourceDiagnostic error) => $"{error.Path}: {error.Message}";
}
