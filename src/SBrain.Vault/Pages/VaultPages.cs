using System.Text;

namespace SBrain.Vault;

public sealed partial class VaultPages
{
    private readonly DiscoveredVault _vault;
    private readonly Func<string, string, bool> _sourceExists;
    private readonly IMermaidValidator? _mermaidValidator;
    private readonly Dictionary<string, DiscoveredVault> _vaults;
    private readonly IReadOnlyDictionary<string, string>? _revisions;

    /// <param name="vault">Vault cuyas páginas se leen o escriben.</param>
    /// <param name="sourceExists">Consulta de fuente registrada por nombre de vault y cite-key sin prefijo ni extensión,
    /// normalmente con <see cref="SourceCatalog.Find"/> sobre los catálogos de la instalación.</param>
    /// <param name="otherVaults">Otros vaults de la instalación para resolver referencias a sus páginas.</param>
    public VaultPages(DiscoveredVault vault, Func<string, string, bool> sourceExists,
        IEnumerable<DiscoveredVault>? otherVaults = null) : this(vault, sourceExists, otherVaults, null)
    {
    }

    /// <inheritdoc cref="VaultPages(DiscoveredVault, Func{string, string, bool}, IEnumerable{DiscoveredVault})" />
    /// <param name="mermaidValidator">Auxiliar de la instalación. Sin él no se permiten escrituras con Mermaid.</param>
    public VaultPages(DiscoveredVault vault, Func<string, string, bool> sourceExists,
        IEnumerable<DiscoveredVault>? otherVaults, IMermaidValidator? mermaidValidator)
        : this(vault, sourceExists, otherVaults, mermaidValidator, null)
    {
    }

