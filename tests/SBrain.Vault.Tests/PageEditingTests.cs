using SBrain.Service;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #43: <see cref="PageEditing"/> con una instalación real (escritura y choque reales, sin red) sobre el vault
/// sintético de <see cref="ReadingWorld"/>. Cubre la validación y el guardado del editor (UI-032, UI-037, UI-039,
/// UI-040, UI-042, ALC-026), la creación de páginas (UI-038) y la vista previa (UI-033, DIAG-020). Cada prueba usa sus
/// propios slugs; sus métodos se ejecutan en orden (paralelización por clases) porque todos escriben en el mismo
/// repositorio y comparan su HEAD.
/// </summary>
[TestClass]
public sealed class PageEditingTests
{
    private static ReadingWorld s_world = null!;
    private static RunningInstallation s_running = null!;
    private static PageEditing s_editing = null!;
    private static string s_repo = "";

    [ClassInitialize]
    public static async Task Prepare(TestContext _)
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

    private static string Head() => ReadingInstallation.Git(s_repo, "rev-parse", "HEAD").Trim();

    private static string Message(string revision = "HEAD") => ReadingInstallation.Git(s_repo, "log", "-1", "--format=%B", revision);

    private static string FileAt(string path) => ReadingInstallation.Git(s_repo, "show", "HEAD:" + path);

    private static string Body(string markdown) => markdown[FrontmatterText.BodyStart(markdown)..];

    private static EditorRequest Request(string slug, string text, string @base, bool creating = false, string folder = "wiki",
        string? description = null) => new("personal", slug, creating, folder, text, @base, description);

    /// <summary>Crea una página nueva con el editor y devuelve la versión del vault tras crearla.</summary>
    private static async Task<string> CreateAsync(string slug, string body, string folder = "wiki", string type = "concept")
    {
        var abierta = s_editing.Open("personal", slug);
        Assert.AreEqual(PageOpenStatus.New, abierta.Status);
        var texto = FrontmatterText.NewPage(type, slug.Replace('-', ' ')) + body;
        var resultado = await s_editing.SaveAsync(Request(slug, texto, abierta.Base, creating: true, folder: folder), CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Saved, resultado.Outcome, string.Join("|", resultado.Errors ?? []));
        return Head();
    }

    // ---------- Apertura y opciones (UI-032, UI-034, UI-039) ----------

    [TestMethod]
    [Description("Issue #43, UI-032, UI-039: abrir una página existente da su texto y la versión del vault; una inexistente abre en modo creación; un vault ausente se indica")]
    public void Ui039_AbrirDaTextoYVersionBase()
    {
        var existente = s_editing.Open("personal", "nota-a");
        Assert.AreEqual(PageOpenStatus.Existing, existente.Status);
        Assert.AreEqual(s_world.Page(s_world.Personal, "nota-a").Markdown, existente.Markdown);
        Assert.AreEqual(Head(), existente.Base);
        Assert.AreEqual("wiki", existente.Folder);

        var nueva = s_editing.Open("personal", "slug-que-no-existe");
        Assert.AreEqual(PageOpenStatus.New, nueva.Status);
        Assert.AreEqual("", nueva.Markdown);

        Assert.AreEqual(PageOpenStatus.VaultMissing, s_editing.Open("no-existe", "nota-a").Status);
        var validacion = s_editing.Validate(Request("x", "---\ntype: concept\ntitle: X\n---\n", "base") with { Vault = "no-existe" });
        Assert.IsFalse(validacion.Valid);
        Assert.AreEqual("vault_unavailable", validacion.Issues[0].Code);
    }

    [TestMethod]
    [Description("Issue #43, UI-034: las opciones del formulario traen etiquetas, fuentes y páginas del vault, con prefijo las de otro vault, y sin la propia página")]
    public void Ui034_OpcionesDelFormulario()
    {
        var opciones = s_editing.Options("personal", "nota-a");

        CollectionAssert.Contains(opciones.Tags.ToList(), "alfa");
        Assert.IsTrue(opciones.Sources.Any(source => source.Value == "manual"));
        Assert.IsFalse(opciones.Pages.Any(page => page.Value == "nota-a"), "No se ofrece la propia página como based_on.");
        Assert.IsTrue(opciones.Pages.Any(page => page.Value == "base"));
        Assert.IsTrue(opciones.Pages.Any(page => page.Value == "vecino:guia-vecino"), "Las de otro vault llevan prefijo.");
        Assert.AreSame(EditorOptions.Empty, s_editing.Options("no-existe", "x"));
    }

