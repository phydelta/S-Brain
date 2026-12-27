using System.IO.Pipelines;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using SBrain.Mcp;

namespace SBrain.Vault.Tests;

// Adaptador MCP local (#17) con un cliente MCP real sobre la API, Git, remotos y SQLite temporales.
public sealed partial class VaultInstallationTests
{
    private static readonly string[] Herramientas =
    [
        "list_vaults", "get_instructions", "search", "read_page", "list_index", "get_links", "get_log", "list_sources",
        "read_source_text", "get_source_file", "get_lint_findings", "get_semantic_lint_scope", "report_lint_findings", "close_semantic_lint",
        "resolve_lint_finding", "register_source", "write_page", "submit_ingest",
        "archive_answer", "run_lint", "list_proposals", "get_proposal", "propose_rules_change",
        "rename_page", "delete_page", "retire_source"
    ];

    [TestMethod]
    public void Mcp_ConfiguracionConListaYamlSinCerrar_DevuelveErrorYElYamlCorregidoSeAcepta()
    {
        using var local = new CarpetaLocal();
        var ruta = Path.Combine(local.Raiz, "mcp.yaml");
        var token = local.Token.Replace("\\", "/");

        // Control positivo: el YAML corregido se acepta.
        File.WriteAllText(ruta, $"service_url: \"http://127.0.0.1:1/\"\nallow_http: true\ntoken_file: \"{token}\"\nallowed_read_dirs: []\n");
        var errores = new List<string>();
        Assert.IsNotNull(AdapterOptions.Load(ruta, _ => null, errores));
        Assert.AreEqual(0, errores.Count);

        // Lista sin cerrar seguida de otra clave: YamlDotNet lanza InvalidOperationException; se informa sin lanzar.
        File.WriteAllText(ruta, $"service_url: \"http://127.0.0.1:1/\"\nallow_http: true\ntoken_file: \"{token}\"\nallowed_read_dirs: [a\nlog: {{}}\n");
        errores = [];
        Assert.IsNull(AdapterOptions.Load(ruta, _ => null, errores));
        var unico = Assert.ContainsSingle(errores);
        Assert.StartsWith($"{ruta}: no se pudo leer (", unico);
        Assert.EndsWith(").", unico);
    }

