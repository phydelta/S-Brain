using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Clase de una arista del grafo (UI-027): enlace, <c>based_on</c> o cita.</summary>
public enum GraphEdgeKind { Link, BasedOn, Citation }

/// <param name="Id">Identificador del nodo dentro del grafo.</param>
/// <param name="Label">Título de la página o cite-key de la fuente, con su vault si no es el de la página central.</param>
/// <param name="Type">Tipo de la página; <c>null</c> si no se puede leer o si el nodo es una fuente.</param>
/// <param name="Hops">Distancia a la página central: 0 es ella misma.</param>
/// <param name="Folder">Carpeta de la página, desde <c>wiki</c>; solo en el grafo de un vault.</param>
/// <param name="OtherVault">Vault del nodo si no es el de la página central.</param>
public sealed record GraphNode(string Id, string Label, bool IsSource, PageType? Type, string Href, int Hops, string? Folder = null, string? OtherVault = null)
{
    /// <summary>Etiqueta sin el vault.</summary>
    internal string Title => OtherVault is null ? Label : Label[..^(OtherVault.Length + 3)];
}

public sealed record GraphEdge(GraphNode From, GraphNode To, GraphEdgeKind Kind);

/// <summary>
/// Grafo local de una página (UI-027): ella, las páginas y fuentes a 1 o 2 saltos en cualquier sentido, y todas las
/// referencias entre ellas, de todos los vaults. Sale del grafo de referencias del núcleo (LNK-015, LNK-016), así que
/// solo contiene referencias que resuelven.
/// </summary>
public sealed record LocalGraph(IReadOnlyList<GraphNode> Nodes, IReadOnlyList<GraphEdge> Edges)
{
    /// <summary>Nodos a partir de los cuales el grafo de un vault no se dibuja (UI-028).</summary>
    internal const int MaxNodes = 2000;

    /// <summary>Página (por su ruta) o fuente (por su cite-key) de un vault.</summary>
    private readonly record struct NodeKey(string Vault, string Name, bool IsSource);

