using System.Text;
using System.Text.Json;
using SBrain.Service;

namespace SBrain.Vault.Tests;

// Renombrar, borrar y retirar (#23) de extremo a extremo: agente por MCP real, dos repositorios y decisión del propietario.
public sealed partial class VaultInstallationTests
{
    /// <summary>Página de «beta» (en el otro repositorio) que enlaza <paramref name="destino"/>.</summary>
    private static async Task<string> VecinaAsync(Montaje montaje, string slug, string destino)
    {
        var escrita = await montaje.Host.WriteAsync(RepoB, new VaultSyncWrite(
            await montaje.GitClonAsync(RepoB, "rev-parse", "refs/heads/main"), new(VaultSyncOperation.WritePage, "beta", Page: slug),
            [new($"beta/wiki/{slug}.md", Encoding.UTF8.GetBytes(
                DerivedFixture.Note("Vecina", $"Véase [[{destino}|la otra]].", $"based_on: [\"{destino}\"]\n")))]), montaje.Token);
        Confirmada(escrita);
        return escrita.Revision;
    }

    [TestMethod]
    [Description("AC1-03: renombrar por MCP deja un commit en cada repositorio, y la entrada de log solo en el vault de la página")]
    public async Task Renombrar_PorMcp_ReescribeElOtroRepositorioEnSuPropioCommitYEsIdempotente()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var beta = await VecinaAsync(montaje, "vecina", "alfa:muestra");
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            var cliente = mcp.Cliente;
            Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "rename_page", montaje.Token, ("vault", "alfa"),
                ("slug", "muestra"), ("base", montaje.ShaA)));
            Assert.AreEqual("not-found", await FalloAsync(cliente, "rename_page", montaje.Token, ("vault", "alfa"),
                ("slug", "no-existe"), ("base", montaje.ShaA), ("new_slug", "x")));
            Assert.AreEqual("validation-failed", await FalloAsync(cliente, "rename_page", montaje.Token, ("vault", "alfa"),
                ("slug", "muestra"), ("base", montaje.ShaA), ("new_slug", "Mal Slug")));

            (string, object?)[] peticion = [("vault", "alfa"), ("slug", "muestra"), ("base", montaje.ShaA),
                ("new_slug", "ejemplo"), ("new_folder", "wiki/tema"), ("request_id", "renombrar")];
            var hecho = await OkAsync(cliente, "rename_page", montaje.Token, peticion);

            Assert.AreEqual("committed", Texto(hecho, "outcome"));
            Assert.AreEqual("wiki/tema/ejemplo.md", Texto(hecho, "path"));
            CollectionAssert.AreEqual(new[] { "beta:vecina" },
                hecho.GetProperty("rewritten").EnumerateArray().Select(item => item.GetString()).ToArray());
            var principal = Texto(hecho, "commit");
            Assert.AreEqual(montaje.ShaA, await montaje.GitClonAsync(RepoA, "rev-parse", principal + "^"));
            StringAssert.Contains(await montaje.BlobAsync(RepoA, principal, "alfa/log.md"), "- rewritten: beta:vecina");

            var segundo = await montaje.GitClonAsync(RepoB, "rev-parse", "refs/heads/main");
            Assert.AreEqual(beta, await montaje.GitClonAsync(RepoB, "rev-parse", segundo + "^"), "Un commit por repositorio.");
            Assert.AreEqual("beta/wiki/vecina.md", await montaje.GitClonAsync(RepoB, "diff", "--name-only", beta, segundo, "--", "beta/wiki"));
            Assert.AreEqual("", await montaje.GitClonAsync(RepoB, "diff", "--name-only", beta, segundo, "--", "beta/log.md"));
            var pagina = await montaje.BlobAsync(RepoB, segundo, "beta/wiki/vecina.md");
            StringAssert.Contains(pagina, "[[alfa:ejemplo|la otra]]");
            StringAssert.Contains(pagina, "based_on: [alfa:ejemplo]");
            var mensaje = await montaje.GitClonAsync(RepoB, "show", "-s", "--format=%B", segundo);
            StringAssert.StartsWith(mensaje, "rename(alfa): muestra -> ejemplo");
            foreach (var trailer in new[] { "S-Brain-Vault: beta", "S-Brain-Page: ejemplo", "S-Brain-From: muestra", "S-Brain-Token: prueba" })
            {
                StringAssert.Contains(mensaje, trailer);
            }

            // El reintento repite el resultado aunque la página ya no exista con el slug anterior.
            var repetido = await OkAsync(cliente, "rename_page", montaje.Token, peticion);
            Assert.AreEqual(principal, Texto(repetido, "commit"));
            Assert.AreEqual(hecho.GetProperty("rewritten").GetRawText(), repetido.GetProperty("rewritten").GetRawText());
            Assert.AreEqual(segundo, await montaje.GitClonAsync(RepoB, "rev-parse", "refs/heads/main"));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    [Description("PERM-023: aprobar un renombrado propuesto también deja el commit del otro repositorio")]
    public async Task Renombrar_Propuesto_AlAprobarloReescribeLosDosRepositorios()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var beta = await VecinaAsync(montaje, "vecina", "alfa:muestra");
        var enviada = await montaje.Host.SubmitAsync(RepoA, new(VaultWritePolicies.RenamePage, "alfa", montaje.ShaA, "prueba")
        {
            Slug = "muestra", NewSlug = "ejemplo", Propose = true
        }, null, montaje.Token);
        Assert.AreEqual(VaultSyncWriteOutcome.Proposed, enviada.Outcome, string.Join("; ", enviada.Errors ?? []));
        Assert.AreEqual(beta, await montaje.GitClonAsync(RepoB, "rev-parse", "refs/heads/main"));
        var propuesta = montaje.Host.Proposals.Find(enviada.ProposalId!)!;
        CollectionAssert.AreEqual(new[] { "wiki/muestra.md", "wiki/ejemplo.md", "beta:wiki/vecina.md" }, propuesta.Paths.ToArray());
        var otra = (await montaje.Host.ReviewAsync(propuesta, montaje.Token)).Files.Single(file => file.Path == "beta:wiki/vecina.md");
        StringAssert.Contains(Encoding.UTF8.GetString(otra.Current!), "[[alfa:muestra|la otra]]");
        StringAssert.Contains(Encoding.UTF8.GetString(otra.Proposed!), "[[alfa:ejemplo|la otra]]");
        Assert.IsFalse((await montaje.Host.ChangedAsync([propuesta], montaje.Token))[propuesta.Id]);

        var aprobada = await montaje.Host.ApproveAsync(propuesta, montaje.Token);

        Confirmada(aprobada);
        Assert.IsNull(aprobada.Incomplete);
        var segundo = await montaje.GitClonAsync(RepoB, "rev-parse", "refs/heads/main");
        StringAssert.Contains(await montaje.BlobAsync(RepoB, segundo, "beta/wiki/vecina.md"), "[[alfa:ejemplo|la otra]]");
        var mensaje = await montaje.GitClonAsync(RepoB, "show", "-s", "--format=%B", segundo);
        StringAssert.Contains(mensaje, $"S-Brain-Proposal: {propuesta.Id}");
        StringAssert.Contains(mensaje, "S-Brain-Approved-By: owner");
    }

    [TestMethod]
    [Description("VAULT-018: si otro repositorio falla, el renombrado se mantiene y la respuesta y su reintento lo dicen")]
    public async Task Renombrar_SiFallaElOtroRepositorio_LoAvisaTambienAlReintentar()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var beta = await VecinaAsync(montaje, "vecina", "alfa:muestra");
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        var cerrojo = Path.Combine(montaje.Clon(RepoB), ".git", "refs", "heads", "main.lock");
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            await File.WriteAllTextAsync(cerrojo, "", montaje.Token);
            for (var intento = 0; intento < 2; intento++)
            {
                var hecho = await OkAsync(mcp.Cliente, "rename_page", montaje.Token, ("vault", "alfa"), ("slug", "muestra"),
                    ("base", montaje.ShaA), ("new_slug", "ejemplo"), ("request_id", "falla"));
                Assert.AreEqual("committed", Texto(hecho, "outcome"));
                Assert.AreEqual("[\"beta\"]", hecho.GetProperty("incomplete").GetRawText(), $"Intento {intento}.");
                Assert.AreEqual("[]", hecho.GetProperty("rewritten").GetRawText());
            }
            Assert.AreEqual(beta, await montaje.GitClonAsync(RepoB, "rev-parse", "refs/heads/main"));
        }
        finally
        {
            File.Delete(cerrojo);
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    [Description("VAULT-019, BIN-014: con un repositorio sin leer no se conocen todas las referencias y no se borra")]
    public async Task Borrar_ConUnRepositorioSinLeer_NoSeAdmite()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(publicarA: false);
        await montaje.AbrirAsync();
        await montaje.EsperarEstadoAsync(estados => Actual(Estado(estados, RepoB), "beta", montaje.ShaB), "beta disponible");

        CollectionAssert.AreEqual(new[] { RepoA }, montaje.Host.UnreadableRepositories().ToArray());
        Assert.ThrowsExactly<UnreadableReferencesException>(() =>
            new OperationDesk(montaje.Host).Open(VaultWritePolicies.DeletePage, "beta", "muestra"));
        await using var app = await ApiAsync(montaje);
        using var local = new CarpetaLocal();
        await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
        Assert.AreEqual("vault-unavailable", await FalloAsync(mcp.Cliente, "delete_page", montaje.Token, ("vault", "beta"),
            ("base", montaje.ShaB), ("slug", "muestra")));
        await app.StopAsync();
    }

    [TestMethod]
    [Description("MCP-033: el token solo vale para el mismo agente, herramienta, vault, objeto y versión, y una sola vez")]
    public void Confirmaciones_SoloValenParaLaOperacionQueLasPidio()
    {
        var confirmaciones = new ServiceConfirmations(new RelojManual());
        var pedida = new ConfirmedOperation("agente", "delete_page", "alfa", "muestra", "base");
        foreach (var otra in new[] { pedida with { Agent = "otro" }, pedida with { Tool = "retire_source" }, pedida with { Vault = "beta" },
                     pedida with { Target = "otra" }, pedida with { Base = "posterior" } })
        {
            var token = confirmaciones.Issue(pedida, []).Token;
            Assert.IsNull(confirmaciones.Take(token, otra), otra.ToString());
            Assert.IsNull(confirmaciones.Take(token, pedida), "Un intento fallido también lo gasta.");
        }
        var valido = confirmaciones.Issue(pedida, []).Token;
        Assert.IsNotNull(confirmaciones.Take(valido, pedida));
        Assert.IsNull(confirmaciones.Take(valido, pedida));
    }

    [TestMethod]
    [Description("MCP-032, MCP-033: borrar en dos pasos; el token es de un solo uso, caduca y deja de valer si cambian las referencias")]
    public async Task Borrar_PorMcp_ExigeUnTokenVigenteDeEsaOperacion()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var @base = await PoliticaAsync(montaje, montaje.ShaA, "delete_page: direct");
        await VecinaAsync(montaje, "vecina", "alfa:muestra");
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            var cliente = mcp.Cliente;
            (string, object?)[] Peticion(string? token = null, string slug = "muestra") => [("vault", "alfa"), ("base", @base),
                ("slug", slug), ("request_id", "borrar"), .. token is null ? [] : new (string, object?)[] { ("confirmation_token", token) }];
            Task<JsonElement> PrimeroAsync() => OkAsync(cliente, "delete_page", montaje.Token, Peticion());
            async Task InvalidoAsync(string token, string motivo) => Assert.AreEqual("confirmation-invalid",
                await FalloAsync(cliente, "delete_page", montaje.Token, Peticion(token)), motivo);

            var impacto = await PrimeroAsync();
            Assert.IsFalse(impacto.TryGetProperty("outcome", out _));
            Assert.AreEqual("wiki/muestra.md", Texto(impacto.GetProperty("impact"), "path"));
            Assert.IsFalse(string.IsNullOrEmpty(Texto(impacto.GetProperty("impact"), "title")));
            CollectionAssert.AreEqual(new[] { "beta:vecina link", "beta:vecina based_on" }, impacto.GetProperty("impact")
                .GetProperty("referenced_by").EnumerateArray().Select(item => $"{Texto(item, "ref")} {Texto(item, "kind")}").ToArray());
            Assert.AreEqual(@base, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"), "El primer paso no cambia nada.");

            await InvalidoAsync("inventado", "No existe.");
            var token = Texto(impacto, "confirmation_token");
            // Cambia una referencia entrante, en el otro repositorio.
            await VecinaAsync(montaje, "otra", "alfa:muestra");
            await InvalidoAsync(token, "Las referencias han cambiado.");
            await InvalidoAsync(token, "Ya se usó.");
            var caducado = Texto(await PrimeroAsync(), "confirmation_token");
            montaje.Reloj.Avanzar(ServiceConfirmations.Lifetime);
            await InvalidoAsync(caducado, "Caducó.");

            var vigente = Texto(await PrimeroAsync(), "confirmation_token");
            var hecho = await OkAsync(cliente, "delete_page", montaje.Token, Peticion(vigente));

            Assert.AreEqual("committed", Texto(hecho, "outcome"));
            var log = await montaje.BlobAsync(RepoA, Texto(hecho, "commit"), "alfa/log.md");
            StringAssert.Contains(log, "- path: wiki/muestra.md\n- referenced-by: beta:otra, beta:vecina");
            // El reintento repite el resultado con el token ya gastado (MCP-018).
            Assert.AreEqual(Texto(hecho, "commit"), Texto(await OkAsync(cliente, "delete_page", montaje.Token, Peticion(vigente)), "commit"));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    [Description("BIN-014, PERM-006: retirar por MCP se propone por defecto, y al aprobarlo la fuente deja el vault")]
    public async Task Retirar_PorMcp_QuedaComoPropuestaYAlAprobarlaSeRetira()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            var cliente = mcp.Cliente;
            (string, object?)[] peticion = [("vault", "alfa"), ("base", registro), ("path", $"raw/{cita}.md")];
            var impacto = await OkAsync(cliente, "retire_source", montaje.Token, peticion);
            Assert.IsFalse(impacto.GetProperty("impact").TryGetProperty("title", out _));

            var propuesto = await OkAsync(cliente, "retire_source", montaje.Token,
                [.. peticion, ("confirmation_token", Texto(impacto, "confirmation_token"))]);

            Assert.AreEqual("proposed", Texto(propuesto, "outcome"));
            var id = Texto(propuesto, "proposal");
            var detalle = await OkAsync(cliente, "get_proposal", montaje.Token, ("id", id));
            Assert.AreEqual("retire_source", Texto(detalle, "operation"));
            Assert.AreEqual($"raw/{cita}.md", Texto(detalle.GetProperty("changes").EnumerateArray().Single(), "path"));
            var revision = await montaje.Host.ReviewAsync(montaje.Host.Proposals.Find(id)!, montaje.Token);
            Assert.IsEmpty(revision.Errors);
            Assert.IsNotNull(revision.Files.Single().Current);
            Assert.IsNull(revision.Files.Single().Proposed);
            var aprobada = await montaje.Host.ApproveAsync(montaje.Host.Proposals.Find(id)!, montaje.Token);
            Confirmada(aprobada);
            Assert.AreEqual("", await montaje.GitClonAsync(RepoA, "ls-tree", "--name-only", aprobada.Revision, $"alfa/raw/{cita}.md"));
            Assert.AreEqual("not-found", await FalloAsync(cliente, "retire_source", montaje.Token, peticion));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }
}
