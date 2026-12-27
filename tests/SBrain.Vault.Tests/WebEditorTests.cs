using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using Phydelta.Ph4Blazor;
using Phydelta.Ph4Blazor.Integrations.CodeEditor;
using SBrain.Service;
using SBrain.Service.Components;
using SBrain.Service.Components.Editing;
using SBrain.Service.Components.Pages;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #43: el editor de páginas con bUnit sobre la instalación real en proceso (escritura y choque reales). Cubre
/// UI-032 a UI-034, UI-037 a UI-040 y UI-042 y DIAG-020 a través de los componentes (<see cref="PageEditor"/>,
/// <see cref="EditorPage"/>, <see cref="MergePanel"/>, <see cref="NewPageForm"/>). El texto del editor se simula
/// invocando el <c>ValueChanged</c> del <see cref="CodeEditor"/>, que es lo que haría el navegador.
/// </summary>
[TestClass]
public sealed class WebEditorTests : BunitContext
{
    private static ReadingWorld s_world = null!;
    private static RunningInstallation s_running = null!;
    private static PageEditing s_editing = null!;
    private static string s_repo = "";

    [ClassInitialize]
    public static async Task Prepare(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext _)
    {
        s_world = ReadingWorld.CreateSynthetic();
        s_running = await RunningInstallation.StartAsync(s_world, new FakeMermaidValidator());
        s_editing = new PageEditing(s_running.Content, s_running.Installation, new FakeMermaidValidator());
        s_repo = Path.Combine(s_running.Options.DataDirectory, "repos", ReadingInstallation.RepositoryId);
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
        Services.AddVaultViews(s_running);
        Services.AddSingleton(s_editing);
        Services.AddSingleton<IShellData>(new Datos(new ShellVault("personal", "Personal"), new ShellVault("vecino", "Vecino")));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<EditingTexts> Textos => Services.GetRequiredService<IStringLocalizer<EditingTexts>>();

    private static string Head() => ReadingInstallation.Git(s_repo, "rev-parse", "HEAD").Trim();

    private static string FileAt(string path) => ReadingInstallation.Git(s_repo, "show", "HEAD:" + path);

    private IRenderedComponent<PageEditor> Editor(string slug, string? carpeta = null, string? tipo = null, string? titulo = null) =>
        Render<PageEditor>(p => p.Add(c => c.Vault, "personal").Add(c => c.Slug, slug).Add(c => c.Folder, carpeta)
            .Add(c => c.Type, tipo).Add(c => c.Title, titulo));

    private static string Texto(IRenderedComponent<PageEditor> cut) => cut.FindComponent<CodeEditor>().Instance.Value ?? "";

    private static async Task Escribir(IRenderedComponent<PageEditor> cut, string texto)
    {
        var editor = cut.FindComponent<CodeEditor>();
        await cut.InvokeAsync(() => editor.Instance.ValueChanged.InvokeAsync(texto));
    }

    private static void Pulsar(IRenderedComponent<PageEditor> cut, string texto) =>
        cut.FindAll("button").First(boton => boton.TextContent.Trim() == texto).Click();

    private static async Task<string> CrearAsync(string slug, string cuerpo)
    {
        var abierta = s_editing.Open("personal", slug);
        var texto = FrontmatterText.NewPage("concept", slug.Replace('-', ' ')) + cuerpo;
        var resultado = await s_editing.SaveAsync(new("personal", slug, true, "wiki", texto, abierta.Base), CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Saved, resultado.Outcome, string.Join("|", resultado.Errors ?? []));
        return Head();
    }

    // ---------- UI-032, UI-033, UI-034: abrir, formulario y vista previa ----------

    [TestMethod]
    [Description("Issue #43, UI-032, UI-033, UI-042: abrir una página existente muestra su texto, el formulario, la descripción de hasta 500 caracteres y la vista previa")]
    public void Ui032_AbrirUnaPaginaExistenteMuestraTextoFormularioYVistaPrevia()
    {
        Preparar();
        var cut = Editor("nota-a");

        Assert.AreEqual(s_world.Page(s_world.Personal, "nota-a").Markdown, Texto(cut));
        Assert.IsEmpty(cut.FindAll("section.sb-merge"));
        Assert.IsFalse(cut.Markup.Contains(string.Format(Textos["Editor_Creating"].Value, "nota-a", "wiki"), StringComparison.Ordinal),
            "Una página existente no se abre en modo creación.");
        Assert.AreEqual("Nota A", cut.FindAll("input[maxlength='200']:not(#imagen-alternativo)")[0].GetAttribute("value"), "El formulario muestra el título.");
        Assert.AreEqual("500", cut.Find("input[maxlength='500']").GetAttribute("maxlength"), "UI-042: la descripción admite 500 caracteres.");
        foreach (var clave in new[] { "Toolbar_Save", "Toolbar_Validate", "Toolbar_Discard", "Format_Bold", "Format_Wikilink", "Format_Mermaid" })
        {
            Assert.IsTrue(cut.FindAll("button").Any(boton => boton.TextContent.Trim() == Textos[clave].Value), clave);
        }
        var previa = cut.Find("article.sb-reading");
        StringAssert.Contains(previa.TextContent, "Sección uno");
        StringAssert.Contains(previa.InnerHtml, "nota-a", "La vista previa resuelve los enlaces como la lectura.");
    }

    [TestMethod]
    [Description("Issue #43, UI-038, UI-018: abrir /editar/{vault}/{slug-inexistente} en EditorPage renderiza el modo creación y no escribe nada")]
    public void Ui038_UnSlugInexistenteAbreElModoCreacion()
    {
        Preparar();
        var antes = Head();

        var cut = Render<EditorPage>(p => p.Add(c => c.vaultName, "personal").Add(c => c.slug, "idea-sin-crear-43"));

        StringAssert.Contains(cut.Markup, string.Format(Textos["Editor_Creating"].Value, "idea-sin-crear-43", "wiki"));
        var texto = cut.FindComponent<CodeEditor>().Instance.Value!;
        StringAssert.StartsWith(texto, "---\n");
        StringAssert.Contains(texto, "title: Idea sin crear 43");
        Assert.AreEqual(antes, Head(), "Abrir el editor no guarda nada.");
    }

    [TestMethod]
    [Description("Issue #43, UI-038: en modo creación la carpeta, el tipo y el título indicados llegan al texto inicial y al aviso")]
    public void Ui038_ElModoCreacionUsaCarpetaTipoYTitulo()
    {
        Preparar();

        var cut = Editor("mi-entidad-43", "wiki/personas", "entity", "Mi entidad");

        StringAssert.Contains(cut.Markup, string.Format(Textos["Editor_Creating"].Value, "mi-entidad-43", "wiki/personas"));
        var leido = FrontmatterText.Read(Texto(cut), "personal");
        Assert.AreEqual("entity", leido.Draft.Type);
        Assert.AreEqual("Mi entidad", leido.Draft.Title);
    }

    [TestMethod]
    [Description("Issue #43, UI-032, UI-034, FM-022: cambiar un campo del formulario reescribe solo el frontmatter y el cuerpo del editor queda igual")]
    public async Task Ui034_ElFormularioReescribeElFrontmatterYDejaElCuerpo()
    {
        Preparar();
        await CrearAsync("form-a-texto", "Cuerpo   \nsin cambios\n");
        var cut = Editor("form-a-texto");
        var original = Texto(cut);

        cut.FindAll("input[maxlength='200']:not(#imagen-alternativo)")[0].Change("Título desde el formulario");

        cut.WaitForAssertion(() =>
        {
            var texto = Texto(cut);
            StringAssert.Contains(texto, "title: Título desde el formulario");
            Assert.AreEqual(original[FrontmatterText.BodyStart(original)..], texto[FrontmatterText.BodyStart(texto)..]);
        });
    }

    [TestMethod]
    [Description("Issue #43, UI-034: editar el texto actualiza el formulario; un YAML ilegible lo desactiva y manda el texto")]
    public async Task Ui034_ElTextoActualizaElFormularioYUnYamlRotoLoDesactiva()
    {
        Preparar();
        await CrearAsync("texto-a-form", "Cuerpo.\n");
        var cut = Editor("texto-a-form");
        var original = Texto(cut);

        await Escribir(cut, original.Replace("title: texto a form", "title: Escrito a mano"));
        cut.WaitForAssertion(() => Assert.AreEqual("Escrito a mano", cut.FindAll("input[maxlength='200']:not(#imagen-alternativo)")[0].GetAttribute("value")));

        await Escribir(cut, "---\ntype: concept\n  mal: sangrado\n---\nCuerpo.\n");
        cut.WaitForAssertion(() => StringAssert.Contains(cut.Markup, Textos["Form_Unavailable"].Value));
        Assert.IsEmpty(cut.FindAll("input[maxlength='200']:not(#imagen-alternativo)"), "Sin YAML legible no hay campos que editar.");

        await Escribir(cut, original);
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("input[maxlength='200']:not(#imagen-alternativo)"), "Control: con YAML válido el formulario vuelve."));
    }

    [TestMethod]
    [Description("Issue #43, UI-034, UI-037: escribir una lista sin cerrar en el frontmatter no rompe el editor: el formulario se desactiva")]
    public async Task Ui034_UnaListaSinCerrarNoRompeElEditor()
    {
        Preparar();
        await CrearAsync("lista-sin-cerrar", "Cuerpo.\n");
        var cut = Editor("lista-sin-cerrar");

        await Escribir(cut, "---\ntitle: [sin cerrar\ntype: concept\n---\nCuerpo.\n");

        cut.WaitForAssertion(() => StringAssert.Contains(cut.Markup, Textos["Form_Unavailable"].Value));
        Assert.AreEqual("---\ntitle: [sin cerrar\ntype: concept\n---\nCuerpo.\n", Texto(cut), "El texto del propietario se conserva.");
    }

    [TestMethod]
    [Description("Issue #43, UI-033, DIAG-020: la vista previa se recalcula al escribir y pinta wikilinks y diagramas como la lectura")]
    public async Task Ui033_LaVistaPreviaSeRecalculaAlEscribir()
    {
        Preparar();
        await CrearAsync("previa-en-vivo", "Inicio.\n");
        var cut = Editor("previa-en-vivo");

        await Escribir(cut, Texto(cut) + "\nNuevo párrafo con [[nota-a]].\n\n```mermaid\nflowchart TD\n  A --> B\n```\n");

        cut.WaitForAssertion(() =>
        {
            var previa = cut.Find("article.sb-reading");
            StringAssert.Contains(previa.TextContent, "Nuevo párrafo");
            Assert.IsNotEmpty(previa.QuerySelectorAll("figure"), "El bloque Mermaid se dibuja como en la lectura.");
        }, TimeSpan.FromSeconds(10));
    }

    // ---------- UI-037: validar ----------

    [TestMethod]
    [Description("Issue #43, UI-037: Validar muestra todos los errores a la vez, cada uno con su línea y en el margen del editor, y no guarda nada")]
    public async Task Ui037_ValidarMuestraTodosLosErroresConSuLinea()
    {
        Preparar();
        await CrearAsync("para-validar", "Cuerpo.\n");
        var cut = Editor("para-validar");
        var antes = Head();
        const string invalido = "---\ntype: inventado\ntitle: Con errores\nlang: fr\n---\nCuerpo\n\n```mermaid\nROTO\n```\n";

        await Escribir(cut, invalido);
        Pulsar(cut, Textos["Toolbar_Validate"].Value);

        cut.WaitForAssertion(() =>
        {
            var lista = cut.Find($"section[aria-label='{Textos["Editor_Issues"].Value}']");
            Assert.HasCount(3, lista.QuerySelectorAll("li"), "Tipo, idioma y Mermaid a la vez.");
            foreach (var linea in new[] { 2, 4, 8 })
            {
                Assert.IsTrue(lista.QuerySelectorAll("button").Any(boton => boton.TextContent == string.Format(Textos["Editor_Line"].Value, linea)),
                    $"Falta el error de la línea {linea}.");
            }
        });
        var margen = cut.FindComponent<CodeEditor>().Instance.Diagnostics!;
        CollectionAssert.AreEquivalent(new[] { 2, 4, 8 }, margen.Select(marca => marca.Line).ToArray());
        Assert.AreEqual(antes, Head(), "Validar no guarda.");
    }

    [TestMethod]
    [Description("Issue #43, UI-037: Guardar un borrador inválido no guarda, muestra los errores y deja el borrador; control positivo: corregido, sí guarda")]
    public async Task Ui037_GuardarUnBorradorInvalidoNoGuardaYCorregidoSi()
    {
        Preparar();
        await CrearAsync("guardar-invalido", "Cuerpo.\n");
        var cut = Editor("guardar-invalido");
        var original = Texto(cut);
        var antes = Head();
        var roto = original.Replace("type: concept", "type: inventado");

        await Escribir(cut, roto);
        Pulsar(cut, Textos["Toolbar_Save"].Value);

        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll($"section[aria-label='{Textos["Editor_Issues"].Value}'] li")));
        Assert.AreEqual(antes, Head());
        Assert.AreEqual(roto, Texto(cut), "El borrador se conserva.");
        Assert.IsEmpty(cut.FindAll("section.sb-merge"));

        await Escribir(cut, original + "Corregido.\n");
        Pulsar(cut, Textos["Toolbar_Save"].Value);
        cut.WaitForAssertion(() => Assert.AreNotEqual(antes, Head()), TimeSpan.FromSeconds(60));
        StringAssert.Contains(FileAt("personal/wiki/guardar-invalido.md"), "Corregido.");
    }

    // ---------- UI-039, UI-040: choque ----------

    private async Task<(IRenderedComponent<PageEditor> Cut, string Mine, string Current, string HeadAfterOther)> ChoqueAsync(string slug)
    {
        await CrearAsync(slug, "Original.\n");
        var cut = Editor(slug);
        var original = Texto(cut);
        // Otra persona guarda antes que el propietario del editor.
        var abierta = s_editing.Open("personal", slug);
        var ajeno = await s_editing.SaveAsync(new("personal", slug, false, "wiki", abierta.Markdown + "Línea ajena.\n", abierta.Base),
            CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Saved, ajeno.Outcome);
        var tras = Head();
        var mia = original + "Línea mía.\n";
        await Escribir(cut, mia);
        Pulsar(cut, Textos["Toolbar_Save"].Value);
        cut.WaitForAssertion(() => Assert.IsNotEmpty(cut.FindAll("section.sb-merge")), TimeSpan.FromSeconds(60));
        return (cut, mia, ajeno.SavedText!, tras);
    }

    [TestMethod]
    [Description("Issue #43, UI-039, UI-040: guardar con la página cambiada muestra el panel de choque con MergeView, no escribe y conserva el borrador")]
    public async Task Ui040_UnChoqueMuestraElPanelDeCombinacionYConservaElBorrador()
    {
        Preparar();

        var (cut, mia, _, tras) = await ChoqueAsync("choque-panel");

        Assert.IsNotNull(cut.FindComponent<MergeView>(), "El choque usa la vista de combinación a tres vías.");
        Assert.AreEqual(tras, Head(), "No se sobrescribe nada.");
        Assert.AreEqual(mia, Texto(cut), "El borrador sigue en el editor.");
        Assert.IsTrue(cut.FindComponent<CodeEditor>().Instance.ReadOnly, "Mientras decide, el texto no se edita.");
        Assert.IsTrue(cut.FindAll("button").Any(boton => boton.TextContent.Trim() == Textos["Merge_KeepMine"].Value));
        Assert.IsTrue(cut.FindAll("button").Any(boton => boton.TextContent.Trim() == Textos["Merge_KeepCurrent"].Value));
        Assert.IsTrue(cut.FindAll("button").First(boton => boton.TextContent.Trim() == Textos["Toolbar_Save"].Value).HasAttribute("disabled"),
            "No se puede guardar a ciegas durante el choque.");
    }

    [TestMethod]
    [Description("Issue #43, UI-040: elegir la versión actual la deja en el editor con la base actualizada y sin guardar")]
    public async Task Ui040_ElegirLaActualLaDejaEnElEditorSinGuardar()
    {
        Preparar();
        var (cut, _, vigente, tras) = await ChoqueAsync("choque-actual");

        Pulsar(cut, Textos["Merge_KeepCurrent"].Value);

        cut.WaitForAssertion(() => Assert.IsEmpty(cut.FindAll("section.sb-merge")));
        Assert.AreEqual(vigente, Texto(cut));
        Assert.IsFalse(cut.FindComponent<CodeEditor>().Instance.ReadOnly);
        Assert.AreEqual(tras, Head(), "Elegir no guarda.");
    }

    [TestMethod]
    [Description("Issue #43, UI-039, UI-040: elegir la propia deja ese texto con la base actualizada: no guarda al elegir y el siguiente Guardar ya no choca")]
    public async Task Ui040_ElegirLaMiaYGuardarConLaBaseActualizada()
    {
        Preparar();
        var (cut, mia, _, tras) = await ChoqueAsync("choque-mia");

        Pulsar(cut, Textos["Merge_KeepMine"].Value);

        cut.WaitForAssertion(() => Assert.IsEmpty(cut.FindAll("section.sb-merge")));
        Assert.AreEqual(mia, Texto(cut));
        Assert.AreEqual(tras, Head(), "Elegir no guarda.");

        Pulsar(cut, Textos["Toolbar_Save"].Value);

        cut.WaitForAssertion(() => Assert.AreNotEqual(tras, Head()), TimeSpan.FromSeconds(60));
        Assert.IsEmpty(cut.FindAll("section.sb-merge"), "Con la base actualizada ya no hay choque.");
        StringAssert.Contains(FileAt("personal/wiki/choque-mia.md"), "Línea mía.");
    }

    [TestMethod]
    [Description("Issue #43, UI-040: si la página se borró o renombró, el panel lo indica y ofrece guardar como página nueva")]
    public void Ui040_UnaPaginaBorradaOfreceGuardarComoNueva()
    {
        Preparar();
        var guardadas = 0;
        var cut = Render<MergePanel>(p => p.Add(c => c.BaseText, "base").Add(c => c.MineText, "mía").Add(c => c.CurrentText, null)
            .Add(c => c.OnSaveAsNew, () => guardadas++));

        Assert.IsEmpty(cut.FindComponents<MergeView>(), "Sin versión actual no hay nada que combinar.");
        StringAssert.Contains(cut.Markup, Textos["Merge_Gone"].Value);
        cut.FindAll("button").Single(boton => boton.TextContent.Trim() == Textos["Merge_SaveAsNew"].Value).Click();
        Assert.AreEqual(1, guardadas);

        var existente = Render<MergePanel>(p => p.Add(c => c.BaseText, "base").Add(c => c.MineText, "mía").Add(c => c.CurrentText, "actual"));
        Assert.IsNotEmpty(existente.FindComponents<MergeView>(), "Control positivo: con versión actual sí hay combinación.");
        Assert.IsFalse(existente.Markup.Contains(Textos["Merge_SaveAsNew"].Value, StringComparison.Ordinal));
    }

    // ---------- UI-038: diálogo «Nueva página» ----------

    [TestMethod]
    [Description("Issue #43, UI-038, VAULT-012: el diálogo enseña el slug derivado, avisa si existe y solo deja crear con un slug libre")]
    public void Ui038_ElDialogoNuevaPaginaAvisaDeUnSlugExistente()
    {
        Preparar();
        var cut = Render<NewPageForm>(p => p.Add(c => c.Vault, "personal"));
        var crear = () => cut.Find("button[type=submit]");
        Assert.IsTrue(crear().HasAttribute("disabled"), "Sin título no se puede crear.");

        cut.Find("#nueva-pagina-titulo").Input("Nota A");
        StringAssert.Contains(cut.Markup, string.Format(Textos["New_Slug_Exists"].Value, "nota-a"));
        Assert.IsTrue(crear().HasAttribute("disabled"), "Con un slug existente no se crea.");

        cut.Find("#nueva-pagina-titulo").Input("Una Idea Totalmente Nueva");
        StringAssert.Contains(cut.Markup, string.Format(Textos["New_Slug"].Value, "una-idea-totalmente-nueva"));
        Assert.IsFalse(cut.Markup.Contains(string.Format(Textos["New_Slug_Exists"].Value, "una-idea-totalmente-nueva"), StringComparison.Ordinal));
        Assert.IsFalse(crear().HasAttribute("disabled"), "Con un slug libre se puede crear.");
    }

    [TestMethod]
    [Description("Issue #43, UI-038, UI-013: el inicio de un vault ofrece «Nueva página»")]
    public void Ui038_ElInicioDelVaultOfreceNuevaPagina()
    {
        Preparar();
        var cut = Render<VaultHome>(p => p.Add(c => c.vaultName, "personal"));

        Assert.IsTrue(cut.FindAll("button").Any(boton => boton.TextContent.Trim() == Textos["New_Button"].Value));
    }

    // ---------- UI-035, UI-036: autocompletado ----------

    [TestMethod]
    [Description("Issue #47, UI-035, UI-036: el editor sugiere páginas y citas del vault, y las secciones del texto sin guardar")]
    public async Task Ui035_ElEditorSugiereReferencias()
    {
        Preparar();
        var cut = Editor("nota-a");
        var editor = cut.FindComponent<CodeEditor>();
        async Task<string[]> Sugerir(string disparador, string consulta) => [.. (await cut.InvokeAsync(() => editor.Instance.CompletionProvider!(
            new CodeCompletionContext(disparador + consulta, disparador, consulta, 1, 1, false), CancellationToken.None))).Select(item => item.InsertText!)];

        CollectionAssert.AreEqual(new[] { "[[", "[@" }, editor.Instance.CompletionTriggers!.ToArray());
        CollectionAssert.AreEqual(new[] { "huerfana]]" }, await Sugerir("[[", "huerf"));
        CollectionAssert.AreEqual(new[] { "manual]" }, await Sugerir("[@", "man"));
        await Escribir(cut, Texto(cut) + "\n## Recién escrita\n");
        CollectionAssert.AreEqual(new[] { "nota-a#Recién escrita]]" }, await Sugerir("[[", "nota-a#recien"));
    }
}
