using System.Collections.Concurrent;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Lecturas de contenido ancladas a los commits derivados de cada repositorio (MCP-013, MCP-017): ninguna
/// lectura consulta el árbol de trabajo, así que una escritura concurrente no mezcla revisiones.</summary>
internal sealed class ServiceContent(VaultInstallation installation, InstallationOptions options)
{
    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<string, SourceTextInfo> _texts = new(StringComparer.Ordinal);
    private ContentSnapshot? _last;

    internal IReadOnlyList<VaultRevision> Vaults => Read().Vaults;
    internal IReadOnlyDictionary<string, SourceCatalog> Catalogs => Read().Catalogs;
    internal VaultPageCatalog Catalog(VaultRevision target) => Read().Catalog(target);

    internal ContentSnapshot Read()
    {
        var vaults = installation.ReadVaults();
        var key = string.Join('\n', vaults.Select(item => $"{item.Vault.RepositoryPath}:{item.Vault.Name}@{item.Commit}"));
        lock (_gate)
        {
            if (_last?.Key == key)
            {
                return _last;
            }
        }
        var built = new ContentSnapshot(key, vaults, options.RawFileBytes);
        lock (_gate)
        {
            _last = built;
        }
        return built;
    }

    /// <summary>Texto extraído de una fuente, calculado bajo demanda y guardado solo en memoria por su hash (MCP-017).</summary>
    internal SourceTextInfo TextInfo(VaultRevision target, RegisteredSource source) =>
        _texts.GetOrAdd(source.Sha256 + "." + source.Extension, _ =>
        {
            try
            {
                var text = SourceRepository.OpenForInspection(target.Vault.RepositoryPath, options.RawFileBytes)
                    .ReadText(target.Vault, source.CiteKey, target.Commit);
                return new(text.HasText, text.NoTextReason, text.TotalPages);
            }
            catch (IOException error)
            {
                return new(false, error.Message, null);
            }
        });
}

internal sealed record SourceTextInfo(bool HasText, string? NoTextReason, int? Pages);

internal sealed class ContentSnapshot
{
    private readonly ConcurrentDictionary<string, VaultPageCatalog> _pages = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Vault, string Path), IReadOnlyDictionary<(int Line, int Column), string>> _contexts = new();
    private readonly ConcurrentDictionary<string, IReadOnlyList<CatalogNode>> _trees = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyList<string>> _images = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<string, VaultPageState>> _states = new(StringComparer.Ordinal);
    private readonly Lazy<IReadOnlyDictionary<string, SourceCatalog>> _catalogs;
    private readonly Lazy<Dictionary<SourceReference, SourcePageEvidence>> _summaries;
    private readonly Lazy<ReferenceGraph?> _graph;
    private readonly Dictionary<string, VaultRevision> _unique;
    private readonly Dictionary<string, string> _revisions;

    internal ContentSnapshot(string key, VaultRevision[] vaults, long maxBytes)
    {
        Key = key;
        Vaults = vaults;
        _unique = vaults.GroupBy(item => item.Vault.Name, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        _revisions = _unique.ToDictionary(pair => pair.Key, pair => pair.Value.Commit, StringComparer.Ordinal);
        _catalogs = new(() => _unique.ToDictionary(pair => pair.Key, pair =>
            SourceRepository.OpenForInspection(pair.Value.Vault.RepositoryPath, maxBytes)
                .ReadCatalog(pair.Value.Vault, pair.Value.Commit), StringComparer.Ordinal));
        _graph = new(() => _unique.Values.FirstOrDefault() is { } first ? Pages(first).InspectReferenceGraph() : null);
        _summaries = new(() => (Graph?.SourceEvidence ?? []).Where(page => page.SummaryOf is not null)
            .GroupBy(page => page.SummaryOf!)
            .ToDictionary(group => group.Key, group => group.MinBy(page => page.PageSlug, StringComparer.Ordinal)!));
    }

    internal string Key { get; }
    internal IReadOnlyList<VaultRevision> Vaults { get; }
    internal IReadOnlyDictionary<string, SourceCatalog> Catalogs => _catalogs.Value;
    internal ReferenceGraph? Graph => _graph.Value;

    /// <summary>Vault con ese nombre: <c>null</c> si no existe o está duplicado (el llamador distingue con
    /// <see cref="Count"/>).</summary>
    internal VaultRevision? Find(string name) => _unique.GetValueOrDefault(name);

    internal int Count(string name) => Vaults.Count(item => item.Vault.Name == name);

    internal VaultPageCatalog Catalog(VaultRevision target) =>
        _pages.GetOrAdd(target.Vault.Name, _ => Pages(target).Inspect());

    /// <summary>Árbol de páginas del vault por carpetas (UI-061).</summary>
    internal IReadOnlyList<CatalogNode> Tree(VaultRevision target) =>
        _trees.GetOrAdd(target.Vault.Name, name => VaultOverview.Tree(name, Catalog(target).Pages));

    /// <summary>Texto que rodea a cada wikilink de una página, por su posición (UI-070).</summary>
    internal IReadOnlyDictionary<(int Line, int Column), string> LinkContexts(string vault, VaultPage page) =>
        _contexts.GetOrAdd((vault, page.Path), _ => LinkContext.Read(vault, page, (name, slug) =>
            Find(name) is { } target ? Catalog(target).Find(slug)?.Frontmatter.Title : null));

    internal SourcePageEvidence? SummaryOf(string vault, string citeKey) =>
        _summaries.Value.GetValueOrDefault(new SourceReference(vault, citeKey));

    /// <summary>Último cambio y revisión de cada página del vault, por ruta. Vacío si no se puede leer el historial.</summary>
    internal IReadOnlyDictionary<string, VaultPageState> States(VaultRevision target) =>
        _states.GetOrAdd(target.Vault.Name, _ =>
        {
            try
            {
                return VaultPageHistory.ReadAll(target.Vault, target.Commit);
            }
            catch (IOException)
            {
                return new Dictionary<string, VaultPageState>();
            }
        });

    /// <summary>Imágenes de <c>raw/assets/</c> del vault en esta instantánea, relativas a esa carpeta.</summary>
    internal IReadOnlyList<string> Images(VaultRevision target) =>
        _images.GetOrAdd(target.Vault.Name, _ => VaultPages.ListImages(target.Vault, target.Commit));

    /// <summary>Páginas del vault ancladas a los commits de esta instantánea. Con <paramref name="mermaid"/> se validan
    /// los bloques Mermaid al preparar una escritura (el editor lo necesita; la lectura no).</summary>
    internal VaultPages Pages(VaultRevision target, IMermaidValidator? mermaid = null) => new(target.Vault,
        (vault, key) => Catalogs.TryGetValue(vault, out var catalog) && catalog.Find(key) is not null,
        _unique.Values.Where(item => item.Vault.Name != target.Vault.Name).Select(item => item.Vault), mermaid, _revisions);
}
