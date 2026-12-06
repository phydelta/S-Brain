namespace SBrain.Vault;

public enum ReferenceKind
{
    Wikilink,
    Embed,
    Citation,
    BasedOn,
    Sources,
    Source
}

public enum ReferenceState
{
    Resolved,
    InvalidSyntax,
    MissingTarget,
    MissingSection,
    Ambiguous,
    Unreadable,
    SelfReference
}

public sealed record ReferencePage(string Vault, string Path, string Slug);

/// <summary>Posición en el Markdown completo, con línea y columna a partir de uno.</summary>
public sealed record ReferencePosition(int Line, int Column, string? FieldPath = null);

public sealed record VaultReference(
    ReferencePage From,
    ReferenceKind Kind,
    ReferencePosition Position,
    ReferenceState State,
    string TargetVault,
    string Target,
    string? TargetPath = null,
    string? Section = null,
    ReferencePosition? Heading = null,
    string? Label = null,
    string? Locator = null);

/// <summary>Instantánea calculada de las páginas y referencias de los vaults conocidos.</summary>
public sealed class ReferenceGraph
{
    private readonly ILookup<(string Vault, string Path), VaultReference> _incoming;

    internal ReferenceGraph(List<ReferencePage> pages, List<VaultReference> references,
        List<SourcePageEvidence> sourceEvidence, List<ReferenceInspectionDiagnostic> diagnostics)
    {
        Pages = pages.AsReadOnly();
        References = references.AsReadOnly();
        SourceEvidence = sourceEvidence.AsReadOnly();
        Diagnostics = diagnostics.AsReadOnly();
        _incoming = references
            .Where(reference => reference.Kind is ReferenceKind.Wikilink or ReferenceKind.BasedOn &&
                reference.State is ReferenceState.Resolved or ReferenceState.MissingSection)
            .ToLookup(reference => (reference.TargetVault, reference.TargetPath!));
    }

    public IReadOnlyList<ReferencePage> Pages { get; }
    public IReadOnlyList<VaultReference> References { get; }
    public IReadOnlyList<SourcePageEvidence> SourceEvidence { get; }
    public IReadOnlyList<ReferenceInspectionDiagnostic> Diagnostics { get; }
    public IEnumerable<VaultReference> BrokenReferences =>
        References.Where(reference => reference.State != ReferenceState.Resolved);
    public IEnumerable<ReferencePage> Orphans =>
        Pages.Where(page => !Backlinks(page).Any(from => from != page));

    public IEnumerable<ReferencePage> Backlinks(ReferencePage page) =>
        IncomingReferences(page).Select(reference => reference.From).Distinct();

    /// <summary>Referencias entrantes de una página (enlaces y <c>based_on</c>), con su clase y su origen: las
    /// mismas de las que salen los backlinks.</summary>
    public IEnumerable<VaultReference> IncomingReferences(ReferencePage page) =>
        _incoming[(page.Vault, page.Path)];
}

public sealed record ReferenceInspectionDiagnostic(string Vault, PageDiagnostic Diagnostic);