    internal static LocalGraph Build(ContentSnapshot snapshot, string vault, VaultPage page, int hops)
    {
        var edges = (snapshot.Graph?.References ?? []).Select(Edge).OfType<(NodeKey From, NodeKey To, GraphEdgeKind Kind)>()
            .Where(edge => edge.From != edge.To).Distinct().ToArray();
        var neighbours = edges.SelectMany(edge => new[] { (Key: edge.From, Other: edge.To), (Key: edge.To, Other: edge.From) })
            .ToLookup(pair => pair.Key, pair => pair.Other);

        var center = new NodeKey(vault, page.Path, false);
        var distances = new Dictionary<NodeKey, int> { [center] = 0 };
        var frontier = new List<NodeKey> { center };
        for (var hop = 1; hop <= hops; hop++)
        {
            frontier = frontier.SelectMany(key => neighbours[key]).Distinct().Where(key => distances.TryAdd(key, hop)).ToList();
        }

        var pages = distances.Keys.Where(key => !key.IsSource).Select(key => key.Vault).Distinct(StringComparer.Ordinal)
            .Select(snapshot.Find).OfType<VaultRevision>()
            .SelectMany(target => snapshot.Catalog(target).Pages.Select(item => (Key: new NodeKey(target.Vault.Name, item.Path, false), Page: item)))
            .Where(item => distances.ContainsKey(item.Key)).ToDictionary(item => item.Key, item => item.Page);
        var nodes = distances.OrderBy(pair => pair.Value).ThenBy(pair => pair.Key.IsSource)
            .ThenBy(pair => pair.Key.Vault, StringComparer.Ordinal).ThenBy(pair => pair.Key.Name, StringComparer.Ordinal)
            .Select((pair, index) => (pair.Key, Node: Node(pair.Key, index, pair.Value))).ToDictionary(item => item.Key, item => item.Node);

        return new(nodes.Values.OrderBy(node => node.Hops).ToArray(),
            edges.Where(edge => nodes.ContainsKey(edge.From) && nodes.ContainsKey(edge.To))
                .Select(edge => new GraphEdge(nodes[edge.From], nodes[edge.To], edge.Kind))
                .OrderBy(edge => edge.From.Hops).ThenBy(edge => edge.From.Label, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(edge => edge.Kind).ThenBy(edge => edge.To.Label, StringComparer.CurrentCultureIgnoreCase).ToArray());

        GraphNode Node(NodeKey key, int index, int distance)
        {
            var found = pages.GetValueOrDefault(key);
            var slug = found?.Slug ?? Path.GetFileNameWithoutExtension(key.Name);
            var label = key.IsSource ? key.Name : found?.Frontmatter.Title ?? slug;
            return new("n" + index, key.Vault == vault ? label : $"{label} ({key.Vault})", key.IsSource, found?.Frontmatter.Type,
                key.IsSource ? ShellRoutes.Source(key.Vault, key.Name) : ShellRoutes.VaultPage(key.Vault, slug), distance, OtherVault: key.Vault == vault ? null : key.Vault);
        }
    }

    /// <summary>Grafo de un vault (UI-028): sus páginas, filtradas, y las referencias entre ellas.</summary>
    /// <param name="folder">Carpeta desde <c>wiki</c>, con sus subcarpetas.</param>
    internal static LocalGraph Whole(ContentSnapshot snapshot, VaultRevision target, PageType? type, string? folder, string? tag)
    {
        var vault = target.Vault.Name;
        var nodes = snapshot.Catalog(target).Pages
            .Where(page => (type is null || page.Frontmatter.Type == type) && (tag is null || page.Frontmatter.Tags?.Contains(tag) == true) &&
                (folder is null || page.Path.StartsWith(folder + "/", StringComparison.Ordinal)))
            .OrderBy(page => page.Path, StringComparer.Ordinal)
            .Select((page, index) => (page.Path, Node: new GraphNode("n" + index, page.Frontmatter.Title ?? page.Slug, false, page.Frontmatter.Type,
                ShellRoutes.VaultPage(vault, page.Slug), 0, page.Path[..page.Path.LastIndexOf('/')])))
            .ToDictionary(item => new NodeKey(vault, item.Path, false), item => item.Node);
        return new(nodes.Values.ToArray(), (snapshot.Graph?.References ?? []).Where(reference => reference.From.Vault == vault).Select(Edge)
            .OfType<(NodeKey From, NodeKey To, GraphEdgeKind Kind)>()
            .Where(edge => edge.From != edge.To && nodes.ContainsKey(edge.From) && nodes.ContainsKey(edge.To)).Distinct()
            .Select(edge => new GraphEdge(nodes[edge.From], nodes[edge.To], edge.Kind))
            .OrderBy(edge => edge.From.Label, StringComparer.CurrentCultureIgnoreCase).ThenBy(edge => edge.Kind)
            .ThenBy(edge => edge.To.Label, StringComparer.CurrentCultureIgnoreCase).ToArray());
    }

    private static (NodeKey From, NodeKey To, GraphEdgeKind Kind)? Edge(VaultReference reference)
    {
        var from = new NodeKey(reference.From.Vault, reference.From.Path, false);
        return reference switch
        {
            // Un enlace a una sección que no existe sigue llevando a su página, como en los enlaces entrantes.
            { Kind: ReferenceKind.Wikilink or ReferenceKind.BasedOn, TargetPath: { } path,
                State: ReferenceState.Resolved or ReferenceState.MissingSection } =>
                (from, new(reference.TargetVault, path, false),
                    reference.Kind == ReferenceKind.BasedOn ? GraphEdgeKind.BasedOn : GraphEdgeKind.Link),
            { Kind: ReferenceKind.Citation or ReferenceKind.Sources or ReferenceKind.Source, State: ReferenceState.Resolved } =>
                (from, new(reference.TargetVault, reference.Target, true), GraphEdgeKind.Citation),
            _ => null
        };
    }
}
