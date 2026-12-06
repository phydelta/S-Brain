using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #45: el vault de ejemplo «Huerto urbano» (deploy/docker-demo/vault) se carga como lo hace el contenedor
/// de demo y se comprueban sus páginas, enlaces, citas y diagramas para que no se degrade.
/// </summary>
[TestClass]
public sealed class DemoVaultTests
{
    private static DerivedFixture s_fixture = null!;
    private static DiscoveredVault s_vault = null!;
    private static NodeMermaidValidator s_validator = null!;

    [ClassInitialize]
    public static void Prepare(TestContext _)
    {
        s_fixture = new DerivedFixture();
        CopyDirectory(DemoDirectory(), s_fixture.Repo);
        // docker/docker-entrypoint.sh renombra las reglas LFS antes del git add.
        File.Move(Path.Combine(s_fixture.Repo, "gitattributes.demo"), Path.Combine(s_fixture.Repo, ".gitattributes"));
        // El contenedor ejecuta «git lfs install --local» (filtro completo); SourceRepository exige esa configuración.
        // DerivedFixture la dejó con --skip-smudge, que SourceRepository no acepta; el entorno ya evita descargar objetos.
        s_fixture.Git("lfs", "install", "--local", "--skip-repo", "--force");
        s_fixture.Commit();
        s_vault =new VaultDiscoverer().DiscoverRepository(s_fixture.Repo).Vaults.Single();
        s_validator = new NodeMermaidValidator(MermaidTests.EngineDirectory());
    }

    [ClassCleanup]
    public static void Clean()
    {
        s_validator.Dispose();
        s_fixture.Dispose();
    }

    [TestMethod]
    [Description("Issue #45: descubrimiento y estructura del vault de ejemplo sin diagnósticos")]
    public void Descubrimiento_EncuentraUnVaultDemoSinDiagnosticosYConExcepcionDeLint()
    {
        var discovery = new VaultDiscoverer().DiscoverRepository(s_fixture.Repo);
        Assert.IsEmpty(discovery.Diagnostics);
        Assert.AreEqual("demo", Assert.ContainsSingle(discovery.Vaults).Name);
        var structure = new VaultStructureInspector().InspectRepository(s_fixture.Repo);
        Assert.IsEmpty(structure.Diagnostics, string.Join("; ", structure.Diagnostics));
        var exception = Assert.ContainsSingle(s_vault.Config.Lint!.Exceptions);
        Assert.AreEqual("broken-link", exception.Rule);
        Assert.AreEqual("wiki/plagas/control-biologico.md", exception.Path);
    }

    [TestMethod]
    [Description("Issue #45 y BIN-001/BIN-002: solo el PDF viaja por LFS; Markdown y CSV quedan fuera")]
    public void Fuentes_SonTresYSoloElPdfUsaLfs()
    {
        var catalog = new SourceRepository(s_fixture.Repo).ReadCatalog(s_vault);
        Assert.IsEmpty(catalog.Diagnostics, string.Join("; ", catalog.Diagnostics.Select(item => item.Message)));
        CollectionAssert.AreEquivalent(new[] { "cosechas-de-ejemplo", "diario-del-bancal", "ficha-siembra-tomate" },
            catalog.Sources.Select(source => source.CiteKey).ToArray());
        var lfs = Assert.ContainsSingle(catalog.Sources.Where(source => source.UsesLfs));
        Assert.AreEqual("ficha-siembra-tomate", lfs.CiteKey);
        Assert.AreEqual("pdf", lfs.Extension.TrimStart('.').ToLowerInvariant());
        Assert.AreEqual("raw/documentos/ficha-siembra-tomate.pdf", lfs.Path);
        Assert.AreEqual("diario-del-bancal", catalog.Find("diario-del-bancal")!.CiteKey);
        Assert.IsFalse(catalog.Find("cosechas-de-ejemplo")!.UsesLfs);

        var listed = s_fixture.Git("lfs", "ls-files", "--name-only").Split('\n', StringSplitOptions.RemoveEmptyEntries |
            StringSplitOptions.TrimEntries);
        CollectionAssert.AreEqual(new[] { "demo/raw/documentos/ficha-siembra-tomate.pdf" }, listed);
    }

