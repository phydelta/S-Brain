using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using SBrain.Service;
using SBrain.Service.Components;
using SBrain.Service.Components.Pages;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #44: la vista de búsqueda (<see cref="SearchPage"/>) con bUnit sobre la instalación real en proceso. Cubre
/// UI-026, SRCH-011 y SRCH-013 y el criterio «pruebas bUnit de cada vista con estado vacío y con datos»: sin consulta,
/// sin resultados, con error, con resultados, con <c>?q=</c> y <c>?vault=</c>, con filtros y con paginación.
/// </summary>
[TestClass]
public sealed class WebSearchTests : BunitContext
{
    private const int Pagina = 20;
    private const int Paginables = 45;

    private static ReadingWorld s_world = null!;
    private static RunningInstallation s_running = null!;

    [ClassInitialize]
    public static async Task Prepare(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
        // Páginas que comparten un término raro, para paginar con el límite real de la vista (20 por página).
        for (var i = 1; i <= Paginables; i++)
        {
            s_world.Fixture.Write($"personal/wiki/paginable-{i:00}.md",
                ReadingWorld.Note($"Paginable {i:00}", "Texto con la rara avellana-" + "zz" + " número " + i + ".\n",
                    "tags: [fruto]\n"));
        }
        s_world.Fixture.Write("personal/wiki/hostil-44.md", ReadingWorld.Note("Hostil 44",
            "Contiene <script>alert('xss')</script> y un termino-alerta-xss <b>negrita</b>.\n"));
        s_world.Fixture.Write("vecino/wiki/fruto-vecino.md", ReadingWorld.Note("Fruto del vecino",
            "La avellana-zz del vecino, en inglés: hazelnut.\n", "tags: [fruto]\n"));
        s_world.Commit();
        s_running = await RunningInstallation.StartAsync(s_world);
        await EsperarIndicesAsync();
    }

    [ClassCleanup]
    public static async Task Clean()
    {
        await s_running.DisposeAsync();
        s_world.Dispose();
    }

    private static async Task EsperarIndicesAsync()
    {
        var limite = DateTime.UtcNow.AddSeconds(90);
        while (true)
        {
            var resultado = s_running.Installation.Search(new VaultSearchRequest("avellana-zz", Limit: 1));
            if (resultado.Error is null && resultado.Results.Count > 0)
            {
                return;
            }
            Assert.IsTrue(DateTime.UtcNow < limite, "Los índices de búsqueda no estuvieron listos en 90 s: " + resultado.Error?.Code);
            await Task.Delay(200);
        }
    }

    private sealed class Datos(params ShellVault[] vaults) : IShellData
    {
        public IReadOnlyList<ShellVault> Vaults() => vaults;
        public ShellCounters Counters() => new(0, 0);
    }

    private void Preparar()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddScoped<NewPageLauncher>();
        Services.AddScoped<OperationLauncher>();
        Services.AddSingleton(s_running.Content);
        Services.AddSingleton(s_running.Installation);
        Services.AddSingleton<IShellData>(new Datos(new ShellVault("personal", "Personal"), new ShellVault("vecino", "Vecino"),
            new ShellVault("roto", "Roto", false, "no disponible")));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<SearchTexts> Textos => Services.GetRequiredService<IStringLocalizer<SearchTexts>>();

    private IRenderedComponent<SearchPage> Buscar(string? consulta = null, string? vault = null)
    {
        var consultaUrl = new List<string>();
        if (consulta is not null)
        {
            consultaUrl.Add("q=" + Uri.EscapeDataString(consulta));
        }
        if (vault is not null)
        {
            consultaUrl.Add("vault=" + Uri.EscapeDataString(vault));
        }
        var navegacion = Services.GetRequiredService<NavigationManager>();
        navegacion.NavigateTo("/buscar" + (consultaUrl.Count == 0 ? "" : "?" + string.Join('&', consultaUrl)));
        return Render<SearchPage>();
    }

    // ---------- Utilidades ----------

    private static string[] Titulos(IRenderedComponent<SearchPage> cut) =>
        [.. cut.FindAll("[data-sb=search-hit] h2 a").Select(enlace => enlace.TextContent.Trim())];

    private static string[] Rutas(IRenderedComponent<SearchPage> cut) =>
        [.. cut.FindAll("[data-sb=search-hit] h2 a").Select(enlace => enlace.GetAttribute("href")!)];

