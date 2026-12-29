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
/// Issue #44: la lista de fuentes (<see cref="SourcesPage"/>) y la vista de una fuente (<see cref="SourceView"/>) con
/// bUnit sobre la instalación real en proceso. Cubre UI-029, UI-030, ING-018, ING-019, ING-020 y SEC-039 y el criterio
/// «pruebas bUnit de cada vista con estado vacío y con datos». El mundo es de solo lectura: las pruebas que registran
/// fuentes están en <see cref="WebSourceFormsTests"/>.
/// </summary>
[TestClass]
public sealed class WebSourcesTests : BunitContext
{
    private static ReadingWorld s_world = null!;
    private static RunningInstallation s_running = null!;

    [ClassInitialize]
    public static async Task Prepare(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
        var f = s_world.Fixture;
        f.Write("personal/raw/notas/pendiente-local.md", "# Pendiente local\n\nTexto de una fuente sin resumir.\n");
        f.Write("vecino/raw/notas/pendiente-vecino.md", "# Pendiente del vecino\n\nSource not yet summarized.\n");
        f.Write("personal/raw/notas/grande.md", string.Concat(Enumerable.Range(1, 4000).Select(i => $"linea {i:0000}\n")));
        f.Write("personal/raw/datos/sin-texto.txt", new byte[] { 0xFF, 0xFE, 0xFA, 0x80 });
        f.Write("personal/wiki/cita-pendientes.md", ReadingWorld.Note("Cita pendientes", "Cita [@vecino:pendiente-vecino] y [@pendiente-local].\n"));
        f.Write("vecino/wiki/cita-local.md", ReadingWorld.Note("Cita local", "Cita [@personal:pendiente-local].\n"));
        f.CreateVault("completo", "es");
        f.Write("completo/raw/notas/hecho.md", "# Hecho\n\nFuente ya resumida.\n");
        f.Write("completo/wiki/hecho-resumen.md", ReadingWorld.Note("Hecho resumen", "Resumen.\n", "source: hecho\nsummary: Resumen.\n", "source"));
        f.CreateVault("vacio", "es");
        s_world.Commit();
        s_running = await RunningInstallation.StartAsync(s_world);
    }

