using Phydelta.Ph4Blazor.Integrations.CodeEditor;
using SBrain.Service;

namespace SBrain.Vault.Tests;

/// <summary>Issue #47: sugerencias del editor (UI-035, UI-036) sobre los vaults sintéticos de <see cref="ReadingWorld"/>.</summary>
[TestClass]
public sealed class ReferenceCompletionTests
{
    private const string Draft = "---\ntype: concept\ntitle: Nota A\n---\n# Borrador\n\n## Sección sin guardar\n\n";
    private static ReadingWorld s_world = null!;

    [ClassInitialize]
    public static void Prepare(TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
        s_world.Fixture.Write("vecino/raw/assets/fotos/mapa.png", "imagen de prueba");
        s_world.Commit();
    }

    [ClassCleanup]
    public static void Clean() => s_world.Dispose();

    /// <summary>Sugerencias al escribir <paramref name="typed"/> al final de una línea, con el disparador que elige
    /// Ph4Blazor: el más cercano al cursor.</summary>
    private static IReadOnlyList<CodeCompletionItem> Suggest(string typed)
    {
        var (index, trigger) = ReferenceCompletion.Triggers.Select(item => (typed.LastIndexOf(item, StringComparison.Ordinal), item)).Max();
        var query = typed[(index + trigger.Length)..];
        return ReferenceCompletion.Suggest(s_world.Snapshot, "personal", "nota-a", Draft,
            new CodeCompletionContext(Draft + typed, trigger, query, 9, typed.Length + 1, false));
    }

    private static string[] Inserted(string typed) => [.. Suggest(typed).Select(item => item.InsertText!)];

    [TestMethod]
    [Description("Issue #47, UI-035: las páginas se buscan por título y por slug, sin distinguir mayúsculas ni tildes, y se inserta el slug")]
    [DataRow("[[huérf", "huerfana]]")]
    [DataRow("[[HUERF", "huerfana]]")]
    [DataRow("[[cita sin", "cita-a-a]]")]
    [DataRow("[[cita-a", "cita-a-a]]")]
    [DataRow("[[vecino:guía del", "vecino:guia-vecino]]")]
    public void Ui035_SugierePaginasPorTituloYPorSlug(string typed, string expected) =>
        CollectionAssert.AreEqual(new[] { expected }, Inserted(typed));

    [TestMethod]
    [Description("Issue #47, UI-035: la lista se reduce al escribir; sin prefijo solo salen páginas del vault y los slugs ambiguos no se ofrecen")]
    public void Ui035_FiltraMientrasSeEscribe()
    {
        var all = Inserted("[[");
        CollectionAssert.Contains(all, "nota-a]]");
        Assert.IsFalse(all.Any(item => item.Contains(':', StringComparison.Ordinal)));
        Assert.IsLessThan(all.Length, Inserted("[[nota").Length);
        Assert.AreEqual("nota-a]]", Inserted("[[nota")[0], "Primero las que empiezan por lo escrito.");
        Assert.IsEmpty(Suggest("[[no-hay-nada-asi"));
        Assert.IsEmpty(Suggest("[[vecino:repetido"));
        Assert.IsEmpty(Suggest("[[nota-a|texto"), "Tras la barra se escribe el texto del enlace.");
    }

    [TestMethod]
    [Description("Issue #47, UI-035: tras # se sugieren las secciones de la página elegida; las de la propia página, del borrador sin guardar")]
    public void Ui035_SugiereSecciones()
    {
        CollectionAssert.AreEqual(new[] { "nota-a#Borrador]]", "nota-a#Sección sin guardar]]" }, Inserted("[[nota-a#"));
        CollectionAssert.AreEqual(new[] { "nota-a#Sección sin guardar]]" }, Inserted("[[nota-a#seccion"));
        CollectionAssert.AreEqual(new[] { "mezcla#Mezcla]]" }, Inserted("[[mezcla#"));
        CollectionAssert.AreEqual(new[] { "mezcla]]", "mezcla#Mezcla]]" }, Inserted("[[mezcla"), "Con el slug completo, también sus secciones.");
        Assert.IsEmpty(Suggest("[[vecino:guia-vecino#"));
        Assert.IsEmpty(Suggest("[[no-existe#"));
    }

    [TestMethod]
    [Description("Issue #47, UI-035, LNK-007: no se ofrecen encabezados que no caben en la gramática de un wikilink")]
    public void Ui035_OmiteSeccionesQueNoSePuedenEnlazar()
    {
        var document = PageDocument.Parse("wiki/x.md", "---\ntype: concept\ntitle: X\n---\n# Bien\n\n## Con | barra\n\n## Con [enlace](/x)\n\n## ^ancla\n", "personal");
        CollectionAssert.AreEqual(new[] { "Bien" }, document.LinkableSections().ToArray());
    }

    [TestMethod]
    [Description("Issue #47, UI-035: tras ![[ se sugieren las imágenes de raw/assets/ y no páginas")]
    public void Ui035_SugiereImagenes()
    {
        CollectionAssert.AreEqual(new[] { "plano.svg]]" }, Inserted("![["));
        CollectionAssert.AreEqual(new[] { "plano.svg]]" }, Inserted("![[pla"));
        Assert.IsEmpty(Suggest("![[nota"));
        CollectionAssert.AreEqual(new[] { "vecino:fotos/mapa.png]]" }, Inserted("![[vecino:map"));
    }

    [TestMethod]
    [Description("Issue #47, UI-036: las citas ofrecen las cite-keys con el título de su página source, también de otros vaults y tras un punto y coma")]
    public void Ui036_SugiereCitas()
    {
        var item = Assert.ContainsSingle(Suggest("[@"));
        Assert.AreEqual("manual", item.Label);
        Assert.AreEqual("Resumen del manual", item.Detail);
        Assert.AreEqual("manual]", item.InsertText);
        CollectionAssert.AreEqual(new[] { "manual]" }, Inserted("[@resumen"), "También se busca por el título.");
        Assert.AreEqual("Guide summary", Assert.ContainsSingle(Suggest("[@vecino:")).Detail);
        CollectionAssert.AreEqual(new[] { "manual, p. 3; @vecino:guia]" }, Inserted("[@manual, p. 3; @vecino:gu"));
        CollectionAssert.AreEqual(new[] { "manual; @manual]" }, Inserted("[@manual; "));
        Assert.IsEmpty(Suggest("[@manual, p"), "Tras la coma va el localizador.");
    }

    [TestMethod]
    [Description("Issue #47: todo lo que se inserta es una referencia válida que resuelve")]
    [DataRow("[[")]
    [DataRow("[[vecino:")]
    [DataRow("[[nota-a#")]
    [DataRow("[[nota-a")]
    [DataRow("![[")]
    [DataRow("![[vecino:")]
    [DataRow("[@")]
    [DataRow("[@vecino:")]
    [DataRow("[@manual, p. 3; @")]
    public void LoInsertadoResuelve(string typed)
    {
        var (index, trigger) = ReferenceCompletion.Triggers.Select(item => (typed.LastIndexOf(item, StringComparison.Ordinal), item)).Max();
        var items = Suggest(typed);
        Assert.IsNotEmpty(items);
        foreach (var item in items)
        {
            var line = typed[..(index + trigger.Length)] + item.InsertText;
            var references = s_world.Snapshot.Pages(s_world.Personal).PreviewDraft("wiki/nota-a.md", Draft + line + "\n").References;
            Assert.IsNotEmpty(references, line);
            Assert.IsTrue(references.All(reference => reference.State == ReferenceState.Resolved), line);
        }
    }
}
