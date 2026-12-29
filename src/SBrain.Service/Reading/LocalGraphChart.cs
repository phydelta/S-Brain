using System.Text.Json.Nodes;
using Phydelta.Ph4Blazor.Charts;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Dibujo del grafo local (UI-027) y del grafo de un vault (UI-028) con la serie <c>graph</c> de ECharts. Los colores son variables del tema, que
/// el componente resuelve de nuevo al cambiar entre claro y oscuro.</summary>
internal static class LocalGraphChart
{
    // Rojo, ocre y verde solo indican estado y el marcador, la posición actual (UI-074): los tipos se distinguen por la forma y
    // tres tintas.
    private static readonly (bool IsSource, PageType? Type, string Color, string Symbol)[] Categories =
    [
        (false, PageType.Entity, ChartColors.Primary, "circle"),
        (false, PageType.Concept, ChartColors.BodyColor, "circle"),
        (false, PageType.Source, ChartColors.Primary, "triangle"),
        (false, PageType.Synthesis, ChartColors.BodyColor, "diamond"),
        (false, PageType.Diagram, ChartColors.Primary, "roundRect"),
        (false, null, ChartColors.SecondaryColor, "circle"),
        (true, null, ChartColors.SecondaryColor, "rect")
    ];

    /// <summary>Clave del texto localizado del tipo de un nodo.</summary>
    internal static string TypeKey(bool isSource, PageType? type) =>
        isSource ? "Reading_Graph_Source" : type is { } known ? "Reading_Type_" + known : "Reading_Meta_NoType";

    internal static EChartOptions Options(LocalGraph graph, Func<string, string> text)
    {
        var used = Categories.Where(category => graph.Nodes.Any(node => node.IsSource == category.IsSource && node.Type == category.Type))
            .ToArray();
        return Draw(graph, text, [.. used.Select(category => new EChartGraphCategory
            {
                Name = text(TypeKey(category.IsSource, category.Type)),
                Symbol = category.Symbol,
                ItemStyle = new() { ["color"] = category.Color }
            })],
            node => Array.FindIndex(used, category => category.IsSource == node.IsSource && category.Type == node.Type),
            node => node.Hops switch { 0 => 28, 1 => 18, _ => 12 });
    }

    /// <summary>Grafo de un vault: un color y una zona de partida por carpeta. El tamaño crece con las referencias.</summary>
    internal static EChartOptions ByFolder(LocalGraph graph, Func<string, string> text)
    {
        var folders = graph.Nodes.Select(node => node.Folder!).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        var degrees = graph.Edges.SelectMany(edge => new[] { edge.From.Id, edge.To.Id }).CountBy(id => id).ToDictionary(StringComparer.Ordinal);
        return Draw(graph, text, [.. folders.Select((folder, index) => new EChartGraphCategory
            {
                Name = folder,
                // Con más carpetas que colores, la forma distingue las que comparten uno.
                Symbol = FolderSymbols[index / FolderColors.Length % FolderSymbols.Length],
                ItemStyle = new() { ["color"] = FolderColors[index % FolderColors.Length] }
            })],
            node => Array.IndexOf(folders, node.Folder),
            node => 8 + Math.Min(degrees.GetValueOrDefault(node.Id), 20));
    }

    private static readonly string[] FolderColors =
    [
        ChartColors.Primary, ChartColors.BodyColor, ChartColors.SecondaryColor
    ];

    private static readonly string[] FolderSymbols = ["circle", "rect", "triangle", "diamond"];

