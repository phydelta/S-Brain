using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Phydelta.Ph4Blazor;
using SBrain.Service;
using SBrain.Service.Components.Pages;
using SBrain.Service.Components.Shell;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>Issue #107: menú, árbol, páginas vistas hace poco y ocultar la navegación (UI-060 a UI-062, UI-064).</summary>
public sealed partial class WebShellTests
{
    private readonly NavegacionSimulada _navegacion = new();
    private readonly CookieDelNavegador _cookie = new();

    private sealed class NavegacionSimulada : IVaultNavigation
    {
        public VaultPending Pendiente { get; set; } = new(0, 0, 0, 0);
        public IReadOnlyList<CatalogNode> Arbol { get; set; } = [];

        public VaultPending? Pending(string vault) => Pendiente;
        public IReadOnlyList<CatalogNode> Tree(string vault) => vault == "personal" ? Arbol : [];
    }

    /// <summary>La cookie de las páginas vistas hace poco, sin navegador.</summary>
    internal sealed class CookieDelNavegador : IJSRuntime
    {
        public string Valor { get; set; } = "";

        public void Poner(params RecentPage[] paginas) => Valor = $"{RecentPages.CookieName}={RecentPages.Serialize(paginas)}";

        public ValueTask<TValue> GetValueAsync<TValue>(string identifier) => ValueTask.FromResult((TValue)(object)Valor);

        public ValueTask SetValueAsync<TValue>(string identifier, TValue value)
        {
            Valor = (string)(object)value!;
            return ValueTask.CompletedTask;
        }

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new NotSupportedException();

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            throw new NotSupportedException();
    }

    private static CatalogNode Hoja(string slug, string titulo) => new(titulo, slug, ShellRoutes.VaultPage("personal", slug), null, null, []);

    private static CatalogNode Carpeta(string nombre, params CatalogNode[] hijos) => new(nombre, null, null, null, null, hijos);

    private static CatalogNode[] ArbolDePrueba() =>
    [
        Carpeta("redes", Carpeta("lan", Hoja("vlan", "VLAN")), Hoja("dns", "DNS")),
        Carpeta("otra", Hoja("suelta", "Suelta")),
        Hoja("inicio", "Inicio"),
        Hoja("notas", "Notas")
    ];

