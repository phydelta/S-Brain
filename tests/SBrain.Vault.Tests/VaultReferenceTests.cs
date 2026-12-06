using SBrain.Vault;

namespace SBrain.Vault.Tests;

[TestClass]
public sealed class VaultReferenceTests
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("sbrain-references-");

    [TestCleanup]
    public void Cleanup() => _root.Delete(recursive: true);

    [TestMethod]
    public void InspectReferenceGraph_ResolvesExactSlugsAndFirstMarkdownHeading()
    {
        var local = Vault("personal");
        Put(local, "wiki/redes/vlan.md", Page("""
            ```markdown
            ## Exacta
            ```

            ### Exacta ###
            ## Exacta
            Título setext
            -------------
            """));
        Put(local, "wiki/nota.md", Page("""
            | Enlace |
            |--------|
            | [[personal:vlan#Exacta\|texto visible]] |
            | [[vlan#Título setext]] |
            | [[vlan#exacta]] |
            | [[un-titulo]] |
            """));

        var graph = Pages(local).InspectReferenceGraph();
        var links = graph.References.ToArray();

        CollectionAssert.AreEqual(new[] { ReferenceState.Resolved, ReferenceState.Resolved, ReferenceState.MissingSection,
            ReferenceState.MissingTarget }, links.Select(link => link.State).ToArray());
        Assert.AreEqual("texto visible", links[0].Label);
        Assert.AreEqual("wiki/redes/vlan.md", links[0].TargetPath);
        Assert.AreEqual(9, links[0].Heading!.Line);
        Assert.AreEqual(11, links[1].Heading!.Line);
        Assert.AreEqual("wiki/redes/vlan.md", links[2].TargetPath);
        Assert.AreEqual(new ReferencePosition(7, 3), links[0].Position);
    }

    [TestMethod]
    public void InspectReferenceGraph_IgnoresMarkdownCodeAndLinksButReadsCitationsAndEmbeds()
    {
        var local = Vault("personal");
        var neighbor = Vault("vecino");
        Put(neighbor, "raw/assets/mapas/plano.svg", "<svg/>");
        Put(local, "wiki/nota.md", Page("""
            > ```mermaid
            > [[NO]] [@falsa]
            > ```

                ![[pagina]] [@falsa]

            `` literal ` [[NO]] [@falsa] `` [@manual](https://example.invalid)
            \[[NO]] [@cuenta_social] [@manual; otro] [@manual,]
            A [@manual, p. 12; @vecino:guia, cap. 2] ![[vecino:mapas/plano.svg|Plano]]

            [@manual][ref] [@falsa][] [@falsa]

            [ref]: https://example.invalid
            [@falsa]: https://example.invalid
            """).ReplaceLineEndings("\r\n"));

        var graph = Pages(local, [neighbor], [("personal", "manual"), ("vecino", "guia")]).InspectReferenceGraph();

        CollectionAssert.AreEqual(new[] { "manual", "guia", "mapas/plano.svg" },
            graph.References.Select(reference => reference.Target).ToArray(),
            string.Join("; ", graph.References.Select(reference => $"{reference.Position}: {reference.Target}")));
        Assert.IsEmpty(graph.BrokenReferences);
        Assert.AreEqual(" p. 12", graph.References[0].Locator);
        Assert.AreEqual(new ReferencePosition(13, 4), graph.References[0].Position);
        Assert.AreEqual(new ReferencePosition(13, 20), graph.References[1].Position);
        Assert.AreEqual("raw/assets/mapas/plano.svg", graph.References[2].TargetPath);
        Assert.AreEqual("Plano", graph.References[2].Label);
    }

    [TestMethod]
    public void PrepareCreate_CollectsSyntaxDestinationAndFrontmatterErrors()
    {
        var local = Vault("personal");
        var neighbor = Vault("vecino");
        Put(neighbor, "wiki/a/repetido.md", Page());
        Put(neighbor, "wiki/b/repetido.md", Page());
        Put(local, "raw/assets/Plano.svg", "<svg/>");
        var pages = Pages(local, [neighbor], [("ausente", "manual")]);
        var markdown = Page("""
            [[VLAN]] ![[pagina]] [[pagina#^id]] ![[../plano.svg]] ![[plano.svg]]
            [[vecino:repetido]] [@ausente:manual] [[futura]] [[sin-cierre [[otra]]
            """, "based_on: [base]\n");

        var result = pages.PrepareCreate("wiki", markdown, PageAuthor.Owner);

        Assert.IsNull(result.Write);
        CollectionAssert.AreEquivalent(new[]
        {
            "missing_reference", "link-syntax-invalid", "link-syntax-invalid", "link-syntax-invalid",
            "link-syntax-invalid", "broken-image", "ambiguous-reference", "broken-citation",
            "broken-link", "link-syntax-invalid", "broken-link"
        }, result.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray());
        Assert.HasCount(result.Diagnostics.Count, result.Diagnostics.Select(diagnostic => diagnostic.FieldPath).Distinct());
    }

    [TestMethod]
    public void PrepareWrite_AllowsBrokenWikilinksAndUsesProposedHeadings()
    {
        var local = Vault("personal");
        var pages = Pages(local);
        Put(local, "wiki/nota.md", Page("## Antigua"));
        var markdown = Page("[[nota#Nueva]] [[nota#Antigua]] [[vecino:pendiente]]\n\n## Nueva");

        var update = pages.PrepareUpdate("wiki/nota.md", markdown, PageAuthor.Owner);
        var create = pages.PrepareCreate("wiki", Page("[[nueva#Sección]]\n\n## Sección"), PageAuthor.Owner, "nueva");

        Assert.IsNotNull(update.Write);
        Assert.IsNotNull(create.Write);
        CollectionAssert.AreEquivalent(new[] { "broken-link", "broken-section" },
            update.Diagnostics.Select(diagnostic => diagnostic.Code).ToArray());
        Assert.IsEmpty(create.Diagnostics);
    }

    [TestMethod]
    public void InspectReferenceGraph_RecomputesBacklinksAmbiguitiesAndOrphansAcrossVaults()
    {
        var local = Vault("personal");
        var neighbor = Vault("vecino");
        Put(local, "wiki/vlan.md", Page("[[vlan]]"));
        Put(local, "wiki/sola.md", Page("[[sola]]"));
        Put(local, "index.md", "[[sola]]");
        Put(neighbor, "wiki/a.md", Page("[[personal:vlan#Inexistente]]", "based_on: [personal:vlan]\n"));
        var pages = Pages(local, [neighbor]);

        var before = pages.InspectReferenceGraph();
        Put(local, "wiki/otra/vlan.md", Page());
        var after = pages.InspectReferenceGraph();

        var target = before.Pages.Single(page => page.Slug == "vlan");
        CollectionAssert.AreEqual(new[] { "personal/vlan", "vecino/a" },
            before.Backlinks(target).Select(page => $"{page.Vault}/{page.Slug}").ToArray());
        Assert.DoesNotContain(target, before.Orphans);
        Assert.Contains(page => page.Slug == "sola", after.Orphans);
        Assert.IsEmpty(after.Backlinks(target));
        Assert.HasCount(3, after.BrokenReferences.Where(reference => reference.State == ReferenceState.Ambiguous));
        Assert.Contains(reference => reference.Kind == ReferenceKind.BasedOn &&
            reference.Position == new ReferencePosition(4, 12, "$.based_on[0]"), after.BrokenReferences);
        Assert.HasCount(2, after.Pages.Where(page => page.Slug == "vlan"));
    }

    [TestMethod]
    public void InspectReferenceGraph_DistinguishesCitingFromValidSameVaultSummary()
    {
        var local = Vault("personal");
        var neighbor = Vault("vecino");
        Put(local, "wiki/nota.md", Page("[@manual; @vecino:guia]", "sources: [manual]\n"));
        Put(local, "wiki/resumen.md", "---\ntype: source\ntitle: Resumen\nsource: personal:manual\n---\n");
        Put(neighbor, "wiki/prestado.md", "---\ntype: source\ntitle: Prestado\nsource: personal:manual\n---\n");
        Put(neighbor, "wiki/defectuoso.md", "---\ntype: source\nsource: guia\n---\n");
        var pages = Pages(local, [neighbor], [("personal", "manual"), ("vecino", "guia")]);

        var evidence = pages.InspectReferenceGraph().SourceEvidence.ToDictionary(item => item.PageSlug);

        var manual = new SourceReference("personal", "manual");
        var guia = new SourceReference("vecino", "guia");
        CollectionAssert.AreEquivalent(new[] { manual, guia }, evidence["nota"].CitedSources.ToArray());
        Assert.IsNull(evidence["nota"].SummaryOf);
        Assert.AreEqual(manual, evidence["resumen"].SummaryOf);
        Assert.Contains(manual, evidence["prestado"].CitedSources);
        Assert.IsNull(evidence["prestado"].SummaryOf);
        Assert.IsNull(evidence["defectuoso"].SummaryOf);
        Assert.IsNull(pages.PrepareCreate("wiki", Page("[@manual]"), PageAuthor.Agent).Write);
    }

    // ---- #42: lo que la web de lectura toma del núcleo ----

    private ReferenceGraph ReferencesForReading()
    {
        var local = Vault("personal");
        var neighbor = Vault("vecino");
        Put(local, "wiki/destino.md", Page("## Real\n\nTexto.", "based_on: [base]\n"));
        Put(local, "wiki/base.md", Page("Base."));
        Put(local, "wiki/origen.md", Page(
            "[[destino]] y [[destino#Real]] y [[destino#Falta]] y [[inexistente]] y [@manual] y ![[img.png]]", "based_on: [destino]\n"));
        Put(local, "wiki/autoref.md", Page("[[autoref]] y [[destino]]"));
        Put(local, "raw/assets/img.png", "x");
        Put(neighbor, "wiki/b.md", Page("[[personal:destino]] [[personal:ambigua]]"));
        Put(local, "wiki/x/ambigua.md", Page());
        Put(local, "wiki/y/ambigua.md", Page());
        return Pages(local, [neighbor], [("personal", "manual")]).InspectReferenceGraph();
    }

    [TestMethod]
    public void IncomingReferences_DevuelveLasReferenciasDeLasQueSalenLosBacklinksSoloEnlacesYBasedOnResueltosOConSeccionRota()
    {
        var graph = ReferencesForReading();
        var destino = graph.Pages.Single(page => page.Slug == "destino");

        var entrantes = graph.IncomingReferences(destino).ToArray();

        // origen: wikilink, wikilink con sección, sección rota y based_on; autoref y vecino: un wikilink cada uno.
        CollectionAssert.AreEquivalent(new[]
        {
            ("origen", ReferenceKind.Wikilink, ReferenceState.Resolved), ("origen", ReferenceKind.Wikilink, ReferenceState.Resolved),
            ("origen", ReferenceKind.Wikilink, ReferenceState.MissingSection), ("origen", ReferenceKind.BasedOn, ReferenceState.Resolved),
            ("autoref", ReferenceKind.Wikilink, ReferenceState.Resolved), ("b", ReferenceKind.Wikilink, ReferenceState.Resolved)
        }, entrantes.Select(reference => (reference.From.Slug, reference.Kind, reference.State)).ToArray());
        Assert.IsTrue(entrantes.All(reference => reference.TargetVault == "personal" && reference.Target == "destino"));
        // Ni citas, ni embeds, ni destinos que faltan o son ambiguos cuentan como entrantes de nada.
        var todas = graph.Pages.SelectMany(page => graph.IncomingReferences(page)).ToArray();
        Assert.IsTrue(todas.All(reference => reference.Kind is ReferenceKind.Wikilink or ReferenceKind.BasedOn));
        Assert.IsTrue(todas.All(reference => reference.State is ReferenceState.Resolved or ReferenceState.MissingSection));
        // Control positivo: el grafo sí contiene citas, embeds y referencias rotas que se han dejado fuera.
        Assert.Contains(reference => reference.Kind == ReferenceKind.Citation, graph.References);
        Assert.Contains(reference => reference.Kind == ReferenceKind.Embed, graph.References);
        Assert.Contains(reference => reference.State == ReferenceState.MissingTarget, graph.References);
        Assert.Contains(reference => reference.State == ReferenceState.Ambiguous, graph.References);
    }

    [TestMethod]
    public void IncomingReferences_UnaPaginaSinEntrantesNoDevuelveNadaYUnaDesconocidaTampoco()
    {
        var graph = ReferencesForReading();
        Assert.IsEmpty(graph.IncomingReferences(graph.Pages.Single(page => page.Slug == "origen")));
        Assert.IsEmpty(graph.IncomingReferences(new ReferencePage("personal", "wiki/no-existe.md", "no-existe")));
        Assert.IsEmpty(graph.IncomingReferences(new ReferencePage("otro", "wiki/destino.md", "destino")));
    }

    [TestMethod]
    public void Backlinks_NoCambiaConIncomingReferences_SonLosOrigenesDistintosEnElMismoOrden()
    {
        var graph = ReferencesForReading();
        var comprobadas = 0;
        foreach (var page in graph.Pages)
        {
            // Oráculo independiente: el criterio original de Backlinks, calculado directamente desde las referencias.
            var esperados = graph.References
                .Where(reference => reference.Kind is ReferenceKind.Wikilink or ReferenceKind.BasedOn &&
                    reference.State is ReferenceState.Resolved or ReferenceState.MissingSection &&
                    reference.TargetVault == page.Vault && reference.TargetPath == page.Path)
                .Select(reference => reference.From).Distinct().ToArray();
            CollectionAssert.AreEqual(esperados, graph.Backlinks(page).ToArray(), $"{page.Vault}:{page.Slug}");
            CollectionAssert.AreEqual(esperados, graph.IncomingReferences(page).Select(reference => reference.From).Distinct().ToArray());
            comprobadas += esperados.Length;
        }
        Assert.IsGreaterThanOrEqualTo(4, comprobadas);
        // Los huérfanos se calculan igual que antes: quien solo se enlaza a sí mismo lo es.
        Assert.Contains(page => page.Slug == "autoref", graph.Orphans);
        Assert.DoesNotContain(graph.Pages.Single(page => page.Slug == "destino"), graph.Orphans);
    }

    [TestMethod]
    public void BodyStartLine_EsLaLineaDelMarkdownCompletoDondeEmpiezaElCuerpoYLaDeLosBloquesMermaid()
    {
        var local = Vault("personal");
        // Frontmatter de seis líneas: el cuerpo empieza en la 7.
        Put(local, "wiki/con-diagrama.md",
            "---\ntype: concept\ntitle: T\nsummary: S\ntags: [a]\n---\nPrimera línea.\n\n```mermaid\nflowchart TD\n A-->B\n```\n");
        Put(local, "wiki/crlf.md",
            "---\r\ntype: concept\r\ntitle: T\r\n---\r\nTexto.\r\n\r\n```mermaid\r\nflowchart TD\r\n A-->B\r\n```\r\n");
        var catalog = Pages(local).Inspect();

        foreach (var (slug, esperada, fence) in new[] { ("con-diagrama", 7, 9), ("crlf", 5, 7) })
        {
            var page = catalog.Find(slug)!;
            Assert.AreEqual(esperada, page.BodyStartLine, slug);
            var lines = page.Markdown.ReplaceLineEndings("\n").Split('\n');
            Assert.AreEqual(page.Body.ReplaceLineEndings("\n").Split('\n')[0], lines[page.BodyStartLine - 1], $"{slug}: la primera línea del cuerpo");
            var block = Assert.ContainsSingle(page.MermaidBlocks);
            Assert.AreEqual(fence, block.Line, slug);
            Assert.AreEqual("```mermaid", lines[block.Line - 1], $"{slug}: el bloque Mermaid empieza en su fence");
        }
    }

    private DiscoveredVault Vault(string name) =>
        new(name, _root.FullName, _root.CreateSubdirectory(name).FullName, new VaultConfig(1, "es", null, null, null));

    private static VaultPages Pages(DiscoveredVault vault, DiscoveredVault[]? neighbors = null,
        (string Vault, string Key)[]? sources = null) =>
        new(vault, (name, key) => sources?.Contains((name, key)) == true, neighbors);

    private static void Put(DiscoveredVault vault, string path, string content)
    {
        var target = Path.Combine(vault.FolderPath, path.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, content);
    }

    private static string Page(string body = "", string fields = "") =>
        $"---\ntype: concept\ntitle: Un título\n{fields}---\n{body}\n";
}
