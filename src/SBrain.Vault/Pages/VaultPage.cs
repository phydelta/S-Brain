namespace SBrain.Vault;

public enum PageType
{
    Entity,
    Concept,
    Source,
    Synthesis,
    Diagram
}

public enum PageAuthor
{
    Owner,
    Agent
}

public sealed record PageFrontmatter(
    PageType? Type,
    string? Title,
    string? Summary,
    string? Language,
    string? Source,
    string? Engine,
    IReadOnlyList<string>? Sources,
    IReadOnlyList<string>? BasedOn,
    IReadOnlyList<string>? Tags,
    string? ExtraYaml);

public enum PageDiagnosticSeverity
{
    Error,
    Warning
}

public sealed record PageDiagnostic(
    string PagePath,
    string Field,
    string FieldPath,
    string Message,
    string Code)
{
    public int? Line { get; init; }
    public int? Column { get; init; }
    public PageDiagnosticSeverity Severity { get; init; }
}

public sealed record VaultPage(
    string Path,
    string Slug,
    string Markdown,
    string Body,
    string Language,
    PageFrontmatter Frontmatter,
    bool IsUnsourced)
{
    public IReadOnlyList<MermaidBlock> MermaidBlocks { get; init; } = [];

    /// <summary>Línea (desde uno) del Markdown completo en la que empieza <see cref="Body"/>: las posiciones de
    /// referencias y de bloques Mermaid son relativas al Markdown completo.</summary>
    public int BodyStartLine { get; init; } = 1;
}

public sealed class VaultPageCatalog
{
    private readonly Dictionary<string, VaultPage> _bySlug;

    internal VaultPageCatalog(VaultPage[] pages, PageDiagnostic[] diagnostics, IEnumerable<string> ambiguousSlugs)
    {
        Pages = Array.AsReadOnly(pages);
        Diagnostics = Array.AsReadOnly(diagnostics);
        var ambiguous = ambiguousSlugs.ToHashSet(StringComparer.Ordinal);
        _bySlug = pages.Where(page => !ambiguous.Contains(page.Slug))
            .ToDictionary(page => page.Slug, StringComparer.Ordinal);
    }

    public IReadOnlyList<VaultPage> Pages { get; }
    public IReadOnlyList<PageDiagnostic> Diagnostics { get; }

    /// <summary>Resuelve solo slugs exactos y no ambiguos; las páginas ambiguas siguen en el catálogo por ruta.</summary>
    public VaultPage? Find(string slug) => _bySlug.GetValueOrDefault(slug);
}

/// <summary>Borrador de una página preparado para la vista previa: la página y sus referencias resueltas.</summary>
public sealed record PageDraftPreview(VaultPage Page, IReadOnlyList<VaultReference> References);

public sealed record PreparedPageWrite(string Path, string Slug, ReadOnlyMemory<byte> Utf8);

public sealed class PageWriteResult
{
    internal PageWriteResult(PreparedPageWrite? write, PageDiagnostic[] diagnostics)
    {
        Write = write;
        Diagnostics = Array.AsReadOnly(diagnostics);
    }

    public PreparedPageWrite? Write { get; }
    public IReadOnlyList<PageDiagnostic> Diagnostics { get; }
}
