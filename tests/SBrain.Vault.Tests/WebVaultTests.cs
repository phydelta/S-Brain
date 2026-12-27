using System.Text.RegularExpressions;
using System.Xml.Linq;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.JSInterop;
using SBrain.Service;
using SBrain.Service.Components.Editing;
using SBrain.Service.Components.Lint;
using SBrain.Service.Components.Pages;

namespace SBrain.Vault.Tests;

/// <summary>Issue #24: panel de lint, revisión, historial, vistas por tipo, grafo, reglas e instalación (AC1-04 a AC1-06), con
/// bUnit sobre la instalación real en proceso. Cada prueba usa páginas propias.</summary>
[TestClass]
public sealed class WebVaultTests : BunitContext
{
    private static readonly TimeSpan Espera = TimeSpan.FromSeconds(60);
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

    private sealed class Datos : IShellData
    {
        public IReadOnlyList<ShellVault> Vaults() => [new("personal", "Personal"), new("vecino", "Vecino")];
        public ShellCounters Counters() => new(0, 0);
    }

    public WebVaultTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddVaultViews(s_running);
        Services.AddSingleton<IShellData>(new Datos());
        Services.AddSingleton(new PageEditing(s_running.Content, s_running.Installation));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private static RepositoryRuntime Repositorio => s_running.Installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId);
    private static VaultSynchronization Escritor => Repositorio.Writer!;
    private static SourceGit Git => new(Repositorio.Root);

    private static async Task<string> EscribirAsync(string slug, string cuerpo, bool agente = false, string vault = "personal")
    {
        var resultado = await s_running.Installation.WriteAsync(ReadingInstallation.RepositoryId, new VaultSyncWrite(Escritor.Revision,
            new(VaultSyncOperation.WritePage, vault, Page: slug, Actor: agente ? VaultSyncActor.Agent : VaultSyncActor.Owner,
                Token: agente ? "portatil" : null),
            [new($"{vault}/wiki/{slug}.md", System.Text.Encoding.UTF8.GetBytes($"---\ntype: concept\ntitle: {slug}\n{(agente ? "based_on: [nota-a]\n" : "")}---\n\n{cuerpo}\n"))]),
            CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, resultado.Outcome, string.Join("|", resultado.Errors ?? []));
        return resultado.Revision!;
    }

    private static string? Leer(string ruta) => new VaultGitFiles(Repositorio.Root, Git).Read(Escritor.Revision, ruta) is { } bytes
        ? System.Text.Encoding.UTF8.GetString(bytes) : null;

    private string[] SinRevisar() => Render<UnreviewedPage>(p => p.Add(c => c.vaultName, "personal"))
        .FindAll("[data-sb=unreviewed] tbody a[href*='/page/']").Select(a => a.TextContent.Trim()).ToArray();

    [TestMethod]
    [Description("AC1-05, FM-021, SYNC-043, UI-021, UI-022: lo que escribe un agente queda sin revisar hasta que el propietario lo edita o lo marca; marcarlo es un commit vacío con S-Brain-Reviewed")]
    public async Task Ac105_UnaPaginaDeAgenteQuedaSinRevisarHastaQueElPropietarioLaEditaOLaMarca()
    {
        await EscribirAsync("rev-editada", "Del agente.", agente: true);
        await EscribirAsync("rev-marcada", "Del agente.", agente: true);
        await EscribirAsync("rev-propia", "Del propietario.");
        var lista = SinRevisar();
        CollectionAssert.IsSubsetOf(new[] { "rev-editada", "rev-marcada" }, lista);
        Assert.IsLessThan(Array.IndexOf(lista, "rev-marcada"), Array.IndexOf(lista, "rev-editada"), "De la más antigua a la más reciente.");
        CollectionAssert.DoesNotContain(lista, "rev-propia");

        await EscribirAsync("rev-editada", "Corregida por el propietario.");
        CollectionAssert.DoesNotContain(SinRevisar(), "rev-editada");
        var inicio = s_running.Content.Read();
        Assert.AreEqual(SinRevisar().Length, VaultOverview.Home(inicio, inicio.Find("personal")!, null).Unreviewed);

        var antes = Escritor.Revision;
        var cut = Render<UnreviewedPage>(p => p.Add(c => c.vaultName, "personal"));
        var fila = cut.FindAll("[data-sb=unreviewed] tbody tr").Single(tr => tr.TextContent.Contains("rev-marcada"));
        StringAssert.Contains(fila.TextContent, "portatil", "Se ve qué agente la cambió.");
        await fila.QuerySelector("[data-sb=mark-reviewed]")!.ClickAsync(new());
        cut.WaitForAssertion(() => Assert.IsFalse(cut.FindAll("tbody tr").Any(tr => tr.TextContent.Contains("rev-marcada"))), Espera);

        var commit = Escritor.Revision;
        Assert.AreNotEqual(antes, commit);
        Assert.AreEqual(antes, Git.Text("rev-parse", commit + "^").Trim());
        Assert.AreEqual(Git.Text("rev-parse", antes + "^{tree}"), Git.Text("rev-parse", commit + "^{tree}"), "El commit va vacío.");
        StringAssert.Contains(Git.Text("log", "-1", "--format=%B", commit), "S-Brain-Reviewed: rev-marcada");
    }

    [TestMethod]
    [Description("FM-021, UI-022: una página de agente que se borra deja de contar como no revisada")]
    public async Task Ui022_UnaPaginaBorradaNoCuentaComoSinRevisar()
    {
        int Contadas()
        {
            var snapshot = s_running.Content.Read();
            return VaultOverview.Home(snapshot, snapshot.Find("personal")!, null).Unreviewed;
        }
        var antes = Contadas();
        await EscribirAsync("rev-borrada", "Del agente.", agente: true);
        Assert.AreEqual(antes + 1, Contadas());
        var borrado = await s_running.Installation.WriteAsync(ReadingInstallation.RepositoryId, new VaultSyncWrite(Escritor.Revision,
            new(VaultSyncOperation.Delete, "personal", Page: "rev-borrada", Actor: VaultSyncActor.Agent, Token: "portatil"),
            [new("personal/wiki/rev-borrada.md", null)]), CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, borrado.Outcome, string.Join("|", borrado.Errors ?? []));
        Assert.AreEqual(antes, Contadas());
    }

    [TestMethod]
    [Description("UI-041: mientras el propietario no decide, el borrador encontrado ni se sustituye ni se borra; y guardar enseguida no deja un borrador")]
    public async Task Ui041_ElBorradorEncontradoEsperaALaDecisionYGuardarCancelaElPendiente()
    {
        var modulo = JSInterop.SetupModule(UnsavedChanges.ModulePath);
        modulo.Mode = JSRuntimeMode.Loose;
        var viejo = new EditorDraft("base", "original", "de ayer", "", DateTimeOffset.UnixEpoch);
        modulo.Setup<IJSStreamReference>(UnsavedChanges.ReadMethod, "p/a").SetResult(new Flujo(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(viejo)));
        modulo.Setup<IJSStreamReference>(UnsavedChanges.ReadMethod, "p/b").SetResult(new Flujo("null"u8.ToArray()));
        int Veces(string metodo) => JSInterop.Invocations[metodo].Count;

        var cut = Render<UnsavedChanges>(p => p.Add(c => c.Key, "p/a").Add(c => c.Draft, viejo with { Text = "versión restaurada" }));
        cut.WaitForElement("[data-sb=draft-found]", Espera);
        cut.Render(p => p.Add(c => c.Draft, viejo with { Text = "una letra más" }));
        await Task.Delay(1500);
        cut.Render(p => p.Add(c => c.Draft, null));
        Assert.AreEqual((0, 0), (Veces(UnsavedChanges.WriteMethod), Veces(UnsavedChanges.RemoveMethod)));
        cut.Find("[data-sb=draft-found]");

        var otro = Render<UnsavedChanges>(p => p.Add(c => c.Key, "p/b"));
        await HastaAsync(() => Veces(UnsavedChanges.ReadMethod) == 2);
        await Task.Delay(200);
        otro.Render(p => p.Add(c => c.Draft, viejo with { Text = "rápido" }));
        otro.Render(p => p.Add(c => c.Draft, null));
        await Task.Delay(1500);
        Assert.AreEqual(0, Veces(UnsavedChanges.WriteMethod), "La escritura pendiente se cancela al guardar.");
    }

    [TestMethod]
    [Description("FM-021: no se da por revisada una versión que el propietario no ha visto")]
    public async Task Fm021_MarcarUnaVersionQueYaHaCambiadoNoLaDaPorRevisada()
    {
        var visto = await EscribirAsync("rev-cambia", "Primera.", agente: true);
        await EscribirAsync("rev-cambia", "Segunda.", agente: true);
        var resultado = await Revisor().MarkAsync("personal", "rev-cambia", visto);
        Assert.IsTrue(resultado.Stale);
        CollectionAssert.Contains(SinRevisar(), "rev-cambia");
        Assert.IsFalse((await Revisor().MarkAsync("personal", "no-existe", Escritor.Revision)).Done);
    }

    [TestMethod]
    [Description("AC1-06, UI-023 a UI-025: el historial enseña las versiones y sus diferencias, y restaurar guarda la antigua como un cambio normal")]
    public async Task Ac106_ElHistorialPermiteVerCompararYRestaurarUnaVersion()
    {
        var primera = await EscribirAsync("con-historia", "Texto original.");
        await EscribirAsync("con-historia", "Texto nuevo.", agente: true);
        var cut = Render<PageHistoryView>(p => p.Add(c => c.vaultName, "personal").Add(c => c.slug, "con-historia"));
        Assert.HasCount(2, cut.FindAll("[data-sb=versions] tbody tr"));
        StringAssert.Contains(cut.Find("[data-sb=version-rendered]").TextContent, "Texto nuevo.");
        await cut.FindAll("[data-sb=show-version]")[1].ClickAsync(new());
        StringAssert.Contains(cut.Find("[data-sb=version-rendered]").TextContent, "Texto original.");
        var enlace = Assert.ContainsSingle(cut.FindAll("[data-sb=restore-version]")).GetAttribute("href");
        Assert.AreEqual(ShellRoutes.EditorRestore("personal", "con-historia", primera), enlace);

        var antes = Escritor.Revision;
        var editor = Render<PageEditor>(p => p.Add(c => c.Vault, "personal").Add(c => c.Slug, "con-historia").Add(c => c.Version, primera));
        editor.Find("[data-sb=restoring]");
        Assert.AreEqual(antes, Escritor.Revision, "Abrir una versión no cambia nada.");
        await editor.FindAll("button").Single(b => b.TextContent.Trim() == Texto<EditingTexts>("Toolbar_Save")).ClickAsync(new());
        editor.WaitForAssertion(() => StringAssert.Contains(Leer("personal/wiki/con-historia.md"), "Texto original."), Espera);
        Assert.AreEqual(antes, Git.Text("rev-parse", Escritor.Revision + "^").Trim(), "Se añade un commit: el historial no se reescribe.");

        Assert.IsEmpty(Render<PageHistoryView>(p => p.Add(c => c.vaultName, "personal").Add(c => c.slug, "no-existe")).FindAll("[data-sb=versions]"));
    }

    [TestMethod]
    [Description("AC1-04, UI-050, LINT-012, LINT-019, LINT-034: aceptar un hallazgo escribe la excepción con su motivo y deja de verse al recalcular")]
    public async Task Ac104_AceptarUnHallazgoLoQuitaDelPanelYDejaElMotivoEnVaultYaml()
    {
        await EscribirAsync("con-rotos", "Va a [[falta-esta]] y a [[falta-otra]].");
        await Escritorio().RunAsync(CancellationToken.None);
        LintFinding[] Rotos() => Escritorio().OfPage("personal", "con-rotos").Where(item => item.Rule == "broken-link").ToArray();
        var hallazgo = Rotos().Single(item => item.Item == "falta-esta");
        var form = Render<AcceptExceptionForm>(p => p.Add(c => c.Finding, hallazgo));
        Assert.IsTrue(form.Find("[data-sb=accept-exception]").HasAttribute("disabled"), "El motivo es obligatorio.");
        form.Find("#excepcion-motivo").Input("Se escribirá más adelante");
        await form.Find("form").SubmitAsync();
        form.WaitForAssertion(() => StringAssert.Contains(Leer("personal/vault.yaml"), "Se escribirá más adelante"), Espera);
        var mensaje = Git.Text("log", "-1", "--format=%B", Escritor.Revision);
        StringAssert.Contains(mensaje, "S-Brain-Rule: broken-link");
        StringAssert.Contains(mensaje, "S-Brain-Path: wiki/con-rotos.md");

        Assert.AreEqual("falta-otra", Assert.ContainsSingle(Rotos()).Item, "Al aceptarlo, el panel espera al lint.");
        var aceptado = Escritor.Revision;
        Assert.IsTrue((await Escritorio().AcceptAsync(hallazgo, onlyItem: true, "Otra vez"))!.Done);
        Assert.AreEqual(aceptado, Escritor.Revision, "Aceptarlo dos veces no añade otra excepción.");
        var panel = Render<LintPage>();
        int EnPanel() => panel.FindAll("[data-sb=finding]").Count(card => card.TextContent.Contains("falta-esta") && card.QuerySelector("[data-sb=accepted]") is not null);
        panel.Find("#lint-pagina").Change("con-rotos");
        Assert.AreEqual(0, EnPanel());
        panel.Find("[data-sb=show-accepted] input, input[data-sb=show-accepted]").Change(true);
        Assert.AreEqual(1, EnPanel());
        Assert.IsFalse(LintDesk.CanAccept(hallazgo with { Rule = "frontmatter-invalid" }), "Un error no admite excepción (LINT-018).");
    }

    [TestMethod]
    [Description("AC1-04, LINT-028, LINT-034, LINT-035: un hallazgo semántico se ve con su evidencia, se descarta y se reabre")]
    public async Task Ac104_ElPanelCambiaElEstadoDeUnHallazgoSemantico()
    {
        var commit = await EscribirAsync("sem-uno", "Afirma una cosa.");
        var target = s_running.Content.Read().Find("personal")!;
        Assert.AreEqual(commit, target.Commit);
        Assert.HasCount(1, s_running.Installation.Semantic.Report(ReadingInstallation.RepositoryId, target, commit,
            [new("rules-drift", ["sem-uno"], "No sigue las reglas <b>", [new("sem-uno", "Afirma una cosa.", null)], Suggestion: "Reescribirla")], [target])!.Stored);
        s_running.Installation.Semantic.Close(target.Vault, commit, SemanticLintScopes.Default);

        var panel = Render<LintPage>();
        panel.Find("#lint-clase").Change("semantic");
        var tarjeta = Assert.ContainsSingle(panel.FindAll("[data-sb=finding]"));
        StringAssert.Contains(tarjeta.TextContent, "No sigue las reglas <b>");
        StringAssert.Contains(tarjeta.TextContent, "Reescribirla");
        Assert.IsNull(tarjeta.QuerySelector("[data-sb=accept]"), "Las excepciones son de los deterministas.");
        Assert.AreNotEqual(Texto<LintTexts>("LastClose_Never"), panel.FindAll("[data-sb=lint-summary] tbody tr").Single(tr => tr.TextContent.Contains("personal"))
            .QuerySelectorAll("td").Last().TextContent.Trim());

        panel.Find("[data-sb=state-discarded]").Click();
        Assert.IsEmpty(panel.FindAll("[data-sb=finding]"));
        panel.Find("#lint-estado").Change("discarded");
        panel.Find("[data-sb=state-open]").Click();
        panel.Find("#lint-estado").Change("");
        Assert.HasCount(1, panel.FindAll("[data-sb=finding]"));

        await EscribirAsync("sem-uno", "Ahora otra.");
        var despues = Render<LintPage>();
        despues.Find("#lint-clase").Change("semantic");
        Assert.HasCount(1, despues.FindAll("[data-sb=outdated]"), "Su página ha cambiado (LINT-029).");
    }

    [TestMethod]
    [Description("UI-014, UI-028: las páginas por tipo y el grafo del vault, con sus filtros y el límite de nodos")]
    public void Ui014_Ui028_LasVistasPorTipoYElGrafoFiltranLasPaginas()
    {
        Services.GetRequiredService<NavigationManager>().NavigateTo(ShellRoutes.VaultPages("personal", "diagramas"));
        var tipos = Render<VaultPagesView>(p => p.Add(c => c.vaultName, "personal"));
        tipos.WaitForAssertion(() => tipos.Find("[data-sb=typed-pages]"), Espera);
        var filas = tipos.FindAll("[data-sb=typed-pages] tbody a").Select(a => a.GetAttribute("href")).ToArray();
        CollectionAssert.Contains(filas, ShellRoutes.VaultPage("personal", "diagramas"));
        CollectionAssert.DoesNotContain(filas, ShellRoutes.VaultPage("personal", "nota-a"));

        var snapshot = s_running.Content.Read();
        var target = snapshot.Find("personal")!;
        var entero = LocalGraph.Whole(snapshot, target, null, null, null);
        Assert.HasCount(snapshot.Catalog(target).Pages.Count, entero.Nodes);
        Assert.IsTrue(entero.Edges.Any(edge => edge.Kind == GraphEdgeKind.BasedOn));
        Assert.IsFalse(entero.Nodes.Any(node => node.Href.Contains("/vecino/")), "Es el grafo de un solo vault.");
        Assert.AreEqual("Nota A", Assert.ContainsSingle(LocalGraph.Whole(snapshot, target, null, null, "alfa").Nodes).Label);
        Assert.IsEmpty(LocalGraph.Whole(snapshot, target, PageType.Concept, "wiki/no-hay", null).Nodes);

        var grafo = Render<VaultGraphView>(p => p.Add(c => c.vaultName, "personal"));
        Assert.IsNotEmpty(grafo.FindAll("[data-sb=graph-edges] tbody tr"), "Las referencias están también como tabla.");
        grafo.Find("#grafo-etiqueta").Change("alfa");
        StringAssert.StartsWith(grafo.Find("[data-sb=graph-size]").TextContent, "1 ");
        grafo.Find("#grafo-tipo").Change(nameof(PageType.Synthesis));
        Assert.IsEmpty(grafo.FindAll("[data-sb=graph-edges] tbody tr"), "Sin páginas que cumplan el filtro no hay grafo que dibujar.");
    }

    [TestMethod]
    [Description("UI-049, SCH-017: las reglas se validan antes de guardar y una base superada ofrece la combinación")]
    public async Task Ui049_LasReglasSeValidanYNoPisanUnCambioPosterior()
    {
        var edicion = new VaultRulesEditing(s_running.Content, s_running.Installation);
        var (@base, yaml) = edicion.Open("vecino", VaultFiles.Marker)!.Value;
        var invalida = await edicion.SaveAsync("vecino", VaultFiles.Marker, @base, yaml + "nada: 1\n", null);
        Assert.AreEqual(EditorSaveOutcome.Invalid, invalida.Outcome);
        Assert.AreEqual(yaml.Split('\n').Length, Assert.ContainsSingle(invalida.Issues).Line, "La marca va en la línea del campo.");

        var titulo = await edicion.SaveAsync("vecino", VaultFiles.Marker, @base, yaml.TrimEnd() + "\ntitle: Barrio\n", "Título nuevo");
        Assert.AreEqual(EditorSaveOutcome.Saved, titulo.Outcome, string.Join('|', titulo.Errors ?? []));
        Assert.AreEqual("Barrio", s_running.Content.Read().Find("vecino")!.Vault.Config.Title);
        var mensaje = Git.Text("log", "-1", "--format=%B", titulo.Revision!);
        StringAssert.Contains(mensaje, "S-Brain-Operation: edit-rules");
        StringAssert.Contains(mensaje, "Título nuevo");

        var superada = await edicion.SaveAsync("vecino", VaultFiles.Marker, @base, yaml.TrimEnd() + "\ntitle: Otro\n", null);
        Assert.AreEqual(EditorSaveOutcome.Stale, superada.Outcome);
        StringAssert.Contains(superada.CurrentText, "Barrio");
        Assert.IsNull(edicion.Open("vecino", "index.md"), "Solo se editan los dos ficheros de reglas.");

        var cut = Render<VaultRulesPage>(p => p.Add(c => c.vaultName, "vecino"));
        CollectionAssert.AreEqual(new[] { VaultFiles.Rules, VaultFiles.Marker }, cut.FindAll(".nav-link").Select(a => a.TextContent.Trim()).ToArray());
    }

    [TestMethod]
    [Description("UI-047: la imagen se confirma antes que la página, con un nombre libre, y la página abierta antes la puede usar")]
    public async Task Ui047_UnaImagenNuevaSeConfirmaAntesQueLaPaginaQueLaUsa()
    {
        var @base = await EscribirAsync("con-imagen", "Sin imagen.");
        var imagenes = new ImageIntake(s_running.Content, s_running.Installation, s_running.Options);
        Assert.AreEqual("plano-2.svg", imagenes.Target("personal", "Plano.SVG"), "El nombre ocupado no se reutiliza.");
        Assert.IsNull(imagenes.Target("personal", "guion.html"));
        var ruta = imagenes.Target("personal", "Mi Foto Ñandú.png")!;
        Assert.IsTrue((await imagenes.AddAsync("personal", ruta, [137, 80, 78, 71])).Done);
        Assert.AreEqual("![[a.png|b c]]", ImageIntake.Embed("a.png", " b[] c|\n"));

        var guardado = await new PageEditing(s_running.Content, s_running.Installation).SaveAsync(new("personal", "con-imagen", false, "wiki",
            $"---\ntype: concept\ntitle: con-imagen\n---\n\n{ImageIntake.Embed(ruta, "Un ave")}\n", @base), CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Saved, guardado.Outcome, string.Join('|', guardado.Errors ?? []));
        StringAssert.Contains(Git.Text("log", "-1", "--format=%B", guardado.Revision + "^"), "S-Brain-Operation: add-asset");

        const string Pagina = "---\ntitle: a\n---\n\nTexto\n";
        Assert.AreEqual(Pagina + "\n![[a.png]]\n", ImageIntake.OutOfFrontmatter("![[a.png]]" + Pagina));
        Assert.AreEqual(Pagina, ImageIntake.OutOfFrontmatter(Pagina));
    }

    [TestMethod]
    [Description("UI-041: los cambios sin guardar quedan en un borrador del navegador, que se ofrece al volver y se borra al guardar o descartar")]
    public async Task Ui041_ElBorradorSeGuardaSeRecuperaYSeBorra()
    {
        var modulo = JSInterop.SetupModule(UnsavedChanges.ModulePath);
        modulo.Mode = JSRuntimeMode.Loose;
        var draft = new EditorDraft("base", "original", "texto", "", DateTimeOffset.UnixEpoch);
        modulo.Setup<IJSStreamReference>(UnsavedChanges.ReadMethod, "p/a").SetResult(new Flujo(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(draft)));
        EditorDraft? recuperado = null;
        var cut = Render<UnsavedChanges>(p => p.Add(c => c.Key, "p/a").Add(c => c.OnRestore, value => recuperado = value));
        cut.WaitForElement("[data-sb=draft-restore]", Espera).Click();
        Assert.AreEqual(draft, recuperado);
        Assert.IsEmpty(cut.FindAll("[data-sb=draft-found]"));

        // El borrador de otra sesión ya se ha restaurado: a partir de aquí cuentan las escrituras nuevas.
        var borrados = JSInterop.Invocations[UnsavedChanges.RemoveMethod].Count;
        cut.Render(p => p.Add(c => c.Draft, draft with { Text = "más texto" }));
        await HastaAsync(() => JSInterop.Invocations[UnsavedChanges.WriteMethod].Count == 1);
        var escrito = System.Text.Json.JsonSerializer.Deserialize<EditorDraft>((string)JSInterop.Invocations[UnsavedChanges.WriteMethod][0].Arguments[1]!);
        Assert.AreEqual(draft with { Text = "más texto" }, escrito);
        cut.Render(p => p.Add(c => c.Draft, null));
        await HastaAsync(() => JSInterop.Invocations[UnsavedChanges.RemoveMethod].Count == borrados + 1);
    }

    /// <summary>Lo que no provoca un render no despierta a <c>WaitForAssertion</c>.</summary>
    private static async Task HastaAsync(Func<bool> condicion)
    {
        for (var intento = 0; !condicion(); intento++)
        {
            Assert.IsLessThan(200, intento, "No ha ocurrido en 20 s.");
            await Task.Delay(100);
        }
    }

    private sealed class Flujo(byte[] contenido) : IJSStreamReference
    {
        public long Length => contenido.Length;
        public ValueTask<Stream> OpenReadStreamAsync(long maxAllowedSize = 512000, CancellationToken cancellationToken = default) => new(new MemoryStream(contenido));
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new NotSupportedException();
        public ValueTask DisposeAsync() => default;
    }

    [TestMethod]
    [Description("UI-057, SRCH-027: la instalación se enseña en solo lectura, con sus versiones y las búsquedas junto al número de páginas")]
    public void Ui057_LaInstalacionEnsenaRepositoriosVersionesYBusquedas()
    {
        var cut = Render<InstallationPage>();
        StringAssert.Contains(cut.Find("[data-sb=repositories]").TextContent, ReadingInstallation.RemoteUrl);
        Assert.IsEmpty(cut.FindAll("[data-sb=repositories] input, [data-sb=repositories] button"));
        StringAssert.Contains(cut.Find("[data-sb=versions]").TextContent, ServiceVersion.McpContract);
        var snapshot = s_running.Content.Read();
        Assert.AreEqual(snapshot.Vaults.Sum(target => snapshot.Catalog(target).Pages.Count).ToString("N0"), cut.Find("[data-sb=total-pages]").TextContent);
    }

    [TestMethod]
    [Description("UI-007, UI-008: todos los textos existen en los dos idiomas con los mismos marcadores, y el código no usa claves que falten")]
    public void Ui008_TodosLosRecursosTienenLosDosIdiomasYLasClavesQueUsaLaWeb()
    {
        var servicio = Path.Combine(ReadingWorld.FindRoot(), "src", "SBrain.Service");
        Dictionary<string, string> Leer(string fichero) => XDocument.Load(fichero).Root!.Elements("data")
            .ToDictionary(data => data.Attribute("name")!.Value, data => data.Element("value")!.Value);
        string[] Marcadores(string valor) => Regex.Matches(valor, @"\{\d+").Select(match => match.Value).Distinct().Order().ToArray();
        var claves = new Dictionary<string, HashSet<string>>();
        foreach (var fichero in Directory.EnumerateFiles(Path.Combine(servicio, "Resources"), "*.resx").Where(ruta => !ruta.EndsWith(".en.resx")))
        {
            var (es, en) = (Leer(fichero), Leer(Path.ChangeExtension(fichero, ".en.resx")));
            CollectionAssert.AreEquivalent(es.Keys, en.Keys, fichero);
            foreach (var (clave, valor) in es)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(valor) || string.IsNullOrWhiteSpace(en[clave]), clave);
                CollectionAssert.AreEqual(Marcadores(valor), Marcadores(en[clave]), clave);
            }
            claves.Add(Path.GetFileNameWithoutExtension(fichero), [.. es.Keys]);
        }
        Assert.IsGreaterThan(10, claves.Count);
        foreach (var componente in Directory.EnumerateFiles(Path.Combine(servicio, "Components"), "*.razor", SearchOption.AllDirectories))
        {
            var texto = File.ReadAllText(componente) + (File.Exists(componente + ".cs") ? File.ReadAllText(componente + ".cs") : "");
            foreach (Match inyeccion in Regex.Matches(texto, @"IStringLocalizer<(\w+)>\s+(\w+)"))
            {
                foreach (Match uso in Regex.Matches(texto, $@"(?<!\w){inyeccion.Groups[2].Value}\[""([^""]+)""\]"))
                {
                    Assert.Contains(uso.Groups[1].Value, claves[inyeccion.Groups[1].Value], $"{Path.GetFileName(componente)}: {uso.Value}");
                }
            }
        }
        foreach (var severidad in Severity.All) Assert.Contains("Reading_Severity_One_" + severidad, claves["ReadingTexts"]);
        foreach (var estado in Enum.GetNames<SearchIndexAvailability>()) Assert.Contains("Home_Index_" + estado, claves["ShellTexts"]);
    }

    [TestMethod]
    [Description("UI-008: en inglés, los mensajes de validación del núcleo se traducen por su código")]
    public void Ui008_LosMensajesDeValidacionSeTraducenPorSuCodigo()
    {
        var textos = Services.GetRequiredService<IStringLocalizer<EditingTexts>>();
        var error = VaultRulesEditing.Validate(VaultFiles.Marker, "version: 1\nlanguage: es\nnada: 1\n").Single();
        var anterior = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = new("es");
            Assert.AreEqual(error.Message, textos.Message(error));
            System.Globalization.CultureInfo.CurrentUICulture = new("en");
            Assert.AreEqual("the field is not recognized.", textos.Message(error));
            Assert.AreEqual("otro", textos.Message(error with { Code = "sin-traducir", Message = "otro" }));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentUICulture = anterior;
        }
    }

    private static PageReview Revisor() => new(s_running.Content, s_running.Installation);
    private static LintDesk Escritorio() => new(s_running.Content, s_running.Installation);
    private string Texto<T>(string clave) => Services.GetRequiredService<IStringLocalizer<T>>()[clave].Value;
}