    private IRenderedComponent<ShellFrame> MarcoEn(string ruta)
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(ruta);
        return Render<ShellFrame>(p => p.AddChildContent("<p>x</p>"));
    }

    private static string[] Entradas(IRenderedComponent<ShellFrame> marco) =>
        marco.FindAll("[data-nav]").Select(a => a.GetAttribute("data-nav")!).ToArray();

    // ---------- UI-060: menú principal ----------

    [TestMethod]
    [Description("UI-060: cinco entradas por vault, que se conservan en el vault actual")]
    public void Ui060_ConVaultHayCincoEntradasQueLlevanAlVault()
    {
        Preparar();
        var marco = MarcoEn("vault/personal");

        CollectionAssert.AreEqual(new[] { "Home", "Explore", "Sources", "Review", "Settings" }, Entradas(marco));
        CollectionAssert.AreEqual(new[]
        {
            "/vault/personal", "/vault/personal/indice", "/fuentes?vault=personal", "/vault/personal/sin-revisar", "/vault/personal/reglas"
        }, marco.FindAll("[data-nav]").Select(a => a.GetAttribute("href")).ToArray());
        Assert.DoesNotContain("Nav_", marco.Markup, "Hay una clave de texto sin traducir.");
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("vault/caido")]
    [DataRow("fuentes?vault=inexistente")]
    [Description("UI-060, REPO-013: sin un vault disponible quedan las entradas de la instalación, sin árbol ni recientes")]
    public void Ui060_SinVaultDisponibleQuedanLasEntradasDeLaInstalacion(string ruta)
    {
        _navegacion.Arbol = ArbolDePrueba();
        Preparar(contadores: new(3, 2));
        var marco = MarcoEn(ruta);

        CollectionAssert.AreEqual(new[] { "Vaults", "Sources", "Review", "Settings" }, Entradas(marco));
        Assert.IsEmpty(marco.FindAll("[data-sb=nav-tree], [data-sb=nav-recent], [data-sb=nav-new-page]"));
    }

    [TestMethod]
    [DataRow("vault/personal", "Home", "page")]
    [DataRow("vault/personal/indice", "Explore", "page")]
    [DataRow("vault/personal/paginas", "Explore", "true")]
    [DataRow("vault/personal/grafo", "Explore", "true")]
    [DataRow("vault/personal/cronologia", "Explore", "true")]
    [DataRow("fuentes?vault=personal", "Sources", "page")]
    [DataRow("fuentes/personal/manual", "Sources", "true")]
    [DataRow("vault/personal/sin-revisar", "Review", "page")]
    [DataRow("propuestas?vault=personal", "Review", "true")]
    [DataRow("conflictos/demo/abc?vault=personal", "Review", "true")]
    [DataRow("hallazgos?vault=personal", "Review", "true")]
    [DataRow("vault/personal/reglas", "Settings", "page")]
    [DataRow("sincronizacion?vault=personal", "Settings", "true")]
    [DataRow("tokens?vault=personal", "Settings", "true")]
    [Description("UI-060, AC11-03: la entrada actual va señalada; «page» si es la propia vista y «true» si es otra de su grupo")]
    public void Ui060_LaEntradaActualVaSenalada(string ruta, string entrada, string esperado)
    {
        Preparar();
        var marco = MarcoEn(ruta);

        var senalada = Assert.ContainsSingle(marco.FindAll("[data-nav][aria-current]"));
        Assert.AreEqual(entrada, senalada.GetAttribute("data-nav"));
        Assert.AreEqual(esperado, senalada.GetAttribute("aria-current"));
    }

    [TestMethod]
    [Description("UI-060: la entrada Revisión muestra la suma; con cero no muestra contador y Refresh la vuelve a leer")]
    public async Task Ui060_RevisionMuestraLaSumaDeLoPendiente()
    {
        _navegacion.Pendiente = new(1, 2, 3, 5);
        Preparar();
        var marco = MarcoEn("vault/personal/sin-revisar");

        Assert.AreEqual("11", marco.Find("[data-nav=Review] .sb-count").TextContent.Trim());
        StringAssert.Contains(marco.Find("[data-nav=Review]").TextContent, string.Format(Textos["Nav_Pending"].Value, 11));
        // Las pestañas de Revisión reparten la suma.
        CollectionAssert.AreEqual(new[] { "1", "2", "3", "5" },
            marco.FindAll(".sb-tabs .sb-count").Select(c => c.TextContent.Trim()).ToArray());

        _navegacion.Pendiente = new(0, 0, 0, 0);
        await marco.InvokeAsync(marco.Instance.Refresh);
        Assert.IsEmpty(marco.FindAll("[data-nav=Review] .sb-count, .sb-tabs .sb-count"));
    }

    [TestMethod]
    [DataRow("vault/personal/grafo", "/vault/personal/indice,/vault/personal/paginas,/vault/personal/grafo,/vault/personal/cronologia", "/vault/personal/grafo")]
    [DataRow("propuestas/p1?vault=personal",
        "/vault/personal/sin-revisar,/propuestas?vault=personal,/conflictos?vault=personal,/hallazgos?vault=personal", "/propuestas?vault=personal")]
    [DataRow("sincronizacion?vault=personal",
        "/vault/personal/reglas,/sincronizacion?vault=personal,/tokens?vault=personal,/instalacion?vault=personal", "/sincronizacion?vault=personal")]
    [Description("UI-060: las pestañas reúnen las vistas de la entrada, conservan el vault y señalan la actual")]
    public void Ui060_LasPestanasReunenLasVistasDeLaEntrada(string ruta, string enlaces, string actual)
    {
        Preparar();
        var marco = MarcoEn(ruta);

        CollectionAssert.AreEqual(enlaces.Split(','), marco.FindAll(".sb-tabs a").Select(a => a.GetAttribute("href")).ToArray());
        Assert.AreEqual(actual, Assert.ContainsSingle(marco.FindAll(".sb-tabs a[aria-current=page]")).GetAttribute("href"));
    }

    [TestMethod]
    [DataRow("vault/a", ShellSection.Home)]
    [DataRow("/vault/a?x=1#h", ShellSection.Home)]
    [DataRow("vault/a/indice", ShellSection.Explore)]
    [DataRow("fuentes", ShellSection.Sources)]
    [DataRow("fuentes/subir?vault=a", ShellSection.Sources)]
    [DataRow("vault/a/sin-revisar", ShellSection.Review)]
    [DataRow("conflictos/demo/abc", ShellSection.Review)]
    [DataRow("hallazgos?vault=a", ShellSection.Review)]
    [DataRow("crear-vault", ShellSection.Settings)]
    [DataRow("instalacion", ShellSection.Settings)]
    [DataRow("", null)]
    [DataRow("buscar?q=x&vault=a", null)]
    [DataRow("vault/a/page/indice", null)]
    [DataRow("editar/a/nota", null)]
    [Description("UI-060: entrada de cada ruta; una página no es de ninguna")]
    public void Ui060_SectionDeCadaRuta(string ruta, ShellSection? esperada) => Assert.AreEqual(esperada, ShellRoutes.Section(ruta));

    [TestMethod]
    [DataRow("fuentes/personal/manual", "personal")]
    [DataRow("fuentes/mi%20vault/manual", "mi vault")]
    [DataRow("fuentes?vault=personal", "personal")]
    [DataRow("fuentes/subir?vault=personal", "personal")]
    [DataRow("propuestas/p1?vault=personal", "personal")]
    [DataRow("conflictos?vault=personal", "personal")]
    [DataRow("instalacion?vault=personal", "personal")]
    [DataRow("fuentes/subir", null)]
    [DataRow("propuestas", null)]
    [Description("UI-060: las vistas de la instalación abiertas desde un vault lo conservan")]
    public void Ui060_CurrentVaultEnLasVistasDeLaInstalacion(string ruta, string? esperado) =>
        Assert.AreEqual(esperado, ShellRoutes.CurrentVault(ruta));

    [TestMethod]
    public void Ui060_InAnadeElVaultEscapadoSoloSiLoHay()
    {
        Assert.AreEqual("/propuestas", ShellRoutes.In(ShellRoutes.Proposals, null));
        Assert.AreEqual("/propuestas", ShellRoutes.In(ShellRoutes.Proposals, ""));
        var ruta = ShellRoutes.In(ShellRoutes.Proposals, "mi vault&x");
        Assert.AreEqual("/propuestas?vault=mi%20vault%26x", ruta);
        Assert.AreEqual("mi vault&x", ShellRoutes.CurrentVault(ruta));
    }

    // ---------- UI-060 con datos reales ----------

    [TestMethod]
    [Description("UI-060: la suma sale de la instalación real; no cuenta lo de otro vault, lo ya decidido o resuelto, lo informativo ni lo aceptado")]
    public async Task Ui060_LaSumaConDatosRealesSoloCuentaLoPendienteDelVault()
    {
        using var world = ReadingWorld.CreateSynthetic();
        await using var running = await RunningInstallation.StartAsync(world);
        var installation = running.Installation;
        var conflictos = new ConflictDesk(installation);
        var hallazgos = new LintDesk(running.Content, installation);
        var navegacion = new VaultNavigationData(installation, running.Content, conflictos, hallazgos,
            NullLogger<VaultNavigationData>.Instance);
        string Revision() => installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId).Writer!.Revision;
        // Una escritura de agente exige una referencia válida: cada vault cita su fuente.
        static string Pagina(string vault, string titulo, string cuerpo) =>
            $"---\ntype: concept\ntitle: {titulo}\nsources: [{(vault == "vecino" ? "guia" : "manual")}]\n---\n\n{cuerpo}\n";

        Task<VaultSyncWriteResult> Escribir(string vault, string slug, string cuerpo, string? @base = null, bool agente = false) =>
            installation.WriteAsync(ReadingInstallation.RepositoryId, new VaultSyncWrite(@base ?? Revision(),
                new(VaultSyncOperation.WritePage, vault, Page: slug, Actor: agente ? VaultSyncActor.Agent : VaultSyncActor.Owner,
                    Token: agente ? "agente-prueba" : null),
                [new($"{vault}/wiki/{slug}.md", System.Text.Encoding.UTF8.GetBytes(Pagina(vault, slug, cuerpo)))]), CancellationToken.None);

        async Task<string> Proponer(string vault, string titulo)
        {
            var resultado = await installation.SubmitAsync(ReadingInstallation.RepositoryId,
                new(VaultWritePolicies.WritePage, vault, Revision(), "agente-prueba")
                {
                    Content = Pagina(vault, titulo, "Texto."), Propose = true
                }, null, CancellationToken.None);
            Assert.AreEqual(VaultSyncWriteOutcome.Proposed, resultado.Outcome, string.Join("|", resultado.Errors ?? []));
            return resultado.ProposalId!;
        }

        async Task<string> Chocar(string vault, string slug)
        {
            var creada = await Escribir(vault, slug, "Base.");
            var actual = await Escribir(vault, slug, "Actual.", creada.Revision);
            Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, actual.Outcome, string.Join("|", actual.Errors ?? []));
            var choque = await Escribir(vault, slug, "Entrante.", creada.Revision, agente: true);
            Assert.AreEqual(VaultSyncWriteOutcome.Conflict, choque.Outcome, string.Join("|", choque.Errors ?? []));
            return choque.ConflictId!;
        }

        await hallazgos.RunAsync(CancellationToken.None);
        var antes = navegacion.Pending("personal")!;
        Assert.AreEqual(0, antes.Proposals);
        Assert.AreEqual(0, antes.Conflicts);

        // Una página de agente en cada vault.
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, (await Escribir("personal", "de-agente", "Texto.", agente: true)).Outcome);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, (await Escribir("vecino", "de-agente-vecino", "Text.", agente: true)).Outcome);
        // Dos propuestas pendientes aquí (una rechazada después) y una en el otro vault.
        await Proponer("personal", "Propuesta pendiente");
        var rechazada = await Proponer("personal", "Propuesta rechazada");
        Assert.IsTrue(await installation.RejectAsync(installation.Proposals.Find(rechazada)!, null, CancellationToken.None));
        await Proponer("vecino", "Proposal");
        // Dos conflictos aquí (uno resuelto) y uno en el otro vault.
        await Chocar("personal", "choque-abierto");
        var resuelto = await Chocar("personal", "choque-resuelto");
        await Chocar("vecino", "choque-vecino");
        var abierto = (await conflictos.OpenAsync(ReadingInstallation.RepositoryId, resuelto, CancellationToken.None))!;
        var resolucion = await conflictos.ResolveAsync(ReadingInstallation.RepositoryId, resuelto, abierto.OpenedAt,
            [new("personal/wiki/choque-resuelto.md", VaultSyncChoiceKind.Current)], confirmDiscard: true, CancellationToken.None);
        Assert.IsFalse(conflictos.List(false).Any(row => row.Conflict.Id == resuelto), string.Join("|", resolucion.Errors ?? []));

        await hallazgos.RunAsync(CancellationToken.None);
        LintFinding[] Vigentes(string vault) => hallazgos.All().Where(f => f.Vault == vault && f.Accepted is null &&
            f.State is null or SemanticLintState.Open).ToArray();
        int Contables() => Vigentes("personal").Count(f => f.Severity is "error" or "warning");

        Assert.IsTrue(Vigentes("personal").Any(f => f.Severity == "info"), "Control: hay hallazgos informativos que no deben contar.");
        Assert.AreEqual(2, installation.Proposals.List().Count(p => p.Vault == "personal"), "Control: hay una decidida.");
        var despues = navegacion.Pending("personal")!;
        Assert.AreEqual(antes.Unreviewed + 1, despues.Unreviewed);
        Assert.AreEqual(1, despues.Proposals);
        Assert.AreEqual(1, despues.Conflicts);
        Assert.AreEqual(Contables(), despues.Findings);
        Assert.AreEqual(despues.Unreviewed + despues.Proposals + despues.Conflicts + despues.Findings, despues.Total);

        // El recuento de propuestas, directo contra SQLite.
        Assert.AreEqual(2, installation.Proposals.CountPending());
        Assert.AreEqual(1, installation.Proposals.CountPending("personal"));
        Assert.AreEqual(1, installation.Proposals.CountPending("vecino"));
        Assert.AreEqual(0, installation.Proposals.CountPending("no-existe"));
        Assert.AreEqual(0, installation.Proposals.CountPending("x' OR '1'='1"));

        // Aceptar un aviso lo descuenta.
        var aviso = Vigentes("personal").First(f => f.Severity == "warning" && f.Rule == "broken-link");
        var total = despues.Findings;
        Assert.IsTrue((await hallazgos.AcceptAsync(aviso, onlyItem: true, "Se escribirá después"))!.Done);
        await hallazgos.RunAsync(CancellationToken.None);
        Assert.IsTrue(hallazgos.All().Any(f => f.Vault == "personal" && f.Accepted is not null), "Control: el hallazgo queda aceptado.");
        Assert.AreEqual(total - 1, navegacion.Pending("personal")!.Findings);

        Assert.IsNull(navegacion.Pending("no-existe"));
        Assert.IsEmpty(navegacion.Tree("no-existe"));
        Assert.AreSame(navegacion.Tree("personal"), navegacion.Tree("personal"), "Sin cambios de contenido, el mismo árbol.");

        // Marcar revisada una página actualiza el menú sin cambiar de vista.
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddScoped<NewPageLauncher>();
        Services.AddScoped<OperationLauncher>();
        Services.AddVaultViews(running);
        Services.AddSingleton<IShellData>(new DatosSimulados(Vaults, new(0, 0)));
        Services.AddSingleton<IShellSearch>(new BusquedaSimulada());
        Services.AddSingleton<IInstallationNotices>(new AvisosSimulados());
        Services.AddSingleton(TimeProvider.System);
        Services.AddSingleton<IVaultNavigation>(navegacion);
        Services.AddScoped(_ => new RecentPages(_cookie));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        Services.GetRequiredService<NavigationManager>().NavigateTo("vault/personal/sin-revisar");
        var marco = Render<ShellFrame>(p => p.AddChildContent<UnreviewedPage>(v => v.Add(c => c.vaultName, "personal")));
        int Contador() => int.Parse(marco.Find("[data-nav=Review] .sb-count").TextContent, CultureInfo.InvariantCulture);
        var inicial = Contador();
        var fila = marco.FindAll("[data-sb=unreviewed] tbody tr").Single(tr => tr.TextContent.Contains("de-agente"));
        await fila.QuerySelector("[data-sb=mark-reviewed]")!.ClickAsync(new());
        marco.WaitForAssertion(() => Assert.AreEqual(inicial - 1, Contador()), TimeSpan.FromSeconds(60));
    }

    private sealed class RegistroDeAvisos : ILogger<VaultNavigationData>
    {
        public List<(LogLevel Nivel, string Mensaje)> Entradas { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Entradas.Add((logLevel, formatter(state, exception)));
    }

    [TestMethod]
    [Description("UI-060, UI-061: si una lectura falla, se registra y la navegación se queda sin esos datos, sin lanzar")]
    public async Task Ui060_UnFalloDeLecturaNoLanzaYSeRegistra()
    {
        using var world = ReadingWorld.CreateSynthetic();
        await using var running = await RunningInstallation.StartAsync(world);
        var registro = new RegistroDeAvisos();
        var conflictos = new ConflictDesk(running.Installation);
        var hallazgos = new LintDesk(running.Content, running.Installation);
        var sana = new VaultNavigationData(running.Installation, running.Content, conflictos, hallazgos, registro);
        Assert.IsNotNull(sana.Pending("personal"), "Control: sin fallo hay datos.");
        Assert.IsNotEmpty(sana.Tree("personal"));
        Assert.IsEmpty(registro.Entradas);

        var bases = Directory.GetFiles(running.Options.DataDirectory, "*.db");
        var rotas = 0;
        foreach (var fichero in bases)
        {
            using var conexion = new SqliteConnection($"Data Source={fichero};Pooling=False");
            conexion.Open();
            using var orden = conexion.CreateCommand();
            orden.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE name='vault_proposal'";
            if ((long)orden.ExecuteScalar()! > 0)
            {
                orden.CommandText = "ALTER TABLE vault_proposal RENAME TO vault_proposal_apartada";
                orden.ExecuteNonQuery();
                rotas++;
            }
        }
        Assert.AreEqual(1, rotas, "Control: se ha estropeado la tabla de propuestas.");

        Assert.IsNull(sana.Pending("personal"));
        var aviso = Assert.ContainsSingle(registro.Entradas);
        Assert.AreEqual(LogLevel.Warning, aviso.Nivel);
        StringAssert.Contains(aviso.Mensaje, "personal");
        StringAssert.Contains(aviso.Mensaje, nameof(SqliteException));

        // Sin contenido legible, tampoco lanza el árbol.
        var rota = new VaultNavigationData(running.Installation, null!, conflictos, hallazgos, registro);
        Assert.IsEmpty(rota.Tree("personal"));
        Assert.HasCount(2, registro.Entradas);
    }

    // ---------- UI-061: árbol de páginas ----------

    private static VaultPage PaginaDe(string ruta, string titulo) => new($"wiki/{ruta}.md", Path.GetFileName(ruta), "", "", "es",
        new(null, titulo, null, null, null, null, null, null, null, null), false);

    [TestMethod]
    [Description("UI-061: carpetas por nombre y páginas por título sin mayúsculas ni diacríticos, a igual título por slug, con su recuento")]
    public void Ui061_ElArbolOrdenaYCuenta()
    {
        var arbol = VaultOverview.Tree("personal",
        [
            PaginaDe("zeta/z", "Z"), PaginaDe("Árbol/a", "A"), PaginaDe("Árbol/sub/uno", "Uno"), PaginaDe("Árbol/sub/dos", "Dos"),
            PaginaDe("beta/b", "B"),
            PaginaDe("c-slug", "cita"), PaginaDe("a-slug", "Çita"), PaginaDe("b-slug", "CITA"),
            PaginaDe("exito", "éxito"), PaginaDe("eco", "Eco"), PaginaDe("ala", "ala"), PaginaDe("zorro", "Zorro")
        ]);

        CollectionAssert.AreEqual(new[] { "Árbol", "beta", "zeta" }, arbol.Where(n => n.IsFolder).Select(n => n.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "ala", "a-slug", "b-slug", "c-slug", "eco", "exito", "zorro" },
            arbol.Where(n => !n.IsFolder).Select(n => n.Slug).ToArray());
        Assert.AreEqual(3, arbol[0].PageCount, "La carpeta cuenta también las de sus subcarpetas.");
        Assert.AreEqual(2, arbol[0].Children.Single(n => n.IsFolder).PageCount);
        CollectionAssert.AreEqual(new[] { "dos", "uno" }, arbol[0].Children[0].Children.Select(n => n.Slug).ToArray());
    }

    private static string[] Visibles(IRenderedComponent<ShellFrame> marco) =>
        marco.FindAll("[data-sb=nav-tree] .sb-nav-text").Select(n => n.TextContent.Trim()).ToArray();

    private static string[] Actuales(IRenderedComponent<ShellFrame> marco) =>
        marco.FindAll("[data-sb=nav-tree] .sb-nav-text[aria-current=page]").Select(n => n.TextContent.Trim()).ToArray();

    [TestMethod]
    [Description("UI-061, AC11-03: cada carpeta muestra su número de páginas; abrir una página despliega sus carpetas y la señala")]
    public void Ui061_AbrirUnaPaginaDespliegaSusCarpetasYLaSenala()
    {
        _navegacion.Arbol = ArbolDePrueba();
        Preparar();
        var navegacion = Services.GetRequiredService<NavigationManager>();
        var marco = MarcoEn("vault/personal");

        CollectionAssert.AreEqual(new[] { "redes", "otra", "Inicio", "Notas" }, Visibles(marco), "Plegado.");
        CollectionAssert.AreEqual(new[] { "2", "1" },
            marco.FindAll("[data-sb=nav-tree] .sb-nav-pages").Select(n => n.TextContent.Trim()).ToArray());
        Assert.IsEmpty(Actuales(marco));

        navegacion.NavigateTo("vault/personal/page/vlan");
        marco.Render();
        CollectionAssert.IsSubsetOf(new[] { "lan", "VLAN", "DNS" }, Visibles(marco));
        CollectionAssert.DoesNotContain(Visibles(marco), "Suelta");
        CollectionAssert.AreEqual(new[] { "VLAN" }, Actuales(marco));
    }

    [TestMethod]
    [Description("UI-061: pulsar una carpeta no quita la señal de la página abierta")]
    public void Ui061_PulsarUnaCarpetaNoQuitaLaMarca()
    {
        _navegacion.Arbol = ArbolDePrueba();
        Preparar();
        var marco = MarcoEn("vault/personal/page/vlan");

        marco.FindAll("[data-sb=nav-tree] .sb-nav-text").Single(n => n.TextContent == "otra").Click();

        CollectionAssert.AreEqual(new[] { "VLAN" }, Actuales(marco));
        var senaladas = marco.FindAll("[data-sb=nav-tree] [aria-selected=true]");
        Assert.IsTrue(senaladas.All(n => !n.TextContent.TrimStart().StartsWith("otra", StringComparison.Ordinal)),
            "La carpeta pulsada no debe quedar seleccionada.");
    }

    [TestMethod]
    [Description("UI-061: si cambia el contenido, las carpetas abiertas siguen abiertas y la página, señalada")]
    public void Ui061_AlCambiarElContenidoSeConservanLasCarpetasAbiertas()
    {
        _navegacion.Arbol = ArbolDePrueba();
        Preparar();
        var navegacion = Services.GetRequiredService<NavigationManager>();
        var marco = MarcoEn("vault/personal/page/vlan");

        _navegacion.Arbol = ArbolDePrueba();
        navegacion.NavigateTo("vault/personal/page/notas");
        marco.Render();

        CollectionAssert.Contains(Visibles(marco), "VLAN");
        CollectionAssert.AreEqual(new[] { "Notas" }, Actuales(marco));
    }

    // ---------- UI-062: páginas vistas hace poco ----------

    private static string[] Recientes(IRenderedComponent<ShellFrame> marco) =>
        marco.FindAll("[data-sb=nav-recent] a").Select(a => a.GetAttribute("href")!).ToArray();

    [TestMethod]
    [Description("UI-062: tres como mucho, de la más reciente a la más antigua, sin la abierta, sin las que no existen ni las de otro vault")]
    public void Ui062_OfreceTresSinLaAbiertaNiLasInexistentesNiLasDeOtroVault()
    {
        _navegacion.Arbol = ArbolDePrueba();
        _cookie.Poner(new("trabajo", "dns"), new("personal", "borrada"), new("personal", "vlan"), new("personal", "dns"), new("personal", "notas"));
        Preparar();
        var marco = MarcoEn("vault/personal/page/inicio");

        marco.WaitForAssertion(() => CollectionAssert.AreEqual(
            new[] { "/vault/personal/page/vlan", "/vault/personal/page/dns" }, Recientes(marco)));
        // Abrirla la anota la primera.
        Assert.AreEqual(new RecentPage("personal", "inicio"), RecentPages.Parse(_cookie.Valor)[0]);
    }

    [TestMethod]
    public void Ui062_NoOfreceMasDeTres()
    {
        _navegacion.Arbol = ArbolDePrueba();
        _cookie.Poner(new("personal", "inicio"), new("personal", "vlan"), new("personal", "dns"), new("personal", "notas"));
        Preparar();
        var marco = MarcoEn("vault/personal");

        marco.WaitForAssertion(() => CollectionAssert.AreEqual(
            new[] { "/vault/personal/page/inicio", "/vault/personal/page/vlan", "/vault/personal/page/dns" }, Recientes(marco)));
    }

    [TestMethod]
    public void Ui062_SinPaginasVistasNoHayApartado()
    {
        _navegacion.Arbol = ArbolDePrueba();
        _cookie.Poner(new RecentPage("personal", "inicio"));
        Preparar();
        var marco = MarcoEn("vault/personal/page/inicio");

        Assert.IsEmpty(marco.FindAll("[data-sb=nav-recent]"));
    }

    // ---------- UI-064: ocultar la navegación ----------

    [TestMethod]
    [Description("UI-064: el botón oculta y vuelve a mostrar la navegación, y anuncia su estado")]
    public void Ui064_ElBotonOcultaYMuestraLaNavegacion()
    {
        Preparar();
        var marco = MarcoEn("vault/personal");
        var tema = Services.GetRequiredService<ThemeState>();
        AngleSharp.Dom.IElement Boton() => marco.Find("button.sb-nav-toggle");

        Assert.IsFalse(tema.Settings.IsNavbarVerticalCollapsed);
        Assert.AreEqual("true", Boton().GetAttribute("aria-expanded"));
        Assert.AreEqual(1, marco.FindAll("#" + Boton().GetAttribute("aria-controls")).Count, "aria-controls apunta a la navegación.");

        Boton().Click();
        marco.WaitForAssertion(() => Assert.AreEqual("false", Boton().GetAttribute("aria-expanded")));
        Assert.IsTrue(tema.Settings.IsNavbarVerticalCollapsed);

        Boton().Click();
        marco.WaitForAssertion(() => Assert.AreEqual("true", Boton().GetAttribute("aria-expanded")));
        Assert.IsFalse(tema.Settings.IsNavbarVerticalCollapsed);
    }
}
