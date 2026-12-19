using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SBrain.Service;

namespace SBrain.Vault.Tests;

// Ingest supervisado y archivado de respuestas (#18) sobre el host real con Git, remotos y SQLite temporales.
public sealed partial class VaultInstallationTests
{
    private const string Fecha = "2025-01-01";
    private const string PaginaSource = "alfa/wiki/nota-de-campo.md";
    private const string PaginaKiwi = "alfa/wiki/kiwi.md";
    private const string Asset = "alfa/raw/assets/figura.txt";

    [TestMethod]
    public async Task SubmitIngest_Valido_ConfirmaUnCommitConPaginasIndiceYLogYDejaDeEstarPendiente()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        Assert.IsTrue(await PendienteAsync(montaje, cita));

        var escrita = await montaje.Host.WriteAsync(RepoA, Ingest(montaje, registro, cita,
            Cambio("wiki/nota-de-campo.md", Source(cita)), Cambio("wiki/kiwi.md", Kiwi(cita)),
            new VaultChange(VaultChangeAction.AddAsset, "raw/assets/figura.txt", "figura"u8.ToArray())), montaje.Token);
        var inmediata = montaje.Host.Search(new("kiwi", Vaults: ["alfa"]));

        Confirmada(escrita);
        Assert.AreEqual(registro, await montaje.GitClonAsync(RepoA, "rev-parse", $"{escrita.Revision}^"));
        CollectionAssert.AreEquivalent(new[] { "alfa/index.md", "alfa/log.md", PaginaKiwi, PaginaSource, Asset },
            await CambiadosAsync(montaje, escrita.Revision));
        var log = await montaje.BlobAsync(RepoA, escrita.Revision, "alfa/log.md");
        StringAssert.Contains(log, $"## [{Fecha}] ingest | Nota de campo");
        StringAssert.Contains(log, $"source: {cita}");
        StringAssert.Contains(log, "created: kiwi, nota-de-campo");
        StringAssert.Contains(log, "assets: figura.txt");
        StringAssert.Contains(await montaje.BlobAsync(RepoA, escrita.Revision, "alfa/index.md"), "kiwi");
        var mensaje = await montaje.GitClonAsync(RepoA, "show", "-s", "--format=%B", escrita.Revision);
        StringAssert.Contains(mensaje, $"S-Brain-Source: {cita}");
        Assert.IsNull(inmediata.Error, inmediata.Error?.Code);
        Assert.AreEqual("wiki/kiwi.md", inmediata.Results.Single().Path);
        Assert.IsFalse(await PendienteAsync(montaje, cita));
    }

    [TestMethod]
    public async Task SubmitIngest_ConjuntoInvalido_AcumulaErroresSinCommitNiConflictoAunqueChoque()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        var otra = await montaje.Host.WriteAsync(RepoA, Escritura(registro, Pagina(Despues)), montaje.Token);
        Confirmada(otra);

        var escrita = await montaje.Host.WriteAsync(RepoA, Ingest(montaje, registro, cita,
            Cambio("wiki/muestra.md", Pagina("choque")), Cambio("wiki/kiwi.md", DerivedFixture.Note("Kiwi", "Sin cita.")),
            Cambio("wiki/Mal Nombre.md", Kiwi(cita)),
            new VaultChange(VaultChangeAction.AddAsset, "raw/assets/figura.txt", "figura"u8.ToArray())), montaje.Token);

        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, escrita.Outcome);
        var errores = escrita.Errors!;
        Assert.IsTrue(errores.Any(error => error.Contains("ING-023", StringComparison.Ordinal)), string.Join("; ", errores));
        Assert.IsTrue(errores.Any(error => error.Contains("ING-024", StringComparison.Ordinal)), string.Join("; ", errores));
        Assert.IsTrue(errores.Any(error => error.Contains("Mal Nombre", StringComparison.Ordinal)), string.Join("; ", errores));
        Assert.AreEqual(otra.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
        Assert.IsEmpty(Estado(await montaje.Host.StatusAsync(montaje.Token), RepoA).Sync!.OpenConflicts);
        Assert.IsTrue(await PendienteAsync(montaje, cita));
    }

    [TestMethod]
    public async Task SubmitIngest_BaseSuperadaSinChoque_ConfirmaSobreLaCabeza()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        var otra = await montaje.Host.WriteAsync(RepoA, Escritura(registro, Pagina(Despues)), montaje.Token);
        Confirmada(otra);

        var escrita = await montaje.Host.WriteAsync(RepoA, Ingest(montaje, registro, cita,
            Cambio("wiki/nota-de-campo.md", Source(cita)), Cambio("wiki/kiwi.md", Kiwi(cita))), montaje.Token);

        Confirmada(escrita);
        Assert.AreEqual(otra.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", $"{escrita.Revision}^"));
        Assert.AreEqual(Pagina(Despues), await montaje.BlobAsync(RepoA, escrita.Revision, PathA));
        CollectionAssert.AreEquivalent(new[] { "alfa/index.md", "alfa/log.md", PaginaKiwi, PaginaSource },
            await CambiadosAsync(montaje, escrita.Revision));
    }

    [TestMethod]
    public async Task SubmitIngest_Choque_GuardaTodoElConjuntoYRevalidaLaResolucion()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        var otra = await montaje.Host.WriteAsync(RepoA, Escritura(registro, Pagina(Despues)), montaje.Token);
        Confirmada(otra);
        var entrante = DerivedFixture.Note("Muestra", $"Ampliada con [@{cita}].", $"sources: [{cita}]\n");

        var escrita = await montaje.Host.WriteAsync(RepoA, Ingest(montaje, registro, cita,
            Cambio("wiki/nota-de-campo.md", Source(cita)), Cambio("wiki/kiwi.md", Kiwi(cita)),
            Cambio("wiki/muestra.md", entrante)), montaje.Token);

        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, escrita.Outcome, string.Join("; ", escrita.Errors ?? []));
        Assert.AreEqual(otra.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
        var ficheros = escrita.Files!.Select(file => file.Path).ToArray();
        CollectionAssert.IsSubsetOf(new[] { PathA, PaginaKiwi, PaginaSource }, ficheros);
        Assert.AreEqual(PathA, escrita.Files!.Single(file => file.Collides).Path);
        var id = escrita.ConflictId!;
        CollectionAssert.AreEqual(new[] { id }, Estado(await montaje.Host.StatusAsync(montaje.Token), RepoA).Sync!
            .OpenConflicts.ToArray());

        var invalida = await montaje.Host.ResolveAsync(RepoA, id, otra.Revision,
            [new(PathA, VaultSyncChoiceKind.Edited, "sin frontmatter\n"u8.ToArray())], false, montaje.Token);
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, invalida.Outcome);
        Assert.AreEqual(otra.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

        var resuelta = await montaje.Host.ResolveAsync(RepoA, id, otra.Revision,
            [new(PathA, VaultSyncChoiceKind.Incoming)], false, montaje.Token);
        Confirmada(resuelta);
        Assert.AreEqual(otra.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", $"{resuelta.Revision}^"));
        Assert.AreEqual(entrante, await montaje.BlobAsync(RepoA, resuelta.Revision, PathA));
        CollectionAssert.AreEquivalent(new[] { "alfa/index.md", "alfa/log.md", PathA, PaginaKiwi, PaginaSource },
            await CambiadosAsync(montaje, resuelta.Revision));
        Assert.IsFalse(await PendienteAsync(montaje, cita));
    }

    [TestMethod]
    public async Task SubmitIngest_IndiceBloqueado_ConservaElCommitYDevuelveIndiceNoDisponibleHastaReparar()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        await montaje.Reloj.EsperarTemporizadoresAsync(Intervalo, Intervalo, 1, montaje.Token);
        var (cita, registro) = await RegistrarAsync(montaje);
        var indice = Path.Combine(montaje.Clon(RepoA), "alfa", ".kb", "search.db");
        File.Delete(indice);
        Directory.CreateDirectory(indice);

        var escrita = await montaje.Host.WriteAsync(RepoA, Ingest(montaje, registro, cita,
            Cambio("wiki/nota-de-campo.md", Source(cita)), Cambio("wiki/kiwi.md", Kiwi(cita))), montaje.Token);
        var inmediata = montaje.Host.Search(new("kiwi", Vaults: ["alfa"]));

        Confirmada(escrita);
        Assert.AreEqual(escrita.Revision, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
        Assert.AreEqual("index-unavailable", inmediata.Error?.Code);
        Assert.IsEmpty(inmediata.Results);

        Directory.Delete(indice);
        montaje.Reloj.Avanzar(Intervalo);
        await montaje.EsperarSanosAsync(escrita.Revision);
        var reparada = montaje.Host.Search(new("kiwi", Vaults: ["alfa"]));
        Assert.IsNull(reparada.Error, reparada.Error?.Code);
        Assert.AreEqual("wiki/kiwi.md", reparada.Results.Single().Path);
    }

    [TestMethod]
    public async Task Api_SubmitIngestYArchiveAnswer_EscribenPorRutasRealesYRechazanConjuntosInvalidos()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        await using var app = await ApiAsync(montaje);
        try
        {
            using var client = Cliente(app);

            using var sinBase64 = await client.PostAsJsonAsync("/api/v1/ops/submit_ingest", new
            {
                vault = "alfa", @base = registro, source = cita,
                changes = new[] { new { action = "add_asset", path = "raw/assets/x.txt", content_base64 = "%%" } }
            });
            Assert.AreEqual("invalid-arguments", await CodigoAsync(sinBase64, HttpStatusCode.BadRequest));
            using var sinVault = await client.PostAsJsonAsync("/api/v1/ops/submit_ingest", new
            {
                vault = "gamma", @base = registro, source = cita,
                changes = new[] { new { action = "write_page", path = "wiki/kiwi.md", content = Kiwi(cita) } }
            });
            Assert.AreEqual("vault-not-found", await CodigoAsync(sinVault, HttpStatusCode.NotFound));

            using var ingest = await client.PostAsJsonAsync("/api/v1/ops/submit_ingest", new
            {
                vault = "alfa", @base = registro, source = cita, summary = "Notas de campo",
                changes = new object[]
                {
                    new { action = "write_page", path = "wiki/nota-de-campo.md", content = Source(cita) },
                    new { action = "add_asset", path = "raw/assets/figura.txt",
                        content_base64 = Convert.ToBase64String("figura"u8.ToArray()) }
                }
            });
            Assert.AreEqual(HttpStatusCode.OK, ingest.StatusCode, await ingest.Content.ReadAsStringAsync());
            var ingerido = await ingest.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual("committed", ingerido.GetProperty("outcome").GetString());
            var commit = ingerido.GetProperty("commit").GetString()!;
            Assert.AreEqual(commit, ingerido.GetProperty("version").GetString());
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));
            CollectionAssert.AreEquivalent(new[] { "alfa/index.md", "alfa/log.md", PaginaSource, Asset },
                await CambiadosAsync(montaje, commit));
            StringAssert.Contains(await montaje.GitClonAsync(RepoA, "show", "-s", "--format=%B", commit),
                "S-Brain-Token: prueba");

            using var sinFundamento = await client.PostAsJsonAsync("/api/v1/ops/archive_answer", new
            {
                vault = "alfa", @base = commit, question = "¿Qué dice la nota?",
                changes = new object[]
                {
                    new { action = "write_page", path = "wiki/respuesta.md",
                        content = DerivedFixture.Note("Respuesta", "Sin fundamento.", type: "synthesis") },
                    new { action = "write_page", path = "wiki/otra.md", content = DerivedFixture.Note("Otra", "Nueva.") }
                }
            });
            var rechazo = await sinFundamento.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual(HttpStatusCode.BadRequest, sinFundamento.StatusCode);
            Assert.AreEqual("validation-failed", rechazo.GetProperty("error").GetProperty("code").GetString());
            var detalles = rechazo.GetProperty("error").GetProperty("details").EnumerateArray()
                .Select(item => item.GetString()!).ToArray();
            Assert.IsTrue(detalles.Any(item => item.Contains("QRY-012", StringComparison.Ordinal)), string.Join("; ", detalles));
            Assert.IsTrue(detalles.Any(item => item.Contains("QRY-011", StringComparison.Ordinal)), string.Join("; ", detalles));
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            using var archivo = await client.PostAsJsonAsync("/api/v1/ops/archive_answer", new
            {
                vault = "alfa", @base = commit, question = "¿Qué dice la nota?",
                changes = new[]
                {
                    new { action = "write_page", path = "wiki/respuesta.md", content = DerivedFixture.Note("Respuesta",
                        $"Según [@{cita}].", "based_on: [nota-de-campo]\n", "synthesis") }
                }
            });
            Assert.AreEqual(HttpStatusCode.OK, archivo.StatusCode, await archivo.Content.ReadAsStringAsync());
            var archivada = await archivo.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual("committed", archivada.GetProperty("outcome").GetString());
            Assert.AreEqual("respuesta", archivada.GetProperty("answer").GetString());
            var respuesta = archivada.GetProperty("commit").GetString()!;
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", $"{respuesta}^"));
            CollectionAssert.AreEquivalent(new[] { "alfa/index.md", "alfa/log.md", "alfa/wiki/respuesta.md" },
                await CambiadosAsync(montaje, respuesta));
            var log = await montaje.BlobAsync(RepoA, respuesta, "alfa/log.md");
            StringAssert.Contains(log, $"## [{Fecha}] query | Respuesta");
            StringAssert.Contains(log, "answer: respuesta");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    // #61: FM-022 y VAULT-003 también para las escrituras de agentes (write_page, ingest, archive_answer).
    private const string NoCanonica = "\uFEFF---\r\ntags:\r\n- tema-a\r\n- tema-b\r\ntitle: 'Título canónico'\r\n" +
        "summary: 'Resumen simple'\r\ntype: concept\r\nlang: es\r\nbased_on:\r\n- muestra\r\n---\r\nLínea uno\r\n\r\nLínea dos\r\n";

    private const string Canonica = "---\ntype: concept\ntitle: Título canónico\nsummary: Resumen simple\nlang: es\n" +
        "based_on: [muestra]\ntags: [tema-a, tema-b]\n---\nLínea uno\n\nLínea dos\n";

    private static string NoCanonicaModificada => NoCanonica.Replace("Resumen simple", "Resumen modificado", StringComparison.Ordinal);

    private static string CanonicaModificada => Canonica.Replace("Resumen simple", "Resumen modificado", StringComparison.Ordinal);

    [TestMethod]
    public async Task Api_WritePage_FrontmatterNoCanonico_ConfirmaBytesCanonicosIgualesALaWebAlCrearYModificar()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        await using var app = await ApiAsync(montaje);
        try
        {
            using var client = Cliente(app);
            var web = PaginasWeb(montaje);

            // Crear.
            var esperadoWeb = web.PrepareCreate("wiki", NoCanonica, PageAuthor.Agent);
            using var creada = await client.PostAsJsonAsync("/api/v1/ops/write_page",
                new { vault = "alfa", @base = montaje.ShaA, content = NoCanonica });
            Assert.AreEqual(HttpStatusCode.OK, creada.StatusCode, await creada.Content.ReadAsStringAsync());
            var respuesta = await creada.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual("committed", respuesta.GetProperty("outcome").GetString());
            var commit = respuesta.GetProperty("commit").GetString()!;
            var bytes = await BytesAsync(montaje, commit, "alfa/wiki/titulo-canonico.md");
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(Canonica), bytes);
            CollectionAssert.AreEqual(esperadoWeb.Write!.Utf8.ToArray(), bytes, "La API debe escribir lo mismo que la web.");

            // Modificar una página existente.
            await montaje.EsperarSanosAsync(commit);
            web = PaginasWeb(montaje);
            esperadoWeb = web.PrepareUpdate("wiki/titulo-canonico.md", NoCanonicaModificada, PageAuthor.Agent);
            using var modificada = await client.PostAsJsonAsync("/api/v1/ops/write_page",
                new { vault = "alfa", @base = commit, slug = "titulo-canonico", content = NoCanonicaModificada });
            Assert.AreEqual(HttpStatusCode.OK, modificada.StatusCode, await modificada.Content.ReadAsStringAsync());
            var segundo = (await modificada.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("commit").GetString()!;
            bytes = await BytesAsync(montaje, segundo, "alfa/wiki/titulo-canonico.md");
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(CanonicaModificada), bytes);
            CollectionAssert.AreEqual(esperadoWeb.Write!.Utf8.ToArray(), bytes, "La API debe escribir lo mismo que la web.");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [TestMethod]
    public async Task Api_WritePage_FrontmatterInvalido_SigueRechazandoseSinPerderLaClaveYSinCommit()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        await using var app = await ApiAsync(montaje);
        try
        {
            using var client = Cliente(app);
            const string invalida = "---\ntype: concept\ntitle: Con clave rara\nbased_on: [muestra]\nclave_desconocida: valor\n---\nTexto\n";

            using var rechazada = await client.PostAsJsonAsync("/api/v1/ops/write_page",
                new { vault = "alfa", @base = montaje.ShaA, content = invalida });
            var cuerpo = await rechazada.Content.ReadFromJsonAsync<JsonElement>();
            Assert.AreEqual(HttpStatusCode.BadRequest, rechazada.StatusCode);
            Assert.AreEqual("validation-failed", cuerpo.GetProperty("error").GetProperty("code").GetString());
            var detalles = string.Join("; ", cuerpo.GetProperty("error").GetProperty("details").EnumerateArray()
                .Select(item => item.GetString()));
            StringAssert.Contains(detalles, "clave_desconocida");
            Assert.AreEqual(montaje.ShaA, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            // Control positivo: la misma página sin la clave sobrante se acepta.
            using var valida = await client.PostAsJsonAsync("/api/v1/ops/write_page", new
            {
                vault = "alfa", @base = montaje.ShaA,
                content = invalida.Replace("clave_desconocida: valor\n", "", StringComparison.Ordinal)
            });
            Assert.AreEqual(HttpStatusCode.OK, valida.StatusCode, await valida.Content.ReadAsStringAsync());
        }
        finally
        {
            await app.StopAsync();
        }
    }

    [TestMethod]
    public async Task Api_SubmitIngestYArchiveAnswer_ConfirmanLasPaginasNoCanonicasEnFormaCanonica()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var (cita, registro) = await RegistrarAsync(montaje);
        await using var app = await ApiAsync(montaje);
        try
        {
            using var client = Cliente(app);
            var web = PaginasWeb(montaje);
            var fuente = $"\uFEFF---\r\nsource: {cita}\r\ntags:\r\n- tema-a\r\ntitle: 'Nota de campo'\r\ntype: source\r\n---\r\n" +
                $"Resumen de [@{cita}].\r\n\r\nFin.\r\n";
            var fuenteCanonica = $"---\ntype: source\ntitle: Nota de campo\nsource: {cita}\ntags: [tema-a]\n---\n" +
                $"Resumen de [@{cita}].\n\nFin.\n";
            var webFuente = web.PrepareCreate("wiki", fuente, PageAuthor.Agent, "nota-de-campo");

            using var ingest = await client.PostAsJsonAsync("/api/v1/ops/submit_ingest", new
            {
                vault = "alfa", @base = registro, source = cita, summary = "Notas de campo",
                changes = new[] { new { action = "write_page", path = "wiki/nota-de-campo.md", content = fuente } }
            });
            Assert.AreEqual(HttpStatusCode.OK, ingest.StatusCode, await ingest.Content.ReadAsStringAsync());
            var commit = (await ingest.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("commit").GetString()!;
            var bytes = await BytesAsync(montaje, commit, PaginaSource);
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(fuenteCanonica), bytes);
            CollectionAssert.AreEqual(webFuente.Write!.Utf8.ToArray(), bytes, "El ingest debe escribir lo mismo que la web.");

            var respuesta = $"\uFEFF---\r\nbased_on:\r\n- nota-de-campo\r\ntitle: 'Respuesta'\r\ntype: synthesis\r\n---\r\n" +
                $"Según [@{cita}].\r\n";
            var respuestaCanonica = $"---\ntype: synthesis\ntitle: Respuesta\nbased_on: [nota-de-campo]\n---\nSegún [@{cita}].\n";
            await montaje.EsperarSanosAsync(commit);
            web = PaginasWeb(montaje);
            var webRespuesta = web.PrepareCreate("wiki", respuesta, PageAuthor.Agent, "respuesta");
            using var archivo = await client.PostAsJsonAsync("/api/v1/ops/archive_answer", new
            {
                vault = "alfa", @base = commit, question = "¿Qué dice la nota?",
                changes = new[] { new { action = "write_page", path = "wiki/respuesta.md", content = respuesta } }
            });
            Assert.AreEqual(HttpStatusCode.OK, archivo.StatusCode, await archivo.Content.ReadAsStringAsync());
            var archivado = (await archivo.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("commit").GetString()!;
            bytes = await BytesAsync(montaje, archivado, "alfa/wiki/respuesta.md");
            CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(respuestaCanonica), bytes);
            CollectionAssert.AreEqual(webRespuesta.Write!.Utf8.ToArray(), bytes, "archive_answer debe escribir lo mismo que la web.");
        }
        finally
        {
            await app.StopAsync();
        }
    }

    /// <summary>Editor web sobre el vault «alfa» tal como está ahora en el clon del servicio.</summary>
    private static VaultPages PaginasWeb(Montaje montaje)
    {
        var repositorio = montaje.Host.Repositories.Single(item => item.Id == RepoA);
        return new VaultPages(repositorio.ReadRevision()!.Vaults.Single().Vault, (_, _) => true);
    }

    /// <summary>Bytes exactos del fichero confirmado (sin decodificar, para ver BOM y finales de línea).</summary>
    private static async Task<byte[]> BytesAsync(Montaje montaje, string commit, string ruta)
    {
        var inicio = new System.Diagnostics.ProcessStartInfo("git")
        {
            WorkingDirectory = montaje.Clon(RepoA), UseShellExecute = false, RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argumento in new[] { "--no-pager", "cat-file", "blob", $"{commit}:{ruta}" })
        {
            inicio.ArgumentList.Add(argumento);
        }
        using var proceso = System.Diagnostics.Process.Start(inicio)!;
        using var memoria = new MemoryStream();
        var errores = proceso.StandardError.ReadToEndAsync();
        await proceso.StandardOutput.BaseStream.CopyToAsync(memoria, montaje.Token);
        await proceso.WaitForExitAsync(montaje.Token);
        Assert.AreEqual(0, proceso.ExitCode, await errores);
        return memoria.ToArray();
    }

    private static VaultChange Cambio(string ruta, string contenido) =>
        new(VaultChangeAction.WritePage, ruta, Encoding.UTF8.GetBytes(contenido));

    private static string Source(string cita) =>
        DerivedFixture.Note("Nota de campo", $"Resumen de [@{cita}].", $"source: {cita}\n", "source");

    private static string Kiwi(string cita) => DerivedFixture.Note("Kiwi", $"El kiwi aparece en [@{cita}].", $"sources: [{cita}]\n");

    private static VaultChangeSet Ingest(Montaje montaje, string @base, string cita, params VaultChange[] cambios)
    {
        var repositorio = montaje.Host.Repositories.Single(item => item.Id == RepoA);
        return VaultOperationChanges.Ingest(repositorio.Root, "alfa", repositorio.Writer!.Revision, @base, cita,
            "Notas de campo", cambios, "prueba", DateOnly.Parse(Fecha, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static async Task<(string Cita, string Commit)> RegistrarAsync(Montaje montaje)
    {
        var repositorio = montaje.Host.Repositories.Single(item => item.Id == RepoA);
        var vault = repositorio.ReadRevision()!.Vaults.Single().Vault;
        using var contenido = new MemoryStream("# Nota\n\nTexto de la fuente.\n"u8.ToArray());
        var registro = await repositorio.Writer!.RegisterSourceAsync(vault, new SourceRegistration("nota.md", contenido),
            cancellationToken: montaje.Token);
        Assert.IsEmpty(registro.Errors, string.Join("; ", registro.Errors));
        return (registro.Source!.CiteKey, registro.Commit!);
    }

    private static async Task<bool> PendienteAsync(Montaje montaje, string cita)
    {
        var lint = await montaje.Host.Lint.RequestAsync(montaje.Token);
        Assert.IsNull(lint.Error);
        return lint.Snapshot!.Findings.Any(finding => finding.Vault == "alfa" && finding.Rule == "source-pending" &&
            finding.Path is { } ruta && ruta.Contains(cita, StringComparison.Ordinal));
    }

    private static async Task<string[]> CambiadosAsync(Montaje montaje, string commit) =>
        (await montaje.GitClonAsync(RepoA, "diff-tree", "--no-commit-id", "--name-only", "-r", commit))
        .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static async Task<WebApplication> ApiAsync(Montaje montaje)
    {
        var builder = WebApplication.CreateBuilder([]);
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, 0));
        builder.Services.AddSingleton(montaje.Opciones);
        builder.Services.AddSingleton(montaje.Estado);
        builder.Services.AddSingleton<TimeProvider>(montaje.Reloj);
        builder.Services.AddSingleton(montaje.Host);
        ServiceApi.Add(builder.Services, ServiceVersion.Api);
        var app = builder.Build();
        ServiceApi.Map(app, ServiceVersion.ApiPath, ServiceVersion.Api, ServiceVersion.McpContract);
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
               { DataSource = montaje.Estado.Database, Pooling = false }.ToString()))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "INSERT OR REPLACE INTO api_agents(name, hash, issued_at) VALUES ('prueba', $hash, 0)";
            command.Parameters.AddWithValue("$hash", SHA256.HashData(Encoding.UTF8.GetBytes(TokenApi)));
            Assert.AreEqual(1, command.ExecuteNonQuery());
        }
        await app.StartAsync(montaje.Token);
        return app;
    }

    private static readonly string TokenApi = "sbk_" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));

    private static HttpClient Cliente(WebApplication app)
    {
        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
        var client = new HttpClient { BaseAddress = new Uri(addresses.Addresses.Single()) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TokenApi);
        return client;
    }

    private static async Task<string?> CodigoAsync(HttpResponseMessage respuesta, HttpStatusCode esperado)
    {
        Assert.AreEqual(esperado, respuesta.StatusCode, await respuesta.Content.ReadAsStringAsync());
        return (await respuesta.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetProperty("code").GetString();
    }
}
