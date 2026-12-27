namespace SBrain.Vault;

public sealed partial class VaultPages
{
    /// <summary>Calcula referencias entrantes y salientes en toda la instalación conocida, sin escribir en los vaults.</summary>
    public ReferenceGraph InspectReferenceGraph()
    {
        var scans = new Dictionary<string, WikiScan>(StringComparer.Ordinal);
        var pages = new List<ReferencePage>();
        var references = new List<VaultReference>();
        var sourceEvidence = new List<SourcePageEvidence>();
        var diagnostics = new List<ReferenceInspectionDiagnostic>();
        // El grafo lee todas las páginas: se adelantan por lotes para que los enlaces entre vaults no las pidan una a una.
        foreach (var name in _vaults.Keys)
        {
            var scan = GetScan(name, scans)!;
            scan.ReadAll?.Invoke(scan);
        }

        foreach (var vault in _vaults.Values.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            var reader = vault == _vault ? this :
                new VaultPages(vault, _sourceExists, _vaults.Values.Where(item => item.Name != vault.Name), _mermaidValidator,
                    _revisions);
            var catalog = reader.Inspect(scans, (page, document, pageReferences, validFrontmatter) =>
            {
                pages.Add(page);
                references.AddRange(pageReferences.OrderBy(item => item.Position.Line).ThenBy(item => item.Position.Column));
                var citations = pageReferences
                    .Where(item => item.State == ReferenceState.Resolved &&
                        item.Kind is ReferenceKind.Citation or ReferenceKind.Sources or ReferenceKind.Source)
                    .Select(item => new SourceReference(item.TargetVault, item.Target)).Distinct().ToArray();
                var summary = validFrontmatter && document.Frontmatter.Type == PageType.Source
                    ? pageReferences.FirstOrDefault(item => item.Kind == ReferenceKind.Source &&
                        item.State == ReferenceState.Resolved && item.TargetVault == vault.Name)
                    : null;
                sourceEvidence.Add(new SourcePageEvidence(vault.Name, page.Slug,
                    summary is null ? null : new SourceReference(summary.TargetVault, summary.Target),
                    Array.AsReadOnly(citations)));
            });

            diagnostics.AddRange(catalog.Diagnostics
                .Select(diagnostic => new ReferenceInspectionDiagnostic(vault.Name, diagnostic)));
        }

        return new ReferenceGraph(pages, references, sourceEvidence, diagnostics);
    }

    /// <summary>
    /// Prepara un borrador para mostrarlo sin guardarlo (UI-033, DIAG-020): la página tal como la leería el núcleo y el
    /// estado de las referencias de su cuerpo, calculado con las mismas reglas que al validar una escritura. No
    /// escribe nada ni invoca al validador Mermaid: los bloques quedan sin validar y el render del diagrama informa
    /// del error del analizador.
    /// </summary>
    /// <param name="pagePath">Ruta relativa al vault (<c>wiki/…/slug.md</c>) que tendría la página.</param>
    /// <param name="markdown">Página completa, con su bloque de frontmatter.</param>
    public PageDraftPreview PreviewDraft(string pagePath, string markdown)
    {
        ArgumentNullException.ThrowIfNull(pagePath);
        ArgumentNullException.ThrowIfNull(markdown);
        var document = PageDocument.Parse(pagePath, markdown, _vault.Name);
        var slug = IsWikiPagePath(pagePath) ? SlugOf(pagePath) : null;
        var scans = new Dictionary<string, WikiScan>(StringComparer.Ordinal);
        var references = new List<VaultReference>();
        var problems = new List<PageDiagnostic>();
        var hasReference = CheckReferences(document, pagePath, slug, scans, problems);
        _ = CheckBodyReferences(document, pagePath, slug, scans, proposed: true, references).ToList();
        var blocks = PageMermaid.Check(document, pagePath, slug, null, problems, writing: false);
        var page = new VaultPage(pagePath, slug ?? "", markdown, document.Body,
            document.Frontmatter.Language ?? _vault.Config.Language, document.Frontmatter, !hasReference)
        { MermaidBlocks = blocks, BodyStartLine = document.BodyStartLine };
        return new PageDraftPreview(page, references.AsReadOnly());
    }

