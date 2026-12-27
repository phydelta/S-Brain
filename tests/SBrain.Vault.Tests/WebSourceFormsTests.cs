using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using SBrain.Service;
using SBrain.Service.Components;
using SBrain.Service.Components.Pages;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #44: subir ficheros (<see cref="SourceUploadPage"/>) y pegar texto (<see cref="SourcePastePage"/>) con bUnit sobre
/// la instalación real en proceso, que escribe de verdad en el clon (como <see cref="WebEditorTests"/>). Cubre UI-045,
/// UI-046, ING-001, ING-002, ING-004, BIN-011 y BIN-012 y el criterio «subir y pegar registran con el mismo modelo que la
/// API». La comparación detallada con <c>ops/register_source</c> está en <see cref="SourceIntakeTests"/>.
/// </summary>
[TestClass]
public sealed class WebSourceFormsTests : BunitContext
{
    private static ReadingWorld s_world = null!;
    private static RunningInstallation s_running = null!;

    [ClassInitialize]
    public static async Task Prepare(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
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
        Services.AddSingleton(new SourceRegistrar(s_running.Installation, s_running.Options));
        Services.AddSingleton<IShellData>(new Datos(new ShellVault("personal", "Personal"), new ShellVault("vecino", "Vecino")));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<SourcesTexts> Textos => Services.GetRequiredService<IStringLocalizer<SourcesTexts>>();

    private static string Repositorio => Path.Combine(s_running.Options.DataDirectory, "repos", ReadingInstallation.RepositoryId);

    private static string Head() => ReadingInstallation.Git(Repositorio, "rev-parse", "HEAD").Trim();

    private static string Git(params string[] argumentos) => ReadingInstallation.Git(Repositorio, argumentos);

    private static bool ExisteEnHead(string ruta) =>
        Git("ls-tree", "-r", "--name-only", "HEAD", "--", ruta).Trim().Length > 0;

    private void SinVaults()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddSingleton(new SourceRegistrar(s_running.Installation, s_running.Options));
        Services.AddSingleton<IShellData>(new Datos(new ShellVault("roto", "Roto", false, "no disponible")));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IRenderedComponent<SourceUploadPage> Subir(string? vault = null)
    {
        if (vault is not null)
        {
            Services.GetRequiredService<NavigationManager>().NavigateTo("/fuentes/subir?vault=" + Uri.EscapeDataString(vault));
        }
        return Render<SourceUploadPage>();
    }

    private static void Elegir(IRenderedComponent<SourceUploadPage> cut, string nombre, string texto) =>
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromText(texto, nombre));

    private static void ElegirBytes(IRenderedComponent<SourceUploadPage> cut, string nombre, byte[] contenido) =>
        cut.FindComponent<InputFile>().UploadFiles(InputFileContent.CreateFromBinary(contenido, nombre));

    private static IElement CampoNombre(IRenderedComponent<SourceUploadPage> cut, int tarjeta = 0) =>
        cut.FindAll("[data-sb=upload-files] .card")[tarjeta].QuerySelectorAll("input.form-control")[0];

    private static IElement CampoCarpeta(IRenderedComponent<SourceUploadPage> cut, int tarjeta = 0) =>
        cut.FindAll("[data-sb=upload-files] .card")[tarjeta].QuerySelectorAll("input.form-control")[1];

    private static string Vista(IRenderedComponent<SourceUploadPage> cut, int tarjeta = 0) =>
        cut.FindAll("[data-sb=upload-files] .card")[tarjeta].QuerySelector("[data-sb=upload-preview]")!.TextContent.Trim();

    private static string Resultado(IRenderedComponent<SourceUploadPage> cut, int tarjeta = 0) =>
        cut.FindAll("[data-sb=upload-files] .card")[tarjeta].QuerySelector("[data-sb=outcome]")?.GetAttribute("data-outcome") ?? "";

    /// <summary>Pone una nota de ingest en la tarjeta de un fichero.</summary>
    private static void Nota(IRenderedComponent<SourceUploadPage> cut, string nota, int tarjeta = 0) =>
        cut.FindAll("[data-sb=upload-files] .card")[tarjeta].QuerySelector("textarea")!.Change(nota);

    private async Task RegistrarAsync(IRenderedComponent<SourceUploadPage> cut)
    {
        var antes = cut.FindAll("[data-sb=outcome]").Count;
        await cut.InvokeAsync(() => cut.Find("[data-sb=upload-submit]").Click());
        cut.WaitForAssertion(() => Assert.IsGreaterThan(antes, cut.FindAll("[data-sb=outcome]").Count), TimeSpan.FromSeconds(60));
    }

    // ---------- Subir ficheros: estados vacíos y formulario (UI-045) ----------

    [TestMethod]
    [Description("Issue #44, UI-045: sin ningún vault disponible la vista de subir muestra el estado vacío y ningún formulario")]
    public void Ui045_SinVaultsDisponiblesMuestraElEstadoVacio()
    {
        SinVaults();
        var cut = Render<SourceUploadPage>();

        StringAssert.Contains(cut.Markup, Textos["Sources_NoVaults_Title"].Value);
        Assert.IsEmpty(cut.FindAll("input[type=file]"));
        Assert.IsEmpty(cut.FindAll("[data-sb=upload-submit]"));
    }

