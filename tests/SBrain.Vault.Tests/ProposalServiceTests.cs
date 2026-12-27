using System.Text;
using System.Text.Json;
using ModelContextProtocol.Client;
using SBrain.Service;

namespace SBrain.Vault.Tests;

// Propuestas (#22) de extremo a extremo: agente por MCP real, política del vault y decisión del propietario.
public sealed partial class VaultInstallationTests
{
    [TestMethod]
    [Description("AC1-02: con la política en propose, un ingest queda como propuesta y al aprobarlo se confirma entero")]
    public async Task Propuestas_IngestConPoliticaPropose_QuedaPendienteYSeConfirmaAlAprobarlo()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        var politica = await PoliticaAsync(montaje, registro, "ingest: propose");
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            var cliente = mcp.Cliente;
            var figura = local.Fichero("figura.txt", "figura"u8.ToArray());
            (string, object?)[] ingest = [("vault", "alfa"), ("base", politica), ("source", cita), ("request_id", "ingest"),
                ("changes", new object[]
                {
                    new Dictionary<string, object> { ["action"] = "write_page", ["path"] = "wiki/nota-de-campo.md",
                        ["content"] = Source(cita) },
                    new Dictionary<string, object> { ["action"] = "add_asset", ["path"] = "raw/assets/figura.txt",
                        ["file_path"] = figura }
                })];

            // La política exige propuesta: no es un error ni cambia el repositorio, y el reintento devuelve la misma.
            var propuesto = await OkAsync(cliente, "submit_ingest", montaje.Token, ingest);
            Assert.AreEqual("proposed", propuesto.GetProperty("outcome").GetString());
            Assert.IsFalse(propuesto.TryGetProperty("commit", out var sinCommit) && sinCommit.ValueKind != JsonValueKind.Null);
            var id = propuesto.GetProperty("proposal").GetString()!;
            Assert.AreEqual(id, (await OkAsync(cliente, "submit_ingest", montaje.Token, ingest)).GetProperty("proposal").GetString());
            Assert.AreEqual(politica, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            var listada = Listadas(await OkAsync(cliente, "list_proposals", montaje.Token, ("vaults", new[] { "alfa" }),
                ("state", "pending"))).Single();
            Assert.AreEqual(id, listada.GetProperty("id").GetString());
            Assert.AreEqual("ingest", listada.GetProperty("operation").GetString());
            Assert.AreEqual("operation", listada.GetProperty("reason").GetString());
            var detalle = await OkAsync(cliente, "get_proposal", montaje.Token, ("id", id));
            Assert.AreEqual(cita, detalle.GetProperty("source").GetString());
            var cambios = detalle.GetProperty("changes").EnumerateArray().ToArray();
            Assert.HasCount(2, cambios);
            Assert.AreEqual(Source(cita), cambios[0].GetProperty("content").GetString());
            Assert.AreEqual("raw/assets/figura.txt", cambios[1].GetProperty("path").GetString());

            var aprobada = await montaje.Host.ApproveAsync(montaje.Host.Proposals.Find(id)!, montaje.Token);
            Confirmada(aprobada);
            Assert.AreEqual("figura", await montaje.BlobAsync(RepoA, aprobada.Revision, Asset));
            StringAssert.Contains(await montaje.BlobAsync(RepoA, aprobada.Revision, "alfa/log.md"), "ingest | Nota de campo");
            StringAssert.Contains(await montaje.BlobAsync(RepoA, aprobada.Revision, "alfa/index.md"), "nota-de-campo");
            Assert.AreEqual(aprobada.Revision, Texto(await OkAsync(cliente, "get_proposal", montaje.Token, ("id", id)), "commit"));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    [Description("AC1-02: una propuesta cuyos ficheros cambian pasa a conflicto y se resuelve; otra se rechaza con un motivo que lee el agente")]
    public async Task Propuestas_ChoqueSeResuelveYRechazoGuardaElMotivoParaElAgente()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            var cliente = mcp.Cliente;
            // Esta propuesta cambia una página que después cambia el propietario: conflicto, y resolverlo la aprueba.
            var primera = Texto(await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"),
                ("base", montaje.ShaA), ("propose", true), ("content", Derivada("Chocante", "Texto propuesto."))), "proposal");
            Confirmada(await montaje.Host.WriteAsync(RepoA, new VaultSyncWrite(montaje.ShaA,
                new(VaultSyncOperation.WritePage, "alfa", Page: "chocante"), [new("alfa/wiki/chocante.md",
                    Encoding.UTF8.GetBytes(Derivada("Chocante", "Texto del propietario.")))]), montaje.Token));
            var propuesta = montaje.Host.Proposals.Find(primera)!;
            Assert.IsTrue((await montaje.Host.ChangedAsync([propuesta], montaje.Token))[primera]);
            var choque = await montaje.Host.ApproveAsync(propuesta, montaje.Token);
            Assert.AreEqual(VaultSyncWriteOutcome.Conflict, choque.Outcome);
            Assert.AreEqual("conflict", Texto(await OkAsync(cliente, "get_proposal", montaje.Token, ("id", primera)), "state"));
            Confirmada(await montaje.Host.ResolveAsync(RepoA, choque.ConflictId!, choque.Revision,
                [new("alfa/wiki/chocante.md", VaultSyncChoiceKind.Incoming)], false, montaje.Token));
            Assert.AreEqual("approved", Texto(await OkAsync(cliente, "get_proposal", montaje.Token, ("id", primera)), "state"));

