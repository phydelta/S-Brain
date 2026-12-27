namespace SBrain.Vault;

public enum VaultSyncOperation
{
    WritePage, Ingest, RegisterSource, Query, Rename, Delete, Retire, AddAsset, EditRules,
    AcceptLintException, CreateVault, RegenerateIndex, Review, Migrate
}

public enum VaultSyncActor { Owner, Agent, System }

/// <param name="Scope">Vault de la operación cuando no es el de los ficheros: solo en los commits que un renombrado deja
/// en otros repositorios, que llevan la misma primera línea que el principal (SYNC-038).</param>
/// <param name="Conflict">Conflicto con cuya resolución se confirmó la operación: solo en esos mismos commits.</param>
public sealed record VaultSyncCommit(
    VaultSyncOperation Operation, string Vault, string? Subject = null, string? Body = null,
    string? Page = null, string? Source = null, string? From = null, string? Path = null,
    string? Rule = null, string? Migration = null, VaultSyncActor Actor = VaultSyncActor.Owner,
    string? Token = null, string? Proposal = null, IReadOnlyList<string>? AdditionalVaults = null,
    string? Scope = null, string? Conflict = null);

/// <param name="Access">Credencial del remoto; sin ella, Git usa la configuración de la máquina.</param>
/// <param name="StorageProblem">Motivo por el que ahora no se puede escribir, o <c>null</c>. Se consulta en cada escritura y
/// antes de clonar o sincronizar (NFR-026); sin él, se escribe siempre.</param>
public sealed record VaultSyncOptions(
    string Id, string Branch, int IntervalSeconds = 60, int RetryMaxSeconds = 900,
    string OwnerName = "Propietario", string OwnerEmail = "owner@s-brain.invalid", string Remote = "origin",
    VaultRemoteAccess? Access = null, Func<string?>? StorageProblem = null);

/// <summary>No se admiten escrituras porque el volumen de datos está por debajo de la reserva (NFR-026).</summary>
public sealed class StorageFullException(string message) : IOException(message);

/// <summary>Ruta relativa al repositorio; un contenido nulo representa la eliminación.</summary>
public sealed record VaultSyncEdit(string Path, byte[]? Content);

public sealed record VaultSyncLogEntry(string Vault, DateOnly Date, VaultLogOperation Operation,
    string Title, IReadOnlyDictionary<string, string> Fields);

public sealed record VaultSyncWrite(string Base, VaultSyncCommit Commit, IReadOnlyList<VaultSyncEdit> Files,
    IReadOnlyList<VaultSyncLogEntry>? Log = null);

public enum VaultSyncWriteOutcome { Confirmed, Conflict, Stale, Invalid, ConfirmationRequired, Discarded, Unchanged, Proposed }

/// <param name="Operation">Operación confirmada, para completarla en otros repositorios (VAULT-018).</param>
/// <param name="Incomplete">Vaults de otros repositorios (o el repositorio, si no está disponible) en los que no se pudieron
/// reescribir los enlaces de un renombrado: los que hubiera han quedado rotos.</param>
public sealed record VaultSyncWriteResult(VaultSyncWriteOutcome Outcome, string Revision, string? ConflictId = null,
    IReadOnlyList<VaultSyncConflictFile>? Files = null, IReadOnlyList<string>? Errors = null,
    IReadOnlyList<VaultSyncChoice>? Choices = null, bool Replayed = false, string? Payload = null,
    string? ProposalId = null, VaultSyncCommit? Operation = null, IReadOnlyList<string>? Incomplete = null);

/// <summary>Reintento idempotente (MCP-018). <paramref name="Key"/> identifica herramienta, token y <c>request_id</c>;
/// <paramref name="Payload"/> es el dato propio del llamador que se devuelve tal cual al repetir. Solo se guardan los
/// resultados confirmados, los conflictos y las propuestas; una validación fallida no escribe nada y se vuelve a evaluar.</summary>
public sealed record VaultSyncRequest(string Key, string? Payload = null)
{
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);
}

public enum VaultSyncConflictOrigin { AgentWrite, Proposal, Sync }
public enum VaultSyncConflictStatus { Open, Resolved }
public enum VaultSyncChoiceKind { Incoming, Current, Edited }

public sealed record VaultSyncChoice(string Path, VaultSyncChoiceKind Kind, byte[]? Content = null);

/// <summary>Contenido original, nunca un puntero LFS. Un objeto ausente mantiene la referencia y su diagnóstico.</summary>
public sealed record VaultSyncVersion(string Mode, string ObjectId, byte[]? Content, string? Unavailable = null);

public sealed record VaultSyncConflictFile(string Path, VaultSyncVersion? Base, VaultSyncVersion? Current,
    VaultSyncVersion? Incoming, bool Collides);

public sealed record VaultSyncResolution(DateTimeOffset ResolvedAt, string? Commit,
    IReadOnlyList<VaultSyncChoice> Choices);

public sealed record VaultSyncConflict(string Id, string Repository, string Vault, VaultSyncConflictOrigin Origin,
    VaultSyncCommit? Operation, string? WithdrawnCommit, string Message, VaultSyncActor Actor, string? Token,
    string? Proposal, string Base, DateTimeOffset Created, IReadOnlyList<VaultSyncConflictFile> Files,
    IReadOnlyList<VaultSyncLogEntry> Log, string? Batch, int Sequence, VaultSyncResolution? Resolution,
    string AuthorName, string AuthorEmail, DateTimeOffset AuthorDate, string? Obstruction = null)
{
    public VaultSyncConflictStatus Status => Resolution is null ? VaultSyncConflictStatus.Open : VaultSyncConflictStatus.Resolved;
}

/// <summary>Un conflicto con la revisión en la que se ha leído su versión actual: la que debe llevar la resolución
/// (SYNC-035).</summary>
public sealed record VaultSyncOpenedConflict(VaultSyncConflict Conflict, string Revision);

public enum VaultSyncPhase { Ok, Retrying, Stopped }

public sealed record VaultSyncStatus(VaultSyncPhase Phase, DateTimeOffset? LastSuccess,
    DateTimeOffset? NextAttempt, string? LastError, IReadOnlyList<string> Unpublished,
    DateTimeOffset? OldestUnpublished, IReadOnlyList<string> OpenConflicts, bool WarnUnpublished, string? LastBundle);

/// <summary>Versiones inmutables que un consumidor prepara antes de publicar la revisión nueva.
/// La preparación se puede repetir tras una interrupción y no debe volver a solicitar el turno de escritura.</summary>
public sealed record VaultSyncRevisionChange(string Previous, string Current, IReadOnlyList<string> Paths);

/// <summary>Valida con las reglas de la operación (también al resolverla), contra el árbol Git candidato.</summary>
public delegate IReadOnlyList<string> VaultSyncValidator(VaultSyncCommit operation, string candidateTree,
    IReadOnlyList<string> paths);

/// <summary>Clon registrado en la base de estado, con la rama con la que se creó.</summary>
internal sealed record VaultSyncClone(string Id, string Branch, string Path);