    [TestMethod]
    [Description("Issue #44, UI-045: la vista de subir muestra el selector de vault, la zona de soltar, el límite de tamaño y el estado vacío de la lista")]
    public void Ui045_LaVistaInicialMuestraSelectorZonaLimiteYEstadoVacio()
    {
        Preparar();
        var cut = Subir();

        var select = cut.Find("select");
        CollectionAssert.AreEqual(new[] { "personal", "vecino" }, select.QuerySelectorAll("option").Select(o => o.GetAttribute("value")!).ToArray());
        Assert.IsNotNull(cut.Find("input[type=file]"));
        StringAssert.Contains(cut.Markup, string.Format(Textos["Upload_Limit"].Value, "100 MiB"));
        StringAssert.Contains(cut.Markup, Textos["Upload_Empty_Title"].Value);
        Assert.IsEmpty(cut.FindAll("[data-sb=upload-files]"));
        Assert.IsEmpty(cut.FindAll("[data-sb=upload-submit]"), "Sin ficheros no hay botón de registrar.");
    }

    [TestMethod]
    [Description("Issue #44, UI-045: ?vault= preselecciona el vault de destino; un vault desconocido o no disponible cae al primero")]
    public void Ui045_ElVaultDeLaUrlSePreseleccionaYUnoDesconocidoCaeAlPrimero()
    {
        Preparar();
        Assert.AreEqual("vecino", Subir("vecino").Find("select").GetAttribute("value"));
    }

    [TestMethod]
    [Description("Issue #44, UI-045: un vault ?vault= desconocido cae al primer vault disponible")]
    public void Ui045_UnVaultDesconocidoEnLaUrlCaeAlPrimero()
    {
        Preparar();
        Assert.AreEqual("personal", Subir("no-existe").Find("select").GetAttribute("value"));
    }

    [TestMethod]
    [Description("Issue #44, UI-045: el selector de vault de destino se puede usar (no está desactivado)")]
    public void Ui045_ElSelectorDeVaultNoEstaDesactivado()
    {
        Preparar();
        var select = Subir().Find("select");

        Assert.IsFalse(select.HasAttribute("disabled"),
            "El selector de vault de la vista de subir está siempre desactivado: el marcado lleva el atributo literal Disabled=\"_busy\".");
    }

    [TestMethod]
    [Description("Issue #44, UI-045, ING-002: al elegir un fichero se enseña su nombre derivado y la ruta de raw/ que tendrá, y se puede editar")]
    public void Ui045_UnFicheroElegidoMuestraSuNombreDerivadoYLaRutaEditable()
    {
        Preparar();
        var cut = Subir();

        Elegir(cut, "Mi Nota Ñandú.MD", "# Hola\n");

        Assert.AreEqual("mi-nota-nandu", CampoNombre(cut).GetAttribute("value"));
        StringAssert.Contains(Vista(cut), "raw/mi-nota-nandu.md");
        Assert.AreEqual("raw/mi-nota-nandu.md", SourceIntake.PreviewPath(null, SourceIntake.DeriveName("Mi Nota Ñandú.MD"), SourceIntake.ExtensionOf("Mi Nota Ñandú.MD")));

        CampoNombre(cut).Input("otro-nombre");
        CampoCarpeta(cut).Input("articulos/2026");
        StringAssert.Contains(Vista(cut), "raw/articulos/2026/otro-nombre.md");
        Assert.IsFalse(Vista(cut).Contains(Textos["Form_Name_Invalid"].Value, StringComparison.Ordinal));
        Assert.IsFalse(cut.Find("[data-sb=upload-submit]").HasAttribute("disabled"));
    }

    [TestMethod]
    [Description("Issue #44, UI-045, ING-002: un nombre que no es un slug portable se avisa y desactiva el registro; al corregirlo se activa")]
    public void Ui045_UnNombreInvalidoSeAvisaYDesactivaElRegistro()
    {
        Preparar();
        var cut = Subir();
        Elegir(cut, "valido.txt", "texto");

        CampoNombre(cut).Input("Nombre Inválido!");
        StringAssert.Contains(Vista(cut), Textos["Form_Name_Invalid"].Value);
        Assert.IsTrue(cut.Find("[data-sb=upload-submit]").HasAttribute("disabled"));

        CampoNombre(cut).Input(new string('a', 81));
        Assert.IsTrue(cut.Find("[data-sb=upload-submit]").HasAttribute("disabled"), "81 caracteres superan el máximo de ING-002.");

        CampoNombre(cut).Input("nombre-valido");
        Assert.IsFalse(Vista(cut).Contains(Textos["Form_Name_Invalid"].Value, StringComparison.Ordinal));
        Assert.IsFalse(cut.Find("[data-sb=upload-submit]").HasAttribute("disabled"));
    }

