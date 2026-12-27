using System.Text.Json.Nodes;
using Phydelta.Ph4Blazor.Charts;
using SBrain.Vault;

namespace SBrain.Service;

/// <summary>Dibujo del grafo local (UI-027) con la serie <c>graph</c> de ECharts. Los colores son variables del tema, que
/// el componente resuelve de nuevo al cambiar entre claro y oscuro.</summary>
internal static class LocalGraphChart
{
    private static readonly (bool IsSource, PageType? Type, string Color)[] Categories =
    [
        (false, PageType.Entity, ChartColors.Success),
        (false, PageType.Concept, ChartColors.Primary),
        (false, PageType.Source, ChartColors.Info),
        (false, PageType.Synthesis, ChartColors.Warning),
        (false, PageType.Diagram, ChartColors.Danger),
        (false, null, ChartColors.Secondary),
        (true, null, ChartColors.SecondaryColor)
    ];

    /// <summary>Clave del texto localizado del tipo de un nodo.</summary>
    internal static string TypeKey(bool isSource, PageType? type) =>
        isSource ? "Reading_Graph_Source" : type is { } known ? "Reading_Type_" + known : "Reading_Meta_NoType";

    internal static EChartOptions Options(LocalGraph graph, Func<string, string> text)
    {
        var used = Categories.Where(category => graph.Nodes.Any(node => node.IsSource == category.IsSource && node.Type == category.Type))
            .ToArray();
        return new()
        {
            // Sin animación: el grafo aparece ya colocado y respeta a quien prefiere menos movimiento.
            Animation = false,
            Tooltip = new() { Trigger = "item", Formatter = ChartFunctions.TooltipItem },
            Legend = new() { Data = [.. used.Select(category => text(TypeKey(category.IsSource, category.Type)))], Top = "0", Type = "scroll" },
            Series =
            [
                new()
                {
                    Id = "local",
                    Type = EChartSeriesType.Graph,
                    Layout = "force",
                    Roam = true,
                    Draggable = true,
                    Categories = [.. used.Select(category => new EChartGraphCategory
                    {
                        Name = text(TypeKey(category.IsSource, category.Type)),
                        Symbol = category.IsSource ? "rect" : "circle",
                        ItemStyle = new() { ["color"] = category.Color }
                    })],
                    Data = EChartData.From(graph.Nodes.Select(node => new EChartGraphNode
                    {
                        Id = node.Id,
                        Name = node.Label,
                        Category = Array.FindIndex(used, category => category.IsSource == node.IsSource && category.Type == node.Type),
                        SymbolSize = node.Hops switch { 0 => 28, 1 => 18, _ => 12 },
                        Extra = new()
                        {
                            ["value"] = text(TypeKey(node.IsSource, node.Type)),
                            ["label"] = new JsonObject { ["fontWeight"] = node.Hops == 0 ? "bold" : "normal" }
                        }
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
                        ["repulsion"] = Math.Clamp(8000 / graph.Nodes.Count, 60, 900),
                        ["edgeLength"] = new JsonArray(70, 140), ["gravity"] = 0.2, ["layoutAnimation"] = false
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
    }
}
