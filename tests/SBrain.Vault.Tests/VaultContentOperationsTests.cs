using System.Text;

namespace SBrain.Vault.Tests;

// Renombrar, borrar y retirar (#23) sobre el núcleo de sincronización real.
public sealed partial class VaultSynchronizationTests
{
    private static VaultOperationRequest Rename(string basis, string slug, string? newSlug, string? newFolder = null,
        string vault = "personal") => new(VaultWritePolicies.RenamePage, vault, basis, "agente")
        { Slug = slug, NewSlug = newSlug, NewFolder = newFolder };

    private static VaultOperationRequest Delete(string basis, string slug) =>
        new(VaultWritePolicies.DeletePage, "personal", basis, "agente") { Slug = slug };

    private static VaultOperationRequest Retire(string basis, string path) =>
        new(VaultWritePolicies.RetireSource, "personal", basis, "agente") { Path = path };

    private static VaultSyncValidator Candidate(Fixture repo) => (operation, tree, paths) =>
        VaultCandidateValidation.Validate(repo.Clone, operation, tree, paths, new VaultDiscoverer().DiscoverRepository(repo.Clone)
            .Vaults.Select(vault => new VaultRevision(vault, repo.Sync.Revision)));

    [TestMethod]
    [Description("LNK-018: reescribe todas las formas aprobadas y conserva prefijo, sección, texto y el resto byte a byte")]
    public async Task Renombrar_ReescribeTodasLasFormasDeLosDosVaultsEnUnSoloCommit()
    {
        using var repo = new Fixture();
        await repo.Sync.CreateVaultAsync("trabajo", "es");
        await repo.Write("personal/wiki/viejo.md", "---\ntype: concept\ntitle: Título viejo\n---\n\n## Parte\n\nVéase [[viejo#Parte]].\n");
        const string Cuerpo = """

            # Enlaces a viejo  

            [[{0}]], [[{0}|texto viejo]], [[{0}#Parte]] y [[{0}#Parte|viejo]]; dos: [[{0}]][[{0}]].
            Con ñ y 🙂 delante: [[{1}]], [[{1}#No existe|x]].

            | a | b |
            |---|---|
            | [[{0}\|celda]] | viejo |

            > - cita con [[{1}|v]]

            No cambian: `[[viejo]]`, [@viejo], ![[viejo.png]], [[viejo-dos]], [[otro:viejo]], viejo.

            ```text
            [[viejo]] [[personal:viejo]]
            ```

            	[[viejo]]
            """;
        string Pagina(string basado, string propio, string conPrefijo, string titulo) =>
            $"---\ntype: concept\ntitle: {titulo}\nbased_on: [{basado}]\n---\n" +
            string.Format(System.Globalization.CultureInfo.InvariantCulture, Cuerpo.ReplaceLineEndings("\n"), propio, conPrefijo);
        await repo.Write("personal/wiki/propia.md", Pagina("viejo, personal:viejo, viejo-dos", "viejo", "personal:viejo", "Propia"));
        await repo.Sync.WriteAsync(new VaultSyncWrite(repo.Sync.Revision, new(VaultSyncOperation.WritePage, "trabajo", Page: "vecina"),
            [new("trabajo/wiki/vecina.md", Encoding.UTF8.GetBytes(Pagina("personal:viejo, viejo", "personal:viejo", "personal:viejo", "Vecina")))]), Valid);
        await repo.Write("personal/wiki/ajena.md", Page("Ajena"));
        var before = repo.Sync.Revision;

        var result = await repo.Sync.ExecuteAsync(Rename(before, "viejo", "nuevo", "wiki/tema"), Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, result.Outcome, string.Join("; ", result.Errors ?? []));
        Assert.AreEqual(before, Git(repo.Clone, "rev-parse", result.Revision + "^").Trim(), "Un solo commit por repositorio.");
        Assert.AreEqual(Pagina("nuevo, personal:nuevo, viejo-dos", "nuevo", "personal:nuevo", "Propia"),
            repo.Read(result.Revision, "personal/wiki/propia.md"));
        // En el vault vecino, «viejo» sin prefijo es otra página: no cambia.
        Assert.AreEqual(Pagina("personal:nuevo, viejo", "personal:nuevo", "personal:nuevo", "Vecina"),
            repo.Read(result.Revision, "trabajo/wiki/vecina.md"));
        Assert.IsNull(repo.Read(result.Revision, "personal/wiki/viejo.md"));
        Assert.Contains("[[nuevo#Parte]]", repo.Read(result.Revision, "personal/wiki/tema/nuevo.md")!);
        Assert.AreEqual(repo.Read(before, "trabajo/log.md"), repo.Read(result.Revision, "trabajo/log.md"), "IDX-017: solo su vault.");
        StringAssert.EndsWith(repo.Read(result.Revision, "personal/log.md")!, "rename | Título viejo\n\n- from: wiki/viejo.md\n" +
            "- to: wiki/tema/nuevo.md\n- rewritten: nuevo, propia, trabajo:vecina\n");
        Assert.Contains("nuevo", repo.Read(result.Revision, "personal/index.md")!);
        var message = Git(repo.Clone, "show", "-s", "--format=%B", result.Revision);
        StringAssert.StartsWith(message, "rename(personal): viejo -> nuevo\n");
        foreach (var trailer in new[] { "S-Brain-Operation: rename", "S-Brain-Vault: personal", "S-Brain-Vault: trabajo",
                     "S-Brain-Page: nuevo", "S-Brain-From: viejo", "S-Brain-Actor: owner" })
        {
            Assert.Contains(trailer, message);
        }
        Assert.IsTrue(VaultLog.Read(Encoding.UTF8.GetBytes(repo.Read(result.Revision, "personal/log.md")!)).IsValid);
    }