    // ---------- Edición válida (UI-032, UI-039, UI-042) ----------

    [TestMethod]
    [Description("Issue #43, UI-032, UI-039, UI-042: guardar una página existente confirma el commit, deja el cuerpo exactamente como se escribió y la descripción va al cuerpo del mensaje")]
    public async Task Ui042_GuardarUnaEdicionValidaConfirmaElCommitYLaDescripcion()
    {
        var @base = await CreateAsync("edicion-valida", "Cuerpo inicial.\n");
        var abierta = s_editing.Open("personal", "edicion-valida");
        const string cuerpo = "# Nuevo cuerpo   \n\n\tcon tabulador y espacios finales   \n\nSegunda línea con [[nota-a]]\n\n\n";
        var draft = FrontmatterText.Read(abierta.Markdown, "personal").Draft;
        draft.Summary = "Resumen editado";
        var texto = FrontmatterText.Apply(abierta.Markdown, draft);
        texto = texto[..FrontmatterText.BodyStart(texto)] + cuerpo;

        var antes = Head();
        var resultado = await s_editing.SaveAsync(
            Request("edicion-valida", texto, abierta.Base, description: "  Reescribo el cuerpo\ny añado resumen.  "), CancellationToken.None);

        Assert.AreEqual(EditorSaveOutcome.Saved, resultado.Outcome, string.Join("|", resultado.Errors ?? []));
        Assert.AreNotEqual(antes, Head(), "Hay un commit nuevo.");
        Assert.AreEqual(Head(), resultado.Revision);
        var guardado = FileAt("personal/wiki/edicion-valida.md");
        Assert.AreEqual(cuerpo, Body(guardado), "El cuerpo queda exactamente como se escribió.");
        StringAssert.Contains(guardado, "summary: Resumen editado");
        Assert.AreEqual(guardado, resultado.SavedText);
        var mensaje = Message().ReplaceLineEndings("\n");
        StringAssert.Contains(mensaje, "\n\nReescribo el cuerpo\ny añado resumen.\n\n");
        StringAssert.Contains(mensaje, "S-Brain-Operation: write-page");
        StringAssert.Contains(mensaje, "S-Brain-Actor: owner");
        Assert.AreEqual(@base, abierta.Base, "La edición se abrió sobre la versión posterior a la creación.");
    }

    [TestMethod]
    [Description("Issue #43, UI-042: una descripción de 500 caracteres se acepta y la de 501 se rechaza sin tocar el repositorio")]
    public async Task Ui042_LaDescripcionAdmiteComoMaximo500Caracteres()
    {
        await CreateAsync("descripcion-limite", "Uno.\n");
        var abierta = s_editing.Open("personal", "descripcion-limite");
        var texto = abierta.Markdown + "Dos.\n";

        var antes = Head();
        var larga = await s_editing.SaveAsync(Request("descripcion-limite", texto, abierta.Base, description: new string('d', 501)),
            CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Invalid, larga.Outcome);
        var problema = Assert.ContainsSingle(larga.Issues.Where(issue => issue.Code == "description_too_long"));
        Assert.AreEqual("description", problema.Field);
        Assert.IsNull(problema.Line, "La descripción no está en el texto, no lleva línea.");
        Assert.AreEqual(antes, Head(), "Una descripción inválida no cambia el repositorio.");

        var control = await s_editing.SaveAsync(Request("descripcion-limite", texto, abierta.Base, description: new string('d', 500)),
            CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Saved, control.Outcome, "Control positivo: 500 caracteres sí se guarda.");
        StringAssert.Contains(Message(), new string('d', 500));

        var conControl = s_editing.Open("personal", "descripcion-limite");
        var invalida = await s_editing.SaveAsync(Request("descripcion-limite", conControl.Markdown + "Tres.\n", conControl.Base,
            description: "mal\u0007control"), CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Invalid, invalida.Outcome);
        Assert.IsTrue(invalida.Issues.Any(issue => issue.Code == "description_invalid"));
    }