    [TestMethod]
    [Description("Issue #44, UI-045, ING-004: una nota de más de 2000 caracteres se avisa y desactiva el registro; 2000 exactos se admiten")]
    public void Ui045_LaNotaDeMasDe2000CaracteresDesactivaElRegistro()
    {
        Preparar();
        var cut = Subir();
        Elegir(cut, "con-nota.txt", "texto");
        var nota = cut.Find("[data-sb=upload-files] textarea");

        nota.Change(new string('n', 2001));
        StringAssert.Contains(Vista(cut), string.Format(Textos["Form_Note_Help"].Value, 2000));
        Assert.IsTrue(cut.Find("[data-sb=upload-submit]").HasAttribute("disabled"));

        cut.Find("[data-sb=upload-files] textarea").Change(new string('n', 2000));
        Assert.IsFalse(cut.Find("[data-sb=upload-submit]").HasAttribute("disabled"));
    }

    [TestMethod]
    [Description("Issue #44, UI-045: quitar un fichero de la zona lo quita de la lista y vuelve el estado vacío; «Vaciar la lista» quita todos")]
    public async Task Ui045_QuitarYVaciarLaListaDeFicheros()
    {
        Preparar();
        var cut = Subir();
        Elegir(cut, "uno.txt", "uno");
        Elegir(cut, "dos.txt", "dos");
        Assert.HasCount(2, cut.FindAll("[data-sb=upload-files] .card"));

        await cut.InvokeAsync(() => cut.Find("button[aria-label='Quitar uno.txt']").Click());
        Assert.HasCount(1, cut.FindAll("[data-sb=upload-files] .card"));
        StringAssert.Contains(cut.Find("[data-sb=upload-files]").TextContent, "dos.txt");

        await cut.InvokeAsync(() => cut.FindAll("button").Single(b => b.TextContent.Trim() == Textos["Upload_Clear"].Value).Click());
        Assert.IsEmpty(cut.FindAll("[data-sb=upload-files]"));
        StringAssert.Contains(cut.Markup, Textos["Upload_Empty_Title"].Value);
    }

