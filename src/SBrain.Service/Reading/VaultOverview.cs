using System.Globalization;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Nodo del catálogo por carpetas (IDX-013): una carpeta con hijos o una página.</summary>
/// <param name="Name">Nombre de la carpeta o título de la página.</param>
/// <param name="Slug">Slug de la página; <c>null</c> en una carpeta.</param>
/// <param name="Href">Enlace de la página; <c>null</c> en una carpeta.</param>
public sealed record CatalogNode(string Name, string? Slug, string? Href, PageType? Type, string? Summary,
    IReadOnlyList<CatalogNode> Children)
{
    internal bool IsFolder => Slug is null;

    /// <summary>Páginas de la carpeta y de sus subcarpetas (una página cuenta uno).</summary>
    internal int PageCount => IsFolder ? Children.Sum(child => child.PageCount) : 1;
}

/// <summary>Fila plana de una página del catálogo, para ordenar y filtrar por tipo.</summary>
public sealed record CatalogRow(string Slug, string Title, PageType? Type, string Folder, string? Summary, string Href);

/// <summary>Una página nombrada por una entrada del log que todavía existe (IDX-028).</summary>
public sealed record TimelinePage(string Slug, string Title, string Href);

/// <summary>Entrada de <c>log.md</c> lista para la cronología.</summary>
public sealed record TimelineEntry(DateOnly Date, string Operation, string Title,
    IReadOnlyDictionary<string, string> Fields, IReadOnlyList<TimelinePage> Pages, string? Commit);

/// <summary>Resumen del vault para su inicio (UI-013).</summary>
/// <param name="PendingSources">Fuentes registradas todavía sin página de resumen (ING-019).</param>
/// <param name="Findings">Hallazgos vigentes del lint por severidad; <c>null</c> si el lint aún no tiene resultados.</param>
/// <param name="Unreviewed">Páginas no revisadas (FM-021).</param>
/// <param name="Entry">Página de entrada (UI-072): <c>null</c> si el vault no declara <c>home</c> (REPO-023) o si no corresponde a
/// exactamente una página.</param>
/// <param name="Folders">Páginas agrupadas por carpeta (UI-072).</param>
public sealed record VaultHomeData(string Name, string Title, string Language, int PageCount, int PendingSources,
    IReadOnlyDictionary<string, int>? Findings, IReadOnlyList<TimelineEntry> LastEntries, int Unreviewed,
    VaultPage? Entry, IReadOnlyList<FolderPages> Folders);

/// <summary>Páginas de una carpeta, sin las de sus subcarpetas.</summary>
/// <param name="Folder">Ruta bajo <c>wiki/</c>; vacía en la raíz.</param>
public sealed record FolderPages(string Folder, IReadOnlyList<CatalogNode> Pages);

/// <summary>Datos de lectura de un vault (inicio, catálogo y cronología) calculados con el modelo del núcleo.</summary>
internal static class VaultOverview
{
    /// <summary>Entradas de la cronología que se enseñan en el inicio de un vault (UI-013).</summary>
    internal const int HomeEntries = 5;

    /// <summary>Catálogo del vault (el mismo de IDX-012, <see cref="VaultRepository.ReadIndex"/>) como árbol de
    /// carpetas y como filas planas.</summary>
    internal static (IReadOnlyList<CatalogNode> Tree, IReadOnlyList<CatalogRow> Rows) Catalog(
        string vault, IReadOnlyList<VaultIndexPage> pages)
    {
        var rows = pages.Select(page => new CatalogRow(page.Slug, page.Title ?? page.Slug, page.Type, FolderOf(page.Path),
            page.Summary, ShellRoutes.VaultPage(vault, page.Slug))).ToArray();
        return (Tree(rows), rows);
    }

    /// <summary>El mismo árbol a partir de las páginas ya leídas.</summary>
    internal static IReadOnlyList<CatalogNode> Tree(string vault, IEnumerable<VaultPage> pages) =>
        Tree(pages.Select(page => new CatalogRow(page.Slug, page.Frontmatter.Title ?? page.Slug, page.Frontmatter.Type,
            FolderOf(page.Path), page.Frontmatter.Summary, ShellRoutes.VaultPage(vault, page.Slug))).ToArray());

    /// <summary>Páginas no revisadas (FM-021). El historial también tiene las rutas de páginas borradas o renombradas.</summary>
    internal static int Unreviewed(ContentSnapshot snapshot, VaultRevision target)
    {
        var states = snapshot.States(target);
        return snapshot.Catalog(target).Pages.Count(page => states.GetValueOrDefault(page.Path) is { Attribution.IsReviewed: false });
    }

    /// <summary>Carpeta de una página bajo <c>wiki/</c> (<c>wiki/redes/vlan.md</c> es <c>redes</c>); vacía en la
    /// raíz.</summary>
    internal static string FolderOf(string path)
    {
        var parts = path.Split('/');
        return string.Join('/', parts.Skip(1).Take(parts.Length - 2));
    }

    /// <summary>Páginas anterior y siguiente de la misma carpeta, en el orden del árbol (UI-063).</summary>
    internal static (CatalogNode? Previous, CatalogNode? Next) Neighbours(IReadOnlyList<CatalogNode> tree, string slug)
    {
        var pages = tree.Where(node => !node.IsFolder).ToArray();
        var index = Array.FindIndex(pages, node => node.Slug == slug);
        return index >= 0
            ? (pages.ElementAtOrDefault(index - 1), pages.ElementAtOrDefault(index + 1))
            : tree.Where(node => node.IsFolder).Select(node => Neighbours(node.Children, slug))
                .FirstOrDefault(found => found != default);
    }