    [TestMethod]
    [Description("Issue #43, UI-042: sin descripción el commit no lleva cuerpo libre; guardar un texto idéntico no crea commit (Unchanged)")]
    public async Task Ui042_SinDescripcionNoHayCuerpoYUnTextoIgualNoGuarda()
    {
        await CreateAsync("sin-descripcion", "Uno.\n");
        var abierta = s_editing.Open("personal", "sin-descripcion");
        var cambio = await s_editing.SaveAsync(Request("sin-descripcion", abierta.Markdown + "Dos.\n", abierta.Base, description: "   "),
            CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Saved, cambio.Outcome);
        Assert.IsFalse(Message().Contains("   ", StringComparison.Ordinal), "Una descripción en blanco no se escribe.");

        var antes = Head();
        var igual = await s_editing.SaveAsync(Request("sin-descripcion", cambio.SavedText!, cambio.Revision!), CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Unchanged, igual.Outcome);
        Assert.AreEqual(antes, Head());
    }

    // ---------- Edición inválida (UI-037, ALC-026) ----------

    private const string TextoInvalido =
        "---\ntype: inventado\ntitle: Con errores\nlang: fr\nsources: [zzz]\n---\nCuerpo\n\n```mermaid\nROTO\n```\n\n[[no-existe-del-todo]]\n";

    [TestMethod]
    [Description("Issue #43, UI-037: un borrador inválido no se guarda, el repositorio no cambia y todos los errores salen a la vez, cada uno en la línea de su clave")]
    public async Task Ui037_UnBorradorInvalidoNoSeGuardaYMuestraTodosLosErroresEnSuLinea()
    {
        await CreateAsync("para-invalidar", "Texto.\n");
        var abierta = s_editing.Open("personal", "para-invalidar");
        var antes = Head();
        var fichero = FileAt("personal/wiki/para-invalidar.md");

        var resultado = await s_editing.SaveAsync(Request("para-invalidar", TextoInvalido, abierta.Base), CancellationToken.None);

        Assert.AreEqual(EditorSaveOutcome.Invalid, resultado.Outcome);
        Assert.AreEqual(antes, Head(), "El repositorio no cambia.");
        Assert.AreEqual(fichero, FileAt("personal/wiki/para-invalidar.md"));
        var errores = resultado.Issues.Where(issue => issue.Severity == EditorIssueSeverity.Error).ToList();
        Assert.IsGreaterThanOrEqualTo(4, errores.Count, "Tipo, idioma, fuente y Mermaid a la vez: " + string.Join("; ", errores.Select(e => e.Code)));
        var lineas = FrontmatterText.KeyLines(TextoInvalido);
        Assert.AreEqual(lineas["type"], errores.Single(issue => issue.Field == "type").Line);
        Assert.AreEqual(lineas["lang"], errores.Single(issue => issue.Field == "lang").Line);
        Assert.AreEqual(lineas["sources"], errores.Single(issue => issue.Field == "sources").Line);
        var mermaid = errores.Single(issue => issue.Code == "mermaid-invalid");
        Assert.AreEqual(9, mermaid.Line, "El bloque Mermaid roto está en la línea 9 (su fence).");
        StringAssert.Contains(mermaid.Message, "ROTO");
        var aviso = resultado.Issues.Single(issue => issue.Code == "broken-link");
        Assert.AreEqual(EditorIssueSeverity.Warning, aviso.Severity);
        Assert.AreEqual(13, aviso.Line);
    }

    [TestMethod]
    [Description("Issue #43, UI-037: la ausencia de una clave obligatoria es un error de la página (línea 1) y no se guarda")]
    public async Task Ui037_FaltaUnaClaveObligatoria()
    {
        await CreateAsync("sin-titulo", "Texto.\n");
        var abierta = s_editing.Open("personal", "sin-titulo");
        var antes = Head();

        var resultado = await s_editing.SaveAsync(Request("sin-titulo", "---\ntype: concept\n---\nTexto.\n", abierta.Base), CancellationToken.None);

        Assert.AreEqual(EditorSaveOutcome.Invalid, resultado.Outcome);
        Assert.AreEqual(antes, Head());
        var falta = resultado.Issues.Single(issue => issue.Severity == EditorIssueSeverity.Error);
        Assert.AreEqual("title", falta.Field);
        Assert.AreEqual(1, falta.Line);
    }