    [TestMethod]
    [Description("Issue #45: 19 páginas por tipo y único diagnóstico esperado (broken-link; la excepción LINT-017 es de v1)")]
    public void Paginas_SonDiecinueveConLaDistribucionEsperada()
    {
        var catalog = Pages().Inspect();
        Assert.HasCount(19, catalog.Pages);
        var byType = catalog.Pages.GroupBy(page => page.Frontmatter.Type).ToDictionary(group => group.Key!.Value, group => group.Count());
        CollectionAssert.AreEquivalent(new Dictionary<PageType, int>
        {
            [PageType.Entity] = 4, [PageType.Concept] = 6, [PageType.Source] = 2, [PageType.Synthesis] = 1, [PageType.Diagram] = 6
        }, byType);
        var diagnostic = Assert.ContainsSingle(catalog.Diagnostics);
        Assert.AreEqual("broken-link", diagnostic.Code);
        Assert.AreEqual("wiki/plagas/control-biologico.md", diagnostic.PagePath);
    }

    [TestMethod]
    [Description("Issue #45 y DIAG-0NN: seis diagramas válidos de tipos distintos con título accesible propio")]
    public void Diagramas_SonSeisValidosDeTiposDistintosYConTituloAccesiblePropio()
    {
        var pages = Pages().Inspect().Pages.Where(page => page.Frontmatter.Type == PageType.Diagram).ToArray();
        Assert.HasCount(6, pages);
        var blocks = pages.SelectMany(page => page.MermaidBlocks.Select(block => (page, block))).ToArray();
        Assert.IsGreaterThanOrEqualTo(6, blocks.Length);
        foreach (var (page, block) in blocks)
        {
            Assert.AreEqual(MermaidValidationStatus.Valid, block.Validation.Status, $"{page.Path}: {block.Validation.Message}");
            Assert.Contains("accTitle", block.Source, page.Path);
            // El título accesible es el declarado por el propio bloque (puede coincidir con el de la página, como en el
            // diagrama ER); si faltara accTitle, Contains falla antes y el motor usaría el de reserva.
            var declared = block.Source.Split('\n').Select(line => line.Trim())
                .Single(line => line.StartsWith("accTitle:", StringComparison.Ordinal))["accTitle:".Length..].Trim();
            Assert.AreEqual(declared, block.AccessibleTitle, page.Path);
            Assert.IsFalse(string.IsNullOrWhiteSpace(block.AccessibleTitle), page.Path);
        }
        Assert.HasCount(blocks.Length, blocks.Select(item => item.block.AccessibleTitle).Distinct(StringComparer.Ordinal));
        var types = blocks.Select(item => item.block.Validation.DiagramType!).ToHashSet(StringComparer.Ordinal);
        foreach (var expected in new[] { "flowchart", "sequence", "class", "state", "er", "gantt" })
        {
            Assert.IsTrue(types.Any(type => type.StartsWith(expected, StringComparison.Ordinal)),
                $"Falta el tipo {expected}; presentes: {string.Join(", ", types.Order())}");
        }
    }

