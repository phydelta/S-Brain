using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using SBrain.Service;
using SBrain.Service.Components;
using SBrain.Service.Components.Pages;
using SBrain.Service.Components.Reading;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #42: componentes y vistas de lectura con bUnit (como <see cref="WebShellTests"/>). Las vistas se prueban con la
/// instalación real en proceso (<see cref="RunningInstallation"/>) sobre el vault de ejemplo (#45) y sobre uno sintético,
/// y el navegador se sustituye por respuestas de interop simuladas. Cubre UI-013, UI-015 a UI-020, IDX-013, IDX-028,
/// DIAG-015, DIAG-017, DIAG-018 y los criterios 1, 2 y 4 de la issue.
/// </summary>
[TestClass]
public sealed class WebReadingTests : BunitContext
{
    private static ReadingWorld s_demo = null!;
    private static ReadingWorld s_synthetic = null!;
    private static RunningInstallation s_demoRunning = null!;
    private static RunningInstallation s_syntheticRunning = null!;

    [ClassInitialize]
    public static async Task Prepare(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext _)
    {
        s_demo = ReadingWorld.CreateDemo();
        s_synthetic = ReadingWorld.CreateSynthetic();
        s_demoRunning = await RunningInstallation.StartAsync(s_demo);
        s_syntheticRunning = await RunningInstallation.StartAsync(s_synthetic);
    }

    [ClassCleanup]
    public static async Task Clean()
    {
        await s_demoRunning.DisposeAsync();
        await s_syntheticRunning.DisposeAsync();
        s_demo.Dispose();
        s_synthetic.Dispose();
    }

    // ---------- Dobles y preparación ----------

    private sealed class Datos(params ShellVault[] vaults) : IShellData
    {
        public IReadOnlyList<ShellVault> Vaults() => vaults;
        public ShellCounters Counters() => new(0, 0);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static JsonElement Svg(int width = 200, int height = 100) =>
        Json($"{{\"type\":\"sbrain-mermaid-svg\",\"id\":\"x\",\"svg\":\"data:image/svg+xml;base64,AAAA\",\"width\":{width},\"height\":{height}}}");

    private void PrepararJs(string tema = "default", JsonElement? render = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        JSInterop.Setup<string>("sbrainMermaidTheme").SetResult(tema);
        JSInterop.Setup<int>("sbrainWatchTheme", _ => true).SetResult(7);
        JSInterop.SetupVoid("sbrainUnwatchTheme", _ => true).SetVoidResult();
        JSInterop.Setup<JsonElement>("sbrainMermaidRender", _ => true).SetResult(render ?? Svg());
    }

    private void Preparar(RunningInstallation? instalacion = null, string tema = "default", params ShellVault[] vaults)
    {
        PrepararJs(tema);
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddScoped<NewPageLauncher>();
        if (instalacion is not null)
        {
            Services.AddSingleton(instalacion.Content);
            Services.AddSingleton(instalacion.Installation);
        }
        Services.AddSingleton<IShellData>(new Datos(vaults));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<ReadingTexts> Textos => Services.GetRequiredService<IStringLocalizer<ReadingTexts>>();

    /// <summary>HTML de los segmentos de prosa de la página (lo que viene del contenido; los diagramas son componentes).</summary>
    private static string ProseHtml(IRenderedComponent<VaultView> cut) =>
        string.Concat(cut.FindAll("article > .p4b-prose").Select(prose => prose.InnerHtml));

    private IRenderedComponent<VaultView> Pagina(string vault, string slug) =>
        Render<VaultView>(p => p.Add(c => c.vaultName, vault).Add(c => c.slug, slug));

    // ---------- DIAG-015 a DIAG-018: MermaidDiagram ----------

    private IRenderedComponent<MermaidDiagram> Diagrama(string? invalid = null, string source = "flowchart TD\nA --> B",
        string title = "Título del diagrama", string description = "Descripción del diagrama") =>
        Render<MermaidDiagram>(p => p.Add(c => c.Source, source).Add(c => c.Title, title).Add(c => c.Description, description)
            .Add(c => c.InvalidReason, invalid));

    [TestMethod]
    [Description("Issue #42, DIAG-017: un bloque que el núcleo marca inválido muestra su fuente y el motivo, sin intentar dibujarlo")]
    public void Diag017_UnBloqueInvalidoMuestraSuFuenteYElMotivoSinDibujar()
    {
        Preparar();
        var cut = Diagrama(invalid: "Parse error on line 2: se esperaba un nodo", source: "flowchart TD\nA -->");
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("p[role=alert]")));