    [TestMethod]
    [Description("Issue #43, UI-037: un bloque Mermaid inválido sale en su línea y, corregido, el mismo texto sí valida (control positivo)")]
    public void Ui037_UnErrorDeMermaidSaleEnSuLinea()
    {
        var abierta = s_editing.Open("personal", "nota-a");
        var cabecera = "---\ntype: concept\ntitle: Con diagrama\n---\n";
        string Texto(string fuente) => cabecera + "Uno\n\nDos\n\n~~~mermaid\n" + fuente + "\n~~~\n";

        var roto = s_editing.Validate(Request("con-diagrama-pv", Texto("graph LR\n  A --> ROTO"), abierta.Base, creating: true));
        Assert.IsFalse(roto.Valid);
        Assert.IsNull(roto.Canonical, "Con errores no hay texto canónico que guardar.");
        var problema = Assert.ContainsSingle(roto.Issues.Where(issue => issue.Code == "mermaid-invalid"));
        Assert.AreEqual(9, problema.Line, "Línea del fence: 4 de cabecera + Uno, vacía, Dos, vacía + fence.");

        var bueno = s_editing.Validate(Request("con-diagrama-pv", Texto("graph LR\n  A --> B"), abierta.Base, creating: true));
        Assert.IsTrue(bueno.Valid, string.Join("; ", bueno.Issues.Select(issue => issue.Message)));
        Assert.IsNotNull(bueno.Canonical);
    }

    [TestMethod]
    [Description("Issue #43, ALC-026, UI-037: Validate, SaveAsync y el núcleo (VaultPages) dan los mismos diagnósticos")]
    public async Task Alc026_ValidarGuardarYElNucleoDanLosMismosDiagnosticos()
    {
        await CreateAsync("comparada", "Texto.\n");
        var abierta = s_editing.Open("personal", "comparada");
        var snapshot = s_running.Content.Read();
        var pages = snapshot.Pages(snapshot.Find("personal")!, new FakeMermaidValidator());

        var nucleo = EditorIssues.Map(TextoInvalido, pages.PrepareUpdate("wiki/comparada.md", TextoInvalido, PageAuthor.Owner).Diagnostics);
        var validar = s_editing.Validate(Request("comparada", TextoInvalido, abierta.Base)).Issues;
        var guardar = (await s_editing.SaveAsync(Request("comparada", TextoInvalido, abierta.Base), CancellationToken.None)).Issues;

        Assert.IsNotEmpty(nucleo, "Control: el núcleo sí encuentra problemas en este texto.");
        CollectionAssert.AreEqual(nucleo.Select(Describe).ToArray(), validar.Select(Describe).ToArray());
        CollectionAssert.AreEqual(nucleo.Select(Describe).ToArray(), guardar.Select(Describe).ToArray());
    }

    private static string Describe(EditorIssue issue) =>
        $"{issue.Line}:{issue.Column}|{issue.Severity}|{issue.Code}|{issue.Field}|{issue.Message}";