    private IEnumerable<PageDiagnostic> CheckBodyReferences(PageDocument document, string path, string? slug,
        Dictionary<string, WikiScan> scans, bool proposed, List<VaultReference>? output = null)
    {
        var from = new ReferencePage(_vault.Name, path, slug ?? "");
        var markdown = document.ReferenceBody;
        foreach (var token in ReferenceMarkdown.References(markdown))
        {
            var line = token.Line + document.BodyStartLine;
            var column = token.Column + 1;
            var reference = new VaultReference(from, token.Kind, new ReferencePosition(line, column),
                ReferenceState.Resolved, string.IsNullOrEmpty(token.Vault) ? _vault.Name : token.Vault,
                token.Target, Section: token.Section, Label: token.Label, Locator: token.Locator);
            string? problem = null;
            if (token.Vault is null)
            {
                reference = reference with { State = ReferenceState.InvalidSyntax };
            }
            else if (!_vaults.TryGetValue(reference.TargetVault, out var vault))
            {
                reference = reference with { State = ReferenceState.MissingTarget };
            }
            else
            {
                switch (reference.Kind)
                {
                    case ReferenceKind.Wikilink:
                        (reference, problem) = ResolvePage(reference, document, scans, proposed);
                        break;
                    case ReferenceKind.Citation:
                        if (!_sourceExists(reference.TargetVault, reference.Target))
                        {
                            reference = reference with { State = ReferenceState.MissingTarget };
                        }
                        break;
                    case ReferenceKind.Embed:
                        try
                        {
                            var targetPath = "raw/assets/" + reference.Target;
                            reference = ImageExists(vault, targetPath)
                                ? reference with { TargetPath = targetPath }
                                : reference with { State = ReferenceState.MissingTarget };
                        }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                        {
                            reference = reference with { State = ReferenceState.Unreadable };
                            problem = $"No se pudo comprobar la imagen '{reference.Target}': {error.Message}";
                        }
                        break;
                }
            }

            output?.Add(reference);
            if (reference.State == ReferenceState.Resolved)
            {
                continue;
            }

            var (code, message) = reference.State switch
            {
                ReferenceState.InvalidSyntax => ("link-syntax-invalid", "El wikilink o embed no cumple la gramática."),
                ReferenceState.Ambiguous => ("ambiguous-reference", $"El slug '{reference.Target}' es ambiguo en '{reference.TargetVault}'."),
                ReferenceState.MissingSection => ("broken-section", $"No existe la sección '{reference.Section}' en '{reference.Target}'."),
                ReferenceState.Unreadable => ("reference_read_error", problem!),
                _ => (reference.Kind switch
                {
                    ReferenceKind.Citation => "broken-citation",
                    ReferenceKind.Embed => "broken-image",
                    _ => "broken-link"
                }, $"No existe el destino '{reference.Target}' en '{reference.TargetVault}'.")
            };
            yield return new PageDiagnostic(path, "body", FormattableString.Invariant($"$.body:{line}:{column}"), message, code)
            {
                Line = line,
                Column = column,
                Severity = code is "broken-link" or "broken-section" ? PageDiagnosticSeverity.Warning : PageDiagnosticSeverity.Error
            };
        }
    }

    private (VaultReference Reference, string? Problem) ResolvePage(VaultReference reference, PageDocument document,
        Dictionary<string, WikiScan> scans, bool proposed)
    {
        var scan = GetScan(reference.TargetVault, scans)!;
        var paths = scan.PathsBySlug.GetValueOrDefault(reference.Target);
        var isProposed = proposed && reference.From.Vault == reference.TargetVault &&
            reference.From.Slug == reference.Target;
        if (paths is { Count: > 1 } || isProposed && paths is { Count: 1 } && paths[0] != reference.From.Path)
        {
            return (reference with { State = ReferenceState.Ambiguous }, null);
        }

        var targetPath = isProposed ? reference.From.Path : paths?[0];
        if (targetPath is null)
        {
            return scan.Diagnostics.Any(error => error.Code == "scan_error")
                ? (reference with { State = ReferenceState.Unreadable }, $"No se pudo inspeccionar '{reference.TargetVault}'.")
                : (reference with { State = ReferenceState.MissingTarget }, null);
        }

        if (!isProposed)
        {
            var read = ReadPage(scan, targetPath);
            if (read.Error is { } error)
            {
                return (reference with { State = ReferenceState.Unreadable }, error.Message);
            }

            if (reference.Section is not null)
            {
                document = GetDocument(reference.TargetVault, scan, targetPath, read.Markdown!);
            }
        }

        reference = reference with { TargetPath = targetPath };
        if (reference.Section is not { } section)
        {
            return (reference, null);
        }

        var heading = ReferenceMarkdown.FindHeading(document.ReferenceBody, document.Body, section, document.BodyStartLine);
        return heading is null
            ? (reference with { State = ReferenceState.MissingSection }, null)
            : (reference with { Heading = heading }, null);
    }

    private static PageDocument GetDocument(string vault, WikiScan scan, string path, string markdown)
    {
        if (!scan.Documents.TryGetValue(path, out var document))
        {
            document = PageDocument.Parse(path, markdown, vault);
            scan.Documents.Add(path, document);
        }

        return document;
    }

    /// <summary>Imágenes de <c>raw/assets/</c> que se pueden insertar (LNK-004), relativas a esa carpeta y tal como están
    /// en <paramref name="revision"/>.</summary>
    internal static IReadOnlyList<string> ListImages(DiscoveredVault vault, string revision)
    {
        var root = $"{vault.Name}/raw/assets/";
        return new SourceGit(vault.RepositoryPath).Text("ls-tree", "-rz", revision, "--", root)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(entry => entry.StartsWith("100644 ", StringComparison.Ordinal) || entry.StartsWith("100755 ", StringComparison.Ordinal))
            .Select(entry => entry[(entry.IndexOf('\t') + 1 + root.Length)..])
            .Where(ReferenceMarkdown.IsImageTarget).Order(StringComparer.Ordinal).ToArray();
    }

    private bool ImageExists(DiscoveredVault vault, string path)
    {
        if (_revisions?.GetValueOrDefault(vault.Name) is { } revision)
        {
            var git = new SourceGit(vault.RepositoryPath);
            var treeEntry = git.Text("ls-tree", "-z", revision, "--", $"{vault.Name}/{path}");
            return treeEntry.StartsWith("100644 ", StringComparison.Ordinal) ||
                treeEntry.StartsWith("100755 ", StringComparison.Ordinal);
        }
        var root = new DirectoryInfo(vault.FolderPath);
        if (!root.Exists || IsLink(root))
        {
            return false;
        }

        FileSystemInfo entry = root;
        foreach (var segment in path.Split('/'))
        {
            if (entry is not DirectoryInfo parent ||
                parent.EnumerateFileSystemInfos().FirstOrDefault(item => item.Name == segment) is not { } child ||
                IsLink(child))
            {
                return false;
            }

            entry = child;
        }

        return entry is FileInfo;
    }
}
