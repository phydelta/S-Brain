using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using SBrain.Service;

namespace SBrain.Vault.Tests;

// Reserva de disco (NFR-026, MCP-016): por debajo no se escribe, se sigue leyendo y al recuperar espacio se vuelve a escribir.
public sealed partial class VaultInstallationTests
{
    [TestMethod]
    public async Task Nfr026_ApiYMcpRechazanEscribirSiguenLeyendoYSeRecuperanSinReiniciar()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        await montaje.EsperarLintSinErrorAsync();
        using var local = new CarpetaLocal();
        var app = await ApiAsync(montaje);
        try
        {
            await using var mcp = await ClienteMcp.AbrirAsync(local.Opciones(Url(app)), montaje.Token);
            using var http = Cliente(app);
            var cliente = mcp.Cliente;
            (string, object?)[] previa = [("vault", "alfa"), ("base", montaje.ShaA),
                ("content", Derivada("Previa", Despues)), ("request_id", "previa")];
            var commit = (await OkAsync(cliente, "write_page", montaje.Token, previa)).GetProperty("commit").GetString()!;
            (string, object?)[] fichero = [("vault", "alfa"), ("file_path", local.Fichero("informe.txt", "Informe."u8.ToArray())),
                ("request_id", "fichero")];
            commit = (await OkAsync(cliente, "register_source", montaje.Token, fichero)).GetProperty("commit").GetString()!;
            (string, object?)[] nueva = [("vault", "alfa"), ("base", commit), ("content", Derivada("Nueva", "Con espacio.")),
                ("request_id", "nueva")];
            (string, object?)[] fuente = [("vault", "alfa"), ("original_name", "nota.txt"), ("content_text", "Texto.")];
            object[] cambios = [new { action = "write_page", path = "wiki/x.md", content = Derivada("X", "x") }];

            montaje.DiscoBajo = true;
            Assert.AreEqual("storage-full", await FalloAsync(cliente, "write_page", montaje.Token, nueva));
            Assert.AreEqual("storage-full", await FalloAsync(cliente, "register_source", montaje.Token, fuente));
            Assert.AreEqual("storage-full", await FalloAsync(cliente, "submit_ingest", montaje.Token,
                ("vault", "alfa"), ("base", commit), ("source", "nota"), ("changes", cambios)));
            Assert.AreEqual("storage-full", await FalloAsync(cliente, "archive_answer", montaje.Token,
                ("vault", "alfa"), ("base", commit), ("question", "¿Qué?"), ("changes", cambios)));
            Assert.AreEqual("storage-full", await FalloAsync(cliente, "run_lint", montaje.Token, ("vault", "alfa")));
            using (var directa = await http.PostAsJsonAsync("/api/v1/ops/register_source",
                       new { vault = "alfa", original_name = "nota.txt", content_text = "Texto." }, montaje.Token))
            {
                Assert.AreEqual("storage-full", await CodigoAsync(directa, HttpStatusCode.InsufficientStorage));
            }
            Assert.AreEqual(commit, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

            // Las lecturas siguen, también la del resultado ya confirmado de un request_id.
            var leida = await OkAsync(cliente, "read_page", montaje.Token, ("vault", "alfa"), ("slug", "previa"));
            Assert.Contains(Despues, leida.GetProperty("body").GetString()!);
            Hit(Buscar(montaje, OtroVault, "beta"), "beta");
            await OkAsync(cliente, "get_lint_findings", montaje.Token, ("vaults", new[] { "alfa" }));
            Assert.AreEqual("previa", (await OkAsync(cliente, "write_page", montaje.Token, previa)).GetProperty("slug").GetString());
            Assert.AreEqual(commit,
                (await OkAsync(cliente, "register_source", montaje.Token, fichero)).GetProperty("commit").GetString());

            montaje.DiscoBajo = false;
            Assert.AreEqual("committed",
                (await OkAsync(cliente, "write_page", montaje.Token, nueva)).GetProperty("outcome").GetString());
            await OkAsync(cliente, "register_source", montaje.Token, fuente);
            await OkAsync(cliente, "run_lint", montaje.Token, ("vault", "alfa"));
            var documento = await http.GetFromJsonAsync<JsonElement>("/api/v1/openapi.json", montaje.Token);
            Assert.IsTrue(documento.GetProperty("paths").GetProperty("/api/v1/ops/write_page").GetProperty("post")
                .GetProperty("responses").TryGetProperty("507", out _));
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    [TestMethod]
    public async Task Nfr026_LaWebExplicaElRechazoYNoEscribe()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync(fuentes: true);
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var edicion = new PageEditing(new ServiceContent(montaje.Host, montaje.Opciones), montaje.Host);
        var peticion = new EditorRequest("alfa", "nueva", true, "wiki", Derivada("Nueva", "Texto."), montaje.ShaA);
        var vault = new VaultCreationInput { Repository = RepoA, Name = "gamma" };

        montaje.DiscoBajo = true;
        var guardada = await edicion.SaveAsync(peticion, montaje.Token);
        Assert.AreEqual(EditorSaveOutcome.Failed, guardada.Outcome);
        Assert.AreEqual(VaultInstallation.StorageFull, guardada.Errors!.Single());
        var registrada = await new SourceRegistrar(montaje.Host, montaje.Opciones)
            .RegisterTextAsync("alfa", "nota.txt", "Texto.", null, null, null, montaje.Token);
        Assert.AreEqual(VaultInstallation.StorageFull, registrada.Errors!.Single().Message);
        Assert.AreEqual(VaultInstallation.StorageFull,
            (await new RepositoryDesk(montaje.Host).CreateAsync(vault, montaje.Token)).Error);
        await Assert.ThrowsExactlyAsync<StorageFullException>(() =>
            new ConflictDesk(montaje.Host).ResolveAsync(RepoA, "x", montaje.ShaA, [], false, montaje.Token));
        await Assert.ThrowsExactlyAsync<StorageFullException>(() => montaje.Host.BundlePendingAsync(RepoA, montaje.Token));
        await Assert.ThrowsExactlyAsync<StorageFullException>(() => montaje.Host.AdoptRemoteAsync(RepoA, true, montaje.Token));
        Assert.AreEqual(montaje.ShaA, await montaje.GitClonAsync(RepoA, "rev-parse", "refs/heads/main"));

        montaje.DiscoBajo = false;
        Assert.AreEqual(EditorSaveOutcome.Saved, (await edicion.SaveAsync(peticion, montaje.Token)).Outcome);
        Assert.IsTrue((await new RepositoryDesk(montaje.Host).CreateAsync(vault, montaje.Token)).Created);
    }

    [TestMethod]
    public async Task Nfr026_LaSincronizacionEsperaAQueHayaEspacio()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        var remoto = await montaje.GitRemotoAsync(RepoA, "-c", "user.name=Pruebas", "-c", "user.email=pruebas@example.invalid",
            "commit-tree", "main^{tree}", "-p", "main", "-m", "Cambio remoto");
        await montaje.GitRemotoAsync(RepoA, "update-ref", "refs/heads/main", remoto);

        montaje.DiscoBajo = true;
        var pedida = await new RepositoryDesk(montaje.Host).SynchronizeAsync(RepoA, montaje.Token);
        Assert.IsFalse(pedida.Ok);
        Assert.AreEqual(VaultInstallation.StorageFull, pedida.Error);
        var estado = Estado(await montaje.Host.StatusAsync(montaje.Token), RepoA);
        Assert.AreEqual(VaultInstallation.StorageFull, estado.Sync!.LastError);
        AssertActual(estado, "alfa", montaje.ShaA);

        // Sin pedirlo, en el siguiente intento.
        montaje.DiscoBajo = false;
        await montaje.Reloj.EsperarTemporizadoresAsync(Intervalo, Timeout.InfiniteTimeSpan, 1, montaje.Token);
        montaje.Reloj.Avanzar(Intervalo);
        await montaje.EsperarEstadoAsync(estados => Estado(estados, RepoA) is { Revision: { } revision, Sync.LastError: null } &&
            revision == remoto, "cambio remoto recibido");
    }

