using System.Text;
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
using SBrain.Service.Components.Pages;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #44, tanda 2: conflictos (UI-053, ALC-041 a ALC-043, SYNC-030 a SYNC-036) con bUnit sobre la instalación real en
/// proceso. Los conflictos son reales: una escritura de agente con una base superada que toca el mismo fichero. Cubre el
/// criterio «un conflicto se puede revisar y resolver desde la web; la resolución queda registrada».
/// </summary>
[TestClass]
public sealed class WebConflictsTests : BunitContext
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

    private void Preparar()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddSingleton(new ConflictDesk(s_running.Installation));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<ConflictsTexts> Textos => Services.GetRequiredService<IStringLocalizer<ConflictsTexts>>();

    private static string Repositorio => Path.Combine(s_running.Options.DataDirectory, "repos", ReadingInstallation.RepositoryId);

    private static string Git(params string[] argumentos) => ReadingInstallation.Git(Repositorio, argumentos).Trim();

    private static string Head() => ReadingInstallation.Git(Repositorio, "rev-parse", "HEAD").Trim();

    private static VaultSynchronization Escritor =>
        s_running.Installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId).Writer!;

    private static string Pagina(string slug, string cuerpo) =>
        $"---\ntitle: {slug}\ntype: concept\nsources: [manual]\n---\n\n# {slug}\n\n{cuerpo} [@manual]\n";

    private static VaultSyncWrite Escritura(string @base, VaultSyncActor actor, string ruta, string contenido) =>
        new(@base, new(VaultSyncOperation.WritePage, "personal", Page: Path.GetFileNameWithoutExtension(ruta),
                Actor: actor, Token: actor == VaultSyncActor.Agent ? "token-prueba" : null),
            [new VaultSyncEdit(ruta, Encoding.UTF8.GetBytes(contenido))]);

    private static async Task<VaultSyncWriteResult> EscribirAsync(VaultSyncWrite escritura) =>
        await s_running.Installation.WriteAsync(ReadingInstallation.RepositoryId, escritura, CancellationToken.None);

    /// <summary>Crea un conflicto abierto real en <c>personal/wiki/{slug}.md</c>: base, versión actual y entrante.</summary>
    private static async Task<(string Id, string Ruta, string Base, string Actual, string Entrante)> ConflictoAsync(
        string slug, string cuerpoBase = "Texto de base.", string cuerpoActual = "Texto actual.", string cuerpoEntrante = "Texto entrante.")
    {
        var ruta = $"personal/wiki/{slug}.md";
        var creada = await EscribirAsync(Escritura(Escritor.Revision, VaultSyncActor.Owner, ruta, Pagina(slug, cuerpoBase)));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, creada.Outcome, string.Join("|", creada.Errors ?? []));
        var actual = await EscribirAsync(Escritura(creada.Revision, VaultSyncActor.Owner, ruta, Pagina(slug, cuerpoActual)));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, actual.Outcome, string.Join("|", actual.Errors ?? []));
        var choque = await EscribirAsync(Escritura(creada.Revision, VaultSyncActor.Agent, ruta, Pagina(slug, cuerpoEntrante)));
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, choque.Outcome, string.Join("|", choque.Errors ?? []));
        return (choque.ConflictId!, ruta, Pagina(slug, cuerpoBase), Pagina(slug, cuerpoActual), Pagina(slug, cuerpoEntrante));
    }

    private IRenderedComponent<ConflictView> VistaSinEsperar(string id, string repositorio = ReadingInstallation.RepositoryId) =>
        Render<ConflictView>(p => p.Add(c => c.Repository, repositorio).Add(c => c.Id, id));

    /// <summary>Renderiza la vista y espera a que termine de abrir el conflicto (SYNC-035: se lee del repositorio con su turno).</summary>
    private IRenderedComponent<ConflictView> Vista(string id, string repositorio = ReadingInstallation.RepositoryId)
    {
        var cut = VistaSinEsperar(id, repositorio);
        cut.WaitForAssertion(() => Assert.IsEmpty(cut.FindAll("[data-sb=conflict-loading]")), TimeSpan.FromSeconds(30));
        return cut;
    }

    private static IElement Panel(IRenderedComponent<ConflictView> cut, string ruta) =>
        cut.Find($"[data-sb=conflict-file][data-path='{ruta}']");

    /// <summary>Marca la elección de un fichero (0 entrante, 1 actual, 2 combinación editada) y espera a que la vista la
    /// pinte: con la máquina cargada el renderizado llega después del evento, y la combinación tiene que estar ya en
    /// pantalla para seguir.</summary>
    private static void Elegir(IRenderedComponent<ConflictView> cut, string ruta, int opcion)
    {
        Panel(cut, ruta).QuerySelectorAll("input[type=radio]")[opcion].Change(new[] { "Incoming", "Current", "Edited" }[opcion]);
        cut.WaitForAssertion(() =>
        {
            Assert.IsTrue(Panel(cut, ruta).QuerySelectorAll("input[type=radio]")[opcion].HasAttribute("checked"),
                "La opción elegida aparece marcada.");
            if (opcion == 2)
            {
                Assert.IsNotNull(Panel(cut, ruta).QuerySelector("[data-sb=merge-manual], .sb-code-editor"),
                    "La combinación está en pantalla.");
            }
        }, TimeSpan.FromSeconds(30));
    }

    private static bool ResolverDesactivado(IRenderedComponent<ConflictView> cut) => cut.Find("[data-sb=resolve]").HasAttribute("disabled");

    // El editor de la combinación manual se pinta después del clic; con las clases en paralelo puede tardar.
    private static IRenderedComponent<CodeEditor> EditorManual(IRenderedComponent<ConflictView> cut)
    {
        cut.WaitForAssertion(() => Assert.HasCount(1, cut.FindComponents<CodeEditor>()), TimeSpan.FromSeconds(30));
        return cut.FindComponents<CodeEditor>().Single();
    }

    private static async Task ResolverAsync(IRenderedComponent<ConflictView> cut) =>
        await cut.InvokeAsync(() => cut.Find("[data-sb=resolve]").Click());

    private static string Blob(string ruta, string revision = "HEAD") => ReadingInstallation.Git(Repositorio, "show", $"{revision}:{ruta}");

    [TestMethod]
    [Description("UI-060: con ?vault= la lista de conflictos se limita a ese vault y sus enlaces lo conservan; sin él, todos")]
    public async Task Ui060_LaListaSeFiltraPorElVaultDeLaDireccion()
    {
        Preparar();
        var (id, _, _, _, _) = await ConflictoAsync("filtro-por-vault");
        var navegacion = Services.GetRequiredService<NavigationManager>();
        var enlace = ShellRoutes.Conflict(ReadingInstallation.RepositoryId, id);

        string[] Enlaces(string ruta)
        {
            navegacion.NavigateTo(ruta);
            return Render<ConflictsPage>().FindAll("a").Select(a => a.GetAttribute("href")!).ToArray();
        }

        CollectionAssert.Contains(Enlaces("conflictos"), enlace);
        CollectionAssert.Contains(Enlaces("conflictos?vault=personal"), ShellRoutes.In(enlace, "personal"));
        Assert.IsFalse(Enlaces("conflictos?vault=vecino").Any(href => href.StartsWith(enlace, StringComparison.Ordinal)));
    }

    // ---------- ConflictDesk y ConflictFileChoice (lógica de la vista) ----------

    [TestMethod]
    [Description("Issue #44, SYNC-034: Text devuelve UTF-8 válido y null para binario con NUL, UTF-8 inválido, contenido ausente o versión nula")]
    public void Sync034_TextSoloDevuelveTextoUtf8SinNulos()
    {
        VaultSyncVersion Version(byte[]? contenido, string? noDisponible = null) => new("100644", "abc", contenido, noDisponible);

        Assert.AreEqual("Ñandú 😀\r\n", ConflictDesk.Text(Version(Encoding.UTF8.GetBytes("Ñandú 😀\r\n"))));
        Assert.AreEqual("", ConflictDesk.Text(Version([])), "Un fichero vacío es texto.");
        Assert.IsNull(ConflictDesk.Text(Version([0x41, 0x00, 0x42])), "Un NUL indica binario.");
        Assert.IsNull(ConflictDesk.Text(Version([0xC3, 0x28])), "UTF-8 inválido no es texto.");
        Assert.IsNull(ConflictDesk.Text(Version(null, "objeto ausente")));
        Assert.IsNull(ConflictDesk.Text(null));
    }

    [TestMethod]
    [DataRow("personal/raw/notas/manual.md", true, DisplayName = "raw/ del vault")]
    [DataRow("personal/raw/x.pdf", true, DisplayName = "raw/ directo")]
    [DataRow("personal/wiki/raw/x.md", false, DisplayName = "raw/ anidado en wiki no es fuente")]
    [DataRow("personal/wiki/nota.md", false, DisplayName = "página")]
    [DataRow("personal/rawx/nota.md", false, DisplayName = "carpeta que solo empieza por raw")]
    [Description("Issue #44, SYNC-034: IsRaw reconoce solo las fuentes de raw/ de un vault")]
    public void Sync034_IsRawReconoceLasFuentes(string ruta, bool esperado) =>
        Assert.AreEqual(esperado, ConflictDesk.IsRaw(ruta));

    [TestMethod]
    [Description("Issue #44, SYNC-034: CanCombine exige los dos lados en texto y que no sea raw/")]
    public void Sync034_CanCombineExigeDosTextosFueraDeRaw()
    {
        static VaultSyncVersion? V(string? texto) => texto is null ? null : new("100644", "abc", Encoding.UTF8.GetBytes(texto));
        static VaultSyncConflictFile F(string ruta, VaultSyncVersion? actual, VaultSyncVersion? entrante) => new(ruta, V("b"), actual, entrante, true);

        Assert.IsTrue(ConflictDesk.CanCombine(F("personal/wiki/a.md", V("a"), V("c"))), "Control positivo: dos textos fuera de raw/.");
        Assert.IsFalse(ConflictDesk.CanCombine(F("personal/raw/a.md", V("a"), V("c"))), "Raw no se combina.");
        Assert.IsFalse(ConflictDesk.CanCombine(F("personal/wiki/a.md", null, V("c"))), "Falta la actual.");
        Assert.IsFalse(ConflictDesk.CanCombine(F("personal/wiki/a.md", V("a"), null)), "Falta la entrante.");
        Assert.IsFalse(ConflictDesk.CanCombine(F("personal/wiki/a.md", new("100644", "x", [0, 1, 2]), V("c"))), "Binaria.");
    }

    [TestMethod]
    [Description("Issue #44, SYNC-034: Complete exige versión elegida, y para la combinación editada, bloques resueltos o edición manual")]
    public void Sync034_CompleteDependeDeLaEleccion()
    {
        Assert.IsFalse(new ConflictFileChoice().Complete, "Sin elegir.");
        Assert.IsTrue(new ConflictFileChoice { Kind = VaultSyncChoiceKind.Incoming }.Complete);
        Assert.IsTrue(new ConflictFileChoice { Kind = VaultSyncChoiceKind.Current }.Complete);
        Assert.IsFalse(new ConflictFileChoice { Kind = VaultSyncChoiceKind.Edited }.Complete, "Combinación con bloques pendientes.");
        Assert.IsTrue(new ConflictFileChoice { Kind = VaultSyncChoiceKind.Edited, MergeResolved = true }.Complete);
        Assert.IsTrue(new ConflictFileChoice { Kind = VaultSyncChoiceKind.Edited, Manual = true }.Complete);
        Assert.IsTrue(new ConflictFileChoice { Kind = VaultSyncChoiceKind.Incoming, MergeResolved = false, Manual = false }.Complete,
            "Los flags de combinación no afectan a una versión elegida.");
    }

    [TestMethod]
    [Description("Issue #44, SYNC-034: ToChoice usa el texto combinado, o el editado a mano si Manual, en UTF-8 sin BOM; sin elección falla")]
    public void Sync034_ToChoiceUsaElTextoCorrecto()
    {
        var incoming = new ConflictFileChoice { Kind = VaultSyncChoiceKind.Incoming, Merged = "ignorado" }.ToChoice("a/b.md");
        Assert.AreEqual(new VaultSyncChoice("a/b.md", VaultSyncChoiceKind.Incoming), incoming);
        Assert.IsNull(incoming.Content);

        var combinada = new ConflictFileChoice { Kind = VaultSyncChoiceKind.Edited, Merged = "combinada ñ", Edited = "a mano" }.ToChoice("a/b.md");
        CollectionAssert.AreEqual(new UTF8Encoding(false).GetBytes("combinada ñ"), combinada.Content);

        var manual = new ConflictFileChoice { Kind = VaultSyncChoiceKind.Edited, Merged = "combinada", Edited = "a mano ñ", Manual = true }.ToChoice("a/b.md");
        CollectionAssert.AreEqual(new UTF8Encoding(false).GetBytes("a mano ñ"), manual.Content);
        Assert.AreNotEqual(0xEF, manual.Content![0], "Sin BOM.");

        Assert.ThrowsExactly<InvalidOperationException>(() => new ConflictFileChoice().ToChoice("a/b.md"));
    }

    // ---------- Lista de conflictos (UI-053) ----------

    [TestMethod]
    [Description("Issue #44, UI-053, SYNC-030: la lista muestra un conflicto abierto real con su operación, vault y enlace a su vista")]
    public async Task Ui053_LaListaMuestraUnConflictoAbiertoConSuEnlace()
    {
        Preparar();
        var (id, ruta, _, _, _) = await ConflictoAsync("lista-uno");

        var cut = Render<ConflictsPage>();

        var tabla = cut.Find("[data-sb=conflicts]");
        var enlace = tabla.QuerySelectorAll("a").Single(a => a.GetAttribute("href") == ShellRoutes.Conflict(ReadingInstallation.RepositoryId, id));
        StringAssert.Contains(enlace.TextContent, "lista-uno");
        StringAssert.Contains(tabla.TextContent, ruta);
        StringAssert.Contains(tabla.TextContent, "personal");
        Assert.IsEmpty(cut.FindAll("[data-status]"), "Sin el interruptor no hay columna de estado.");
        Assert.IsEmpty(cut.FindAll("[data-sb=conflicts] ~ .empty-state"));
    }

    [TestMethod]
    [Description("Issue #44, UI-053, SYNC-036: el interruptor de resueltos añade los resueltos con su estado; un descartado sigue consultable")]
    public async Task Sync036_ElInterruptorMuestraLosResueltosYLosDescartados()
    {
        Preparar();
        var abierto = await ConflictoAsync("lista-abierto");
        var resuelto = await ConflictoAsync("lista-resuelto");
        var descartado = await ConflictoAsync("lista-descartado");
        var head = Escritor.Revision;
        var r = await s_running.Installation.ResolveAsync(ReadingInstallation.RepositoryId, resuelto.Id, head,
            [new(resuelto.Ruta, VaultSyncChoiceKind.Incoming)], false, CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, r.Outcome, string.Join("|", r.Errors ?? []));
        var d = await s_running.Installation.ResolveAsync(ReadingInstallation.RepositoryId, descartado.Id, Escritor.Revision,
            [new(descartado.Ruta, VaultSyncChoiceKind.Current)], true, CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Discarded, d.Outcome);

        var cut = Render<ConflictsPage>();
        Assert.IsTrue(cut.FindAll("a").Any(a => a.GetAttribute("href") == ShellRoutes.Conflict(ReadingInstallation.RepositoryId, abierto.Id)));
        Assert.IsFalse(cut.FindAll("a").Any(a => a.GetAttribute("href") == ShellRoutes.Conflict(ReadingInstallation.RepositoryId, resuelto.Id)),
            "Por defecto solo los abiertos.");

        cut.Find("[data-sb=show-resolved] input, input[data-sb=show-resolved]").Change(true);

        string Estado(string id) => cut.FindAll("tr").Single(tr => tr.QuerySelectorAll("a").Any(a => a.GetAttribute("href") ==
            ShellRoutes.Conflict(ReadingInstallation.RepositoryId, id))).QuerySelector("[data-status]")!.GetAttribute("data-status")!;
        Assert.AreEqual("open", Estado(abierto.Id));
        Assert.AreEqual("resolved", Estado(resuelto.Id));
        Assert.AreEqual("discarded", Estado(descartado.Id));

        cut.Find("[data-sb=show-resolved] input, input[data-sb=show-resolved]").Change(false);
        Assert.IsFalse(cut.FindAll("a").Any(a => a.GetAttribute("href") == ShellRoutes.Conflict(ReadingInstallation.RepositoryId, resuelto.Id)));
    }

    // ---------- Vista de un conflicto (UI-053, ALC-043) ----------

    [TestMethod]
    [Description("Issue #44, UI-053, ALC-043: un id o un repositorio inexistente muestra el estado vacío y ningún botón de resolver")]
    public async Task Ui053_UnConflictoInexistenteMuestraElEstadoVacio()
    {
        Preparar();
        var (id, _, _, _, _) = await ConflictoAsync("vista-existe");
        Assert.IsNotEmpty(Vista(id).FindAll("[data-sb=resolve]"), "Control positivo: el conflicto real sí tiene botón.");

        foreach (var cut in new[] { Vista("no-existe"), Vista(id, "otro-repo") })
        {
            StringAssert.Contains(cut.Markup, Textos["Conflict_NotFound_Text"].Value);
            Assert.IsEmpty(cut.FindAll("[data-sb=resolve]"));
            Assert.IsEmpty(cut.FindAll("[data-sb=conflict-file]"));
        }
    }

    [TestMethod]
    [Description("Issue #44, UI-053, ALC-043: la vista muestra los metadatos de la operación y un panel por fichero con las versiones")]
    public async Task Ui053_LaVistaMuestraMetadatosYElPanelDelFichero()
    {
        Preparar();
        var (id, ruta, _, _, _) = await ConflictoAsync("vista-meta");

        var cut = Vista(id);

        var meta = cut.Find("[data-sb=conflict-meta]").TextContent;
        StringAssert.Contains(meta, "vista-meta");
        StringAssert.Contains(meta, "personal");
        StringAssert.Contains(meta, ReadingInstallation.RepositoryId);
        StringAssert.Contains(meta, string.Format(Textos["Actor_Agent"].Value, "token-prueba"));
        Assert.AreEqual("open", cut.Find("[data-sb=conflict-meta] [data-status]").GetAttribute("data-status"));
        Assert.AreEqual(1, cut.FindAll("[data-sb=conflict-file]").Count(p => p.GetAttribute("data-path") == ruta));
        Assert.AreEqual(3, Panel(cut, ruta).QuerySelectorAll("input[type=radio]").Length, "Entrante, actual y combinación en un fichero de texto.");
        Assert.IsTrue(ResolverDesactivado(cut), "Sin elegir, no se puede resolver.");
        Assert.IsEmpty(cut.FindAll("[data-sb=resolution]"));
    }

    [TestMethod]
    [Description("Issue #44, UI-053, SYNC-034: resolver con «entrante» confirma un commit con la versión entrante y la vista pasa a resuelta")]
    public async Task Sync034_ResolverConEntranteConfirmaUnCommitYPasaAResuelto()
    {
        Preparar();
        var (id, ruta, _, _, entrante) = await ConflictoAsync("resolver-entrante");
        var cut = Vista(id);
        var antes = Head();
        Elegir(cut, ruta, 0);
        Assert.IsFalse(ResolverDesactivado(cut), "Con una elección completa se activa.");

        await ResolverAsync(cut);

        var resolucion = cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        Assert.AreNotEqual(antes, Head(), "Resolver crea un commit.");
        Assert.AreEqual(entrante, Blob(ruta));
        var registrada = Escritor.ReadConflict(id)!.Resolution!;
        Assert.AreEqual(Head(), registrada.Commit, "La resolución queda registrada con su commit.");
        StringAssert.Contains(resolucion.TextContent, Head()[..12]);
        StringAssert.Contains(resolucion.TextContent, ruta);
        Assert.AreEqual("resolved", cut.Find("[data-sb=conflict-meta] [data-status]").GetAttribute("data-status"));
        Assert.IsEmpty(cut.FindAll("[data-sb=resolve]"), "Un conflicto resuelto ya no se resuelve.");
        Assert.IsEmpty(Panel(cut, ruta).QuerySelectorAll("input[type=radio]"));
    }

    [TestMethod]
    [Description("Issue #44, UI-053, SYNC-036: «actual» en todo pide confirmación; al aceptar descarta la operación sin commit")]
    public async Task Sync036_ActualEnTodoPideConfirmacionYAlAceptarDescarta()
    {
        Preparar();
        var (id, ruta, _, vigente, _) = await ConflictoAsync("resolver-actual");
        var cut = Vista(id);
        var host = Render<ModalHost>();
        var antes = Head();
        Elegir(cut, ruta, 1);

        var resolviendo = ResolverAsync(cut);
        host.WaitForAssertion(() => Assert.IsNotEmpty(host.FindAll("button")), TimeSpan.FromSeconds(30));
        Assert.AreEqual(antes, Head(), "Mientras se confirma, no se escribe nada.");
        Assert.AreEqual(VaultSyncConflictStatus.Open, Escritor.ReadConflict(id)!.Status);
        host.FindAll("button").Single(b => b.TextContent.Trim() == Textos["Discard_Confirm"].Value).Click();
        await resolviendo;

        cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        Assert.AreEqual(antes, Head(), "Descartar no crea commit.");
        Assert.AreEqual(vigente, Blob(ruta));
        var registrada = Escritor.ReadConflict(id)!.Resolution!;
        Assert.IsNull(registrada.Commit);
        Assert.AreEqual("discarded", cut.Find("[data-sb=conflict-meta] [data-status]").GetAttribute("data-status"));
        StringAssert.Contains(cut.Find("[data-sb=resolution]").TextContent, ruta);
    }

    [TestMethod]
    [Description("Issue #44, UI-053, SYNC-036: cancelar la confirmación de descartar no cambia nada y el conflicto sigue abierto")]
    public async Task Sync036_CancelarLaConfirmacionNoCambiaNada()
    {
        Preparar();
        var (id, ruta, _, _, _) = await ConflictoAsync("resolver-cancelar");
        var cut = Vista(id);
        var host = Render<ModalHost>();
        var antes = Head();
        Elegir(cut, ruta, 1);

        var resolviendo = ResolverAsync(cut);
        host.WaitForAssertion(() => Assert.IsNotEmpty(host.FindAll("button")), TimeSpan.FromSeconds(30));
        host.FindAll("button").Single(b => b.TextContent.Trim() == Textos["Cancel"].Value).Click();
        await resolviendo;

        Assert.AreEqual(antes, Head());
        Assert.AreEqual(VaultSyncConflictStatus.Open, Escritor.ReadConflict(id)!.Status);
        Assert.IsEmpty(cut.FindAll("[data-sb=resolution]"));
        Assert.IsEmpty(cut.FindAll("[data-sb=resolve-problem]"));
        Assert.IsFalse(ResolverDesactivado(cut), "Se conserva la elección y se puede reintentar.");
    }

    [TestMethod]
    [Description("Issue #44, UI-053, SYNC-034: la combinación editada a mano se confirma con exactamente el texto editado")]
    public async Task Sync034_LaCombinacionEditadaSeConfirmaConElTextoExacto()
    {
        Preparar();
        var (id, ruta, _, _, _) = await ConflictoAsync("resolver-combinada", "Base.", "Actual.", "Entrante.");
        var cut = Vista(id);
        Elegir(cut, ruta, 2);
        Assert.IsTrue(ResolverDesactivado(cut), "La combinación con bloques sin elegir no está completa.");
        cut.Find("[data-sb=merge-manual]").Click();
        var combinada = Pagina("resolver-combinada", "Ñandú combinado a mano.\r\nSegunda línea 😀.");
        var editor = EditorManual(cut);
        await cut.InvokeAsync(() => editor.Instance.ValueChanged.InvokeAsync(combinada));
        Assert.IsFalse(ResolverDesactivado(cut));

        await ResolverAsync(cut);

        cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        CollectionAssert.AreEqual(Encoding.UTF8.GetBytes(combinada), File.ReadAllBytes(Path.Combine(Repositorio, "personal", "wiki", "resolver-combinada.md")),
            "El contenido confirmado es exactamente el editado.");
        Assert.AreEqual(Head(), Escritor.ReadConflict(id)!.Resolution!.Commit);
    }

    [TestMethod]
    [Description("Issue #44, SYNC-034: un resultado no válido muestra los errores, no confirma nada y conserva lo elegido; al corregirlo se confirma")]
    public async Task Sync034_UnResultadoNoValidoSeAvisaYConservaLoElegido()
    {
        Preparar();
        var (id, ruta, _, _, _) = await ConflictoAsync("resolver-invalido");
        var cut = Vista(id);
        var antes = Head();
        Elegir(cut, ruta, 2);
        cut.Find("[data-sb=merge-manual]").Click();
        var editor = EditorManual(cut);
        await cut.InvokeAsync(() => editor.Instance.ValueChanged.InvokeAsync("sin frontmatter\n"));

        await ResolverAsync(cut);

        var problema = cut.WaitForElement("[data-sb=resolve-problem]", TimeSpan.FromSeconds(30));
        StringAssert.Contains(problema.TextContent, Textos["Resolve_Invalid"].Value);
        Assert.IsNotEmpty(problema.QuerySelectorAll("li"), "Se listan los errores de validación.");
        Assert.AreEqual(antes, Head(), "No se confirma nada.");
        Assert.AreEqual(VaultSyncConflictStatus.Open, Escritor.ReadConflict(id)!.Status);
        Assert.IsEmpty(cut.FindAll("[data-sb=resolution]"));
        Assert.AreEqual("sin frontmatter\n", cut.FindComponents<CodeEditor>().Single().Instance.Value, "Se conserva lo editado.");

        var valido = Pagina("resolver-invalido", "Ya válido.");
        await cut.InvokeAsync(() => cut.FindComponents<CodeEditor>().Single().Instance.ValueChanged.InvokeAsync(valido));
        await ResolverAsync(cut);
        cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        Assert.AreEqual(valido, Blob(ruta));
        Assert.IsEmpty(cut.FindAll("[data-sb=resolve-problem]"));
    }

    [TestMethod]
    [Description("Issue #44, SYNC-035: si el fichero cambia entre abrir y resolver, no se confirma, se muestra la nueva versión actual, se conserva lo elegido y se puede resolver después")]
    public async Task Sync035_UnaVersionSuperadaMuestraLaNuevaActualYConservaLaEleccion()
    {
        Preparar();
        var (id, ruta, _, _, entrante) = await ConflictoAsync("resolver-stale");
        var cut = Vista(id);
        Elegir(cut, ruta, 0);
        var cambio = await EscribirAsync(Escritura(Escritor.Revision, VaultSyncActor.Owner, ruta, Pagina("resolver-stale", "Cambiada tras abrir el conflicto.")));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, cambio.Outcome, string.Join("|", cambio.Errors ?? []));
        var antes = Head();

        await ResolverAsync(cut);

        var problema = cut.WaitForElement("[data-sb=resolve-problem]", TimeSpan.FromSeconds(30));
        StringAssert.Contains(problema.TextContent, Textos["Resolve_Stale"].Value);
        Assert.AreEqual(antes, Head(), "Una base superada no escribe nada.");
        StringAssert.Contains(Panel(cut, ruta).TextContent, "Cambiada tras abrir el conflicto.", "Se enseña la nueva versión actual.");
        Assert.AreEqual(VaultSyncChoiceKind.Incoming, cut.FindComponent<SBrain.Service.Components.Conflicts.ConflictFilePanel>().Instance.Choice.Kind,
            "Se conserva la elección.");
        Assert.IsFalse(ResolverDesactivado(cut));

        await ResolverAsync(cut);

        cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        Assert.AreEqual(entrante, Blob(ruta));
    }

    // ---------- SYNC-035: la vista enseña la actual del HEAD al abrir ----------

    [TestMethod]
    [Description("Issue #44, SYNC-035, UI-053: si el propietario escribe B tras crearse el conflicto, la vista enseña B como actual (no la A guardada) y ConflictDesk.OpenAsync devuelve B con la revisión del HEAD")]
    public async Task Sync035_AlAbrirLaVistaEnseñaLaVersionActualDelHead()
    {
        Preparar();
        var (id, ruta, _, actualA, _) = await ConflictoAsync("abrir-actual", cuerpoActual: "Version A guardada.");
        var b = Pagina("abrir-actual", "Version B escrita despues por el propietario.");
        var cambio = await EscribirAsync(Escritura(Escritor.Revision, VaultSyncActor.Owner, ruta, b));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, cambio.Outcome, string.Join("|", cambio.Errors ?? []));
        Assert.AreEqual(actualA, Encoding.UTF8.GetString(Escritor.ReadConflict(id)!.Files.Single().Current!.Content!), "Precondición: lo guardado es A.");

        var abierto = await new ConflictDesk(s_running.Installation).OpenAsync(ReadingInstallation.RepositoryId, id, CancellationToken.None);

        Assert.IsNotNull(abierto);
        Assert.AreEqual(Head(), abierto.OpenedAt);
        Assert.AreEqual(b, ConflictDesk.Text(abierto.Conflict.Files.Single().Current), "La Current del fichero es B.");
        var cut = Vista(id);
        StringAssert.Contains(Panel(cut, ruta).TextContent, "Version B escrita despues por el propietario.");
        Assert.DoesNotContain("Version A guardada.", Panel(cut, ruta).TextContent, "La A guardada ya no es la actual.");
    }

    [TestMethod]
    [Description("Issue #44, SYNC-035, UI-053: resolver con «entrante» desde la vista que ya enseña B confirma; B queda en el historial y no hay pérdida silenciosa")]
    public async Task Sync035_ResolverConEntranteTrasLaEscrituraBConfirmaSinPerdidaSilenciosa()
    {
        Preparar();
        var (id, ruta, _, _, entrante) = await ConflictoAsync("abrir-entrante", cuerpoActual: "Version A.");
        var b = Pagina("abrir-entrante", "Version B del propietario.");
        var cambio = await EscribirAsync(Escritura(Escritor.Revision, VaultSyncActor.Owner, ruta, b));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, cambio.Outcome, string.Join("|", cambio.Errors ?? []));
        var cut = Vista(id);
        StringAssert.Contains(Panel(cut, ruta).TextContent, "Version B del propietario.", "El propietario ve B antes de decidir.");
        var antes = Head();
        Elegir(cut, ruta, 0);

        await ResolverAsync(cut);

        cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        Assert.IsEmpty(cut.FindAll("[data-sb=resolve-problem]"), "No se declara superado: la vista ya partía de B.");
        Assert.AreEqual(entrante, Blob(ruta));
        Assert.AreEqual(antes, Git("rev-parse", "HEAD^"), "El commit de resolución cuelga del HEAD que se vio (con B).");
        Assert.AreEqual(b, Blob(ruta, antes), "B sigue en el historial.");
    }

    [TestMethod]
    [Description("Issue #44, SYNC-035: resolver con una combinación sin solapes sobre la B escrita después conserva los cambios de B y los del entrante")]
    public async Task Sync035_ResolverConCombinacionTrasLaEscrituraBConservaLosCambiosDeB()
    {
        Preparar();
        const string baseTexto = "Uno.\n\nDos.\n\nTres.";
        var (id, ruta, _, _, _) = await ConflictoAsync("abrir-combinacion", baseTexto, "Uno A.\n\nDos.\n\nTres.", "Uno.\n\nDos.\n\nTres entrante.");
        var b = Pagina("abrir-combinacion", "Uno A.\n\nDos B.\n\nTres.");
        var cambio = await EscribirAsync(Escritura(Escritor.Revision, VaultSyncActor.Owner, ruta, b));
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, cambio.Outcome, string.Join("|", cambio.Errors ?? []));
        var cut = Vista(id);
        Elegir(cut, ruta, 2);
        Assert.IsFalse(ResolverDesactivado(cut), "Sin solapes, la combinación está completa.");

        await ResolverAsync(cut);

        cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        Assert.IsEmpty(cut.FindAll("[data-sb=resolve-problem]"));
        Assert.AreEqual(Pagina("abrir-combinacion", "Uno A.\n\nDos B.\n\nTres entrante."), Blob(ruta), "Los cambios de A, de B y del entrante, sin perder ninguno.");
    }

    [TestMethod]
    [Description("Issue #44, SYNC-035: un conflicto resuelto se abre con las versiones guardadas y no con las del HEAD")]
    public async Task Sync035_UnConflictoResueltoSeAbreConLasVersionesGuardadas()
    {
        Preparar();
        var (id, ruta, _, actual, _) = await ConflictoAsync("abrir-resuelto", cuerpoActual: "Version A guardada.");
        var r = await s_running.Installation.ResolveAsync(ReadingInstallation.RepositoryId, id, Escritor.Revision,
            [new(ruta, VaultSyncChoiceKind.Incoming)], false, CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, r.Outcome, string.Join("|", r.Errors ?? []));
        Assert.AreNotEqual(actual, Blob(ruta), "Precondición: el HEAD ya no tiene la A.");

        var abierto = await new ConflictDesk(s_running.Installation).OpenAsync(ReadingInstallation.RepositoryId, id, CancellationToken.None);

        Assert.IsNotNull(abierto);
        Assert.IsNotNull(abierto.Conflict.Resolution);
        Assert.AreEqual(actual, ConflictDesk.Text(abierto.Conflict.Files.Single().Current), "Devuelve la versión guardada, no la del HEAD.");
        var cut = Vista(id);
        StringAssert.Contains(Panel(cut, ruta).TextContent, "Version A guardada.");
    }

    [TestMethod]
    [Description("Issue #44, SYNC-035: mientras se abre el conflicto la vista muestra «conflict-loading» y ni el contenido ni el vacío de «no encontrado»")]
    public async Task Sync035_MientrasSeAbreSeVeElIndicadorDeCarga()
    {
        Preparar();
        var (id, ruta, _, _, _) = await ConflictoAsync("abrir-carga");
        var soltar = new TaskCompletionSource();
        var retenido = Escritor.ReadCheckoutAsync(async () =>
        {
            await soltar.Task;
            return 0;
        });

        var cut = VistaSinEsperar(id);

        Assert.IsNotEmpty(cut.FindAll("[data-sb=conflict-loading]"));
        Assert.DoesNotContain(Textos["Conflict_NotFound_Text"].Value, cut.Markup, "Cargando no es «no encontrado».");
        Assert.IsEmpty(cut.FindAll("[data-sb=conflict-file]"));

        soltar.SetResult();
        await retenido;
        cut.WaitForElement($"[data-sb=conflict-file][data-path='{ruta}']", TimeSpan.FromSeconds(30));
        Assert.IsEmpty(cut.FindAll("[data-sb=conflict-loading]"));
    }

    // ---------- Combinación inicial (SYNC-034) ----------

    [TestMethod]
    [Description("Issue #44, SYNC-034: al elegir «Combinación editada» con cambios que no se solapan, «resolver» se activa sin editar a mano y el commit lleva la combinación de los dos cambios")]
    public async Task Sync034_LaCombinacionSinSolapesSeActivaSolaYSeConfirmaExacta()
    {
        Preparar();
        var (id, ruta, _, _, _) = await ConflictoAsync("combinar-sin-solape", "Uno.\n\nDos.\n\nTres.",
            "Uno actual.\n\nDos.\n\nTres.", "Uno.\n\nDos.\n\nTres entrante.");
        var cut = Vista(id);
        Assert.IsTrue(ResolverDesactivado(cut), "Control: sin elegir está desactivado.");

        Elegir(cut, ruta, 2);

        Assert.IsFalse(ResolverDesactivado(cut), "Sin bloques en conflicto, la combinación ya está completa.");
        Assert.IsEmpty(cut.FindAll("[data-sb=merge-pending]"));
        var choice = cut.FindComponent<SBrain.Service.Components.Conflicts.ConflictFilePanel>().Instance.Choice;
        Assert.IsFalse(choice.Manual);
        Assert.IsTrue(choice.MergeResolved);

        await ResolverAsync(cut);

        cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        Assert.AreEqual(Pagina("combinar-sin-solape", "Uno actual.\n\nDos.\n\nTres entrante."), Blob(ruta), "Exactamente los dos cambios.");
        Assert.AreEqual(Head(), Escritor.ReadConflict(id)!.Resolution!.Commit);
    }

    [TestMethod]
    [Description("Issue #44, SYNC-034: si los cambios se solapan, la combinación deja «resolver» desactivado y avisa de lo pendiente hasta elegir otra versión o editar a mano")]
    public async Task Sync034_LaCombinacionConSolapesQuedaPendienteHastaEditarOElegir()
    {
        Preparar();
        var (id, ruta, _, _, entrante) = await ConflictoAsync("combinar-solape", "Uno.\n\nDos.\n\nTres.",
            "Uno actual.\n\nDos.\n\nTres.", "Uno entrante.\n\nDos.\n\nTres.");
        var cut = Vista(id);
        var antes = Head();

        Elegir(cut, ruta, 2);

        Assert.IsTrue(ResolverDesactivado(cut), "Con un bloque en conflicto sin elegir, no se puede resolver.");
        Assert.IsNotEmpty(cut.FindAll("[data-sb=merge-pending]"));
        Assert.IsFalse(cut.FindComponent<SBrain.Service.Components.Conflicts.ConflictFilePanel>().Instance.Choice.MergeResolved);
        Assert.AreEqual(antes, Head());

        Elegir(cut, ruta, 0);
        Assert.IsFalse(ResolverDesactivado(cut), "Elegir una versión completa activa el botón.");
        await ResolverAsync(cut);
        cut.WaitForElement("[data-sb=resolution]", TimeSpan.FromSeconds(30));
        Assert.AreEqual(entrante, Blob(ruta));
    }

    [TestMethod]
    [Description("Issue #44, SYNC-034: un conflicto con un fichero de raw/ que choca no ofrece la combinación, solo entrante o actual")]
    public async Task Sync034_UnFicheroDeRawNoOfreceLaCombinacion()
    {
        Preparar();
        var ruta = "personal/raw/notas/conflicto-raw.md";
        // El validador de la instalación no admite escribir raw/ con una operación de página (solo un registro de fuente
        // o un ingest lo hacen), así que el choque se provoca con el núcleo y un validador que lo acepta todo.
        VaultSyncValidator todo = (_, _, _) => [];
        var creada = await Escritor.WriteAsync(Escritura(Escritor.Revision, VaultSyncActor.Owner, ruta, "# Base\n"), todo);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, creada.Outcome, string.Join("|", creada.Errors ?? []));
        var actual = await Escritor.WriteAsync(Escritura(creada.Revision, VaultSyncActor.Owner, ruta, "# Actual\n"), todo);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, actual.Outcome, string.Join("|", actual.Errors ?? []));
        var choque = await Escritor.WriteAsync(Escritura(creada.Revision, VaultSyncActor.Agent, ruta, "# Entrante\n"), todo);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, choque.Outcome, string.Join("|", choque.Errors ?? []));
        var cut = Vista(choque.ConflictId!);

        Assert.AreEqual(2, Panel(cut, ruta).QuerySelectorAll("input[type=radio]").Length);
        StringAssert.Contains(Panel(cut, ruta).TextContent, Textos["Choice_RawOnly"].Value);
        Assert.IsEmpty(cut.FindAll("[data-sb=merge-manual]"));
    }
}

/// <summary>Issue #44, UI-053: la lista de conflictos sin ninguno, sobre una instalación propia que nunca los tiene.</summary>
[TestClass]
public sealed class WebConflictsEmptyTests : BunitContext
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

    [TestMethod]
    [Description("Issue #44, UI-053: sin conflictos la lista muestra el estado vacío y ninguna tabla, también con el interruptor de resueltos")]
    public void Ui053_SinConflictosLaListaMuestraElEstadoVacio()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddSingleton(new ConflictDesk(s_running.Installation));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var textos = Services.GetRequiredService<IStringLocalizer<ConflictsTexts>>();

        var cut = Render<ConflictsPage>();

        StringAssert.Contains(cut.Markup, textos["Conflicts_Empty_Title"].Value);
        Assert.IsEmpty(cut.FindAll("[data-sb=conflicts]"));
        Assert.IsNotNull(cut.Find("[data-sb=show-resolved]"), "El interruptor está siempre.");

        cut.Find("[data-sb=show-resolved] input, input[data-sb=show-resolved]").Change(true);
        StringAssert.Contains(cut.Markup, textos["Conflicts_None_Title"].Value);
        Assert.IsEmpty(cut.FindAll("[data-sb=conflicts]"));
    }
}
