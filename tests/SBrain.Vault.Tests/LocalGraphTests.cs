using System.Text.Json;
using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Issue #47: construcción del grafo local (UI-027) sobre vaults sintéticos y sobre el de ejemplo.</summary>
[TestClass]
public sealed class LocalGraphTests
{
    private static ReadingWorld s_world = null!;
    private static ReadingWorld s_demo = null!;

    [ClassInitialize]
    public static void Prepare(TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
        s_demo = ReadingWorld.CreateDemo();
    }

    [ClassCleanup]
    public static void Clean()
    {
        s_world.Dispose();
        s_demo.Dispose();
    }

    private static LocalGraph Graph(string slug, int hops = 1) =>
        LocalGraph.Build(s_world.Snapshot, "personal", s_world.Page(s_world.Personal, slug), hops);

    private static string[] Edges(LocalGraph graph) =>
        [.. graph.Edges.Select(edge => $"{edge.From.Label} -{edge.Kind}-> {edge.To.Label}")];

    [TestMethod]
    [Description("Issue #47, UI-027: a 1 salto están la página, sus vecinos de todos los vaults en los dos sentidos y la clase de cada referencia, sin repetir ni enlazarse a sí misma")]
    public void Ui027_VecinosAUnSalto()
    {
        var graph = Graph("nota-a");

        Assert.AreEqual(("Nota A", 0), (graph.Nodes[0].Label, graph.Nodes[0].Hops));
        var edges = Edges(graph);
        foreach (var expected in new[]
        {
            "Nota A -BasedOn-> Base", "Nota A -Citation-> manual", "Enlaza a A -Link-> Nota A", "Basada en A -BasedOn-> Nota A",
            "Neighbor links (vecino) -Link-> Nota A", "Neighbor links (vecino) -BasedOn-> Nota A", "Twice (vecino) -Link-> Nota A"
        })
        {
            Assert.AreEqual(1, edges.Count(edge => edge == expected), expected + " en " + string.Join("; ", edges));
        }
        Assert.IsFalse(graph.Edges.Any(edge => edge.From == edge.To));
        Assert.IsTrue(graph.Nodes.Skip(1).All(node => node.Hops == 1));
        Assert.IsFalse(graph.Nodes.Any(node => node.Label == "Cita sin enlace"), "Está a 2 saltos, por la fuente.");

        var source = graph.Nodes.Single(node => node.IsSource);
        Assert.AreEqual(ShellRoutes.Source("personal", "manual"), source.Href);
        Assert.IsNull(source.Type);
        var neighbour = graph.Nodes.Single(node => node.Label == "Twice (vecino)");
        Assert.AreEqual((PageType.Concept, ShellRoutes.VaultPage("vecino", "enlaza-dos-veces")), (neighbour.Type!.Value, neighbour.Href));
    }

    [TestMethod]
    [Description("Issue #47, UI-027: el grafo incluye las referencias entre los vecinos, no solo las de la página")]
    public void Ui027_IncluyeLasReferenciasEntreVecinos()
    {
        var edges = Edges(Graph("inicio"));
        CollectionAssert.Contains(edges, "Inicio de pruebas -Link-> Nota A");
        CollectionAssert.Contains(edges, "Nota A -Citation-> manual");
    }

    [TestMethod]
    [Description("Issue #47, UI-027: a 2 saltos se añaden los vecinos de los vecinos")]
    public void Ui027_AmpliableADosSaltos()
    {
        var one = Graph("nota-a");
        var two = Graph("nota-a", 2);

        Assert.AreEqual(2, two.Nodes.Single(node => node.Label == "Cita sin enlace").Hops);
        CollectionAssert.IsSubsetOf(Edges(one), Edges(two));
        Assert.IsGreaterThan(one.Nodes.Count, two.Nodes.Count);
    }

    [TestMethod]
    [Description("Issue #47, UI-027: las referencias rotas no crean nodos, y una página sin referencias queda sola")]
    public void Ui027_SinReferenciasRotas()
    {
        var broken = Graph("rota-meta");
        Assert.HasCount(1, broken.Nodes);
        Assert.IsEmpty(broken.Edges);
        Assert.HasCount(1, Graph("huerfana").Nodes);
    }

    [TestMethod]
    [Description("Issue #47: el grafo de cada página del vault de ejemplo muestra sus vecinos, y todos sus nodos llevan a una vista que existe")]
    public void Demo_CadaPaginaMuestraSusVecinos()
    {
        var pages = s_demo.Snapshot.Catalog(s_demo.Demo).Pages;
        var hrefs = pages.Select(page => ShellRoutes.VaultPage("demo", page.Slug))
            .Concat(s_demo.Snapshot.Catalogs["demo"].Sources.Select(source => ShellRoutes.Source("demo", source.CiteKey))).ToArray();
        foreach (var page in pages)
        {
            var graph = LocalGraph.Build(s_demo.Snapshot, "demo", page, 1);
            CollectionAssert.IsSubsetOf(graph.Nodes.Select(node => node.Href).ToArray(), hrefs, page.Slug);
            var self = new ReferencePage("demo", page.Path, page.Slug);
            foreach (var from in s_demo.Snapshot.Graph!.Backlinks(self).Where(from => from != self))
            {
                Assert.IsTrue(graph.Nodes.Any(node => node.Href == ShellRoutes.VaultPage("demo", from.Slug)), $"{from.Slug} -> {page.Slug}");
            }
        }
        Assert.IsGreaterThan(3, LocalGraph.Build(s_demo.Snapshot, "demo", s_demo.Page(s_demo.Demo, "tomate"), 1).Nodes.Count);
    }

    [TestMethod]
    [Description("Issue #47, UI-027: el dibujo distingue páginas de fuentes por la forma, da el tipo y la clase de referencia y usa colores del tema")]
    public void Ui027_OpcionesDelDibujo()
    {
        var graph = Graph("nota-a");
        using var json = JsonDocument.Parse(LocalGraphChart.Options(graph, key => key).ToJson());
        var series = json.RootElement.GetProperty("series")[0];
        var categories = series.GetProperty("categories").EnumerateArray().ToArray();
        CollectionAssert.AreEqual(new[] { "Reading_Type_Concept", "Reading_Graph_Source" },
            categories.Select(category => category.GetProperty("name").GetString()).ToArray(), "Solo los tipos presentes.");
        CollectionAssert.AreEqual(new[] { "circle", "rect" }, categories.Select(category => category.GetProperty("symbol").GetString()).ToArray());
        Assert.IsTrue(categories.All(category => category.GetProperty("itemStyle").GetProperty("color").GetString()!.StartsWith("var(--", StringComparison.Ordinal)));
        foreach (var node in series.GetProperty("data").EnumerateArray())
        {
            var category = categories[node.GetProperty("category").GetInt32()].GetProperty("name").GetString();
            Assert.AreEqual(category, node.GetProperty("value").GetString());
        }
        var links = series.GetProperty("links").EnumerateArray().ToArray();
        Assert.HasCount(graph.Edges.Count, links);
        Assert.IsTrue(links.Any(link => link.GetProperty("id").GetString() == "Nota A → Base"), "La arista se nombra con los títulos.");
        CollectionAssert.AreEquivalent(new[] { "solid", "dashed", "dotted" },
            links.Select(link => link.GetProperty("lineStyle").GetProperty("type").GetString()).Distinct().ToArray());
    }
}