    [TestMethod]
    [Description("Issue #43, ALC-026: la ruta que usan MCP y la API (VaultOperationChanges + validador de candidatos) rechaza el mismo texto que el editor y acepta el que el editor acepta")]
    public async Task Alc026_LaRutaDeMcpRechazaLoQueRechazaElEditor()
    {
        await CreateAsync("por-mcp", "Texto.\n");
        var abierta = s_editing.Open("personal", "por-mcp");
        var invalido = "---\ntype: inventado\ntitle: X\n---\nTexto\n";
        var repo = s_running.Installation.Repositories.Single();

        var editor = s_editing.Validate(Request("por-mcp", invalido, abierta.Base));
        Assert.IsFalse(editor.Valid);
        var conjunto = VaultOperationChanges.WritePage(repo.Root, "personal", repo.Writer!.Revision, abierta.Base, invalido,
            "por-mcp", null, "agente", out _);
        var antes = Head();
        var porMcp = await s_running.Installation.WriteAsync(repo.Id, conjunto, CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Invalid, porMcp.Outcome);
        Assert.AreEqual(antes, Head());

        // Una escritura de agente exige una referencia válida (la del propietario no): el control la incluye para que ambas rutas la acepten.
        var valido = "---\ntype: concept\ntitle: por mcp\nsources: [manual]\n---\nOtra línea.\n";
        Assert.IsTrue(s_editing.Validate(Request("por-mcp", valido, abierta.Base)).Valid);
        var aceptada = await s_running.Installation.WriteAsync(repo.Id,
            VaultOperationChanges.WritePage(repo.Root, "personal", repo.Writer!.Revision, abierta.Base, valido, "por-mcp", null,
                "agente", out _), CancellationToken.None);
        Assert.AreEqual(VaultSyncWriteOutcome.Confirmed, aceptada.Outcome, string.Join("|", aceptada.Errors ?? []));
    }

    // ---------- Creación (UI-038, VAULT-012) ----------

    [TestMethod]
    [Description("Issue #43, UI-038, VAULT-012: crear en una carpeta nueva y en una existente produce páginas del catálogo en su ruta y que pasan el lint determinista")]
    public async Task Ui038_CrearEnCarpetaNuevaYExistenteApareceEnElCatalogoYPasaElLint()
    {
        await CreateAsync("creada-en-nueva", "Texto de la primera. Ver [[nota-a]].\n", "wiki/carpeta-nueva-43");
        await CreateAsync("creada-en-existente", "Texto de la segunda. Ver [[creada-en-nueva]].\n", "wiki/carpeta-nueva-43");
        await CreateAsync("creada-en-raiz", "Texto de la tercera. Ver [[creada-en-nueva]] y [[creada-en-existente]].\n");

        var catalogo = s_running.Content.Catalog(s_running.Content.Read().Find("personal")!);
        Assert.AreEqual("wiki/carpeta-nueva-43/creada-en-nueva.md", catalogo.Find("creada-en-nueva")?.Path);
        Assert.AreEqual("wiki/carpeta-nueva-43/creada-en-existente.md", catalogo.Find("creada-en-existente")?.Path);
        Assert.AreEqual("wiki/creada-en-raiz.md", catalogo.Find("creada-en-raiz")?.Path);
        Assert.AreEqual("concept", catalogo.Find("creada-en-nueva")!.Frontmatter.Type?.ToString().ToLowerInvariant());

        var estado = Directory.CreateTempSubdirectory("sbrain-lint-").FullName;
        try
        {
            var lint = new DeterministicLint([new("contenido", s_repo)], estado).Run();
            Assert.IsNull(lint.Error, lint.Error);
            var hallazgos = lint.Snapshot!.Findings;
            var nuevas = new[] { "creada-en-nueva.md", "creada-en-existente.md", "creada-en-raiz.md" };
            var propias = hallazgos.Where(hallazgo => nuevas.Any(nueva => hallazgo.Path?.EndsWith(nueva, StringComparison.Ordinal) == true)).ToList();
            Assert.IsEmpty(propias.Where(hallazgo => hallazgo.Severity == "error"), string.Join("; ", propias.Select(hallazgo => hallazgo.Rule)));
            Assert.IsEmpty(propias.Where(hallazgo => hallazgo.Rule is "frontmatter-invalid" or "broken-link"),
                "Las páginas creadas no deben tener frontmatter inválido ni enlaces rotos.");
            // Control positivo: el mismo lint sí detecta la página averiada del vault de pruebas.
            Assert.IsTrue(hallazgos.Any(hallazgo => hallazgo.Rule == "frontmatter-invalid" && hallazgo.Path?.EndsWith("averiada.md") == true),
                "El lint debe ser capaz de encontrar una página inválida.");
        }
        finally
        {
            Directory.Delete(estado, recursive: true);
        }
    }