    private static string TitularDeLaVista(IRenderedComponent<SearchPage> cut) => cut.Find("[data-sb=search-results]").TextContent;

    private static IElement Control(IRenderedComponent<SearchPage> cut, string etiqueta)
    {
        var label = cut.FindAll("label").Single(candidata => candidata.TextContent.Trim() == etiqueta);
        var id = label.GetAttribute("for")!;
        // Los campos de texto sin id se localizan dentro del mismo bloque que su etiqueta.
        return cut.FindAll($"#{id}").SingleOrDefault() ?? label.ParentElement!.QuerySelector("input,select")!;
    }

    private static List<string> RutasDe(VaultSearchResult resultado) =>
        [.. resultado.Results.Select(hit => ShellRoutes.VaultPage(hit.Vault, hit.Slug))];

    private static VaultSearchResult Directa(string consulta, IReadOnlyCollection<string>? vaults = null,
        IReadOnlyCollection<PageType>? tipos = null, string? carpeta = null, IReadOnlyCollection<string>? etiquetas = null,
        string? idioma = null, int offset = 0) =>
        s_running.Installation.Search(new VaultSearchRequest(consulta, vaults, tipos, carpeta, etiquetas, idioma, Pagina, offset));

    private void Enviar(IRenderedComponent<SearchPage> cut) => cut.Find("form[data-sb=search-form]").Submit();

    // ---------- Estados vacíos y de error (UI-026) ----------

    [TestMethod]
    [Description("Issue #44, UI-026: sin consulta la vista muestra el estado vacío de inicio y ningún resultado, con el formulario completo")]
    public void Ui026_SinConsultaMuestraElEstadoVacioDeInicio()
    {
        Preparar();
        var cut = Buscar();

        StringAssert.Contains(cut.Find("[data-sb=search-results]").TextContent, Textos["Search_Idle_Title"].Value);
        Assert.IsEmpty(cut.FindAll("[data-sb=search-hit]"));
        Assert.IsEmpty(cut.FindAll("[data-sb=search-count]"));
        Assert.IsEmpty(cut.FindAll("mark"));
        Assert.IsNotNull(cut.Find("form[data-sb=search-form]"));
        Assert.AreEqual("", cut.Find("#buscar-consulta").GetAttribute("value") ?? "");
    }