        Assert.AreEqual("flowchart TD\nA -->", cut.Find("pre.sb-diagram-source code").TextContent.ReplaceLineEndings("\n"));
        var error = cut.Find("p[role=alert]");
        StringAssert.Contains(error.TextContent, "Parse error on line 2: se esperaba un nodo");
        StringAssert.Contains(error.TextContent, Textos["Reading_Diagram_Failed"].Value);
        Assert.IsEmpty(cut.FindAll("img"), "Un diagrama que falla no dibuja nada.");
        Assert.IsEmpty(cut.FindAll("[role=status]"));
        // DIAG-015: ni siquiera se pide al navegador que lo dibuje.
        Assert.IsFalse(JSInterop.Invocations.Any(invocation => invocation.Identifier == "sbrainMermaidRender"));
        // La figura sigue teniendo su título accesible y su pie.
        Assert.AreEqual("Título del diagrama", cut.Find("figure").GetAttribute("aria-label"));
        StringAssert.Contains(cut.Find("figcaption").TextContent, "Descripción del diagrama");
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017 control positivo: el mismo componente sin motivo de invalidez sí pide el dibujo y no muestra error")]
    public void Diag017_ControlPositivo_UnBloqueValidoSiPideElDibujoYNoMuestraError()
    {
        Preparar();
        var cut = Diagrama();
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("img")));
        Assert.IsTrue(JSInterop.Invocations.Any(invocation => invocation.Identifier == "sbrainMermaidRender"));
        Assert.IsEmpty(cut.FindAll("p[role=alert]"));
        Assert.IsEmpty(cut.FindAll("pre.sb-diagram-source"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017: si el navegador no puede dibujar el bloque se muestra su fuente y el mensaje real del error")]
    public void Diag017_UnFalloDeRenderEnElNavegadorMuestraFuenteYMensajeYNoRompeLaPagina()
    {
        PrepararJs();
        JSInterop.Setup<JsonElement>("sbrainMermaidRender", _ => true)
            .SetResult(Json("{\"type\":\"sbrain-mermaid-error\",\"id\":\"x\",\"message\":\"Parse error on line 3\"}"));
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        var cut = Diagrama(source: "flowchart TD\nA -->");
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("p[role=alert]")));
        StringAssert.Contains(cut.Find("p[role=alert]").TextContent, "Parse error on line 3");
        StringAssert.Contains(cut.Find("pre code").TextContent, "A -->");
        Assert.IsEmpty(cut.FindAll("img"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017: una excepción de interop o una respuesta sin mensaje también acaban mostrando la fuente")]
    public void Diag017_UnaExcepcionDeInteropOUnaRespuestaSinMensajeMuestranLaFuente()
    {
        PrepararJs();
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        JSInterop.Setup<JsonElement>("sbrainMermaidRender", _ => true).SetException(new JSException("fallo del navegador"));
        var conExcepcion = Diagrama();
        conExcepcion.WaitForAssertion(() => StringAssert.Contains(conExcepcion.Find("p[role=alert]").TextContent, "fallo del navegador"));
        Assert.IsNotEmpty(conExcepcion.FindAll("pre code"));

        JSInterop.Setup<JsonElement>("sbrainMermaidRender", _ => true).SetResult(Json("{\"type\":\"sbrain-mermaid-error\",\"id\":\"x\"}"));
        var sinMensaje = Diagrama();
        sinMensaje.WaitForAssertion(() => StringAssert.Contains(sinMensaje.Find("p[role=alert]").TextContent, Textos["Reading_Diagram_Unknown"].Value));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017: el texto fuente de un diagrama fallido se muestra como texto, no como marcado")]
    public void Diag017_LaFuenteDeUnDiagramaFallidoSeMuestraComoTextoNuncaComoHtml()
    {
        Preparar();
        var cut = Diagrama(invalid: "<img src=x onerror=alert(1)>", source: "<script>alert(1)</script>\nflowchart TD");
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("p[role=alert]")));
        Assert.IsEmpty(cut.FindAll("script, img"));
        StringAssert.Contains(cut.Find("pre code").TextContent, "<script>alert(1)</script>");
        StringAssert.Contains(cut.Find("p[role=alert]").TextContent, "<img src=x onerror=alert(1)>");
    }

    [TestMethod]
    [Description("Issue #42, DIAG-018: el diagrama dibujado tiene título y descripción accesibles, medidas y un visor con zoom")]
    public void Diag018_ElDiagramaDibujadoTieneTituloDescripcionMedidasYVisorConZoom()
    {
        Preparar();
        var cut = Diagrama(title: "Flujo del compostaje", description: "Pasos desde los restos hasta el compost.");
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("img")));

        var figura = cut.Find("figure.sb-diagram");
        Assert.AreEqual("group", figura.GetAttribute("role"));
        Assert.AreEqual("Flujo del compostaje", figura.GetAttribute("aria-label"));
        var imagen = cut.Find("img");
        Assert.AreEqual("Flujo del compostaje", imagen.GetAttribute("alt"));
        Assert.AreEqual("200", imagen.GetAttribute("width"));
        Assert.AreEqual("100", imagen.GetAttribute("height"));
        StringAssert.StartsWith(imagen.GetAttribute("src"), "data:image/svg+xml;base64,");
        var pie = cut.Find("figcaption");
        Assert.AreEqual(pie.Id, imagen.GetAttribute("aria-describedby"));
        StringAssert.Contains(pie.TextContent, "Flujo del compostaje");
        StringAssert.Contains(pie.TextContent, "Pasos desde los restos hasta el compost.");
        // ZoomPanViewer envuelve la imagen.
        Assert.IsNotNull(imagen.Closest(".sb-diagram-viewer"), "La imagen debe ir dentro del visor con zoom.");
        Assert.IsTrue(figura.Contains(imagen), "La imagen está dentro de su figura.");
    }