    [TestMethod]
    public async Task Nfr026_LaPausaNoAcortaLaEsperaDeUnRemotoQueFalla()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        await montaje.AbrirAsync();
        await montaje.EsperarSanosAsync(montaje.ShaA);
        await MoverAsync(montaje.Remoto(RepoA), montaje.Remoto(RepoA) + ".caido", montaje.Token);
        await montaje.Host.SynchronizeAsync(RepoA, montaje.Token);
        var guardado = await montaje.Host.SynchronizeAsync(RepoA, montaje.Token);
        Assert.AreEqual(montaje.Reloj.GetUtcNow() + 2 * Intervalo, guardado.NextAttempt);

        montaje.DiscoBajo = true;
        var pausa = await montaje.Host.SynchronizeAsync(RepoA, montaje.Token);
        Assert.AreEqual(montaje.Reloj.GetUtcNow() + Intervalo, pausa.NextAttempt);
        montaje.Reloj.Avanzar(Intervalo);

        // Vencida la pausa, rige el intento guardado: con la pausa en el pasado, el sondeo giraría sin esperar.
        var estado = Estado(await montaje.Host.StatusAsync(montaje.Token), RepoA);
        Assert.AreEqual(guardado.NextAttempt, estado.Sync!.NextAttempt);
        Assert.AreEqual(guardado.LastError, estado.Sync.LastError);
    }

    [TestMethod]
    public async Task Nfr026_NoSeClonaHastaQueHayaEspacio()
    {
        await using var montaje = new Montaje();
        await montaje.SembrarAsync();
        montaje.DiscoBajo = true;
        await montaje.AbrirAsync();
        await montaje.EsperarEstadoAsync(estados => estados.All(estado => estado.Error == VaultInstallation.StorageFull),
            "clonados rechazados");
        Assert.IsFalse(Directory.Exists(montaje.Clon(RepoA)));

        // La espera no crece: los dos repositorios y el lint reintentan siempre tras un intervalo.
        for (var intento = 0; intento < 3; intento++)
        {
            await montaje.Reloj.EsperarTemporizadoresAsync(Intervalo, Timeout.InfiniteTimeSpan, 3, montaje.Token);
            Assert.AreEqual(VaultInstallation.StorageFull, montaje.Host.Lint.Status.Error);
            montaje.DiscoBajo = intento < 2;
            montaje.Reloj.Avanzar(Intervalo);
        }
        await montaje.EsperarSanosAsync(montaje.ShaA);
    }
}
