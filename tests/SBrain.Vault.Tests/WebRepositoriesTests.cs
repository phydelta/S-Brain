using System.Text;
using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using Phydelta.Ph4Blazor;
using SBrain.Service;
using SBrain.Service.Components;
using SBrain.Service.Components.Pages;
using SBrain.Vault;

namespace SBrain.Vault.Tests;

/// <summary>
/// Issue #44, tanda 3: repositorios (UI-054, UI-055, UI-056, REPO-021) con bUnit sobre la instalación real en proceso:
/// el estado y la sincronización de <see cref="SyncPage"/>, y el asistente de <see cref="CreateVaultPage"/>, que escribe de
/// verdad en el clon. El remoto de la instalación de pruebas es un dominio <c>.invalid</c>: sincronizar siempre falla.
/// </summary>
[TestClass]
public sealed class WebRepositoriesTests : BunitContext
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
        Services.AddSingleton(new RepositoryDesk(s_running.Installation));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<RepositoriesTexts> Textos => Services.GetRequiredService<IStringLocalizer<RepositoriesTexts>>();

    private static string Repositorio => Path.Combine(s_running.Options.DataDirectory, "repos", ReadingInstallation.RepositoryId);

    private static string Git(params string[] argumentos) => ReadingInstallation.Git(Repositorio, argumentos);

    private static string Head() => Git("rev-parse", "HEAD").Trim();

    private static bool ExisteEnHead(string ruta) => Git("ls-tree", "-r", "--name-only", "HEAD", "--", ruta).Trim().Length > 0;

    private static RepositoryDesk Mesa => new(s_running.Installation);

    // ---------- Reglas de RepositoryDesk (REPO-021, REPO-015, REPO-016) ----------

    private static VaultCreationInput Entrada(string nombre, string idioma = "es", string titulo = "", string? repositorio = null) =>
        new() { Repository = repositorio ?? ReadingInstallation.RepositoryId, Name = nombre, Language = idioma, Title = titulo };

    [TestMethod]
    [Description("Issue #44, UI-054, REPO-021: un vault con nombre, idioma, título y repositorio válidos no tiene motivos de rechazo (control positivo)")]
    public void Repo021_UnaEntradaValidaNoTieneProblemas()
    {
        Assert.IsEmpty(Mesa.Problems(Entrada("vault-nuevo-valido", "en", "Un título válido")));
        Assert.IsEmpty(Mesa.Problems(Entrada("  vault-con-espacios  ")), "El nombre se recorta.");
        CollectionAssert.AreEqual(new[] { ReadingInstallation.RepositoryId }, Mesa.AvailableRepositories().ToArray());
    }

    [TestMethod]
    [DataRow("", DisplayName = "vacío")]
    [DataRow("Mayusculas", DisplayName = "mayúsculas")]
    [DataRow("con espacio", DisplayName = "espacio")]
    [DataRow("-empieza", DisplayName = "empieza por guion")]
    [DataRow("termina-", DisplayName = "termina en guion")]
    [DataRow("con/barra", DisplayName = "barra")]
    [DataRow("ñandú", DisplayName = "no ASCII")]
    [DataRow("..", DisplayName = "punto punto")]
    [DataRow("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx", DisplayName = "65 caracteres")]
    [Description("Issue #44, UI-054, REPO-015: un nombre que no es un identificador portable de 1 a 64 caracteres se rechaza")]
    public void Repo015_UnNombreInvalidoSeRechaza(string nombre)
    {
        var problemas = Mesa.Problems(Entrada(nombre));

        Assert.Contains(new VaultCreationProblem("Name", "Create_Name_Invalid"), problemas.ToList());
    }

    [TestMethod]
    [Description("Issue #44, UI-054, REPO-016: un nombre que ya usa un vault de la instalación se rechaza como «ya usado»; el límite de 64 se admite")]
    public void Repo016_UnNombreYaUsadoSeRechaza()
    {
        Assert.Contains(new VaultCreationProblem("Name", "Create_Name_Taken"), Mesa.Problems(Entrada("personal")).ToList());
        Assert.Contains(new VaultCreationProblem("Name", "Create_Name_Taken"), Mesa.Problems(Entrada("vecino")).ToList());
        Assert.IsEmpty(Mesa.Problems(Entrada(new string('a', 64))), "64 caracteres es válido.");
    }

    [TestMethod]
    [Description("Issue #44, UI-054, REPO-021: idioma que no es es/en, título de varias líneas o de más de 200 caracteres y repositorio desconocido se rechazan, cada uno en su campo")]
    public void Repo021_LosDemasCamposSeValidanPorCampo()
    {
        var idioma = Mesa.Problems(Entrada("vault-campos", "fr"));
        CollectionAssert.AreEqual(new[] { new VaultCreationProblem("Language", "Create_Language_Invalid") }, idioma.ToArray());

        Assert.Contains(new VaultCreationProblem("Title", "Create_Title_Invalid"), Mesa.Problems(Entrada("vault-campos", "es", "dos\nlíneas")).ToList());
        Assert.Contains(new VaultCreationProblem("Title", "Create_Title_Invalid"), Mesa.Problems(Entrada("vault-campos", "es", new string('t', 201))).ToList());
        Assert.IsEmpty(Mesa.Problems(Entrada("vault-campos", "es", new string('t', 200))), "200 es el límite inclusivo.");
        Assert.IsEmpty(Mesa.Problems(Entrada("vault-campos", "es", "   ")), "Un título en blanco es «sin título».");

        CollectionAssert.AreEqual(new[] { new VaultCreationProblem("Repository", "Create_Repository_Invalid") },
            Mesa.Problems(Entrada("vault-campos", "es", "", "no-existe")).ToArray());
    }

    [TestMethod]
    [Description("Issue #44, UI-056: sincronizar un repositorio inexistente devuelve un fallo con motivo y no lanza")]
    public async Task Ui056_SincronizarUnRepositorioInexistenteDevuelveUnFallo()
    {
        var resultado = await Mesa.SynchronizeAsync("no-existe", CancellationToken.None);

        Assert.IsFalse(resultado.Ok);
        Assert.AreEqual("no-existe", resultado.Repository);
        Assert.IsFalse(string.IsNullOrWhiteSpace(resultado.Error));
    }

    // ---------- Estado de los repositorios (UI-055, SYNC-023) ----------

    private IRenderedComponent<SyncPage> Sincronizacion()
    {
        var cut = Render<SyncPage>();
        cut.WaitForElement("[data-sb=repository]", TimeSpan.FromSeconds(30));
        return cut;
    }

    [TestMethod]
    [Description("Issue #44, UI-055, SYNC-023: con datos la vista muestra las cuatro tarjetas y una sección repo-<id> con fase, remoto, rama, vaults, conflictos y un enlace a crear vault")]
    public void Ui055_ConDatosMuestraElEstadoDelRepositorio()
    {
        Preparar();

        var cut = Sincronizacion();

        Assert.HasCount(4, cut.FindAll("[data-sb=sync-stats] .card"));
        var seccion = cut.Find($"section#repo-{ReadingInstallation.RepositoryId}[data-sb=repository]");
        Assert.AreEqual(ReadingInstallation.RepositoryId, seccion.GetAttribute("data-repository"));
        Assert.IsNotNull(seccion.QuerySelector("[data-phase]"), "Hay un indicador de fase.");
        StringAssert.Contains(seccion.TextContent, ReadingInstallation.RemoteUrl);
        StringAssert.Contains(seccion.TextContent, "main");
        var vaults = seccion.QuerySelectorAll("[data-sb=repository-vaults] a").Select(a => a.GetAttribute("href")).ToArray();
        CollectionAssert.AreEqual(new[] { ShellRoutes.Vault("personal"), ShellRoutes.Vault("vecino") }, vaults);
        Assert.AreEqual(ShellRoutes.CreateVault, cut.Find("[data-sb=create-vault]").GetAttribute("href"));
        Assert.AreEqual(1, cut.FindAll("[data-sb=sync-now]").Count);
        Assert.IsNotEmpty(cut.FindAll("[data-sb=sync-all]"));
    }

    [TestMethod]
    [Description("Issue #44, UI-056, UI-010: cada «Sincronizar ahora» tiene un aria-label que nombra su repositorio")]
    public void Ui056_CadaSincronizarAhoraNombraSuRepositorioEnSuAriaLabel()
    {
        Preparar();

        var cut = Sincronizacion();

        var boton = cut.Find("[data-sb=sync-now]");
        Assert.AreEqual(string.Format(Textos["Sync_Now_Repository"].Value, ReadingInstallation.RepositoryId), boton.GetAttribute("aria-label"));
        StringAssert.Contains(boton.GetAttribute("aria-label")!, ReadingInstallation.RepositoryId);
        Assert.AreEqual(Textos["Sync_Now"].Value, boton.TextContent.Trim(), "El texto visible no cambia.");
    }

    [TestMethod]
    [Description("Issue #44, UI-055: mientras se lee el estado se ve «sync-loading» y ni el estado vacío ni los repositorios; al terminar se ven los repositorios")]
    public async Task Ui055_MientrasCargaSeVeElIndicadorYNoElEstadoVacio()
    {
        Preparar();
        var escritor = s_running.Installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId).Writer!;
        var soltar = new TaskCompletionSource();
        // Quien tiene el turno del repositorio retiene la lectura del estado: la vista se queda cargando.
        var retenido = escritor.ReadCheckoutAsync(async () =>
        {
            await soltar.Task;
            return 0;
        });

        var cut = Render<SyncPage>();

        Assert.IsNotEmpty(cut.FindAll("[data-sb=sync-loading]"), "Mientras carga se ve el indicador.");
        Assert.DoesNotContain(Textos["Sync_Empty_Title"].Value, cut.Markup, "La lista aún vacía no debe decir que no hay repositorios.");
        Assert.IsEmpty(cut.FindAll("[data-sb=repository]"));

        soltar.SetResult();
        await retenido;
        cut.WaitForElement("[data-sb=repository]", TimeSpan.FromSeconds(30));
        Assert.IsEmpty(cut.FindAll("[data-sb=sync-loading]"), "Cargado, el indicador desaparece.");
    }

    [TestMethod]
    [Description("UI-060: abierto desde un vault, el enlace a los conflictos del repositorio lo conserva; sin él, va sin vault")]
    public async Task Ui060_ElEnlaceAConflictosConservaElVault()
    {
        using var world = ReadingWorld.CreateSynthetic();
        await using var running = await RunningInstallation.StartAsync(world);
        string Revision() => running.Installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId).Writer!.Revision;
        Task<VaultSyncWriteResult> Escribir(string @base, string cuerpo, VaultSyncActor actor) =>
            running.Installation.WriteAsync(ReadingInstallation.RepositoryId, new VaultSyncWrite(@base,
                new(VaultSyncOperation.WritePage, "personal", Page: "choque", Actor: actor,
                    Token: actor == VaultSyncActor.Agent ? "agente-prueba" : null),
                [new("personal/wiki/choque.md", System.Text.Encoding.UTF8.GetBytes($"---\ntype: concept\ntitle: Choque\nsources: [manual]\n---\n\n{cuerpo}\n"))]),
                CancellationToken.None);
        var creada = await Escribir(Revision(), "Base.", VaultSyncActor.Owner);
        await Escribir(creada.Revision, "Actual.", VaultSyncActor.Owner);
        var choque = await Escribir(creada.Revision, "Entrante.", VaultSyncActor.Agent);
        Assert.AreEqual(VaultSyncWriteOutcome.Conflict, choque.Outcome, string.Join("|", choque.Errors ?? []));

        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddSingleton(new RepositoryDesk(running.Installation));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
        var navegacion = Services.GetRequiredService<NavigationManager>();

        var sinVault = Sincronizacion();
        Assert.IsNotEmpty(sinVault.FindAll($"a[href='{ShellRoutes.Conflicts}']"));

        navegacion.NavigateTo("sincronizacion?vault=personal");
        var conVault = Sincronizacion();
        Assert.IsNotEmpty(conVault.FindAll($"a[href='{ShellRoutes.In(ShellRoutes.Conflicts, "personal")}']"));
        Assert.IsEmpty(conVault.FindAll($"a[href='{ShellRoutes.Conflicts}']"));
    }

    [TestMethod]
    [Description("Issue #44, UI-055, UI-003: la sección de cada repositorio conserva el ancla repo-<id> y es única en la página")]
    public void Ui003_ElAncla_repo_idEsUnica()
    {
        Preparar();

        var cut = Sincronizacion();

        Assert.HasCount(1, cut.FindAll($"#repo-{ReadingInstallation.RepositoryId}"));
    }

    [TestMethod]
    [Description("Issue #44, UI-056, SYNC-011: «Sincronizar ahora» de un repositorio avisa con un Toast del resultado; con un remoto inalcanzable es un fallo, y la vista sigue en pie")]
    public async Task Ui056_SincronizarUnoAvisaConUnToast()
    {
        Preparar();
        var cut = Sincronizacion();
        var toasts = Render<ToastHost>();

        await cut.InvokeAsync(() => cut.Find("[data-sb=sync-now]").Click());

        var esperado = string.Format(Textos["Sync_Failed"].Value, ReadingInstallation.RepositoryId, "").Trim();
        toasts.WaitForAssertion(() => StringAssert.Contains(toasts.Markup, esperado), TimeSpan.FromSeconds(60));
        cut.WaitForAssertion(() => Assert.IsFalse(cut.Find("[data-sb=sync-now]").HasAttribute("disabled")), TimeSpan.FromSeconds(30));
        Assert.IsNotEmpty(cut.FindAll("[data-sb=repository]"));
    }

    [TestMethod]
    [Description("Issue #44, UI-056, SYNC-011: «Sincronizar todos» sincroniza cada repositorio y avisa con un Toast por cada uno")]
    public async Task Ui056_SincronizarTodosAvisaConUnToastPorRepositorio()
    {
        Preparar();
        var cut = Sincronizacion();
        var toasts = Render<ToastHost>();

        await cut.InvokeAsync(() => cut.Find("[data-sb=sync-all]").Click());

        var esperado = string.Format(Textos["Sync_Failed"].Value, ReadingInstallation.RepositoryId, "").Trim();
        toasts.WaitForAssertion(() => StringAssert.Contains(toasts.Markup, esperado), TimeSpan.FromSeconds(60));
        cut.WaitForAssertion(() => Assert.IsFalse(cut.Find("[data-sb=sync-all]").HasAttribute("disabled")), TimeSpan.FromSeconds(30));
    }

    [TestMethod]
    [Description("Issue #44, UI-055, SYNC-023: tras un intento fallido el repositorio muestra su último error")]
    public async Task Ui055_TrasUnFalloMuestraElUltimoError()
    {
        Preparar();
        var resultado = await Mesa.SynchronizeAsync(ReadingInstallation.RepositoryId, CancellationToken.None);
        Assert.IsFalse(resultado.Ok, "Precondición: el remoto .invalid no es alcanzable.");

        var cut = Sincronizacion();

        var error = cut.Find("[data-sb=repository] [data-sb=sync-error]");
        Assert.IsFalse(string.IsNullOrWhiteSpace(error.TextContent));
        Assert.AreNotEqual("ok", cut.Find("[data-sb=repository] [data-phase]").GetAttribute("data-phase"));
    }

    // ---------- Crear un vault (UI-054, REPO-021) ----------

    private IRenderedComponent<CreateVaultPage> Crear() => Render<CreateVaultPage>();

    private static IElement Campo(IRenderedComponent<CreateVaultPage> cut, string nombre) => cut.Find($"[name='_input.{nombre}']");

    private static void Siguiente(IRenderedComponent<CreateVaultPage> cut) => cut.Find("form[data-sb=create-wizard]").Submit();

    /// <summary>Número de paso (1 a 4) del panel activo del asistente.</summary>
    private static int PasoActivo(IRenderedComponent<CreateVaultPage> cut) =>
        cut.FindAll(".tab-pane").ToList().FindIndex(panel => panel.ClassList.Contains("active")) + 1;

    [TestMethod]
    [Description("Issue #44, UI-054: el asistente empieza en el paso del repositorio, ofrece solo los repositorios disponibles y el resumen refleja lo escrito")]
    public void Ui054_ElAsistenteOfreceElRepositorioYResumeLoEscrito()
    {
        Preparar();
        var cut = Crear();

        Assert.AreEqual(1, PasoActivo(cut));
        CollectionAssert.AreEqual(new[] { ReadingInstallation.RepositoryId },
            cut.Find("[name='_input.Repository']").QuerySelectorAll("option").Select(o => o.GetAttribute("value")!).ToArray());
        Campo(cut, "Name").Change("  resumen-vault ");
        StringAssert.Contains(cut.Find("[data-sb=create-summary]").TextContent, "resumen-vault/");
        StringAssert.Contains(cut.Find("[data-sb=create-summary]").TextContent, ReadingInstallation.RepositoryId);
    }

    [TestMethod]
    [DataRow("es", "Vault creado desde la web", DisplayName = "español con título")]
    [DataRow("en", "", DisplayName = "inglés sin título")]
    [Description("Issue #44, UI-054, REPO-021, VAULT-006: crear un vault válido escribe vault.yaml, index.md, log.md y schema/AGENTS.md en un único commit «vault(<nombre>): create» y enlaza al vault")]
    public async Task Repo021_CrearUnVaultValidoEscribeSuEstructuraEnUnCommit(string idioma, string titulo)
    {
        Preparar();
        var nombre = "creado-web-" + idioma;
        var cut = Crear();
        var antes = Head();
        var commitsAntes = int.Parse(Git("rev-list", "--count", "HEAD").Trim());
        Campo(cut, "Name").Change(nombre);
        Campo(cut, "Language").Change(idioma);
        Campo(cut, "Title").Change(titulo);

        Siguiente(cut);
        Assert.AreEqual(2, PasoActivo(cut));
        Siguiente(cut);
        Assert.AreEqual(3, PasoActivo(cut));
        Assert.AreEqual(antes, Head(), "Hasta confirmar no se escribe nada.");
        await cut.InvokeAsync(() => Siguiente(cut));

        var hecho = cut.WaitForElement("[data-sb=create-done]", TimeSpan.FromSeconds(60));
        Assert.AreNotEqual(antes, Head());
        Assert.AreEqual(commitsAntes + 1, int.Parse(Git("rev-list", "--count", "HEAD").Trim()), "Un único commit.");
        Assert.AreEqual($"vault({nombre}): create", Git("log", "-1", "--format=%s", "HEAD").Trim());
        foreach (var fichero in new[] { "vault.yaml", "index.md", "log.md", "schema/AGENTS.md" })
        {
            Assert.IsTrue(ExisteEnHead($"{nombre}/{fichero}"), $"{fichero} debe estar en el commit.");
        }
        StringAssert.Contains(Git("show", $"HEAD:{nombre}/vault.yaml"), $"language: {idioma}");
        if (titulo.Length > 0)
        {
            StringAssert.Contains(Git("show", $"HEAD:{nombre}/vault.yaml"), titulo);
        }
        StringAssert.Contains(hecho.TextContent, nombre);
        Assert.AreEqual(ShellRoutes.Vault(nombre), cut.FindAll("a").Single(a => a.GetAttribute("href") == ShellRoutes.Vault(nombre)).GetAttribute("href"));
        Assert.IsEmpty(cut.FindAll("[data-sb=create-rejected]"));
    }

    [TestMethod]
    [DataRow("Nombre Inválido", DisplayName = "nombre con mayúsculas y espacio")]
    [DataRow("-guion", DisplayName = "empieza por guion")]
    [Description("Issue #44, UI-054, REPO-015: un nombre inválido se avisa en su campo con el motivo, el asistente no avanza y no se escribe nada")]
    public void Repo015_UnNombreInvalidoSeAvisaYElAsistenteNoAvanza(string nombre)
    {
        Preparar();
        var cut = Crear();
        var antes = Head();
        Siguiente(cut);
        Assert.AreEqual(2, PasoActivo(cut), "Control positivo: con el repositorio válido avanza.");

        Campo(cut, "Name").Change(nombre);
        Siguiente(cut);

        StringAssert.Contains(cut.Markup, Textos["Create_Name_Invalid"].Value);
        Assert.AreEqual(2, PasoActivo(cut));
        Assert.IsEmpty(cut.FindAll("[data-sb=create-done]"));
        Assert.AreEqual(antes, Head());
    }

    [TestMethod]
    [Description("Issue #44, UI-054, REPO-015: al avanzar del paso 1 al 2 no aparece el error del nombre aún vacío; sí al avanzar del 2 con el nombre vacío")]
    public void Repo015_ElNombreVacioSoloSeAvisaAlAvanzarDeSuPaso()
    {
        Preparar();
        var cut = Crear();

        Siguiente(cut);

        Assert.AreEqual(2, PasoActivo(cut));
        Assert.DoesNotContain(Textos["Create_Name_Invalid"].Value, cut.Markup, "El nombre pertenece al paso siguiente: no se marca antes de tiempo.");

        Siguiente(cut);

        Assert.AreEqual(2, PasoActivo(cut), "Control positivo: con el nombre vacío no avanza.");
        StringAssert.Contains(cut.Markup, Textos["Create_Name_Invalid"].Value);
    }

    [TestMethod]
    [Description("Issue #44, UI-054, REPO-015: en la confirmación se validan todos los campos: un nombre que se invalida desde el paso 3 impide crear")]
    public void Repo015_EnLaConfirmacionSeValidanTodosLosCampos()
    {
        Preparar();
        var cut = Crear();
        var antes = Head();
        Campo(cut, "Name").Change("confirmacion-valida");
        Siguiente(cut);
        Siguiente(cut);
        Assert.AreEqual(3, PasoActivo(cut));
        Assert.DoesNotContain(Textos["Create_Name_Invalid"].Value, cut.Markup);

        Campo(cut, "Name").Change("Nombre Inválido");
        Siguiente(cut);

        StringAssert.Contains(cut.Markup, Textos["Create_Name_Invalid"].Value);
        // El asistente lleva al paso del campo inválido (el nombre está en el 2) y no llega al final.
        Assert.AreNotEqual(4, PasoActivo(cut), "No llega al paso final.");
        Assert.IsEmpty(cut.FindAll("[data-sb=create-done]"));
        Assert.AreEqual(antes, Head(), "No se escribe nada.");
    }

    [TestMethod]
    [Description("Issue #44, UI-054: un segundo «Crear» mientras se crea no lanza otra creación: un solo commit y sin rechazo")]
    public async Task Ui054_UnSegundoCrearMientrasSeCreaNoLanzaOtraCreacion()
    {
        Preparar();
        var nombre = "creado-reentrada";
        var cut = Crear();
        var commitsAntes = int.Parse(Git("rev-list", "--count", "HEAD").Trim());
        Campo(cut, "Name").Change(nombre);
        Siguiente(cut);
        Siguiente(cut);
        var escritor = s_running.Installation.Repositories.Single(r => r.Id == ReadingInstallation.RepositoryId).Writer!;
        var soltar = new TaskCompletionSource();
        // El turno retenido deja la primera creación en vuelo mientras llega el segundo envío.
        var retenido = escritor.ReadCheckoutAsync(async () =>
        {
            await soltar.Task;
            return 0;
        });

        await cut.InvokeAsync(() => Siguiente(cut));
        await cut.InvokeAsync(() => Siguiente(cut));
        soltar.SetResult();
        await retenido;

        cut.WaitForElement("[data-sb=create-done]", TimeSpan.FromSeconds(60));
        Assert.AreEqual(commitsAntes + 1, int.Parse(Git("rev-list", "--count", "HEAD").Trim()), "Una sola creación.");
        Assert.IsTrue(ExisteEnHead($"{nombre}/vault.yaml"));
        Assert.IsEmpty(cut.FindAll("[data-sb=create-rejected]"), "La segunda no intentó crear una carpeta ya existente.");
    }

    [TestMethod]
    [Description("Issue #44, UI-054, REPO-016: un nombre que ya usa otro vault se avisa en su campo, el asistente no avanza y HEAD no cambia")]
    public void Repo016_UnNombreYaUsadoSeAvisaYNoSeEscribeNada()
    {
        Preparar();
        var cut = Crear();
        var antes = Head();
        Siguiente(cut);

        Campo(cut, "Name").Change("vecino");
        Siguiente(cut);

        StringAssert.Contains(cut.Markup, Textos["Create_Name_Taken"].Value);
        Assert.AreEqual(2, PasoActivo(cut));
        Assert.IsEmpty(cut.FindAll("[data-sb=create-done]"));
        Assert.AreEqual(antes, Head());
    }

    [TestMethod]
    [Description("Issue #44, UI-054, REPO-021: una carpeta de primer nivel ya existente que no es un vault la rechaza el núcleo; se muestra su motivo, no se escribe nada y se puede corregir el nombre")]
    public async Task Repo021_UnaCarpetaYaExistenteLaRechazaElNucleoSinEscribirNada()
    {
        Preparar();
        var carpeta = "carpeta-ocupada";
        // Sin marcador, la carpeta no es un vault: la validación previa de la web no la detecta y decide el núcleo.
        Directory.CreateDirectory(Path.Combine(Repositorio, carpeta));
        File.WriteAllText(Path.Combine(Repositorio, carpeta, "nota.txt"), "ocupada\n");
        Git("add", "--", carpeta);
        Git("commit", "--quiet", "-m", "Carpeta de primer nivel que no es un vault");
        var cut = Crear();
        var antes = Head();
        Assert.IsEmpty(Mesa.Problems(Entrada(carpeta)), "Precondición: la web no la rechaza por sí sola.");
        Campo(cut, "Name").Change(carpeta);
        Siguiente(cut);
        Siguiente(cut);

        await cut.InvokeAsync(() => Siguiente(cut));

        var rechazo = cut.WaitForElement("[data-sb=create-rejected]", TimeSpan.FromSeconds(30));
        StringAssert.Contains(rechazo.TextContent, Textos["Create_Rejected"].Value);
        StringAssert.Contains(rechazo.TextContent, carpeta);
        Assert.AreEqual(antes, Head(), "El núcleo no escribe nada.");
        Assert.IsFalse(ExisteEnHead($"{carpeta}/vault.yaml"));
        Assert.IsEmpty(cut.FindAll("[data-sb=create-done]"));
        Assert.AreEqual(3, PasoActivo(cut), "El asistente no pasa al paso final.");

        // Corregido el nombre, el mismo asistente lo crea.
        Campo(cut, "Name").Change("carpeta-libre");
        await cut.InvokeAsync(() => Siguiente(cut));
        cut.WaitForElement("[data-sb=create-done]", TimeSpan.FromSeconds(60));
        Assert.IsTrue(ExisteEnHead("carpeta-libre/vault.yaml"));
    }

    [TestMethod]
    [Description("Issue #44, UI-054: VaultInstallation.CreateVaultAsync lanza IOException si la carpeta existe y no escribe nada (núcleo de REPO-021)")]
    public async Task Repo021_ElNucleoRechazaUnNombreExistenteSinEscribir()
    {
        var antes = Head();

        var error = await Assert.ThrowsExactlyAsync<IOException>(() =>
            s_running.Installation.CreateVaultAsync(ReadingInstallation.RepositoryId, "personal", "es", null, CancellationToken.None));

        StringAssert.Contains(error.Message, "personal");
        Assert.AreEqual(antes, Head());
    }
}