    internal VaultPages(DiscoveredVault vault, Func<string, string, bool> sourceExists,
        IEnumerable<DiscoveredVault>? otherVaults, IMermaidValidator? mermaidValidator,
        IReadOnlyDictionary<string, string>? revisions)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(sourceExists);
        _vault = vault;
        _sourceExists = sourceExists;
        _mermaidValidator = mermaidValidator;
        _revisions = revisions;
        _vaults = (otherVaults ?? []).Append(vault).ToDictionary(item => item.Name, StringComparer.Ordinal);
    }

    /// <summary>Lee las páginas sin modificar ningún fichero, aunque el frontmatter no sea válido.</summary>
    public VaultPageCatalog Inspect() => Inspect(new Dictionary<string, WikiScan>(StringComparer.Ordinal));

    private VaultPageCatalog Inspect(Dictionary<string, WikiScan> scans,
        Action<ReferencePage, PageDocument, List<VaultReference>, bool>? collect = null)
    {
        var scan = GetScan(_vault.Name, scans)!;
        var diagnostics = new List<PageDiagnostic>(scan.Diagnostics);
        var pages = new List<VaultPage>();
        var ambiguous = new List<string>();
        foreach (var (slug, paths) in scan.PathsBySlug)
        {
            if (paths.Count > 1)
            {
                ambiguous.Add(slug);
                foreach (var path in paths)
                {
                    diagnostics.Add(DuplicateSlug(path, slug));
                }
            }
        }

        scan.ReadAll?.Invoke(scan);
        foreach (var path in scan.FilesByPath.Keys.Order(StringComparer.Ordinal))
        {
            var read = ReadPage(scan, path);
            if (read.Error is { } error)
            {
                diagnostics.Add(error);
                continue;
            }

            var markdown = read.Markdown!;
            var slug = SlugOf(path);
            var document = GetDocument(_vault.Name, scan, path, markdown);
            diagnostics.AddRange(document.Diagnostics);
            var blocks = PageMermaid.Check(document, path, slug, _mermaidValidator, diagnostics, writing: false);
            var references = collect is null ? null : new List<VaultReference>();
            var beforeFrontmatterReferences = diagnostics.Count;
            var hasReference = CheckReferences(document, path, slug, scans, diagnostics, references);
            var validFrontmatter = document.Diagnostics.Count == 0 && diagnostics.Count == beforeFrontmatterReferences;
            diagnostics.AddRange(CheckBodyReferences(document, path, slug, scans, proposed: false, references));
            if (references is not null)
            {
                collect!(new ReferencePage(_vault.Name, path, slug), document, references, validFrontmatter);
            }
            pages.Add(new VaultPage(path, slug, markdown, document.Body,
                document.Frontmatter.Language ?? _vault.Config.Language, document.Frontmatter, !hasReference)
                { MermaidBlocks = blocks, BodyStartLine = document.BodyStartLine });
        }

        return new VaultPageCatalog(pages.OrderBy(page => page.Path, StringComparer.Ordinal).ToArray(),
            OrderDiagnostics(diagnostics), ambiguous);
    }

    /// <summary>Valida la creación y prepara sus bytes canónicos. No modifica el vault.</summary>
    /// <param name="folderPath">Directorio relativo al vault, empezando por <c>wiki</c> y separado por <c>/</c>.</param>
    /// <param name="markdown">Página completa con su bloque de frontmatter.</param>
    /// <param name="author">Actor de la escritura.</param>
    /// <param name="slug">Si se omite, se deriva del título, sin sufijos automáticos.</param>
    public PageWriteResult PrepareCreate(string folderPath, string markdown, PageAuthor author, string? slug = null)
    {
        ArgumentNullException.ThrowIfNull(folderPath);
        return Prepare(folderPath, markdown, author, slug, creating: true);
    }

    /// <summary>Valida la edición de una ruta existente y prepara sus bytes canónicos sin cambiar el slug.</summary>
    /// <param name="pagePath">Ruta relativa al vault, por ejemplo <c>wiki/redes/vlan.md</c>.</param>
    /// <param name="markdown">Página completa con su bloque de frontmatter.</param>
    /// <param name="author">Actor de la escritura.</param>
    public PageWriteResult PrepareUpdate(string pagePath, string markdown, PageAuthor author)
    {
        ArgumentNullException.ThrowIfNull(pagePath);
        return Prepare(pagePath, markdown, author, null, creating: false);
    }

    private PageWriteResult Prepare(string path, string markdown, PageAuthor author, string? slug, bool creating)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        if (author is not (PageAuthor.Owner or PageAuthor.Agent))
        {
            throw new ArgumentOutOfRangeException(nameof(author));
        }

        var diagnostics = new List<PageDiagnostic>();
        if (!IsValidEncoding(markdown))
        {
            return new PageWriteResult(null,
                [Error(path, "$", "El contenido debe poder codificarse en UTF-8.", "invalid_encoding")]);
        }

        var document = PageDocument.Parse(path, markdown, _vault.Name);
        if (creating)
        {
            if (!IsWikiFolder(path))
            {
                diagnostics.Add(Error(path, "path", "La carpeta debe estar en wiki/ y usar nombres conformes.", "invalid_folder"));
            }

            slug ??= document.Frontmatter.Title is { } title ? PageNames.DeriveSlug(title) : null;
            if (slug is not null)
            {
                if (PageNames.IsValid(slug))
                {
                    path += "/" + slug + ".md";
                }
                else
                {
                    diagnostics.Add(InvalidSlug(path));
                    slug = null;
                }
            }
        }
        else if (IsWikiPagePath(path))
        {
            slug = SlugOf(path);
        }
        else
        {
            diagnostics.Add(Error(path, "path", "La ruta debe identificar un fichero .md conforme en wiki/.", "invalid_path"));
        }

        diagnostics.AddRange(document.Diagnostics.Select(error => error with { PagePath = path }));
        var scans = new Dictionary<string, WikiScan>(StringComparer.Ordinal);
        if (slug is not null)
        {
            var scan = GetScan(_vault.Name, scans)!;
            diagnostics.AddRange(scan.Diagnostics.Where(error => error.Code == "scan_error" ||
                (error.Code is "linked_entry" or "invalid_folder" or "invalid_extension" or "invalid_slug") &&
                BlocksPath(error.PagePath, path)));
            var paths = scan.PathsBySlug.GetValueOrDefault(slug);
            if (creating && paths is not null)
            {
                diagnostics.Add(DuplicateSlug(path, slug));
            }
            else if (!creating && (paths is null || !paths.Contains(path, StringComparer.Ordinal)))
            {
                diagnostics.Add(Error(path, "path", "La página que se quiere editar no existe.", "missing_page"));
            }
            else if (!creating && _revisions is not null && paths is { Count: > 1 })
            {
                diagnostics.Add(DuplicateSlug(path, slug));
            }
        }

        PageMermaid.Check(document, path, slug, _mermaidValidator, diagnostics, writing: true);
        var hasReference = CheckReferences(document, path, slug, scans, diagnostics);
        if (author == PageAuthor.Agent && !hasReference)
        {
            diagnostics.Add(Error(path, "references", "Una escritura de agente exige al menos una referencia válida.",
                "required_reference"));
        }

        diagnostics.AddRange(CheckBodyReferences(document, path, slug, scans, proposed: true));
        var write = slug is not null && diagnostics.All(item => item.Severity != PageDiagnosticSeverity.Error)
            ? new PreparedPageWrite(path, slug, document.Serialize())
            : null;
        return new PageWriteResult(write, OrderDiagnostics(diagnostics));
    }

    private bool CheckReferences(PageDocument document, string path, string? slug,
        Dictionary<string, WikiScan> scans, List<PageDiagnostic> diagnostics, List<VaultReference>? resolved = null)
    {
        var hasReference = false;
        foreach (var reference in document.References)
        {
            if (reference.Field != "based_on")
            {
                if (_vaults.ContainsKey(reference.Vault) && _sourceExists(reference.Vault, reference.Slug))
                {
                    hasReference = true;
                    AddReference(ReferenceState.Resolved);
                    continue;
                }
            }
            else
            {
                if (reference.Vault == _vault.Name && reference.Slug == slug)
                {
                    AddError("La página no puede referenciarse a sí misma en 'based_on'.", "self_reference",
                        ReferenceState.SelfReference);
                    continue;
                }

                if (GetScan(reference.Vault, scans) is { } scan)
                {
                    if (scan.Diagnostics.Any(error => error.Code == "scan_error"))
                    {
                        AddError($"No se pudo inspeccionar el vault '{reference.Vault}'.", "reference_read_error",
                            ReferenceState.Unreadable);
                        continue;
                    }

                    if (scan.PathsBySlug.TryGetValue(reference.Slug, out var paths))
                    {
                        if (paths.Count > 1)
                        {
                            AddError($"La referencia '{reference.Value}' es ambigua.", "ambiguous_reference",
                                ReferenceState.Ambiguous);
                            continue;
                        }

                        if (ReadPage(scan, paths[0]).Error is { } readError)
                        {
                            AddError($"No se pudo leer el destino '{reference.Value}': {readError.Message}", "reference_read_error",
                                ReferenceState.Unreadable);
                            continue;
                        }

                        hasReference = true;
                        AddReference(ReferenceState.Resolved, paths[0]);
                        continue;
                    }
                }
            }

            AddError($"No existe un destino para la referencia '{reference.Value}'.", "missing_reference",
                ReferenceState.MissingTarget);
            continue;

            void AddError(string reason, string code, ReferenceState state)
            {
                diagnostics.Add(new PageDiagnostic(path, reference.Field, reference.FieldPath, reason, code));
                AddReference(state);
            }

            void AddReference(ReferenceState state, string? targetPath = null)
            {
                if (resolved is not null && slug is not null)
                {
                    var kind = reference.Field switch
                    {
                        "based_on" => ReferenceKind.BasedOn,
                        "sources" => ReferenceKind.Sources,
                        _ => ReferenceKind.Source
                    };
                    resolved.Add(new VaultReference(new ReferencePage(_vault.Name, path, slug), kind,
                        reference.Position, state, reference.Vault, reference.Slug, targetPath));
                }
            }
        }

        return hasReference;
    }

    private WikiScan? GetScan(string name, Dictionary<string, WikiScan> scans)
    {
        if (!scans.TryGetValue(name, out var scan) && _vaults.TryGetValue(name, out var vault))
        {
            scan = _revisions?.GetValueOrDefault(name) is { } revision ? ScanRevision(vault, revision) : Scan(vault);
            scans.Add(name, scan);
        }

        return scan;
    }

    private static WikiScan ScanRevision(DiscoveredVault vault, string revision)
    {
        var git = new SourceGit(vault.RepositoryPath);
        var result = new WikiScan
        {
            ReadBytes = id => git.Bytes(["cat-file", "blob", id]),
            ReadAll = scan => ReadAll(scan, git)
        };
        foreach (var entry in git.Text("ls-tree", "-rz", revision, "--", $"{vault.Name}/wiki")
                     .Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = entry.IndexOf('\t');
            var metadata = entry[..tab].Split(' ');
            var path = entry[(tab + vault.Name.Length + 2)..];
            if (metadata[0] is not ("100644" or "100755"))
            {
                result.Diagnostics.Add(Error(path, "path", "La entrada de wiki/ no es un fichero regular.", "linked_entry"));
                continue;
            }
            if (!IsWikiPagePath(path))
            {
                result.Diagnostics.Add(Error(path, "path", "Ruta de página no conforme.", "invalid_slug"));
                continue;
            }
            var slug = SlugOf(path);
            result.FilesByPath.Add(path, metadata[2]);
            if (!result.PathsBySlug.TryGetValue(slug, out var paths))
            {
                result.PathsBySlug.Add(slug, paths = []);
            }
            paths.Add(path);
        }
        return result;
    }

    private static WikiScan Scan(DiscoveredVault vault)
    {
        var result = new WikiScan();
        var pending = new Stack<(DirectoryInfo Directory, string Path)>();
        try
        {
            var root = new DirectoryInfo(vault.FolderPath);
            if (!root.Exists)
            {
                result.Diagnostics.Add(Error("wiki", "path", "No se encuentra el directorio del vault.", "scan_error"));
                return result;
            }

            if (IsLink(root))
            {
                result.Diagnostics.Add(Error("wiki", "path", "No se inspecciona un vault enlazado.", "scan_error"));
                return result;
            }

            foreach (var entry in root.EnumerateFileSystemInfos().Where(entry =>
                         entry.Name.Equals("wiki", StringComparison.OrdinalIgnoreCase)))
            {
                if (entry is DirectoryInfo wiki && entry.Name == "wiki" && !IsLink(entry))
                {
                    pending.Push((wiki, "wiki"));
                }
                else
                {
                    result.Diagnostics.Add(Error(entry.Name, "path", "wiki debe ser un directorio real con ese nombre.",
                        "invalid_folder"));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result.Diagnostics.Add(Error("wiki", "path", $"No se pudo inspeccionar wiki/: {ex.Message}", "scan_error"));
        }

        while (pending.TryPop(out var next))
        {
            try
            {
                foreach (var entry in next.Directory.EnumerateFileSystemInfos())
                {
                    var path = next.Path + "/" + entry.Name;
                    if (IsLink(entry))
                    {
                        result.Diagnostics.Add(Error(path, "path", "No se admiten enlaces del sistema de ficheros en wiki/.",
                            "linked_entry"));
                    }
                    else if (entry is DirectoryInfo folder)
                    {
                        if (!PageNames.IsValid(entry.Name))
                        {
                            result.Diagnostics.Add(Error(path, "path", "El nombre de carpeta no es conforme.", "invalid_folder"));
                        }
                        else
                        {
                            pending.Push((folder, path));
                        }
                    }
                    else if (!entry.Name.EndsWith(".md", StringComparison.Ordinal))
                    {
                        result.Diagnostics.Add(Error(path, "extension", "En wiki/ solo se admiten ficheros .md en minúscula.",
                            "invalid_extension"));
                    }
                    else
                    {
                        var slug = SlugOf(path);
                        if (!PageNames.IsValid(slug))
                        {
                            result.Diagnostics.Add(InvalidSlug(path));
                        }
                        else
                        {
                            result.FilesByPath.Add(path, entry.FullName);
                            if (!result.PathsBySlug.TryGetValue(slug, out var paths))
                            {
                                paths = [];
                                result.PathsBySlug.Add(slug, paths);
                            }

                            paths.Add(path);
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                result.Diagnostics.Add(Error(next.Path, "path", $"No se pudo inspeccionar la carpeta: {ex.Message}", "scan_error"));
            }
        }

        return result;
    }

    private static void ReadAll(WikiScan scan, SourceGit git)
    {
        var pending = scan.FilesByPath.Where(file => !scan.Reads.ContainsKey(file.Key))
            .Select(file => (file.Key, file.Value)).ToArray();
        try
        {
            git.ReadBlobs(pending, (path, bytes) => ReadPage(scan, path, () => bytes));
        }
        catch (IOException)
        {
            // Lo que falte se lee página a página, para que cada error se atribuya a la suya.
        }
    }

    private static PageRead ReadPage(WikiScan scan, string path) =>
        ReadPage(scan, path, () => scan.ReadBytes(scan.FilesByPath[path]));

    private static PageRead ReadPage(WikiScan scan, string path, Func<byte[]> readBytes)
    {
        if (scan.Reads.TryGetValue(path, out var read))
        {
            return read;
        }

        try
        {
            var markdown = PageDocument.Utf8.GetString(readBytes());
            read = new PageRead(markdown, null);
        }
        catch (DecoderFallbackException)
        {
            read = new PageRead(null, Error(path, "$", "La página no está codificada en UTF-8 válido.", "invalid_encoding"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            read = new PageRead(null, Error(path, "path", $"No se pudo leer la página: {ex.Message}", "read_error"));
        }

        scan.Reads.Add(path, read);
        return read;
    }

    private static bool IsValidEncoding(string markdown)
    {
        try
        {
            _ = PageDocument.Utf8.GetByteCount(markdown);
            return true;
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    private static bool IsLink(FileSystemInfo info) => (info.Attributes & FileAttributes.ReparsePoint) != 0;

    private static bool BlocksPath(string entry, string path)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return path.Equals(entry, comparison) || path.StartsWith(entry + "/", comparison);
    }

    public static bool IsWikiFolder(string path)
    {
        var parts = path.Split('/');
        return parts[0] == "wiki" && parts.Skip(1).All(part => PageNames.IsValid(part));
    }

    private static bool IsWikiPagePath(string path)
    {
        var separator = path.LastIndexOf('/');
        return separator >= 0 && path.EndsWith(".md", StringComparison.Ordinal) &&
            IsWikiFolder(path[..separator]) && PageNames.IsValid(SlugOf(path));
    }

    private static string SlugOf(string path) => path[(path.LastIndexOf('/') + 1)..^3];

    private static PageDiagnostic InvalidSlug(string path) =>
        Error(path, "slug", "El slug debe usar de 1 a 80 minúsculas ASCII, dígitos y guiones simples.", "invalid_slug");

    private static PageDiagnostic DuplicateSlug(string path, string slug) =>
        Error(path, "slug", $"El slug '{slug}' está repetido en el vault.", "duplicate_slug");

    private static PageDiagnostic Error(string path, string field, string message, string code) =>
        new(path, field, field == "$" ? "$" : "$." + field, message, code);

    private static PageDiagnostic[] OrderDiagnostics(IEnumerable<PageDiagnostic> diagnostics) =>
        diagnostics.OrderBy(item => item.PagePath, StringComparer.Ordinal)
            .ThenBy(item => item.FieldPath, StringComparer.Ordinal)
            .ThenBy(item => item.Line)
            .ThenBy(item => item.Code, StringComparer.Ordinal)
            .ToArray();

    private sealed class WikiScan
    {
        internal Func<string, byte[]> ReadBytes { get; init; } = File.ReadAllBytes;

        /// <summary>Adelanta en un lote la lectura de todas las páginas, si el origen lo permite.</summary>
        internal Action<WikiScan>? ReadAll { get; init; }
        internal Dictionary<string, List<string>> PathsBySlug { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, string> FilesByPath { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, PageRead> Reads { get; } = new(StringComparer.Ordinal);
        internal Dictionary<string, PageDocument> Documents { get; } = new(StringComparer.Ordinal);
        internal List<PageDiagnostic> Diagnostics { get; } = [];
    }

    private sealed record PageRead(string? Markdown, PageDiagnostic? Error);
}