    [TestMethod]
    [Description("Issue #43, UI-038, VAULT-012: crear con un slug que ya existe se rechaza y no cambia el repositorio")]
    public async Task Ui038_UnSlugDuplicadoSeRechaza()
    {
        var abierta = s_editing.Open("personal", "nota-a");
        var antes = Head();
        var texto = FrontmatterText.NewPage("concept", "Nota A") + "Intento duplicar.\n";

        var resultado = await s_editing.SaveAsync(Request("nota-a", texto, abierta.Base, creating: true), CancellationToken.None);

        Assert.AreNotEqual(EditorSaveOutcome.Saved, resultado.Outcome);
        Assert.AreNotEqual(EditorSaveOutcome.Unchanged, resultado.Outcome);
        Assert.AreEqual(antes, Head());
        Assert.AreEqual(s_world.Page(s_world.Personal, "nota-a").Markdown, FileAt("personal/wiki/nota-a.md").ReplaceLineEndings("\n"),
            "La página existente queda intacta.");
    }

    [TestMethod]
    [Description("Issue #43, UI-038: una página nueva con un tipo que exige clave (source) no se crea sin ella")]
    public async Task Ui038_UnaFuenteNuevaSinSuClaveSourceNoSeCrea()
    {
        var abierta = s_editing.Open("personal", "resumen-sin-fuente");
        var antes = Head();

        var resultado = await s_editing.SaveAsync(Request("resumen-sin-fuente", FrontmatterText.NewPage("source", "Resumen sin fuente") + "x\n",
            abierta.Base, creating: true), CancellationToken.None);

        Assert.AreEqual(EditorSaveOutcome.Invalid, resultado.Outcome);
        Assert.AreEqual("source", resultado.Issues.First(issue => issue.Severity == EditorIssueSeverity.Error).Field);
        Assert.AreEqual(antes, Head());
    }

    // ---------- Choque (UI-039, UI-040) ----------

    [TestMethod]
    [Description("Issue #43, UI-039, UI-040: guardar con una base vieja tras un cambio concurrente devuelve Stale, no escribe nada y entrega la versión actual; con la base nueva sí guarda")]
    public async Task Ui040_GuardarConBaseVieja_DevuelveStaleSinEscribir()
    {
        await CreateAsync("con-choque", "Original.\n");
        var abierta = s_editing.Open("personal", "con-choque");
        // Otro propietario guarda antes.
        var ajeno = await s_editing.SaveAsync(Request("con-choque", abierta.Markdown + "Línea ajena.\n", abierta.Base, description: "ajeno"),
            CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Saved, ajeno.Outcome);
        var tras = Head();
        var mia = abierta.Markdown + "Línea mía.\n";

        var resultado = await s_editing.SaveAsync(Request("con-choque", mia, abierta.Base, description: "mía"), CancellationToken.None);

        Assert.AreEqual(EditorSaveOutcome.Stale, resultado.Outcome);
        Assert.AreEqual(tras, Head(), "El borrador no avanza el repositorio.");
        Assert.AreEqual(tras, resultado.CurrentBase);
        Assert.AreEqual(ajeno.SavedText, resultado.CurrentText, "Se entrega la versión actual para la combinación.");
        Assert.DoesNotContain("Línea mía", FileAt("personal/wiki/con-choque.md"));
        Assert.AreEqual("ajeno", Message().Trim().Split('\n')[2].Trim(), "El último commit sigue siendo el ajeno.");

        // Control positivo: con la base actualizada el mismo texto sí se guarda; el choque no es incondicional.
        var combinado = await s_editing.SaveAsync(Request("con-choque", mia, resultado.CurrentBase!), CancellationToken.None);
        Assert.AreEqual(EditorSaveOutcome.Saved, combinado.Outcome);
        StringAssert.Contains(FileAt("personal/wiki/con-choque.md"), "Línea mía");
    }

    // ---------- Vista previa (UI-033, DIAG-020) ----------

