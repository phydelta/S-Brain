using System.Security.Cryptography;
using System.Text;

namespace SBrain.Vault;

public sealed partial class VaultSynchronization
{
    // Solo se usa dentro del turno exclusivo de escritura, como _pending.
    private VaultProposalDecision? _pendingDecision;

    /// <summary>Escritura de un agente: la política del vault en este momento decide si se confirma o se guarda entera
    /// como propuesta (PERM-008, PERM-010). Se valida igual en los dos casos (PERM-014).</summary>
    public Task<VaultSyncWriteResult> SubmitAsync(VaultOperationRequest request, VaultSyncValidator validate,
        VaultSyncRequest? idempotency = null, CancellationToken cancellationToken = default)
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
            var prepared = VaultOperationChanges.Prepare(request, _git.Root, head, Today());
            var key = idempotency is null ? null : idempotency with { Payload = prepared.Payload };
            var reason = VaultWritePolicies.Decide(ConfigAt(head, request.Vault), request.Operation,
                Touched(head, prepared.Set.Write), request.Propose);
            var proposal = reason is { } why ? NewProposal(request, why, prepared.Summary,
                prepared.Set.Write.Files.Select(file => file.Path[(request.Vault.Length + 1)..])) : null;
            return Write(prepared.Set.Write, Accumulate(prepared.Set.Errors, validate), key,
                proposal is null ? null : (proposal, request with { Path = prepared.Path })) with
            {
                Payload = prepared.Payload
            };
        }, cancellationToken);
    }

    /// <summary>Aprueba una propuesta pendiente (PERM-021 a PERM-023): la vuelve a preparar y validar sobre la versión
    /// actual; si no es válida, sigue como estaba; si alguno de sus ficheros ha cambiado, pasa a conflicto; si no, se
    /// confirma. Repetirlo sobre una ya aprobada devuelve su commit.</summary>
    public Task<VaultSyncWriteResult> ApproveProposalAsync(string id, VaultSyncValidator validate,
        long maxBytes = SourceRepository.DefaultMaxBytes, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(validate);
        return InTurn(() => Approve(id, validate, maxBytes), cancellationToken);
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
        long maxBytes = SourceRepository.DefaultMaxBytes, CancellationToken cancellationToken = default)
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

            var prepared = VaultOperationChanges.Prepare(request, _git.Root, head, Today());
            var write = prepared.Set.Write;
            var incoming = Incoming(write, current);
            // Los ficheros son los de la petición y en su orden: al prepararla se omite un recurso que ya existe.
            var canonical = write.Files.ToDictionary(file => file.Path, file => file.Content, StringComparer.Ordinal);
            var files = request.Changes.Count > 0
                ? request.Changes.Select(change => (change.Path, Content: canonical.GetValueOrDefault($"{request.Vault}/{change.Path}") ?? change.Content))
                : write.Files.Select(file => (Path: file.Path[(request.Vault.Length + 1)..], Content: file.Content!));
            return new VaultProposalReview(files.Select(file => new VaultProposalFile(file.Path,
                    _git.Version(current.GetValueOrDefault($"{request.Vault}/{file.Path}"), $"{request.Vault}/{file.Path}",
                        allowMissingLfs: true)?.Content,
                    file.Content, changed.Contains(file.Path))).ToArray(),
                ValidateCandidate(head, incoming, OperationVaults(write.Commit), write.Log ?? [], write.Commit,
                    Accumulate(prepared.Set.Errors, validate), out _));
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

    private VaultSyncWriteResult Approve(string id, VaultSyncValidator validate, long maxBytes)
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

        var prepared = VaultOperationChanges.Prepare(request, _git.Root, head, Today());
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
        collisions.UnionWith(ChangedPaths(proposal, head, current).Select(path => $"{proposal.Vault}/{path}")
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
        return new(VaultSyncWriteOutcome.Confirmed, commit, ProposalId: id);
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
        return proposal.Paths.Where(path => basis is null || !PathStateEqual(basis, current, $"{proposal.Vault}/{path}"))
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Tipos de las páginas que toca la escritura, antes y después del cambio (PERM-007).</summary>
    private IEnumerable<PageType> Touched(string head, VaultSyncWrite write)
    {
        var prefix = write.Commit.Vault + "/";
        foreach (var file in write.Files.Where(file => file.Path.StartsWith(prefix + "wiki/", StringComparison.Ordinal)))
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
