namespace SBrain.Service;

/// <summary>Página o fuente de un lado del mapa, con las clases de sus referencias en ese sentido.</summary>
public sealed record Connection(GraphNode Node, IReadOnlyList<GraphEdgeKind> Kinds);

/// <summary>Grafo local a 1 salto separado por sentido (UI-071): lo que se refiere a la página y aquello a lo que ella se
/// refiere. Lo que tiene referencias en los dos sentidos está en los dos lados.</summary>
public sealed record ConnectionMap(IReadOnlyList<Connection> Incoming, IReadOnlyList<Connection> Outgoing)
{
    internal static ConnectionMap Of(LocalGraph graph)
    {
        var center = graph.Nodes[0];
        return new(Side(graph.Edges.Where(edge => edge.To == center), edge => edge.From),
            Side(graph.Edges.Where(edge => edge.From == center), edge => edge.To));
    }

    private static Connection[] Side(IEnumerable<GraphEdge> edges, Func<GraphEdge, GraphNode> other) =>
        [.. edges.GroupBy(other).OrderBy(group => group.Key.Label, VaultOverview.NameOrder).ThenBy(group => group.Key.Id, StringComparer.Ordinal)
            .Select(group => new Connection(group.Key, [.. group.Select(edge => edge.Kind).Order()]))];
}
