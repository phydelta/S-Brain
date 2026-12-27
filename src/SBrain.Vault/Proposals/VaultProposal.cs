using System.Text.Json.Serialization;

namespace SBrain.Vault;

public enum VaultProposalState { Pending, Conflict, Approved, Rejected }

public enum VaultProposalReason { Requested, Operation, PageType, Rules }

/// <summary>Escritura de un agente tal como se pidió. Se prepara contra la versión actual al enviarla y otra vez al
/// aprobarla, para que el log refleje lo que se confirma (IDX-018).</summary>
/// <param name="Operation">Clave de <see cref="VaultWritePolicies"/>.</param>
/// <param name="Token">Nombre del token del agente: autoría del commit, también tras aprobar (SYNC-041).</param>
public sealed record VaultOperationRequest(string Operation, string Vault, string Base, string Token)
{
    /// <summary>El agente pide que quede como propuesta (MCP-022).</summary>
    public bool Propose { get; init; }

    /// <summary>Texto de la página (<c>write_page</c>) o del fichero de reglas.</summary>
    public string? Content { get; init; }

    /// <summary>Ruta, relativa al vault, de la página o del fichero de reglas. En <c>write_page</c> la fija el sistema al
    /// guardar la propuesta, para que aprobarla no la cambie de sitio.</summary>
    public string? Path { get; init; }

    public string? Slug { get; init; }
    public string? Folder { get; init; }

    /// <summary>Slug y carpeta de destino de <c>rename_page</c>; lo que falta no cambia.</summary>
    public string? NewSlug { get; init; }
    public string? NewFolder { get; init; }
    public string? Source { get; init; }
    public string? Summary { get; init; }
    public string? Question { get; init; }

    /// <summary>Motivo de un cambio de reglas.</summary>
    public string? Reason { get; init; }

    public string? OriginalName { get; init; }
    public string? Name { get; init; }
    public string? Note { get; init; }

    /// <summary>Ficheros del conjunto o de la fuente. Se guardan aparte, sin codificar.</summary>
    [JsonIgnore]
    public IReadOnlyList<VaultChange> Changes { get; init; } = [];
}

/// <summary>Una propuesta sin su contenido (PERM-013).</summary>
/// <param name="Paths">Ficheros que cambia, relativos al vault; los de otro vault llevan delante su nombre y dos puntos
/// (<see cref="VaultPaths"/>).</param>
/// <param name="Commit">Commit que la confirmó. Sigue al commit si la sincronización lo reescribe.</param>
public sealed record VaultProposal(string Id, string Repository, string Vault, string Operation, string Base,
    IReadOnlyList<string> Paths, string Summary, VaultProposalReason Reason, VaultProposalState State, string Token,
    DateTimeOffset CreatedAt, DateTimeOffset? DecidedAt = null, string? RejectionReason = null, string? Commit = null,
    string? Conflict = null)
{
    public const int MaxRejectionReason = 1000;

    /// <summary>Si espera una decisión del propietario.</summary>
    public bool IsOpen => State is VaultProposalState.Pending or VaultProposalState.Conflict;
}

/// <summary>Rutas de los ficheros de una operación tal como se enseñan: relativas a su vault o, si son de otro, con su
/// nombre y dos puntos delante. Una ruta portable no contiene dos puntos.</summary>
public static class VaultPaths
{
    /// <param name="path">Ruta relativa al repositorio.</param>
    internal static string Relative(string vault, string path) => path.StartsWith(vault + "/", StringComparison.Ordinal)
        ? path[(vault.Length + 1)..] : path.IndexOf('/') is > 0 and var slash ? $"{path[..slash]}:{path[(slash + 1)..]}" : path;

    internal static string Full(string vault, string path) =>
        string.Join("/", Split(vault, path).Vault, Split(vault, path).Path);

    /// <summary>Vault y ruta dentro de él.</summary>
    public static (string Vault, string Path) Split(string vault, string path)
    {
        var colon = path.IndexOf(':');
        return colon < 0 ? (vault, path) : (path[..colon], path[(colon + 1)..]);
    }
}

/// <summary>Un fichero de una propuesta frente al contenido actual.</summary>
/// <param name="Changed">Si ha cambiado en el vault desde la versión base.</param>
public sealed record VaultProposalFile(string Path, byte[]? Current, byte[]? Proposed, bool Changed);

/// <summary>Estado de una propuesta frente al vault actual (PERM-019).</summary>
/// <param name="Errors">Motivos por los que ahora no se podría aprobar (PERM-021).</param>
/// <param name="References">Referencias entrantes actuales de lo que se renombra, borra o retira; <c>null</c> en las demás
/// operaciones.</param>
public sealed record VaultProposalReview(IReadOnlyList<VaultProposalFile> Files, IReadOnlyList<string> Errors,
    IReadOnlyList<VaultIncomingReference>? References = null)
{
    public bool Changed => Files.Any(file => file.Changed);
}

/// <summary>Cambio de estado que se guarda en la misma transacción que el commit o el conflicto que lo causa.</summary>
internal sealed record VaultProposalDecision(string Id, VaultProposalState State, DateTimeOffset At, string? Commit = null,
    string? Conflict = null);
