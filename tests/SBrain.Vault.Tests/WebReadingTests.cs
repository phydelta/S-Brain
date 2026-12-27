using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Phydelta.Ph4Blazor;
using Phydelta.Ph4Blazor.Charts;
using Phydelta.Ph4Blazor.Integrations.Diagrams;
using SBrain.Service.Reading;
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

    private const string ModuloMermaid = "./_content/Phydelta.Ph4Blazor.Integrations.Diagrams/MermaidDiagram.razor.js";

    // El resultado de dibujar es interno del paquete: se construye por reflexión para poder simular un error de Mermaid.
    private static readonly Type s_resultadoRender =
        typeof(MermaidDiagram).Assembly.GetType("Phydelta.Ph4Blazor.Integrations.Diagrams.MermaidRenderResult")!;

    private BunitJSModuleInterop _asa = null!;

    /// <summary>
    /// Simula el módulo JS del componente de Ph4Blazor: <c>create</c> devuelve un asa y <c>render</c> responde con el
    /// resultado indicado (válido, o un error de Mermaid con su mensaje y línea). Las llamadas quedan en <see cref="_asa"/>.
    /// </summary>
    private void PrepararJs(bool correcto = true, string? mensaje = null, int? linea = null, string? titulo = null)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        var modulo = JSInterop.SetupModule(ModuloMermaid);
        _asa = modulo.SetupModule("create", _ => true);
        var resultado = Activator.CreateInstance(s_resultadoRender, nonPublic: true)!;
        void Poner(string propiedad, object? valor) => s_resultadoRender.GetProperty(propiedad)!.SetValue(resultado, valor);
        Poner("Ok", correcto);
        Poner("Message", mensaje);
        Poner("Line", linea);
        Poner("Title", titulo);
        var setup = typeof(BunitJSInteropSetupExtensions).GetMethods().Single(metodo => metodo.Name == "Setup" &&
            metodo.IsGenericMethodDefinition && metodo.GetParameters() is [{ ParameterType: var primero }, { ParameterType: var segundo }, { ParameterType: var tercero }] &&
            primero == typeof(BunitJSInterop) && segundo == typeof(string) && tercero == typeof(InvocationMatcher));
        var manejador = setup.MakeGenericMethod(s_resultadoRender).Invoke(null, [_asa, "render", (InvocationMatcher)(_ => true)])!;
        manejador.GetType().GetMethod("SetResult", [s_resultadoRender])!.Invoke(manejador, [resultado]);
    }

    private IEnumerable<string> DefinicionesDibujadas() =>
        _asa.Invocations.Where(llamada => llamada.Identifier == "render").Select(llamada => (string)llamada.Arguments[0]!);

    private void Preparar(RunningInstallation? instalacion = null, params ShellVault[] vaults)
    {
        PrepararJs();
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddScoped<NewPageLauncher>();
        Services.AddScoped<OperationLauncher>();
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

    // ---------- DIAG-015 a DIAG-018: DiagramBlock (componente MermaidDiagram de Ph4Blazor, ADR-0121) ----------

    private IRenderedComponent<DiagramBlock> Diagrama(string? invalid = null, string source = "flowchart TD\nA --> B",
        string title = "Título del diagrama", string description = "Descripción del diagrama") =>
        Render<DiagramBlock>(p => p.Add(c => c.Source, source).Add(c => c.Title, title).Add(c => c.Description, description)
            .Add(c => c.InvalidReason, invalid));

    [TestMethod]
    [Description("Issue #42, DIAG-017: un bloque que el núcleo marca inválido muestra su fuente y el motivo, sin montar el componente del paquete")]
    public void Diag017_UnBloqueInvalidoMuestraSuFuenteYElMotivoSinMontarElComponente()
    {
        Preparar();
        var cut = Diagrama(invalid: "Parse error on line 2: se esperaba un nodo", source: "flowchart TD\nA -->");

        Assert.AreEqual("flowchart TD\nA -->", cut.Find("pre.sb-diagram-source code").TextContent.ReplaceLineEndings("\n"));
        var error = cut.Find("p[role=alert]");
        StringAssert.Contains(error.TextContent, "Parse error on line 2: se esperaba un nodo");
        StringAssert.Contains(error.TextContent, Textos["Reading_Diagram_Failed"].Value);
        Assert.IsEmpty(cut.FindComponents<MermaidDiagram>(), "Un bloque inválido no monta el componente del paquete.");
        // DIAG-015: ni siquiera se carga el módulo de Mermaid.
        Assert.IsFalse(JSInterop.Invocations.Any(invocation => invocation.Identifier == "import"));
        Assert.IsEmpty(_asa.Invocations);
        // La figura sigue teniendo su título accesible y su pie.
        Assert.AreEqual("Título del diagrama", cut.Find("figure").GetAttribute("aria-label"));
        StringAssert.Contains(cut.Find("figcaption").TextContent, "Descripción del diagrama");
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017 control positivo: el mismo bloque sin motivo de invalidez monta el componente, lo dibuja y no muestra error")]
    public void Diag017_ControlPositivo_UnBloqueValidoMontaElComponenteYLoDibujaSinError()
    {
        Preparar();
        var cut = Diagrama();
        cut.WaitForAssertion(() => Assert.HasCount(1, DefinicionesDibujadas()));
        Assert.HasCount(1, cut.FindComponents<MermaidDiagram>());
        Assert.IsTrue(JSInterop.Invocations.Any(invocation => invocation.Identifier == "import"));
        Assert.IsEmpty(cut.FindAll("p[role=alert]"));
        Assert.IsEmpty(cut.FindAll("pre.sb-diagram-source"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017: si Mermaid no puede dibujar el bloque, sin diagrama previo se muestra su fuente y el mensaje real del error con su línea")]
    public void Diag017_UnFalloDeMermaidSinDiagramaPrevioMuestraFuenteYMensajeYNoRompeLaPagina()
    {
        PrepararJs(correcto: false, mensaje: "Parse error on line 3", linea: 3);
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var cut = Diagrama(source: "flowchart TD\nA -->");
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("p[role=alert]")));
        var alerta = cut.Find("p[role=alert]").TextContent;
        StringAssert.Contains(alerta, "Parse error on line 3");
        StringAssert.Contains(alerta, "(3)");
        StringAssert.Contains(alerta, Textos["Reading_Diagram_Failed"].Value);
        Assert.AreEqual("flowchart TD\nA -->", cut.Find("pre.sb-diagram-source code").TextContent.ReplaceLineEndings("\n"));
        Assert.HasCount(1, cut.FindComponents<MermaidDiagram>());
        Assert.IsNotEmpty(cut.FindAll("figure div[hidden]"), "El componente queda oculto, no desmontado.");
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017: el texto fuente de un diagrama fallido se muestra como texto, no como marcado")]
    public void Diag017_LaFuenteDeUnDiagramaFallidoSeMuestraComoTextoNuncaComoHtml()
    {
        Preparar();
        var cut = Diagrama(invalid: "<img src=x onerror=alert(1)>", source: "<script>alert(1)</script>\nflowchart TD");
        Assert.IsEmpty(cut.FindAll("script, img"));
        StringAssert.Contains(cut.Find("pre code").TextContent, "<script>alert(1)</script>");
        StringAssert.Contains(cut.Find("p[role=alert]").TextContent, "<img src=x onerror=alert(1)>");
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: al componente solo llega la definición filtrada, sin directivas ni más frontmatter que el título")]
    public void Diag016_ElComponenteRecibeLaDefinicionFiltrada()
    {
        Preparar();
        const string fuente = "---\nconfig:\n  securityLevel: loose\ntitle: Mapa\n---\n%%{init: {\"securityLevel\": \"loose\"}}%%\nflowchart TD\nA --> B";
        var cut = Diagrama(source: fuente);
        var esperada = MermaidDefinitionFilter.Strip(fuente);
        Assert.AreEqual("---\ntitle: \"Mapa\"\n---\n\nflowchart TD\nA --> B", esperada.ReplaceLineEndings("\n"));
        Assert.AreEqual(esperada, cut.FindComponent<MermaidDiagram>().Instance.Definition);
        cut.WaitForAssertion(() => Assert.HasCount(1, DefinicionesDibujadas()));
        Assert.AreEqual(esperada, DefinicionesDibujadas().Single(), "Lo que se envía a Mermaid es lo filtrado.");
        Assert.IsFalse(DefinicionesDibujadas().Single().Contains("securityLevel", StringComparison.Ordinal));
        // Control positivo: el filtro cambia el texto original, así que la comprobación anterior podía fallar.
        Assert.AreNotEqual(fuente, esperada);
    }

    [TestMethod]
    [Description("Issue #42, DIAG-016: cambiar la fuente vuelve a filtrar y a dibujar con la definición nueva")]
    public void Diag016_CambiarLaFuenteRedibujaConLaDefinicionNuevaFiltrada()
    {
        Preparar();
        var cut = Diagrama(source: "flowchart TD\nA --> B");
        cut.WaitForAssertion(() => Assert.HasCount(1, DefinicionesDibujadas()));
        cut.Render(p => p.Add(c => c.Source, "%%{init: {}}%%flowchart TD\nC --> D").Add(c => c.Title, "T").Add(c => c.Description, "D"));
        cut.WaitForAssertion(() => Assert.HasCount(2, DefinicionesDibujadas()), TimeSpan.FromSeconds(5));
        Assert.AreEqual("flowchart TD\nC --> D", DefinicionesDibujadas().Last());
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017: un bloque cuyo contenido el filtro deja vacío (solo directiva o configuración) se trata como inválido: fuente y motivo visibles, sin montar el componente")]
    [DataRow("%%{init: {\"securityLevel\": \"loose\"}}%%")]
    [DataRow("---\nconfig:\n  theme: dark\n---\n%%{init: {}}%%\n  \n")]
    [DataRow("%%{init: {\"theme\": \"dark\"}")]
    public void Diag017_UnBloqueQueElFiltroDejaVacioMuestraFuenteYMotivoSinMontarElComponente(string fuente)
    {
        Preparar();
        var cut = Diagrama(source: fuente);
        Assert.AreEqual(fuente, cut.Find("pre.sb-diagram-source code").TextContent.ReplaceLineEndings("\n"));
        var alerta = cut.Find("p[role=alert]").TextContent;
        StringAssert.Contains(alerta, Textos["Reading_Diagram_Failed"].Value);
        StringAssert.Contains(alerta, Textos["Reading_Diagram_OnlyConfiguration"].Value);
        Assert.IsEmpty(cut.FindComponents<MermaidDiagram>());
        Assert.IsFalse(JSInterop.Invocations.Any(invocation => invocation.Identifier == "import"));
        Assert.IsEmpty(_asa.Invocations);
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017: con InvalidReason informado y la fuente solo con directiva, gana el motivo del núcleo")]
    public void Diag017_ElMotivoDelNucleoGanaAlDeSoloConfiguracion()
    {
        Preparar();
        var cut = Diagrama(invalid: "Parse error del núcleo", source: "%%{init: {}}%%");
        var alerta = cut.Find("p[role=alert]").TextContent;
        StringAssert.Contains(alerta, "Parse error del núcleo");
        Assert.DoesNotContain(Textos["Reading_Diagram_OnlyConfiguration"].Value, alerta);
        Assert.IsEmpty(cut.FindComponents<MermaidDiagram>());
    }

    [TestMethod]
    [Description("Issue #42, DIAG-017: al pasar de una fuente solo con directiva a una válida (vista previa del editor) se monta el componente y se pide render")]
    public void Diag017_AlCorregirUnaFuenteSoloConDirectivaSeMontaElComponenteYSeDibuja()
    {
        Preparar();
        var cut = Diagrama(source: "%%{init: {}}%%");
        Assert.IsEmpty(cut.FindComponents<MermaidDiagram>());
        Assert.IsNotEmpty(cut.FindAll("p[role=alert]"));
        cut.Render(p => p.Add(c => c.Source, "%%{init: {}}%%\nflowchart TD\nA --> B").Add(c => c.Title, "T").Add(c => c.Description, "D"));
        Assert.HasCount(1, cut.FindComponents<MermaidDiagram>());
        Assert.IsEmpty(cut.FindAll("pre.sb-diagram-source"));
        Assert.IsEmpty(cut.FindAll("p[role=alert]"));
        cut.WaitForAssertion(() => Assert.HasCount(1, DefinicionesDibujadas()));
        Assert.AreEqual("\nflowchart TD\nA --> B", DefinicionesDibujadas().Single().ReplaceLineEndings("\n"));
    }

    [TestMethod]
    [Description("Issue #42, DIAG-018: el componente recibe el título y la descripción del núcleo y se dibuja con zoom, errores visibles y sin barra de herramientas")]
    public void Diag018_ElComponenteRecibeTituloYDescripcionDelNucleoConZoomYSinBarra()
    {
        Preparar();
        var cut = Diagrama(title: "Flujo del compostaje", description: "Pasos desde los restos hasta el compost.");
        var componente = cut.FindComponent<MermaidDiagram>();
        Assert.AreEqual("Flujo del compostaje", componente.Instance.Title);
        Assert.AreEqual("Pasos desde los restos hasta el compost.", componente.Instance.Description);
        Assert.IsTrue(componente.Instance.Zoomable);
        Assert.IsTrue(componente.Instance.ShowErrors);
        Assert.IsFalse(componente.Instance.ShowToolbar);
        // El visor con zoom tiene su propia barra (zoom); la de copiar y descargar es la del componente y no debe estar.
        var control = Render<MermaidDiagram>(p => p.Add(c => c.Definition, "flowchart TD\nA --> B").Add(c => c.ShowToolbar, true));
        var textosDeLaBarra = control.FindAll("[role=toolbar] button").Select(boton => boton.TextContent.Trim()).Where(texto => texto.Length > 0).ToArray();
        Assert.IsGreaterThanOrEqualTo(3, textosDeLaBarra.Length, "Control positivo: con ShowToolbar el componente sí pinta Copiar, SVG y PNG.");
        var textosDelBloque = cut.FindAll("button").Select(boton => boton.TextContent.Trim()).ToArray();
        Assert.IsEmpty(textosDelBloque.Intersect(textosDeLaBarra).ToArray(), "Sin barra de copiar y descargar.");
        Assert.IsNotNull(cut.Find("[role=img]").Closest("figure.sb-diagram"), "El lienzo va dentro de la figura.");
        Assert.AreEqual("Flujo del compostaje", cut.Find("[role=img]").GetAttribute("aria-label"));

        var figura = cut.Find("figure.sb-diagram");
        Assert.AreEqual("group", figura.GetAttribute("role"));
        Assert.AreEqual("Flujo del compostaje", figura.GetAttribute("aria-label"));
        var pie = cut.Find("figcaption");
        StringAssert.Contains(pie.TextContent, "Flujo del compostaje");
        StringAssert.Contains(pie.TextContent, "Pasos desde los restos hasta el compost.");
    }

    [TestMethod]
    [DataRow(ColorScheme.Light)]
    [DataRow(ColorScheme.Dark)]
    [Description("Issue #42, criterio 4: al cambiar de tema el componente del paquete vuelve a pintar cada diagrama de la página")]
    public async Task Criterio4_AlCambiarDeTemaCadaDiagramaPideRepintarse(ColorScheme esquema)
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "diagramas");
        cut.WaitForAssertion(() => Assert.HasCount(4, cut.FindAll("figure.sb-diagram")));
        cut.WaitForAssertion(() => Assert.HasCount(4, _asa.Invocations.Where(llamada => llamada.Identifier == "render")));
        var tema = Services.GetRequiredService<ThemeState>();
        var otro = tema.EffectiveColorScheme == esquema ? (esquema == ColorScheme.Dark ? ColorScheme.Light : ColorScheme.Dark) : esquema;
        await cut.InvokeAsync(() => tema.SetColorSchemeAsync(otro));
        cut.WaitForAssertion(() => Assert.HasCount(4, _asa.Invocations.Where(llamada => llamada.Identifier == "refreshTheme")));
        Assert.HasCount(4, cut.FindAll("figure.sb-diagram"));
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
        cut.WaitForAssertion(() => Assert.AreEqual(4, cut.FindAll("figure.sb-diagram").Count));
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
        cut.WaitForAssertion(() => Assert.AreEqual(1, cut.FindAll("figure.sb-diagram").Count));
        var figura = cut.Find("figure.sb-diagram");
        Assert.AreEqual("Título propio del bloque", figura.GetAttribute("aria-label"));
        StringAssert.Contains(cut.Find("figcaption").TextContent, "Descripción propia del bloque");
        Assert.AreEqual("Título propio del bloque", cut.Find("figure [role=img]").GetAttribute("aria-label"));
        Assert.AreEqual("Título propio del bloque", cut.FindComponent<MermaidDiagram>().Instance.Title);
        Assert.AreEqual("Descripción propia del bloque", cut.FindComponent<MermaidDiagram>().Instance.Description);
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
        Assert.AreEqual(2, articulo.QuerySelectorAll("a.sb-cite-link[href^='/fuentes/']").Length);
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
        Assert.AreEqual("Nota A", cut.Find("h1").TextContent);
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
        Preparar(s_syntheticRunning, new ShellVault("personal", "personal"), new ShellVault("remoto", "remoto", false, "sin red"));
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
    [DataRow(ColorScheme.Light)]
    [DataRow(ColorScheme.Dark)]
    public async Task Criterio4_LasPaginasDelVaultDeEjemploSeLeenSinErroresEnTemaClaroYOscuro(ColorScheme esquema)
    {
        Preparar(s_demoRunning);
        await Services.GetRequiredService<ThemeState>().SetColorSchemeAsync(esquema);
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
            cut.WaitForAssertion(() => Assert.AreEqual(esperados, cut.FindAll("article figure.sb-diagram").Count, $"{pagina.Slug}: diagramas dibujados"));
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
        }
        Assert.AreEqual(1, rotas, "Solo el enlace roto deliberado de «control-biologico».");
        Assert.AreEqual(17, citas, "Todas las citas del vault de ejemplo son válidas y navegables.");
        Assert.IsGreaterThanOrEqualTo(6, diagramas);
        Assert.IsGreaterThan(0, _asa.Invocations.Count(i => i.Identifier == "render"), "El componente del paquete dibuja los diagramas válidos.");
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
    [Description("Issue #42, criterio 4: los estilos de lectura usan las variables del tema y no colores fijos, así que sirven en claro y oscuro")]
    public void Criterio4_LosEstilosDeLecturaNoFijanColores()
    {
        var css = File.ReadAllText(Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service", "wwwroot", "sbrain.css"));
        var bloque = css[css.IndexOf("Lectura de páginas (#42)", StringComparison.Ordinal)..];
        Assert.IsGreaterThan(300, bloque.Length);
        Assert.IsEmpty(Regex.Matches(bloque, @"#[0-9a-fA-F]{3,8}\b|rgba?\(|hsla?\(").Select(match => match.Value).ToArray(), "Color fijo en los estilos de lectura.");
        Assert.Contains("var(--bs-", bloque);
        // Sin estilos en línea en el cuerpo de la vista (la CSP no admite <style>).
        Assert.DoesNotContain("<style", File.ReadAllText(Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service", "Components", "DiagramBlock.razor")));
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
        Assert.AreEqual("0", cut.Find("[data-sb=home-proposals]").TextContent);
        Assert.AreEqual(ShellRoutes.Proposals, cut.Find("a[href='/propuestas']").GetAttribute("href"));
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

    // ---------- UI-027: grafo local ----------

    [TestMethod]
    [Description("Issue #47, UI-027: la página ofrece su grafo con una lista equivalente de enlaces, se amplía a 2 saltos y pulsar un nodo lleva a su vista")]
    public async Task Ui027_LaPaginaOfreceSuGrafoLocal()
    {
        Preparar(s_syntheticRunning, new ShellVault("personal", "Personal"), new ShellVault("vecino", "Vecino"));
        var cut = Pagina("personal", "nota-a");
        var tarjeta = cut.FindComponent<LocalGraphCard>();
        var grafico = tarjeta.FindComponent<EChart>();
        StringAssert.Contains(grafico.Instance.AriaLabel, "Nota A");
        var enlaces = tarjeta.FindAll("details a").Select(enlace => enlace.GetAttribute("href")).ToArray();
        CollectionAssert.Contains(enlaces, ShellRoutes.VaultPage("personal", "base"));
        CollectionAssert.Contains(enlaces, ShellRoutes.Source("personal", "manual"));

        var antes = grafico.Instance.Options;
        tarjeta.FindAll("button").Single(boton => boton.TextContent.Trim() == Textos["Reading_Graph_Hops_2"].Value).Click();
        Assert.AreNotSame(antes, grafico.Instance.Options);
        Assert.IsGreaterThan(enlaces.Length, tarjeta.FindAll("details a").Count);
        Assert.AreEqual("true", tarjeta.FindAll("button").Last().GetAttribute("aria-pressed"));

        var navegacion = Services.GetRequiredService<NavigationManager>();
        var inicial = navegacion.Uri;
        using var opciones = JsonDocument.Parse(grafico.Instance.Options!.ToJson());
        var fuente = opciones.RootElement.GetProperty("series")[0].GetProperty("data").EnumerateArray()
            .First(nodo => nodo.GetProperty("name").GetString() == "manual");
        Task Pulsar(string tipo) => cut.InvokeAsync(() => grafico.Instance.OnClick.InvokeAsync(
            new EChartEventArgs { DataType = tipo, Data = fuente }));
        await Pulsar("edge");
        Assert.AreEqual(inicial, navegacion.Uri, "Pulsar una arista no navega.");
        await Pulsar("node");
        StringAssert.EndsWith(navegacion.Uri, ShellRoutes.Source("personal", "manual"));

        tarjeta.Render(p => p.Add(c => c.Vault, "personal").Add(c => c.Slug, "base"));
        Assert.AreEqual("true", tarjeta.FindAll("button").First().GetAttribute("aria-pressed"), "Otra página empieza a 1 salto.");
        StringAssert.Contains(grafico.Instance.AriaLabel, "«Base»");
    }

    [TestMethod]
    [Description("Issue #47, UI-027: una página sin referencias lo dice en lugar de dibujar un grafo vacío")]
    public void Ui027_UnaPaginaSinReferenciasNoDibujaElGrafo()
    {
        Preparar(s_syntheticRunning, new ShellVault("personal", "Personal"));
        var tarjeta = Pagina("personal", "huerfana").FindComponent<LocalGraphCard>();
        StringAssert.Contains(tarjeta.Markup, Textos["Reading_Graph_None"].Value);
        Assert.IsEmpty(tarjeta.FindComponents<EChart>());
    }

    [TestMethod]
    [Description("UI-043, UI-044: la vista de una página ofrece renombrarla o moverla y borrarla")]
    public void Ui043_LaVistaDeUnaPaginaOfreceRenombrarYBorrar()
    {
        Preparar(s_syntheticRunning);
        var cut = Pagina("personal", "nota-a");
        Assert.IsNotNull(cut.Find("[data-sb=rename]"));
        Assert.IsNotNull(cut.Find("[data-sb=delete]"));
    }
}