/// <summary>Issue #44, UI-054 y UI-055: las vistas de repositorios sin ningún repositorio configurado.</summary>
[TestClass]
public sealed class WebRepositoriesEmptyTests : BunitContext
{
    private static string s_directory = null!;
    private static InstallationState s_state = null!;
    private static VaultInstallation s_installation = null!;

    [ClassInitialize]
    public static void Prepare(Microsoft.VisualStudio.TestTools.UnitTesting.TestContext _)
    {
        s_directory = Directory.CreateTempSubdirectory("sbrain-sin-repos-").FullName;
        s_state = new InstallationState(s_directory);
        s_installation = new VaultInstallation(new InstallationOptions(s_directory, []), s_state, TimeProvider.System,
            NullLogger<VaultInstallation>.Instance, null);
    }

    [ClassCleanup]
    public static void Clean()
    {
        s_installation.Dispose();
        s_state.Dispose();
        try
        {
            Directory.Delete(s_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private void Preparar()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddLocalization(o => o.ResourcesPath = "Resources");
        Services.AddPh4Blazor();
        Services.AddSingleton(new RepositoryDesk(s_installation));
        Renderer.SetRendererInfo(new RendererInfo("Server", isInteractive: true));
    }

    private IStringLocalizer<RepositoriesTexts> Textos => Services.GetRequiredService<IStringLocalizer<RepositoriesTexts>>();

    [TestMethod]
    [Description("Issue #44, UI-055: sin repositorios configurados la vista de sincronización muestra el estado vacío, sin tarjetas ni botón de sincronizar todos")]
    public void Ui055_SinRepositoriosMuestraElEstadoVacio()
    {
        Preparar();

        var cut = Render<SyncPage>();

        StringAssert.Contains(cut.Markup, Textos["Sync_Empty_Title"].Value);
        Assert.IsEmpty(cut.FindAll("[data-sb=repository]"));
        Assert.IsEmpty(cut.FindAll("[data-sb=sync-stats]"));
        Assert.IsEmpty(cut.FindAll("[data-sb=sync-all]"));
        Assert.IsNotEmpty(cut.FindAll("[data-sb=create-vault]"), "El acceso a crear un vault sigue estando.");
    }

    [TestMethod]
    [Description("Issue #44, UI-054: sin repositorios disponibles el asistente de crear un vault muestra el estado vacío y ningún formulario")]
    public void Ui054_SinRepositoriosElAsistenteMuestraElEstadoVacio()
    {
        Preparar();

        var cut = Render<CreateVaultPage>();

        StringAssert.Contains(cut.Markup, Textos["Create_NoRepositories_Title"].Value);
        Assert.IsEmpty(cut.FindAll("form"));
        Assert.IsEmpty(cut.FindAll("[data-sb=create-wizard]"));
    }
}
