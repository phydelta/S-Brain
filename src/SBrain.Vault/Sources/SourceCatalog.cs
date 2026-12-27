namespace SBrain.Vault;

public sealed record RegisteredSource(
    string Vault,
    string CiteKey,
    string Path,
    string Extension,
    long Size,
    string Sha256,
    bool UsesLfs,
    DateTimeOffset RegisteredAt,
    string? IngestNote);

public sealed record SourceDiagnostic(string Code, string Path, string Message, string? ExistingCiteKey = null);

public sealed class SourceCatalog
{
    internal SourceCatalog(string revision, List<RegisteredSource> sources, List<SourceDiagnostic> diagnostics)
    {
        Revision = revision;
        Sources = Array.AsReadOnly(sources.ToArray());
        Diagnostics = Array.AsReadOnly(diagnostics.ToArray());
        _byKey = sources.GroupBy(source => source.CiteKey, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Take(2).ToArray(), StringComparer.Ordinal);
    }

    private readonly Dictionary<string, RegisteredSource[]> _byKey;

    public string Revision { get; }
    public IReadOnlyList<RegisteredSource> Sources { get; }
    public IReadOnlyList<SourceDiagnostic> Diagnostics { get; }

    public RegisteredSource? Find(string citeKey) =>
        _byKey.TryGetValue(citeKey, out var matches) && matches.Length == 1 ? matches[0] : null;
}

public sealed record SourceRegistration(
    string OriginalName, Stream Content, string? Folder = null, string? CiteKey = null, string? IngestNote = null,
    string? AgentToken = null);

public sealed record SourcePublicationTarget(string Remote, string Branch);

public sealed record SourceRegistrationResult(
    RegisteredSource? Source,
    string? Commit,
    SourceTextResult? Text,
    IReadOnlyList<SourceDiagnostic> Errors,
    bool Published = false,
    string? PublicationError = null,
    bool Replayed = false,
    string? ProposalId = null)
{
    public bool PendingPublication => Commit is not null && !Published;
}

public sealed record SourceReference(string Vault, string CiteKey);

// El validador de páginas proporciona únicamente referencias ya resueltas y resúmenes con frontmatter válido.
public sealed record SourcePageEvidence(
    string Vault, string PageSlug, SourceReference? SummaryOf, IReadOnlyCollection<SourceReference> CitedSources);

public sealed record PendingSource(
    RegisteredSource Source, bool HasText, string? NoTextReason, int? TotalPages,
    IReadOnlyList<(string Vault, string PageSlug)> CitedBy);