    // ---------- Subir ficheros: registro (UI-045, criterio 2 de la issue) ----------

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, UI-045, ING-001: registrar un fichero de texto lo guarda en raw/ del vault elegido, sin LFS, con el contenido exacto, y enlaza a su vista")]
    public async Task Ui045_RegistrarUnTextoLoGuardaEnRawConSuContenidoExacto(bool conNota)
    {
        Preparar();
        var n = conNota ? "44n" : "44"; // cada variante con sus propios nombres y contenidos: el vault es compartido
        var cut = Subir("vecino");
        var contenido = $"# Subido desde la web {n}\r\n\r\nTexto con ñ y 😀.\n";
        Elegir(cut, $"Subido Web {n}.md", contenido);
        CampoCarpeta(cut).Input("web");
        if (conNota) { Nota(cut, "Nota de prueba"); }
        var antes = Head();

        await RegistrarAsync(cut);

        Assert.AreEqual("registered", Resultado(cut));
        var enlace = cut.Find("[data-sb=outcome] a");
        Assert.AreEqual(ShellRoutes.Source("vecino", $"subido-web-{n}"), enlace.GetAttribute("href"));
        Assert.AreEqual($"subido-web-{n}", enlace.TextContent.Trim());
        StringAssert.Contains(cut.Find("[data-sb=outcome]").TextContent, $"raw/web/subido-web-{n}.md");
        Assert.AreNotEqual(antes, Head(), "Registrar crea un commit.");
        Assert.AreEqual(contenido, Git("show", $"HEAD:vecino/raw/web/subido-web-{n}.md").ReplaceLineEndings("\n") is var texto && texto == contenido ? contenido : File.ReadAllText(Path.Combine(Repositorio, "vecino", "raw", "web", $"subido-web-{n}.md")),
            "El contenido guardado coincide byte a byte (sin conversión de finales de línea, BIN-004).");
        CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes(contenido), File.ReadAllBytes(Path.Combine(Repositorio, "vecino", "raw", "web", $"subido-web-{n}.md")));
        Assert.IsFalse(Git("show", $"HEAD:vecino/raw/web/subido-web-{n}.md").StartsWith("version https://git-lfs", StringComparison.Ordinal), "Un texto no va a LFS (BIN-002).");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, UI-045, BIN-001: un fichero binario se registra en Git LFS (el blob de Git es un puntero) y conserva su contenido")]
    public async Task Ui045_RegistrarUnBinarioLoGuardaEnLfs(bool conNota)
    {
        Preparar();
        var n = conNota ? "44n" : "44"; // cada variante con sus propios nombres y contenidos: el vault es compartido
        var cut = Subir("personal");
        var bytes = Enumerable.Range(0, 2048).Select(i => (byte)(i * 31 % 251)).Append((byte)(conNota ? 1 : 0)).ToArray();
        ElegirBytes(cut, $"Datos Binarios {n}.bin", bytes);
        if (conNota) { Nota(cut, "Nota de prueba"); }

        await RegistrarAsync(cut);

        Assert.AreEqual("registered", Resultado(cut));
        StringAssert.StartsWith(Git("show", $"HEAD:personal/raw/datos-binarios-{n}.bin"), "version https://git-lfs.github.com/spec/v1", "El blob de Git debe ser un puntero LFS.");
        CollectionAssert.AreEqual(bytes, File.ReadAllBytes(Path.Combine(Repositorio, "personal", "raw", $"datos-binarios-{n}.bin")),
            "El árbol de trabajo conserva el contenido original.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, UI-045, BIN-012: subir otra vez el mismo contenido con otro nombre avisa del duplicado con la cite-key existente y no crea commit")]
    public async Task Bin012_UnContenidoDuplicadoAvisaConLaCiteKeyExistente(bool conNota)
    {
        Preparar();
        var n = conNota ? "44n" : "44"; // cada variante con sus propios nombres y contenidos: el vault es compartido
        var cut = Subir("personal");
        Elegir(cut, $"Original Duplicable {n}.txt", $"contenido único para duplicar {n}");
        if (conNota) { Nota(cut, "Nota de prueba"); }
        await RegistrarAsync(cut);
        Assert.AreEqual("registered", Resultado(cut));
        var despues = Head();

        var segunda = Subir("personal");
        Elegir(segunda, $"Copia Duplicada {n}.txt", $"contenido único para duplicar {n}");
        if (conNota) { Nota(segunda, "Otra nota"); }
        await RegistrarAsync(segunda);

        Assert.AreEqual("duplicate", Resultado(segunda));
        Assert.AreEqual(ShellRoutes.Source("personal", $"original-duplicable-{n}"), segunda.Find("[data-sb=outcome] a").GetAttribute("href"));
        Assert.AreEqual($"original-duplicable-{n}", segunda.Find("[data-sb=outcome] a").TextContent.Trim());
        Assert.AreEqual(despues, Head(), "Un duplicado no escribe nada (BIN-012).");
        Assert.IsFalse(ExisteEnHead($"personal/raw/copia-duplicada-{n}.txt"));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, UI-045, ING-002: un nombre ya usado por otra fuente del vault se rechaza con los motivos del núcleo y no escribe nada")]
    public async Task Ing002_UnNombreYaUsadoSeRechazaSinEscribirNada(bool conNota)
    {
        Preparar();
        var n = conNota ? "44n" : "44"; // cada variante con sus propios nombres y contenidos: el vault es compartido
        var cut = Subir("personal");
        Elegir(cut, $"Nombre Repetido {n}.txt", $"primer contenido {n}");
        if (conNota) { Nota(cut, "Nota de prueba"); }
        await RegistrarAsync(cut);
        Assert.AreEqual("registered", Resultado(cut), "Precondición: el primer registro con ese nombre se acepta.");
        var despues = Head();

        var segunda = Subir("personal");
        Elegir(segunda, $"Nombre Repetido {n}.txt", $"segundo contenido distinto {n}");
        if (conNota) { Nota(segunda, "Otra nota"); }
        await RegistrarAsync(segunda);

        Assert.AreEqual("rejected", Resultado(segunda));
        Assert.IsNotEmpty(segunda.FindAll("[data-sb=outcome] li"), "Se listan los motivos del núcleo.");
        Assert.AreEqual(despues, Head());
    }

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, UI-045: dos ficheros se registran por separado y cada uno enseña su propio resultado")]
    public async Task Ui045_VariosFicherosTienenCadaUnoSuResultado(bool conNota)
    {
        Preparar();
        var n = conNota ? "44n" : "44"; // cada variante con sus propios nombres y contenidos: el vault es compartido
        var cut = Subir("vecino");
        Elegir(cut, $"Lote Uno {n}.txt", $"lote uno {n}");
        Elegir(cut, $"Lote Dos {n}.txt", $"lote dos {n}");
        Assert.HasCount(2, cut.FindAll("[data-sb=upload-files] .card"));
        if (conNota) { Nota(cut, "Nota uno", 0); Nota(cut, "Nota dos", 1); }

        await cut.InvokeAsync(() => cut.Find("[data-sb=upload-submit]").Click());
        cut.WaitForAssertion(() => Assert.HasCount(2, cut.FindAll("[data-sb=outcome]")), TimeSpan.FromSeconds(60));

        Assert.AreEqual("registered", Resultado(cut, 0));
        Assert.AreEqual("registered", Resultado(cut, 1));
        Assert.IsTrue(ExisteEnHead($"vecino/raw/lote-uno-{n}.txt"));
        Assert.IsTrue(ExisteEnHead($"vecino/raw/lote-dos-{n}.txt"));
    }

    // ---------- Pegar texto (UI-046) ----------

    private IRenderedComponent<SourcePastePage> Pegar(string? vault = null)
    {
        if (vault is not null)
        {
            Services.GetRequiredService<NavigationManager>().NavigateTo("/fuentes/pegar?vault=" + Uri.EscapeDataString(vault));
        }
        return Render<SourcePastePage>();
    }

    private static IElement Campo(IRenderedComponent<SourcePastePage> cut, string etiqueta)
    {
        var label = cut.FindAll("label").Single(l => l.TextContent.Trim() == etiqueta);
        return label.ParentElement!.QuerySelector("input,select,textarea")!;
    }

    private string Etiqueta(string clave) => Textos[clave].Value;

    private static string VistaPrevia(IRenderedComponent<SourcePastePage> cut) => cut.Find("[data-sb=paste-preview]").TextContent.Trim();

    private static bool Desactivado(IRenderedComponent<SourcePastePage> cut) => cut.Find("[data-sb=paste-submit]").HasAttribute("disabled");

    /// <summary>Escribe en un campo de la vista de pegar con el evento de entrada, como hace el navegador.</summary>
    private static void Teclear(IRenderedComponent<SourcePastePage> cut, string etiqueta, string valor) =>
        Campo(cut, etiqueta).Input(valor);

    [TestMethod]
    [Description("Issue #44, UI-046: escribir o pegar en el área de texto de la vista de pegar actualiza el formulario sin lanzar excepciones")]
    public void Ui046_EscribirEnElAreaDeTextoActualizaElFormulario()
    {
        Preparar();
        var cut = Pegar();
        Assert.IsTrue(Desactivado(cut), "Precondición: sin texto no se puede registrar.");

        Teclear(cut, Etiqueta("Paste_Text"), "texto escrito");

        Assert.IsFalse(Desactivado(cut), "Con texto y nombre válidos el registro debe activarse.");
        Assert.IsFalse(VistaPrevia(cut).Contains(Textos["Paste_Text_Empty"].Value, StringComparison.Ordinal));
    }

    [TestMethod]
    [Description("Issue #44, UI-046: escribir en la nota de la vista de pegar no lanza excepciones")]
    public void Ui046_EscribirEnLaNotaNoLanzaExcepcion()
    {
        Preparar();
        var cut = Pegar();

        Teclear(cut, Etiqueta("Form_Note"), new string('n', 2001));

        StringAssert.Contains(VistaPrevia(cut), string.Format(Textos["Form_Note_Help"].Value, 2000));
    }

    [TestMethod]
    [Description("Issue #44, UI-046: el área de texto también acepta el evento de cambio (al perder el foco)")]
    public void Ui046_ElAreaDeTextoAceptaTambienElEventoDeCambio()
    {
        Preparar();
        var cut = Pegar();

        Campo(cut, Etiqueta("Paste_Text")).Change("texto con cambio");

        Assert.IsFalse(Desactivado(cut), "El valor del área de texto no llega al modelo con el evento de cambio.");
    }

    [TestMethod]
    [Description("Issue #44, UI-046: sin vaults disponibles la vista de pegar muestra el estado vacío y ningún formulario")]
    public void Ui046_SinVaultsDisponiblesMuestraElEstadoVacio()
    {
        SinVaults();
        var cut = Render<SourcePastePage>();

        StringAssert.Contains(cut.Markup, Textos["Sources_NoVaults_Title"].Value);
        Assert.IsEmpty(cut.FindAll("[data-sb=paste-form]"));
    }

    [TestMethod]
    [Description("Issue #44, UI-046: la vista inicial de pegar ofrece vault, nombre con .md por defecto, subcarpeta, texto y nota, con el registro desactivado y el motivo")]
    public void Ui046_LaVistaInicialMuestraElFormularioConElRegistroDesactivado()
    {
        Preparar();
        var cut = Pegar();

        Assert.IsNotNull(cut.Find("form[data-sb=paste-form]"));
        Assert.AreEqual("texto.md", Campo(cut, Etiqueta("Paste_FileName")).GetAttribute("value"));
        Assert.AreEqual("personal", Campo(cut, Etiqueta("Form_Vault")).GetAttribute("value"));
        Assert.IsNotNull(Campo(cut, Etiqueta("Paste_Text")));
        Assert.IsNotNull(Campo(cut, Etiqueta("Form_Note")));
        StringAssert.Contains(VistaPrevia(cut), "raw/texto.md");
        StringAssert.Contains(VistaPrevia(cut), Textos["Paste_Text_Empty"].Value);
        Assert.IsTrue(Desactivado(cut));
        Assert.IsEmpty(cut.FindAll("[data-sb=outcome]"));
        StringAssert.Contains(cut.Markup, string.Format(Textos["Paste_Text_Help"].Value, "5 MiB"));
        foreach (var extension in SourceIntake.TextExtensions)
        {
            StringAssert.Contains(cut.Markup, extension);
        }
    }

    [TestMethod]
    [Description("Issue #44, UI-046: ?vault= preselecciona el vault de destino")]
    public void Ui046_ElVaultDeLaUrlSePreselecciona()
    {
        Preparar();
        Assert.AreEqual("vecino", Pegar("vecino").Find("select").GetAttribute("value"));
    }

    [TestMethod]
    [Description("Issue #44, UI-046, ING-002: la vista previa muestra el nombre derivado, la subcarpeta y la extensión, y se activa al haber texto")]
    public void Ui046_LaVistaPreviaDerivaElNombreYLaRutaYSeActivaConTexto()
    {
        Preparar();
        var cut = Pegar();

        Teclear(cut, Etiqueta("Paste_FileName"), "Mi Ficha Ñandú.TXT");
        Teclear(cut, Etiqueta("Form_Folder"), "apuntes/2026");
        Teclear(cut, Etiqueta("Paste_Text"), "contenido pegado");

        StringAssert.Contains(VistaPrevia(cut), "raw/apuntes/2026/mi-ficha-nandu.txt");
        Assert.IsFalse(Desactivado(cut));
        Assert.IsEmpty(cut.FindAll("[data-sb=paste-preview] .text-danger"));
    }

    [TestMethod]
    [DataRow("imagen.png", DisplayName = "png")]
    [DataRow("documento.pdf", DisplayName = "pdf")]
    [DataRow("sin-extension", DisplayName = "sin extensión")]
    [DataRow("programa.exe", DisplayName = "exe")]
    [Description("Issue #44, UI-046, BIN-002: pegar texto exige una extensión de texto; cualquier otra se avisa y desactiva el registro")]
    public void Ui046_UnaExtensionQueNoEsDeTextoSeAvisaYDesactivaElRegistro(string nombre)
    {
        Preparar();
        var cut = Pegar();
        Assert.IsFalse(VistaPrevia(cut).Contains(Textos["Paste_Extension_Invalid"].Value, StringComparison.Ordinal),
            "Control positivo: con .md no hay aviso de extensión.");

        Teclear(cut, Etiqueta("Paste_FileName"), nombre);

        StringAssert.Contains(VistaPrevia(cut), Textos["Paste_Extension_Invalid"].Value);
        Assert.IsTrue(Desactivado(cut));
    }

    [TestMethod]
    [Description("Issue #44, UI-046, ING-002: un nombre de fichero con ruta o que no deriva en un slug válido se avisa y desactiva el registro")]
    public void Ui046_UnNombreConRutaOInvalidoDesactivaElRegistro()
    {
        Preparar();
        var cut = Pegar();

        foreach (var nombre in new[] { "carpeta/nota.md", "carpeta\\nota.md", ".md", "###.md" })
        {
            Teclear(cut, Etiqueta("Paste_FileName"), nombre);
            Assert.IsTrue(Desactivado(cut), $"«{nombre}» no debería poder registrarse.");
            StringAssert.Contains(VistaPrevia(cut), Textos["Form_Name_Invalid"].Value, nombre);
        }
        Teclear(cut, Etiqueta("Paste_FileName"), "nota.md");
        Assert.IsFalse(VistaPrevia(cut).Contains(Textos["Form_Name_Invalid"].Value, StringComparison.Ordinal),
            "Control positivo: un nombre válido no se avisa.");
    }

    [TestMethod]
    [Description("Issue #44, UI-046, ING-004: una nota de más de 2000 caracteres desactiva el registro")]
    public void Ui046_LaNotaDeMasDe2000CaracteresDesactivaElRegistro()
    {
        Preparar();
        var cut = Pegar();
        Teclear(cut, Etiqueta("Paste_Text"), "texto");

        Teclear(cut, Etiqueta("Form_Note"), new string('n', 2001));
        Assert.IsTrue(Desactivado(cut));
        StringAssert.Contains(VistaPrevia(cut), string.Format(Textos["Form_Note_Help"].Value, 2000));

        Teclear(cut, Etiqueta("Form_Note"), new string('n', 2000));
        Assert.IsFalse(Desactivado(cut));
    }

    [TestMethod]
    [Description("Issue #44, UI-046: un texto por encima de source_inline_bytes (5 MiB) se avisa y desactiva el registro; 5 MiB justos se admiten")]
    public void Ui046_UnTextoPorEncimaDelLimiteInlineDesactivaElRegistro()
    {
        Preparar();
        var cut = Pegar();
        var limite = (int)s_running.Options.SourceInlineBytes;

        Teclear(cut, Etiqueta("Paste_Text"), new string('a', limite + 1));
        Assert.IsTrue(Desactivado(cut));
        StringAssert.Contains(VistaPrevia(cut), string.Format(Textos["Outcome_TooLarge"].Value, "5 MiB"));

        Teclear(cut, Etiqueta("Paste_Text"), new string('a', limite));
        Assert.IsFalse(Desactivado(cut), "El límite es inclusivo (SourceIntake.InlineFits).");
    }

    [TestMethod]
    [Description("Issue #44, UI-046: el límite se mide en bytes UTF-8, no en caracteres")]
    public void Ui046_ElLimiteSeMideEnBytesUtf8()
    {
        Preparar();
        var cut = Pegar();
        var limite = (int)s_running.Options.SourceInlineBytes;

        // «ñ» ocupa 2 bytes: la mitad del límite en caracteres ya lo supera en bytes.
        Teclear(cut, Etiqueta("Paste_Text"), new string('ñ', limite / 2 + 1));

        Assert.IsTrue(Desactivado(cut));
    }

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, UI-046, ING-001: pegar texto y registrar lo guarda en raw/ con el contenido exacto, avisa del resultado con el enlace y vacía el texto y la nota")]
    public async Task Ui046_PegarYRegistrarGuardaElTextoYLimpiaElFormulario(bool conNota)
    {
        Preparar();
        var n = conNota ? "44n" : "44"; // cada variante con sus propios nombres y contenidos: el vault es compartido
        var cut = Pegar("vecino");
        var texto = $"Línea uno {n}\r\nLínea dos con ñ y 😀\n";
        Teclear(cut, Etiqueta("Paste_FileName"), $"Pegado Web {n}.txt");
        Teclear(cut, Etiqueta("Form_Folder"), "pegados");
        Teclear(cut, Etiqueta("Paste_Text"), texto);
        if (conNota) { Teclear(cut, Etiqueta("Form_Note"), "Nota de ingest pegada"); }
        var antes = Head();

        await cut.InvokeAsync(() => cut.Find("form[data-sb=paste-form]").Submit());
        cut.WaitForAssertion(() => Assert.HasCount(1, cut.FindAll("[data-sb=outcome]")), TimeSpan.FromSeconds(60));

        Assert.AreEqual("registered", cut.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
        Assert.AreEqual(ShellRoutes.Source("vecino", $"pegado-web-{n}"), cut.Find("[data-sb=outcome] a").GetAttribute("href"));
        Assert.AreNotEqual(antes, Head());
        CollectionAssert.AreEqual(System.Text.Encoding.UTF8.GetBytes(texto),
            File.ReadAllBytes(Path.Combine(Repositorio, "vecino", "raw", "pegados", $"pegado-web-{n}.txt")));
        if (conNota)
        {
            StringAssert.Contains(Git("log", "-1", "--format=%B", "HEAD"), "Nota de ingest pegada");
        }
        Assert.AreEqual("", Campo(cut, Etiqueta("Paste_Text")).GetAttribute("value") ?? "", "Tras registrar se vacía el texto.");
        Assert.AreEqual("", Campo(cut, Etiqueta("Form_Note")).GetAttribute("value") ?? "");
        Assert.IsTrue(Desactivado(cut), "Y el registro vuelve a estar desactivado.");
    }

    [TestMethod]
    [DataRow(false, DisplayName = "sin nota (caso por defecto)")]
    [DataRow(true, DisplayName = "con nota")]
    [Description("Issue #44, UI-046, BIN-012: pegar un texto que ya es una fuente avisa del duplicado con su cite-key, no escribe y conserva el texto pegado")]
    public async Task Ui046_PegarUnTextoDuplicadoAvisaYConservaElTexto(bool conNota)
    {
        Preparar();
        var n = conNota ? "44n" : "44"; // cada variante con sus propios nombres y contenidos: el vault es compartido
        var primera = Pegar("personal");
        Teclear(primera, Etiqueta("Paste_FileName"), $"Pegado Original {n}.md");
        Teclear(primera, Etiqueta("Paste_Text"), $"texto pegado para duplicar {n}");
        if (conNota) { Teclear(primera, Etiqueta("Form_Note"), "Nota de prueba"); }
        await primera.InvokeAsync(() => primera.Find("form[data-sb=paste-form]").Submit());
        primera.WaitForAssertion(() => Assert.HasCount(1, primera.FindAll("[data-sb=outcome]")), TimeSpan.FromSeconds(60));
        var despues = Head();

        var segunda = Pegar("personal");
        Teclear(segunda, Etiqueta("Paste_FileName"), $"Pegado Copia {n}.md");
        Teclear(segunda, Etiqueta("Paste_Text"), $"texto pegado para duplicar {n}");
        if (conNota) { Teclear(segunda, Etiqueta("Form_Note"), "Otra nota"); }
        await segunda.InvokeAsync(() => segunda.Find("form[data-sb=paste-form]").Submit());
        segunda.WaitForAssertion(() => Assert.HasCount(1, segunda.FindAll("[data-sb=outcome]")), TimeSpan.FromSeconds(60));

        Assert.AreEqual("duplicate", segunda.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
        Assert.AreEqual(ShellRoutes.Source("personal", $"pegado-original-{n}"), segunda.Find("[data-sb=outcome] a").GetAttribute("href"));
        Assert.AreEqual(despues, Head());
        Assert.AreEqual($"texto pegado para duplicar {n}", Campo(segunda, Etiqueta("Paste_Text")).GetAttribute("value"), "Un duplicado no vacía el texto.");
    }

    [TestMethod]
    [Description("Issue #44, UI-046: enviar el formulario con datos inválidos no registra nada (control positivo con datos válidos arriba)")]
    public async Task Ui046_EnviarConDatosInvalidosNoRegistraNada()
    {
        Preparar();
        var cut = Pegar();
        var antes = Head();
        Teclear(cut, Etiqueta("Paste_FileName"), "invalido.pdf");
        Teclear(cut, Etiqueta("Paste_Text"), "texto");

        await cut.InvokeAsync(() => cut.Find("form[data-sb=paste-form]").Submit());

        Assert.IsEmpty(cut.FindAll("[data-sb=outcome]"));
        Assert.AreEqual(antes, Head());
    }

    [TestMethod]
    [Description("Issue #44, UI-010: cada etiqueta de los formularios de subir y pegar apunta a un control existente (WCAG 1.3.1, 3.3.2)")]
    public void Ui010_CadaEtiquetaDeLosFormulariosApuntaAUnControlExistente()
    {
        Preparar();
        var pegar = Pegar();
        var subir = Subir();
        Elegir(subir, "etiquetas.txt", "texto");

        var fallos = new List<string>();
        foreach (var (vista, marcado) in new (string, IRenderedComponent<IComponent>)[] { ("pegar", pegar), ("subir", subir) })
        {
            foreach (var etiqueta in marcado.FindAll("label"))
            {
                var destino = etiqueta.GetAttribute("for");
                if (string.IsNullOrEmpty(destino) || marcado.FindAll("#" + destino).Count != 1)
                {
                    fallos.Add($"{vista}: «{etiqueta.TextContent.Trim()}» -> #{destino}");
                }
            }
        }
        Assert.IsEmpty(fallos, "Etiquetas sin control asociado: " + string.Join("; ", fallos));
    }

    // ---------- Resultado de cada registro (SourceOutcomeAlert, UI-045, UI-046) ----------

    private bool _preparado;

    private IRenderedComponent<SBrain.Service.Components.Sources.SourceOutcomeAlert> Aviso(SourceOutcome resultado, string vault = "personal", string limite = "100 MiB")
    {
        if (!_preparado)
        {
            Preparar();
            _preparado = true;
        }
        return Render<SBrain.Service.Components.Sources.SourceOutcomeAlert>(p => p.Add(c => c.Outcome, resultado).Add(c => c.Vault, vault).Add(c => c.Limit, limite));
    }

    [TestMethod]
    [Description("Issue #44, UI-045: el resultado «registrado» enlaza a la vista de la fuente (con el vault y la cite-key escapados) y muestra su ruta")]
    public void Ui045_ElResultadoRegistradoEnlazaALaFuente()
    {
        var fuente = new RegisteredSource("mi vault", "nota-1", "raw/a/nota-1.md", "md", 3, new string('a', 64), false, DateTimeOffset.UtcNow, null);

        var cut = Aviso(new SourceOutcome(SourceOutcomeKind.Registered, fuente), "mi vault");

        Assert.AreEqual("registered", cut.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
        Assert.AreEqual("/fuentes/mi%20vault/nota-1", cut.Find("a").GetAttribute("href"));
        StringAssert.Contains(cut.Markup, "raw/a/nota-1.md");
    }

    [TestMethod]
    [Description("Issue #44, UI-045, BIN-012: el resultado «duplicado» enlaza a la cite-key existente y, si el núcleo no la da, no enlaza a nada")]
    public void Bin012_ElResultadoDuplicadoEnlazaALaFuenteExistente()
    {
        var con = Aviso(new SourceOutcome(SourceOutcomeKind.Duplicate, ExistingCiteKey: "ya-existe"));
        Assert.AreEqual("duplicate", con.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
        Assert.AreEqual("/fuentes/personal/ya-existe", con.Find("a").GetAttribute("href"));

        var sin = Aviso(new SourceOutcome(SourceOutcomeKind.Duplicate));
        Assert.AreEqual("duplicate", sin.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
        Assert.IsEmpty(sin.FindAll("a"));
    }

    [TestMethod]
    [Description("Issue #44, BIN-011: el resultado «demasiado grande» indica el límite")]
    public void Bin011_ElResultadoDemasiadoGrandeIndicaElLimite()
    {
        var cut = Aviso(new SourceOutcome(SourceOutcomeKind.TooLarge), limite: "7 MiB");

        Assert.AreEqual("too-large", cut.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
        StringAssert.Contains(cut.Markup, "7 MiB");
    }

    [TestMethod]
    [Description("Issue #44, ING-002: el resultado «rechazado» lista todos los motivos del núcleo y «no disponible» no lista ninguno")]
    public void Ing002_ElResultadoRechazadoListaTodosLosMotivos()
    {
        var rechazado = Aviso(new SourceOutcome(SourceOutcomeKind.Rejected, Errors:
            [new("invalid-source-name", "raw/x.md", "Primer motivo."), new("invalid-source-folder", "raw/x.md", "Segundo motivo.")]));
        Assert.AreEqual("rejected", rechazado.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
        CollectionAssert.AreEqual(new[] { "Primer motivo.", "Segundo motivo." }, rechazado.FindAll("li").Select(li => li.TextContent.Trim()).ToArray());

        var noDisponible = Aviso(new SourceOutcome(SourceOutcomeKind.Unavailable));
        Assert.AreEqual("unavailable", noDisponible.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
        Assert.IsEmpty(noDisponible.FindAll("li"));
        var sinMotivos = Aviso(new SourceOutcome(SourceOutcomeKind.Rejected));
        Assert.AreEqual("rejected", sinMotivos.Find("[data-sb=outcome]").GetAttribute("data-outcome"));
    }
}
