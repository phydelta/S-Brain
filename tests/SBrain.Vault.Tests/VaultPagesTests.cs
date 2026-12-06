using System.Text;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class VaultPagesTests
{
    private const string Minimum = "---\ntype: concept\ntitle: Nota\n---\n";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("sbrain-pages-");
    private readonly HashSet<(string Vault, string Key)> _sources = [];

    [TestCleanup]
    public void Clean()
    {
        _root.Delete(recursive: true);
    }

    [TestMethod]
    public void Inspect_OnlyConformingWikiPathsAreServedInPathOrder()
    {
        var vault = MakeVault("personal");
        Put(vault, "wiki/zona/fondo/nota.md", Minimum);
        Put(vault, "wiki/a.md", Minimum);
        Put(vault, "wiki/Mal.md", Minimum);
        Put(vault, "wiki/alto.MD", Minimum);
        Put(vault, "wiki/_sistema/oculta.md", Minimum);
        Put(vault, "wiki/diagrama.excalidraw", "{}");
        Put(vault, "raw/otra.md", Minimum);
        Put(vault, "index.md", Minimum);

        var pages = Pages(vault).Inspect();

        CollectionAssert.AreEqual(new[] { "wiki/a.md", "wiki/zona/fondo/nota.md" },
            pages.Pages.Select(page => page.Path).ToArray());
        CollectionAssert.AreEqual(new[]
        {
            ("wiki/Mal.md", "invalid_slug"),
            ("wiki/_sistema", "invalid_folder"),
            ("wiki/alto.MD", "invalid_extension"),
            ("wiki/diagrama.excalidraw", "invalid_extension")
        }, pages.Diagnostics.Select(error => (error.PagePath, error.Code)).ToArray());
        Assert.IsNull(pages.Find("A"));
        Assert.IsNull(pages.Find("oculta"));
    }

    [TestMethod]
    [DataRow("entity", "", PageType.Entity)]
    [DataRow("concept", "", PageType.Concept)]
    [DataRow("source", "source: manual\n", PageType.Source)]
    [DataRow("synthesis", "based_on: [base]\nsources: [manual]\n", PageType.Synthesis)]
    [DataRow("diagram", "engine: mermaid\n", PageType.Diagram)]
    public void Inspect_ClassifiesByFrontmatterAndPreservesCommonFields(string type, string fields, PageType expected)
    {
        var vault = MakeVault("personal", language: "en");
        using var diagrams = expected == PageType.Diagram ? new NodeMermaidValidator(MermaidTests.EngineDirectory()) : null;
        _sources.Add(("personal", "manual"));
        Put(vault, "wiki/base.md", Minimum);
        Put(vault, "wiki/entidades/otra/nota.md",
            Markdown($"type: {type}\ntitle: Ñandú\nsummary: Un resumen\nlang: es\ntags: [tema, clave-2]\n{fields}",
                diagrams is null ? "" : "De inicio a fin.\n\n```mermaid\nflowchart TD\nA --> B\n```\n"));

        var catalog = new VaultPages(vault, (name, key) => _sources.Contains((name, key)), otherVaults: null, diagrams).Inspect();
        var page = catalog.Find("nota");

        Assert.IsNotNull(page);
        Assert.AreEqual(expected, page.Frontmatter.Type);
        Assert.AreEqual("Ñandú", page.Frontmatter.Title);
        Assert.AreEqual("Un resumen", page.Frontmatter.Summary);
        Assert.AreEqual("es", page.Language);
        CollectionAssert.AreEqual(new[] { "tema", "clave-2" }, page.Frontmatter.Tags?.ToArray());
        Assert.AreEqual("en", catalog.Find("base")?.Language);
        Assert.AreEqual(expected == PageType.Source ? "manual" : null, page.Frontmatter.Source);
        Assert.AreEqual(expected == PageType.Diagram ? "mermaid" : null, page.Frontmatter.Engine);
        Assert.IsEmpty(catalog.Diagnostics);
    }

    [TestMethod]
    public void Inspect_DuplicateSlugsStayReadableButDoNotResolveOrAllowCreation()
    {
        var vault = MakeVault("personal");
        var other = MakeVault("equipo");
        Put(vault, "wiki/z/nota.md", Minimum);
        Put(vault, "wiki/a/nota.md", "Contenido externo sin frontmatter");
        Put(vault, "wiki/origen.md", Markdown("type: concept\ntitle: Origen\nbased_on: [nota]\n"));
        Put(other, "wiki/nota.md", Minimum);

        var pages = Pages(vault, other);
        var catalog = pages.Inspect();

        Assert.IsNull(catalog.Find("nota"));
        CollectionAssert.AreEqual(new[] { "wiki/a/nota.md", "wiki/z/nota.md" },
            catalog.Pages.Where(page => page.Slug == "nota").Select(page => page.Path).ToArray());
        CollectionAssert.AreEqual(new[] { "wiki/a/nota.md", "wiki/z/nota.md" },
            catalog.Diagnostics.Where(error => error.Code == "duplicate_slug").Select(error => error.PagePath).ToArray());
        Assert.AreEqual(true, catalog.Find("origen")?.IsUnsourced);
        AssertError(catalog.Diagnostics, "$.based_on[0]", "ambiguous_reference");
        AssertError(pages.PrepareCreate("wiki/otro", Minimum, PageAuthor.Owner).Diagnostics, "$.slug", "duplicate_slug");
        Assert.IsNotNull(Pages(other).Inspect().Find("nota"));
    }

    [TestMethod]
    public void PrepareCreate_DerivesSlugWithDiacriticsAndCutAtLastSeparator()
    {
        var pages = Pages(MakeVault("personal"));
        var spanish = pages.PrepareCreate("wiki/redes/fondo",
            Markdown("type: concept\ntitle: \"Gestión de cambios: ¿Por qué? AñO, pingüino y façade\"\n"), PageAuthor.Owner);
        var prefix = new string('a', 60);
        var cut = pages.PrepareCreate("wiki",
            Markdown($"type: concept\ntitle: {prefix} {new string('b', 25)} final\n"), PageAuthor.Owner);
        var hardCut = pages.PrepareCreate("wiki",
            Markdown($"type: concept\ntitle: {new string('a', 80)} resto\n"), PageAuthor.Owner);

        Assert.AreEqual("wiki/redes/fondo/gestion-de-cambios-por-que-ano-pinguino-y-facade.md", spanish.Write?.Path);
        Assert.AreEqual(prefix, cut.Write?.Slug);
        Assert.AreEqual(new string('a', 80), hardCut.Write?.Slug);
        AssertError(pages.PrepareCreate("wiki", Markdown("type: entity\ntitle: ★★★\n"), PageAuthor.Owner).Diagnostics,
            "$.slug", "invalid_slug");
    }

    [TestMethod]
    [DataRow("-inicio")]
    [DataRow("final-")]
    [DataRow("dos--guiones")]
    [DataRow("mayúsculas")]
    [DataRow("Nota")]
    [DataRow("nota.md")]
    [DataRow("nota\n")]
    [DataRow("")]
    public void PrepareCreate_RejectsInvalidExplicitSlugWithoutCorrectingIt(string slug)
    {
        var result = Pages(MakeVault("personal")).PrepareCreate("wiki", Minimum, PageAuthor.Owner, slug);

        Assert.IsNull(result.Write);
        AssertError(result.Diagnostics, "$.slug", "invalid_slug");
    }

    [TestMethod]
    public void PrepareWrite_RejectsPathsOutsideWikiAndInvalidNameLengths()
    {
        var pages = Pages(MakeVault("personal"));
        var overlong = new string('a', 81);
        AssertError(pages.PrepareCreate("wiki", Minimum, PageAuthor.Owner, overlong).Diagnostics,
            "$.slug", "invalid_slug");
        foreach (var folder in new[] { "raw", "wiki/../raw", "wiki/_privado", "wiki/" + overlong })
        {
            AssertError(pages.PrepareCreate(folder, Minimum, PageAuthor.Owner).Diagnostics, "$.path", "invalid_folder");
        }

        AssertError(pages.PrepareUpdate("wiki/fuente.MD", Minimum, PageAuthor.Owner).Diagnostics, "$.path", "invalid_path");
        AssertError(pages.PrepareUpdate("wiki/ausente.md", Minimum, PageAuthor.Owner).Diagnostics, "$.path", "missing_page");
    }

    [TestMethod]
    public void PrepareUpdate_RepairsExternalFrontmatterAndKeepsSlugAfterTitleOrFolderChange()
    {
        var vault = MakeVault("personal");
        Put(vault, "wiki/vieja/base.md", "# Sin frontmatter\r\n");
        var reference = Markdown("type: synthesis\ntitle: Síntesis\nbased_on: [base]\n");
        Put(vault, "wiki/resumen.md", reference);
        var pages = Pages(vault);
        var external = pages.Inspect();
        var page = external.Find("base");
        Assert.IsNotNull(page);
        Assert.AreEqual("# Sin frontmatter\r\n", page.Markdown);
        Assert.IsNull(page.Frontmatter.Type);
        Assert.AreEqual(false, external.Find("resumen")?.IsUnsourced);
        AssertError(external.Diagnostics, "$", "missing_frontmatter");
        Assert.IsNull(pages.PrepareUpdate(page.Path, page.Markdown, PageAuthor.Owner).Write);

        var update = pages.PrepareUpdate(page.Path, Markdown("type: concept\ntitle: Otro título\n"), PageAuthor.Owner).Write;
        Assert.IsNotNull(update);
        Assert.AreEqual("wiki/vieja/base.md", update.Path);
        Assert.AreEqual("base", update.Slug);
        Assert.AreEqual(page.Markdown, File.ReadAllText(LocalPath(vault, page.Path)));

        Put(vault, update.Path, Encoding.UTF8.GetString(update.Utf8.Span));
        Directory.CreateDirectory(LocalPath(vault, "wiki/nueva"));
        File.Move(LocalPath(vault, update.Path), LocalPath(vault, "wiki/nueva/base.md"));
        Assert.AreEqual("wiki/nueva/base.md", pages.Inspect().Find("base")?.Path);
        Assert.AreEqual(reference, File.ReadAllText(LocalPath(vault, "wiki/resumen.md")));
        Assert.IsNotNull(pages.PrepareUpdate("wiki/resumen.md", reference, PageAuthor.Agent).Write);
    }

    [TestMethod]
    [DataRow("\n---\ntype: entity\ntitle: Título\n---\n", "$", "missing_frontmatter")]
    [DataRow("---\ntype: entity\ntitle: Título\n", "$", "missing_frontmatter")]
    [DataRow("---\n[tipo, título]\n---\n", "$", "invalid_type")]
    [DataRow("---\ntype: [concept\n---\n", "type", "invalid_yaml")]
    [DataRow("---\ntype: entity\ntitle: Nota\n\"title\": Otra\n---\n", "title", "duplicate_field")]
    [DataRow("---\ntype: entity\ntitle: Nota\ntrue: 1\n---\n", "$", "invalid_key")]
    [DataRow("---\ntype: entity\ntitle: !!str Nota\n---\n", "title", "invalid_yaml_feature")]
    [DataRow("---\ntype: entity\ntitle: &a Nota\n---\n", "title", "invalid_yaml_feature")]
    [DataRow("---\ntype: entity\ntitle: \"\\uDC00\"\n---\n", "title", "invalid_yaml")]
    [DataRow("---\ntype: entity\ntitle: Nota\nextra: {a: *a}\n---\n", "extra", "invalid_yaml_feature")]
    [DataRow("---\ntype: entity\ntitle: Nota\nextra: {a: 1, a: 2}\n---\n", "extra", "invalid_yaml")]
    public void PrepareCreate_RejectsMalformedOrProhibitedYaml(string markdown, string field, string code)
    {
        var result = Pages(MakeVault("personal")).PrepareCreate("wiki", markdown, PageAuthor.Owner, "nota");

        Assert.IsNull(result.Write);
        Assert.Contains(error => error.Field == field && error.Code == code && error.PagePath == "wiki/nota.md",
            result.Diagnostics, string.Join("; ", result.Diagnostics));
    }

    [TestMethod]
    [Description("VAULT-012: una lista sin cerrar en el frontmatter da invalid_yaml en validación y escritura, sin lanzar excepción")]
    public void PrepareUpdate_ListaSinCerrarEnElFrontmatterDaInvalidYamlSinExcepcion()
    {
        var vault = MakeVault("personal");
        Put(vault, "wiki/nota.md", Minimum);
        var pages = Pages(vault);
        const string sinCerrar = "---\ntype: concept\ntitle: [sin cerrar\n---\ncuerpo\n";

        var result = pages.PrepareUpdate("wiki/nota.md", sinCerrar, PageAuthor.Owner);

        Assert.IsNull(result.Write);
        Assert.Contains(error => error.Field == "title" && error.Code == "invalid_yaml", result.Diagnostics,
            string.Join("; ", result.Diagnostics));
        Assert.IsNotNull(pages.PrepareUpdate("wiki/nota.md", Minimum + "cuerpo\n", PageAuthor.Owner).Write,
            "Control positivo: el mismo frontmatter cerrado se acepta.");
    }

    [TestMethod]
    public void PrepareCreate_AccumulatesFieldValueAndReferenceErrorsDeterministically()
    {
        var vault = MakeVault("personal");
        var markdown = Markdown("""
            type: concept
            author: Sara
            created: ayer
            updated: hoy
            status: review
            version: 1
            engine: mermaid
            source: manual
            summary: ""
            lang: ES
            tags: [Redes, bien, bien, false, []]
            sources: [ausente, "mal--formada", ausente]
            based_on: [inexistente]
            extra: [datos]
            """);

        var result = Pages(vault).PrepareCreate("wiki", markdown, PageAuthor.Agent, "nota");

        Assert.IsNull(result.Write);
        CollectionAssert.AreEqual(new[]
        {
            ("$.author", "unknown_field"), ("$.based_on[0]", "missing_reference"), ("$.created", "unknown_field"),
            ("$.engine", "unknown_field"), ("$.extra", "invalid_type"), ("$.lang", "unsupported_language"),
            ("$.references", "required_reference"), ("$.source", "unknown_field"),
            ("$.sources[0]", "missing_reference"), ("$.sources[1]", "invalid_reference"),
            ("$.sources[2]", "duplicate_item"), ("$.sources[2]", "missing_reference"), ("$.status", "unknown_field"),
            ("$.summary", "invalid_length"), ("$.tags[0]", "invalid_format"), ("$.tags[2]", "duplicate_item"),
            ("$.tags[3]", "invalid_type"), ("$.tags[4]", "invalid_type"), ("$.title", "required"),
            ("$.updated", "unknown_field"), ("$.version", "unknown_field")
        }, result.Diagnostics.Select(error => (error.FieldPath, error.Code)).ToArray());
        Assert.IsTrue(result.Diagnostics.All(error => error.PagePath == "wiki/nota.md" && error.Message.Length > 0));
    }

    [TestMethod]
    [DataRow("source", "", "$.source", "required")]
    [DataRow("source", "source: perdida\n", "$.source", "missing_reference")]
    [DataRow("diagram", "", "$.engine", "required")]
    [DataRow("diagram", "engine: plantuml\n", "$.engine", "invalid_enum")]
    [DataRow("Concept", "", "$.type", "invalid_enum")]
    [DataRow("note", "", "$.type", "invalid_enum")]
    [DataRow("concept", "tags: texto\n", "$.tags", "invalid_type")]
    [DataRow("concept", "based_on: [wiki/nota]\n", "$.based_on[0]", "invalid_reference")]
    public void PrepareCreate_EnforcesTypeSpecificRules(string type, string rest, string field, string code)
    {
        var result = Pages(MakeVault("personal")).PrepareCreate("wiki",
            Markdown($"type: {type}\ntitle: Nota\n{rest}"), PageAuthor.Owner);

        Assert.IsNull(result.Write);
        AssertError(result.Diagnostics, field, code);
    }

    [TestMethod]
    [DataRow("true")]
    [DataRow("0x12")]
    [DataRow("0o17")]
    [DataRow("1e+20")]
    [DataRow(".NaN")]
    [DataRow("null")]
    public void PrepareCreate_Yaml12DoesNotCoercePlainScalarsIntoText(string value)
    {
        var pages = Pages(MakeVault("personal"));
        var plain = pages.PrepareCreate("wiki", Markdown($"type: entity\ntitle: {value}\n"), PageAuthor.Owner, "nota");
        var quoted = pages.PrepareCreate("wiki", Markdown($"type: entity\ntitle: '{value}'\n"), PageAuthor.Owner, "nota");

        AssertError(plain.Diagnostics, "$.title", "invalid_type");
        Assert.AreEqual(Markdown($"type: entity\ntitle: \"{value}\"\n"), TextOf(quoted));
    }

    [TestMethod]
    public void PrepareCreate_AppliesExactTextAndTagLimits()
    {
        var pages = Pages(MakeVault("personal"));
        var title = string.Concat(Enumerable.Repeat("📖", 200));
        var tag = new string('t', 50);
        var valid = pages.PrepareCreate("wiki",
            Markdown($"type: concept\ntitle: {title}\nsummary: a\ntags: [{tag}]\n"), PageAuthor.Owner, "nota");
        var invalid = pages.PrepareCreate("wiki",
            Markdown($"type: concept\ntitle: {title}a\nsummary: \"dos\\nlineas\"\ntags: [{tag}t]\n"), PageAuthor.Owner, "nota");

        Assert.IsNotNull(valid.Write);
        AssertError(invalid.Diagnostics, "$.title", "invalid_length");
        AssertError(invalid.Diagnostics, "$.summary", "invalid_length");
        AssertError(invalid.Diagnostics, "$.tags[0]", "invalid_format");
    }

    [TestMethod]
    public void PrepareCreate_ValidatesEveryReferenceAndUsesSourceFieldForAgents()
    {
        var vault = MakeVault("personal");
        var other = MakeVault("equipo");
        Put(vault, "wiki/base.md", Minimum);
        Put(other, "wiki/doc/tema.md", Minimum);
        Put(vault, "raw/no-registrada.pdf", "No debe contar como una fuente registrada.");
        _sources.Add(("personal", "manual"));
        _sources.Add(("equipo", "guia"));
        var pages = Pages(vault, other);

        var synthesis = pages.PrepareCreate("wiki",
            Markdown("type: synthesis\ntitle: Síntesis\nsources: [manual, equipo:guia]\nbased_on: [personal:base, equipo:tema]\n"),
            PageAuthor.Agent);
        var source = pages.PrepareCreate("wiki", Markdown("type: source\ntitle: Resumen\nsource: equipo:guia\n"),
            PageAuthor.Agent);
        var absent = pages.PrepareCreate("wiki",
            Markdown("type: synthesis\ntitle: Síntesis\nsources: [manual, no-registrada]\nbased_on: [no-existe:base, sintesis]\n"),
            PageAuthor.Agent);

        Assert.IsNotNull(synthesis.Write);
        Assert.IsNotNull(source.Write);
        Assert.IsNull(absent.Write);
        AssertError(absent.Diagnostics, "$.sources[1]", "missing_reference");
        AssertError(absent.Diagnostics, "$.based_on[0]", "missing_reference");
        AssertError(absent.Diagnostics, "$.based_on[1]", "self_reference");
        Assert.DoesNotContain(error => error.Code == "required_reference", absent.Diagnostics);
    }

    [TestMethod]
    public void PrepareCreate_AllowsOwnerWithoutReferencesAndRejectsAgentWithoutValidOnes()
    {
        var pages = Pages(MakeVault("personal"));
        var plain = pages.PrepareCreate("wiki", Minimum, PageAuthor.Owner);
        var agent = pages.PrepareCreate("wiki", Markdown("type: concept\ntitle: Nota\nsources: []\nbased_on: []\n"), PageAuthor.Agent);
        var broken = pages.PrepareCreate("wiki", Markdown("type: concept\ntitle: Nota\nsources: [ausente]\n"), PageAuthor.Agent);

        Assert.IsNotNull(plain.Write);
        Assert.IsNull(agent.Write);
        AssertError(agent.Diagnostics, "$.references", "required_reference");
        Assert.IsNull(broken.Write);
        AssertError(broken.Diagnostics, "$.references", "required_reference");
        AssertError(broken.Diagnostics, "$.sources[0]", "missing_reference");
    }

    [TestMethod]
    public void Inspect_RecalculatesUnsourcedWhenLastReferenceDisappears()
    {
        var vault = MakeVault("personal");
        _sources.Add(("personal", "manual"));
        Put(vault, "wiki/nota.md", Markdown("type: concept\ntitle: Nota\nsources: [manual]\n"));
        var pages = Pages(vault);
        Assert.AreEqual(false, pages.Inspect().Find("nota")?.IsUnsourced);

        _sources.Remove(("personal", "manual"));
        var catalog = pages.Inspect();
        Assert.AreEqual(true, catalog.Find("nota")?.IsUnsourced);
        AssertError(catalog.Diagnostics, "$.sources[0]", "missing_reference");
    }

    [TestMethod]
    public void PrepareCreate_SerializesCanonicalUtf8LfWithoutChangingExtraOrValues()
    {
        var vault = MakeVault("personal");
        _sources.Add(("personal", "manual"));
        Put(vault, "wiki/base.md", Minimum);
        const string extra = " # Datos propios\n  author: \"José 📖\"\n  fecha: 2026-11-09\n" +
            "  datos: { lista: [true, 2], opcion: null }\n  texto: |+\n    Línea\n\n";
        var yaml = $"tags:\n- tema-2\n- 'true'\n'extra':{extra}sources:\n- manual\nbased_on: [personal:base]\n" +
            "lang: en\nsummary: '2026-11-09'\nsource: manual\ntitle: 'Título: con # signos'\ntype: source\n";
        const string body = "\n# Título\n---\nTexto 📖\n";
        var input = "\uFEFF" + Markdown(yaml, body).Replace("\n", "\r\n", StringComparison.Ordinal);
        var pages = Pages(vault);
        var write = pages.PrepareCreate("wiki", input, PageAuthor.Agent);
        var expected = "---\ntype: source\ntitle: \"Título: con # signos\"\nsummary: 2026-11-09\nlang: en\n" +
            $"source: manual\nsources: [manual]\nbased_on: [personal:base]\ntags: [tema-2, \"true\"]\nextra:{extra}---\n{body}";

        Assert.AreEqual(expected, TextOf(write));
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(expected), write.Write?.Utf8.ToArray());
        Assert.AreEqual(expected, TextOf(pages.PrepareCreate("wiki", expected, PageAuthor.Agent)));
    }

    [TestMethod]
    public void PrepareCreate_PreservesFlowExtraAndStringsOutsideYaml12ImplicitTypes()
    {
        var pages = Pages(MakeVault("personal"));
        var result = pages.PrepareCreate("wiki",
            Markdown("{extra: {a: [2026-11-09, 'x y'], true: {}, \"true\": false}, title: ON, type: entity}"), PageAuthor.Owner);

        Assert.AreEqual(Markdown("type: entity\ntitle: ON\nextra: {a: [2026-11-09, 'x y'], true: {}, \"true\": false}\n"), TextOf(result));
    }

    [TestMethod]
    public void Inspect_ReportsUnreadableUtf8AndExcludesItAsReference()
    {
        var vault = MakeVault("personal");
        Put(vault, "wiki/base.md", Minimum);
        File.WriteAllBytes(LocalPath(vault, "wiki/base.md"), [0xFF]);
        var markdown = Markdown("type: synthesis\ntitle: Síntesis\nbased_on: [base]\n");
        Put(vault, "wiki/nota.md", markdown);
        var pages = Pages(vault);

        var catalog = pages.Inspect();
        var writing = pages.PrepareUpdate("wiki/nota.md", markdown, PageAuthor.Agent);

        Assert.IsNull(catalog.Find("base"));
        Assert.Contains(error => error.PagePath == "wiki/base.md" && error.Code == "invalid_encoding", catalog.Diagnostics);
        Assert.AreEqual(true, catalog.Find("nota")?.IsUnsourced);
        AssertError(writing.Diagnostics, "$.based_on[0]", "reference_read_error");
        Assert.IsNull(writing.Write);
    }

    [TestMethod]
    public void Inspect_ExcessiveExtraNestingDoesNotPreventReadingOtherPages()
    {
        var vault = MakeVault("personal");
        Put(vault, "wiki/sana.md", Minimum);
        var nested = new string('[', 300) + "uno" + new string(']', 300);
        Put(vault, "wiki/profunda.md", Markdown($"type: concept\ntitle: Profunda\nextra: {{dato: {nested}}}\n"));

        var catalog = Pages(vault).Inspect();

        Assert.IsNotNull(catalog.Find("sana"));
        Assert.IsNotNull(catalog.Find("profunda"));
        Assert.Contains(error => error.PagePath == "wiki/profunda.md" && error.Field == "extra" && error.Code == "invalid_yaml",
            catalog.Diagnostics);
    }

    private DiscoveredVault MakeVault(string name, string language = "es")
    {
        var folder = _root.CreateSubdirectory(name);
        return new DiscoveredVault(name, _root.FullName, folder.FullName, new VaultConfig(1, language, null, null, null));
    }

    private VaultPages Pages(DiscoveredVault vault, params DiscoveredVault[] others) =>
        new(vault, (name, key) => _sources.Contains((name, key)), others);

    private static string LocalPath(DiscoveredVault vault, string relativePath) =>
        Path.Combine(vault.FolderPath, relativePath.Replace('/', Path.DirectorySeparatorChar));

    private static void Put(DiscoveredVault vault, string relativePath, string markdown)
    {
        var path = LocalPath(vault, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, markdown);
    }

    private static string Markdown(string yaml, string body = "") =>
        "---\n" + yaml.TrimEnd('\n') + "\n---\n" + body;

    private static string TextOf(PageWriteResult result)
    {
        var write = result.Write;
        Assert.IsNotNull(write, string.Join("; ", result.Diagnostics));
        return Encoding.UTF8.GetString(write.Utf8.Span);
    }

    private static void AssertError(IReadOnlyList<PageDiagnostic> diagnostics, string field, string code) =>
        Assert.Contains(error => error.FieldPath == field && error.Code == code, diagnostics);
}