            // La segunda se rechaza: el agente lee el motivo y el repositorio no cambia.
            var cabeza = await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main");
            var segunda = Texto(await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"), ("base", cabeza),
                ("content", Derivada("Sobrante", "No hace falta.")), ("propose", true)), "proposal");
            Assert.IsTrue(await montaje.Host.RejectAsync(montaje.Host.Proposals.Find(segunda)!, "Ya existe en otra página.",
                montaje.Token));
            var rechazada = await OkAsync(cliente, "get_proposal", montaje.Token, ("id", segunda));
            Assert.AreEqual("rejected", Texto(rechazada, "state"));
            Assert.AreEqual("Ya existe en otra página.", Texto(rechazada, "rejection_reason"));
            Assert.AreEqual(cabeza, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            var primeraPagina = await OkAsync(cliente, "list_proposals", montaje.Token, ("limit", 1));
            Assert.AreEqual(primera, Texto(Listadas(primeraPagina).Single(), "id"), "De la más antigua a la más reciente.");
            var resto = await OkAsync(cliente, "list_proposals", montaje.Token, ("limit", 1),
                ("cursor", Texto(primeraPagina, "next_cursor")));
            Assert.AreEqual(segunda, Texto(Listadas(resto).Single(), "id"));
            Assert.AreEqual("not-found", await FalloAsync(cliente, "get_proposal", montaje.Token, ("id", "no-existe")));
            Assert.AreEqual("vault-not-found", await FalloAsync(cliente, "list_proposals", montaje.Token,
                ("vaults", new[] { "no-existe" })));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    [Description("SCH-016, PERM-004: un agente solo propone cambios de las reglas; PERM-010: la política nueva vale para lo siguiente")]
    public async Task Propuestas_CambioDeReglas_SiempreEsPropuestaYSoloAfectaALasPeticionesPosteriores()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            var cliente = mcp.Cliente;
            Assert.AreEqual("validation-failed", await FalloAsync(cliente, "propose_rules_change", montaje.Token,
                ("vault", "alfa"), ("base", montaje.ShaA), ("file", "vault.yaml"), ("content", "version: 1\nidioma: es\n")));
            const string Yaml = "version: 1\nlanguage: es\npolicy:\n  page_types:\n    concept: propose\n";
            var id = Texto(await OkAsync(cliente, "propose_rules_change", montaje.Token, ("vault", "alfa"),
                ("base", montaje.ShaA), ("file", "vault.yaml"), ("content", Yaml), ("reason", "Revisar los conceptos.")), "proposal");
            Assert.AreEqual(VaultProposalReason.Rules, montaje.Host.Proposals.Find(id)!.Reason);
            Assert.AreEqual(montaje.ShaA, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            (string, object?)[] Pagina(string @base, string titulo) => [("vault", "alfa"), ("base", @base),
                ("content", Derivada(titulo, "Texto."))];
            var directa = await OkAsync(cliente, "write_page", montaje.Token, Pagina(montaje.ShaA, "Antes de la regla"));
            Assert.AreEqual("committed", Texto(directa, "outcome"));

            var aprobada = await montaje.Host.ApproveAsync(montaje.Host.Proposals.Find(id)!, montaje.Token);
            Confirmada(aprobada);
            Assert.AreEqual(Yaml, await montaje.BlobAsync(RepoA, aprobada.Revision, "alfa/vault.yaml"));
            var mensaje = await montaje.GitClonAsync(RepoA, "show", "-s", "--format=%B", aprobada.Revision);
            StringAssert.StartsWith(mensaje, "rules(alfa): vault.yaml");
            StringAssert.Contains(mensaje, "Revisar los conceptos.");
            StringAssert.Contains(mensaje, $"S-Brain-Proposal: {id}");

            var posterior = await OkAsync(cliente, "write_page", montaje.Token, Pagina(aprobada.Revision, "Después de la regla"));
            Assert.AreEqual("proposed", Texto(posterior, "outcome"));
            Assert.AreEqual(VaultProposalReason.PageType, montaje.Host.Proposals.Find(Texto(posterior, "proposal"))!.Reason);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    [Description("PERM-006, MCP-018: registrar una fuente queda como propuesta si lo exige la política, y al aprobarla se registra")]
    public async Task Propuestas_RegistroDeFuente_SeProponeSeRepiteYSeRegistraAlAprobarla()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var politica = await PoliticaAsync(montaje, montaje.ShaA, "register_source: propose");
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            (string, object?)[] fuente = [("vault", "alfa"), ("content_text", "# Nota\n\nTexto.\n"),
                ("original_name", "nota.md"), ("request_id", "fuente")];
            var propuesta = await OkAsync(mcp.Cliente, "register_source", montaje.Token, fuente);
            Assert.AreEqual("proposed", Texto(propuesta, "outcome"));
            var id = Texto(propuesta, "proposal");
            var repetida = await OkAsync(mcp.Cliente, "register_source", montaje.Token, fuente);
            foreach (var campo in new[] { "proposal", "cite_key", "path", "size", "sha256" })
            {
                Assert.AreEqual(propuesta.GetProperty(campo).GetRawText(), repetida.GetProperty(campo).GetRawText(), campo);
            }
            Assert.AreEqual(politica, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
            Assert.AreEqual("", await montaje.GitClonAsync(RepoA, "status", "--porcelain"), "Proponer no deja restos en el clon.");
            Assert.IsEmpty((await montaje.Host.ReviewAsync(montaje.Host.Proposals.Find(id)!, montaje.Token)).Errors);

            var aprobada = await montaje.Host.ApproveAsync(montaje.Host.Proposals.Find(id)!, montaje.Token);

            Confirmada(aprobada);
            var mensaje = await montaje.GitClonAsync(RepoA, "show", "-s", "--format=%B", aprobada.Revision);
            StringAssert.Contains(mensaje, $"S-Brain-Proposal: {id}");
            StringAssert.Contains(mensaje, "S-Brain-Token: prueba");
            var registrada = montaje.Host.Proposals.Find(id)!;
            Assert.AreEqual(VaultProposalState.Approved, registrada.State);
            Assert.AreEqual(aprobada.Revision, registrada.Commit);
            StringAssert.Contains(await montaje.BlobAsync(RepoA, aprobada.Revision, $"alfa/{Texto(propuesta, "path")}"), "Texto.");
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    [Description("PERM-025: sin repositorio, las propuestas se siguen viendo y se pueden rechazar, pero no aprobar")]
    public async Task Propuestas_DeUnRepositorioNoDisponible_SeVenYSeRechazan()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var propuesta = (await montaje.Host.SubmitAsync(RepoA, new(VaultWritePolicies.WritePage, "alfa", montaje.ShaA, "prueba")
        {
            Content = Derivada("Huérfana", "Texto."), Propose = true
        }, null, montaje.Token)).ProposalId!;
        using (var conexion = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={montaje.Estado.Database};Pooling=False"))
        {
            conexion.Open();
            using var orden = conexion.CreateCommand();
            orden.CommandText = "UPDATE vault_proposal SET repository='retirado', value=json_set(value,'$.Repository','retirado')";
            Assert.AreEqual(1, orden.ExecuteNonQuery());
        }

        var huerfana = montaje.Host.Proposals.Find(propuesta)!;
        await Assert.ThrowsExactlyAsync<KeyNotFoundException>(() => montaje.Host.ApproveAsync(huerfana, montaje.Token));
        Assert.IsTrue(await montaje.Host.RejectAsync(huerfana, null, montaje.Token));
        Assert.AreEqual(VaultProposalState.Rejected, montaje.Host.Proposals.Find(propuesta)!.State);
    }

    [TestMethod]
    [Description("MCP-031, PERM-022: archive_answer se propone y se aprueba; repetida, la segunda no se confirma otra vez")]
    public async Task Propuestas_ArchivoRepetido_LaSegundaPasaAConflictoSinOtroCommit()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        async Task<VaultProposal> ProponerAsync()
        {
            var enviada = await montaje.Host.SubmitAsync(RepoA, new(VaultWritePolicies.Archive, "alfa", montaje.ShaA, "prueba")
            {
                Question = "¿Qué hay?", Propose = true,
                Changes = [Cambio("wiki/respuesta.md", DerivedFixture.Note("Respuesta", "Texto.", "based_on: [muestra]\n", "synthesis"))]
            }, null, montaje.Token);
            Assert.AreEqual(VaultSyncWriteOutcome.Proposed, enviada.Outcome, string.Join("; ", enviada.Errors ?? []));
            return montaje.Host.Proposals.Find(enviada.ProposalId!)!;
        }
        var (primera, segunda) = (await ProponerAsync(), await ProponerAsync());

        var aprobada = await montaje.Host.ApproveAsync(primera, montaje.Token);
        Confirmada(aprobada);
        StringAssert.Contains(await montaje.BlobAsync(RepoA, aprobada.Revision, "alfa/log.md"), "query |");
        var repetida = await montaje.Host.ApproveAsync(segunda, montaje.Token);

        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, repetida.Outcome);
        Assert.AreEqual(aprobada.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
    }

    [TestMethod]
    [Description("PERM-019: la revisión enseña todos los ficheros en el orden de la petición, aunque un recurso ya exista")]
    public async Task Propuestas_RevisionConUnRecursoQueYaExiste_NoLoOcultaNiMueveLosDemas()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        var enviada = await montaje.Host.SubmitAsync(RepoA, new(VaultWritePolicies.Ingest, "alfa", registro, "prueba")
        {
            Source = cita, Propose = true,
            Changes = [Cambio("wiki/nota-de-campo.md", Source(cita)),
                new(VaultChangeAction.AddAsset, "raw/assets/a.txt", "a propuesto"u8.ToArray()),
                new(VaultChangeAction.AddAsset, "raw/assets/b.txt", "b propuesto"u8.ToArray())]
        }, null, montaje.Token);
        Assert.AreEqual(VaultSyncWriteOutcome.Proposed, enviada.Outcome, string.Join("; ", enviada.Errors ?? []));
        Confirmada(await montaje.Host.WriteAsync(RepoA, Ingest(montaje, registro, cita, Cambio("wiki/nota-de-campo.md", Source(cita)),
            new VaultChange(VaultChangeAction.AddAsset, "raw/assets/a.txt", "a actual"u8.ToArray())), montaje.Token));

        var revision = await montaje.Host.ReviewAsync(montaje.Host.Proposals.Find(enviada.ProposalId!)!, montaje.Token);

        CollectionAssert.AreEqual(new[] { "wiki/nota-de-campo.md", "raw/assets/a.txt", "raw/assets/b.txt" },
            revision.Files.Select(file => file.Path).ToArray());
        Assert.IsTrue(revision.Files[1].Changed);
        Assert.AreEqual("a actual", Encoding.UTF8.GetString(revision.Files[1].Current!));
        Assert.AreEqual("a propuesto", Encoding.UTF8.GetString(revision.Files[1].Proposed!));
        Assert.IsNotEmpty(revision.Errors);
    }

    [TestMethod]
    [Description("MCP-014: get_proposal omite contenido hasta caber y termina aunque queden binarios y ficheros vacíos")]
    public async Task Propuestas_DetalleQueNoCabe_OmiteContenidoYTermina()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var larga = Cambio("wiki/nota-de-campo.md", new string('x', 50_000));
        VaultChange[] vacios = [new(VaultChangeAction.AddAsset, "raw/assets/binario.png", [0, 1, 2]),
            .. Enumerable.Range(0, 400).Select(numero =>
                new VaultChange(VaultChangeAction.AddAsset, $"raw/assets/{new string('a', 60)}-{numero}.txt", []))];
        // Se guarda directamente: prepararla con cientos de ficheros en git no aporta nada a lo que se prueba.
        using (var conexion = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={montaje.Estado.Database};Pooling=False"))
        {
            conexion.Open();
            using var transaccion = conexion.BeginTransaction();
            foreach (var (id, cambios) in new (string, VaultChange[])[] { ("larga", [larga, .. vacios[..3]]), ("excesiva", vacios) })
            {
                VaultProposalStore.Insert(conexion, transaccion, new(id, RepoA, "alfa", VaultWritePolicies.Ingest, montaje.ShaA,
                        cambios.Select(cambio => cambio.Path).ToArray(), id, VaultProposalReason.Requested,
                        VaultProposalState.Pending, "prueba", montaje.Reloj.GetUtcNow()),
                    new(VaultWritePolicies.Ingest, "alfa", montaje.ShaA, "prueba") { Source = "nota", Changes = cambios });
            }
            transaccion.Commit();
        }
        var app = await ApiAsync(montaje);
        try
        {
            using var client = Cliente(app);
            Task<HttpResponseMessage> LeerAsync(string id) => client.PostAsync("/api/v1/ops/get_proposal", new StringContent(
                JsonSerializer.Serialize(new { id }), Encoding.UTF8, "application/json"), montaje.Token);

            using var respuesta = await LeerAsync("larga");
            Assert.IsTrue(respuesta.IsSuccessStatusCode);
            using var json = JsonDocument.Parse(await respuesta.Content.ReadAsStringAsync(montaje.Token));
            var cambios = json.RootElement.GetProperty("changes").EnumerateArray().ToArray();
            Assert.IsTrue(cambios[0].GetProperty("content_omitted").GetBoolean());
            Assert.AreEqual(50_000, cambios[0].GetProperty("size").GetInt64());
            Assert.AreEqual("", Texto(cambios[2], "content"), "Lo que cabe no se omite.");

            // Ni sin contenido cabe: se responde como en las demás operaciones, sin quedarse en el bucle.
            using var excesiva = await LeerAsync("excesiva");
            Assert.AreEqual(System.Net.HttpStatusCode.RequestEntityTooLarge, excesiva.StatusCode);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private static string Texto(JsonElement elemento, string propiedad) => elemento.GetProperty(propiedad).GetString()!;

    private static IEnumerable<JsonElement> Listadas(JsonElement respuesta) =>
        respuesta.GetProperty("proposals").EnumerateArray();

    /// <summary>El propietario fija la política de operaciones de «alfa».</summary>
    private static async Task<string> PoliticaAsync(Montaje montaje, string revision, string operacion)
    {
        var escrita = await montaje.Host.WriteAsync(RepoA, new VaultSyncWrite(revision,
            new(VaultSyncOperation.EditRules, "alfa", Body: "Política de prueba.", Path: "vault.yaml"),
            [new("alfa/vault.yaml", Encoding.UTF8.GetBytes(
                $"version: 1\nlanguage: es\npolicy:\n  operations:\n    {operacion}\n"))]), montaje.Token);
        Confirmada(escrita);
        return escrita.Revision;
    }
}