    /// <summary>Páginas agrupadas por carpeta, en el orden en que se leen en el árbol desplegado (UI-072).</summary>
    internal static IEnumerable<FolderPages> ByFolder(IReadOnlyList<CatalogNode> tree, string folder = "")
    {
        foreach (var child in tree.Where(node => node.IsFolder))
        {
            foreach (var group in ByFolder(child.Children, folder.Length == 0 ? child.Name : $"{folder}/{child.Name}"))
            {
                yield return group;
            }
        }
        if (tree.Where(node => !node.IsFolder).ToArray() is { Length: > 0 } pages)
        {
            yield return new(folder, pages);
        }
    }

    /// <summary>Orden de carpetas y títulos (UI-061): sin distinguir mayúsculas ni diacríticos, y el mismo en cualquier idioma de
    /// la interfaz.</summary>
    internal static readonly StringComparer NameOrder = StringComparer.Create(CultureInfo.InvariantCulture,
        CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);

    private static IReadOnlyList<CatalogNode> Tree(IReadOnlyList<CatalogRow> rows)
    {
        var folders = rows.Where(row => row.Folder.Length > 0)
            .GroupBy(row => row.Folder.Split('/')[0], StringComparer.Ordinal)
            .OrderBy(group => group.Key, NameOrder).ThenBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new CatalogNode(group.Key, null, null, null, null,
                Tree(group.Select(row => row with { Folder = row.Folder.Contains('/') ? row.Folder[(row.Folder.IndexOf('/') + 1)..] : "" })
                    .ToArray())));
        var pages = rows.Where(row => row.Folder.Length == 0).OrderBy(row => row.Title, NameOrder)
            .ThenBy(row => row.Slug, StringComparer.Ordinal)
            .Select(row => new CatalogNode(row.Title, row.Slug, row.Href, row.Type, row.Summary, []));
        return [.. folders, .. pages];
    }

    /// <summary>Entradas válidas de <c>log.md</c>, de la más reciente a la más antigua. El enlace al commit de cada
    /// una se calcula solo para las <paramref name="commitLimit"/> primeras (es una lectura de Git por entrada).</summary>
    internal static IReadOnlyList<TimelineEntry> Timeline(ContentSnapshot snapshot, VaultRevision target, int commitLimit)
    {
        var repository = new VaultRepository(target.Vault.RepositoryPath);
        VaultLogSnapshot log;
        try
        {
            log = repository.ReadLog(target.Vault, target.Commit);
        }
        catch (Exception error) when (error is IOException or ArgumentException)
        {
            return [];
        }
        var catalog = snapshot.Catalog(target);
        return log.Log.Entries.Where(VaultLog.IsValidEntry).OrderByDescending(entry => entry.LineNumber)
            .Select((entry, index) => new TimelineEntry(entry.Date, entry.Operation, entry.Title, entry.Fields,
                NamedPages(catalog, target.Vault.Name, entry),
                index < commitLimit ? CommitOf(repository, target.Vault, log, entry) : null))
            .ToArray();
    }

    private static TimelinePage[] NamedPages(VaultPageCatalog catalog, string vault, VaultLogEntry entry) =>
        new[] { "created", "modified" }.Where(entry.Fields.ContainsKey)
            .SelectMany(field => entry.Fields[field].Split(", ", StringSplitOptions.RemoveEmptyEntries))
            .Distinct(StringComparer.Ordinal)
            .Select(slug => catalog.Find(slug))
            .OfType<VaultPage>()
            .Select(page => new TimelinePage(page.Slug, page.Frontmatter.Title ?? page.Slug, ShellRoutes.VaultPage(vault, page.Slug)))
            .ToArray();

    private static string? CommitOf(VaultRepository repository, DiscoveredVault vault, VaultLogSnapshot log, VaultLogEntry entry)
    {
        try
        {
            return repository.FindLogEntryCommit(vault, log, entry);
        }
        catch (Exception error) when (error is IOException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Filtra la cronología por operación y por fechas (IDX-028). Sin operaciones, todas.</summary>
    internal static IEnumerable<TimelineEntry> Filter(IEnumerable<TimelineEntry> entries, ISet<string>? operations,
        DateOnly? since, DateOnly? until) =>
        entries.Where(entry => (operations is not { Count: > 0 } || operations.Contains(entry.Operation)) &&
            (since is null || entry.Date >= since) && (until is null || entry.Date <= until));

    /// <summary>Resumen del inicio del vault; los pendientes se cuentan como en <c>list_vaults</c>.</summary>
    /// <param name="semantic">Hallazgos semánticos, que se cuentan junto a los deterministas (LINT-035).</param>
    internal static VaultHomeData Home(ContentSnapshot snapshot, VaultRevision target, LintRunResult? lint,
        IReadOnlyList<LintFinding>? semantic = null)
    {
        var catalog = snapshot.Catalog(target);
        var sources = snapshot.Catalogs.GetValueOrDefault(target.Vault.Name);
        var pending = sources is null ? 0 : sources.Sources.Count(source =>
            sources.Find(source.CiteKey) is not null && snapshot.SummaryOf(target.Vault.Name, source.CiteKey) is null);
        var findings = lint?.Snapshot is { } done ? LintListing.Counts([.. done.Findings, .. semantic ?? []], target.Vault.Name) : null;
        return new(target.Vault.Name, target.Vault.Config.Title ?? target.Vault.Name, target.Vault.Config.Language,
            catalog.Pages.Count, pending, findings, Timeline(snapshot, target, HomeEntries).Take(HomeEntries).ToArray(),
            Unreviewed(snapshot, target), target.Vault.Config.Home is { } home ? catalog.Find(home) : null,
            ByFolder(snapshot.Tree(target)).ToArray());
    }
}