    [TestMethod]
    [Description("Issue #43, UI-033, DIAG-020: la vista previa de un borrador (wikilink resuelto, roto y bloque Mermaid) da los mismos segmentos que la lectura de ese texto")]
    public async Task Ui033_LaVistaPreviaEsIgualQueLaLectura()
    {
        const string cuerpo = "Intro con [[nota-a]] y [[enlace-que-no-existe-43]] y [[nota-a#Sección uno|alias]].\n\n```mermaid\nflowchart TD\n  A --> B\n```\n\nFin con **negrita** y [@manual].\n";
        var abierta = s_editing.Open("personal", "vista-previa");
        var texto = FrontmatterText.NewPage("concept", "Vista previa") + cuerpo;
        string Etiqueta(string clave) => "«" + clave + "»";
        var sinVaults = new HashSet<string>(StringComparer.Ordinal);

        var previa = s_editing.Preview(Request("vista-previa", texto, abierta.Base, creating: true), sinVaults, Etiqueta);

        // La misma página, ya guardada, leída con PageReading.
        await CreateAsync("vista-previa", cuerpo);
        var snapshot = s_running.Content.Read();
        var target = snapshot.Find("personal")!;
        var leida = PageReading.Build(snapshot, target, snapshot.Catalog(target).Find("vista-previa")!, sinVaults, Etiqueta);

        Assert.IsNotEmpty(previa.Segments);
        Assert.HasCount(leida.Body.Segments.Count, previa.Segments);
        for (var indice = 0; indice < previa.Segments.Count; indice++)
        {
            var esperado = leida.Body.Segments[indice];
            var obtenido = previa.Segments[indice];
            Assert.AreEqual(esperado.GetType(), obtenido.GetType(), $"Segmento {indice}");
            if (esperado is HtmlSegment html)
            {
                Assert.AreEqual(html.Html, ((HtmlSegment)obtenido).Html, $"Segmento {indice}");
            }
            else
            {
                Assert.AreEqual(((DiagramSegment)esperado).Block.Source, ((DiagramSegment)obtenido).Block.Source);
            }
        }
        CollectionAssert.AreEqual(leida.Body.Headings.Select(h => h.Text).ToArray(), previa.Headings.Select(h => h.Text).ToArray());
        Assert.AreEqual(1, previa.Segments.OfType<DiagramSegment>().Count(), "Un bloque Mermaid, que no va como HTML.");
        var html1 = string.Concat(previa.Segments.OfType<HtmlSegment>().Select(segment => segment.Html));
        StringAssert.Contains(html1, "nota-a");
        StringAssert.Contains(html1, "enlace-que-no-existe-43");
        // Control positivo: roto y resuelto no se pintan igual (si no, la igualdad con la lectura no demostraría nada).
        Assert.AreNotEqual(Html(previa, "nota-a"), Html(previa, "enlace-que-no-existe-43"));
    }

    private static string Html(RenderedPage page, string needle)
    {
        var html = string.Concat(page.Segments.OfType<HtmlSegment>().Select(segment => segment.Html));
        var inicio = html.IndexOf(needle, StringComparison.Ordinal);
        Assert.IsGreaterThanOrEqualTo(0, inicio, needle);
        var abre = html.LastIndexOf('<', inicio);
        return html[abre..html.IndexOf('>', inicio)].Replace(needle, "#");
    }

    [TestMethod]
    [Description("Issue #43, UI-033, DIAG-020: la vista previa no guarda nada y no falla con un borrador inválido: muestra lo que hay")]
    public void Ui033_LaVistaPreviaDeUnBorradorInvalidoNoEscribeNiFalla()
    {
        var antes = Head();
        var abierta = s_editing.Open("personal", "nota-a");

        var previa = s_editing.Preview(Request("nota-a", TextoInvalido, abierta.Base), new HashSet<string>(), clave => clave);

        Assert.IsNotEmpty(previa.Segments);
        Assert.AreEqual(antes, Head());
    }
}

/// <summary>Validador Mermaid de pruebas, sin Node ni red: un bloque con la palabra ROTO es inválido.</summary>
internal sealed class FakeMermaidValidator : IMermaidValidator
{
    public MermaidValidation Validate(string source) => source.Contains("ROTO", StringComparison.Ordinal)
        ? new(MermaidValidationStatus.Invalid, "Parse error: ROTO") : new(MermaidValidationStatus.Valid);
}