    [TestMethod]
    [Description("Issue #42, DIAG-018: mientras el navegador dibuja se anuncia que está cargando")]
    public void Diag018_MientrasSeDibujaSeAnunciaLaCarga()
    {
        Preparar();
        var pendiente = JSInterop.Setup<JsonElement>("sbrainMermaidRender", _ => true);
        var cut = Diagrama();
        cut.WaitForAssertion(() => StringAssert.Contains(cut.Find("p[role=status]").TextContent, Textos["Reading_Diagram_Loading"].Value));
        Assert.IsEmpty(cut.FindAll("img"));
        pendiente.SetResult(Svg());
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("img")));
        Assert.IsEmpty(cut.FindAll("p[role=status]"));
    }

    [TestMethod]
    [DataRow("default")]
    [DataRow("dark")]
    [Description("Issue #42: el diagrama se dibuja con el tema claro u oscuro de la web y se vuelve a dibujar al cambiar de tema")]
    public async Task Diag016_ElDiagramaSeDibujaConElTemaDeLaWebYSeRedibujaAlCambiarlo(string tema)
    {
        Preparar(tema: tema);
        var cut = Diagrama();
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("img")));
        string TemaDeLaUltima() => (string)JSInterop.Invocations.Where(invocation => invocation.Identifier == "sbrainMermaidRender").Last().Arguments[1]!;
        Assert.AreEqual(tema, TemaDeLaUltima());
        Assert.AreEqual(1, JSInterop.Invocations.Count(invocation => invocation.Identifier == "sbrainMermaidRender"));
        // Un aviso con el mismo tema no redibuja; uno con el otro sí.
        await cut.InvokeAsync(() => cut.Instance.OnThemeChanged(tema));
        Assert.AreEqual(1, JSInterop.Invocations.Count(invocation => invocation.Identifier == "sbrainMermaidRender"));
        var otro = tema == "dark" ? "default" : "dark";
        await cut.InvokeAsync(() => cut.Instance.OnThemeChanged(otro));
        Assert.AreEqual(2, JSInterop.Invocations.Count(invocation => invocation.Identifier == "sbrainMermaidRender"));
        Assert.AreEqual(otro, TemaDeLaUltima());
        Assert.IsNotEmpty(cut.FindAll("img"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-015: cambiar el código fuente redibuja y retirar el componente quita el observador de tema")]
    public async Task Diag015_CambiarElCodigoRedibujaYRetirarElComponenteLiberaElObservador()
    {
        Preparar();
        var cut = Diagrama(source: "flowchart TD\nA --> B");
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("img")));
        cut.Render(p => p.Add(c => c.Source, "flowchart TD\nC --> D").Add(c => c.Title, "T").Add(c => c.Description, "D"));
        cut.WaitForAssertion(() => Assert.AreEqual(2, JSInterop.Invocations.Count(invocation => invocation.Identifier == "sbrainMermaidRender")));
        Assert.AreEqual("flowchart TD\nC --> D", (string)JSInterop.Invocations.Where(invocation => invocation.Identifier == "sbrainMermaidRender").Last().Arguments[0]!);
        await cut.Instance.DisposeAsync();
        var retirada = JSInterop.Invocations.Single(invocation => invocation.Identifier == "sbrainUnwatchTheme");
        Assert.AreEqual(7, Convert.ToInt32(retirada.Arguments[0]));
    }

    // ---------- UI-016: PageMetadataCard ----------

    private static PageMetadata Metadata(PageType? type = PageType.Concept, string language = "es", string? summary = "Un resumen.",
        string[]? tags = null, MetadataLink? source = null, MetadataLink[]? sources = null, MetadataLink[]? basedOn = null,
        DateTimeOffset? created = null, DateTimeOffset? updated = null, VaultChangeAttribution? change = null, string[]? errors = null) =>
        new(type, language, summary, tags ?? ["uno", "dos"], source, sources ?? [], basedOn ?? [], created, updated, change, errors ?? []);

    [TestMethod]
    [Description("Issue #42, UI-016: la tarjeta muestra tipo, idioma, resumen, etiquetas como Badge, fuentes y based_on como enlaces y fechas")]
    public void Ui016_LaTarjetaMuestraTipoIdiomaResumenEtiquetasEnlacesYFechas()
    {
        Preparar();
        var creada = new DateTimeOffset(2026, 3, 1, 9, 30, 0, TimeSpan.Zero);
        var cut = Render<PageMetadataCard>(p => p.Add(c => c.Metadata, Metadata(
            summary: "Resumen de prueba.", tags: ["alfa", "beta"], source: new("fuente-x", "/fuentes#fuente-v-x", false),
            sources: [new("manual", "/fuentes#fuente-v-manual", false)], basedOn: [new("Base", "/vault/v/page/base", false)],
            created: creada, updated: creada.AddDays(2), change: new(VaultSyncActor.Agent, "mi-token", false, false))));

        string Valor(string clave) => cut.FindAll("dt").Single(dt => dt.TextContent == Textos[clave].Value).NextElementSibling!.TextContent.Trim();
        Assert.AreEqual(Textos["Reading_Type_Concept"].Value, Valor("Reading_Meta_Type"));
        Assert.AreEqual("es", Valor("Reading_Meta_Language"));
        Assert.AreEqual("Resumen de prueba.", Valor("Reading_Meta_Summary"));
        CollectionAssert.AreEqual(new[] { "alfa", "beta" }, cut.FindAll("dd .badge").Where(badge => badge.ClassName!.Contains("secondary")).Select(badge => badge.TextContent).ToArray());
        Assert.AreEqual("/fuentes#fuente-v-x", cut.Find("a[href='/fuentes#fuente-v-x']").GetAttribute("href"));
        Assert.AreEqual("manual", cut.Find("a[href='/fuentes#fuente-v-manual']").TextContent);
        Assert.AreEqual("Base", cut.Find("a[href='/vault/v/page/base']").TextContent);
        Assert.AreEqual(creada.ToString("O"), cut.FindAll("time")[0].GetAttribute("datetime"));
        Assert.AreEqual(creada.AddDays(2).ToString("O"), cut.FindAll("time")[1].GetAttribute("datetime"));
        // Último cambio: el agente con su token y sin revisar (SEC-043, FM-021).
        StringAssert.Contains(Valor("Reading_Meta_ChangedBy"), Textos["Reading_Actor_Agent"].Value);
        StringAssert.Contains(Valor("Reading_Meta_ChangedBy"), "mi-token");
        Assert.AreEqual(Textos["Reading_No"].Value, Valor("Reading_Meta_Reviewed"));
        Assert.IsEmpty(cut.FindAll(".alert"), "Sin errores de frontmatter no hay aviso.");
        Assert.IsEmpty(cut.FindAll(".badge").Where(badge => badge.TextContent == Textos["Reading_Meta_External"].Value));
    }

    [TestMethod]
    [Description("Issue #42, UI-016: un cambio externo se señala, el propietario figura como tal y revisada se muestra")]
    public void Ui016_UnCambioExternoSeSenalaYElPropietarioFiguraComoTal()
    {
        Preparar();
        var cut = Render<PageMetadataCard>(p => p.Add(c => c.Metadata, Metadata(change: new(VaultSyncActor.Owner, null, true, true))));
        var cambio = cut.FindAll("dt").Single(dt => dt.TextContent == Textos["Reading_Meta_ChangedBy"].Value).NextElementSibling!;
        StringAssert.Contains(cambio.TextContent, Textos["Reading_Actor_Owner"].Value);
        StringAssert.Contains(cambio.TextContent, Textos["Reading_Meta_External"].Value);
        Assert.DoesNotContain("(", cambio.TextContent.Replace(Textos["Reading_Meta_External"].Value, ""), "El propietario no lleva nombre de token.");
        Assert.AreEqual(Textos["Reading_Yes"].Value, cut.FindAll("dt").Single(dt => dt.TextContent == Textos["Reading_Meta_Reviewed"].Value).NextElementSibling!.TextContent.Trim());
    }

    [TestMethod]
    [Description("Issue #42, UI-016 y FM-006: con frontmatter inválido la tarjeta lista sus errores y dice que no hay tipo")]
    public void Ui016_ConFrontmatterInvalidoLaTarjetaListaLosErrores()
    {
        Preparar();
        var cut = Render<PageMetadataCard>(p => p.Add(c => c.Metadata, Metadata(type: null, errors: ["type: valor no válido", "title: obligatorio"])));
        var errores = cut.FindAll(".alert li").Select(li => li.TextContent).ToArray();
        CollectionAssert.AreEqual(new[] { "type: valor no válido", "title: obligatorio" }, errores);
        StringAssert.Contains(cut.Find(".alert").TextContent, Textos["Reading_Meta_Invalid"].Value);
        Assert.AreEqual(Textos["Reading_Meta_NoType"].Value, cut.FindAll("dt").Single(dt => dt.TextContent == Textos["Reading_Meta_Type"].Value).NextElementSibling!.TextContent.Trim());
    }

    [TestMethod]
    [Description("Issue #42, UI-016/UI-018: un enlace de metadatos roto se marca con símbolo y texto accesible y no navega; un campo vacío no se muestra")]
    public void Ui016_UnEnlaceDeMetadatosRotoSeMarcaYNoNavegaYLosCamposVaciosNoSeMuestran()
    {
        Preparar();
        var cut = Render<PageMetadataCard>(p => p.Add(c => c.Metadata, Metadata(summary: null, tags: [],
            sources: [new("falsa", null, true)], basedOn: [new("fantasma", null, true)])));
        var roto = cut.FindAll("span.sb-broken");
        Assert.AreEqual(2, roto.Count);
        Assert.IsTrue(roto.All(item => item.QuerySelector(".sb-mark")!.TextContent == "⚠" && item.QuerySelector(".visually-hidden")!.TextContent.Contains(Textos["Reading_Broken"].Value)));
        Assert.IsEmpty(cut.FindAll("dd a"), "Un enlace roto no navega.");
        Assert.IsEmpty(cut.FindAll("dt").Where(dt => dt.TextContent is var texto && (texto == Textos["Reading_Meta_Summary"].Value || texto == Textos["Reading_Meta_Tags"].Value)));
    }

    // ---------- UI-020: PageBacklinksCard ----------

    [TestMethod]
    [Description("Issue #42, UI-020: los enlaces entrantes se agrupan por vault y clase en un ListGroup con el título de cada origen")]
    public void Ui020_LaTarjetaAgrupaLosEnlacesEntrantesPorVaultYClase()
    {
        Preparar();
        BacklinkGroup[] grupos =
        [
            new("personal", ReferenceKind.Wikilink, [new("personal", "a", "Página A", "/vault/personal/page/a"), new("personal", "b", "Página B", "/vault/personal/page/b")]),
            new("personal", ReferenceKind.BasedOn, [new("personal", "c", "Página C", "/vault/personal/page/c")]),
            new("vecino", ReferenceKind.Wikilink, [new("vecino", "d", "Page D", "/vault/vecino/page/d")])
        ];
        var cut = Render<PageBacklinksCard>(p => p.Add(c => c.Groups, grupos));
        CollectionAssert.AreEqual(new[] { "personal", "vecino" }, cut.FindAll("h3").Select(h => h.TextContent).ToArray());
        CollectionAssert.AreEqual(new[] { Textos["Reading_Backlinks_Wikilink"].Value, Textos["Reading_Backlinks_BasedOn"].Value, Textos["Reading_Backlinks_Wikilink"].Value },
            cut.FindAll("h4").Select(h => h.TextContent).ToArray());
        var enlaces = cut.FindAll(".list-group a.list-group-item");
        CollectionAssert.AreEqual(new[] { "Página A", "Página B", "Página C", "Page D" }, enlaces.Select(a => a.TextContent).ToArray());
        CollectionAssert.AreEqual(new[] { "/vault/personal/page/a", "/vault/personal/page/b", "/vault/personal/page/c", "/vault/vecino/page/d" },
            enlaces.Select(a => a.GetAttribute("href")!).ToArray());
        Assert.IsEmpty(cut.FindAll("p"), "Con entrantes no se muestra el aviso de vacío.");
    }

    [TestMethod]
    [Description("Issue #42, UI-020: sin enlaces entrantes se dice que no hay")]
    public void Ui020_SinEnlacesEntrantesSeDiceQueNoHay()
    {
        Preparar();
        var cut = Render<PageBacklinksCard>(p => p.Add(c => c.Groups, []));
        Assert.AreEqual(Textos["Reading_Backlinks_None"].Value, cut.Find("p").TextContent);
        Assert.IsEmpty(cut.FindAll("a"));
    }

    // ---------- IDX-028: TimelineEntries ----------

    private static TimelineEntry Entrada(string operacion, DateOnly fecha, string titulo, string? commit, params TimelinePage[] paginas) =>
        new(fecha, operacion, titulo, new Dictionary<string, string>(), paginas, commit);

    [TestMethod]
    [Description("Issue #42, IDX-028: cada entrada muestra operación, título, fecha, commit abreviado y las páginas que nombra")]
    public void Idx028_CadaEntradaMuestraOperacionTituloFechaCommitYPaginas()
    {
        Preparar();
        var cut = Render<TimelineEntries>(p => p.Add(c => c.Entries, new[]
        {
            Entrada("ingest", new(2026, 12, 3), "Diario", "0123456789abcdef0123456789abcdef01234567", new TimelinePage("a", "Página A", "/vault/v/page/a")),
            Entrada("register", new(2026, 12, 1), "raw/x.md", null)
        }));
        var titulos = cut.FindAll(".p4b-timeline-title").Select(t => t.TextContent).ToArray();
        CollectionAssert.AreEqual(new[] { $"{Textos["Reading_Op_ingest"].Value}: Diario", $"{Textos["Reading_Op_register"].Value}: raw/x.md" }, titulos);
        Assert.AreEqual("2026-12-03", cut.FindAll("time")[0].GetAttribute("datetime"));
        Assert.AreEqual("0123456", cut.Find("code").TextContent);
        Assert.AreEqual(1, cut.FindAll("code").Count, "Sin commit no se muestra el pie.");
        Assert.AreEqual("/vault/v/page/a", cut.Find("li.list-inline-item a").GetAttribute("href"));
        Assert.AreEqual("Página A", cut.Find("li.list-inline-item a").TextContent);
        // El nivel de encabezado se puede elegir (el inicio usa h3, la cronología h2).
        Assert.AreEqual(2, cut.FindAll("h3.p4b-timeline-title").Count);
        Assert.AreEqual(1, Render<TimelineEntries>(p => p.Add(c => c.Entries, new[] { Entrada("ingest", new(2026, 1, 1), "t", null) }).Add(c => c.HeadingLevel, 2))
            .FindAll("h2.p4b-timeline-title").Count);
    }

    [TestMethod]
    [Description("Issue #42, IDX-028: una cronología vacía lo dice")]
    public void Idx028_UnaCronologiaVaciaLoDice()
    {
        Preparar();
        var cut = Render<TimelineEntries>(p => p.Add(c => c.Entries, []));
        Assert.AreEqual(Textos["Reading_Timeline_Empty"].Value, cut.Find("p").TextContent);
        Assert.IsEmpty(cut.FindAll(".p4b-timeline"));
    }

    // ---------- UI-015 a UI-020: VaultView ----------

    [TestMethod]
    [Description("Issue #42, criterio 1: la vista de una página con diagramas los coloca en su sitio, entre los párrafos que los rodean")]
    public void Criterio1_LaVistaColocaLosDiagramasIntercaladosEnElOrdenDelDocumento()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "diagramas");
        cut.WaitForAssertion(() => Assert.AreEqual(4, cut.FindAll("figure.sb-diagram img").Count));
        var articulo = cut.Find("article");
        // Hijos directos del artículo: bloques de prosa (div.p4b-prose) y figuras, en el orden del documento.
        var forma = string.Concat(articulo.Children.Select(hijo => hijo.LocalName == "figure" ? 'D' : 'H'));
        Assert.AreEqual("HDHDDHDH", forma);
        var texto = articulo.TextContent;
        Assert.IsLessThan(texto.IndexOf("Entre uno y dos", StringComparison.Ordinal), texto.IndexOf("Primer párrafo", StringComparison.Ordinal));
        // Los diagramas anidados salen como código (con su fuente) dentro de su lista y su cita.
        Assert.AreEqual(2, articulo.QuerySelectorAll("li pre code, blockquote pre code").Length);
        // Cada figura tiene título accesible (el de la página, DIAG-018) y su descripción.
        Assert.IsTrue(articulo.QuerySelectorAll("figure").All(figura => figura.GetAttribute("aria-label") == "Diagramas intercalados"));
        Assert.IsTrue(articulo.QuerySelectorAll("figure").All(figura => figura.QuerySelector("figcaption")!.TextContent.Length > 10));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-018: la vista de una página con un diagrama que declara accTitle y accDescr usa esos textos")]
    public void Diag018_LaVistaUsaElAccTitleYElAccDescrDelBloque()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "diagrama-accesible");
        cut.WaitForAssertion(() => Assert.AreEqual(1, cut.FindAll("figure.sb-diagram img").Count));
        var figura = cut.Find("figure.sb-diagram");
        Assert.AreEqual("Título propio del bloque", figura.GetAttribute("aria-label"));
        StringAssert.Contains(cut.Find("figcaption").TextContent, "Descripción propia del bloque");
        Assert.AreEqual("Título propio del bloque", cut.Find("figure img").GetAttribute("alt"));
    }

    [TestMethod]
    [Description("Issue #42, criterio 2: en la vista, los enlaces rotos se distinguen y las citas y enlaces válidos navegan")]
    public void Criterio2_LaVistaDistingueLosEnlacesRotosYLasCitasNavegan()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "inicio");
        var articulo = cut.Find("article");
        Assert.IsNotEmpty(articulo.QuerySelectorAll("a.sb-link:not(.sb-broken)"));
        // Una marca por cada referencia del núcleo que no está resuelta (wikilinks, citas e imágenes).
        var s = s_syntheticRunning.Content.Read();
        var rotas = s.Graph!.References.Count(r => r.From.Slug == "inicio" && r.From.Vault == "personal" &&
            r.Kind is ReferenceKind.Wikilink or ReferenceKind.Citation or ReferenceKind.Embed && r.State != ReferenceState.Resolved);
        Assert.AreEqual(7, rotas, "El núcleo cuenta siete referencias no resueltas en la página de prueba.");
        Assert.AreEqual(rotas, articulo.QuerySelectorAll(".sb-broken").Length);
        Assert.AreEqual(rotas, articulo.QuerySelectorAll(".sb-broken + .sb-mark").Length, "Cada una lleva su símbolo.");
        // Las citas válidas y los enlaces válidos navegan.
        Assert.AreEqual(2, articulo.QuerySelectorAll("a.sb-cite-link[href^='/fuentes#fuente-']").Length);
    }

    [TestMethod]
    [Description("Issue #42, UI-018: el panel de vista previa del wikilink válido, del roto y de la cita muestra título, resumen, motivo y enlace para crear")]
    public async Task Ui018_LaVistaPreviaMuestraTituloResumenMotivoYEnlaceParaCrear()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "inicio");
        var metodo = typeof(VaultView).GetMethod("PreviewAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        async Task<IRenderedComponent<IComponent>> Previsualizar(string clave)
        {
            var fragmento = await (Task<RenderFragment?>)metodo.Invoke(cut.Instance, [clave, CancellationToken.None])!;
            Assert.IsNotNull(fragmento, clave);
            return Render(fragmento);
        }

        var valida = await Previsualizar("page|Resolved|personal|nota-a|");
        Assert.AreEqual("Nota A", valida.Find("strong").TextContent);
        Assert.AreEqual("Resumen de la nota A.", valida.Find("p").TextContent);
        Assert.IsEmpty(valida.FindAll(".sb-preview-reason, a"));

        var rota = await Previsualizar("page|MissingTarget|personal|fantasma|");
        Assert.AreEqual("fantasma", rota.Find("strong").TextContent);
        Assert.IsNotNull(rota.Find(".sb-preview-reason"));
        var crear = rota.Find("a");
        Assert.AreEqual("/editar/personal/fantasma", crear.GetAttribute("href"));
        Assert.AreEqual(Textos["Reading_Create"].Value, crear.TextContent);

        var cita = await Previsualizar("cite|Resolved|personal|manual|");
        Assert.AreEqual("Resumen del manual", cita.Find("strong").TextContent);
        StringAssert.Contains(cita.Markup, "Resumen visible del manual.");

        // Una clave inventada no produce nada.
        var nada = await (Task<RenderFragment?>)metodo.Invoke(cut.Instance, ["basura", CancellationToken.None])!;
        Assert.IsNull(nada);
    }

    [TestMethod]
    [Description("Issue #42, UI-016, UI-020 y UI-015: la vista de una página muestra metadatos, enlaces entrantes, índice de encabezados y botón de edición")]
    public void Ui020_LaVistaMuestraMetadatosEnlacesEntrantesIndiceYEdicion()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "nota-a");
        Assert.AreEqual("Nota A", cut.Find("h1.text-bold").TextContent);
        Assert.AreEqual("/editar/personal/nota-a", cut.Find("a.btn[href^='/editar']").GetAttribute("href"));
        var lateral = cut.Find("aside");
        Assert.AreEqual(Textos["Reading_Side"].Value, lateral.GetAttribute("aria-label"));
        // Metadatos y enlaces entrantes de todos los vaults.
        StringAssert.Contains(lateral.TextContent, "Resumen de la nota A.");
        CollectionAssert.AreEqual(new[] { "personal", "vecino" }, lateral.QuerySelectorAll("h3").Select(h => h.TextContent).Distinct().ToArray());
        Assert.IsNotNull(lateral.QuerySelector("a[href='/vault/vecino/page/enlaza-dos-veces']"));
        Assert.IsNull(lateral.QuerySelector("a[href='/vault/personal/page/nota-a']"), "La propia página no es un enlace entrante.");
        // Índice con los encabezados (anclas con prefijo sec-).
        var indice = lateral.QuerySelectorAll("nav.p4b-toc a").Select(a => a.GetAttribute("href")!).ToArray();
        CollectionAssert.AreEqual(new[] { "#sec-nota-a", "#sec-sección-uno", "#sec-sección-dos" }, indice.Select(Uri.UnescapeDataString).ToArray());
        Assert.IsTrue(cut.FindAll("article [id]").Select(e => e.Id).Where(id => id!.StartsWith("sec-")).Count() >= 3);
        // El área de lectura tiene el idioma de la página.
        Assert.AreEqual("es", cut.Find("article").GetAttribute("lang"));
        Assert.AreEqual("en", Pagina("vecino", "guia-vecino").Find("article").GetAttribute("lang"));
    }

    [TestMethod]
    [Description("Issue #42, UI-018: una página o un vault que no existen se avisan con un enlace útil, sin excepción")]
    public void Ui018_UnaPaginaOUnVaultInexistenteSeAvisaConUnEnlace()
    {
        Preparar(s_syntheticRunning);
        var sinPagina = Pagina("personal", "no-existe");
        Assert.AreEqual(Textos["Reading_NotFound"].Value, sinPagina.Find(".alert h2, .alert .alert-heading").TextContent.Trim());
        Assert.AreEqual(ShellRoutes.VaultIndex("personal"), sinPagina.Find(".alert a").GetAttribute("href"));
        var sinVault = Pagina("noexiste", "x");
        Assert.AreEqual(ShellRoutes.Home, sinVault.Find(".alert a").GetAttribute("href"));
        // Una página con slug ambiguo (dos páginas, mismo slug) tampoco se adivina.
        var ambigua = Render<VaultView>(p => p.Add(c => c.vaultName, "vecino").Add(c => c.slug, "repetido"));
        Assert.IsNotEmpty(ambigua.FindAll(".alert"));
        Assert.IsEmpty(ambigua.FindAll("article"));
    }

    [TestMethod]
    [Description("Issue #42, UI-018 y REPO-013: con un vault no disponible, las referencias hacia él se distinguen de las rotas en la vista")]
    public void Ui018_UnVaultNoDisponibleSeDistingueEnLaVista()
    {
        Preparar(s_syntheticRunning, "default", new ShellVault("personal", "personal"), new ShellVault("remoto", "remoto", false, "sin red"));
        var cut = Pagina("personal", "inicio");
        Assert.IsNotNull(cut.Find("article [data-sb-preview^='unavailable|']"));
        Assert.IsNotEmpty(cut.FindAll("article .sb-unavailable"));
    }

    [TestMethod]
    [Description("Issue #42, SEC-036: la vista de una página hostil no lleva elementos ni atributos fuera de la lista cerrada")]
    public void Sec036_LaVistaDeUnaPaginaHostilNoLlevaElementosNiAtributosPeligrosos()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "seguridad");
        var problemas = PageRendererTests.Violations(ProseHtml(cut));
        Assert.IsEmpty(problemas, string.Join("; ", problemas));
        Assert.IsEmpty(cut.FindAll("article script, article iframe, article img, article style, article form, article object, article embed"));
        Assert.IsEmpty(cut.FindAll("article [onclick], article [onerror], article [onload], article [style]"));
        StringAssert.Contains(cut.Find("article").TextContent, "<script>alert('xss')</script>");
    }

    [TestMethod]
    [Description("Issue #42, criterio 4: las 19 páginas del vault de ejemplo se leen sin errores en tema claro y oscuro, con todos sus diagramas")]
    [DataRow("default")]
    [DataRow("dark")]
    public void Criterio4_LasPaginasDelVaultDeEjemploSeLeenSinErroresEnTemaClaroYOscuro(string tema)
    {
        Preparar(s_demoRunning, tema);
        var snapshot = s_demoRunning.Content.Read();
        var target = snapshot.Find("demo")!;
        var paginas = snapshot.Catalog(target).Pages;
        Assert.HasCount(19, paginas);
        var rotas = 0;
        var citas = 0;
        var diagramas = 0;
        foreach (var pagina in paginas)
        {
            var esperados = PageReading.Build(snapshot, target, pagina, new HashSet<string>(), key => key).Body.Segments.OfType<DiagramSegment>().Count();
            var cut = Pagina("demo", pagina.Slug);
            cut.WaitForAssertion(() => Assert.AreEqual(esperados, cut.FindAll("article figure.sb-diagram img").Count, $"{pagina.Slug}: diagramas dibujados"));
            Assert.IsEmpty(cut.FindAll(".alert"), $"{pagina.Slug}: no debe haber avisos de error");
            Assert.AreEqual(pagina.Frontmatter.Title, cut.Find("h1").TextContent, pagina.Slug);
            Assert.IsNotEmpty(cut.FindAll("aside .card"), $"{pagina.Slug}: metadatos");
            var prosa = string.Concat(cut.FindAll("article > .p4b-prose").Select(item =>
            {
                // El texto de una cita renderizada lleva corchetes alrededor del enlace: se descartan para buscar sintaxis cruda.
                var copia = (IElement)item.Clone(true);
                foreach (var cita in copia.QuerySelectorAll(".sb-cite").ToArray())
                {
                    cita.Remove();
                }
                return copia.TextContent;
            }));
            Assert.DoesNotContain("[[", prosa, $"{pagina.Slug}: un wikilink sin renderizar");
            Assert.DoesNotContain("[@", prosa, $"{pagina.Slug}: una cita sin renderizar");
            Assert.IsEmpty(PageRendererTests.Violations(ProseHtml(cut)), pagina.Slug);
            rotas += cut.FindAll("article .sb-broken").Count;
            citas += cut.FindAll("article a.sb-cite-link").Count;
            diagramas += esperados;
            // El tema se pasó a cada diagrama.
            Assert.IsTrue(JSInterop.Invocations.Where(i => i.Identifier == "sbrainMermaidRender").All(i => (string)i.Arguments[1]! == tema));
        }
        Assert.AreEqual(1, rotas, "Solo el enlace roto deliberado de «control-biologico».");
        Assert.AreEqual(17, citas, "Todas las citas del vault de ejemplo son válidas y navegables.");
        Assert.IsGreaterThanOrEqualTo(6, diagramas);
        Assert.IsGreaterThan(0, JSInterop.Invocations.Count(i => i.Identifier == "sbrainMermaidRender"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-018: la descripción accesible de un diagrama no enseña la sintaxis cruda de los wikilinks ni de las citas")]
    public void Diag018_LaDescripcionDeLosDiagramasDelVaultDeEjemploNoMuestraSintaxisDeWikilinkNiCita()
    {
        Preparar(s_demoRunning);
        var snapshot = s_demoRunning.Content.Read();
        var target = snapshot.Find("demo")!;
        var conSintaxis = new List<string>();
        foreach (var pagina in snapshot.Catalog(target).Pages)
        {
            foreach (var segmento in PageReading.Build(snapshot, target, pagina, new HashSet<string>(), key => key).Body.Segments.OfType<DiagramSegment>())
            {
                if (segmento.Block.AccessibleDescription.Contains("[[") || segmento.Block.AccessibleDescription.Contains("[@"))
                {
                    conSintaxis.Add($"{pagina.Slug}: {segmento.Block.AccessibleDescription}");
                }
            }
        }
        Assert.IsEmpty(conSintaxis, "La descripción llega a lectores de pantalla y al pie de la figura: " + string.Join(" | ", conSintaxis));
    }

    [TestMethod]
    [Description("Issue #42, criterio 4: al cambiar de tema, todos los diagramas de la página se vuelven a dibujar con el tema nuevo")]
    public async Task Criterio4_AlCambiarDeTemaTodosLosDiagramasDeLaPaginaSeRedibujan()
    {
        Preparar(s_syntheticRunning, "default");
        var cut = Pagina("personal", "diagramas");
        cut.WaitForAssertion(() => Assert.AreEqual(4, cut.FindAll("figure.sb-diagram img").Count));
        foreach (var diagrama in cut.FindComponents<MermaidDiagram>())
        {
            await diagrama.InvokeAsync(() => diagrama.Instance.OnThemeChanged("dark"));
        }
        var llamadas = JSInterop.Invocations.Where(i => i.Identifier == "sbrainMermaidRender").Select(i => (string)i.Arguments[1]!).ToArray();
        Assert.AreEqual(8, llamadas.Length);
        Assert.AreEqual(4, llamadas.Count(tema => tema == "dark"));
        Assert.AreEqual(4, cut.FindAll("figure.sb-diagram img").Count);
    }

    [TestMethod]
    [Description("Issue #42, criterio 4: los estilos de lectura usan las variables del tema y no colores fijos, así que sirven en claro y oscuro")]
    public void Criterio4_LosEstilosDeLecturaNoFijanColores()
    {
        var css = File.ReadAllText(Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service", "wwwroot", "sbrain.css"));
        var bloque = css[css.IndexOf("Lectura de páginas (#42)", StringComparison.Ordinal)..];
        Assert.IsGreaterThan(300, bloque.Length);
        Assert.IsEmpty(Regex.Matches(bloque, @"#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(").Select(match => match.Value).ToArray(), "Color fijo en los estilos de lectura.");
        Assert.Contains("var(--bs-", bloque);
        // Sin estilos en línea en el cuerpo de la vista (la CSP no admite <style>).
        Assert.DoesNotContain("<style", File.ReadAllText(Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service", "Components", "MermaidDiagram.razor")));
    }

    // ---------- UI-013, IDX-013, IDX-028: inicio, catálogo y cronología ----------

    [TestMethod]
    [Description("Issue #42, UI-013: el inicio del vault muestra título, idioma, páginas, fuentes pendientes, hallazgos y últimas entradas")]
    public void Ui013_ElInicioDelVaultMuestraSusDatos()
    {
        Preparar(s_demoRunning);
        var cut = Render<VaultHome>(p => p.Add(c => c.vaultName, "demo"));
        Assert.AreEqual("Huerto urbano (vault de ejemplo)", cut.Find("h1").TextContent);
        Assert.AreEqual(string.Format(Textos["Reading_Home_Subtitle"].Value, "demo", "es"), cut.Find("header p").TextContent);
        string Tarjeta(string clave) => cut.FindAll(".card").Single(card => card.QuerySelector("h2")!.TextContent == Textos[clave].Value).TextContent;
        StringAssert.Contains(Tarjeta("Reading_Home_Pages"), "19");
        StringAssert.Contains(Tarjeta("Reading_Home_PendingSources"), "1");
        // Los hallazgos reflejan el estado real del lint: sin resultados, el aviso; con ellos, un Badge por severidad.
        var estado = s_demoRunning.Installation.Lint.Status.Snapshot;
        if (estado is null)
        {
            StringAssert.Contains(Tarjeta("Reading_Home_Findings"), Textos["Reading_Home_NoLint"].Value);
        }
        else
        {
            Assert.IsNotEmpty(cut.FindAll(".card").Single(card => card.QuerySelector("h2")!.TextContent == Textos["Reading_Home_Findings"].Value).QuerySelectorAll(".badge")
                .Concat(cut.FindAll(".card p").Where(p => p.TextContent == Textos["Reading_Home_NoFindings"].Value)));
        }
        StringAssert.Contains(Tarjeta("Reading_Home_Proposals"), Textos["Reading_Home_ProposalsV1"].Value);
        Assert.AreEqual(VaultOverview.HomeEntries, cut.FindAll(".p4b-timeline-item").Count);
        Assert.AreEqual("/vault/demo/indice", cut.Find("a[href$='/indice']").GetAttribute("href"));
        Assert.AreEqual("/vault/demo/cronologia", cut.Find("a[href$='/cronologia']").GetAttribute("href"));
        Assert.AreEqual("/fuentes", cut.Find("a[href='/fuentes']").GetAttribute("href"));
        // Vault inexistente: aviso, sin excepción.
        var ausente = Render<VaultHome>(p => p.Add(c => c.vaultName, "noexiste"));
        StringAssert.Contains(ausente.Find(".alert").TextContent, Textos["Reading_Vault_NotFound"].Value);
    }

    [TestMethod]
    [Description("Issue #42, UI-013 y LINT-035: con resultados del lint, el inicio los cuenta por severidad con un Badge cada una")]
    public void Ui013_ElInicioMuestraLosHallazgosPorSeveridadCuandoElLintTieneResultados()
    {
        // La instalación en proceso no ejecuta el lint de forma determinista; se comprueba la presentación con el modelo.
        Preparar(s_demoRunning);
        var datos = VaultOverview.Home(s_demoRunning.Content.Read(), s_demoRunning.Content.Read().Find("demo")!,
            new LintRunResult(new LintSnapshot(DateTimeOffset.UtcNow, new Dictionary<string, string>(),
            [new("1", "broken-link", "warning", "m", new string('a', 40), "demo", "demo"), new("2", "orphan-page", "error", "m", new string('a', 40), "demo", "demo")])));
        CollectionAssert.AreEquivalent(new Dictionary<string, int> { ["warning"] = 1, ["error"] = 1 }, datos.Findings!.ToDictionary());
        foreach (var severidad in new[] { "error", "warning", "info" })
        {
            Assert.IsFalse(string.IsNullOrWhiteSpace(Textos["Reading_Severity_" + severidad].Value));
            Assert.IsFalse(Textos["Reading_Severity_" + severidad].ResourceNotFound);
        }
    }

    [TestMethod]
    [Description("Issue #42, IDX-013: el catálogo muestra un árbol por carpeta de dominio y una tabla con las 19 páginas")]
    public void Idx013_ElCatalogoMuestraElArbolDeCarpetasYLaTablaDePaginas()
    {
        Preparar(s_demoRunning);
        var cut = Render<VaultCatalogView>(p => p.Add(c => c.vaultName, "demo"));
        var raices = cut.FindAll("ul.p4b-treeview > li.p4b-treeview-item");
        CollectionAssert.AreEqual(new[] { "cultivos", "fuentes", "general", "notas", "plagas", "proyectos", "tecnicas" },
            raices.Select(item => item.QuerySelector(".p4b-treeview-text")!.TextContent.Replace(item.QuerySelector(".badge")!.TextContent, "")).ToArray());
        Assert.AreEqual(19, cut.FindAll("ul.p4b-treeview a[href^='/vault/demo/page/']").Count);
        Assert.IsTrue(raices.All(item => item.GetAttribute("aria-expanded") == "true"), "Las carpetas se ofrecen desplegadas.");
        var filas = cut.FindAll("table tbody tr");
        Assert.AreEqual(19, filas.Count);
        Assert.IsTrue(filas.All(fila => fila.QuerySelector("a[href^='/vault/demo/page/']") is not null));
        CollectionAssert.AreEqual(new[] { "Título", "Tipo", "Carpeta", "Resumen" }, cut.FindAll("table thead tr:first-child th").Select(th => th.TextContent.Trim()).ToArray());
        Assert.IsNotNull(cut.Find("ol.breadcrumb a[href='/vault/demo']"));
        var ausente = Render<VaultCatalogView>(p => p.Add(c => c.vaultName, "noexiste"));
        StringAssert.Contains(ausente.Find(".alert").TextContent, Textos["Reading_Vault_NotFound"].Value);
    }

    [TestMethod]
    [Description("Issue #42, IDX-013: la tabla del catálogo se filtra por tipo")]
    public void Idx013_LaTablaSeFiltraPorTipo()
    {
        Preparar(s_demoRunning);
        var cut = Render<VaultCatalogView>(p => p.Add(c => c.vaultName, "demo"));
        // Se espera al primer render completo y se vuelve a buscar el campo justo antes de cada evento: el componente se re-renderiza y el elemento anterior queda obsoleto.
        cut.WaitForAssertion(() => Assert.AreEqual(19, cut.FindAll("table tbody tr").Count));
        cut.WaitForAssertion(() => cut.Find("input[aria-label^='Filtrar por']").Input(Textos["Reading_Type_Diagram"].Value));
        cut.WaitForAssertion(() => Assert.AreEqual(6, cut.FindAll("table tbody tr").Count));
        Assert.IsTrue(cut.FindAll("table tbody tr").All(fila => fila.Children[1].TextContent == Textos["Reading_Type_Diagram"].Value));
        // Control positivo: un tipo sin páginas deja la tabla sin filas de datos.
        cut.WaitForAssertion(() => cut.Find("input[aria-label^='Filtrar por']").Input("zzz-no-existe"));
        cut.WaitForAssertion(() => Assert.IsTrue(cut.FindAll("table tbody tr").All(fila => fila.Children.Length < 4 || fila.Children[1].TextContent != Textos["Reading_Type_Diagram"].Value)));
        Assert.IsEmpty(cut.FindAll("table tbody tr a"));
    }

    [TestMethod]
    [Description("Issue #42, IDX-028: la cronología lista las entradas de log.md y se filtra por operación y por fechas")]
    public void Idx028_LaCronologiaListaLasEntradasYSeFiltra()
    {
        Preparar(s_demoRunning);
        var cut = Render<VaultTimelineView>(p => p.Add(c => c.vaultName, "demo"));
        Assert.AreEqual(5, cut.FindAll(".p4b-timeline-item").Count);
        CollectionAssert.AreEqual(new[] { "", "ingest", "register" }, cut.FindAll("#filtro-operacion option").Select(o => o.GetAttribute("value") ?? "").ToArray());
        cut.Find("#filtro-operacion").Change("ingest");
        Assert.AreEqual(2, cut.FindAll(".p4b-timeline-item").Count);
        cut.Find("#filtro-operacion").Change("");
        cut.Find("#filtro-desde").Change("2026-12-02");
        Assert.AreEqual(2, cut.FindAll(".p4b-timeline-item").Count, "Desde el 2 de diciembre: las dos ingestas.");
        cut.Find("#filtro-hasta").Change("2026-12-02");
        Assert.AreEqual(1, cut.FindAll(".p4b-timeline-item").Count, "Solo el día 2.");
        StringAssert.Contains(cut.Find(".p4b-timeline-title").TextContent, "Ficha de siembra del tomate");
        cut.Find("#filtro-operacion").Change("register");
        Assert.IsEmpty(cut.FindAll(".p4b-timeline-item"));
        StringAssert.Contains(cut.Markup, Textos["Reading_Timeline_Empty"].Value);
        var ausente = Render<VaultTimelineView>(p => p.Add(c => c.vaultName, "noexiste"));
        StringAssert.Contains(ausente.Find(".alert").TextContent, Textos["Reading_Vault_NotFound"].Value);
    }

    [TestMethod]
    [Description("Issue #42, UI-013: un vault sin cronología ni fuentes se ve igualmente, con ceros y sin entradas")]
    public void Ui013_UnVaultSinCronologiaSeVeConCerosYElAvisoDeVacio()
    {
        Preparar(s_syntheticRunning);
        var cut = Render<VaultHome>(p => p.Add(c => c.vaultName, "vecino"));
        Assert.AreEqual("vecino", cut.Find("h1").TextContent);
        Assert.AreEqual(Textos["Reading_Timeline_Empty"].Value, cut.Find("section p").TextContent);
        Assert.IsEmpty(cut.FindAll(".p4b-timeline-item"));
    }

    [TestMethod]
    [Description("Issue #42, UI-008: las vistas de lectura usan los textos en inglés con la cultura inglesa")]
    public void Ui008_LasVistasDeLecturaSeTraducenConLaCulturaIngles()
    {
        var anterior = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
            Preparar(s_demoRunning);
            var cut = Render<VaultHome>(p => p.Add(c => c.vaultName, "demo"));
            Assert.AreEqual("Pages", cut.FindAll("h2.h6")[0].TextContent);
            Assert.AreEqual("Pages", Textos["Reading_Home_Pages"].Value);
            var pagina = Pagina("demo", "control-biologico");
            StringAssert.Contains(pagina.Markup, "Incoming links");
            StringAssert.Contains(pagina.Find(".sb-broken + .sb-mark + .visually-hidden").TextContent, "broken reference");
        }
        finally
        {
            CultureInfo.CurrentUICulture = anterior;
        }
    }
}