    [TestMethod]
    [Description("Issue #44, UI-026: enviar el formulario con la consulta vacía o en blanco vuelve al estado vacío de inicio")]
    public void Ui026_UnaConsultaEnBlancoNoBuscaYVuelveAlEstadoDeInicio()
    {
        Preparar();
        var cut = Buscar("avellana-zz");
        Assert.IsNotEmpty(cut.FindAll("[data-sb=search-hit]"), "Control: con consulta hay resultados.");

        cut.Find("#buscar-consulta").Change("   ");
        Enviar(cut);

        Assert.IsEmpty(cut.FindAll("[data-sb=search-hit]"));
        StringAssert.Contains(cut.Find("[data-sb=search-results]").TextContent, Textos["Search_Idle_Title"].Value);
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-011: una consulta sin coincidencias muestra el estado vacío «sin resultados» con la consulta")]
    public void Ui026_SinResultadosMuestraElEstadoVacioConLaConsulta()
    {
        Preparar();
        var cut = Buscar("zzzinexistentezzz");

        var texto = TitularDeLaVista(cut);
        StringAssert.Contains(texto, Textos["Search_None_Title"].Value);
        StringAssert.Contains(texto, "zzzinexistentezzz");
        Assert.IsEmpty(cut.FindAll("[data-sb=search-hit]"));
        Assert.IsEmpty(cut.FindAll("[data-sb=search-count]"));
        Assert.IsEmpty(cut.FindAll("[role=alert]"), "Sin resultados no es un error.");
    }

    [TestMethod]
    [Description("Issue #44, UI-026: una consulta que el motor rechaza muestra el error con su código y no resultados")]
    public void Ui026_UnaConsultaRechazadaMuestraElErrorConSuCodigo()
    {
        Preparar();
        // Sin ninguna palabra buscable el motor responde invalid-arguments.
        Assert.AreEqual("invalid-arguments", Directa("!!! ???").Error?.Code, "Precondición: el motor la rechaza.");

        var cut = Buscar("!!! ???");

        var alerta = cut.Find("[data-sb=search-results] [role=alert], [data-sb=search-results] .alert");
        StringAssert.Contains(alerta.TextContent, Textos["Search_Error"].Value);
        StringAssert.Contains(alerta.TextContent, "invalid-arguments");
        Assert.IsEmpty(cut.FindAll("[data-sb=search-hit]"));
        Assert.IsFalse(TitularDeLaVista(cut).Contains(Textos["Search_None_Title"].Value, StringComparison.Ordinal),
            "Un error no se presenta como «sin resultados».");
    }

    // ---------- Con datos: ?q=, ?vault= y contenido de cada resultado (UI-026, SRCH-013) ----------

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-013: ?q= se aplica al formulario y cada resultado muestra título enlazado, vault, tipo, carpeta y fragmento resaltado")]
    public void Ui026_ConQueryMuestraResultadosConTituloVaultTipoCarpetaYFragmento()
    {
        Preparar();
        var cut = Buscar("hazelnut");

        Assert.AreEqual("hazelnut", cut.Find("#buscar-consulta").GetAttribute("value"));
        var hit = cut.Find("[data-sb=search-hit]");
        var enlace = hit.QuerySelector("h2 a")!;
        Assert.AreEqual("Fruto del vecino", enlace.TextContent.Trim());
        Assert.AreEqual(ShellRoutes.VaultPage("vecino", "fruto-vecino"), enlace.GetAttribute("href"));
        var texto = hit.TextContent;
        StringAssert.Contains(texto, "Vecino", "Falta el título del vault.");
        StringAssert.Contains(texto, "Concepto", "Falta el tipo traducido.");
        StringAssert.Contains(texto, "wiki", "Falta la carpeta.");
        var marcas = hit.QuerySelectorAll("[data-sb=search-snippet] mark").Select(marca => marca.TextContent).ToArray();
        CollectionAssert.AreEqual(new[] { "hazelnut" }, marcas);
        StringAssert.Contains(hit.QuerySelector("[data-sb=search-snippet]")!.TextContent, "hazelnut");
        Assert.AreEqual("Resultados 1 a 1", cut.Find("[data-sb=search-count]").TextContent.Trim());
        Assert.IsEmpty(cut.FindAll("nav[aria-label=Paginación]"), "Con un solo resultado no hay paginación.");
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-011: ?vault= preselecciona el vault y limita los resultados a él; sin ?vault= se busca en todos")]
    public void Ui026_ConVaultEnLaUrlSoloBuscaEnEseVault()
    {
        Preparar();
        var todos = Buscar("avellana-zz");
        Assert.IsTrue(Rutas(todos).Any(ruta => ruta.StartsWith("/vault/vecino/", StringComparison.Ordinal)), "Control: sin ?vault= aparece el vecino.");
        Assert.IsTrue(Rutas(todos).Any(ruta => ruta.StartsWith("/vault/personal/", StringComparison.Ordinal)));

        using var otro = new BunitContext();
        Preparar2(otro);
        var cut = BuscarEn(otro, "avellana-zz", "vecino");
        CollectionAssert.AreEqual(new[] { ShellRoutes.VaultPage("vecino", "fruto-vecino") },
            cut.FindAll("[data-sb=search-hit] h2 a").Select(enlace => enlace.GetAttribute("href")!).ToArray());
        Assert.AreEqual("vecino", cut.FindAll("select").First().GetAttribute("value") ?? cut.FindAll("select option[selected]").FirstOrDefault()?.GetAttribute("value"));
    }

    private void Preparar2(BunitContext contexto)
    {
        contexto.JSInterop.Mode = JSRuntimeMode.Loose;
        contexto.Services.AddLocalization(o => o.ResourcesPath = "Resources");
        contexto.Services.AddPh4Blazor();
        contexto.Services.AddScoped<NewPageLauncher>();
        contexto.Services.AddScoped<OperationLauncher>();
        contexto.Services.AddSingleton(s_running.Content);
        contexto.Services.AddSingleton(s_running.Installation);
        contexto.Services.AddSingleton<IShellData>(new Datos(new ShellVault("personal", "Personal"), new ShellVault("vecino", "Vecino")));
        contexto.Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private static IRenderedComponent<SearchPage> BuscarEn(BunitContext contexto, string consulta, string vault)
    {
        contexto.Services.GetRequiredService<NavigationManager>()
            .NavigateTo($"/buscar?q={Uri.EscapeDataString(consulta)}&vault={Uri.EscapeDataString(vault)}");
        return contexto.Render<SearchPage>();
    }

    [TestMethod]
    [Description("Issue #44, UI-026: el selector de vault solo ofrece los vaults disponibles")]
    public void Ui026_ElSelectorDeVaultNoOfreceLosNoDisponibles()
    {
        Preparar();
        var cut = Buscar();

        var opciones = Control(cut, Textos["Search_Vault"].Value).QuerySelectorAll("option").Select(opcion => opcion.GetAttribute("value") ?? "").ToArray();
        CollectionAssert.AreEqual(new[] { "", "personal", "vecino" }, opciones);
    }

    [TestMethod]
    [Description("Issue #44, SEC-036, SRCH-013: el contenido con <script> o <b> nunca llega al fragmento como marcado: el fragmento es texto plano y el término buscado se resalta")]
    public void Sec036_ElFragmentoNuncaIntroduceMarcadoDelContenido()
    {
        Preparar();
        // El índice guarda texto plano (SRCH-013): las etiquetas del contenido no llegan al fragmento. La codificación del
        // texto que sí traiga caracteres especiales se prueba en SearchHighlightTests.Sec036_*.
        var cut = Buscar("termino-alerta-xss");

        var snippet = cut.Find("[data-sb=search-snippet]");
        Assert.IsEmpty(cut.FindAll("[data-sb=search-results] script"));
        Assert.IsEmpty(snippet.QuerySelectorAll("b, script, img, iframe"));
        Assert.IsFalse(snippet.InnerHtml.Contains("<script", StringComparison.OrdinalIgnoreCase));
        Assert.IsFalse(snippet.InnerHtml.Contains("<b>", StringComparison.OrdinalIgnoreCase));
        Assert.IsNotEmpty(snippet.QuerySelectorAll("mark"), "El término se sigue resaltando.");
        CollectionAssert.AreEqual(new[] { "xss", "termino", "alerta", "xss" },
            snippet.QuerySelectorAll("mark").Select(marca => marca.TextContent).ToArray());
    }

    // ---------- Paginación (UI-026): el Offset correcto ----------

    [TestMethod]
    [Description("Issue #44, UI-026: la primera página muestra 20 resultados y ofrece la siguiente; cada página pide su Offset (0, 20, 40)")]
    public void Ui026_LaPaginacionPideElOffsetDeCadaPagina()
    {
        Preparar();
        var cut = Buscar("avellana-zz");
        var primera = Directa("avellana-zz", offset: 0);
        var segunda = Directa("avellana-zz", offset: Pagina);
        var tercera = Directa("avellana-zz", offset: 2 * Pagina);
        Assert.AreEqual(Pagina, primera.Results.Count, "Precondición: hay más de una página.");
        Assert.IsTrue(primera.HasMore);

        CollectionAssert.AreEqual(RutasDe(primera), Rutas(cut));
        Assert.AreEqual("Resultados 1 a 20", cut.Find("[data-sb=search-count]").TextContent.Trim());
        Assert.IsNotNull(cut.Find("nav[aria-label=Paginación]"));

        Siguiente(cut);
        CollectionAssert.AreEqual(RutasDe(segunda), Rutas(cut), "La página 2 debe empezar en el resultado 21 (Offset 20).");
        Assert.AreEqual("Resultados 21 a 40", cut.Find("[data-sb=search-count]").TextContent.Trim());
        Assert.IsFalse(Rutas(cut).Intersect(RutasDe(primera)).Any(), "Ningún resultado se repite entre páginas.");

        Siguiente(cut);
        CollectionAssert.AreEqual(RutasDe(tercera), Rutas(cut));
        Assert.AreEqual($"Resultados 41 a {2 * Pagina + tercera.Results.Count}", cut.Find("[data-sb=search-count]").TextContent.Trim());
        Assert.IsFalse(tercera.HasMore);
        Assert.IsTrue(cut.Find("button[aria-label='Página siguiente']").HasAttribute("disabled"), "En la última página no hay siguiente.");
    }

    [TestMethod]
    [Description("Issue #44, UI-026: cambiar el cuadro de consulta sin enviar y pulsar «Página siguiente» pagina la consulta enviada, con su resaltado")]
    public void Ui026_PaginarUsaLaConsultaEnviadaNoLaEscritaSinEnviar()
    {
        Preparar();
        var cut = Buscar("avellana-zz");
        var segunda = Directa("avellana-zz", offset: Pagina);
        Assert.IsTrue(Directa("avellana-zz").HasMore, "Precondición: más de una página.");
        // «número» está en el fragmento de los resultados: si el resaltado usara lo escrito, se marcaría.
        Control(cut, Textos["Search_Query"].Value).Change("número");

        Siguiente(cut);

        CollectionAssert.AreEqual(RutasDe(segunda), Rutas(cut), "Página 2 de «avellana-zz», no de lo escrito después.");
        Assert.AreEqual("Resultados 21 a 40", cut.Find("[data-sb=search-count]").TextContent.Trim());
        var marcadas = cut.FindAll("[data-sb=search-snippet] mark").Select(m => m.TextContent.ToLowerInvariant()).Distinct().ToArray();
        CollectionAssert.IsSubsetOf(marcadas, new[] { "avellana", "zz" }, "Solo los términos de la consulta enviada.");
        Assert.IsNotEmpty(marcadas, "Control positivo: la consulta enviada sí se resalta.");
    }

    [TestMethod]
    [Description("Issue #44, UI-026: volver a una página anterior vuelve a pedir su Offset")]
    public void Ui026_VolverALaPaginaAnteriorRecuperaLosPrimerosResultados()
    {
        Preparar();
        var cut = Buscar("avellana-zz");
        var inicial = Rutas(cut);
        Siguiente(cut);
        Assert.AreNotEqual(string.Join('|', inicial), string.Join('|', Rutas(cut)));

        cut.Find("button[aria-label='Página anterior']").Click();

        CollectionAssert.AreEqual(inicial, Rutas(cut));
        Assert.AreEqual("Resultados 1 a 20", cut.Find("[data-sb=search-count]").TextContent.Trim());
    }

    private static void Siguiente(IRenderedComponent<SearchPage> cut) => cut.Find("button[aria-label='Página siguiente']").Click();

    // ---------- Filtros (SRCH-011): se comparan con la búsqueda directa del motor ----------

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-011: el filtro de vault del formulario restringe la búsqueda igual que el motor")]
    public void Srch011_ElFiltroDeVaultDelFormularioRestringeLosResultados()
    {
        Preparar();
        var cut = Buscar("avellana-zz");

        Control(cut, Textos["Search_Vault"].Value).Change("vecino");
        Enviar(cut);

        CollectionAssert.AreEqual(RutasDe(Directa("avellana-zz", ["vecino"])), Rutas(cut));
        Assert.HasCount(1, Rutas(cut));
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-011: el filtro de tipo se aplica; un tipo sin páginas coincidentes da «sin resultados» (control positivo con concept)")]
    public void Srch011_ElFiltroDeTipoSeAplica()
    {
        Preparar();
        var cut = Buscar("avellana-zz");
        var tipo = Control(cut, Textos["Search_Type"].Value);

        tipo.Change(nameof(PageType.Concept));
        Enviar(cut);
        CollectionAssert.AreEqual(RutasDe(Directa("avellana-zz", tipos: [PageType.Concept])), Rutas(cut));
        Assert.IsNotEmpty(Rutas(cut), "Control positivo: el tipo concept sí tiene resultados.");

        Control(cut, Textos["Search_Type"].Value).Change(nameof(PageType.Source));
        Enviar(cut);
        Assert.IsEmpty(cut.FindAll("[data-sb=search-hit]"));
        StringAssert.Contains(TitularDeLaVista(cut), Textos["Search_None_Title"].Value);
        Assert.AreEqual(0, Directa("avellana-zz", tipos: [PageType.Source]).Results.Count, "El motor coincide.");
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-011: el filtro de idioma se aplica (es y en son disjuntos aquí)")]
    public void Srch011_ElFiltroDeIdiomaSeAplica()
    {
        Preparar();
        var cut = Buscar("avellana-zz");

        Control(cut, Textos["Search_Language"].Value).Change("en");
        Enviar(cut);
        CollectionAssert.AreEqual(RutasDe(Directa("avellana-zz", idioma: "en")), Rutas(cut));
        CollectionAssert.AreEqual(new[] { ShellRoutes.VaultPage("vecino", "fruto-vecino") }, Rutas(cut));

        Control(cut, Textos["Search_Language"].Value).Change("es");
        Enviar(cut);
        CollectionAssert.AreEqual(RutasDe(Directa("avellana-zz", idioma: "es")), Rutas(cut));
        Assert.IsFalse(Rutas(cut).Any(ruta => ruta.Contains("/vecino/", StringComparison.Ordinal)));
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-011: las etiquetas separadas por comas o espacios se combinan y exigen todas")]
    public void Srch011_ElFiltroDeEtiquetasExigeTodas()
    {
        Preparar();
        var cut = Buscar("avellana-zz");

        Control(cut, Textos["Search_Tags"].Value).Change("fruto");
        Enviar(cut);
        CollectionAssert.AreEqual(RutasDe(Directa("avellana-zz", etiquetas: ["fruto"])), Rutas(cut));
        Assert.IsNotEmpty(Rutas(cut), "Control positivo: la etiqueta fruto existe.");

        Control(cut, Textos["Search_Tags"].Value).Change("fruto, inexistente");
        Enviar(cut);
        Assert.IsEmpty(cut.FindAll("[data-sb=search-hit]"), "Una página debe tener todas las etiquetas.");
        Assert.AreEqual(0, Directa("avellana-zz", etiquetas: ["fruto", "inexistente"]).Results.Count);
    }

    [TestMethod]
    [Description("Issue #44, UI-026, SRCH-011: la carpeta solo se puede usar con un vault elegido y filtra por ella")]
    public void Srch011_LaCarpetaSoloSeUsaConUnVaultElegido()
    {
        Preparar();
        var cut = Buscar("avellana-zz");
        Assert.IsTrue(Control(cut, Textos["Search_Folder"].Value).HasAttribute("disabled"), "Sin vault la carpeta está desactivada.");

        Control(cut, Textos["Search_Vault"].Value).Change("personal");
        Assert.IsFalse(Control(cut, Textos["Search_Folder"].Value).HasAttribute("disabled"));
        Control(cut, Textos["Search_Folder"].Value).Change("wiki");
        Enviar(cut);
        CollectionAssert.AreEqual(RutasDe(Directa("avellana-zz", ["personal"], carpeta: "wiki")), Rutas(cut));
        Assert.IsNotEmpty(Rutas(cut), "Control positivo: la carpeta wiki existe.");

        Control(cut, Textos["Search_Folder"].Value).Change("wiki/otra");
        Enviar(cut);
        Assert.IsEmpty(cut.FindAll("[data-sb=search-hit]"));
    }

    [TestMethod]
    [Description("Issue #44, UI-026: cambiar de filtro y buscar de nuevo vuelve a la primera página")]
    public void Ui026_UnaNuevaBusquedaVuelveALaPrimeraPagina()
    {
        Preparar();
        var cut = Buscar("avellana-zz");
        Siguiente(cut);
        Assert.AreEqual("Resultados 21 a 40", cut.Find("[data-sb=search-count]").TextContent.Trim());

        Enviar(cut);

        Assert.AreEqual("Resultados 1 a 20", cut.Find("[data-sb=search-count]").TextContent.Trim());
    }

    [TestMethod]
    [Description("Issue #44, UI-010: cada etiqueta del formulario de búsqueda apunta a un control existente (WCAG 1.3.1, 3.3.2)")]
    public void Ui010_CadaEtiquetaDelFormularioApuntaAUnControlExistente()
    {
        Preparar();
        var cut = Buscar();

        foreach (var etiqueta in cut.FindAll("form[data-sb=search-form] label"))
        {
            var destino = etiqueta.GetAttribute("for");
            Assert.IsFalse(string.IsNullOrEmpty(destino), $"La etiqueta «{etiqueta.TextContent.Trim()}» no tiene for.");
            Assert.HasCount(1, cut.FindAll("#" + destino),
                $"La etiqueta «{etiqueta.TextContent.Trim()}» apunta a #{destino}, que no existe en el formulario.");
        }
    }
}