    [ClassCleanup]
    public static async Task Clean()
    {
        await s_running.DisposeAsync();
        s_world.Dispose();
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
        Services.AddSingleton(s_running.Options);
        Services.AddSingleton<IShellData>(new Datos());
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<SourcesTexts> Textos => Services.GetRequiredService<IStringLocalizer<SourcesTexts>>();

    // ---------- Utilidades ----------

    private static IElement Seccion(IRenderedComponent<SourcesPage> cut, string vault) =>
        cut.Find($"[data-sb=sources-vault][data-vault={vault}]");

    private static IReadOnlyList<string> Claves(IElement seccion) =>
        [.. seccion.QuerySelectorAll("tbody tr").Select(fila => fila.QuerySelector("td a[id^=fuente-]")!.TextContent.Trim())];

    private static IElement Fila(IElement seccion, string citeKey) =>
        seccion.QuerySelectorAll("tbody tr").Single(fila => fila.QuerySelector("td a[id^=fuente-]")!.TextContent.Trim() == citeKey);

    // ---------- Lista de fuentes con datos (UI-029, ING-018) ----------

    [TestMethod]
    [Description("Issue #44, UI-029, ING-018: la lista muestra una sección por vault con todas sus fuentes y las columnas de ING-018")]
    public void Ui029_LaListaMuestraUnaSeccionPorVaultConTodasSusFuentes()
    {
        Preparar();
        var cut = Render<SourcesPage>();

        CollectionAssert.AreEquivalent(new[] { "completo", "personal", "vacio", "vecino" },
            cut.FindAll("[data-sb=sources-vault]").Select(seccion => seccion.GetAttribute("data-vault")!).ToArray());
        CollectionAssert.AreEquivalent(new[] { "grande", "manual", "pendiente-local", "sin-texto" }, Claves(Seccion(cut, "personal")).ToArray());
        CollectionAssert.AreEquivalent(new[] { "guia", "pendiente-vecino" }, Claves(Seccion(cut, "vecino")).ToArray());
        CollectionAssert.AreEqual(new[] { "hecho" }, Claves(Seccion(cut, "completo")).ToArray());
        var cabeceras = Seccion(cut, "personal").QuerySelectorAll("thead th").Select(th => th.TextContent.Trim()).ToArray();
        foreach (var clave in new[] { "Sources_Col_CiteKey", "Sources_Col_Path", "Sources_Col_Extension", "Sources_Col_Size",
                     "Sources_Col_Registered", "Sources_Col_Note", "Sources_Col_Text", "Sources_Col_Status" })
        {
            CollectionAssert.Contains(cabeceras, Textos[clave].Value, clave);
        }
    }

    [TestMethod]
    [Description("UI-060: con ?vault= la lista enseña solo las fuentes de ese vault y el alta lo conserva; sin él, todas")]
    public void Ui060_LaListaSeFiltraPorElVaultDeLaDireccion()
    {
        Preparar();
        var navegacion = Services.GetRequiredService<NavigationManager>();
        var todas = Render<SourcesPage>().Markup;
        StringAssert.Contains(todas, ShellRoutes.Source("personal", "manual"));
        StringAssert.Contains(todas, ShellRoutes.Source("vecino", "guia"));

        navegacion.NavigateTo("fuentes?vault=vecino");
        var filtrada = Render<SourcesPage>();

        StringAssert.Contains(filtrada.Markup, ShellRoutes.Source("vecino", "guia"));
        Assert.DoesNotContain(ShellRoutes.Source("personal", "manual"), filtrada.Markup);
        Assert.IsNotEmpty(filtrada.FindAll($"a[href='{ShellRoutes.SourceUpload("vecino")}']"));
    }

    [TestMethod]
    [Description("Issue #44, UI-029, ING-018: una fila enlaza a la vista de la fuente con ShellRoutes.Source, lleva el id SourceAnchor y muestra ruta, extensión, tamaño y fecha")]
    public void Ui029_UnaFilaEnlazaALaVistaDeLaFuenteYLlevaElIdDelAncla()
    {
        Preparar();
        var cut = Render<SourcesPage>();

        var fila = Fila(Seccion(cut, "personal"), "manual");
        var enlace = fila.QuerySelector("a[id^=fuente-]")!;
        Assert.AreEqual(ShellRoutes.SourceAnchor("personal", "manual"), enlace.GetAttribute("id"));
        Assert.AreEqual(ShellRoutes.Source("personal", "manual"), enlace.GetAttribute("href"));
        var celdas = fila.QuerySelectorAll("td").Select(celda => celda.TextContent.Trim()).ToArray();
        CollectionAssert.Contains(celdas, "raw/notas/manual.md");
        CollectionAssert.Contains(celdas, "md");
        CollectionAssert.Contains(celdas, SourceRows.Size(s_world.Snapshot.Catalogs["personal"].Find("manual")!.Size));
        Assert.IsTrue(celdas.Any(celda => celda.EndsWith("UTC", StringComparison.Ordinal)), "Falta la fecha de registro en UTC.");
    }

    [TestMethod]
    [Description("Issue #44, UI-029, ING-019: una fuente con página source enlaza a ella; una pendiente lo indica con una insignia")]
    public void Ing019_LaFilaIndicaLaPaginaDeLaFuenteOQueEstaPendiente()
    {
        Preparar();
        var cut = Render<SourcesPage>();
        var personal = Seccion(cut, "personal");

        var resumida = Fila(personal, "manual");
        Assert.AreEqual(ShellRoutes.VaultPage("personal", "manual-resumen"), resumida.QuerySelector("a[href^='/vault/']")!.GetAttribute("href"));
        Assert.IsFalse(resumida.TextContent.Contains(Textos["Sources_Pending"].Value, StringComparison.Ordinal));
        Assert.IsEmpty(resumida.QuerySelectorAll("[data-sb=cited-by]"), "Una fuente resumida no lista citas.");

        var pendiente = Fila(personal, "pendiente-local");
        StringAssert.Contains(pendiente.TextContent, Textos["Sources_Pending"].Value);
        Assert.IsEmpty(pendiente.QuerySelectorAll("a[href^='/vault/'][href*='/page/']").Where(a => a.GetAttribute("href")!.EndsWith("/pendiente-local", StringComparison.Ordinal)),
            "Una pendiente no enlaza a una página source inexistente.");
    }

    [TestMethod]
    [Description("Issue #44, UI-029, ING-020: una fuente pendiente muestra las páginas que ya la citan, de cualquier vault, con su vault")]
    public void Ing020_UnaPendienteMuestraLasPaginasQueLaCitanDeCualquierVault()
    {
        Preparar();
        var cut = Render<SourcesPage>();

        var local = Fila(Seccion(cut, "personal"), "pendiente-local").QuerySelector("[data-sb=cited-by]")!;
        var enlaces = local.QuerySelectorAll("a").Select(a => (Texto: a.TextContent.Trim(), Href: a.GetAttribute("href")!)).ToArray();
        CollectionAssert.AreEquivalent(new[]
        {
            ("Cita pendientes", ShellRoutes.VaultPage("personal", "cita-pendientes")),
            ("Cita local", ShellRoutes.VaultPage("vecino", "cita-local"))
        }, enlaces, "Debe incluir la página de otro vault.");
        StringAssert.Contains(local.TextContent, "(vecino)");
        StringAssert.Contains(local.TextContent, "(personal)");

        var delVecino = Fila(Seccion(cut, "vecino"), "pendiente-vecino").QuerySelector("[data-sb=cited-by]")!;
        CollectionAssert.AreEqual(new[] { ShellRoutes.VaultPage("personal", "cita-pendientes") },
            delVecino.QuerySelectorAll("a").Select(a => a.GetAttribute("href")!).ToArray(), "Citada solo desde otro vault.");

        Assert.IsEmpty(Fila(Seccion(cut, "personal"), "grande").QuerySelectorAll("[data-sb=cited-by]"), "Una pendiente sin citas no muestra la lista.");
    }

    [TestMethod]
    [Description("Issue #44, UI-029, ING-018: una fila con texto lo indica y una sin texto muestra el motivo del núcleo")]
    public void Ing018_LaFilaSinTextoMuestraSuMotivoYLaConTextoLoIndica()
    {
        Preparar();
        var cut = Render<SourcesPage>();
        var personal = Seccion(cut, "personal");

        var conTexto = Fila(personal, "manual").TextContent;
        StringAssert.Contains(conTexto, Textos["Sources_Text_Available"].Value);
        Assert.IsFalse(conTexto.Contains(Textos["Sources_Text_None"].Value, StringComparison.Ordinal));

        var sinTexto = Fila(personal, "sin-texto").TextContent;
        StringAssert.Contains(sinTexto, Textos["Sources_Text_None"].Value);
        StringAssert.Contains(sinTexto, "El fichero no contiene UTF-8 válido.");
        Assert.IsFalse(sinTexto.Contains(Textos["Sources_Text_Available"].Value, StringComparison.Ordinal));
    }

    // ---------- Estados vacíos y filtro de pendientes (UI-029, ING-019) ----------

    [TestMethod]
    [Description("Issue #44, UI-029: un vault sin fuentes muestra el estado vacío con la acción de subir ficheros a ese vault")]
    public void Ui029_UnVaultSinFuentesMuestraElEstadoVacioConLaAccionDeSubir()
    {
        Preparar();
        var cut = Render<SourcesPage>();

        var vacio = Seccion(cut, "vacio");
        StringAssert.Contains(vacio.TextContent, Textos["Sources_Empty_Title"].Value);
        Assert.IsEmpty(vacio.QuerySelectorAll("table"));
        Assert.AreEqual(ShellRoutes.SourceUpload("vacio"), vacio.QuerySelector("a")!.GetAttribute("href"));
        Assert.IsEmpty(Seccion(cut, "personal").QuerySelectorAll("[role=status]").Where(e => e.TextContent.Contains(Textos["Sources_Empty_Title"].Value, StringComparison.Ordinal)),
            "Control: un vault con fuentes no muestra el estado vacío.");
    }

    [TestMethod]
    [Description("Issue #44, UI-029, ING-019: «solo pendientes» deja las pendientes de cada vault y distingue «sin pendientes» de «sin fuentes»; al quitarlo vuelven todas")]
    public void Ing019_SoloPendientesFiltraYDistingueSinPendientesDeSinFuentes()
    {
        Preparar();
        var cut = Render<SourcesPage>();
        var interruptor = cut.Find("[data-sb=only-pending]");

        interruptor.Change(true);

        CollectionAssert.AreEquivalent(new[] { "grande", "pendiente-local", "sin-texto" }, Claves(Seccion(cut, "personal")).ToArray());
        CollectionAssert.AreEquivalent(new[] { "pendiente-vecino" }, Claves(Seccion(cut, "vecino")).ToArray());
        var completo = Seccion(cut, "completo");
        StringAssert.Contains(completo.TextContent, Textos["Sources_NoPending_Title"].Value);
        Assert.IsFalse(completo.TextContent.Contains(Textos["Sources_Empty_Title"].Value, StringComparison.Ordinal), "Hay fuentes, solo que ninguna pendiente.");
        Assert.IsEmpty(completo.QuerySelectorAll("table"));
        StringAssert.Contains(Seccion(cut, "vacio").TextContent, Textos["Sources_Empty_Title"].Value);

        cut.Find("[data-sb=only-pending]").Change(false);

        CollectionAssert.AreEquivalent(new[] { "grande", "manual", "pendiente-local", "sin-texto" }, Claves(Seccion(cut, "personal")).ToArray());
        CollectionAssert.AreEqual(new[] { "hecho" }, Claves(Seccion(cut, "completo")).ToArray());
    }

    [TestMethod]
    [Description("Issue #44, UI-029: sin ningún vault la lista muestra el estado vacío de la instalación")]
    public async Task Ui029_SinVaultsLaListaMuestraElEstadoVacio()
    {
        var directorio = Directory.CreateTempSubdirectory("sbrain-sin-vaults-");
        try
        {
            var opciones = new InstallationOptions(directorio.FullName, []);
            using var estado = new InstallationState(opciones.DataDirectory);
            using var instalacion = new VaultInstallation(opciones, estado, TimeProvider.System,
                Microsoft.Extensions.Logging.Abstractions.NullLogger<VaultInstallation>.Instance, null);
            JSInterop.Mode = JSRuntimeMode.Loose;
            Services.AddLocalization(o => o.ResourcesPath = "Resources");
            Services.AddPh4Blazor();
            Services.AddScoped<NewPageLauncher>();
            Services.AddScoped<OperationLauncher>();
            Services.AddSingleton(new ServiceContent(instalacion, opciones));
            Services.AddSingleton<IShellData>(new Datos());
            Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));

            var cut = Render<SourcesPage>();

            StringAssert.Contains(cut.Markup, Textos["Sources_NoVaults_Title"].Value);
            Assert.IsEmpty(cut.FindAll("[data-sb=sources-vault]"));
            await Task.CompletedTask;
        }
        finally
        {
            directorio.Delete(recursive: true);
        }
    }

    // ---------- DataTable: orden y filtro (UI-029) ----------

    [TestMethod]
    [Description("Issue #44, UI-029: pulsar la cabecera «Tamaño» ordena la tabla de forma ascendente y, al repetir, descendente")]
    public void Ui029_LaCabeceraDeTamanoOrdenaLaTabla()
    {
        Preparar();
        var cut = Render<SourcesPage>();
        var catalogo = s_world.Snapshot.Catalogs["personal"];
        var ascendente = catalogo.Sources.OrderBy(fuente => fuente.Size).ThenBy(fuente => fuente.CiteKey, StringComparer.Ordinal).Select(fuente => fuente.CiteKey).ToArray();

        void Ordenar() => Seccion(cut, "personal").QuerySelectorAll("thead th button")
            .Single(boton => boton.TextContent.Trim() == Textos["Sources_Col_Size"].Value).Click();

        Ordenar();
        CollectionAssert.AreEqual(ascendente, Claves(Seccion(cut, "personal")).ToArray(), "Primer clic: ascendente por tamaño.");
        Ordenar();
        CollectionAssert.AreEqual(ascendente.Reverse().ToArray(), Claves(Seccion(cut, "personal")).ToArray(), "Segundo clic: descendente.");
    }

    [TestMethod]
    [Description("Issue #44, UI-029: la caja de búsqueda de la tabla filtra las filas y un filtro sin coincidencias no deja filas")]
    public void Ui029_LaBusquedaDeLaTablaFiltraLasFilas()
    {
        Preparar();
        var cut = Render<SourcesPage>();

        // La caja de la tabla filtra al enviar (Intro), no en cada pulsación.
        void Filtrar(string texto)
        {
            Seccion(cut, "personal").QuerySelector("input[type=search]")!.Input(texto);
            Seccion(cut, "personal").QuerySelector("form[role=search]")!.Submit();
        }

        Filtrar("pendiente-local");
        CollectionAssert.AreEqual(new[] { "pendiente-local" }, Claves(Seccion(cut, "personal")).ToArray());

        Filtrar("zzz-no-existe");
        Assert.IsEmpty(Seccion(cut, "personal").QuerySelectorAll("tbody tr a[id^=fuente-]"));

        Filtrar("");
        Assert.HasCount(4, Claves(Seccion(cut, "personal")), "Control: vaciar el filtro devuelve todas las filas.");
    }

    // ---------- Vista de una fuente (UI-030, SEC-039) ----------

    private IRenderedComponent<SourceView> Fuente(string vault, string citeKey) =>
        Render<SourceView>(p => p.Add(c => c.VaultName, vault).Add(c => c.CiteKey, citeKey));

    [TestMethod]
    [Description("Issue #44, UI-030, ING-014, SEC-039: una fuente con texto muestra sus metadatos, su página, las páginas que la citan, el texto y el enlace de descarga")]
    public void Ui030_UnaFuenteConTextoMuestraMetadatosPaginaCitasTextoYDescarga()
    {
        Preparar();
        var cut = Fuente("personal", "manual");

        var meta = cut.Find("[data-sb=source-meta]").TextContent;
        StringAssert.Contains(meta, "manual");
        StringAssert.Contains(meta, "raw/notas/manual.md");
        StringAssert.Contains(meta, "md");
        StringAssert.Contains(meta, SourceRows.Size(s_world.Snapshot.Catalogs["personal"].Find("manual")!.Size));
        StringAssert.Contains(meta, Textos["Sources_Text_Available"].Value);
        Assert.AreEqual(ShellRoutes.SourceDownload("personal", "manual"), cut.Find("[data-sb=source-download]").GetAttribute("href"));
        Assert.AreEqual(ShellRoutes.VaultPage("personal", "manual-resumen"), cut.Find("[data-sb=source-page]").GetAttribute("href"));
        Assert.IsEmpty(cut.FindAll("[data-sb=source-pending]"));
        var citas = cut.FindAll("[data-sb=source-citations] a").Select(a => a.GetAttribute("href")!).ToArray();
        CollectionAssert.IsSubsetOf(new[] { ShellRoutes.VaultPage("personal", "nota-a"), ShellRoutes.VaultPage("personal", "inicio"),
            ShellRoutes.VaultPage("personal", "cita-a-a") }, citas);
        CollectionAssert.DoesNotContain(citas, ShellRoutes.VaultPage("personal", "manual-resumen"), "Su propia página source no cuenta como cita.");
        Assert.IsEmpty(cut.FindAll("[data-sb=source-no-citations]"));
        Assert.AreEqual("# Manual\n\nTexto de la fuente.\n", cut.Find("[data-sb=source-text] pre").TextContent.ReplaceLineEndings("\n"));
    }

    [TestMethod]
    [Description("Issue #44, UI-030, ING-019: una fuente pendiente sin citas lo indica y no enlaza a ninguna página; una pendiente citada las lista")]
    public void Ui030_UnaFuentePendienteIndicaQueFaltaSuPaginaYSusCitas()
    {
        Preparar();
        var sinCitas = Fuente("personal", "grande");
        Assert.IsNotEmpty(sinCitas.FindAll("[data-sb=source-pending]"));
        Assert.IsEmpty(sinCitas.FindAll("[data-sb=source-page]"));
        StringAssert.Contains(sinCitas.Find("[data-sb=source-no-citations]").TextContent, Textos["Source_CitedBy_None"].Value);
        Assert.IsEmpty(sinCitas.FindAll("[data-sb=source-citations]"));

        var citada = Fuente("personal", "pendiente-local");
        Assert.IsNotEmpty(citada.FindAll("[data-sb=source-pending]"));
        CollectionAssert.AreEqual(new[] { ShellRoutes.VaultPage("personal", "cita-pendientes"), ShellRoutes.VaultPage("vecino", "cita-local") },
            citada.FindAll("[data-sb=source-citations] a").Select(a => a.GetAttribute("href")!).ToArray(),
            "Las citas de cualquier vault, ordenadas por vault y página.");
        Assert.IsEmpty(citada.FindAll("[data-sb=source-no-citations]"));
    }

    [TestMethod]
    [Description("Issue #44, UI-030, ING-018: una fuente sin texto no muestra el bloque de texto sino el estado vacío con el motivo, y conserva la descarga")]
    public void Ui030_UnaFuenteSinTextoMuestraElMotivoYConservaLaDescarga()
    {
        Preparar();
        var cut = Fuente("personal", "sin-texto");

        Assert.IsEmpty(cut.FindAll("[data-sb=source-text]"));
        StringAssert.Contains(cut.Markup, Textos["Source_NoText_Title"].Value);
        StringAssert.Contains(cut.Markup, "El fichero no contiene UTF-8 válido.");
        Assert.AreEqual(ShellRoutes.SourceDownload("personal", "sin-texto"), cut.Find("[data-sb=source-download]").GetAttribute("href"));
    }

    [TestMethod]
    [Description("Issue #44, UI-030: un texto largo se trunca a 30 000 caracteres y la vista lo avisa con el total")]
    public void Ui030_UnTextoLargoSeTruncaYSeAvisa()
    {
        Preparar();
        var cut = Fuente("personal", "grande");

        var texto = string.Concat(cut.FindAll("[data-sb=source-text] pre").Select(pre => pre.TextContent)).ReplaceLineEndings("\n");
        Assert.IsLessThanOrEqualTo(30_000, texto.Length);
        Assert.IsGreaterThan(29_000, texto.Length, "Se muestra casi todo el límite, no un recorte arbitrario.");
        StringAssert.StartsWith(texto, "linea 0001\nlinea 0002\n");
        Assert.IsFalse(texto.Contains("linea 4000", StringComparison.Ordinal), "El final del texto queda fuera.");
        StringAssert.Contains(cut.Find("[data-sb=source-text]").TextContent,
            string.Format(Textos["Source_Truncated"].Value, 30_000, 44_000));
        // Control positivo: un texto corto no lleva el aviso.
        Assert.IsFalse(Fuente("personal", "manual").Markup.Contains(string.Format(Textos["Source_Truncated"].Value, 30_000, 30), StringComparison.Ordinal));
    }

    [TestMethod]
    [Description("Issue #44, UI-030: una fuente o un vault inexistentes muestran el estado vacío con la vuelta a la lista y no filtran datos")]
    public void Ui030_UnaFuenteInexistenteMuestraElEstadoVacio()
    {
        Preparar();
        var casos = new (string Vault, string CiteKey)[]
        {
            ("personal", "no-existe"), ("no-existe", "manual"),
            ("personal", "guia"),            // la fuente es del vecino
            ("vecino", "manual"),            // la fuente es de personal
            ("personal", "MANUAL"), ("personal", "../manual")
        };
        foreach (var (vault, citeKey) in casos)
        {
            var cut = Fuente(vault, citeKey);

            StringAssert.Contains(cut.Markup, Textos["Source_NotFound_Title"].Value, $"{vault}/{citeKey}");
            Assert.IsEmpty(cut.FindAll("[data-sb=source-meta]"), $"{vault}/{citeKey}");
            Assert.IsEmpty(cut.FindAll("[data-sb=source-download]"), $"{vault}/{citeKey}: no ofrece descarga.");
            // UI-060: la vuelta a la lista conserva el vault de la vista.
            Assert.AreEqual(ShellRoutes.In(ShellRoutes.Sources, vault), cut.FindAll("a").Single(a => a.TextContent.Trim() == Textos["Source_Back"].Value).GetAttribute("href"));
        }
    }

    [TestMethod]
    [Description("Issue #44, UI-029, UI-030: el enlace de la lista lleva a una fuente que la vista encuentra (la ruta es la misma que ShellRoutes.Source)")]
    public void Ui030_ElEnlaceDeLaListaAbreLaVistaDeEsaFuente()
    {
        Preparar();
        var lista = Render<SourcesPage>();
        var enlace = Fila(Seccion(lista, "vecino"), "pendiente-vecino").QuerySelector("a[id^=fuente-]")!.GetAttribute("href")!;
        var partes = enlace.Split('/', StringSplitOptions.RemoveEmptyEntries);
        Assert.AreEqual("fuentes", partes[0]);

        var vista = Fuente(Uri.UnescapeDataString(partes[1]), Uri.UnescapeDataString(partes[2]));

        Assert.AreEqual("pendiente-vecino", vista.Find("h1").TextContent.Trim());
        StringAssert.Contains(vista.Find("[data-sb=source-meta]").TextContent, "raw/notas/pendiente-vecino.md");
    }

    [TestMethod]
    [Description("UI-048: la lista de fuentes ofrece retirar cada imagen, y la vista de una fuente, retirarla")]
    public void Ui048_LasImagenesYLasFuentesOfrecenRetirar()
    {
        Preparar();
        var lista = Render<SourcesPage>();
        var imagenes = lista.Find("[data-sb=images-vault][data-vault=personal]");
        StringAssert.Contains(imagenes.TextContent, "raw/assets/plano.svg");
        Assert.IsNotEmpty(imagenes.QuerySelectorAll("[data-sb=retire-image]"));
        Assert.IsNotNull(Render<SourceView>(p => p.Add(c => c.VaultName, "personal").Add(c => c.CiteKey, "manual")).Find("[data-sb=retire]"));
    }
}
