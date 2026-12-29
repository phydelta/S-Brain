using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using SBrain.Service;
using SBrain.Service.Components.Shell;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Marco común de la web (#41; UI-002, UI-058, UI-059): componentes con bUnit, función pura de avisos, rutas
/// del marco y recursos de texto. Las pruebas HTTP del marco están en <see cref="WebLoginTests"/>.
/// </summary>
[TestClass]
public sealed partial class WebShellTests : BunitContext
{
    private static readonly DateTimeOffset Ahora = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    // ---------- Dobles de prueba ----------

    /// <summary>Reloj manual: el tiempo solo avanza con <see cref="Advance"/> y dispara los temporizadores vencidos.</summary>
    private sealed class FakeTimeProvider(DateTimeOffset inicio) : TimeProvider
    {
        private readonly List<Temporizador> _temporizadores = [];
        private DateTimeOffset _ahora = inicio;

        public override DateTimeOffset GetUtcNow() => _ahora;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var temporizador = new Temporizador(callback, state, _ahora + dueTime, period);
            lock (_temporizadores) { _temporizadores.Add(temporizador); }
            return temporizador;
        }

        public void Advance(TimeSpan intervalo)
        {
            var destino = _ahora + intervalo;
            while (true)
            {
                Temporizador? siguiente;
                lock (_temporizadores)
                {
                    siguiente = _temporizadores.Where(t => !t.Cerrado && t.Vence <= destino).OrderBy(t => t.Vence).FirstOrDefault();
                }
                if (siguiente is null)
                {
                    break;
                }
                _ahora = siguiente.Vence;
                siguiente.Dispara();
            }
            _ahora = destino;
        }

        private sealed class Temporizador(TimerCallback callback, object? state, DateTimeOffset vence, TimeSpan periodo) : ITimer
        {
            public DateTimeOffset Vence { get; private set; } = vence;
            public bool Cerrado { get; private set; }

            public void Dispara()
            {
                if (periodo > TimeSpan.Zero && periodo != Timeout.InfiniteTimeSpan)
                {
                    Vence += periodo;
                }
                else
                {
                    Cerrado = true;
                }
                callback(state);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period) => true;
            public void Dispose() => Cerrado = true;
            public ValueTask DisposeAsync() { Cerrado = true; return ValueTask.CompletedTask; }
        }
    }

    private sealed class DatosSimulados(IReadOnlyList<ShellVault> vaults, ShellCounters contadores) : IShellData
    {
        public IReadOnlyList<ShellVault> Vaults() => vaults;
        public ShellCounters Counters() => contadores;
    }

    private sealed class BusquedaSimulada : IShellSearch
    {
        public ShellSearchOutcome Search(string query, string? vault, int limit) => new([]);
    }

    private sealed class AvisosSimulados(params InstallationNotice[] avisos) : IInstallationNotices
    {
        public IReadOnlyList<InstallationNotice> Actuales { get; set; } = avisos;
        public int Lecturas { get; private set; }

        public Task<IReadOnlyList<InstallationNotice>> ReadAsync(CancellationToken cancellationToken)
        {
            Lecturas++;
            return Task.FromResult(Actuales);
        }
    }

    private static readonly ShellVault[] Vaults =
    [
        new("personal", "Personal"),
        new("trabajo", "Trabajo"),
        new("caido", "caido", Available: false, Reason: "fallo de credencial")
    ];

    private void Preparar(IReadOnlyList<ShellVault>? vaults = null, ShellCounters? contadores = null,
        IInstallationNotices? avisos = null, TimeProvider? reloj = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddScoped<NewPageLauncher>();
        Services.AddScoped<OperationLauncher>();
        Services.AddSingleton<IShellData>(new DatosSimulados(vaults ?? Vaults, contadores ?? new(0, 0)));
        Services.AddSingleton<IShellSearch>(new BusquedaSimulada());
        Services.AddSingleton<IInstallationNotices>(avisos ?? new AvisosSimulados());
        Services.AddSingleton(reloj ?? TimeProvider.System);
        Services.AddSingleton<IVaultNavigation>(_navegacion);
        Services.AddScoped(_ => new RecentPages(_cookie));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<ShellTexts> Textos => Services.GetRequiredService<IStringLocalizer<ShellTexts>>();

    // ---------- UI-002: ShellFrame ----------

    [TestMethod]
    public void Ui002_ElMarcoMuestraSelectorDeVaultBusquedaYContadores()
    {
        Preparar(contadores: new(3, 2));
        var frame = Render<ShellFrame>(p => p.AddChildContent("<p id=\"cuerpo\">contenido</p>"));

        Assert.IsNotEmpty(frame.FindAll("[aria-label^='Vault actual']"), "Falta el selector de vault.");
        Assert.IsNotEmpty(frame.FindAll("[aria-label='Buscar']").Concat(frame.FindAll("input[type=search], [role=search], [role=combobox]")),
            "Falta la caja de búsqueda.");
        Assert.AreEqual(1, frame.FindAll("[data-counter=proposals]").Count);
        Assert.AreEqual(1, frame.FindAll("[data-counter=conflicts]").Count);
        Assert.AreEqual(1, frame.FindAll("#cuerpo").Count, "El contenido de la vista debe pintarse dentro del marco.");
    }

    [TestMethod]
    public void Ui002_ElMarcoPintaLosAvisosDeLaInstalacionEnTodasLasVistas()
    {
        var avisos = new AvisosSimulados(new InstallationNotice(NoticeKind.InsecureTransport, ShellRoutes.Status));
        Preparar(avisos: avisos);
        var frame = Render<ShellFrame>(p => p.AddChildContent("<p>x</p>"));
        Assert.AreEqual(1, frame.FindAll("[data-notice=InsecureTransport]").Count);
    }

    [TestMethod]
    public void Ui002_LosControlesDelMarcoTienenNombreAccesible()
    {
        Preparar(contadores: new(1, 1));
        var frame = Render<ShellFrame>(p => p.AddChildContent("<p>x</p>"));

        // Todo botón, enlace o campo del marco tiene nombre accesible: texto, aria-label o aria-labelledby.
        var sinNombre = new List<string>();
        foreach (var control in frame.FindAll("button, a, input, select, textarea"))
        {
            if (control.GetAttribute("type") == "hidden")
            {
                continue;
            }
            var tieneNombre = !string.IsNullOrWhiteSpace(control.TextContent)
                || !string.IsNullOrWhiteSpace(control.GetAttribute("aria-label"))
                || !string.IsNullOrWhiteSpace(control.GetAttribute("aria-labelledby"))
                || !string.IsNullOrWhiteSpace(control.GetAttribute("title"));
            if (!tieneNombre)
            {
                sinNombre.Add(control.OuterHtml.Length > 160 ? control.OuterHtml[..160] : control.OuterHtml);
            }
        }
        Assert.IsEmpty(sinNombre, "Controles sin nombre accesible:" + Environment.NewLine + string.Join(Environment.NewLine, sinNombre));
    }

    [TestMethod]
    public void Ui002_ControlPositivo_LaComprobacionDeNombreAccesibleDetectaUnBotonSinNombre()
    {
        var cut = Render(b => b.AddMarkupContent(0, "<button><svg></svg></button><button aria-label=\"ok\"></button>"));
        var sinNombre = cut.FindAll("button").Where(c => string.IsNullOrWhiteSpace(c.TextContent)
            && string.IsNullOrWhiteSpace(c.GetAttribute("aria-label"))).ToList();
        Assert.AreEqual(1, sinNombre.Count);
    }

    [TestMethod]
    public void Ui002_ElMarcoOfreceUnEnlaceDeSaltoAlContenido()
    {
        Preparar();
        var frame = Render<ShellFrame>(p => p.AddChildContent("<p>x</p>"));
        var salto = frame.Find("a.skip-link");
        StringAssert.EndsWith(salto.GetAttribute("href"), "#contenido");
        Assert.AreEqual(1, frame.FindAll("#contenido").Count);
    }

    // ---------- UI-002 / REPO-013: VaultSelector ----------

    [TestMethod]
    public void Repo013_ElSelectorListaTodosLosVaultsYMarcaLosNoDisponiblesConSuMotivo()
    {
        Preparar();
        var selector = Render<VaultSelector>(p => p.Add(c => c.Vaults, Vaults).Add(c => c.Current, "trabajo"));

        var texto = selector.Markup;
        StringAssert.Contains(texto, "Personal");
        StringAssert.Contains(texto, "Trabajo");
        StringAssert.Contains(texto, "caido");
        StringAssert.Contains(texto, "fallo de credencial");
        StringAssert.Contains(texto, Textos["VaultSelector_Unavailable"].Value);
        // Los disponibles enlazan a su vista; el no disponible no enlaza a ninguna.
        Assert.IsNotEmpty(selector.FindAll("a[href='/vault/personal']"));
        Assert.IsNotEmpty(selector.FindAll("a[href='/vault/trabajo']"));
        Assert.IsEmpty(selector.FindAll("a[href='/vault/caido']"), "Un vault no disponible no debe enlazar a su vista.");
    }

    [TestMethod]
    public void Repo013_ElSelectorSinMotivoConocidoLoDiceSinInventarlo()
    {
        Preparar();
        var selector = Render<VaultSelector>(p => p.Add(c => c.Vaults, [new ShellVault("x", "x", false, null)]));
        StringAssert.Contains(selector.Markup, Textos["VaultSelector_UnavailableUnknown"].Value);
    }

    [TestMethod]
    public void Ui002_ElSelectorMarcaElVaultActualYEnSuBotonMuestraSuTitulo()
    {
        Preparar();
        var selector = Render<VaultSelector>(p => p.Add(c => c.Vaults, Vaults).Add(c => c.Current, "trabajo"));
        var boton = selector.Find("[aria-label^='Vault actual']");
        StringAssert.Contains(boton.GetAttribute("aria-label"), "Trabajo");
        var activos = selector.FindAll("a.active, a[aria-current]");
        Assert.AreEqual(1, activos.Count, "Solo el vault actual debe estar activo.");
        Assert.AreEqual("/vault/trabajo", activos[0].GetAttribute("href"));
    }

    [TestMethod]
    public void Ui002_ElSelectorSinVaultActualMuestraTodosYNoMarcaNingunoDeLaLista()
    {
        Preparar();
        var selector = Render<VaultSelector>(p => p.Add(c => c.Vaults, Vaults));
        StringAssert.Contains(selector.Find("[aria-label^='Vault actual']").GetAttribute("aria-label"),
            Textos["VaultSelector_All"].Value);
        Assert.IsEmpty(selector.FindAll("a[href^='/vault/'].active"));
    }

    [TestMethod]
    public void Ui002_ElSelectorSinVaultsLoDice()
    {
        Preparar();
        var selector = Render<VaultSelector>(p => p.Add(c => c.Vaults, []));
        StringAssert.Contains(selector.Markup, Textos["VaultSelector_Empty"].Value);
    }

    // ---------- UI-002: contadores ----------

    [TestMethod]
    public void Ui002_LosContadoresMuestranSusValoresYElDeConflictosEnlazaASuLista()
    {
        Preparar();
        var barra = Render<ShellCountersBar>(p => p.Add(c => c.Counters, new ShellCounters(4, 7)));

        var conflictos = barra.Find("[data-counter=conflicts]");
        StringAssert.Contains(conflictos.TextContent, "7");
        Assert.AreEqual(ShellRoutes.Conflicts, conflictos.GetAttribute("href"));
        var propuestas = barra.Find("[data-counter=proposals]");
        StringAssert.Contains(propuestas.TextContent, "4");
    }

    [TestMethod]
    public void Ui002_ElContadorDePropuestasEnlazaALaLista()
    {
        Preparar();
        var barra = Render<ShellCountersBar>(p => p.Add(c => c.Counters, new ShellCounters(0, 0)));
        var propuestas = barra.Find("[data-counter=proposals]");
        Assert.AreEqual(ShellRoutes.Proposals, propuestas.GetAttribute("href"));
    }

    [TestMethod]
    public void Ui002_LosContadoresDanNombreAccesibleConElValor()
    {
        Preparar();
        var barra = Render<ShellCountersBar>(p => p.Add(c => c.Counters, new ShellCounters(2, 5)));
        StringAssert.Contains(barra.Find("[data-counter=conflicts]").TextContent,
            string.Format(Textos["Counters_Conflicts"].Value, 5));
        StringAssert.Contains(barra.Find("[data-counter=proposals]").TextContent,
            string.Format(Textos["Counters_Proposals"].Value, 2));
    }

    [TestMethod]
    public void Ui002_ElContadorDeConflictosCambiaDeColorSoloSiHayAbiertos()
    {
        Preparar();
        var con = Render<ShellCountersBar>(p => p.Add(c => c.Counters, new ShellCounters(0, 1)));
        var sin = Render<ShellCountersBar>(p => p.Add(c => c.Counters, new ShellCounters(0, 0)));
        Assert.AreNotEqual(con.Find("[data-counter=conflicts]").ClassName, sin.Find("[data-counter=conflicts]").ClassName);
    }

    // ---------- UI-058 / UI-059: barra y campana ----------

    /// <summary>Las seis clases de la tabla de UI-059 (el certificado solo cuando ya ha caducado).</summary>
    private static readonly NoticeKind[] EnLaBarra =
    [
        NoticeKind.RepositoryUnavailable, NoticeKind.CredentialFailed, NoticeKind.UnpublishedChanges,
        NoticeKind.LowDiskSpace, NoticeKind.CertificateExpired, NoticeKind.InsecureTransport
    ];

    private IRenderedComponent<NoticeBell> CampanaAbierta(params InstallationNotice[] avisos)
    {
        var campana = Render<NoticeBell>(p => p.Add(c => c.Notices, avisos));
        campana.Find("button").Click();
        return campana;
    }

    [TestMethod]
    [Description("UI-058, UI-059: la barra pinta sus avisos con su enlace; la copia fallida queda solo en la campana")]
    public void Ui059_LaBarraPintaSusAvisosConSuEnlaceYLaCampanaTodos()
    {
        InstallationNotice[] todos =
        [
            new(NoticeKind.InsecureTransport, ShellRoutes.Status),
            new(NoticeKind.RepositoryUnavailable, ShellRoutes.Repository("demo"), "demo", "sin red"),
            new(NoticeKind.BackupFailed, ShellRoutes.Status)
        ];
        Preparar(avisos: new AvisosSimulados(todos));
        var barra = Render<InstallationNoticeBar>(p => p.Add(c => c.RefreshInterval, TimeSpan.Zero));

        Assert.AreEqual(2, barra.FindAll("[data-notice]").Count);
        Assert.IsEmpty(barra.FindAll("[data-notice=BackupFailed]"));
        Assert.AreEqual(ShellRoutes.Status, barra.Find("[data-notice=InsecureTransport] a").GetAttribute("href"));
        Assert.AreEqual("/sincronizacion#repo-demo", barra.Find("[data-notice=RepositoryUnavailable] a").GetAttribute("href"));
        StringAssert.Contains(barra.Find("[data-notice=RepositoryUnavailable]").TextContent, "demo");
        StringAssert.Contains(barra.Find("[data-notice=RepositoryUnavailable]").TextContent, "sin red");
        Assert.IsNotNull(barra.Find("[role=region]"));

        var campana = CampanaAbierta(todos);
        Assert.AreEqual(3, campana.FindAll("[data-bell-notice]").Count);
        Assert.AreEqual("3", campana.Find("[data-sb=bell-count]").TextContent.Trim());
        Assert.AreEqual(ShellRoutes.Status, campana.Find("[data-bell-notice=BackupFailed] a").GetAttribute("href"));
    }

    [TestMethod]
    [Description("UI-058: cada clase de aviso sale en la campana con texto propio y su enlace; UI-059: en la barra, solo seis")]
    public void Ui058_CadaClaseDeAvisoSaleEnLaCampanaYEnLaBarraSoloLasSeis()
    {
        var avisos = Enum.GetValues<NoticeKind>()
            .Select(k => new InstallationNotice(k, "/sincronizacion#repo-" + k, "r", "3")).ToArray();
        Preparar(avisos: new AvisosSimulados(avisos));
        var barra = Render<InstallationNoticeBar>(p => p.Add(c => c.RefreshInterval, TimeSpan.Zero));
        var campana = CampanaAbierta(avisos);

        CollectionAssert.AreEquivalent(EnLaBarra.Select(k => k.ToString()).ToArray(),
            barra.FindAll("[data-notice]").Select(a => a.GetAttribute("data-notice")).ToArray());
        Assert.AreEqual(avisos.Length, campana.FindAll("[data-bell-notice]").Count);
        foreach (var kind in Enum.GetValues<NoticeKind>())
        {
            var aviso = campana.Find($"[data-bell-notice={kind}]");
            Assert.AreEqual("/sincronizacion#repo-" + kind, aviso.QuerySelector("a")!.GetAttribute("href"), kind.ToString());
            var texto = aviso.TextContent.Replace(Textos["Notice_Details"].Value, "").Trim();
            Assert.IsGreaterThan(5, texto.Length, $"{kind}: texto vacío.");
            Assert.DoesNotContain("Notice_", texto, $"{kind}: clave sin traducir.");
            Assert.IsTrue(Textos["Notice_" + kind] is { ResourceNotFound: false }, $"Falta el texto Notice_{kind}.");
        }
    }

    [TestMethod]
    [Description("AC11-05, UI-058, UI-059: repositorio sin acceso y copia antigua; los dos en la campana y en la barra solo el repositorio")]
    public void Ac1105_RepositorioSinAccesoYCopiaAntigua()
    {
        var avisos = InstallationNotices.From(new InstallationSignals
        {
            Repositories = [new("demo", Available: false, Error: "sin red")],
            Backup = new(Ahora.AddDays(-5), true)
        }, Ahora);
        Preparar(avisos: new AvisosSimulados([.. avisos]));
        var frame = Render<ShellFrame>(p => p.AddChildContent("<p>x</p>"));

        Assert.AreEqual("2", frame.Find("[data-sb=bell-count]").TextContent.Trim());
        frame.Find("[data-sb=bell] button, button[data-sb=bell]").Click();
        CollectionAssert.AreEquivalent(new[] { "RepositoryUnavailable", "BackupStale" },
            frame.FindAll("[data-bell-notice]").Select(a => a.GetAttribute("data-bell-notice")).ToArray());
        CollectionAssert.AreEqual(new[] { "RepositoryUnavailable" },
            frame.FindAll("[data-notice]").Select(a => a.GetAttribute("data-notice")).ToArray());
    }

    [TestMethod]
    [Description("UI-058: sin avisos la campana no muestra número y al abrirla lo dice")]
    public void Ui058_SinAvisosLaCampanaNoMuestraNumero()
    {
        Preparar();
        var campana = CampanaAbierta();
        Assert.IsEmpty(campana.FindAll("[data-sb=bell-count]"));
        Assert.IsEmpty(campana.FindAll("[data-bell-notice]"));
        StringAssert.Contains(campana.Markup, Textos["Bell_Empty"].Value);
    }

    [TestMethod]
    [Description("UI-058: la campana sigue a los avisos al refrescarse, también cuando la barra no pinta ninguno")]
    public void Ui058_LaBarraEntregaTodosLosAvisosSoloCuandoCambian()
    {
        var reloj = new FakeTimeProvider(Ahora);
        var avisos = new AvisosSimulados(new InstallationNotice(NoticeKind.BackupStale, ShellRoutes.Status));
        Preparar(avisos: avisos, reloj: reloj);
        var entregas = new List<IReadOnlyList<InstallationNotice>>();
        var barra = Render<InstallationNoticeBar>(p => p.Add(c => c.RefreshInterval, TimeSpan.FromSeconds(30))
            .Add(c => c.OnChanged, lista => entregas.Add(lista)));

        Assert.IsEmpty(barra.FindAll("[data-notice]"));
        Assert.HasCount(1, entregas);
        Assert.AreEqual(NoticeKind.BackupStale, entregas[0].Single().Kind);

        reloj.Advance(TimeSpan.FromSeconds(31));
        barra.WaitForAssertion(() => Assert.AreEqual(2, avisos.Lecturas), TimeSpan.FromSeconds(5));
        Assert.HasCount(1, entregas, "Sin cambios no se vuelve a entregar.");

        avisos.Actuales = [];
        reloj.Advance(TimeSpan.FromSeconds(30));
        barra.WaitForAssertion(() => Assert.HasCount(2, entregas), TimeSpan.FromSeconds(5));
        Assert.IsEmpty(entregas[1]);
    }

    [TestMethod]
    public void Ui003_SinAvisosLaBarraNoPintaNada()
    {
        Preparar(avisos: new AvisosSimulados());
        var barra = Render<InstallationNoticeBar>(p => p.Add(c => c.RefreshInterval, TimeSpan.Zero));
        Assert.IsEmpty(barra.FindAll("[data-notice]"));
        Assert.IsEmpty(barra.FindAll("[role=region]"), "Sin avisos no debe quedar una región vacía.");
    }

    [TestMethod]
    public void Ui003_ElAvisoDesapareceCuandoLaCondicionDejaDeDarseYSeRefrescaConElReloj()
    {
        var reloj = new FakeTimeProvider(Ahora);
        var avisos = new AvisosSimulados(new InstallationNotice(NoticeKind.InsecureTransport, ShellRoutes.Status));
        Preparar(avisos: avisos, reloj: reloj);
        var barra = Render<InstallationNoticeBar>(p => p.Add(c => c.RefreshInterval, TimeSpan.FromSeconds(30)));
        Assert.AreEqual(1, barra.FindAll("[data-notice]").Count);

        avisos.Actuales = [];
        reloj.Advance(TimeSpan.FromSeconds(31));
        barra.WaitForAssertion(() => Assert.IsEmpty(barra.FindAll("[data-notice]")), TimeSpan.FromSeconds(5));
        Assert.IsGreaterThanOrEqualTo(2, avisos.Lecturas);
    }

    [TestMethod]
    public void Ui003_ConRefrescoCeroNoSeVuelveALeer()
    {
        var reloj = new FakeTimeProvider(Ahora);
        var avisos = new AvisosSimulados();
        Preparar(avisos: avisos, reloj: reloj);
        _ = Render<InstallationNoticeBar>(p => p.Add(c => c.RefreshInterval, TimeSpan.Zero));
        reloj.Advance(TimeSpan.FromMinutes(10));
        Assert.AreEqual(1, avisos.Lecturas);
    }

    [TestMethod]
    public void Ui003_LosAvisosDePeligroYLosDeAdvertenciaSeDistinguen()
    {
        Assert.IsTrue(new InstallationNotice(NoticeKind.RepositoryUnavailable, "/").IsDanger);
        Assert.IsTrue(new InstallationNotice(NoticeKind.CertificateExpired, "/").IsDanger);
        Assert.IsFalse(new InstallationNotice(NoticeKind.InsecureTransport, "/").IsDanger);
        Assert.IsFalse(new InstallationNotice(NoticeKind.BackupStale, "/").IsDanger);
    }

    // ---------- UI-003: InstallationNotices.From (función pura) ----------

    private static IReadOnlyList<InstallationNotice> Avisos(InstallationSignals señales) =>
        InstallationNotices.From(señales, Ahora);

    private static InstallationNotice Unico(InstallationSignals señales, NoticeKind tipo) =>
        Avisos(señales).Single(a => a.Kind == tipo);

    [TestMethod]
    public void Ui003_SinSenalesNoHayAvisos()
    {
        Assert.IsEmpty(Avisos(new InstallationSignals()));
        // Instalación sana con todas las señales presentes: tampoco hay avisos.
        var sana = new InstallationSignals
        {
            Repositories = [new("demo")],
            Disk = new(10_000, 1_000),
            Backup = new(Ahora.AddHours(-1), true),
            Certificate = new(Ahora.AddDays(60))
        };
        Assert.IsEmpty(Avisos(sana));
    }

    [TestMethod]
    public void Sec003_HttpSinCifrarAvisaYEnlazaALaPaginaDeEstado()
    {
        var aviso = Unico(new InstallationSignals { InsecureTransport = true }, NoticeKind.InsecureTransport);
        Assert.AreEqual(ShellRoutes.Status, aviso.Href);
        Assert.IsNull(aviso.Repository);
    }

    [TestMethod]
    public void Repo013_RepositorioNoDisponibleAvisaYEnlazaASuEstado()
    {
        var señales = new InstallationSignals { Repositories = [new("demo", Available: false, Error: "sin red"), new("otro")] };
        var avisos = Avisos(señales);
        var aviso = avisos.Single();
        Assert.AreEqual(NoticeKind.RepositoryUnavailable, aviso.Kind);
        Assert.AreEqual("demo", aviso.Repository);
        Assert.AreEqual("sin red", aviso.Detail);
        Assert.AreEqual("/sincronizacion#repo-demo", aviso.Href);
    }

    [TestMethod]
    public void Sec030_CredencialFallidaAvisaYSustituyeAlDeNoDisponible()
    {
        var señales = new InstallationSignals { Repositories = [new("demo", Available: false, CredentialFailed: true, Error: "401")] };
        var aviso = Avisos(señales).Single();
        Assert.AreEqual(NoticeKind.CredentialFailed, aviso.Kind);
        Assert.AreEqual("/sincronizacion#repo-demo", aviso.Href);
        // También avisa con el repositorio disponible.
        var disponible = Avisos(new InstallationSignals { Repositories = [new("demo", CredentialFailed: true)] }).Single();
        Assert.AreEqual(NoticeKind.CredentialFailed, disponible.Kind);
    }

    [TestMethod]
    public void Ui003_CambiosSinPublicarAvisanPorRepositorioYEnlazanASuEstado()
    {
        var señales = new InstallationSignals
        {
            Repositories = [new("a", UnpublishedCommits: 3, UnpublishedWarning: true), new("b", UnpublishedCommits: 1), new("c", UnpublishedWarning: true)]
        };
        var avisos = Avisos(señales).Where(a => a.Kind == NoticeKind.UnpublishedChanges).ToList();
        CollectionAssert.AreEquivalent(new[] { "a", "c" }, avisos.Select(a => a.Repository).ToArray());
        Assert.AreEqual("/sincronizacion#repo-a", avisos.Single(a => a.Repository == "a").Href);
        Assert.AreEqual("3", avisos.Single(a => a.Repository == "a").Detail);
    }

    [TestMethod]
    public void Ui003_UnRepositorioNoDisponibleYConCambiosSinPublicarDaDosAvisos()
    {
        var aviso = Avisos(new InstallationSignals { Repositories = [new("a", false, "x", UnpublishedWarning: true)] });
        CollectionAssert.AreEquivalent(new[] { NoticeKind.RepositoryUnavailable, NoticeKind.UnpublishedChanges },
            aviso.Select(a => a.Kind).ToArray());
    }

    [TestMethod]
    public void Nfr026_EspacioPorDebajoDeLaReservaAvisaYEnElLimiteNo()
    {
        Assert.AreEqual(ShellRoutes.Status, Unico(new InstallationSignals { Disk = new(999, 1_000) }, NoticeKind.LowDiskSpace).Href);
        Assert.IsEmpty(Avisos(new InstallationSignals { Disk = new(1_000, 1_000) }), "Igual a la reserva no es «por debajo».");
        Assert.IsEmpty(Avisos(new InstallationSignals { Disk = new(1_001, 1_000) }));
    }

    [TestMethod]
    public void Nfr032_CopiaFallidaAvisaAunqueSeaReciente()
    {
        var aviso = Unico(new InstallationSignals { Backup = new(Ahora.AddMinutes(-5), false) }, NoticeKind.BackupFailed);
        Assert.AreEqual(ShellRoutes.Status, aviso.Href);
    }

    [TestMethod]
    public void Nfr032_CopiaConMasDe48HorasAvisaYEnElLimiteExactoNo()
    {
        Assert.IsEmpty(Avisos(new InstallationSignals { Backup = new(Ahora - InstallationNotices.BackupMaxAge, true) }),
            "Exactamente 48 h no es «más de 48 horas».");
        var aviso = Unico(new InstallationSignals { Backup = new(Ahora - InstallationNotices.BackupMaxAge - TimeSpan.FromSeconds(1), true) },
            NoticeKind.BackupStale);
        Assert.AreEqual(ShellRoutes.Status, aviso.Href);
        Assert.AreEqual(TimeSpan.FromHours(48), InstallationNotices.BackupMaxAge);
    }

    [TestMethod]
    public void Nfr032_CopiaNuncaHechaAvisaYSinSenalNo()
    {
        Assert.AreEqual(ShellRoutes.Status, Unico(new InstallationSignals { Backup = new(null, null) }, NoticeKind.BackupMissing).Href);
        Assert.IsEmpty(Avisos(new InstallationSignals { Backup = null }));
    }

    [TestMethod]
    public void Dep028_ReposYamlInvalidoAvisaYEnlazaALaPaginaDeEstado()
    {
        var aviso = Unico(new InstallationSignals { InvalidRepositoriesConfiguration = true }, NoticeKind.InvalidRepositoriesConfiguration);
        Assert.AreEqual(ShellRoutes.Status, aviso.Href);
        Assert.IsEmpty(Avisos(new InstallationSignals { InvalidRepositoriesConfiguration = false }));
    }

    [TestMethod]
    public void Dep031_CertificadoAvisaConMenosDe30DiasYNoAntes()
    {
        Assert.IsEmpty(Avisos(new InstallationSignals { Certificate = new(Ahora + InstallationNotices.CertificateWarning) }),
            "Exactamente 30 días no es «menos de 30 días».");
        var dentro = Unico(new InstallationSignals { Certificate = new(Ahora + InstallationNotices.CertificateWarning - TimeSpan.FromSeconds(1)) }, NoticeKind.CertificateExpiring);
        Assert.AreEqual(ShellRoutes.Status, dentro.Href);
        Assert.AreEqual("30", dentro.Detail);
        Assert.AreEqual(TimeSpan.FromDays(30), InstallationNotices.CertificateWarning);
    }

    [TestMethod]
    public void Dep031_CertificadoCaducadoAvisaComoCaducadoYNoComoPorCaducar()
    {
        var caducado = Avisos(new InstallationSignals { Certificate = new(Ahora.AddDays(-1)) }).Single();
        Assert.AreEqual(NoticeKind.CertificateExpired, caducado.Kind);
        // En el instante exacto de caducidad ya ha caducado.
        Assert.AreEqual(NoticeKind.CertificateExpired, Avisos(new InstallationSignals { Certificate = new(Ahora) }).Single().Kind);
        // Faltan 10 minutos: por caducar, con al menos un día en el texto.
        var pronto = Avisos(new InstallationSignals { Certificate = new(Ahora.AddMinutes(10)) }).Single();
        Assert.AreEqual(NoticeKind.CertificateExpiring, pronto.Kind);
        Assert.AreEqual("1", pronto.Detail);
    }

    [TestMethod]
    public void Ui003_TodosLosAvisosASlaVezSeDanCadaUnoUnaVezYConEnlaceCorrecto()
    {
        var señales = new InstallationSignals
        {
            InsecureTransport = true,
            Repositories = [new("r1", Available: false, Error: "e"), new("r2", CredentialFailed: true), new("r3", UnpublishedWarning: true)],
            Disk = new(1, 2),
            Backup = new(Ahora.AddDays(-5), true),
            InvalidRepositoriesConfiguration = true,
            Retired = [new("r4", "/data/bundles/r4.bundle"), new("r5", null, Conflicts: 2), new("r6", null, Unsaved: true)],
            Certificate = new(Ahora.AddDays(3), "clave ajena")
        };
        var avisos = Avisos(señales);
        CollectionAssert.AreEquivalent(new[]
        {
            NoticeKind.InsecureTransport, NoticeKind.RepositoryUnavailable, NoticeKind.CredentialFailed,
            NoticeKind.UnpublishedChanges, NoticeKind.RetiredUnpublished, NoticeKind.RetiredConflicts, NoticeKind.RetiredUnsaved, NoticeKind.LowDiskSpace, NoticeKind.BackupStale,
            NoticeKind.InvalidRepositoriesConfiguration, NoticeKind.InvalidCertificate, NoticeKind.CertificateExpiring
        }, avisos.Select(a => a.Kind).ToArray());
        foreach (var aviso in avisos)
        {
            // Un repositorio retirado ya no tiene estado propio al que enlazar.
            var esDeRepositorio = aviso.Repository is not null and not ("r4" or "r5" or "r6");
            Assert.AreEqual(esDeRepositorio ? ShellRoutes.Repository(aviso.Repository!) : ShellRoutes.Status, aviso.Href, aviso.Kind.ToString());
        }
    }

    [TestMethod]
    public void Ui003_ElIdentificadorDeRepositorioSeEscapaEnElEnlace()
    {
        var aviso = Avisos(new InstallationSignals { Repositories = [new("a b", Available: false)] }).Single();
        Assert.AreEqual("/sincronizacion#repo-a%20b", aviso.Href);
    }

    [TestMethod]
    public async Task Ui003_ElAgregadorLeeLaFuenteYUsaElRelojInyectado()
    {
        var reloj = new FakeTimeProvider(Ahora);
        var fuente = new FuenteFija(new InstallationSignals { Backup = new(Ahora.AddHours(-50), true) });
        var agregador = new InstallationNotices(fuente, reloj);
        Assert.AreEqual(NoticeKind.BackupStale, (await agregador.ReadAsync(CancellationToken.None)).Single().Kind);
        reloj.Advance(TimeSpan.FromHours(-10)); // hace 40 h respecto del reloj: ya no es antigua
        Assert.IsEmpty(await agregador.ReadAsync(CancellationToken.None));
    }

    private sealed class FuenteFija(InstallationSignals señales) : IInstallationSignalSource
    {
        public Task<InstallationSignals> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(señales);
    }

    // ---------- ShellRoutes ----------

    [TestMethod]
    [DataRow("vault/personal", "personal")]
    [DataRow("vault/personal/page/a/b", "personal")]
    [DataRow("vault/mi%20vault", "mi vault")]
    [DataRow("editar/trabajo/a/b", "trabajo")]
    [DataRow("buscar?q=x&vault=personal", "personal")]
    [DataRow("buscar?vault=mi+vault&q=x", "mi vault")]
    [DataRow("buscar?q=x&vault=a%26b#frag", "a&b")]
    [DataRow("/vault/personal?x=1", "personal")]
    public void Ui002_CurrentVaultDetectaElVaultDeLaRuta(string ruta, string esperado) =>
        Assert.AreEqual(esperado, ShellRoutes.CurrentVault(ruta));

    [TestMethod]
    [DataRow("")]
    [DataRow("fuentes")]
    [DataRow("conflictos")]
    [DataRow("sincronizacion#repo-vault")]
    [DataRow("vault")]
    [DataRow("buscar")]
    [DataRow("buscar?q=x")]
    [DataRow("buscar?q=x&vault=")]
    [DataRow("buscar/vault/otro")]
    public void Ui002_CurrentVaultDevuelveNuloSiLaVistaNoEsDeUnVault(string ruta) =>
        Assert.IsNull(ShellRoutes.CurrentVault(ruta));

    [TestMethod]
    public void Ui002_CurrentPageDetectaVaultYSlugConSubcarpetasYEscapes()
    {
        Assert.AreEqual(("personal", "a"), ShellRoutes.CurrentPage("vault/personal/page/a"));
        Assert.AreEqual(("personal", "dir/sub/p"), ShellRoutes.CurrentPage("vault/personal/page/dir/sub/p"));
        Assert.AreEqual(("mi vault", "ñ/é"), ShellRoutes.CurrentPage("vault/mi%20vault/page/%C3%B1/%C3%A9?x=1#h"));
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("vault/personal")]
    [DataRow("vault/personal/page")]
    [DataRow("vault/personal/page/")]
    [DataRow("editar/personal/a")]
    [DataRow("fuentes")]
    public void Ui002_CurrentPageDevuelveNuloSiNoEsUnaPagina(string ruta) =>
        Assert.IsNull(ShellRoutes.CurrentPage(ruta));

    [TestMethod]
    public void Ui026_SearchForEscapaLaConsultaYAnadeElVaultSoloSiSeIndica()
    {
        Assert.AreEqual("/buscar?q=a%20%26%20b", ShellRoutes.SearchFor("a & b", null));
        Assert.AreEqual("/buscar?q=x&vault=mi%20vault", ShellRoutes.SearchFor("x", "mi vault"));
    }

    [TestMethod]
    public void Ui002_SearchForYCurrentVaultSonInversasEntreSi()
    {
        var ruta = ShellRoutes.SearchFor("q & más", "mi vault&x");
        Assert.AreEqual("mi vault&x", ShellRoutes.CurrentVault(ruta.TrimStart('/')));
    }

    [TestMethod]
    public void Ui003_RepositoryYStatusApuntanALaPaginaDeSincronizacion()
    {
        var estado = ShellRoutes.Status; // const: se copia a una variable para que la aserción compare valores reales
        Assert.AreEqual("/sincronizacion", estado);
        Assert.AreEqual("/sincronizacion#repo-demo", ShellRoutes.Repository("demo"));
    }

    // ---------- UI-008: recursos de texto ----------

    [TestMethod]
    public void Ui008_ShellTextsEsYEnTienenLasMismasClavesYNingunValorVacio()
    {
        var carpeta = Path.Combine(RaizDelRepositorio(), "src", "SBrain.Service", "Resources");
        var es = ClavesDe(Path.Combine(carpeta, "ShellTexts.resx"));
        var en = ClavesDe(Path.Combine(carpeta, "ShellTexts.en.resx"));
        CollectionAssert.AreEquivalent(es.Keys.ToList(), en.Keys.ToList());
        Assert.IsNotEmpty(es);
        foreach (var (clave, valor) in es.Concat(en))
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(valor), $"Valor vacío en {clave}.");
        }
        // Cada clase de aviso tiene su texto en los dos idiomas.
        foreach (var kind in Enum.GetValues<NoticeKind>())
        {
            Assert.IsTrue(es.ContainsKey("Notice_" + kind), $"Falta Notice_{kind} en es.");
            Assert.IsTrue(en.ContainsKey("Notice_" + kind), $"Falta Notice_{kind} en en.");
        }
        // Control positivo: la comparación detecta una clave que falta.
        var incompleto = new Dictionary<string, string>(en);
        incompleto.Remove("Notice_Details");
        CollectionAssert.AreNotEquivalent(es.Keys.ToList(), incompleto.Keys.ToList());
    }

    [TestMethod]
    public void Ui008_LosMarcadoresDeFormatoCoincidenEnEsYEn()
    {
        var carpeta = Path.Combine(RaizDelRepositorio(), "src", "SBrain.Service", "Resources");
        var es = ClavesDe(Path.Combine(carpeta, "ShellTexts.resx"));
        var en = ClavesDe(Path.Combine(carpeta, "ShellTexts.en.resx"));
        foreach (var (clave, valor) in es)
        {
            var enEs = System.Text.RegularExpressions.Regex.Matches(valor, @"\{\d+\}").Select(m => m.Value).Order().ToArray();
            var enEn = System.Text.RegularExpressions.Regex.Matches(en[clave], @"\{\d+\}").Select(m => m.Value).Order().ToArray();
            CollectionAssert.AreEqual(enEs, enEn, $"Marcadores distintos en {clave}.");
        }
    }

    private static Dictionary<string, string> ClavesDe(string ruta) =>
        System.Xml.Linq.XDocument.Load(ruta).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static string RaizDelRepositorio()
    {
        var directorio = new DirectoryInfo(AppContext.BaseDirectory);
        while (directorio is not null && !File.Exists(Path.Combine(directorio.FullName, "SBrain.sln")))
        {
            directorio = directorio.Parent;
        }
        return directorio?.FullName ?? throw new DirectoryNotFoundException("No se encontró la raíz de SBrain.");
    }
}