    [TestMethod]
    public async Task Mcp_CatalogoPromptsYLecturas_ExponenElContratoYPaginanAncladasAlCommit()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using (var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token))
            {
                var cliente = mcp.Cliente;
                Assert.AreEqual("s-brain", cliente.ServerInfo.Name);
                Assert.Contains("1.0", cliente.ServerInstructions!);
                Assert.Contains("get_instructions", cliente.ServerInstructions!);
                var herramientas = (await cliente.ListToolsAsync(cancellationToken: montaje.Token))
                    .Select(tool => tool.ProtocolTool).ToArray();
                CollectionAssert.AreEquivalent(Herramientas, herramientas.Select(tool => tool.Name).ToArray());
                foreach (var tool in herramientas)
                {
                    var escritura = tool.Name is "register_source" or "write_page" or "submit_ingest" or "archive_answer"
                        or "propose_rules_change" or "rename_page" or "delete_page" or "retire_source";
                    var esLint = tool.Name is "run_lint" or "report_lint_findings" or "close_semantic_lint" or "resolve_lint_finding";
                    Assert.AreEqual(!escritura && !esLint, tool.Annotations!.ReadOnlyHint, tool.Name);
                    Assert.AreEqual(tool.Name is "delete_page" or "retire_source", tool.Annotations.DestructiveHint, tool.Name);
                    Assert.AreEqual(!escritura, tool.Annotations.IdempotentHint, tool.Name);
                    Assert.AreEqual(escritura, tool.InputSchema.GetProperty("properties").TryGetProperty("request_id", out _),
                        tool.Name);
                    Assert.AreEqual(escritura && tool.Name is not ("register_source" or "propose_rules_change"),
                        tool.InputSchema.GetProperty("properties").TryGetProperty("propose", out _), tool.Name);
                    Assert.AreEqual(JsonValueKind.Object, tool.OutputSchema!.Value.ValueKind, tool.Name);
                }
                CollectionAssert.AreEquivalent(new[] { "ingest", "query", "lint" },
                    (await cliente.ListPromptsAsync(cancellationToken: montaje.Token)).Select(prompt => prompt.Name).ToArray());
                var ingest = await cliente.GetPromptAsync("ingest", Args(("vault", "alfa")), cancellationToken: montaje.Token);
                Assert.Contains("get_instructions", Texto(ingest.Messages.Single().Content));
                var query = await cliente.GetPromptAsync("query", Args(("question", "¿Qué es un albaricoque?")),
                    cancellationToken: montaje.Token);
                Assert.Contains("¿Qué es un albaricoque?", Texto(query.Messages.Single().Content));

                var vaults = await OkAsync(cliente, "list_vaults", montaje.Token);
                Assert.AreEqual("1.0", vaults.GetProperty("contract_version").GetString());
                CollectionAssert.AreEquivalent(new[] { "alfa", "beta" },
                    vaults.GetProperty("vaults").EnumerateArray().Select(item => item.GetProperty("name").GetString()).ToArray());
                var instrucciones = await OkAsync(cliente, "get_instructions", montaje.Token, ("vault", "alfa"));
                Assert.AreEqual(montaje.ShaA, instrucciones.GetProperty("version").GetString());
                var pagina = await OkAsync(cliente, "read_page", montaje.Token, ("vault", "alfa"), ("slug", "muestra"));
                Assert.AreEqual(montaje.ShaA, pagina.GetProperty("version").GetString());
                Assert.Contains(Antes, pagina.GetProperty("body").GetString()!);
                await OkAsync(cliente, "get_links", montaje.Token, ("vault", "alfa"), ("slug", "muestra"));
                Assert.AreEqual("not-found",
                    await FalloAsync(cliente, "read_page", montaje.Token, ("vault", "alfa"), ("slug", "no-existe")));
                Assert.AreEqual("vault-not-found",
                    await FalloAsync(cliente, "read_page", montaje.Token, ("vault", "gamma"), ("slug", "muestra")));

                var escrita = await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"), ("base", montaje.ShaA),
                    ("content", Derivada("Segunda", "Texto de la segunda.")));
                Assert.AreEqual("committed", escrita.GetProperty("outcome").GetString());
                Assert.AreEqual("segunda", escrita.GetProperty("slug").GetString());
                var commit = escrita.GetProperty("commit").GetString()!;
                var primera = await OkAsync(cliente, "list_index", montaje.Token, ("vault", "alfa"), ("limit", 1));
                Assert.AreEqual(commit, primera.GetProperty("version").GetString());
                var cursor = primera.GetProperty("next_cursor").GetString()!;
                var segunda = await OkAsync(cliente, "list_index", montaje.Token, ("vault", "alfa"), ("limit", 1),
                    ("cursor", cursor));
                Assert.IsFalse(segunda.TryGetProperty("next_cursor", out var siguiente) &&
                    siguiente.ValueKind == JsonValueKind.String);
                CollectionAssert.AreEquivalent(new[] { "muestra", "segunda" },
                    primera.GetProperty("pages").EnumerateArray().Concat(segunda.GetProperty("pages").EnumerateArray())
                        .Select(item => item.GetProperty("slug").GetString()).ToArray());
                Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "list_index", montaje.Token,
                    ("vault", "alfa"), ("limit", 1), ("cursor", "manipulado")));
                Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "list_index", montaje.Token,
                    ("vault", "beta"), ("limit", 1), ("cursor", cursor)));

                var busqueda = await OkAsync(cliente, "search", montaje.Token, ("query", "segunda"), ("vaults", new[] { "alfa" }));
                Assert.AreEqual("segunda", busqueda.GetProperty("results").EnumerateArray().Single().GetProperty("slug").GetString());
                var log = await FalloAsync(cliente, "get_log", montaje.Token, ("vault", "alfa"));
                Assert.AreEqual("not-found", log);
                var lint = await OkAsync(cliente, "run_lint", montaje.Token, ("vault", "alfa"));
                Assert.AreEqual(commit, lint.GetProperty("commit").GetString());
                await OkAsync(cliente, "get_lint_findings", montaje.Token, ("vaults", new[] { "alfa" }));
                Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "get_lint_findings", montaje.Token,
                    ("severities", new[] { "fatal" })));

                var salida = new StringWriter();
                Assert.AreEqual(0, await AdapterProgram.CheckAsync(local.Configuracion(Url(app)), salida, _ => null,
                    montaje.Token), salida.ToString());
                Assert.Contains("Token aceptado", salida.ToString());
            }

            await using (var intruso = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)) with { Token = "sbk_falso" },
                             montaje.Token))
            {
                Assert.AreEqual("unauthorized", await FalloAsync(intruso.Cliente, "list_vaults", montaje.Token));
            }
            var rechazo = new StringWriter();
            File.WriteAllText(local.Token, "sbk_falso");
            Assert.AreEqual(1, await AdapterProgram.CheckAsync(local.Configuracion(Url(app)), rechazo, _ => null,
                montaje.Token));
            Assert.Contains("[FALLO] Token", rechazo.ToString());

            var url = Url(app);
            await using var huerfano = await ClienteMcp.AbrirAsync(local.Opciones(url), montaje.Token);
            await OkAsync(huerfano.Cliente, "list_vaults", montaje.Token);
            await app.StopAsync();
            await app.DisposeAsync();
            Assert.AreEqual("service-unavailable", await FalloAsync(huerfano.Cliente, "list_vaults", montaje.Token));
            var caido = new StringWriter();
            Assert.AreEqual(1, await AdapterProgram.CheckAsync(local.Configuracion(url), caido, _ => null, montaje.Token));
            Assert.Contains("[FALLO] Conexión", caido.ToString());
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    [Description("AC1-04, MCP-029, MCP-030, LINT-024: el recorrido del prompt lint, del alcance al cierre, y el hallazgo que se desactualiza y se resuelve")]
    public async Task Mcp_LintSemantico_RegistraResuelveYDesactualizaHallazgos()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            var cliente = mcp.Cliente;
            var prompt = await cliente.GetPromptAsync("lint", Args(("vault", "alfa")), cancellationToken: montaje.Token);
            var texto = Texto(prompt.Messages.Single().Content);
            Assert.Contains("get_semantic_lint_scope", texto);
            Assert.Contains("close_semantic_lint", texto);
            var reglas = await OkAsync(cliente, "get_instructions", montaje.Token, ("vault", "alfa"));
            Assert.Contains("citation-mismatch", reglas.GetRawText(), "Las instrucciones llevan el catálogo semántico.");

            var creada = await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"), ("base", montaje.ShaA),
                ("content", Derivada("Hecho", "Texto del agente.")));
            await montaje.EsperarSanosAsync(creada.GetProperty("commit").GetString()!);
            var alcance = await OkAsync(cliente, "get_semantic_lint_scope", montaje.Token, ("vault", "alfa"));
            Assert.IsTrue(alcance.GetProperty("full_vault").GetBoolean());
            var version = alcance.GetProperty("commit").GetString()!;
            object Hallazgo(string regla, string? severidad = null) => new
            {
                rule = regla, severity = severidad, pages = new[] { "hecho" }, message = "No coincide con la fuente.",
                evidence = new[] { new { @ref = "hecho", text = "Un fragmento." } }
            };
            var registro = await OkAsync(cliente, "report_lint_findings", montaje.Token, ("vault", "alfa"), ("commit", version),
                ("findings", new[] { Hallazgo("citation-mismatch"), Hallazgo("inventada"), Hallazgo("contradiction", "error") }));
            var id = registro.GetProperty("stored").EnumerateArray().Single().GetProperty("id").GetString()!;
            CollectionAssert.AreEqual(new[] { 1, 2 }, registro.GetProperty("rejected").EnumerateArray()
                .Select(item => item.GetProperty("position").GetInt32()).ToArray());
            Assert.IsTrue((await OkAsync(cliente, "close_semantic_lint", montaje.Token, ("vault", "alfa"), ("commit", version),
                ("scope", "default"))).GetProperty("reference_updated").GetBoolean());
            Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "close_semantic_lint", montaje.Token, ("vault", "alfa"),
                ("commit", new string('0', 40)), ("scope", "default")));

            Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "report_lint_findings", montaje.Token, ("vault", "alfa"),
                ("commit", version), ("findings", new object[] { new { rule = "contradiction", pages = new string?[] { null }, message = "x", evidence = Array.Empty<object>() } })));

            async Task<JsonElement> SemanticoAsync() => (await OkAsync(cliente, "get_lint_findings", montaje.Token, ("kind", "semantic")))
                .GetProperty("findings").EnumerateArray().Single();
            var hallazgo = await SemanticoAsync();
            Assert.AreEqual((id, "open", false), (hallazgo.GetProperty("id").GetString(), hallazgo.GetProperty("state").GetString(),
                hallazgo.GetProperty("outdated").GetBoolean()));

            var escrita = await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"), ("base", version), ("slug", "hecho"),
                ("content", Derivada("Hecho", "Texto corregido.")));
            await montaje.EsperarSanosAsync(escrita.GetProperty("commit").GetString()!);
            Assert.IsTrue((await SemanticoAsync()).GetProperty("outdated").GetBoolean());
            var leida = await OkAsync(cliente, "read_page", montaje.Token, ("vault", "alfa"), ("slug", "hecho"));
            Assert.IsFalse(leida.GetProperty("reviewed").GetBoolean(), "Lo que escribe un agente queda sin revisar (FM-021).");
            alcance = await OkAsync(cliente, "get_semantic_lint_scope", montaje.Token, ("vault", "alfa"));
            Assert.AreEqual(version, alcance.GetProperty("since_commit").GetString());
            Assert.AreEqual("hecho", alcance.GetProperty("pages").EnumerateArray()
                .Single(page => page.GetProperty("reason").GetString() == "changed").GetProperty("ref").GetString());

            for (var vez = 0; vez < 2; vez++)
            {
                Assert.AreEqual("resolved", (await OkAsync(cliente, "resolve_lint_finding", montaje.Token, ("id", id))).GetProperty("state").GetString());
            }
            Assert.AreEqual(0, (await OkAsync(cliente, "get_lint_findings", montaje.Token, ("kind", "semantic"))).GetProperty("findings").GetArrayLength());
            Assert.AreEqual("not-found", await FalloAsync(cliente, "resolve_lint_finding", montaje.Token, ("id", "no-existe")));
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task Mcp_WritePage_FrontmatterNoCanonico_ConfirmaBytesCanonicosIgualesALaWebAlCrearYModificar()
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
            var web = PaginasWeb(montaje);

            var esperadoWeb = web.PrepareCreate("wiki", NoCanonica, PageAuthor.Agent);
            var creada = await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"), ("base", montaje.ShaA),
                ("content", NoCanonica));
            var commit = creada.GetProperty("commit").GetString()!;
            var bytes = await BytesAsync(montaje, commit, "alfa/wiki/titulo-canonico.md");
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(Canonica), bytes);
            CollectionAssert.AreEqual(esperadoWeb.Write!.Utf8.ToArray(), bytes, "MCP debe escribir lo mismo que la web.");

            await montaje.EsperarSanosAsync(commit);
            web = PaginasWeb(montaje);
            esperadoWeb = web.PrepareUpdate("wiki/titulo-canonico.md", NoCanonicaModificada, PageAuthor.Agent);
            var modificada = await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"), ("base", commit),
                ("slug", "titulo-canonico"), ("content", NoCanonicaModificada));
            bytes = await BytesAsync(montaje, modificada.GetProperty("commit").GetString()!, "alfa/wiki/titulo-canonico.md");
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(CanonicaModificada), bytes);
            CollectionAssert.AreEqual(esperadoWeb.Write!.Utf8.ToArray(), bytes, "MCP debe escribir lo mismo que la web.");

            Assert.AreEqual("validation-failed", await FalloAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"),
                ("base", montaje.ShaA), ("content", "---\ntype: concept\ntitle: Rara\nbased_on: [muestra]\nclave_desconocida: x\n---\nTexto\n")));
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task Mcp_Escrituras_RepitenPorRequestIdSinSegundoCommitYNoGuardanLosRechazos()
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
            (string, object?)[] escritura = [("vault", "alfa"), ("base", montaje.ShaA),
                ("content", Derivada("Otra", Despues)), ("request_id", "escritura-1")];
            var primera = await OkAsync(cliente, "write_page", montaje.Token, escritura);
            Assert.AreEqual("committed", primera.GetProperty("outcome").GetString());
            var commit = primera.GetProperty("commit").GetString()!;
            Assert.IsTrue(primera.GetProperty("published").ValueKind is JsonValueKind.True or JsonValueKind.False);
            var repetida = await OkAsync(cliente, "write_page", montaje.Token, escritura);
            Assert.AreEqual(commit, repetida.GetProperty("commit").GetString());
            Assert.AreEqual("otra", repetida.GetProperty("slug").GetString());
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            (string, object?)[] choque = [("vault", "alfa"), ("base", montaje.ShaA),             ("content", Derivada("Otra", "choque")),
                            ("slug", "otra"), ("request_id", "choque-1")];
            var conflicto = await OkAsync(cliente, "write_page", montaje.Token, choque);
            Assert.AreEqual("conflict", conflicto.GetProperty("outcome").GetString());
            var id = conflicto.GetProperty("conflict").GetString()!;
            var conflictoRepetido = await OkAsync(cliente, "write_page", montaje.Token, choque);
            Assert.AreEqual(id, conflictoRepetido.GetProperty("conflict").GetString());
            Assert.HasCount(1, Estado(await montaje.Host.StatusAsync(montaje.Token), RepoA).Sync!.OpenConflicts);
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            Assert.AreEqual("validation-failed", await FalloAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"),
                ("base", commit), ("content", "sin frontmatter"), ("request_id", "rechazada")));
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
            var corregida = await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"), ("base", commit),
                ("content", Derivada("Corregida", "Ya válida.")), ("request_id", "rechazada"));
            commit = corregida.GetProperty("commit").GetString()!;
            Assert.AreEqual("corregida", corregida.GetProperty("slug").GetString());
            Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"),
                ("base", commit), ("content", Pagina("x")), ("request_id", new string('x', 65))));

            (string, object?)[] paralela = [("vault", "alfa"), ("base", commit),
                ("content", Derivada("Paralela", "Una sola vez.")), ("request_id", "paralela")];
            var respuestas = await Task.WhenAll(Enumerable.Range(0, 4)
                .Select(_ => OkAsync(cliente, "write_page", montaje.Token, paralela)));
            var unico = respuestas.Select(item => item.GetProperty("commit").GetString()).Distinct().Single()!;
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", $"{unico}^"));
            Assert.AreEqual(unico, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            using var http = Cliente(app);
            using var perdida = await http.PostAsJsonAsync("/api/v1/ops/write_page", new Dictionary<string, object>
            {
                ["vault"] = "alfa", ["base"] = unico, ["content"] = Derivada("Perdida", "Respuesta perdida."),
                ["request_id"] = "perdida"
            }, montaje.Token);
            var original = (await perdida.Content.ReadFromJsonAsync<JsonElement>(montaje.Token)).GetProperty("commit").GetString();
            var recuperada = await OkAsync(cliente, "write_page", montaje.Token, ("vault", "alfa"), ("base", unico),
                ("content", Derivada("Perdida", "Respuesta perdida.")), ("request_id", "perdida"));
            Assert.AreEqual(original, recuperada.GetProperty("commit").GetString());
            Assert.AreEqual("perdida", recuperada.GetProperty("slug").GetString());
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task Mcp_FuentesIngestYArchivo_EscribenPorElServicioYRepitenElCommitRegistrado()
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
            var registro = await OkAsync(cliente, "register_source", montaje.Token, ("vault", "alfa"),
                ("content_text", "# Nota\n\nTexto de la fuente.\n"), ("original_name", "nota.md"), ("request_id", "fuente"));
            var cita = registro.GetProperty("cite_key").GetString()!;
            var registrada = registro.GetProperty("commit").GetString()!;
            var registroRepetido = await OkAsync(cliente, "register_source", montaje.Token, ("vault", "alfa"),
                ("content_text", "# Nota\n\nTexto de la fuente.\n"), ("original_name", "nota.md"), ("request_id", "fuente"));
            Assert.AreEqual(registrada, registroRepetido.GetProperty("commit").GetString());
            Assert.AreEqual(cita, registroRepetido.GetProperty("cite_key").GetString());
            Assert.AreEqual(registrada, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            var figura = local.Fichero("figura.txt", "figura"u8.ToArray());
            (string, object?)[] ingest = [("vault", "alfa"), ("base", registrada), ("source", cita),
                ("summary", "Notas de campo"), ("request_id", "ingest"), ("changes", new object[]
                {
                    new Dictionary<string, object> { ["action"] = "write_page", ["path"] = "wiki/nota-de-campo.md",
                        ["content"] = Source(cita) },
                    new Dictionary<string, object> { ["action"] = "add_asset", ["path"] = "raw/assets/figura.txt",
                        ["file_path"] = figura }
                })];
            var ingerido = await OkAsync(cliente, "submit_ingest", montaje.Token, ingest);
            var commitIngest = ingerido.GetProperty("commit").GetString()!;
            Assert.AreEqual("figura", await montaje.BlobAsync(RepoA, commitIngest, Asset));
            Assert.AreEqual(commitIngest,
                (await OkAsync(cliente, "submit_ingest", montaje.Token, ingest)).GetProperty("commit").GetString());
            Assert.AreEqual(commitIngest, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
            var log = await OkAsync(cliente, "get_log", montaje.Token, ("vault", "alfa"), ("operations", new[] { "ingest" }));
            var entrada = log.GetProperty("entries").EnumerateArray().Single();
            Assert.AreEqual(commitIngest, entrada.GetProperty("commit").GetString());
            Assert.AreEqual("Nota de campo", entrada.GetProperty("title").GetString());
            Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "submit_ingest", montaje.Token, ("vault", "alfa"),
                ("base", commitIngest), ("source", cita), ("changes", new object[]
                {
                    new Dictionary<string, object> { ["action"] = "write_page", ["path"] = "wiki/x.md", ["file_path"] = figura }
                })));

            var archivada = await OkAsync(cliente, "archive_answer", montaje.Token, ("vault", "alfa"), ("base", commitIngest),
                ("question", "¿Qué dice la nota?"), ("changes", new object[]
                {
                    new Dictionary<string, object> { ["action"] = "write_page", ["path"] = "wiki/respuesta.md",
                        ["content"] = DerivedFixture.Note("Respuesta", $"Según [@{cita}].", "based_on: [nota-de-campo]\n",
                            "synthesis") }
                }));
            Assert.AreEqual("respuesta", archivada.GetProperty("answer").GetString());
            Assert.AreEqual("validation-failed", await FalloAsync(cliente, "archive_answer", montaje.Token,
                ("vault", "alfa"), ("base", archivada.GetProperty("commit").GetString()), ("question", "¿Sin base?"),
                ("changes", new object[]
                {
                    new Dictionary<string, object> { ["action"] = "write_page", ["path"] = "wiki/sin-base.md",
                        ["content"] = DerivedFixture.Note("Sin base", "Sin fundamento.", type: "synthesis") }
                })));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task Mcp_FicherosLocales_RespetanLasCarpetasPermitidasYTransfierenSinCopiasParciales()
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
            var contenido = "# Fuente local\n\nTexto con un kiwi.\n"u8.ToArray();
            var fichero = local.Fichero("fuente-local.md", contenido);
            var oculto = Directory.CreateDirectory(Path.Combine(local.Lectura, ".oculta")).FullName;
            File.WriteAllBytes(Path.Combine(oculto, "f.md"), contenido);
            var fuera = Path.Combine(local.Raiz, "fuera.md");
            File.WriteAllBytes(fuera, contenido);
            foreach (var ruta in new[] { "fuente-local.md", Path.Combine(oculto, "f.md"), local.Token, fuera,
                         Path.Combine(local.Lectura, "no-existe.md") })
            {
                Assert.AreEqual("local-file-error", await FalloAsync(cliente, "register_source", montaje.Token,
                    ("vault", "alfa"), ("file_path", ruta)), ruta);
            }
            Assert.AreEqual("invalid-arguments", await FalloAsync(cliente, "register_source", montaje.Token,
                ("vault", "alfa"), ("file_path", fichero), ("content_text", "doble")));
            Assert.AreEqual(montaje.ShaA, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            var registro = await OkAsync(cliente, "register_source", montaje.Token, ("vault", "alfa"), ("file_path", fichero),
                ("note", "Desde el disco local"));
            var cita = registro.GetProperty("cite_key").GetString()!;
            Assert.AreEqual(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(contenido)),
                registro.GetProperty("sha256").GetString());
            var fuentes = await OkAsync(cliente, "list_sources", montaje.Token, ("vaults", new[] { "alfa" }), ("pending", true));
            Assert.AreEqual(cita, fuentes.GetProperty("sources").EnumerateArray().Single().GetProperty("cite_key").GetString());
            var texto = await OkAsync(cliente, "read_source_text", montaje.Token, ("vault", "alfa"), ("cite_key", cita));
            Assert.Contains("kiwi", texto.GetProperty("parts").GetRawText());

            var bloque = await cliente.CallToolAsync("get_source_file", Args(("vault", "alfa"), ("cite_key", cita)),
                cancellationToken: montaje.Token);
            Assert.AreNotEqual(true, bloque.IsError);
            var recurso = (EmbeddedResourceBlock)bloque.Content.Single();
            CollectionAssert.AreEqual(contenido, ((BlobResourceContents)recurso.Resource).DecodedData.ToArray());

            var destino = Path.Combine(local.Escritura, "copia.md");
            var guardado = await OkAsync(cliente, "get_source_file", montaje.Token, ("vault", "alfa"), ("cite_key", cita),
                ("save_to", destino));
            Assert.AreEqual(destino, guardado.GetProperty("saved_to").GetString());
            CollectionAssert.AreEqual(contenido, File.ReadAllBytes(destino));
            foreach (var ruta in new[] { destino, Path.Combine(local.Lectura, "otra.md"), "relativa.md" })
            {
                Assert.AreEqual("local-file-error", await FalloAsync(cliente, "get_source_file", montaje.Token,
                    ("vault", "alfa"), ("cite_key", cita), ("save_to", ruta)), ruta);
            }
            Assert.IsFalse(File.Exists(Path.Combine(local.Lectura, "otra.md")));

            var grande = local.Fichero("grande.bin", new byte[montaje.Opciones.SourceInlineBytes + 1]);
            var pesada = await OkAsync(cliente, "register_source", montaje.Token, ("vault", "alfa"), ("file_path", grande));
            var citaPesada = pesada.GetProperty("cite_key").GetString()!;
            Assert.AreEqual("too-large", await FalloAsync(cliente, "get_source_file", montaje.Token, ("vault", "alfa"),
                ("cite_key", citaPesada)));
            var copiaPesada = Path.Combine(local.Escritura, "grande.bin");
            await OkAsync(cliente, "get_source_file", montaje.Token, ("vault", "alfa"), ("cite_key", citaPesada),
                ("save_to", copiaPesada));
            Assert.AreEqual(montaje.Opciones.SourceInlineBytes + 1, new FileInfo(copiaPesada).Length);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task Mcp_RemotoDesconectadoYReinicio_ConfirmaSinPublicarYRepiteElRecibidoTrasReiniciar()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        using var local = new CarpetaLocal();
        var remoto = montaje.Remoto(RepoA);
        var apartado = remoto + ".desconectado";
        var app = await ApiAsync(montaje);
        (string, object?)[] escritura = [("vault", "alfa"), ("base", montaje.ShaA),         ("content", Derivada("Otra", Despues)),
                    ("request_id", "sin-remoto")];
        string commit;
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            await MoverAsync(remoto, apartado, montaje.Token);
            var escrita = await OkAsync(mcp.Cliente, "write_page", montaje.Token, escritura);
            commit = escrita.GetProperty("commit").GetString()!;
            Assert.AreEqual("committed", escrita.GetProperty("outcome").GetString());
            Assert.IsFalse(escrita.GetProperty("published").GetBoolean());
            await MoverAsync(apartado, remoto, montaje.Token);
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }

        await montaje.CerrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(commit);
        app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            var repetida = await OkAsync(mcp.Cliente, "write_page", montaje.Token, escritura);
            Assert.AreEqual(commit, repetida.GetProperty("commit").GetString());
            for (var intento = 0; !repetida.GetProperty("published").GetBoolean(); intento++)
            {
                Assert.IsLessThan(100, intento, "La escritura no llegó a publicarse tras reconectar el remoto.");
                montaje.Reloj.Avanzar(Intervalo);
                await Task.Delay(100, montaje.Token);
                repetida = await OkAsync(mcp.Cliente, "write_page", montaje.Token, escritura);
                Assert.AreEqual(commit, repetida.GetProperty("commit").GetString());
            }
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
            Assert.AreEqual(commit, await montaje.GitRemotoAsync(RepoA, "rev-parse", "refs/heads/main"));
            Assert.AreEqual(montaje.ShaA, await montaje.GitClonAsync(RepoA, "rev-parse", $"{commit}^"));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task Mcp_EjecutableStdio_AtiendeAlClienteConLaConfiguracionDelPropietario()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            var ejecutable = Path.Combine(AppContext.BaseDirectory, "sbrain-mcp.dll");
            await using var cliente = await McpClient.CreateAsync(new StdioClientTransport(new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = [ejecutable, "--config", local.Configuracion(Url(app))],
                Name = "sbrain-mcp"
            }, NullLoggerFactory.Instance), cancellationToken: montaje.Token);
            Assert.AreEqual("s-brain", cliente.ServerInfo.Name);
            Assert.HasCount(Herramientas.Length, await cliente.ListToolsAsync(cancellationToken: montaje.Token));
            var vaults = await OkAsync(cliente, "list_vaults", montaje.Token);
            Assert.HasCount(2, vaults.GetProperty("vaults").EnumerateArray().ToArray());
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private static async Task MoverAsync(string origen, string destino, CancellationToken token)
    {
        for (var intento = 0; ; intento++)
        {
            try
            {
                Directory.Move(origen, destino);
                return;
            }
            catch (IOException) when (intento < 50)
            {
                await Task.Delay(100, token);
            }
        }
    }

    private static Uri Url(WebApplication app) => new(app.Services.GetRequiredService<IServer>().Features
        .Get<IServerAddressesFeature>()!.Addresses.Single());

    private static Dictionary<string, object?> Args(params (string Nombre, object? Valor)[] pares) =>
        pares.ToDictionary(par => par.Nombre, par => (object?)JsonSerializer.SerializeToElement(par.Valor));

    private static string Derivada(string titulo, string texto) =>
        DerivedFixture.Note(titulo, texto, "based_on: [muestra]\n");

    private static string Texto(ContentBlock bloque) => ((TextContentBlock)bloque).Text;

    private static async Task<JsonElement> OkAsync(McpClient cliente, string herramienta, CancellationToken token,
        params (string Nombre, object? Valor)[] argumentos)
    {
        var resultado = await cliente.CallToolAsync(herramienta, Args(argumentos), cancellationToken: token);
        Assert.AreNotEqual(true, resultado.IsError, $"{herramienta}: {Texto(resultado.Content.Single())}");
        var estructurado = resultado.StructuredContent!.Value;
        Assert.AreEqual(estructurado.GetRawText(), JsonDocument.Parse(Texto(resultado.Content.Single())).RootElement.GetRawText());
        return estructurado;
    }

    private static async Task<string> FalloAsync(McpClient cliente, string herramienta, CancellationToken token,
        params (string Nombre, object? Valor)[] argumentos)
    {
        var resultado = await cliente.CallToolAsync(herramienta, Args(argumentos), cancellationToken: token);
        Assert.IsTrue(resultado.IsError, $"{herramienta}: {Texto(resultado.Content.Single())}");
        var error = resultado.StructuredContent!.Value.GetProperty("error");
        Assert.IsFalse(string.IsNullOrEmpty(error.GetProperty("message").GetString()));
        return error.GetProperty("code").GetString()!;
    }

    /// <summary>Carpetas del propietario: lectura y escritura permitidas, fichero del token y configuración.</summary>
    private sealed class CarpetaLocal : IDisposable
    {
        internal string Raiz { get; } = Directory.CreateTempSubdirectory("sbrain-mcp-").FullName;
        internal string Lectura => Path.Combine(Raiz, "lectura");
        internal string Escritura => Path.Combine(Raiz, "escritura");
        internal string Token => Path.Combine(Lectura, "token");

        internal CarpetaLocal()
        {
            Directory.CreateDirectory(Lectura);
            Directory.CreateDirectory(Escritura);
            File.WriteAllText(Token, TokenApi);
        }

        internal AdapterOptions Opciones(Uri url) =>
            new(url, TokenApi, Token, null, true, [Lectura], [Escritura], "error");

        internal string Configuracion(Uri url)
        {
            var ruta = Path.Combine(Raiz, "mcp.yaml");
            File.WriteAllText(ruta, $"service_url: \"{url}\"\nallow_http: true\ntoken_file: \"{Token.Replace("\\", "/")}\"\n");
            return ruta;
        }

        internal string Fichero(string nombre, byte[] contenido)
        {
            var ruta = Path.Combine(Lectura, nombre);
            File.WriteAllBytes(ruta, contenido);
            return ruta;
        }

        public void Dispose() => Directory.Delete(Raiz, recursive: true);
    }

    /// <summary>El adaptador real servido por un transporte de flujos, con un cliente MCP del SDK oficial al otro lado.</summary>
    private sealed class ClienteMcp : IAsyncDisposable
    {
        private readonly Pipe _entrada = new();
        private readonly Pipe _salida = new();
        private readonly CancellationTokenSource _parada = new();
        private HttpClient? _http;
        private McpServer? _servidor;
        private Task? _ejecucion;

        internal McpClient Cliente { get; private set; } = null!;

        internal static async Task<ClienteMcp> AbrirAsync(AdapterOptions opciones, CancellationToken token)
        {
            var resultado = new ClienteMcp();
            resultado._http = ServiceClient.Configure(new HttpClient(), opciones);
            var adaptador = new McpAdapter(new ServiceClient(resultado._http), new LocalFiles(opciones),
                new AdapterLog(TextWriter.Null, "error"));
            var (_, version) = await adaptador.CheckServiceAsync(token);
            resultado._servidor = McpServer.Create(
                new StreamServerTransport(resultado._entrada.Reader.AsStream(), resultado._salida.Writer.AsStream(),
                    "s-brain", NullLoggerFactory.Instance),
                adaptador.CreateOptions(McpAdapter.Instructions(version)), NullLoggerFactory.Instance);
            resultado._ejecucion = resultado._servidor.RunAsync(resultado._parada.Token);
            resultado.Cliente = await McpClient.CreateAsync(new StreamClientTransport(resultado._entrada.Writer.AsStream(),
                resultado._salida.Reader.AsStream(), NullLoggerFactory.Instance), cancellationToken: token);
            return resultado;
        }

        public async ValueTask DisposeAsync()
        {
            if (Cliente is not null)
            {
                await Cliente.DisposeAsync();
            }
            await _parada.CancelAsync();
            try
            {
                await (_ejecucion ?? Task.CompletedTask);
            }
            catch (OperationCanceledException)
            {
            }
            if (_servidor is not null)
            {
                await _servidor.DisposeAsync();
            }
            _http?.Dispose();
            _parada.Dispose();
        }
    }
}