    [TestMethod]
    [Description("Issue #45: citas, huérfanas, retroenlaces y wikilinks del grafo de referencias")]
    public void Referencias_CitasHuerfanasBacklinksYEnlacesRotos()
    {
        var graph = Pages().InspectReferenceGraph();
        Assert.IsEmpty(graph.Diagnostics.Select(item => item.Diagnostic).Where(item => item.Code != "broken-link"));

        var citations = graph.References.Where(reference => reference.Kind == ReferenceKind.Citation)
            .GroupBy(reference => reference.Target).ToDictionary(group => group.Key, group => group.Count());
        CollectionAssert.AreEquivalent(new Dictionary<string, int>
        {
            ["diario-del-bancal"] = 8, ["ficha-siembra-tomate"] = 6, ["cosechas-de-ejemplo"] = 3
        }, citations);
        Assert.IsTrue(graph.References.Where(reference => reference.Kind == ReferenceKind.Citation)
            .All(reference => reference.State == ReferenceState.Resolved));

        var orphan = Assert.ContainsSingle(graph.Orphans);
        Assert.AreEqual("nota-suelta", orphan.Slug);
        var hub = graph.Pages.Single(page => page.Slug == "huerto-urbano");
        Assert.IsGreaterThanOrEqualTo(10, graph.Backlinks(hub).Count());
        Assert.IsTrue(graph.Pages.Where(page => page.Slug != "nota-suelta").All(page => graph.Backlinks(page).Any(from => from != page)));

        var broken = Assert.ContainsSingle(graph.BrokenReferences);
        Assert.AreEqual(ReferenceKind.Wikilink, broken.Kind);
        Assert.AreEqual("mildiu", broken.Target);
        Assert.AreEqual(ReferenceState.MissingTarget, broken.State);
        Assert.AreEqual("wiki/plagas/control-biologico.md", broken.From.Path);

        var wikilinks = graph.References.Where(reference => reference.Kind == ReferenceKind.Wikilink).ToArray();
        Assert.IsGreaterThanOrEqualTo(60, wikilinks.Length);
        Assert.IsTrue(wikilinks.Any(reference => reference.Section is not null), "Falta un wikilink a encabezado.");
        Assert.IsTrue(wikilinks.Any(reference => reference.Label is not null), "Falta un wikilink con alias.");
        Assert.IsTrue(graph.References.Any(reference => reference.Kind == ReferenceKind.Embed), "Falta un embed.");
    }

    [TestMethod]
    [Description("Issue #45: el lint determinista solo informa las reglas esperadas y ninguna de severidad error")]
    public void Lint_SoloProduceLosHallazgosEsperadosSinErrores()
    {
        var lint = new DeterministicLint([new("demo", s_fixture.Repo)], Path.Combine(Path.GetDirectoryName(s_fixture.Repo)!, "estado-lint"),
            s_validator);
        var result = lint.Run();
        Assert.IsNull(result.Error, result.Error);
        Assert.IsNotNull(result.Snapshot);
        var findings = result.Snapshot.Findings;
        var summary = string.Join("; ", findings.Select(item => $"{item.Rule}/{item.Severity}@{item.Path}"));
        Assert.IsFalse(findings.Any(item => item.Severity == "error"), summary);
        CollectionAssert.AreEquivalent(new[] { "source-pending", "orphan-page", "page-without-source", "broken-link" },
            findings.Select(item => item.Rule).Distinct().ToArray(), summary);

        // Control positivo: una página con un diagrama inválido añadido sí produce mermaid-invalid.
        s_fixture.Write("demo/wiki/notas/control-positivo.md", DerivedFixture.Note("Control positivo",
            "```mermaid\nflowchart TD\nA -->\n```", "engine: mermaid\n", "diagram"));
        try
        {
            s_fixture.Commit();
            var broken = lint.Run().Snapshot!.Findings;
            Assert.IsTrue(broken.Any(item => item.Rule == "mermaid-invalid"), "El lint no detecta un diagrama inválido.");
        }
        finally
        {
            File.Delete(s_fixture.Prepare("demo/wiki/notas/control-positivo.md"));
            s_fixture.Commit();
        }
    }

    private static VaultPages Pages()
    {
        var catalog = new SourceRepository(s_fixture.Repo).ReadCatalog(s_vault);
        return new VaultPages(s_vault, (vault, key) => vault == s_vault.Name && catalog.Find(key) is not null, null, s_validator);
    }

    private static string DemoDirectory()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (File.Exists(Path.Combine(current.FullName, "SBrain.sln")))
            {
                return Path.Combine(current.FullName, "deploy", "docker-demo", "vault");
            }
        }

        throw new DirectoryNotFoundException("No se encuentra la raíz del repositorio (SBrain.sln).");
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)), overwrite: true);
        }
    }
}