    private static EChartOptions Draw(LocalGraph graph, Func<string, string> text, EChartGraphCategory[] categories,
        Func<GraphNode, int> categoryOf, Func<GraphNode, int> sizeOf)
    {
        var grouped = graph.Nodes.Any(node => node.Folder is not null);
        return new()
        {
            // Sin animación: el grafo aparece ya colocado y respeta a quien prefiere menos movimiento.
            Animation = false,
            Tooltip = new() { Trigger = "item", Formatter = ChartFunctions.TooltipItem },
            Legend = new()
            {
                Top = "0",
                Type = "scroll",
                Extra = new()
                {
                    // Cada entrada con la forma de su categoría: varias comparten color.
                    ["data"] = new JsonArray([.. categories.Select(category => new JsonObject { ["name"] = category.Name, ["icon"] = category.Symbol })]),
                    ["pageIconColor"] = ChartColors.Primary,
                    ["pageIconInactiveColor"] = ChartColors.BorderColor
                }
            },
            Series =
            [
                new()
                {
                    Id = "local",
                    Type = EChartSeriesType.Graph,
                    Layout = "force",
                    Roam = true,
                    Draggable = true,
                    Categories = [.. categories],
                    Data = EChartData.From(graph.Nodes.Select((node, index) => new EChartGraphNode
                    {
                        Id = node.Id,
                        Name = node.Label,
                        Category = categoryOf(node),
                        SymbolSize = sizeOf(node),
                        Extra = Position(node, index, new()
                        {
                            ["value"] = text(TypeKey(node.IsSource, node.Type)),
                            ["label"] = new JsonObject { ["fontWeight"] = !grouped && node.Hops == 0 ? "bold" : "normal" }
                        })
                    })),
                    Links = EChartData.From(graph.Edges.Select(edge => new EChartGraphLink
                    {
                        Source = edge.From.Id,
                        Target = edge.To.Id,
                        Extra = new()
                        {
                            // ECharts nombra la arista por su id en la información emergente.
                            ["id"] = $"{edge.From.Label} → {edge.To.Label}",
                            ["value"] = text("Reading_Graph_" + edge.Kind),
                            // Curvaturas distintas para que dos clases entre los mismos nodos no se tapen.
                            ["lineStyle"] = new JsonObject
                            {
                                ["type"] = edge.Kind switch { GraphEdgeKind.BasedOn => "dashed", GraphEdgeKind.Citation => "dotted", _ => "solid" },
                                ["curveness"] = edge.Kind == GraphEdgeKind.BasedOn ? 0.25 : 0.1
                            }
                        }
                    })),
                    EdgeSymbol = ["none", "arrow"],
                    Label = new() { ["show"] = true, ["position"] = "bottom", ["width"] = 130, ["overflow"] = "truncate" },
                    LineStyle = new() { ["width"] = 1.5, ["color"] = ChartColors.SecondaryColor },
                    Emphasis = new() { ["focus"] = "adjacency" },
                    Force = new()
                    {
                        // Con más nodos se separan menos, para que el grafo quepa en el lienzo.
                        ["repulsion"] = Math.Clamp(8000 / Math.Max(1, graph.Nodes.Count), 60, 900),
                        ["edgeLength"] = new JsonArray(70, 140), ["gravity"] = 0.2,
                        // Un grafo grande se coloca por pasos, a la vista, para no bloquear el navegador.
                        ["layoutAnimation"] = graph.Nodes.Count > 300
                    },
                    Extra = new()
                    {
                        ["top"] = 40,
["bottom"] = 30,
                        ["edgeSymbolSize"] = 7,
                        ["cursor"] = "pointer",
                        ["labelLayout"] = new JsonObject { ["hideOverlap"] = true },
                        ["scaleLimit"] = new JsonObject { ["min"] = 0.3, ["max"] = 4 }
                    }
                }
            ]
        };

        // Cada carpeta parte de su sitio en un círculo, y las referencias acercan después lo relacionado.
        JsonObject Position(GraphNode node, int index, JsonObject extra)
        {
            if (grouped)
            {
                var angle = 2 * Math.PI * categoryOf(node) / categories.Length;
                var radius = categories.Length == 1 ? 0 : 60 * Math.Sqrt(graph.Nodes.Count);
                extra["x"] = radius * Math.Cos(angle) + index % 17 * 6;
                extra["y"] = radius * Math.Sin(angle) + index % 13 * 6;
            }
            return extra;
        }
    }
}