    [TestMethod]
    [DataRow("No válido", null, "new_slug")]
    [DataRow("ocupada", null, "new_slug")]
    [DataRow("viejo", "wiki", "new_slug")]
    [DataRow(null, "raw/x", "new_folder")]
    public async Task Renombrar_RechazaUnDestinoNoValidoSinEscribirNada(string? slug, string? folder, string field)
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/wiki/tema/ocupada.md", Page("Ocupada"));
        var head = repo.Sync.Revision;

        var result = await repo.Sync.ExecuteAsync(Rename(head, "viejo", slug, folder), Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, result.Outcome);
        Assert.IsTrue(result.Errors!.All(error => error.StartsWith(field + ":", StringComparison.Ordinal)), string.Join("; ", result.Errors!));
        Assert.AreEqual(head, repo.Sync.Revision);
    }

    [TestMethod]
    [Description("VAULT-017: mover sin cambiar el slug no toca ninguna otra página")]
    public async Task Mover_NoCambiaLasPaginasQueLaEnlazan()
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/fija.md", Page("Fija"));
        await repo.Write("personal/wiki/enlaza.md", Page("Enlaza") + "[[fija]]\n");
        var head = repo.Sync.Revision;

        var result = await repo.Sync.ExecuteAsync(Rename(head, "fija", null, "wiki/tema"), Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, result.Outcome, string.Join("; ", result.Errors ?? []));
        CollectionAssert.AreEquivalent(new[] { "personal/wiki/fija.md", "personal/wiki/tema/fija.md", "personal/index.md", "personal/log.md" },
            Git(repo.Clone, "diff", "--no-renames", "--name-only", head, result.Revision).Split('\n', StringSplitOptions.RemoveEmptyEntries));
        Assert.DoesNotContain("rewritten", repo.Read(result.Revision, "personal/log.md")!);
    }

    private const string ConEntrada = "# Mío\nversion: 1\nlanguage: es\nhome: 'viejo' # viejo\ntitle: viejo\n";

    [TestMethod]
    [Description("REPO-024: el renombrado actualiza home en su commit, del propietario o de un agente, sin tocar otro vault")]
    [DataRow(true)]
    [DataRow(false)]
    public async Task Renombrar_LaPaginaDeEntradaActualizaHomeEnElMismoCommit(bool owner)
    {
        using var repo = new Fixture();
        await repo.Sync.CreateVaultAsync("trabajo", "es");
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/wiki/otra.md", Page("Otra"));
        await repo.Write("personal/vault.yaml", ConEntrada);
        await repo.Sync.WriteAsync(new VaultSyncWrite(repo.Sync.Revision, new(VaultSyncOperation.EditRules, "trabajo", Path: "vault.yaml"),
            [new("trabajo/vault.yaml", Encoding.UTF8.GetBytes(ConEntrada))]), Valid);
        Task<VaultSyncWriteResult> Renombrar(string slug, string? nuevo, string? carpeta = null) => owner
            ? repo.Sync.ExecuteAsync(Rename(repo.Sync.Revision, slug, nuevo, carpeta), Candidate(repo))
            : repo.Sync.SubmitAsync(Rename(repo.Sync.Revision, slug, nuevo, carpeta), Candidate(repo));

        // Ni otra página ni mover la de entrada tocan vault.yaml.
        foreach (var ajeno in new[] { await Renombrar("otra", "distinta"), await Renombrar("viejo", null, "wiki/tema") })
        {
            Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, ajeno.Outcome, string.Join("; ", ajeno.Errors ?? []));
            Assert.AreEqual(ConEntrada, repo.Read(ajeno.Revision, "personal/vault.yaml"));
        }
        var head = repo.Sync.Revision;
        var result = await Renombrar("viejo", "nuevo");

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, result.Outcome, string.Join("; ", result.Errors ?? []));
        Assert.AreEqual(head, Git(repo.Clone, "rev-parse", result.Revision + "^").Trim());
        Assert.AreEqual(ConEntrada.Replace("'viejo'", "'nuevo'"), repo.Read(result.Revision, "personal/vault.yaml"));
        Assert.AreEqual(ConEntrada, repo.Read(result.Revision, "trabajo/vault.yaml"));
    }

    [TestMethod]
    [Description("REPO-024, PERM-019: un renombrado propuesto enseña el cambio de vault.yaml y lo aplica al aprobarlo")]
    public async Task Renombrar_PropuestoActualizaHomeAlAprobarlo()
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/vault.yaml", ConEntrada);

        var proposed = await repo.Sync.SubmitAsync(Rename(repo.Sync.Revision, "viejo", "nuevo") with { Propose = true }, Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Proposed, proposed.Outcome, string.Join("; ", proposed.Errors ?? []));
        Assert.AreEqual(ConEntrada, repo.Read(repo.Sync.Revision, "personal/vault.yaml"));
        var review = await repo.Sync.ReviewProposalAsync(proposed.ProposalId!, Candidate(repo));
        Assert.IsEmpty(review.Errors);
        Assert.Contains("home: 'nuevo'", Encoding.UTF8.GetString(review.Files.Single(file => file.Path == "vault.yaml").Proposed!));
        var approved = await repo.Sync.ApproveProposalAsync(proposed.ProposalId!, Candidate(repo));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, approved.Outcome, string.Join("; ", approved.Errors ?? []));
        Assert.AreEqual(ConEntrada.Replace("'viejo'", "'nuevo'"), repo.Read(approved.Revision, "personal/vault.yaml"));
    }

    [TestMethod]
    [Description("REPO-024, SYNC-024: si vault.yaml cambió desde la base, el renombrado choca y se puede resolver")]
    public async Task Renombrar_ConVaultYamlCambiadoPasaAConflictoYSeResuelve()
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/vault.yaml", ConEntrada);
        var basis = repo.Sync.Revision;
        await repo.Write("personal/vault.yaml", ConEntrada.Replace("title: viejo", "title: Casa"));
        var head = repo.Sync.Revision;

        var result = await repo.Sync.SubmitAsync(Rename(basis, "viejo", "nuevo"), Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, result.Outcome, string.Join("; ", result.Errors ?? []));
        Assert.AreEqual("personal/vault.yaml", result.Files!.Single(file => file.Collides).Path);
        var resolved = await repo.Sync.ResolveAsync(result.ConflictId!, head,
            [new("personal/vault.yaml", VaultSyncChoiceKind.Incoming)], Candidate(repo));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resolved.Outcome, string.Join("; ", resolved.Errors ?? []));
        Assert.AreEqual(ConEntrada.Replace("'viejo'", "'nuevo'").Replace("title: viejo", "title: Casa"),
            repo.Read(resolved.Revision, "personal/vault.yaml"));
    }

    [TestMethod]
    [Description("REPO-024: si no se puede cambiar solo home, no se renombra; SCH-016: ninguna otra operación de páginas admite vault.yaml")]
    public async Task Renombrar_NoEscribeNadaSiHomeNoSePuedeCambiarSolo()
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/vault.yaml", "version: 1\nlanguage: es\nhome: &h viejo\ntitle: *h\n");
        var head = repo.Sync.Revision;

        var result = await repo.Sync.ExecuteAsync(Rename(head, "viejo", "nuevo"), Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, result.Outcome);
        Assert.Contains("vault.yaml", string.Join("; ", result.Errors!));
        Assert.AreEqual(head, repo.Sync.Revision);
        var directa = await repo.Sync.WriteAsync(new VaultSyncWrite(head, new(VaultSyncOperation.WritePage, "personal", Page: "viejo",
            Actor: VaultSyncActor.Agent, Token: "agente"), [new("personal/vault.yaml", Encoding.UTF8.GetBytes(ConEntrada))]), Candidate(repo));
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, directa.Outcome);
    }

    [TestMethod]
    [Description("LNK-018: una página con el frontmatter no válido se reescribe sin tocar lo demás ni impedir el renombrado")]
    public async Task Renombrar_UnaPaginaNoValidaSoloCambiaSusReferencias()
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/wiki/rota.md", "---\ntitle: 'Rota'\ntype: nada\nbased_on:\n  - \"viejo\"  # nota\n  - otro\n---\n[[viejo]]\n");
        await repo.Write("personal/wiki/suelta.md", "Sin frontmatter: [[viejo|v]].\n");

        var result = await repo.Sync.ExecuteAsync(Rename(repo.Sync.Revision, "viejo", "nuevo-nombre"), Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, result.Outcome, string.Join("; ", result.Errors ?? []));
        Assert.AreEqual("---\ntitle: 'Rota'\ntype: nada\nbased_on:\n  - \"nuevo-nombre\"  # nota\n  - otro\n---\n[[nuevo-nombre]]\n",
            repo.Read(result.Revision, "personal/wiki/rota.md"));
        Assert.AreEqual("Sin frontmatter: [[nuevo-nombre|v]].\n", repo.Read(result.Revision, "personal/wiki/suelta.md"));
    }

    [TestMethod]
    [Description("SYNC-024: un renombrado choca si cambió una página cuyos enlaces reescribe; al resolverlo se confirma")]
    public async Task Renombrar_ConUnaPaginaReescritaCambiadaPasaAConflicto()
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/wiki/enlaza.md", Page("Enlaza") + "[[viejo]]\n");
        var basis = repo.Sync.Revision;
        await repo.Write("personal/wiki/enlaza.md", Page("Enlaza") + "[[viejo]] y más.\n");
        var head = repo.Sync.Revision;

        Assert.AreEqual(VaultSyncWriteOutcome.Stale,
            (await repo.Sync.ExecuteAsync(Rename(basis, "viejo", "nuevo"), Candidate(repo))).Outcome, "El propietario lo repite.");
        var result = await repo.Sync.SubmitAsync(Rename(basis, "viejo", "nuevo"), Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, result.Outcome);
        Assert.AreEqual(head, repo.Sync.Revision);
        var resolved = await repo.Sync.ResolveAsync(result.ConflictId!, head,
            [new("personal/wiki/enlaza.md", VaultSyncChoiceKind.Incoming)], Candidate(repo));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resolved.Outcome, string.Join("; ", resolved.Errors ?? []));
        Assert.Contains("[[nuevo]] y más.", repo.Read(resolved.Revision, "personal/wiki/enlaza.md")!);
        Assert.IsNull(repo.Read(resolved.Revision, "personal/wiki/viejo.md"));
        Assert.Contains("rename | Viejo", repo.Read(resolved.Revision, "personal/log.md")!);
    }

    [TestMethod]
    [Description("SYNC-032, SYNC-034: resolver un renombrado no pisa lo que se editó después de guardar el conflicto")]
    public async Task Renombrar_AlResolverPreguntaPorLoEditadoDespuesDelConflicto()
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/wiki/choca.md", Page("Choca") + "[[viejo]]\n");
        await repo.Write("personal/wiki/quieta.md", Page("Quieta") + "[[viejo]]\n");
        var basis = repo.Sync.Revision;
        await repo.Write("personal/wiki/choca.md", Page("Choca") + "[[viejo]] y más.\n");
        var id = (await repo.Sync.SubmitAsync(Rename(basis, "viejo", "nuevo"), Candidate(repo))).ConflictId!;
        await repo.Write("personal/wiki/quieta.md", Page("Quieta") + "[[viejo]] y texto posterior.\n");
        await repo.Write("personal/wiki/viejo.md", Page("Viejo") + "Texto posterior.\n");
        var head = repo.Sync.Revision;
        VaultSyncChoice choca = new("personal/wiki/choca.md", VaultSyncChoiceKind.Incoming);

        var stale = await repo.Sync.ResolveAsync(id, head, [choca], Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Stale, stale.Outcome);
        Assert.AreEqual(head, repo.Sync.Revision);
        CollectionAssert.AreEquivalent(new[] { "choca", "quieta", "viejo", "nuevo" }, repo.Sync.ReadConflict(id)!.Files
            .Where(file => file.Collides).Select(file => Path.GetFileNameWithoutExtension(file.Path)).ToArray());
        var resolved = await repo.Sync.ResolveAsync(id, head, [choca, new("personal/wiki/viejo.md", VaultSyncChoiceKind.Incoming),
            new("personal/wiki/nuevo.md", VaultSyncChoiceKind.Edited, Encoding.UTF8.GetBytes(Page("Viejo") + "Texto posterior.\n")),
            new("personal/wiki/quieta.md", VaultSyncChoiceKind.Edited, Encoding.UTF8.GetBytes(Page("Quieta") + "[[nuevo]] y texto posterior.\n"))],
            Candidate(repo));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resolved.Outcome, string.Join("; ", resolved.Errors ?? []));
        Assert.Contains("[[nuevo]] y texto posterior.", repo.Read(resolved.Revision, "personal/wiki/quieta.md")!);
        Assert.Contains("Texto posterior.", repo.Read(resolved.Revision, "personal/wiki/nuevo.md")!);
        Assert.IsNull(repo.Read(resolved.Revision, "personal/wiki/viejo.md"));
    }

    [TestMethod]
    [Description("PERM-007: las páginas que un renombrado solo reescribe no cuentan como tocadas; la renombrada sí")]
    [DataRow("synthesis", VaultSyncWriteOutcome.Confirmed)]
    [DataRow("concept", VaultSyncWriteOutcome.Proposed)]
    public async Task Renombrar_SoloCuentaElTipoDeLaPaginaRenombrada(string type, VaultSyncWriteOutcome expected)
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/viejo.md", Page("Viejo"));
        await repo.Write("personal/wiki/enlaza.md", Page("Enlaza").Replace("concept", "synthesis") + "[[viejo]]\n");
        await repo.Write("personal/vault.yaml", $"version: 1\nlanguage: es\npolicy:\n  page_types:\n    {type}: propose\n");

        var result = await repo.Sync.SubmitAsync(Rename(repo.Sync.Revision, "viejo", "nuevo"), Candidate(repo));

        Assert.AreEqual(expected, result.Outcome, string.Join("; ", result.Errors ?? []));
        if (result.ProposalId is { } id)
        {
            CollectionAssert.AreEqual(new[] { "wiki/viejo.md", "wiki/nuevo.md", "wiki/enlaza.md" }, repo.Proposals.Find(id)!.Paths.ToArray());
            var review = await repo.Sync.ReviewProposalAsync(id, Candidate(repo));
            Assert.IsEmpty(review.Errors);
            Assert.IsNull(review.Files[0].Proposed);
            Assert.AreEqual("enlaza", review.References!.Single().Slug);
            var approved = await repo.Sync.ApproveProposalAsync(id, Candidate(repo));
            Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, approved.Outcome);
            Assert.Contains("[[nuevo]]", repo.Read(approved.Revision, "personal/wiki/enlaza.md")!);
        }
    }

    [TestMethod]
    [Description("VAULT-019, PERM-006, IDX-024: borrar se propone por defecto y al aprobarlo quedan las referencias en el log")]
    public async Task Borrar_SeProponePorDefectoYAlAprobarloDejaLosEnlacesRotos()
    {
        using var repo = new Fixture();
        await repo.Write("personal/wiki/sobra.md", Page("Sobra") + "[[sobra]]\n");
        await repo.Write("personal/wiki/enlaza.md", Page("Enlaza") + "[[sobra]] [[sobra|otra vez]]\n");
        var head = repo.Sync.Revision;
        VaultRevision[] vaults = [new(repo.Vault, head)];
        var impact = VaultContentOperations.Page(vaults, "personal", "sobra")!;
        CollectionAssert.AreEqual(new VaultIncomingReference[] { new("personal", "enlaza", ReferenceKind.Wikilink) }, impact.References.ToArray());

        Assert.AreEqual(VaultSyncWriteOutcome.Stale,
            (await repo.Sync.SubmitAsync(Delete(head, "sobra"), Candidate(repo), expected: [])).Outcome);
        var proposed = await repo.Sync.SubmitAsync(Delete(head, "sobra"), Candidate(repo), expected: impact.References);

        Assert.AreEqual(VaultSyncWriteOutcome.Proposed, proposed.Outcome, string.Join("; ", proposed.Errors ?? []));
        var review = await repo.Sync.ReviewProposalAsync(proposed.ProposalId!, Candidate(repo));
        Assert.IsEmpty(review.Errors);
        Assert.AreEqual("enlaza", review.References!.Single().Slug);
        var approved = await repo.Sync.ApproveProposalAsync(proposed.ProposalId!, Candidate(repo));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, approved.Outcome);
        Assert.IsNull(repo.Read(approved.Revision, "personal/wiki/sobra.md"));
        Assert.Contains("[[sobra]]", repo.Read(approved.Revision, "personal/wiki/enlaza.md")!);
        StringAssert.EndsWith(repo.Read(approved.Revision, "personal/log.md")!,
            "delete | Sobra\n\n- path: wiki/sobra.md\n- referenced-by: enlaza\n");
        StringAssert.StartsWith(Git(repo.Clone, "show", "-s", "--format=%B", approved.Revision), "delete(personal): sobra\n");
    }

    [TestMethod]
    [Description("BIN-014, BIN-015: retirar borra el fichero, conserva el original en el historial y su nombre no se reutiliza")]
    public async Task Retirar_ConservaElOriginalEnElHistorialYNoAdmiteSustituto()
    {
        using var repo = new Fixture();
        async Task<SourceRegistrationResult> Registrar(string nombre, string texto)
        {
            using var content = new MemoryStream(Encoding.UTF8.GetBytes(texto));
            return await repo.Sync.RegisterSourceAsync(repo.Vault, new SourceRegistration(nombre, content));
        }
        var source = await Registrar("informe.pdf", "original");
        Assert.IsEmpty(source.Errors);
        await repo.Write("personal/raw/assets/foto.png", "imagen");
        await repo.Write("personal/wiki/cita.md",
            "---\ntype: concept\ntitle: Cita\nsources: [informe]\n---\n\n[@informe, p. 2] ![[foto.png]]\n");
        var before = repo.Sync.Revision;

        var retired = await repo.Sync.ExecuteAsync(Retire(before, source.Source!.Path), Candidate(repo));
        var image = await repo.Sync.ExecuteAsync(Retire(retired.Revision, "raw/assets/foto.png"), Candidate(repo));

        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, retired.Outcome, string.Join("; ", retired.Errors ?? []));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, image.Outcome, string.Join("; ", image.Errors ?? []));
        Assert.Contains("retire | raw/informe.pdf\n\n- source: informe\n- referenced-by: cita\n", repo.Read(retired.Revision, "personal/log.md")!);
        StringAssert.EndsWith(repo.Read(image.Revision, "personal/log.md")!, "retire | raw/assets/foto.png\n\n- referenced-by: cita\n");
        var message = Git(repo.Clone, "show", "-s", "--format=%B", retired.Revision);
        StringAssert.StartsWith(message, "retire(personal): raw/informe.pdf\n");
        Assert.Contains("S-Brain-Path: raw/informe.pdf", message);
        Assert.Contains("S-Brain-Source: informe", message);
        using (var original = new StreamReader(new SourceRepository(repo.Clone).OpenRawFile(repo.Vault, "raw/informe.pdf", before)))
        {
            Assert.AreEqual("original", await original.ReadToEndAsync());
        }
        foreach (var nombre in new[] { "informe.pdf", "informe.md" })
        {
            Assert.AreEqual("raw-immutable", (await Registrar(nombre, "otro contenido")).Errors.Single().Code, nombre);
        }
        Assert.IsEmpty((await Registrar("informe-rev2.md", "otro contenido")).Errors);

        // Un nombre no conforme, de una edición externa, no se puede anotar en el log: se explica en lugar de fallar.
        await repo.Write("personal/raw/Mal Nombre.PDF", "externo");
        VaultRevision[] vaults = [new(repo.Vault, repo.Sync.Revision)];
        Assert.IsNotNull(VaultContentOperations.RetireProblem(VaultContentOperations.Raw(vaults, "personal", "raw/Mal Nombre.PDF")!));
        Assert.IsNull(VaultContentOperations.RetireProblem(VaultContentOperations.Raw(vaults, "personal", "raw/informe-rev2.md")!));
        var refused = await repo.Sync.ExecuteAsync(Retire(repo.Sync.Revision, "raw/Mal Nombre.PDF"), Candidate(repo));
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, refused.Outcome);
        StringAssert.StartsWith(refused.Errors!.Single(), "path:");
    }
}
